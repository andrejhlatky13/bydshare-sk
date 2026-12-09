using BydShare.Core.Branding;

namespace BydShare.Core.Tests;

public class NetworkLabelsTests
{
    [Theory]
    [InlineData("ap0", InterfaceKind.Hotspot)]
    [InlineData("ap1", InterfaceKind.Hotspot)]
    [InlineData("AP0", InterfaceKind.Hotspot)]
    [InlineData("swlan0", InterfaceKind.Hotspot)]
    [InlineData("softap0", InterfaceKind.Hotspot)]
    [InlineData("wlan0", InterfaceKind.Wifi)]
    [InlineData("wlan1", InterfaceKind.Wifi)]
    [InlineData("rmnet_data0", InterfaceKind.Hidden)]
    [InlineData("ccmni1", InterfaceKind.Hidden)]
    [InlineData("tun0", InterfaceKind.Hidden)]
    [InlineData("ppp0", InterfaceKind.Hidden)]
    [InlineData("lo", InterfaceKind.Hidden)]
    [InlineData("v4-rmnet_data1", InterfaceKind.Hidden)]
    [InlineData("p2p-wlan0-0", InterfaceKind.Hidden)]
    [InlineData("rndis0", InterfaceKind.Hidden)]
    [InlineData("apple0", InterfaceKind.Hidden)] // merely starts with "ap"
    [InlineData("", InterfaceKind.Hidden)]
    [InlineData(null, InterfaceKind.Hidden)]
    public void Classify(string? name, InterfaceKind expected) => Assert.Equal(expected, NetworkLabels.Classify(name));

    [Fact]
    public void Labels_AreTheArabicTexts()
    {
        Assert.Equal("Hotspot mobilu (pre auto)", NetworkLabels.LabelFor(InterfaceKind.Hotspot));
        Assert.Equal("Wi-Fi sieť (pre zariadenia v tej istej sieti)", NetworkLabels.LabelFor(InterfaceKind.Wifi));
        Assert.Null(NetworkLabels.LabelFor(InterfaceKind.Hidden));
    }

    [Fact]
    public void Describe_HidesNoise_PutsHotspotFirst_AndDeduplicates()
    {
        var result = NetworkLabels.Describe([
            ("wlan0", "192.168.1.20"),
            ("rmnet_data0", "10.20.30.40"),
            ("lo", "127.0.0.1"),
            ("tun0", "10.8.0.2"),
            ("ap0", "192.168.43.1"),
            ("swlan0", "192.168.43.1"),
            ("wlan0", ""),
        ]);

        Assert.Equal(["192.168.43.1", "192.168.1.20"], result.Select(a => a.Ip));
        Assert.Equal([InterfaceKind.Hotspot, InterfaceKind.Wifi], result.Select(a => a.Kind));
        Assert.Equal(NetworkLabels.HotspotLabel, result[0].Label);
    }

    [Fact]
    public void Describe_OnlyCellular_IsEmpty() =>
        Assert.Empty(NetworkLabels.Describe([("rmnet0", "10.1.1.1"), ("lo", "127.0.0.1")]));

    [Theory]
    [InlineData("ap0: 192.168.43.1", "ap0", "192.168.43.1")]
    [InlineData("wlan0:10.0.0.5", "wlan0", "10.0.0.5")]
    public void ParseEntry_SplitsNameAndAddress(string entry, string name, string ip) =>
        Assert.Equal((name, ip), NetworkLabels.ParseEntry(entry));

    [Theory]
    [InlineData("")]
    [InlineData("noaddress")]
    [InlineData("ap0:")]
    [InlineData(": 1.2.3.4")]
    public void ParseEntry_RejectsMalformed(string entry) => Assert.Null(NetworkLabels.ParseEntry(entry));
}

public class OemPolicyTests
{
    [Theory]
    [InlineData("Xiaomi", true)]
    [InlineData("xiaomi", true)]
    [InlineData("Redmi", true)]
    [InlineData("POCO", true)]
    [InlineData("samsung", false)]
    [InlineData("Google", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void KeepAliveGuide_OnlyForAggressiveSkins(string? manufacturer, bool expected) =>
        Assert.Equal(expected, OemPolicy.NeedsKeepAliveGuide(manufacturer));
}
