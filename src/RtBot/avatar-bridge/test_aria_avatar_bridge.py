"""Checks for the parts of the avatar bridge that do not need LiveKit. Run: python -m unittest"""

import io
import struct
import unittest

import aria_avatar_bridge as b

SILENT = bytes(b.FRAME_BYTES)
LOUD = struct.pack("<h", 3000) * (b.FRAME_BYTES // 2)


class GateTests(unittest.TestCase):
    def test_silence_is_dropped(self):
        gate = b.SpeechGate()
        self.assertEqual([f for _ in range(50) for f in gate.push(SILENT)], [])

    def test_preroll_then_speech_then_hangover(self):
        gate = b.SpeechGate()
        for _ in range(10):
            gate.push(SILENT)
        first = gate.push(LOUD)
        self.assertEqual(len(first), b.GATE_PREROLL + 1)
        tail = [f for _ in range(b.GATE_HANGOVER + 5) for f in gate.push(SILENT)]
        self.assertEqual(len(tail), b.GATE_HANGOVER)

    def test_reset_drops_hangover(self):
        gate = b.SpeechGate()
        gate.push(LOUD)
        gate.reset()
        self.assertEqual(gate.push(SILENT), [])


class ChunkTests(unittest.TestCase):
    def test_exact_frames(self):
        c = b.Rechunker()
        self.assertEqual(c.push(bytes(500)), [])
        frames = c.push(bytes(1000))
        self.assertEqual([len(f) for f in frames], [640, 640])
        self.assertEqual(len(c.push(bytes(0))), 0)


class QueueTests(unittest.TestCase):
    def test_first_goes_out_rest_held_and_joined(self):
        q = b.SpeechQueue()
        self.assertEqual(q.offer("One."), "One.")
        self.assertIsNone(q.offer("Two."))
        self.assertIsNone(q.offer("Three."))
        self.assertEqual(q.finished(), "Two. Three.")
        self.assertIsNone(q.finished())
        self.assertFalse(q.busy)
        self.assertEqual(q.offer("Four."), "Four.")

    def test_stale_clip_stops_holding(self):
        now = [0.0]
        q = b.SpeechQueue(clock=lambda: now[0])
        q.offer("One.")
        self.assertIsNone(q.offer("Two."))
        now[0] = b.QUEUE_STALE_SECONDS + 1
        self.assertEqual(q.offer("Three."), "Two. Three.")
        self.assertTrue(q.busy)

    def test_clear(self):
        q = b.SpeechQueue()
        q.offer("One.")
        q.offer("Two.")
        q.clear()
        self.assertIsNone(q.finished())
        self.assertEqual(q.offer("  "), None)


class FramingTests(unittest.TestCase):
    def test_only_newest_video_is_kept_when_behind(self):
        w = b.FrameWriter.__new__(b.FrameWriter)  # no thread: inspect the queue directly
        import threading as t
        from collections import deque
        w._cond, w._ordered, w._video, w._closing = t.Condition(), deque(), None, False
        w.video(2, 2, bytes(6))
        w.video(2, 2, b"\x01" * 6)
        w.audio(SILENT)
        self.assertEqual(len(w._ordered), 1)
        self.assertTrue(w._video.endswith(b"\x01" * 6))

    def test_frame_layout(self):
        buf = io.BytesIO()
        w = b.FrameWriter(buf)
        w.video(4, 2, bytes(12))
        w.audio(SILENT)
        w.event("done")
        w.close()
        data, frames, i = buf.getvalue(), {}, 0
        while i < len(data):
            kind, n = data[i:i + 1], struct.unpack("<I", data[i + 1:i + 5])[0]
            frames[kind] = data[i + 5:i + 5 + n]
            i += 5 + n
        self.assertEqual(i, len(data))
        self.assertEqual(struct.unpack("<HH", frames[b"V"][:4]), (4, 2))
        self.assertEqual(len(frames[b"V"]), 16)
        self.assertEqual(len(frames[b"A"]), 640)
        self.assertIn(b'"event": "done"', frames[b"E"])


if __name__ == "__main__":
    unittest.main()
