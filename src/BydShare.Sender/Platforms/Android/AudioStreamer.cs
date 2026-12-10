using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using Android;
using Android.Content.PM;
using Android.Media;
using Android.Media.Projection;
using BydShare.Protocol;

namespace BydShare.Sender.Cast;

/// <summary>
/// Captures the phone's playback audio (media / game / unknown usages) as 48 kHz stereo PCM16 in 10 ms chunks
/// and streams them as Audio packets. The send queue is bounded: when the network is behind, the oldest
/// chunks are dropped so audio latency stays bounded.
///
/// Timestamps: each chunk's PTS is the CLOCK_MONOTONIC time (µs) its first sample was captured, taken from
/// AudioRecord.getTimestamp (the same clock the video encoder stamps frames with, as scrcpy does), plus the phone's
/// own output latency (see <see cref="OutputLatencyProbe"/>). The car uses it to line the sound up with the picture.
/// </summary>
internal sealed class AudioStreamer : IDisposable
{
    private const int QueueCapacity = 20; // 200 ms
    private static readonly TimeSpan LatencyRefresh = TimeSpan.FromSeconds(60); // e.g. Bluetooth connected mid-session (each probe creates a short-lived AudioTrack)

    private readonly AudioRecord _record;
    private readonly PacketWriter _writer;
    private readonly Channel<AudioChunk> _queue;
    private readonly CancellationTokenSource _cts;
    private readonly Thread _captureThread;
    private readonly Task _sendTask;
    private volatile bool _stopping;

    private readonly record struct AudioChunk(byte[] Buffer, int Length, long PtsUs);

    private AudioStreamer(AudioRecord record, PacketWriter writer, CancellationToken ct)
    {
        _record = record;
        _writer = writer;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _queue = Channel.CreateBounded<AudioChunk>(
            new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true },
            dropped => ArrayPool<byte>.Shared.Return(dropped.Buffer));

        _record.StartRecording();
        _captureThread = new Thread(CaptureLoop) { IsBackground = true, Name = "BydShare.AudioCapture" };
        _captureThread.Start();
        _sendTask = Task.Run(() => SendLoopAsync(_cts.Token), CancellationToken.None);
    }

    /// <summary>Returns null (video-only) when permission is missing or the capture cannot start.</summary>
    public static AudioStreamer? TryStart(MediaProjection projection, PacketWriter writer, CancellationToken ct)
    {
        try
        {
            var context = Android.App.Application.Context;
            if (context.CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            {
                BydLog.W("RECORD_AUDIO not granted: streaming video only");
                return null;
            }

            var capture = new AudioPlaybackCaptureConfiguration.Builder(projection)
                .AddMatchingUsage(AudioUsageKind.Media)!
                .AddMatchingUsage(AudioUsageKind.Game)!
                .AddMatchingUsage(AudioUsageKind.Unknown)!
                .Build()!;
            var format = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(ProtocolConstants.AudioSampleRate)!
                .SetChannelMask(ChannelOut.Stereo)!
                .Build()!;
            int minBuffer = AudioRecord.GetMinBufferSize(ProtocolConstants.AudioSampleRate, ChannelIn.Stereo, Encoding.Pcm16bit);
            var record = new AudioRecord.Builder()
                .SetAudioPlaybackCaptureConfig(capture)!
                .SetAudioFormat(format)!
                .SetBufferSizeInBytes(Math.Max(minBuffer, ProtocolConstants.AudioChunkBytes * 8))!
                .Build()!;
            return new AudioStreamer(record, writer, ct);
        }
        catch (Exception ex)
        {
            BydLog.E("Audio capture unavailable", ex);
            return null;
        }
    }

    private void CaptureLoop()
    {
        var timestamp = new AudioTimestamp();
        long framesRead = 0;
        long outputLatencyUs = 0;
        long nextLatencyCheck = 0;
        try
        {
            while (!_stopping)
            {
                var buffer = ArrayPool<byte>.Shared.Rent(ProtocolConstants.AudioChunkBytes);
                int read = ReadFully(buffer);
                if (read <= 0)
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                    if (_stopping) break;
                    continue;
                }
                int frames = read / ProtocolConstants.AudioFrameBytes;
                long ptsUs = CapturePtsUs(timestamp, framesRead, frames);
                framesRead += frames;

                if (Environment.TickCount64 >= nextLatencyCheck)
                {
                    nextLatencyCheck = Environment.TickCount64 + (long)LatencyRefresh.TotalMilliseconds;
                    if (OutputLatencyProbe.MeasureMs() is { } ms && ms * 1000L != outputLatencyUs)
                    {
                        outputLatencyUs = ms * 1000L;
                        BydLog.D($"Phone output latency {ms} ms (added to audio timestamps)");
                    }
                }
                ptsUs += outputLatencyUs;
                if (!_queue.Writer.TryWrite(new AudioChunk(buffer, read, ptsUs)))
                    ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) BydLog.E("Audio capture loop failed", ex);
        }
    }

    /// <summary>Capture time of the chunk's first frame on CLOCK_MONOTONIC (µs).</summary>
    private long CapturePtsUs(AudioTimestamp timestamp, long framesRead, int frames)
    {
        const long rate = ProtocolConstants.AudioSampleRate;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24) &&
                (int)_record.GetTimestamp(timestamp, AudioTimebase.Monotonic) == 0 /* SUCCESS */ &&
                timestamp.NanoTime > 0)
            {
                return timestamp.NanoTime / 1000 + (framesRead - timestamp.FramePosition) * 1_000_000L / rate;
            }
        }
        catch (Exception) { /* fall back below */ }
        // The chunk just finished arriving: its first frame was captured one chunk ago.
        return Java.Lang.JavaSystem.NanoTime() / 1000 - frames * 1_000_000L / rate;
    }

    private int ReadFully(byte[] buffer)
    {
        int total = 0;
        while (total < ProtocolConstants.AudioChunkBytes && !_stopping)
        {
            int n = _record.Read(buffer, total, ProtocolConstants.AudioChunkBytes - total);
            if (n < 0) return n;
            total += n;
        }
        return total;
    }

    private async Task SendLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var chunk in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await _writer.WriteAsync(PacketType.Audio, PacketFlags.None, chunk.PtsUs,
                        chunk.Buffer.AsMemory(0, chunk.Length), ct).ConfigureAwait(false);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(chunk.Buffer);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { BydLog.W($"Audio send ended: {ex.Message}"); }
    }

    public void Dispose()
    {
        _stopping = true;
        _cts.Cancel();
        try { _record.Stop(); } catch (Exception ex) { BydLog.W($"AudioRecord stop failed: {ex.Message}"); }
        _captureThread.Join(1000);
        _queue.Writer.TryComplete();
        try { _sendTask.Wait(1000); } catch (Exception) { /* cancelled */ }
        while (_queue.Reader.TryRead(out var c)) ArrayPool<byte>.Shared.Return(c.Buffer);
        _record.Release();
        _record.Dispose();
        _cts.Dispose();
    }
}
