"""Aria avatar bridge: joins a D-ID Expressive agent's LiveKit room and relays it to RtBot.

RtBot starts this script once per Teams call (see src/RtBot/Media/DidAvatarSession.cs).
It never sees the D-ID API key: RtBot creates the session and sends only the short-lived
LiveKit URL and token, over stdin, so they never appear in the process list.

stdin  (from RtBot): one JSON object per line
    {"cmd": "connect", "url": "...", "token": "..."}
    {"cmd": "speak", "text": "..."}       queued, see SpeechQueue
    {"cmd": "interrupt"}                  stop talking now, drop anything queued
    {"cmd": "close"}

stdout (to RtBot): binary frames, header = 1 byte kind + 4 byte little-endian length
    b"V"  video: u16 width, u16 height, then NV12 bytes (width * height * 3 / 2)
    b"A"  audio: 640 bytes, 20 ms of 16 kHz mono PCM16, only while the avatar is talking
    b"E"  event: UTF-8 JSON, {"event": "connected" | "sent" | "speaking" | "done" | "idle" | "error" | "closed", ...}
          "sent" when text goes to D-ID, "idle" when nothing is left to say.

stderr: log lines, which RtBot copies into its own log.
"""

from __future__ import annotations

import array
import asyncio
import json
import math
import struct
import sys
import threading
import time
from collections import deque
from typing import Optional

SAMPLE_RATE = 16000
FRAME_MS = 20
FRAME_BYTES = SAMPLE_RATE * FRAME_MS // 1000 * 2  # 640

# The avatar's audio track runs continuously, silent between replies. Only frames that carry
# speech are forwarded, so RtBot's "is Aria speaking" logic keeps working.
GATE_RMS = 90           # int16 RMS; speech sits far above, the idle track at or near 0
GATE_HANGOVER = 20      # frames (400 ms) kept after the last loud frame, so word gaps survive
GATE_PREROLL = 3        # frames (60 ms) replayed before the first loud frame, so onsets are not clipped
QUEUE_STALE_SECONDS = 30  # a clip that never reports done stops holding later speech after this


def log(message: str) -> None:
    print(f"[avatar-bridge] {message}", file=sys.stderr, flush=True)


class FrameWriter:
    """Writes framed messages to stdout from its own thread, so a slow reader never stalls LiveKit.

    Audio and events are queued in order and never dropped. Video keeps only the newest frame:
    if RtBot falls behind, older frames are skipped rather than queued.
    """

    def __init__(self, stream) -> None:
        self._stream = stream
        self._cond = threading.Condition()
        self._ordered: deque[bytes] = deque()
        self._video: Optional[bytes] = None
        self._closing = False
        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    @staticmethod
    def _frame(kind: bytes, payload: bytes) -> bytes:
        return kind + struct.pack("<I", len(payload)) + payload

    def write(self, kind: bytes, payload: bytes) -> None:
        with self._cond:
            if kind == b"V":
                self._video = self._frame(kind, payload)
            else:
                self._ordered.append(self._frame(kind, payload))
            self._cond.notify()

    def _run(self) -> None:
        while True:
            with self._cond:
                while not self._ordered and self._video is None and not self._closing:
                    self._cond.wait()
                if not self._ordered and self._video is None and self._closing:
                    return
                batch = list(self._ordered)
                self._ordered.clear()
                if self._video is not None:
                    batch.append(self._video)
                    self._video = None
            try:
                for chunk in batch:
                    self._stream.write(chunk)
                self._stream.flush()
            except (BrokenPipeError, OSError, ValueError):
                return  # RtBot went away

    def close(self, timeout: float = 2.0) -> None:
        with self._cond:
            self._closing = True
            self._cond.notify()
        self._thread.join(timeout)

    def event(self, name: str, **fields) -> None:
        fields["event"] = name
        self.write(b"E", json.dumps(fields).encode("utf-8"))

    def video(self, width: int, height: int, nv12: bytes) -> None:
        self.write(b"V", struct.pack("<HH", width, height) + nv12)

    def audio(self, pcm: bytes) -> None:
        self.write(b"A", pcm)


def rms(pcm: bytes) -> float:
    samples = array.array("h")
    samples.frombytes(pcm[: len(pcm) - (len(pcm) % 2)])
    if not samples:
        return 0.0
    return math.sqrt(sum(s * s for s in samples) / len(samples))


class SpeechGate:
    """Passes 20 ms frames through only while they carry speech, with pre-roll and hangover."""

    def __init__(self) -> None:
        self._preroll: deque[bytes] = deque(maxlen=GATE_PREROLL)
        self._hangover = 0

    def push(self, frame: bytes) -> list[bytes]:
        loud = rms(frame) >= GATE_RMS
        if loud:
            out = list(self._preroll) if self._hangover == 0 else []
            self._preroll.clear()
            self._hangover = GATE_HANGOVER
            out.append(frame)
            return out
        if self._hangover > 0:
            self._hangover -= 1
            return [frame]
        self._preroll.append(frame)
        return []

    def reset(self) -> None:
        self._preroll.clear()
        self._hangover = 0


class Rechunker:
    """Turns audio of any frame size into exact 640-byte frames."""

    def __init__(self) -> None:
        self._buffer = bytearray()

    def push(self, pcm: bytes) -> list[bytes]:
        self._buffer.extend(pcm)
        frames = []
        while len(self._buffer) >= FRAME_BYTES:
            frames.append(bytes(self._buffer[:FRAME_BYTES]))
            del self._buffer[:FRAME_BYTES]
        return frames

    def reset(self) -> None:
        self._buffer.clear()


class SpeechQueue:
    """Sends text to the avatar without cutting itself off.

    D-ID does not document whether a new did.speak replaces speech in progress. So the first
    sentence goes out at once (low latency), and everything that arrives while the avatar is
    still talking is held and sent as one piece when D-ID reports the clip done.
    """

    def __init__(self, clock=time.monotonic) -> None:
        self._held: list[str] = []
        self._clock = clock
        self._since = 0.0
        self.busy = False

    def offer(self, text: str) -> Optional[str]:
        text = text.strip()
        if not text:
            return None
        if self.busy and self._clock() - self._since > QUEUE_STALE_SECONDS:
            # D-ID never said the last clip was done. Do not hold speech behind it forever.
            log("no done event for the last clip; sending held speech")
            held = self._held + [text]
            self._held = []
            return self._start(" ".join(held))
        if self.busy:
            self._held.append(text)
            return None
        return self._start(text)

    def finished(self) -> Optional[str]:
        if self._held:
            text = " ".join(self._held)
            self._held.clear()
            return self._start(text)
        self.busy = False
        return None

    def clear(self) -> None:
        self._held.clear()
        self.busy = False

    def _start(self, text: str) -> str:
        self.busy = True
        self._since = self._clock()
        return text


class Bridge:
    def __init__(self, out: FrameWriter) -> None:
        self.out = out
        self.room = None
        self.queue = SpeechQueue()
        self.gate = SpeechGate()
        self.chunker = Rechunker()
        self.tasks: list[asyncio.Task] = []
        self.closed = asyncio.Event()

    async def connect(self, url: str, token: str) -> None:
        from livekit import rtc  # imported here so the pure helpers above test without it

        room = rtc.Room()
        self.room = room

        @room.on("track_subscribed")
        def _on_track(track, publication, participant):
            if track.kind == rtc.TrackKind.KIND_VIDEO:
                self.tasks.append(asyncio.ensure_future(self.pump_video(rtc, track)))
            elif track.kind == rtc.TrackKind.KIND_AUDIO:
                self.tasks.append(asyncio.ensure_future(self.pump_audio(rtc, track)))

        @room.on("data_received")
        def _on_data(packet):
            self.on_data(packet.data)

        @room.on("disconnected")
        def _on_disconnected(*_):
            self.out.event("closed", reason="room disconnected")
            self.closed.set()

        # Listeners go on before connect, as D-ID's quickstart asks.
        await room.connect(url, token)
        log("connected to the avatar room")
        self.out.event("connected")

    async def pump_video(self, rtc, track) -> None:
        stream = rtc.VideoStream(track, format=rtc.VideoBufferType.NV12, capacity=2)
        async for ev in stream:
            frame = ev.frame
            self.out.video(frame.width, frame.height, bytes(frame.data))

    async def pump_audio(self, rtc, track) -> None:
        stream = rtc.AudioStream(track, sample_rate=SAMPLE_RATE, num_channels=1, frame_size_ms=FRAME_MS)
        async for ev in stream:
            for frame in self.chunker.push(bytes(ev.frame.data)):
                for out in self.gate.push(frame):
                    self.out.audio(out)

    def on_data(self, data: bytes) -> None:
        try:
            message = json.loads(bytes(data).decode("utf-8"))
        except (ValueError, UnicodeDecodeError):
            return
        subject = message.get("subject") if isinstance(message, dict) else None
        if subject == "stream-video/started":
            self.out.event("speaking")
        elif subject == "stream-video/done":
            self.out.event("done")
            nxt = self.queue.finished()
            if nxt:
                asyncio.ensure_future(self.send_speak(nxt))
            else:
                self.out.event("idle")
        elif subject == "stream-video/error":
            self.out.event("error", detail=str(message.get("description") or "stream-video/error"))
            self.queue.clear()
            self.out.event("idle")

    async def send_speak(self, text: str) -> None:
        if self.room is None:
            return
        payload = json.dumps({"script": {"type": "text", "input": text}})
        self.out.event("sent")
        await self.room.local_participant.send_text(payload, topic="did.speak")

    async def interrupt(self) -> None:
        self.queue.clear()
        self.gate.reset()
        self.chunker.reset()
        if self.room is not None:
            await self.room.local_participant.send_text("", topic="did.interrupt")

    async def handle(self, command: dict) -> None:
        cmd = command.get("cmd")
        if cmd == "connect":
            await self.connect(command["url"], command["token"])
        elif cmd == "speak":
            text = self.queue.offer(str(command.get("text", "")))
            if text:
                await self.send_speak(text)
        elif cmd == "interrupt":
            await self.interrupt()
        elif cmd == "close":
            self.closed.set()

    async def shutdown(self) -> None:
        for task in self.tasks:
            task.cancel()
        if self.room is not None:
            try:
                await self.room.disconnect()
            except Exception as exc:  # noqa: BLE001 - shutting down regardless
                log(f"disconnect failed: {exc}")


def read_stdin(loop: asyncio.AbstractEventLoop, queue: asyncio.Queue) -> None:
    """Blocking stdin reader on its own thread: Windows pipes cannot be awaited directly."""
    for line in sys.stdin:
        line = line.strip()
        if line:
            loop.call_soon_threadsafe(queue.put_nowait, line)
    loop.call_soon_threadsafe(queue.put_nowait, None)  # RtBot went away


async def main() -> int:
    out = FrameWriter(sys.stdout.buffer)
    bridge = Bridge(out)
    commands: asyncio.Queue = asyncio.Queue()
    threading.Thread(target=read_stdin, args=(asyncio.get_running_loop(), commands), daemon=True).start()

    async def consume() -> None:
        while True:
            line = await commands.get()
            if line is None:
                bridge.closed.set()
                return
            try:
                await bridge.handle(json.loads(line))
            except Exception as exc:  # noqa: BLE001 - report, keep running, RtBot decides
                log(f"command failed: {exc!r}")
                out.event("error", detail=repr(exc))

    consumer = asyncio.ensure_future(consume())
    await bridge.closed.wait()
    consumer.cancel()
    await bridge.shutdown()
    out.event("closed", reason="shutdown")
    out.close()
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
