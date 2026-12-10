using System.Diagnostics;
using System.Net.Sockets;
using Android.Views;
using BydShare.Core;
using BydShare.Protocol;
using BydShare.Receiver.Controls;

namespace BydShare.Receiver.Mirror;

/// <summary>Busy: the phone is already mirroring to another screen; the user can tap to take over.</summary>
public enum ConnectionState { Idle, Connecting, Streaming, Reconnecting, Busy }

public readonly record struct MirrorStats(
    int RttMs, double Fps, int BitrateKbps, long DroppedFrames, int Width, int Height, string Codec, int AudioBufferMs, double DecodeMs,
    int AvErrorMs = 0, int AudioDelayMs = 0, int VideoHoldMs = 0);

/// <summary>
/// Connects to the phone, receives video/audio and renders them; sends touch and key input. Reconnects forever
/// with capped backoff until cancelled. Targets come from an <see cref="ITargetProvider"/> (auto or manual).
/// Events fire on background threads.
/// </summary>
public sealed class MirrorClient : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(6);

    /// <summary>While the phone is busy with another screen, knock slowly (it would only answer Busy again).</summary>
    private static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(5);

    private readonly ISurfaceHost _surfaceHost;
    private readonly Func<ScreenInfo> _screen;
    private readonly IReadOnlyList<string> _codecs;
    private readonly BackoffPolicy _backoff = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5));
    private readonly object _gate = new();

    private VideoDecoder? _decoder;
    private ConfigPayload? _config;
    private byte[]? _csd;
    private PacketWriter? _writer;
    private InputSender? _input;
    private AudioPlayer? _audio;
    private volatile AudioPlayer? _audioClock; // read by the decoder thread without taking _gate
    private readonly AvSyncController _sync = new();

    /// <summary>A frame released now appears on the panel roughly one composition later.</summary>
    private const long DisplayLatencyNs = 20_000_000;
    private readonly KeyFrameGate _keyGate = new();
    private readonly StalenessTracker _silence = new(SilenceLimit);
    private int _rttMs = -1;
    private int _takeover;
    private volatile bool _busySeen;
    private volatile bool _busyShown; // the Busy screen is up: do not flicker it back to "connecting" on every slow retry
    private TaskCompletionSource _wake = NewWake();
    private StatsCalculator _stats = new();
    private long _bytesReceived;
    private long _droppedFrames;

    public event Action<ConnectionState, string>? StateChanged;
    public event Action<int, int>? VideoSizeChanged;
    public event Action<MirrorStats>? StatsUpdated;

    /// <summary>The phone reported which known apps are installed (for the quick-launch dock).</summary>
    public event Action<IReadOnlyList<ResolvedApp>>? AppsAvailable;

    public MirrorClient(ISurfaceHost surfaceHost, Func<ScreenInfo> screen)
    {
        _surfaceHost = surfaceHost;
        _screen = screen;
        _codecs = DecoderCatalog.SupportedMimes();
        _surfaceHost.SurfaceChanged += OnSurfaceChanged;
    }

    /// <summary>The user chose to show here: the next Hello asks the phone to replace the receiver it is serving, and we reconnect now.</summary>
    public void RequestTakeover()
    {
        Volatile.Write(ref _takeover, 1);
        _busyShown = false;
        SetState(ConnectionState.Connecting, "Pripájam sa k mobilu…");
        WakeUp();
    }

    /// <summary>Cuts the current reconnect wait short (e.g. a Wi-Fi network just became available).</summary>
    public void WakeUp() => _wake.TrySetResult();

    public void SendTouch(TouchPayload touch) => _input?.SendTouch(touch);

    public void SendKey(KeyCode key) => _input?.SendKey(new KeyPayload(key));

    public void SendText(string text) => _input?.SendText(new TextPayload(text));

    public void SendLaunchApp(string package) => _input?.SendLaunchApp(new LaunchAppPayload(package));

    public async Task RunAsync(ITargetProvider provider, CancellationToken ct)
    {
        _backoff.Reset();
        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            bool streamed = false;
            _busySeen = false;
            try
            {
                if (!_busyShown) SetState(ConnectionState.Connecting, "Hľadám mobil…");
                var targets = await provider.GetTargetsAsync(attempt, ct).ConfigureAwait(false);
                foreach (var target in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!_busyShown) SetState(ConnectionState.Connecting, $"Pripájam sa k {target}…");
                    streamed = await TryConnectAsync(target, ct).ConfigureAwait(false);
                    if (streamed) { provider.OnConnected(target); break; }
                    if (_busySeen) break; // the phone answered: no point trying other addresses
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                BydLog.W($"Connect cycle failed: {ex.Message}");
            }
            if (ct.IsCancellationRequested) break;

            if (streamed) { _backoff.Reset(); attempt = 0; }
            else attempt++;

            if (!_busySeen) _busyShown = false;
            if (_busySeen)
            {
                // Busy is not a failure: keep the "showing elsewhere" screen (with its takeover button) and retry slowly.
                if (!await WaitBeforeRetryAsync(BusyRetry, ct).ConfigureAwait(false)) break;
                continue;
            }
            SetState(ConnectionState.Reconnecting, "Čakám na mobil…");
            if (!await WaitBeforeRetryAsync(_backoff.Next(), ct).ConfigureAwait(false)) break;
        }
        SetState(ConnectionState.Idle, "Nepripojené");
    }

    private async Task<bool> TryConnectAsync(Endpoint target, CancellationToken ct)
    {
        try
        {
            return await ConnectOnceAsync(target.Host, target.Port, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            BydLog.W($"Connection to {target} failed: {ex.Message}");
            return false;
        }
    }

    /// <returns>false when cancelled.</returns>
    private async Task<bool> WaitBeforeRetryAsync(TimeSpan delay, CancellationToken ct)
    {
        var wake = _wake = NewWake();
        try
        {
            var winner = await Task.WhenAny(Task.Delay(delay, ct), wake.Task).ConfigureAwait(false);
            if (winner == wake.Task) _backoff.Reset();
            return !ct.IsCancellationRequested;
        }
        catch (OperationCanceledException) { return false; }
    }

    /// <returns>true if a Config was received (i.e. the stream actually started).</returns>
    private async Task<bool> ConnectOnceAsync(string host, int port, CancellationToken ct)
    {
        using var tcp = new TcpClient { NoDelay = true, ReceiveBufferSize = 512 * 1024 };
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(ConnectTimeout);
            await tcp.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);
        }

        using var stream = tcp.GetStream();
        var reader = new PacketReader(stream);
        using var writer = new PacketWriter(stream);
        _writer = writer;

        var screen = _screen();
        // The Hello size is the box the phone fits its picture into (see ResolutionPolicy), not just our screen.
        var (boxWidth, boxHeight) = ResolutionPolicy.TargetBox(ReceiverSettings.Resolution, screen.Width, screen.Height);
        var hello = new HelloPayload(ProtocolConstants.ProtocolVersion, boxWidth, boxHeight, screen.DensityDpi,
            _codecs, ReceiverSettings.AudioEnabled, Takeover: Interlocked.Exchange(ref _takeover, 0) == 1);
        await writer.WriteAsync(PacketType.Hello, hello.Serialize(), ct).ConfigureAwait(false);
        if (!_busyShown) SetState(ConnectionState.Connecting, "Čakám na súhlas v mobile – ťukni na upozornenie v mobile");

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pingTask = Task.Run(() => PingLoopAsync(writer, sessionCts.Token), CancellationToken.None);
        _silence.Touch(Environment.TickCount64);
        var watchdogTask = Task.Run(() => WatchSilenceAsync(sessionCts), CancellationToken.None);
        _input = new InputSender(writer, sessionCts.Token);
        _stats = new StatsCalculator();
        lock (_sync) _sync.Reset();
        Interlocked.Exchange(ref _bytesReceived, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
        bool streamed = false;
        try
        {
            while (true)
            {
                using var packet = await reader.ReadAsync(sessionCts.Token).ConfigureAwait(false);
                if (packet == null) break;
                _silence.Touch(Environment.TickCount64); // any packet proves the phone is alive
                if (packet.Type == PacketType.Config) streamed = true;
                if (!Handle(packet)) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // the phone went silent (watchdog): treat as a dropped connection and reconnect
        }
        finally
        {
            sessionCts.Cancel();
            _silence.Stop();
            try { await watchdogTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _input?.Dispose();
            _input = null;
            try { await pingTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            catch (Exception ex) { BydLog.W($"Ping loop ended: {ex.Message}"); }

            _writer = null;
            lock (_gate)
            {
                DisposeDecoder();
                _config = null;
                _csd = null;
                _audioClock = null;
                _audio?.Dispose();
                _audio = null;
            }
            if (ct.IsCancellationRequested) await TrySendByeAsync(writer).ConfigureAwait(false);
        }
        return streamed;
    }

    /// <returns>false to end the session.</returns>
    private bool Handle(Packet packet)
    {
        switch (packet.Type)
        {
            case PacketType.Config:
                OnConfig(ConfigPayload.Parse(packet.Payload));
                return true;
            case PacketType.Video:
                OnVideo(packet);
                return true;
            case PacketType.AppList:
                AppsAvailable?.Invoke(AppCatalog.Resolve(AppListPayload.Parse(packet.Payload).Packages));
                return true;
            case PacketType.Audio:
                OnAudio(packet);
                return true;
            case PacketType.Pong:
                Volatile.Write(ref _rttMs, (int)Math.Max(0, (NowUs() - packet.PtsUs) / 1000));
                return true;
            case PacketType.Busy:
                _busySeen = true;
                _busyShown = true;
                SetState(ConnectionState.Busy, "Mobil sa zobrazuje na inej obrazovke");
                return false;
            case PacketType.Bye:
                return false;
            default:
                return true;
        }
    }

    private void OnAudio(Packet packet)
    {
        if (!ReceiverSettings.AudioEnabled) return;
        lock (_gate)
        {
            try
            {
                if (_audio == null)
                {
                    _audio = new AudioPlayer();
                    _audioClock = _audio;
                    lock (_sync) _sync.Reset();
                }
            }
            catch (Exception ex)
            {
                BydLog.E("AudioTrack creation failed", ex);
                return;
            }
            _audio.Push(packet.Payload, packet.PtsUs);
        }
    }

    private void OnConfig(ConfigPayload config)
    {
        BydLog.D($"Config {config.CodecMime} {config.Width}x{config.Height} rot={config.Rotation}");
        lock (_gate)
        {
            DisposeDecoder();
            _config = config;
            _csd = null;
            _keyGate.Reset();
            if (_surfaceHost.Surface is { IsValid: true } surface) TryCreateDecoder(surface);
        }
        VideoSizeChanged?.Invoke(config.Width, config.Height);
        _busyShown = false;
        SetState(ConnectionState.Streaming, "Pripojené");
    }

    private void OnVideo(Packet packet)
    {
        if (packet.IsCodecConfig)
        {
            lock (_gate) _csd = packet.Payload.ToArray(); // once per stream, not a hot path
        }

        Interlocked.Add(ref _bytesReceived, packet.Length);
        bool dropped = false;
        bool askForKeyFrame = false;
        lock (_gate)
        {
            if (_decoder == null) return; // no surface yet; a key frame is requested when it appears
            if (packet.IsCodecConfig)
            {
                _decoder.Feed(packet.Buffer, packet.Length, packet.PtsUs, true, false);
            }
            else if (!_keyGate.Accept(packet.IsKeyFrame))
            {
                dropped = true; // waiting for a key frame after a loss: deltas are useless
            }
            else if (!_decoder.Feed(packet.Buffer, packet.Length, packet.PtsUs, false, packet.IsKeyFrame))
            {
                dropped = true;
                lock (_sync) _sync.OnDecoderStarved(); // held frames may have filled the decoder: hold less
                askForKeyFrame = _keyGate.MarkLost(); // once per loss
            }
        }
        if (dropped) Interlocked.Increment(ref _droppedFrames);
        if (askForKeyFrame) RequestKeyFrame();
    }

    private void OnSurfaceChanged(Surface? surface)
    {
        bool created = false;
        lock (_gate)
        {
            DisposeDecoder();
            if (surface is { IsValid: true }) created = TryCreateDecoder(surface);
        }
        if (created) RequestKeyFrame();
    }

    /// <summary>Must hold <see cref="_gate"/>.</summary>
    private bool TryCreateDecoder(Surface surface)
    {
        var config = _config;
        if (config == null) return false;
        try
        {
            var decoder = new VideoDecoder(config.CodecMime, config.Width, config.Height, surface, ScheduleFrame);
            if (_csd != null) decoder.Feed(_csd, _csd.Length, 0, isCodecConfig: true, isKeyFrame: false);
            _decoder = decoder;
            _keyGate.Reset();
            return true;
        }
        catch (Exception ex)
        {
            BydLog.E("Decoder creation failed", ex);
            return false;
        }
    }

    /// <summary>
    /// Lip sync (decoder output thread): compares the phone timestamp of the sound that will be heard when this frame
    /// appears with the frame's own timestamp, lets <see cref="AvSyncController"/> decide, applies a sound shift and
    /// returns when the frame should be shown (0 = now).
    /// </summary>
    private long ScheduleFrame(long ptsUs)
    {
        var audio = _audioClock;
        if (!ReceiverSettings.AutoSync)
        {
            bool wasActive;
            lock (_sync) { wasActive = _sync.VideoHoldMs != 0; _sync.Reset(); }
            if (audio != null && (audio.ExtraDelayMs != 0 || wasActive)) audio.ResetDelay();
            return 0;
        }
        long now = Java.Lang.JavaSystem.NanoTime();
        long nowMs = now / 1_000_000;
        AvCorrection? correction;
        int hold;
        lock (_sync)
        {
            long showAt = now + _sync.VideoHoldMs * 1_000_000L + DisplayLatencyNs;
            long? heard = audio?.HeardPtsUs(showAt);
            correction = heard is { } h
                ? _sync.Observe((h - ptsUs) / 1000.0, ReceiverSettings.AvOffsetMs, nowMs, audio!.SkippableMs)
                : _sync.NoAudio(nowMs);
            hold = _sync.VideoHoldMs;
        }
        if (correction is { AudioShiftMs: not 0 } c) audio?.Shift(c.AudioShiftMs);
        if (correction is { } any) BydLog.D($"A/V sync: shift {any.AudioShiftMs} ms, video hold {any.VideoHoldMs} ms");
        return hold > 0 ? now + hold * 1_000_000L : 0;
    }

    /// <summary>The user switched automatic lip sync on or off.</summary>
    public void OnAutoSyncChanged()
    {
        lock (_sync) _sync.Reset();
        if (!ReceiverSettings.AutoSync) _audioClock?.ResetDelay();
    }

    /// <summary>The user moved the "Synchronizácia zvuku" slider.</summary>
    public void OnSyncOffsetChanged()
    {
        lock (_sync) _sync.OffsetChanged();
    }

    /// <summary>Must hold <see cref="_gate"/> (or be single-threaded).</summary>
    private void DisposeDecoder()
    {
        var d = _decoder;
        _decoder = null;
        d?.Dispose();
    }

    private void RequestKeyFrame()
    {
        var writer = _writer;
        if (writer == null) return;
        _ = writer.WriteAsync(PacketType.RequestKeyframe).ContinueWith(
            t => BydLog.W($"Keyframe request failed: {t.Exception?.GetBaseException().Message}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Ends the connection when nothing arrived for <see cref="SilenceLimit"/> (phone switched off, link dead).</summary>
    private async Task WatchSilenceAsync(CancellationTokenSource session)
    {
        while (!session.IsCancellationRequested)
        {
            await Task.Delay(1000, session.Token).ConfigureAwait(false);
            if (!_silence.IsStale(Environment.TickCount64)) continue;
            BydLog.W("Phone silent: reconnecting");
            session.Cancel();
        }
    }

    private async Task PingLoopAsync(PacketWriter writer, CancellationToken ct)
    {
        for (int tick = 0; !ct.IsCancellationRequested; tick++)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            if (tick % 2 == 0)
                await writer.WriteAsync(PacketType.Ping, PacketFlags.None, NowUs(), ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);

            long frames;
            double decodeMs;
            ConfigPayload? config;
            int audioMs;
            lock (_gate)
            {
                frames = _decoder?.FramesRendered ?? 0;
                decodeMs = _decoder?.DecodeMs ?? 0;
                config = _config;
                audioMs = _audio?.BufferedMs ?? 0;
            }
            double syncError;
            int syncHold;
            lock (_sync) { syncError = _sync.LastErrorMs; syncHold = _sync.VideoHoldMs; }
            bool waitingForKey;
            lock (_gate) waitingForKey = _decoder != null && _keyGate.WaitingForKeyFrame;
            if (waitingForKey) RequestKeyFrame(); // the first request may have been lost
            var s = _stats.Update(Environment.TickCount64, frames, Interlocked.Read(ref _bytesReceived),
                Interlocked.Read(ref _droppedFrames), Volatile.Read(ref _rttMs));

            StatsUpdated?.Invoke(new MirrorStats(
                s.RttMs, s.Fps, s.BitrateKbps, s.DroppedFrames, config?.Width ?? 0, config?.Height ?? 0,
                config?.CodecMime == Codecs.Hevc ? "HEVC" : "H.264", audioMs, decodeMs,
                AvErrorMs: (int)Math.Round(syncError), AudioDelayMs: _audioClock?.ExtraDelayMs ?? 0, VideoHoldMs: syncHold));
        }
    }

    private static async Task TrySendByeAsync(PacketWriter writer)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await writer.WriteAsync(PacketType.Bye, ReadOnlyMemory<byte>.Empty, cts.Token).ConfigureAwait(false);
        }
        catch (Exception) { /* connection already gone */ }
    }

    private static TaskCompletionSource NewWake() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static long NowUs() => Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;

    private void SetState(ConnectionState state, string message) => StateChanged?.Invoke(state, message);

    public void Dispose()
    {
        _surfaceHost.SurfaceChanged -= OnSurfaceChanged;
        lock (_gate)
        {
            DisposeDecoder();
            _audioClock = null;
            _audio?.Dispose();
            _audio = null;
        }
    }
}
