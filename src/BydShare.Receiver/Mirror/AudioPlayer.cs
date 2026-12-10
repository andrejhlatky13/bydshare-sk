using System.Buffers;
using Android.Media;
using Android.Runtime;
using BydShare.Core;
using BydShare.Protocol;

namespace BydShare.Receiver.Mirror;

/// <summary>
/// Plays the PCM16 48 kHz stereo audio stream with a low-latency AudioTrack fed from a small
/// <see cref="JitterBuffer"/> (about 50 ms target, bounded at 150 ms plus any deliberate A/V-sync delay).
/// Remembers the phone's capture timestamp of every written frame, so <see cref="HeardPtsUs"/> can tell which
/// moment of the phone's timeline is coming out of the car's speakers right now (AudioTrack.getTimestamp).
/// </summary>
internal sealed class AudioPlayer : IDisposable
{
    private const int BaseTargetMs = 50;
    private const int BaseMaxMs = 150;
    private const int MaxExtraDelayMs = 700;
    private const int SkipSafetyMs = 20;          // never skip the last bit of queued sound
    private const long TimestampRefreshNs = 200_000_000; // getTimestamp is not meant to be polled per frame
    private const long StaleAudioNs = 300_000_000;       // nothing arrived for this long: no audio clock

    private static readonly int Rate = ProtocolConstants.AudioSampleRate;

    private readonly AudioTrack _track;
    private readonly JitterBuffer _buffer = new(
        ProtocolConstants.AudioBytesPerMs, targetMs: BaseTargetMs, maxMs: BaseMaxMs,
        discard: static b => ArrayPool<byte>.Shared.Return(b));
    private readonly AudioPtsMap _map = new(ProtocolConstants.AudioSampleRate);
    private readonly SemaphoreSlim _signal = new(0);
    private readonly Thread _thread;
    private readonly AudioTimestamp _ts = new();
    private readonly object _clockLock = new();
    private readonly byte[] _silence = new byte[ProtocolConstants.AudioChunkBytes];
    private long _tsFrame = -1, _tsNanos, _tsReadAt;
    private long _lastPushNs;
    private int _pendingSilenceFrames;
    private int _extraDelayMs;
    private volatile bool _stopping;

    public AudioPlayer()
    {
        int rate = Rate;
        int minBuffer = AudioTrack.GetMinBufferSize(rate, ChannelOut.Stereo, Encoding.Pcm16bit);
        int bufferBytes = Math.Max(minBuffer, ProtocolConstants.AudioChunkBytes * 4);

        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            var attributes = new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!;
            var format = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(rate)!
                .SetChannelMask(ChannelOut.Stereo)!
                .Build()!;
            var builder = new AudioTrack.Builder()
                .SetAudioAttributes(attributes)!
                .SetAudioFormat(format)!
                .SetBufferSizeInBytes(bufferBytes)!
                .SetTransferMode(AudioTrackMode.Stream)!;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                builder.SetPerformanceMode(AudioTrackPerformanceMode.LowLatency);
            _track = builder.Build();
        }
        else
        {
#pragma warning disable CA1422 // the Builder only exists from Android 6; this constructor is the only way on 5.x
            _track = new AudioTrack(Android.Media.Stream.Music, rate, ChannelOut.Stereo, Encoding.Pcm16bit, bufferBytes, AudioTrackMode.Stream);
#pragma warning restore CA1422
        }
        _track.Play();
        _thread = new Thread(PlayLoop) { IsBackground = true, Name = "BydShare.AudioPlay" };
        _thread.Start();
    }

    public int BufferedMs => _buffer.BufferedMs;

    /// <summary>Deliberate delay currently added for A/V sync (ms).</summary>
    public int ExtraDelayMs => Volatile.Read(ref _extraDelayMs);

    /// <summary>How much queued sound could be skipped right now without running dry.</summary>
    public int SkippableMs => Math.Max(0, _buffer.BufferedMs - SkipSafetyMs);

    /// <summary>Copies the payload into a pooled chunk and queues it with the phone's capture time.</summary>
    public void Push(ReadOnlySpan<byte> pcm, long ptsUs)
    {
        if (_stopping || pcm.IsEmpty) return;
        var chunk = ArrayPool<byte>.Shared.Rent(pcm.Length);
        pcm.CopyTo(chunk);
        _buffer.Push(chunk, pcm.Length, ptsUs);
        Volatile.Write(ref _lastPushNs, Java.Lang.JavaSystem.NanoTime());
        _signal.Release();
    }

    /// <summary>
    /// A/V sync: positive = delay the sound by this many ms (silence is inserted and the jitter buffer keeps the
    /// extra); negative = skip that much queued sound.
    /// </summary>
    public void Shift(int ms)
    {
        if (ms == 0 || _stopping) return;
        int extra = Volatile.Read(ref _extraDelayMs);
        if (ms > 0)
        {
            ms = Math.Min(ms, MaxExtraDelayMs - extra);
            if (ms <= 0) return;
            extra += ms;
            Interlocked.Add(ref _pendingSilenceFrames, ms * Rate / 1000);
        }
        else
        {
            int skipped = _buffer.DropMs(Math.Min(-ms, SkippableMs));
            extra = Math.Max(0, extra - skipped);
            ms = -skipped;
        }
        Volatile.Write(ref _extraDelayMs, extra);
        _buffer.SetTarget(BaseTargetMs + extra, BaseMaxMs + extra);
        BydLog.D($"A/V sync: sound {(ms > 0 ? "delayed" : "advanced")} {Math.Abs(ms)} ms (extra delay now {extra} ms)");
        _signal.Release();
    }

    /// <summary>Takes back every deliberate delay (A/V sync switched off): the sound plays as soon as it arrives again.</summary>
    public void ResetDelay()
    {
        if (Volatile.Read(ref _extraDelayMs) == 0) return;
        Volatile.Write(ref _extraDelayMs, 0);
        _buffer.SetTarget(BaseTargetMs, BaseMaxMs);
        _buffer.DropMs(Math.Max(0, _buffer.BufferedMs - BaseTargetMs));
    }

    /// <summary>
    /// Phone capture time (µs) of the sound that will be coming out of the speakers at <paramref name="atNanos"/>
    /// (System.nanoTime base), or null when there is no reliable audio clock (not started, starved, no sound).
    /// </summary>
    public long? HeardPtsUs(long atNanos)
    {
        if (_stopping) return null;
        long now = Java.Lang.JavaSystem.NanoTime();
        if (now - Volatile.Read(ref _lastPushNs) > StaleAudioNs) return null;

        long frame;
        lock (_clockLock)
        {
            if (_tsFrame < 0 || now - _tsReadAt > TimestampRefreshNs)
            {
                try
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(19) && _track.GetTimestamp(_ts))
                    {
                        _tsFrame = _ts.FramePosition;
                        _tsNanos = _ts.NanoTime;
                    }
                }
                catch (Exception) { /* keep the previous one */ }
                _tsReadAt = now;
            }
            if (_tsFrame < 0) return null; // the track has not reported a presentation timestamp yet
            frame = _tsFrame + (atNanos - _tsNanos) * Rate / 1_000_000_000L;
        }
        return _map.PtsAt(frame); // null when that frame has not been written (starved)
    }

    private void PlayLoop()
    {
        try
        {
            while (!_stopping)
            {
                int silence = Interlocked.Exchange(ref _pendingSilenceFrames, 0);
                while (silence > 0 && !_stopping)
                {
                    int frames = Math.Min(silence, _silence.Length / ProtocolConstants.AudioFrameBytes);
                    _track.Write(_silence, 0, frames * ProtocolConstants.AudioFrameBytes);
                    _map.AddSilence(frames);
                    silence -= frames;
                }

                if (_buffer.TryPop(out var data, out var length, out var ptsUs))
                {
                    _map.AddChunk(ptsUs, length / ProtocolConstants.AudioFrameBytes);
                    _track.Write(data, 0, length);
                    ArrayPool<byte>.Shared.Return(data);
                }
                else
                {
                    _signal.Wait(10);
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) BydLog.E("Audio playback loop failed", ex);
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _signal.Release();
        _thread.Join(1000);
        try { _track.Stop(); } catch (Exception ex) { BydLog.W($"AudioTrack stop failed: {ex.Message}"); }
        _track.Release();
        _track.Dispose();
        _buffer.Clear();
        _ts.Dispose();
    }
}
