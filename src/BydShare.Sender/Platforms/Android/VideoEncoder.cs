using System.Buffers;
using Android.Media;
using Android.OS;
using Android.Views;
using BydShare.Core;
using BydShare.Protocol;

namespace BydShare.Sender.Cast;

internal sealed record EncoderOptions(
    string Mime, int Width, int Height, int Bitrate = 12_000_000, int FrameRate = 60, int IFrameIntervalSec = 5);

/// <summary>
/// Hardware MediaCodec encoder fed through an input Surface. <see cref="Start"/> configures and starts the codec
/// (retrying with progressively safer settings, see <see cref="EncoderPlan"/>); output is only drained after
/// <see cref="BeginDrain"/>, so the caller can send Config first. Frames go to <c>onFrame</c> on the drain thread.
/// </summary>
internal sealed class VideoEncoder : IDisposable
{
    private const int AvcProfileHigh = 8; // MediaCodecInfo.CodecProfileLevel.AVCProfileHigh
    private const string MaxFpsToEncoder = "max-fps-to-encoder"; // MediaFormat.KEY_MAX_FPS_TO_ENCODER (hidden constant)

    private readonly EncoderOptions _options;
    private readonly Action<EncodedFrame> _onFrame;
    private MediaCodec? _codec;
    private Thread? _drainThread;
    private volatile bool _stopping;

    public Surface InputSurface { get; private set; } = null!;
    public int FrameRate { get; private set; }

    public VideoEncoder(EncoderOptions options, Action<EncodedFrame> onFrame)
    {
        _options = options;
        _onFrame = onFrame;
    }

    /// <summary>Configures and starts the codec. Throws only when every fallback configuration failed.</summary>
    public void Start()
    {
        var info = EncoderCatalog.Find(_options.Mime)
                   ?? throw new InvalidOperationException($"No encoder for {_options.Mime}");
        FrameRate = Math.Min(_options.FrameRate, EncoderCatalog.PickFrameRate(info, _options.Mime, _options.Width, _options.Height));

        bool profileSupported = _options.Mime == Codecs.Avc && EncoderCatalog.SupportsProfile(info, _options.Mime, AvcProfileHigh);
        Exception? last = null;
        foreach (var attempt in EncoderPlan.Attempts(profileSupported))
        {
            var codec = MediaCodec.CreateByCodecName(info.Name!)!;
            try
            {
                codec.Configure(BuildFormat(info, attempt), null, null, MediaCodecConfigFlags.Encode);
                InputSurface = codec.CreateInputSurface()!;
                codec.Start();
                _codec = codec;
                BydLog.D($"Encoder {info.Name} {_options.Mime} {_options.Width}x{_options.Height} @{FrameRate} " +
                         $"{_options.Bitrate / 1000} kbps (profile={attempt.UseProfile}, extras={attempt.UseLowLatencyExtras})");
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                BydLog.W($"Encoder configure attempt failed ({attempt}): {ex.Message}");
                try { codec.Release(); } catch (Exception) { /* already unusable */ }
                try { InputSurface?.Release(); } catch (Exception) { /* not created */ }
                InputSurface = null!;
            }
        }
        throw new InvalidOperationException("The encoder could not be configured", last);
    }

    /// <summary>Starts draining encoded output (call after Config has been sent).</summary>
    public void BeginDrain()
    {
        if (_codec == null || _drainThread != null) return;
        _drainThread = new Thread(DrainLoop) { IsBackground = true, Name = "BydShare.EncoderDrain" };
        _drainThread.Start();
    }

    private MediaFormat BuildFormat(MediaCodecInfo info, EncoderAttempt attempt)
    {
        var format = MediaFormat.CreateVideoFormat(_options.Mime, _options.Width, _options.Height);
        format.SetInteger(MediaFormat.KeyColorFormat, (int)MediaCodecCapabilities.Formatsurface);
        format.SetInteger(MediaFormat.KeyBitRate, _options.Bitrate);
        format.SetInteger(MediaFormat.KeyFrameRate, FrameRate);
        format.SetInteger(MediaFormat.KeyIFrameInterval, _options.IFrameIntervalSec);
        // KEY_FRAME_RATE is only a rate-control hint: a 120 Hz phone still feeds the encoder 120 fps,
        // which wastes bandwidth and makes receivers drop frames (measured 117 fps on a real device).
        // "max-fps-to-encoder" (Android 10+, same key scrcpy uses) makes the surface input drop the excess.
        format.SetFloat(MaxFpsToEncoder, FrameRate);

        if (attempt.UseLowLatencyExtras)
        {
            // CBR only when supported: some encoders throw in configure() otherwise.
            format.SetInteger(MediaFormat.KeyBitrateMode,
                EncoderPlan.ChooseBitrateMode(EncoderCatalog.SupportsBitrateMode(info, _options.Mime, EncoderPlan.BitrateModeCbr)));
            format.SetInteger(MediaFormat.KeyPriority, 0); // real-time
            format.SetLong(MediaFormat.KeyRepeatPreviousFrameAfter, 100_000); // re-emit static screens
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                format.SetInteger(MediaFormat.KeyLatency, 1);
        }
        if (attempt.UseProfile) format.SetInteger(MediaFormat.KeyProfile, AvcProfileHigh);
        return format;
    }

    public void RequestKeyFrame()
    {
        try
        {
            using var b = new Bundle();
            b.PutInt(MediaCodec.ParameterKeyRequestSyncFrame, 0);
            _codec?.SetParameters(b);
        }
        catch (Exception ex) { BydLog.W($"RequestKeyFrame failed: {ex.Message}"); }
    }

    /// <summary>Applies a new target bitrate (adaptive bitrate).</summary>
    public void SetBitrate(int bitsPerSecond)
    {
        try
        {
            using var b = new Bundle();
            b.PutInt(MediaCodec.ParameterKeyVideoBitrate, bitsPerSecond);
            _codec?.SetParameters(b);
        }
        catch (Exception ex) { BydLog.W($"SetBitrate failed: {ex.Message}"); }
    }

    private void DrainLoop()
    {
        var codec = _codec!;
        using var info = new MediaCodec.BufferInfo();
        try
        {
            while (!_stopping)
            {
                int index = codec.DequeueOutputBuffer(info, 10_000);
                if (index < 0) continue; // try-again / format-changed / buffers-changed: nothing to do

                try
                {
                    if (info.Size > 0) EmitFrame(codec, index, info);
                }
                finally
                {
                    codec.ReleaseOutputBuffer(index, false);
                }

                if ((info.Flags & MediaCodecBufferFlags.EndOfStream) != 0) break;
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) BydLog.E("Encoder drain loop failed", ex);
        }
    }

    private void EmitFrame(MediaCodec codec, int index, MediaCodec.BufferInfo info)
    {
        using var buffer = codec.GetOutputBuffer(index)!;
        var data = ArrayPool<byte>.Shared.Rent(info.Size);
        buffer.Position(info.Offset);
        buffer.Limit(info.Offset + info.Size);
        buffer.Get(data, 0, info.Size);

        var flags = PacketFlags.None;
        if ((info.Flags & MediaCodecBufferFlags.CodecConfig) != 0) flags |= PacketFlags.CodecConfig;
        if ((info.Flags & MediaCodecBufferFlags.KeyFrame) != 0) flags |= PacketFlags.KeyFrame;

        _onFrame(new EncodedFrame(data, info.Size, info.PresentationTimeUs, flags));
    }

    public void Dispose()
    {
        _stopping = true;
        _drainThread?.Join(1000);
        _drainThread = null;

        var codec = _codec;
        _codec = null;
        if (codec != null)
        {
            try { codec.Stop(); } catch (Exception ex) { BydLog.W($"Encoder stop failed: {ex.Message}"); }
            codec.Release();
            codec.Dispose();
        }
        if (InputSurface != null)
        {
            InputSurface.Release();
            InputSurface.Dispose();
        }
    }
}
