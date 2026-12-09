using System.Text;
using RtBot.Media;

namespace RtBot.Voice;

/// <summary>
/// Decides, reply by reply, whether the meeting hears Aria through her D-ID face or through
/// Voice Live's own voice, and keeps the two from ever overlapping.
/// </summary>
/// <remarks>
/// <para>
/// While the face is live, Voice Live's transcript is handed to D-ID sentence by sentence (the
/// first sentence goes out as soon as it is complete, for the lowest delay) and Voice Live's
/// audio is held back, not played. D-ID's own lip-synced audio reaches the meeting through the
/// pacer instead.
/// </para>
/// <para>
/// The held audio is the fallback. If the face fails before any of its audio for this reply has
/// reached the meeting, the held audio is played from the start, so the meeting still hears the
/// whole answer. If the meeting has already heard part of the reply from the face (or all of it,
/// minutes ago), nothing is replayed, so Aria never repeats herself. The next reply uses Voice
/// Live's voice and the rendered tile.
/// </para>
/// </remarks>
internal sealed class AvatarSpeechRouter
{
    // A minute of 16 kHz PCM16: longer than any single reply Aria gives.
    private const int MaxHeldBytes = AudioConstants.SampleRate * AudioConstants.BytesPerSample * 60;
    private const int SoftLimit = 200;

    private readonly IAvatarFace _face;
    private readonly OutboundAudioPacer _pacer;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly StringBuilder _text = new();
    private readonly List<byte[]> _held = [];

    private string? _itemId;
    private string? _dropped;
    private bool _toFace;
    private int _heldBytes;

    public AvatarSpeechRouter(IAvatarFace face, OutboundAudioPacer pacer, ILogger logger)
    {
        _face = face;
        _pacer = pacer;
        _logger = logger;
        _face.Failed += OnFaceFailed;
    }

    /// <summary>True while text has gone to the face and it has not finished saying it.</summary>
    public bool IsBusy => _face.IsBusy;

    public void OnAudio(string itemId, byte[] pcm)
    {
        lock (_gate)
        {
            if (itemId == _dropped)
            {
                return;
            }

            Begin(itemId);
            if (!_toFace)
            {
                _pacer.Enqueue(itemId, pcm);
                return;
            }

            if (_heldBytes + pcm.Length <= MaxHeldBytes)
            {
                _held.Add(pcm);
                _heldBytes += pcm.Length;
            }
        }
    }

    public void OnTranscriptDelta(string itemId, string delta)
    {
        lock (_gate)
        {
            if (itemId == _dropped)
            {
                return;
            }

            Begin(itemId);
            if (!_toFace)
            {
                return;
            }

            _text.Append(delta);
            int cut = SplitPoint(_text);
            if (cut > 0)
            {
                SpeakLocked(itemId, _text.ToString(0, cut));
                _text.Remove(0, cut);
            }
        }
    }

    public void OnTranscriptDone(string itemId)
    {
        lock (_gate)
        {
            if (itemId != _itemId || itemId == _dropped || !_toFace)
            {
                return;
            }

            SpeakLocked(itemId, _text.ToString());
            _text.Clear();
        }
    }

    /// <summary>
    /// Someone spoke over Aria: stop the face and forget the rest of this reply. Returns how much
    /// Voice Live audio this reply has, when the face was speaking it, so truncation never asks
    /// for more than the model produced (the face's own pace differs from Voice Live's).
    /// </summary>
    public TimeSpan? OnBargeIn()
    {
        lock (_gate)
        {
            _face.Interrupt();
            TimeSpan? limit = _toFace && _itemId != _dropped ? AudioConstants.DurationOf(_heldBytes) : null;
            _dropped = _itemId;
            _text.Clear();
            _held.Clear();
            _heldBytes = 0;
            return limit;
        }
    }

    private void Begin(string itemId)
    {
        if (itemId == _itemId)
        {
            return;
        }

        _itemId = itemId;
        _toFace = _face.IsLive;
        _text.Clear();
        _held.Clear();
        _heldBytes = 0;
    }

    private void SpeakLocked(string itemId, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _face.Speak(itemId, text.Trim());
    }

    private void OnFaceFailed()
    {
        lock (_gate)
        {
            if (!_toFace || _itemId is null || _itemId == _dropped)
            {
                return;
            }

            _toFace = false;
            _text.Clear();
            if (_face.HasSpoken(_itemId))
            {
                // The meeting already heard this reply, or part of it, in the avatar's voice;
                // replaying it from the top would repeat Aria. Let the next reply use Voice Live.
                _dropped = _itemId;
                _logger.LogInformation("D-ID avatar stopped after speaking reply {ItemId}; nothing replayed.", _itemId);
            }
            else
            {
                foreach (byte[] chunk in _held)
                {
                    _pacer.Enqueue(_itemId, chunk);
                }

                _logger.LogWarning("D-ID avatar failed before speaking; playing Voice Live's audio for reply {ItemId}.", _itemId);
            }

            _held.Clear();
            _heldBytes = 0;
        }
    }

    /// <summary>
    /// How much of the text is ready to speak: up to the last finished sentence, or, for a long
    /// run with no full stop, up to the last comma or space past the soft limit. Zero means wait.
    /// </summary>
    internal static int SplitPoint(StringBuilder text)
    {
        int lastSentence = 0;
        for (int i = 0; i < text.Length - 1; i++)
        {
            char c = text[i];
            if ((c is '.' or '!' or '?' or '…') && char.IsWhiteSpace(text[i + 1]))
            {
                lastSentence = i + 1;
            }
        }

        if (lastSentence > 0)
        {
            return lastSentence;
        }

        if (text.Length < SoftLimit)
        {
            return 0;
        }

        for (int i = text.Length - 1; i > SoftLimit / 2; i--)
        {
            if (text[i] == ',' || text[i] == ';')
            {
                return i + 1;
            }
        }

        for (int i = text.Length - 1; i > SoftLimit / 2; i--)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        return 0;
    }
}
