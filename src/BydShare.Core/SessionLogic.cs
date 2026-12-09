namespace BydShare.Core;

public readonly record struct SessionStats(double Fps, int BitrateKbps, int RttMs, long DroppedFrames);

/// <summary>Turns cumulative counters into per-second rates for the stats overlay.</summary>
public sealed class StatsCalculator
{
    private bool _hasBaseline;
    private long _lastMs, _lastFrames, _lastBytes;

    public SessionStats Update(long nowMs, long framesTotal, long bytesTotal, long droppedTotal, int rttMs)
    {
        double fps = 0;
        int kbps = 0;
        long elapsed = nowMs - _lastMs;
        if (_hasBaseline && elapsed > 0)
        {
            // A counter that went backwards means the stream was restarted: treat as no progress.
            fps = Math.Max(0, framesTotal - _lastFrames) * 1000.0 / elapsed;
            kbps = (int)(Math.Max(0, bytesTotal - _lastBytes) * 8.0 / elapsed); // bits per ms == kbit/s
        }
        _hasBaseline = true;
        _lastMs = nowMs;
        _lastFrames = framesTotal;
        _lastBytes = bytesTotal;
        return new SessionStats(fps, kbps, rttMs, droppedTotal);
    }
}

/// <summary>An app shortcut on the receiver's dock; any of the candidate packages may be installed on the phone.</summary>
public sealed record AppShortcut(string Label, IReadOnlyList<string> Packages);

public sealed record ResolvedApp(string Label, string Package);

public static class AppCatalog
{
    public static readonly IReadOnlyList<AppShortcut> Known =
    [
        new("Google Mapy", ["com.google.android.apps.maps"]),
        new("Waze", ["com.waze"]),
        new("YouTube", ["com.google.android.youtube"]),
        new("Spotify", ["com.spotify.music"]),
        new("Telefón", ["com.google.android.dialer", "com.android.dialer", "com.samsung.android.dialer", "com.oneplus.dialer"]),
    ];

    public static IEnumerable<string> AllPackages => Known.SelectMany(a => a.Packages);

    /// <summary>The shortcuts whose app is installed, with the package to launch (catalog order).</summary>
    public static IReadOnlyList<ResolvedApp> Resolve(IEnumerable<string> installed)
    {
        var set = new HashSet<string>(installed, StringComparer.Ordinal);
        var result = new List<ResolvedApp>();
        foreach (var app in Known)
        {
            var package = app.Packages.FirstOrDefault(set.Contains);
            if (package != null) result.Add(new ResolvedApp(app.Label, package));
        }
        return result;
    }
}

public static class TextEditing
{
    /// <summary>New field content after inserting text at the end (a hint/placeholder counts as empty).</summary>
    public static string Append(string? existing, bool existingIsHint, string insert) =>
        (existingIsHint ? "" : existing ?? "") + insert;
}

/// <summary>Decides when the phone should hold a wake lock while casting.</summary>
public static class WakePolicy
{
    public const int MinBatteryPercent = 15;

    public static bool ShouldHold(bool enabled, bool streaming, int batteryPercent, bool charging) =>
        enabled && streaming && (charging || batteryPercent < 0 || batteryPercent >= MinBatteryPercent);
}

/// <summary>Tracks how long the receiver has been away so an idle projection can be released.</summary>
public sealed class DisconnectWatchdog(TimeSpan limit)
{
    private DateTime _since;
    private bool _clientConnected;
    private bool _armed;

    /// <summary>Start counting (projection began, or the receiver just left).</summary>
    public void Arm(DateTime now)
    {
        _armed = true;
        _clientConnected = false;
        _since = now;
    }

    public void ClientConnected() => _clientConnected = true;

    public void Disarm() => _armed = false;

    public bool IsExpired(DateTime now) =>
        _armed && !_clientConnected && limit > TimeSpan.Zero && now - _since >= limit;
}

/// <summary>Exponential moving average (e.g. per-frame decode time) without storing samples.</summary>
public sealed class ExponentialAverage(double alpha = 0.2)
{
    private bool _seeded;

    public double Value { get; private set; }

    public double Add(double sample)
    {
        Value = _seeded ? Value + alpha * (sample - Value) : sample;
        _seeded = true;
        return Value;
    }

    public void Reset()
    {
        _seeded = false;
        Value = 0;
    }
}

public static class BootLaunchPolicy
{
    public const int BackgroundActivityRestrictionSdk = 29; // Android 10

    /// <summary>
    /// From Android 10 an app may not start an activity from the background (a boot broadcast) unless it holds the
    /// "display over other apps" permission. Without it the start can be silently blocked, so a full-screen-intent
    /// notification is posted as a fallback the user can tap.
    /// </summary>
    public static bool ShouldPostFallbackNotification(int sdkInt, bool canDrawOverlays) =>
        sdkInt >= BackgroundActivityRestrictionSdk && !canDrawOverlays;
}
