using BydShare.Core;
using BydShare.Core.Branding;
using BydShare.Protocol;
using BydShare.Sender.Cast;
using BydShare.Sender.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace BydShare.Sender;

public partial class MainPage : ContentPage
{
    private static readonly (string Label, QualityPreset Value)[] Qualities =
    [
        ("Automaticky", QualityPreset.Auto), ("Najvyššia", QualityPreset.Highest), ("Vysoká", QualityPreset.High),
        ("Vyvážená", QualityPreset.Balanced), ("Úsporná", QualityPreset.Saver),
    ];

    private static readonly (string Label, int Minutes)[] AutoStops =
    [
        ("Nikdy", 0), ("5 minút", 5), ("10 minút", 10), ("30 minút", 30),
    ];

    private readonly ICastController _cast;
    private readonly ReadinessRow _touchRow = new("touch", "Ovládanie dotykom");
    private readonly ReadinessRow _notificationRow = new("bell", "Upozornenia");
    private readonly ReadinessRow _overlayRow = new("layers", "Zobrazenie nad inými aplikáciami");
    private readonly ReadinessRow _audioRow = new("volume-up", "Povolenie zvuku");
    private readonly ReadinessRow _batteryRow = new("bolt", "Nezastavovať aplikáciu na pozadí");
    private readonly ReadinessRow _keepAliveRow = new("layers", "Ochrana pred ukončením (Xiaomi)");
    private bool _refreshing;

    public MainPage(ICastController cast)
    {
        InitializeComponent();
        _cast = cast;
        VersionLabel.Text = $"Vývoj: Ahmad Jarad · Verzia {AppInfo.Current.VersionString}\ngithub.com/Ahmadjarad47/bydShare";

        QualityPicker.ItemsSource = Qualities.Select(q => q.Label).ToList();
        AutoStopPicker.ItemsSource = AutoStops.Select(a => a.Label).ToList();

        _touchRow.FixClicked += (_, _) => _cast.OpenAccessibilitySettings();
        _notificationRow.FixClicked += (_, _) => _cast.OpenNotificationSettings();
        _overlayRow.FixClicked += (_, _) => _cast.OpenOverlaySettings();
        _audioRow.FixClicked += (_, _) => _cast.RequestAudioPermission();
        _batteryRow.FixClicked += (_, _) => _cast.RequestIgnoreBatteryOptimizations();
        _keepAliveRow.FixClicked += (_, _) => _cast.OpenAutostartSettings();
        foreach (var row in new[] { _touchRow, _notificationRow, _overlayRow, _audioRow, _batteryRow, _keepAliveRow }) ReadinessList.Add(row);

        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            BydLog.W($"Initial refresh failed: {ex.Message}");
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _cast.StateChanged += OnStateChanged;
        try
        {
            Refresh(); // also re-checks permissions after returning from system settings
        }
        catch (Exception ex)
        {
            BydLog.W($"Refresh on appearing failed: {ex.Message}");
        }
    }

    protected override void OnDisappearing()
    {
        _cast.StateChanged -= OnStateChanged;
        base.OnDisappearing();
    }

    private void OnStateChanged() => MainThread.BeginInvokeOnMainThread(Refresh);

    // ---- actions ----

    private void OnToggleClicked(object? sender, EventArgs e)
    {
        if (_cast.State is CastState.WaitingForClient or CastState.Streaming) _cast.Stop();
        else _cast.Start();
    }

    private void OnAppInfoClicked(object? sender, EventArgs e) => _cast.OpenAppInfo();

    private void OnSettingsToggleTapped(object? sender, TappedEventArgs e)
    {
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;
        SettingsChevron.Glyph = SettingsPanel.IsVisible ? "chevron-up" : "chevron-down";
        SettingsToggleText.Text = SettingsPanel.IsVisible ? "Skryť" : "Zobraziť";
    }

    private void OnAudioToggled(object? sender, ToggledEventArgs e) { if (!_refreshing) _cast.AudioEnabled = e.Value; }
    private void OnMuteToggled(object? sender, ToggledEventArgs e) { if (!_refreshing) _cast.MuteLocalAudio = e.Value; }
    private void OnListenToggled(object? sender, ToggledEventArgs e) { if (!_refreshing) _cast.ListenOnLaunch = e.Value; }
    private void OnLandscapeToggled(object? sender, ToggledEventArgs e) { if (!_refreshing) _cast.ForceLandscape = e.Value; }
    private void OnAwakeToggled(object? sender, ToggledEventArgs e) { if (!_refreshing) _cast.KeepAwake = e.Value; }

    private void OnQualityChanged(object? sender, EventArgs e)
    {
        if (!_refreshing && QualityPicker.SelectedIndex >= 0) _cast.Quality = Qualities[QualityPicker.SelectedIndex].Value;
    }

    private void OnAutoStopChanged(object? sender, EventArgs e)
    {
        if (!_refreshing && AutoStopPicker.SelectedIndex >= 0) _cast.AutoStopMinutes = AutoStops[AutoStopPicker.SelectedIndex].Minutes;
    }

    // ---- rendering ----

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            RenderHero();
            RenderConnection();
            RenderReadiness();

            AudioSwitch.IsToggled = _cast.AudioEnabled;
            ListenSwitch.IsToggled = _cast.ListenOnLaunch;
            MuteSwitch.IsToggled = _cast.MuteLocalAudio;
            QualityPicker.SelectedIndex = Array.FindIndex(Qualities, q => q.Value == _cast.Quality);
            AutoStopPicker.SelectedIndex = Array.FindIndex(AutoStops, a => a.Minutes == _cast.AutoStopMinutes);
            LandscapeSwitch.IsToggled = _cast.ForceLandscape;
            AwakeSwitch.IsToggled = _cast.KeepAwake;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RenderHero()
    {
        var state = _cast.State;
        bool projecting = state is CastState.WaitingForClient or CastState.Streaming;
        StatusLabel.Text = _cast.StatusMessage;
        StatusHint.Text = state switch
        {
            CastState.Streaming => "Zrkadlenie práve beží",
            CastState.WaitingForClient => "Čakám na pripojenie auta",
            CastState.Listening => "V aute otvor BYD Share Screen",
            _ => "Na spustenie ťukni „Spustiť zrkadlenie“",
        };
        StateIcon.Glyph = state switch
        {
            CastState.Streaming => "check",
            CastState.Listening => "wifi",
            _ => "cast",
        };
        ToggleButton.Text = projecting ? "Zastaviť zrkadlenie" : "Spustiť zrkadlenie";
    }

    private void RenderConnection()
    {
        ConnectionRows.Children.Clear();
        var addresses = _cast.GetLocalAddresses();
        if (addresses.Count == 0)
        {
            ConnectionRows.Add(new Label { Text = "Žiadne sieťové pripojenie – zapni hotspot v mobile", Style = AppResources.Style("Muted") });
            return;
        }

        var labeled = NetworkLabels.Describe(addresses.Select(NetworkLabels.ParseEntry).OfType<(string, string)>());
        if (labeled.Count == 0)
        {
            ConnectionRows.Add(new Label { Text = "Žiadne sieťové pripojenie – zapni hotspot v mobile", Style = AppResources.Style("Muted") });
            return;
        }

        foreach (var address in labeled)
        {
            var heading = new Label { Text = address.Label, FontFamily = "PlexSemi", FontSize = 14, Margin = new Thickness(0, 8, 0, 0) };
            heading.SetDynamicResource(Label.TextColorProperty, "Primary");
            ConnectionRows.Add(heading);
            ConnectionRows.Add(CopyRow("Adresa mobilu", $"{address.Ip}:{ProtocolConstants.DefaultPort}"));
            ConnectionRows.Add(CopyRow("Webová verzia (https)", $"https://{address.Ip}:{ProtocolConstants.WebSecurePort}"));
            ConnectionRows.Add(CopyRow("Webová verzia (http)", $"http://{address.Ip}:{ProtocolConstants.WebPort}"));
        }
    }

    private void RenderReadiness()
    {
        _touchRow.SetState(_cast.IsAccessibilityEnabled, "Zapnuté – dá sa ovládať z auta", "Zapni službu BydShare");
        _notificationRow.SetState(_cast.NotificationsEnabled, "Zapnuté – zobrazí sa upozornenie na spustenie", "Vypnuté – nezobrazí sa „Auto je pripojené – ťukni pre spustenie zrkadlenia“");
        _overlayRow.SetState(_cast.CanDrawOverlays, "Zapnuté", "Potrebné pre režim na šírku a otváranie aplikácií");
        _audioRow.SetState(_cast.AudioPermissionGranted, "Udelené – zvuk pre auto je pripravený", "Povoľ nahrávanie zvuku, aby sa prenášal do auta");

        _batteryRow.SetState(_cast.IgnoringBatteryOptimizations, "Bez obmedzení – systém aplikáciu nezastaví", "Povoľ beh na pozadí bez obmedzenia batérie");
        _keepAliveRow.IsVisible = _cast.NeedsKeepAliveGuide;
        if (_cast.NeedsKeepAliveGuide)
            _keepAliveRow.SetNeutral("Zamkni aplikáciu v zozname posledných + automatické spustenie + batéria: bez obmedzení", "Otvoriť");

        bool touchOk = _cast.IsAccessibilityEnabled;
        RestrictedHint.IsVisible = !touchOk;
        AppInfoButton.IsVisible = !touchOk;
    }

    /// <summary>Label + LTR value + a 48 px copy button that confirms with a check mark.</summary>
    private View CopyRow(string label, string value)
    {
        var icon = new IconView { Glyph = "copy", WidthRequest = 20, HeightRequest = 20, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(IconView.TintProperty, "Primary");

        var button = new Border
        {
            WidthRequest = 48, HeightRequest = 48, StrokeThickness = 0, Content = icon,
            StrokeShape = new RoundRectangle { CornerRadius = 12 }, VerticalOptions = LayoutOptions.Center,
        };
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, "PrimarySoft");
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            await Clipboard.Default.SetTextAsync(value);
            icon.Glyph = "check";
            await Task.Delay(1200);
            icon.Glyph = "copy";
        };
        button.GestureRecognizers.Add(tap);

        var title = new Label { Text = label, Style = AppResources.Style("Muted") };
        var text = new Label { Text = value, FontFamily = "PlexSemi", FontSize = 15, FlowDirection = FlowDirection.LeftToRight, HorizontalTextAlignment = TextAlignment.Start };
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)], ColumnSpacing = 8 };
        grid.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { title, text } }, 0);
        grid.Add(button, 1);
        return grid;
    }
}
