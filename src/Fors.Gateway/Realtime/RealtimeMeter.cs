using Fors.Domain.Entities;
using Fors.Domain.Usage;

namespace Fors.Gateway.Realtime;

/// <summary>
/// What a live session has used so far. Audio is counted from the bytes the client sends (the session's input format
/// gives the rate); usage the provider reports is summed per event. Safe to use from both relay directions.
/// </summary>
public sealed class RealtimeMeter
{
    /// <summary>PCM16 at 24 kHz, the Realtime API's default input format.</summary>
    public const int DefaultBytesPerSecond = 48_000;

    private readonly Lock _lock = new();
    private int _bytesPerSecond;
    private decimal _countedSeconds;
    private TokenUsage _session;

    /// <summary>Usage per separately priced input transcription model; a client may change it during the session.</summary>
    private readonly Dictionary<ModelDeployment, TokenUsage> _transcriptions = [];

    public RealtimeMeter(int defaultBytesPerSecond = DefaultBytesPerSecond) =>
        _bytesPerSecond = Math.Max(1, defaultBytesPerSecond);

    public void AddAudio(long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        lock (_lock)
        {
            _countedSeconds += bytes / (decimal)_bytesPerSecond;
        }
    }

    public void SetInputBytesPerSecond(int bytesPerSecond)
    {
        lock (_lock)
        {
            _bytesPerSecond = Math.Max(1, bytesPerSecond);
        }
    }

    /// <summary>Usage reported by the provider; <paramref name="transcription"/> is the separately priced input transcription model it belongs to, if any.</summary>
    public void Add(TokenUsage usage, ModelDeployment? transcription = null)
    {
        lock (_lock)
        {
            if (transcription is not null)
            {
                _transcriptions[transcription] = _transcriptions.GetValueOrDefault(transcription) + usage;
            }
            else
            {
                _session += usage;
            }
        }
    }

    /// <summary>
    /// The session model's usage (with the audio duration the provider reported, or else the counted duration) and the
    /// usage of each separately priced input transcription model.
    /// </summary>
    public (TokenUsage Session, IReadOnlyList<KeyValuePair<ModelDeployment, TokenUsage>> Transcriptions) Snapshot()
    {
        lock (_lock)
        {
            return (_session with { AudioSeconds = _session.AudioSeconds > 0 ? _session.AudioSeconds : decimal.Round(_countedSeconds, 3) }, [.. _transcriptions]);
        }
    }
}
