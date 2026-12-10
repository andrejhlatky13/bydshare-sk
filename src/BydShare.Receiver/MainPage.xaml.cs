using Android.Content;
using Android.Provider;
using BydShare.Core;
using DisplayMode = BydShare.Core.DisplayMode;
using BydShare.Protocol;
using BydShare.Receiver.Controls;
using BydShare.Receiver.Mirror;

namespace BydShare.Receiver;

public partial class MainPage : ContentPage
{
    private static readonly TimeSpan BarAutoHide = TimeSpan.FromSeconds(5);

    private static readonly (string Label, DisplayMode Mode)[] DisplayModes =
    [
        ("Prispôsobiť (celý obraz)", DisplayMode.Fit), ("Vyplniť (s orezaním)", DisplayMode.Fill), ("Roztiahnuť", DisplayMode.Stretch),
    ];

    private readonly MirrorClient _client;
    private ITargetProvider? _provider;
    private readonly NetworkWatcher? _network;
    private CancellationTokenSource? _runCts;
    private Task _runTask = Task.CompletedTask;
    private CancellationTokenSource? _barCts;
    private int _videoWidth = 16;
    private int _videoHeight = 9;
    private DisplayMode _mode = ReceiverSettings.DisplayMode;
    private bool _loadingSettings;

    /// <summary>Long-lived services (network, NSD) use the application context so they do not pin the activity.</summary>
    private static Context AppContext => Android.App.Application.Context;

    /// <summary>Display metrics prefer the activity (its window) when there is one.</summary>
    private static Context ScreenContext => Platform.CurrentActivity ?? Android.App.Application.Context;

    public MainPage()
    {
        InitializeComponent();
        OverlayPermissionButton.IsVisible = OperatingSystem.IsAndroidVersionAtLeast(23); // the overlay permission screen exists from Android 6

        _loadingSettings = true;
        ResolutionPicker.ItemsSource = Enum.GetValues<ResolutionMode>().Select(ResolutionPolicy.Label).ToList();
        ResolutionPicker.SelectedIndex = (int)ReceiverSettings.Resolution;
        HostEntry.Text = ReceiverSettings.LastEndpoint?.ToString()
                         ?? GatewayResolver.Resolve(AppContext) ?? "";
        AudioSwitch.IsToggled = ReceiverSettings.AudioEnabled;
        AutoSyncSwitch.IsToggled = ReceiverSettings.AutoSync;
        VersionLabel.Text = $"Vývoj: Ahmad Jarad · Verzia {AppInfo.Current.VersionString}";
        SyncSlider.Value = ReceiverSettings.AvOffsetMs;
        SyncValueLabel.Text = AvSyncOffset.Label(ReceiverSettings.AvOffsetMs);
        DisplayModePicker.ItemsSource = DisplayModes.Select(m => m.Label).ToList();
        DisplayModePicker.SelectedIndex = Array.FindIndex(DisplayModes, m => m.Mode == _mode);
        _loadingSettings = false;

        _client = new MirrorClient(Video, () => ScreenInfo.Get(ScreenContext));
        _client.StateChanged += (state, message) => MainThread.BeginInvokeOnMainThread(() => OnState(state, message));
        _client.VideoSizeChanged += (w, h) => MainThread.BeginInvokeOnMainThread(() => SetVideoSize(w, h));
        _client.StatsUpdated += s => MainThread.BeginInvokeOnMainThread(() => ShowStats(s));
        _client.AppsAvailable += apps => MainThread.BeginInvokeOnMainThread(() => BuildDock(apps));

        Video.TouchReceived += OnVideoTouch;
        Root.SizeChanged += (_, _) =>
        {
            UpdateVideoLayout();
            // Also fine in portrait (large screens may ignore landscape): keep the card inside the page.
            if (Root.Width > 0) SettingsSheet.WidthRequest = Math.Min(520, Math.Max(240, Root.Width - 48));
        };
        UpdateVideoLayout();

        try
        {
            _network = new NetworkWatcher(AppContext);
            _network.WifiChanged += () => _client.WakeUp();
        }
        catch (Exception ex)
        {
            // Not fatal: without the watcher the client just keeps retrying on its own timer.
            BydLog.E("Network watcher could not start", ex);
        }

        Loaded += (_, _) =>
        {
            // Startup must never crash because of a decorative animation or a failed auto-connect kick-off.
            try { StartAuto(); }
            catch (Exception ex) { BydLog.E("Auto-connect could not start", ex); }
            StartPulse();
        };
        Unloaded += (_, _) => _network?.Dispose();
    }

    // ---- connection modes ----

    private void StartAuto()
    {
        var context = AppContext;
        _ = RestartAsync(new AutoTargetProvider(context, new NsdDiscovery(context)));
    }

    private async Task RestartAsync(ITargetProvider provider)
    {
        _provider = provider;
        _runCts?.Cancel();
        try { await _runTask.ConfigureAwait(true); } catch (Exception) { /* previous run ended */ }

        var cts = _runCts = new CancellationTokenSource();
        _runTask = Task.Run(() => _client.RunAsync(provider, cts.Token));
    }

    private void OnConnectClicked(object? sender, EventArgs e)
    {
        var endpoint = Endpoint.Parse(HostEntry.Text);
        if (endpoint == null)
        {
            StatusLabel.Text = "Najprv zadaj adresu mobilu";
            return;
        }
        _ = RestartAsync(new FixedTargetProvider(endpoint.Value));
    }

    private void OnTakeoverClicked(object? sender, EventArgs e) => _client.RequestTakeover();

    private void OnAutoClicked(object? sender, EventArgs e) => StartAuto();

    private void OnAdvancedClicked(object? sender, EventArgs e) => SettingsScrim.IsVisible = true;

    private void OnSettingsCloseTapped(object? sender, TappedEventArgs e) => SettingsScrim.IsVisible = false;

    // ---- lip sync ("Synchronizácia zvuku") ----

    private void OnSyncClicked(object? sender, EventArgs e)
    {
        SettingsScrim.IsVisible = false;
        ControlBar.IsVisible = false;
        SyncPanel.IsVisible = true;
    }

    private void OnAutoSyncToggled(object? sender, ToggledEventArgs e)
    {
        if (_loadingSettings) return;
        ReceiverSettings.AutoSync = e.Value;
        _client.OnAutoSyncChanged();
    }

    private void OnSyncDoneClicked(object? sender, EventArgs e) => SyncPanel.IsVisible = false;

    private void OnSyncMinusClicked(object? sender, EventArgs e) => SetSyncOffset(ReceiverSettings.AvOffsetMs - AvSyncOffset.StepMs);

    private void OnSyncPlusClicked(object? sender, EventArgs e) => SetSyncOffset(ReceiverSettings.AvOffsetMs + AvSyncOffset.StepMs);

    private void OnSyncResetClicked(object? sender, EventArgs e) => SetSyncOffset(0);

    private void OnSyncSliderChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_loadingSettings) return;
        int snapped = AvSyncOffset.Snap(e.NewValue);
        if (snapped != ReceiverSettings.AvOffsetMs) SetSyncOffset(snapped, fromSlider: true);
    }

    private void SetSyncOffset(int ms, bool fromSlider = false)
    {
        ms = AvSyncOffset.Clamp(ms);
        ReceiverSettings.AvOffsetMs = ms;
        SyncValueLabel.Text = AvSyncOffset.Label(ms);
        if (!fromSlider)
        {
            _loadingSettings = true;
            SyncSlider.Value = ms;
            _loadingSettings = false;
        }
        _client.OnSyncOffsetChanged();
    }

    private void OnAudioToggled(object? sender, ToggledEventArgs e)
    {
        if (!_loadingSettings) ReceiverSettings.AudioEnabled = e.Value;
    }

    private void OnResolutionChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings || ResolutionPicker.SelectedIndex < 0) return;
        ReceiverSettings.Resolution = (ResolutionMode)ResolutionPicker.SelectedIndex;
        // Re-Hello: reconnecting makes the phone re-plan the picture size. Screen capture consent stays valid.
        if (_provider != null) _ = RestartAsync(_provider);
    }

    private void OnDisplayModeChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings || DisplayModePicker.SelectedIndex < 0) return;
        _mode = DisplayModes[DisplayModePicker.SelectedIndex].Mode;
        ReceiverSettings.DisplayMode = _mode;
        UpdateVideoLayout();
    }

    private void OnOverlayPermissionClicked(object? sender, EventArgs e)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(23)) return;
        var context = AppContext;
        var intent = new Intent(Settings.ActionManageOverlayPermission, Android.Net.Uri.Parse("package:" + context.PackageName))
            .AddFlags(ActivityFlags.NewTask);
        context.StartActivity(intent);
    }

    private void OnState(ConnectionState state, string message)
    {
        StatusLabel.Text = message;
        TakeoverButton.IsVisible = state == ConnectionState.Busy;
        PulseDots.IsVisible = state != ConnectionState.Busy;
        bool streaming = state == ConnectionState.Streaming;
        Overlay.IsVisible = !streaming;
        EdgeStrip.IsVisible = streaming;
        if (streaming) SettingsScrim.IsVisible = false;
        if (!streaming) ControlBar.IsVisible = false;
        if (!streaming && !SettingsScrim.IsVisible) SyncPanel.IsVisible = false;
        if (streaming) StopPulse(); else StartPulse();
    }

    // ---- video layout ----

    private void SetVideoSize(int width, int height)
    {
        _videoWidth = width;
        _videoHeight = height;
        UpdateVideoLayout();
    }

    /// <summary>Sizes the surface per display mode (Fit / Fill with crop / Stretch) inside the page.</summary>
    private void UpdateVideoLayout()
    {
        var rect = Letterbox.Place(_mode, Root.Width, Root.Height, _videoWidth, _videoHeight);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        Video.WidthRequest = rect.Width;
        Video.HeightRequest = rect.Height;
    }

    private void ShowStats(MirrorStats s)
    {
        DebugLabel.Text = $"{s.Width}x{s.Height} {s.Codec} | {s.Fps:0} fps | {s.BitrateKbps / 1000.0:0.0} Mbps | " +
                          $"RTT {(s.RttMs >= 0 ? s.RttMs + " ms" : "-")} | decode {s.DecodeMs:0.0} ms | drops {s.DroppedFrames} | audio {s.AudioBufferMs} ms | " +
                          $"A/V {s.AvErrorMs:+0;-0;0} ms (zvuk +{s.AudioDelayMs}, obraz +{s.VideoHoldMs}) | sync {ReceiverSettings.AvOffsetMs:+0;-0;0} ms";
    }

    private void OnDebugTapped(object? sender, TappedEventArgs e) => DebugLabel.IsVisible = !DebugLabel.IsVisible;

    // ---- touch ----

    private void OnVideoTouch(RawTouch t)
    {
        if (t.Action == TouchAction.Cancel)
        {
            _client.SendTouch(new TouchPayload(TouchAction.Cancel, 0, 0, 0));
            return;
        }

        // Convert the view-relative point to container coordinates so TouchMapper handles every display mode.
        var rect = Letterbox.Place(_mode, Root.Width, Root.Height, _videoWidth, _videoHeight);
        double density = rect.Width > 0 ? t.ViewWidth / rect.Width : 1;
        double cx = t.X + rect.X * density, cy = t.Y + rect.Y * density;
        bool inside = TouchMapper.TryMap(cx, cy, Root.Width * density, Root.Height * density,
            _videoWidth, _videoHeight, _mode, out var x, out var y);
        if (!inside && t.Action == TouchAction.Down) return;
        _client.SendTouch(new TouchPayload(t.Action, t.PointerId, x, y));
    }

    // ---- control bar: navigation, volume, keyboard, app dock ----

    private void OnEdgeTapped(object? sender, TappedEventArgs e) => ShowBar();

    private void OnEdgePanned(object? sender, PanUpdatedEventArgs e)
    {
        if (e.StatusType == GestureStatus.Running && e.TotalY < -15) ShowBar();
    }

    private void OnBackClicked(object? sender, EventArgs e) => SendKey(KeyCode.Back);
    private void OnHomeClicked(object? sender, EventArgs e) => SendKey(KeyCode.Home);
    private void OnRecentsClicked(object? sender, EventArgs e) => SendKey(KeyCode.Recents);
    private void OnVolumeUpClicked(object? sender, EventArgs e) => SendKey(KeyCode.VolumeUp);
    private void OnVolumeDownClicked(object? sender, EventArgs e) => SendKey(KeyCode.VolumeDown);

    private async void OnKeyboardClicked(object? sender, EventArgs e)
    {
        _barCts?.Cancel(); // keep the bar while the dialog is open
        var text = await DisplayPromptAsync("Zadať text", "Text sa vloží do aktívneho poľa v mobile", "Odoslať", "Zrušiť");
        if (!string.IsNullOrEmpty(text)) _client.SendText(text);
        ShowBar();
    }

    private void BuildDock(IReadOnlyList<ResolvedApp> apps)
    {
        Dock.Children.Clear();
        foreach (var app in apps)
        {
            var button = new Button { Text = app.Label, CornerRadius = 22, HeightRequest = 56, FontFamily = "PlexSemi", Padding = new Thickness(18, 0) };
            button.SetDynamicResource(VisualElement.BackgroundColorProperty, "HeroAccent");
            button.SetDynamicResource(Button.TextColorProperty, "Hero");
            var package = app.Package;
            button.Clicked += (_, _) =>
            {
                _client.SendLaunchApp(package);
                ShowBar();
            };
            Dock.Children.Add(button);
        }
        DockPill.IsVisible = apps.Count > 0;
    }

    private void SendKey(KeyCode key)
    {
        _client.SendKey(key);
        ShowBar(); // keep it open while the user is using it
    }

    // ---- subtle "connecting" indicator: three dots pulsing in turn ----

    private bool _pulsing;

    private void StartPulse()
    {
        if (_pulsing) return;
        _pulsing = true;
        try
        {
            var dots = new[] { Dot1, Dot2, Dot3 };
            // Each dot fades in over 0.4 and out over 0.4 of the cycle, staggered by 0.2. With three dots the
            // last fade-out would end at 0.4 + 0.8 = 1.2, but MAUI's Animation.Add only accepts beginAt/finishAt
            // within 0..1 (it threw ArgumentOutOfRangeException "finishAt" and crashed the app on launch).
            // Scale the whole timeline so it fits into 0..1 while keeping the same relative timing.
            const double stagger = 0.2, fade = 0.4;
            double total = (dots.Length - 1) * stagger + 2 * fade;
            double scale = total > 1 ? 1 / total : 1;

            var animation = new Animation();
            for (int i = 0; i < dots.Length; i++)
            {
                var dot = dots[i];
                double start = i * stagger * scale;
                double mid = Math.Min(1, (i * stagger + fade) * scale);
                double end = Math.Min(1, (i * stagger + 2 * fade) * scale);
                if (mid > start) animation.Add(start, mid, new Animation(v => dot.Opacity = v, 0.3, 1, Easing.CubicInOut));
                if (end > mid) animation.Add(mid, end, new Animation(v => dot.Opacity = v, 1, 0.3, Easing.CubicInOut));
            }
            animation.Commit(this, "pulse", 16, 1400, repeat: () => _pulsing);
        }
        catch (Exception ex)
        {
            _pulsing = false;
            BydLog.E("Pulse animation failed", ex);
        }
    }

    private void StopPulse()
    {
        _pulsing = false;
        this.AbortAnimation("pulse");
    }

    private void ShowBar()
    {
        ControlBar.IsVisible = true;
        _barCts?.Cancel();
        var cts = _barCts = new CancellationTokenSource();
        _ = HideBarLaterAsync(cts.Token);
    }

    private async Task HideBarLaterAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(BarAutoHide, ct);
            ControlBar.IsVisible = false;
        }
        catch (OperationCanceledException) { }
    }
}
