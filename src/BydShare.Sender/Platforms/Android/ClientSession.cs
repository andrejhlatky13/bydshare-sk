using System.Net.Sockets;
using BydShare.Core;
using BydShare.Protocol;

namespace BydShare.Sender.Cast;

/// <summary>One receiver connection: handshake, video/audio lifetime, input, app launching, ping handling.</summary>
internal sealed class ClientSession
{

    /// <summary>Browsers decode slower than MediaCodec, so web sessions use a lower bitrate ceiling.</summary>
    public const int WebBitrateCeilingBps = 8_000_000;

    /// <summary>Receivers ping every 2 s; this much silence means the receiver is gone.</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(6);

    private readonly Func<ScreenSize> _phoneScreen;
    private readonly IInputInjector _input;
    private readonly IRemoteControl _remote;
    private readonly ScreenChangeWatcher _screenWatcher;

    public ClientSession(Func<ScreenSize> phoneScreen, IInputInjector input, IRemoteControl remote, ScreenChangeWatcher screenWatcher)
    {
        _phoneScreen = phoneScreen;
        _input = input;
        _remote = remote;
        _screenWatcher = screenWatcher;
    }

    /// <summary>Reads the receiver's Hello over any stream (TCP or WebSocket), before screen-capture consent is needed.</summary>
    public static async Task<(PacketReader Reader, PacketWriter Writer, HelloPayload Hello)> HandshakeAsync(
        Stream stream, CancellationToken ct)
    {
        var reader = new PacketReader(stream);
        var writer = new PacketWriter(stream);
        try
        {
            using var packet = await reader.ReadAsync(ct).ConfigureAwait(false)
                               ?? throw new EndOfStreamException("Client closed before Hello");
            if (packet.Type != PacketType.Hello) throw new InvalidDataException($"Expected Hello, got {packet.Type}");
            var hello = HelloPayload.Parse(packet.Payload);
            if (hello.ProtocolVersion != ProtocolConstants.ProtocolVersion)
                throw new InvalidDataException($"Unsupported protocol version {hello.ProtocolVersion}");
            return (reader, writer, hello);
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    public async Task RunAsync(PacketReader reader, PacketWriter writer, HelloPayload hello, ProjectionContext projection, bool isWeb, CancellationToken ct,
        Action? onActivity = null)
    {
        BydLog.D($"Hello: {hello.ScreenWidth}x{hello.ScreenHeight}@{hello.DensityDpi} codecs=[{string.Join(",", hello.SupportedCodecs)}] audio={hello.WantsAudio}");

        var mime = VideoSizing.ChooseCodec(hello.SupportedCodecs, EncoderCatalog.CanEncode);
        var info = EncoderCatalog.Find(mime) ?? throw new InvalidOperationException($"No encoder for {mime}");
        var phone = _phoneScreen();

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Not disposed on purpose: a late screen-change callback may still reach it after the session ended.
        var reconfigureLock = new SemaphoreSlim(1, 1);
        VideoPipeline? pipeline = null;
        AudioStreamer? audio = null;
        Action? onScreenChanged = null;
        Action? muteChanged = null;
        try
        {
            var (width, height) = EncodeSizeFor(phone, hello, info, mime);
            // The initial bitrate follows the picture size (about 8 Mbps at 720p-class, 12 at 1080p, 16 above).
            pipeline = new VideoPipeline(writer, projection, mime, info, phone.DensityDpi, AppSettings.Quality,
                isWeb ? WebBitrateCeilingBps : null, width * height);
            await pipeline.StartAsync(width, height, phone.Rotation, sessionCts.Token).ConfigureAwait(false);
            await SendAppListAsync(writer, sessionCts.Token).ConfigureAwait(false);

            if (hello.WantsAudio && AppSettings.AudioEnabled)
                audio = AudioStreamer.TryStart(projection.Projection, writer, sessionCts.Token);

            if (audio != null)
            {
                muteChanged = () => PublishStreaming(pipeline, true);
                LocalAudioMuter.Instance.Changed += muteChanged;
                LocalAudioMuter.Instance.SetStreaming(true);
            }
            PublishStreaming(pipeline, audio != null);

            var activePipeline = pipeline;
            onScreenChanged = () => _ = ObserveAsync(Task.Run(() => ReconfigureAsync(activePipeline, hello, info, mime, reconfigureLock, audio != null, sessionCts.Token)));
            _screenWatcher.Changed += onScreenChanged;

            var sendTask = Task.Run(() => activePipeline.Sender.RunAsync(sessionCts.Token), CancellationToken.None);
            var readTask = Task.Run(() => ReadLoopAsync(reader, writer, activePipeline, onActivity, sessionCts.Token), CancellationToken.None);
            var adaptTask = Task.Run(() => activePipeline.AdaptBitrateAsync(sessionCts.Token), CancellationToken.None);

            await Task.WhenAny(sendTask, readTask).ConfigureAwait(false);
            sessionCts.Cancel();
            await SwallowAsync(sendTask).ConfigureAwait(false);
            await SwallowAsync(readTask).ConfigureAwait(false);
            await SwallowAsync(adaptTask).ConfigureAwait(false);
        }
        finally
        {
            if (onScreenChanged != null) _screenWatcher.Changed -= onScreenChanged;
            sessionCts.Cancel();
            await reconfigureLock.WaitAsync().ConfigureAwait(false); // let an in-flight reconfigure finish
            if (muteChanged != null) LocalAudioMuter.Instance.Changed -= muteChanged;
            if (audio != null) LocalAudioMuter.Instance.SetStreaming(false);
            audio?.Dispose();
            BydLog.D($"Session ended (dropped frames: {pipeline?.Sender.DroppedFrames ?? 0})");
            pipeline?.Dispose();
        }
    }

    private (int Width, int Height) EncodeSizeFor(ScreenSize phone, HelloPayload hello, Android.Media.MediaCodecInfo info, string mime) =>
        VideoSizing.Compute(phone.Width, phone.Height, hello.ScreenWidth, hello.ScreenHeight,
            (w, h) => EncoderCatalog.IsSizeSupported(info, mime, w, h));

    /// <summary>Phone rotated or resized: re-plan the encode size and restart the encoder if it changed.</summary>
    private async Task ReconfigureAsync(VideoPipeline pipeline, HelloPayload hello, Android.Media.MediaCodecInfo info,
        string mime, SemaphoreSlim gate, bool hasAudio, CancellationToken ct)
    {
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false)) return;
        try
        {
            if (ct.IsCancellationRequested) return;
            var phone = _phoneScreen();
            var (w, h) = EncodeSizeFor(phone, hello, info, mime);
            if (pipeline.Matches(w, h, phone.Rotation)) return;

            await pipeline.RestartAsync(w, h, phone.Rotation, ct).ConfigureAwait(false);
            PublishStreaming(pipeline, hasAudio);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            BydLog.E("Reconfigure failed", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Fire-and-forget helper: logs instead of leaving a faulted task unobserved.</summary>
    private static async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { BydLog.W($"Background task failed: {ex.Message}"); }
    }

    private static void PublishStreaming(VideoPipeline p, bool audio) =>
        CastStatus.Set(CastState.Streaming,
            $"Zrkadlí sa {p.Width}x{p.Height} ({(p.Mime == Codecs.Hevc ? "HEVC" : "H.264")}){AudioNote(audio)}");

    /// <summary>Tells the user whether the phone itself is silent (otherwise the voice is heard twice).</summary>
    private static string AudioNote(bool audio)
    {
        if (!audio) return "";
        if (!AppSettings.MuteLocalAudio) return " + zvuk (mobil hrá, stlmenie vypnuté)";
        return LocalAudioMuter.Instance.IsMuted ? " + zvuk (mobil je stlmený)" : " + zvuk (mobil zatiaľ nestlmený)";
    }

    private async Task SendAppListAsync(PacketWriter writer, CancellationToken ct)
    {
        var installed = _remote.InstalledPackages(AppCatalog.AllPackages);
        await writer.WriteAsync(PacketType.AppList, new AppListPayload(installed).Serialize(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads receiver packets. Receivers ping every 2 s, so a receiver that sends nothing for
    /// <see cref="IdleTimeout"/> is gone (e.g. the car was switched off) and the session ends.
    /// </summary>
    private async Task ReadLoopAsync(PacketReader reader, PacketWriter writer, VideoPipeline pipeline, Action? onActivity, CancellationToken ct)
    {
        var pongInFlight = new System.Runtime.CompilerServices.StrongBox<int>();
        var watch = new StalenessTracker(IdleTimeout);
        watch.Touch(Environment.TickCount64);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var timer = new Timer(_ =>
        {
            if (!watch.IsStale(Environment.TickCount64)) return;
            BydLog.W("Receiver silent: ending the session");
            try { idle.Cancel(); } catch (ObjectDisposedException) { }
        }, null, 1000, 1000);

        try
        {
            while (!idle.IsCancellationRequested)
            {
                using var packet = await reader.ReadAsync(idle.Token).ConfigureAwait(false);
                if (packet == null) return;
                watch.Touch(Environment.TickCount64);
                onActivity?.Invoke(); // any packet is liveness (also what keeps the arbiter from handing the phone to someone else)

                switch (packet.Type)
                {
                    case PacketType.RequestKeyframe:
                        pipeline.RequestKeyFrame();
                        break;
                    case PacketType.Ping:
                        QueuePong(writer, packet.PtsUs, pongInFlight, idle.Token);
                        break;
                    case PacketType.Touch:
                        Guard("touch", () => _input.OnTouch(TouchPayload.Parse(packet.Payload)));
                        break;
                    case PacketType.Key:
                        Guard("key", () => HandleKey(KeyPayload.Parse(packet.Payload)));
                        break;
                    case PacketType.Text:
                        Guard("text", () => _input.OnText(TextPayload.Parse(packet.Payload)));
                        break;
                    case PacketType.LaunchApp:
                        Guard("launch", () => _remote.LaunchApp(LaunchAppPayload.Parse(packet.Payload).Package));
                        break;
                    case PacketType.Bye:
                        return;
                    default:
                        BydLog.W($"Ignoring packet {packet.Type}");
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (idle.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // idle timeout: just end the session
        }
    }

    /// <summary>
    /// Answers a ping without blocking the read loop: the writer is shared with the video sender, so a Pong can queue
    /// behind a large keyframe on a slow TLS link, and awaiting it here would stop reads (and so liveness) meanwhile.
    /// At most one Pong is outstanding; a ping arriving while one is queued is simply skipped.
    /// </summary>
    private static void QueuePong(PacketWriter writer, long ptsUs, System.Runtime.CompilerServices.StrongBox<int> inFlight, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref inFlight.Value, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await writer.WriteAsync(PacketType.Pong, PacketFlags.None, ptsUs, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false); }
            catch (Exception) { /* the session is ending */ }
            finally { Volatile.Write(ref inFlight.Value, 0); }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Runs a remote command (touch, key, text, launch). A malformed packet or a failing injection must never end
    /// the whole streaming session, so exceptions are logged and the loop carries on.
    /// </summary>
    private static void Guard(string what, Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            BydLog.W($"Remote {what} command failed: {ex.Message}");
        }
    }

    private void HandleKey(KeyPayload key)
    {
        switch (key.Key)
        {
            case KeyCode.VolumeUp: _remote.AdjustVolume(true); break;
            case KeyCode.VolumeDown: _remote.AdjustVolume(false); break;
            default: _input.OnKey(key); break;
        }
    }

    private static async Task SwallowAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { BydLog.W($"Session task ended: {ex.Message}"); }
    }
}
