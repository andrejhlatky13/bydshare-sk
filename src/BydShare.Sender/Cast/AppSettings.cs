using BydShare.Core;

namespace BydShare.Sender.Cast;

/// <summary>User settings persisted with MAUI Preferences.</summary>
public static class AppSettings
{
    private const string ListenOnLaunchKey = "listen_on_launch";
    private const string AudioEnabledKey = "audio_enabled";
    private const string QualityKey = "quality";
    private const string ForceLandscapeKey = "force_landscape";
    private const string KeepAwakeKey = "keep_awake";
    private const string AutoStopKey = "auto_stop_minutes";
    private const string MuteLocalAudioKey = "mute_local_audio";

    /// <summary>Start the lightweight listener when the app opens so the car can connect first.</summary>
    public static bool ListenOnLaunch
    {
        get => Preferences.Default.Get(ListenOnLaunchKey, true);
        set => Preferences.Default.Set(ListenOnLaunchKey, value);
    }

    /// <summary>Send the phone's media audio to the car screen.</summary>
    public static bool AudioEnabled
    {
        get => Preferences.Default.Get(AudioEnabledKey, true);
        set => Preferences.Default.Set(AudioEnabledKey, value);
    }

    /// <summary>While audio is streamed to the car, silence the phone's own media output (calls are never touched).</summary>
    public static bool MuteLocalAudio
    {
        get => Preferences.Default.Get(MuteLocalAudioKey, true);
        set => Preferences.Default.Set(MuteLocalAudioKey, value);
    }

    public static QualityPreset Quality
    {
        get => (QualityPreset)Preferences.Default.Get(QualityKey, (int)QualityPreset.Auto);
        set => Preferences.Default.Set(QualityKey, (int)value);
    }

    /// <summary>Invisible overlay that forces landscape so apps fill the car screen (needs overlay permission).</summary>
    public static bool ForceLandscape
    {
        get => Preferences.Default.Get(ForceLandscapeKey, false);
        set => Preferences.Default.Set(ForceLandscapeKey, value);
    }

    /// <summary>Hold a wake lock (and keep the screen on) while the car is connected, unless the battery is low.</summary>
    public static bool KeepAwake
    {
        get => Preferences.Default.Get(KeepAwakeKey, true);
        set => Preferences.Default.Set(KeepAwakeKey, value);
    }

    /// <summary>Release the screen capture after the receiver has been away this long; 0 = never.</summary>
    public static int AutoStopMinutes
    {
        get => Preferences.Default.Get(AutoStopKey, 10);
        set => Preferences.Default.Set(AutoStopKey, value);
    }
}
