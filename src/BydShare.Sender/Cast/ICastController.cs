namespace BydShare.Sender.Cast;

/// <summary>UI-facing seam over the Android cast machinery.</summary>
public interface ICastController
{
    CastState State { get; }
    string StatusMessage { get; }
    event Action? StateChanged;

    /// <summary>Asks for the needed permissions and screen-capture consent, then starts casting.</summary>
    void Start();

    /// <summary>Stops casting and the listener.</summary>
    void Stop();

    /// <summary>IPv4 addresses of this phone, e.g. "ap0: 192.168.43.1".</summary>
    IReadOnlyList<string> GetLocalAddresses();

    /// <summary>False when the OS blocks our notifications (the "tap to start casting" prompt would be invisible).</summary>
    bool NotificationsEnabled { get; }
    void OpenNotificationSettings();

    /// <summary>The app is exempt from battery optimisation (the system will not suspend it in the background).</summary>
    bool IgnoringBatteryOptimizations { get; }
    void RequestIgnoreBatteryOptimizations();

    /// <summary>Xiaomi / Redmi / POCO (HyperOS, MIUI) kill background apps aggressively and need extra steps.</summary>
    bool NeedsKeepAliveGuide { get; }

    /// <summary>Opens the vendor's autostart page when it exists, otherwise the app's info page.</summary>
    void OpenAutostartSettings();

    bool IsAccessibilityEnabled { get; }
    void OpenAccessibilitySettings();

    /// <summary>Opens this app's system "App info" page (where "Allow restricted settings" lives for sideloaded apps).</summary>
    void OpenAppInfo();

    /// <summary>The RECORD_AUDIO permission (needed to capture playback audio) is granted.</summary>
    bool AudioPermissionGranted { get; }
    void RequestAudioPermission();

    bool AudioEnabled { get; set; }
    bool ListenOnLaunch { get; set; }

    /// <summary>Mute the phone's own media sound while streaming (the car still gets the audio).</summary>
    bool MuteLocalAudio { get; set; }

    BydShare.Core.QualityPreset Quality { get; set; }
    bool ForceLandscape { get; set; }
    bool KeepAwake { get; set; }
    int AutoStopMinutes { get; set; }

    /// <summary>"Display over other apps": needed for force-landscape, keep-screen-on and launching apps.</summary>
    bool CanDrawOverlays { get; }
    void OpenOverlaySettings();
}
