namespace BydShare.Core.Branding;

public enum InterfaceKind
{
    /// <summary>The phone's own hotspot (what the car connects to).</summary>
    Hotspot,
    /// <summary>The phone as a client of a Wi-Fi network (other devices on that network can reach it).</summary>
    Wifi,
    /// <summary>Cellular, loopback, VPN, tethering plumbing, Wi-Fi Direct, ...: not useful to show.</summary>
    Hidden,
}

public sealed record LabeledAddress(InterfaceKind Kind, string Label, string Ip);

/// <summary>Classifies Android network interface names so the phone page can explain which address is for what.</summary>
public static class NetworkLabels
{
    public const string HotspotLabel = "Hotspot mobilu (pre auto)";
    public const string WifiLabel = "Wi-Fi sieť (pre zariadenia v tej istej sieti)";

    public static InterfaceKind Classify(string? interfaceName)
    {
        var name = (interfaceName ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0) return InterfaceKind.Hidden;

        // Hotspot (soft AP) interfaces differ per vendor: ap0, ap1, swlan0, softap0, ...
        if (name.StartsWith("swlan") || name.StartsWith("softap") || IsApInterface(name)) return InterfaceKind.Hotspot;

        // Wi-Fi client, but not Wi-Fi Direct (p2p-wlan0-0) or other wrappers.
        if (name.StartsWith("wlan")) return InterfaceKind.Wifi;

        return InterfaceKind.Hidden; // lo, rmnet*, ccmni*, tun*, ppp*, v4-*, dummy*, p2p*, rndis*, ...
    }

    /// <summary>"ap", "ap0", "ap12" but not words that merely start with "ap".</summary>
    private static bool IsApInterface(string name) => name.StartsWith("ap") && name[2..].All(char.IsDigit);

    public static string? LabelFor(InterfaceKind kind) => kind switch
    {
        InterfaceKind.Hotspot => HotspotLabel,
        InterfaceKind.Wifi => WifiLabel,
        _ => null,
    };

    /// <summary>Visible addresses only, hotspot first, without duplicates.</summary>
    public static IReadOnlyList<LabeledAddress> Describe(IEnumerable<(string InterfaceName, string Ip)> addresses)
    {
        var result = new List<LabeledAddress>();
        var seen = new HashSet<string>();
        foreach (var (name, ip) in addresses)
        {
            var kind = Classify(name);
            if (kind == InterfaceKind.Hidden || string.IsNullOrWhiteSpace(ip) || !seen.Add(ip)) continue;
            result.Add(new LabeledAddress(kind, LabelFor(kind)!, ip));
        }
        return result.OrderBy(a => a.Kind).ToList();
    }

    /// <summary>Splits "ap0: 192.168.43.1" (as produced by the phone) into name and address.</summary>
    public static (string InterfaceName, string Ip)? ParseEntry(string entry)
    {
        int colon = entry.IndexOf(':');
        if (colon <= 0) return null;
        var ip = entry[(colon + 1)..].Trim();
        return ip.Length == 0 ? null : (entry[..colon].Trim(), ip);
    }
}

/// <summary>Manufacturers whose Android skins aggressively kill background apps (and hide autostart behind a vendor page).</summary>
public static class OemPolicy
{
    private static readonly string[] AggressiveBrands = ["xiaomi", "redmi", "poco"];

    public static bool NeedsKeepAliveGuide(string? manufacturer)
    {
        var m = (manufacturer ?? "").Trim().ToLowerInvariant();
        return AggressiveBrands.Any(b => m.Contains(b));
    }
}
