using BydShare.Core;

namespace BydShare.Receiver.Mirror;

public static class ReceiverSettings
{
    private const string LastHostKey = "host";
    private const string AudioKey = "audio";
    private const string DisplayModeKey = "display_mode";
    private const string ResolutionKey = "resolution";
    private const string AvOffsetKey = "av_offset_ms";
    private const string AutoSyncKey = "av_auto_sync";
    private static bool? _autoSync;
    private static int? _avOffset; // read per video frame: cached instead of hitting Preferences each time

    public static Endpoint? LastEndpoint
    {
        get => Endpoint.Parse(Preferences.Default.Get(LastHostKey, ""));
        set { if (value is { } e) Preferences.Default.Set(LastHostKey, e.ToString()); }
    }

    public static bool AudioEnabled
    {
        get => Preferences.Default.Get(AudioKey, true);
        set => Preferences.Default.Set(AudioKey, value);
    }

    /// <summary>The sharpness the phone is asked for (Auto / 720p / 1080p / native).</summary>
    public static ResolutionMode Resolution
    {
        get => ResolutionPolicy.FromStored(Preferences.Default.Get(ResolutionKey, (int)ResolutionMode.Auto));
        set => Preferences.Default.Set(ResolutionKey, (int)value);
    }

    /// <summary>Automatic lip sync (the car moves sound against picture). Off = plain playback as in 0.1.2.</summary>
    public static bool AutoSync
    {
        get => _autoSync ??= Preferences.Default.Get(AutoSyncKey, true);
        set
        {
            _autoSync = value;
            Preferences.Default.Set(AutoSyncKey, value);
        }
    }

    /// <summary>Manual lip-sync offset ("Synchronizácia zvuku"), -500..+500 ms; positive = sound later.</summary>
    public static int AvOffsetMs
    {
        get => _avOffset ??= AvSyncOffset.Clamp(Preferences.Default.Get(AvOffsetKey, 0));
        set
        {
            int v = AvSyncOffset.Clamp(value);
            _avOffset = v;
            Preferences.Default.Set(AvOffsetKey, v);
        }
    }

    public static DisplayMode DisplayMode
    {
        get => (DisplayMode)Preferences.Default.Get(DisplayModeKey, (int)DisplayMode.Fit);
        set => Preferences.Default.Set(DisplayModeKey, (int)value);
    }
}
