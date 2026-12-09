using Android.Content;
using Android.Provider;

namespace BydShare.Sender.Cast;

public sealed class AndroidCastController : ICastController
{
    public CastState State => CastStatus.State;
    public string StatusMessage => CastStatus.Message;

    public event Action? StateChanged
    {
        add => CastStatus.Changed += value;
        remove => CastStatus.Changed -= value;
    }

    public void Start() => MainActivity.Current?.RequestCast();

    public void Stop() => MainActivity.Current?.StopCast();

    public IReadOnlyList<string> GetLocalAddresses() => LocalAddresses.Get();

    public bool NotificationsEnabled =>
        ((Android.App.NotificationManager)Android.App.Application.Context.GetSystemService(Context.NotificationService)!).AreNotificationsEnabled();

    public void OpenNotificationSettings()
    {
        var context = Android.App.Application.Context;
        var intent = new Intent(Settings.ActionAppNotificationSettings)
            .PutExtra(Settings.ExtraAppPackage, context.PackageName)
            .AddFlags(ActivityFlags.NewTask);
        context.StartActivity(intent);
    }

    public bool IgnoringBatteryOptimizations
    {
        get
        {
            var context = Android.App.Application.Context;
            var power = (Android.OS.PowerManager)context.GetSystemService(Context.PowerService)!;
            return power.IsIgnoringBatteryOptimizations(context.PackageName);
        }
    }

    public void RequestIgnoreBatteryOptimizations()
    {
        var context = Android.App.Application.Context;
        try
        {
            var intent = new Intent(Settings.ActionRequestIgnoreBatteryOptimizations, Android.Net.Uri.Parse("package:" + context.PackageName))
                .AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            BydLog.W($"Battery exemption request failed: {ex.Message}");
            context.StartActivity(new Intent(Settings.ActionIgnoreBatteryOptimizationSettings).AddFlags(ActivityFlags.NewTask));
        }
    }

    public bool NeedsKeepAliveGuide => BydShare.Core.Branding.OemPolicy.NeedsKeepAliveGuide(Android.OS.Build.Manufacturer);

    public void OpenAutostartSettings()
    {
        var context = Android.App.Application.Context;
        try
        {
            var autostart = new Intent()
                .SetComponent(new ComponentName("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"))
                .AddFlags(ActivityFlags.NewTask);
            context.StartActivity(autostart);
        }
        catch (Exception)
        {
            OpenAppInfo(); // not a MIUI/HyperOS page on this device: fall back to the app's info page
        }
    }

    public bool IsAccessibilityEnabled => AccessibilityStatus.IsEnabled(Android.App.Application.Context);

    public void OpenAccessibilitySettings()
    {
        var intent = new Intent(Settings.ActionAccessibilitySettings).AddFlags(ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(intent);
    }

    public void OpenAppInfo()
    {
        var context = Android.App.Application.Context;
        var intent = new Intent(Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse("package:" + context.PackageName))
            .AddFlags(ActivityFlags.NewTask);
        context.StartActivity(intent);
    }

    public bool AudioPermissionGranted =>
        Android.App.Application.Context.CheckSelfPermission(Android.Manifest.Permission.RecordAudio) == Android.Content.PM.Permission.Granted;

    public void RequestAudioPermission() => MainActivity.Current?.RequestRecordAudio();

    public bool AudioEnabled
    {
        get => AppSettings.AudioEnabled;
        set => AppSettings.AudioEnabled = value;
    }

    public bool MuteLocalAudio
    {
        get => AppSettings.MuteLocalAudio;
        set
        {
            AppSettings.MuteLocalAudio = value;
            LocalAudioMuter.Instance.SettingChanged();
        }
    }

    public bool ListenOnLaunch
    {
        get => AppSettings.ListenOnLaunch;
        set => AppSettings.ListenOnLaunch = value;
    }

    public BydShare.Core.QualityPreset Quality
    {
        get => AppSettings.Quality;
        set => AppSettings.Quality = value;
    }

    public bool ForceLandscape
    {
        get => AppSettings.ForceLandscape;
        set => AppSettings.ForceLandscape = value;
    }

    public bool KeepAwake
    {
        get => AppSettings.KeepAwake;
        set => AppSettings.KeepAwake = value;
    }

    public int AutoStopMinutes
    {
        get => AppSettings.AutoStopMinutes;
        set => AppSettings.AutoStopMinutes = value;
    }

    public bool CanDrawOverlays => CastOverlay.CanShow(Android.App.Application.Context);

    public void OpenOverlaySettings()
    {
        var context = Android.App.Application.Context;
        var intent = new Intent(Settings.ActionManageOverlayPermission, Android.Net.Uri.Parse("package:" + context.PackageName))
            .AddFlags(ActivityFlags.NewTask);
        context.StartActivity(intent);
    }
}
