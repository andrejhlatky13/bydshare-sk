using Android.Media;
using Android.Views;
using BydShare.Core;

namespace BydShare.Receiver.Mirror;

/// <summary>
/// Low-latency hardware decoder rendering straight onto a Surface. Each decoded frame is shown at once, unless the
/// optional <c>schedule</c> callback (A/V sync) returns a later System.nanoTime() at which it should appear; the
/// frame is then handed to the surface with that timestamp (MediaCodec.releaseOutputBuffer(index, renderTimestampNs)).
/// </summary>
internal sealed class VideoDecoder : IDisposable
{
    private const long InputTimeoutUs = 15_000;

    private readonly MediaCodec _codec;
    private readonly Thread _outputThread;
    private volatile bool _stopping;
    private long _framesRendered;
    private const int Ring = 64;
    private readonly long[] _inPts = new long[Ring];
    private readonly long[] _inTicks = new long[Ring];
    private readonly ExponentialAverage _decodeMs = new(0.2);
    private long _fed;

    public long FramesRendered => Interlocked.Read(ref _framesRendered);

    /// <summary>Smoothed time from queueing a frame until it is rendered (ms).</summary>
    public double DecodeMs => _decodeMs.Value;

    private readonly Func<long, long>? _schedule;

    public VideoDecoder(string mime, int width, int height, Surface surface, Func<long, long>? schedule = null)
    {
        _schedule = schedule;
        var format = MediaFormat.CreateVideoFormat(mime, width, height);
        // Large IDR frames must fit the input buffer or they are dropped forever.
        format.SetInteger(MediaFormat.KeyMaxInputSize, Math.Max(width * height * 3 / 2, 2 * 1024 * 1024));
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            format.SetInteger(MediaFormat.KeyPriority, 0);
            format.SetInteger(MediaFormat.KeyOperatingRate, short.MaxValue);
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            format.SetInteger(MediaFormat.KeyLowLatency, 1);
        TrySetVendorLowLatency(format);

        _codec = MediaCodec.CreateDecoderByType(mime)!;
        try
        {
            _codec.Configure(format, surface, null, 0);
            _codec.Start();
        }
        catch
        {
            _codec.Release();
            throw;
        }
        BydLog.D($"Decoder {_codec.Name} {mime} {width}x{height}");

        _outputThread = new Thread(OutputLoop) { IsBackground = true, Name = "BydShare.DecoderOutput" };
        _outputThread.Start();
    }

    private static void TrySetVendorLowLatency(MediaFormat format)
    {
        // Vendor-specific hints; harmless if the codec does not know them.
        foreach (var key in new[] { "vendor.low-latency.enable", "vendor.qti-ext-dec-low-latency.enable", "vendor.rtc-ext-dec-low-latency.enable" })
        {
            try { format.SetInteger(key, 1); }
            catch (Exception ex) { BydLog.W($"Vendor key {key} rejected: {ex.Message}"); }
        }
    }

    /// <summary>Queues one access unit. Returns false if it had to be dropped (no free input buffer).</summary>
    public bool Feed(byte[] data, int length, long ptsUs, bool isCodecConfig, bool isKeyFrame)
    {
        if (_stopping) return false;
        try
        {
            int index = _codec.DequeueInputBuffer(InputTimeoutUs);
            if (index < 0) return false;

            using var input = _codec.GetInputBuffer(index)!;
            if (length > input.Capacity())
            {
                _codec.QueueInputBuffer(index, 0, 0, ptsUs, 0);
                return false;
            }
            input.Clear();
            input.Put(data, 0, length);

            var flags = MediaCodecBufferFlags.None;
            if (isCodecConfig) flags |= MediaCodecBufferFlags.CodecConfig;
            if (isKeyFrame) flags |= MediaCodecBufferFlags.KeyFrame;
            if (!isCodecConfig)
            {
                int slot = (int)(_fed++ % Ring);
                _inPts[slot] = ptsUs;
                _inTicks[slot] = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            _codec.QueueInputBuffer(index, 0, length, ptsUs, flags);
            return true;
        }
        catch (Exception ex) when (ex is Java.Lang.IllegalStateException or Java.Lang.IllegalArgumentException)
        {
            BydLog.W($"Feed failed: {ex.Message}");
            return false;
        }
    }

    private void OutputLoop()
    {
        using var info = new MediaCodec.BufferInfo();
        try
        {
            while (!_stopping)
            {
                int index = _codec.DequeueOutputBuffer(info, 10_000);
                if (index < 0) continue;
                RecordDecodeTime(info.PresentationTimeUs);
                long renderAtNs = 0;
                try { renderAtNs = _schedule?.Invoke(info.PresentationTimeUs) ?? 0; }
                catch (Exception ex) { BydLog.W($"A/V sync schedule failed: {ex.Message}"); }
                if (renderAtNs > 0) _codec.ReleaseOutputBuffer(index, renderAtNs);
                else _codec.ReleaseOutputBuffer(index, true);
                Interlocked.Increment(ref _framesRendered);
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) BydLog.E("Decoder output loop failed", ex);
        }
    }

    private void RecordDecodeTime(long ptsUs)
    {
        for (int i = 0; i < Ring; i++)
        {
            if (_inTicks[i] == 0 || _inPts[i] != ptsUs) continue;
            _decodeMs.Add((System.Diagnostics.Stopwatch.GetTimestamp() - _inTicks[i]) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            _inTicks[i] = 0;
            return;
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _outputThread.Join(1000);
        try { _codec.Stop(); } catch (Exception ex) { BydLog.W($"Decoder stop failed: {ex.Message}"); }
        _codec.Release();
        _codec.Dispose();
    }
}
