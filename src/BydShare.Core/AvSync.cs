namespace BydShare.Core;

/// <summary>
/// Remembers which sender capture time (PTS) each audio frame written to the player's AudioTrack carries, so the
/// frame the speaker is playing right now (from AudioTrack.getTimestamp) can be turned back into a sender PTS.
/// Silence inserted for A/V sync advances the frame counter without a PTS of its own.
/// </summary>
public sealed class AudioPtsMap
{
    private readonly (long StartFrame, long PtsUs, int Frames)[] _ring;
    private readonly int _sampleRate;
    private readonly object _lock = new();
    private int _count;
    private int _head; // next write slot

    public AudioPtsMap(int sampleRate, int capacity = 1024)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _sampleRate = sampleRate;
        _ring = new (long, long, int)[capacity];
    }

    /// <summary>Total frames handed to the AudioTrack (audio plus inserted silence).</summary>
    public long WrittenFrames { get { lock (_lock) return _written; } }
    private long _written;

    public void AddChunk(long ptsUs, int frames)
    {
        if (frames <= 0) return;
        lock (_lock)
        {
            _ring[_head] = (_written, ptsUs, frames);
            _head = (_head + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
            _written += frames;
        }
    }

    public void AddSilence(int frames)
    {
        if (frames <= 0) return;
        lock (_lock) _written += frames;
    }

    /// <summary>
    /// Sender PTS (µs) of the audio frame with the given index, or null when it is unknown (not written yet, or older
    /// than the history). Inside inserted silence the end of the previous chunk is returned.
    /// </summary>
    public long? PtsAt(long frame)
    {
        lock (_lock)
        {
            if (frame < 0 || frame >= _written) return null;
            for (int i = 1; i <= _count; i++)
            {
                var e = _ring[(_head - i + _ring.Length) % _ring.Length];
                if (e.StartFrame > frame) continue;
                long offset = Math.Min(frame - e.StartFrame, e.Frames);
                return e.PtsUs + offset * 1_000_000L / _sampleRate;
            }
            return null;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _count = 0;
            _head = 0;
            _written = 0;
        }
    }
}

/// <summary>What the receiver should change to bring sound and picture together.</summary>
/// <param name="AudioShiftMs">Positive: delay the sound by this much (insert silence); negative: skip this much queued sound.</param>
/// <param name="VideoHoldMs">How long each decoded frame is now held before it is shown (0 = show at once).</param>
public readonly record struct AvCorrection(int AudioShiftMs, int VideoHoldMs);

/// <summary>
/// Lip-sync control on the receiver. Both streams carry the phone's capture clock (CLOCK_MONOTONIC µs): the video
/// PTS from the encoder's surface timestamps and the audio PTS from AudioRecord timestamps. For each frame that is
/// about to be shown, the caller reports the "lead": PTS of the sound heard at that moment minus the frame's PTS
/// (positive = the sound is ahead of the picture). Averages are corrected about once a second, outside a dead band:
/// sound ahead → delay the sound (or first release a video hold); sound behind → skip queued sound, and if none
/// can be skipped, hold video frames for a short while (limited, as the decoder has only a few buffers).
/// The user's manual offset (+ = sound later) is added on top.
/// </summary>
public sealed class AvSyncController
{
    public const int DeadBandMs = 25;
    public const int MaxAudioDelayStepMs = 400;
    public const int DefaultMaxVideoHoldMs = 120;
    public const int MinSamples = 20;
    public const int IntervalMs = 700;
    public const int SettleMs = 400;

    /// <summary>A lead larger than this means the clocks are not comparable (e.g. an older phone app): no sync.</summary>
    public const int PlausibleLeadMs = 2000;

    /// <summary>After this long without a usable audio clock the video hold is released.</summary>
    public const int NoAudioReleaseMs = 1000;

    private double _sum;
    private int _n;
    private long _lastCorrectionMs = long.MinValue / 2;
    private long _settleUntilMs = long.MinValue / 2;
    private long _lastAudioMs = long.MinValue / 2;
    private int _holdCapMs = DefaultMaxVideoHoldMs;

    public int VideoHoldMs { get; private set; }
    public int HoldCapMs => _holdCapMs;

    /// <summary>Last averaged error (ms, after the user's offset); for the stats overlay.</summary>
    public double LastErrorMs { get; private set; }

    /// <param name="leadMs">Heard sound PTS minus frame PTS at the moment the frame is shown.</param>
    /// <param name="userOffsetMs">Manual offset, positive = sound later.</param>
    /// <param name="nowMs">Monotonic milliseconds.</param>
    /// <param name="audioSkippableMs">How much queued sound could be skipped right now.</param>
    public AvCorrection? Observe(double leadMs, int userOffsetMs, long nowMs, int audioSkippableMs)
    {
        if (Math.Abs(leadMs) > PlausibleLeadMs) return NoAudio(nowMs);
        _lastAudioMs = nowMs;
        if (nowMs < _settleUntilMs) return null;

        _sum += leadMs + userOffsetMs;
        _n++;
        if (_n < MinSamples || nowMs - _lastCorrectionMs < IntervalMs) return null;

        double avg = _sum / _n;
        _sum = 0;
        _n = 0;
        LastErrorMs = avg;
        if (Math.Abs(avg) < DeadBandMs) return null;

        int err = (int)Math.Round(avg);
        int oldHold = VideoHoldMs;
        int audioShift = 0;
        if (err > 0)
        {
            // Sound ahead: showing frames sooner helps first, then the sound waits.
            int fromHold = Math.Min(VideoHoldMs, err);
            VideoHoldMs -= fromHold;
            audioShift = Math.Min(err - fromHold, MaxAudioDelayStepMs);
        }
        else
        {
            int behind = -err;
            int skip = Math.Min(behind, Math.Max(0, audioSkippableMs));
            audioShift = -skip;
            VideoHoldMs = Math.Min(_holdCapMs, VideoHoldMs + (behind - skip));
        }

        if (audioShift == 0 && VideoHoldMs == oldHold) return null;
        _lastCorrectionMs = nowMs;
        _settleUntilMs = nowMs + SettleMs;
        return new AvCorrection(audioShift, VideoHoldMs);
    }

    /// <summary>No usable audio clock for this frame (no sound, starved, or incomparable clocks).</summary>
    public AvCorrection? NoAudio(long nowMs)
    {
        if (VideoHoldMs == 0 || nowMs - _lastAudioMs < NoAudioReleaseMs) return null;
        VideoHoldMs = 0;
        _sum = 0;
        _n = 0;
        return new AvCorrection(0, 0);
    }

    /// <summary>The decoder could not take a frame while video was held: allow less hold from now on.</summary>
    public void OnDecoderStarved()
    {
        if (VideoHoldMs == 0) return;
        _holdCapMs = Math.Max(0, _holdCapMs - 20);
        VideoHoldMs = Math.Min(VideoHoldMs, _holdCapMs);
    }

    /// <summary>The user moved the offset: forget the running average so the change applies soon.</summary>
    public void OffsetChanged()
    {
        _sum = 0;
        _n = 0;
        _settleUntilMs = long.MinValue / 2;
        _lastCorrectionMs = long.MinValue / 2;
    }

    public void Reset()
    {
        _sum = 0;
        _n = 0;
        VideoHoldMs = 0;
        _holdCapMs = DefaultMaxVideoHoldMs;
        _lastCorrectionMs = long.MinValue / 2;
        _settleUntilMs = long.MinValue / 2;
        _lastAudioMs = long.MinValue / 2;
        LastErrorMs = 0;
    }
}

/// <summary>The manual "Synchronizácia zvuku" offset on the car screen.</summary>
public static class AvSyncOffset
{
    public const int MinMs = -500;
    public const int MaxMs = 500;
    public const int StepMs = 20;

    public static int Clamp(int ms) => Math.Clamp(ms, MinMs, MaxMs);

    /// <summary>Rounds to the slider step and clamps.</summary>
    public static int Snap(double ms) => Clamp((int)Math.Round(ms / StepMs) * StepMs);

    public static string Label(int ms) => ms switch
    {
        0 => "0 ms (automaticky)",
        > 0 => $"+{ms} ms (zvuk neskôr)",
        _ => $"{ms} ms (zvuk skôr)",
    };
}
