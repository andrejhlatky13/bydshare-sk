using BydShare.Core;
using BydShare.Protocol;

namespace BydShare.Core.Tests;

public class ResolutionPolicyTests
{
    [Theory]
    [InlineData(1920, 1080, 1920, 1280)] // car screen: its own width, height raised to the floor
    [InlineData(2560, 1440, 2560, 1440)] // big screen: used as is
    [InlineData(416, 944, 1280, 1280)]   // the small web viewport from the field report
    [InlineData(1080, 1920, 1280, 1920)] // portrait receiver
    [InlineData(0, 0, 1280, 1280)]       // unknown size
    [InlineData(-5, 300, 1280, 1280)]    // garbage
    public void Auto_UsesReceiverPixels_WithAFloor(int rw, int rh, int w, int h) =>
        Assert.Equal((w, h), ResolutionPolicy.TargetBox(ResolutionMode.Auto, rw, rh));

    [Fact]
    public void FixedModes_IgnoreTheReceiverSize()
    {
        Assert.Equal((1280, 1280), ResolutionPolicy.TargetBox(ResolutionMode.P720, 3840, 2160));
        Assert.Equal((1920, 1920), ResolutionPolicy.TargetBox(ResolutionMode.P1080, 320, 240));
        Assert.Equal((16384, 16384), ResolutionPolicy.TargetBox(ResolutionMode.Native, 800, 480));
    }

    [Fact]
    public void UnknownMode_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ResolutionPolicy.TargetBox((ResolutionMode)99, 1, 1));

    [Fact]
    public void Labels_AreArabic_AndDistinct()
    {
        var labels = Enum.GetValues<ResolutionMode>().Select(ResolutionPolicy.Label).ToList();
        Assert.Equal(["Automaticky", "720p", "1080p", "Pôvodné (najvyššia kvalita)"], labels);
    }

    [Theory]
    [InlineData(0, ResolutionMode.Auto)]
    [InlineData(3, ResolutionMode.Native)]
    [InlineData(7, ResolutionMode.Auto)]
    [InlineData(-1, ResolutionMode.Auto)]
    public void FromStored_FallsBackToAuto(int stored, ResolutionMode expected) =>
        Assert.Equal(expected, ResolutionPolicy.FromStored(stored));

    // ---- end to end with the sender's sizing (box + phone screen -> encode size) ----

    private static (int W, int H) Encode(ResolutionMode mode, int receiverW, int receiverH, int phoneW, int phoneH)
    {
        var (bw, bh) = ResolutionPolicy.TargetBox(mode, receiverW, receiverH);
        return VideoSizing.Compute(phoneW, phoneH, bw, bh);
    }

    [Fact]
    public void Auto_OnTinyViewport_KeepsAtLeast1280OnTheLongEdge_Portrait()
    {
        var (w, h) = Encode(ResolutionMode.Auto, 416, 944, 1080, 2400);
        Assert.True(Math.Max(w, h) >= 1264); // 1280 rounded down to a multiple of 16
    }

    [Fact]
    public void Auto_OnTinyViewport_KeepsAtLeast1280OnTheLongEdge_Landscape()
    {
        var (w, h) = Encode(ResolutionMode.Auto, 416, 944, 2400, 1080);
        Assert.True(Math.Max(w, h) >= 1264);
    }

    [Theory]
    [InlineData(ResolutionMode.P720, 1280)]
    [InlineData(ResolutionMode.P1080, 1920)]
    public void FixedModes_LimitTheLongEdge_InBothOrientations(ResolutionMode mode, int longEdge)
    {
        foreach (var (pw, ph) in new[] { (1080, 2400), (2400, 1080) })
        {
            var (w, h) = Encode(mode, 800, 480, pw, ph);
            Assert.InRange(Math.Max(w, h), longEdge - 16, longEdge);
            Assert.Equal(pw / (double)ph, w / (double)h, 1); // aspect kept (within 16 px rounding)
        }
    }

    [Fact]
    public void Native_UsesThePhonesFullResolution_AlignedTo16()
    {
        var (w, h) = Encode(ResolutionMode.Native, 800, 480, 1080, 2400);
        Assert.Equal((1072, 2400), (w, h));
    }

    [Theory]
    [InlineData(ResolutionMode.Auto)]
    [InlineData(ResolutionMode.P720)]
    [InlineData(ResolutionMode.P1080)]
    [InlineData(ResolutionMode.Native)]
    public void NeverUpscalesBeyondThePhone(ResolutionMode mode)
    {
        var (w, h) = Encode(mode, 3840, 2160, 720, 1280);
        Assert.True(w <= 720 && h <= 1280);
    }

    [Fact]
    public void EncoderLimit_StillCapsNative()
    {
        var (bw, bh) = ResolutionPolicy.TargetBox(ResolutionMode.Native, 1920, 1080);
        var (w, h) = VideoSizing.Compute(1440, 3200, bw, bh, (a, b) => a <= 1920 && b <= 1920);
        Assert.True(w <= 1920 && h <= 1920);
    }
}

public class BitrateByResolutionTests
{
    [Theory]
    [InlineData(QualityPreset.Auto, 576 * 1280, 10_000_000)]    // 720p-class
    [InlineData(QualityPreset.Auto, 1920 * 864, 14_000_000)]    // 1080p-class
    [InlineData(QualityPreset.Auto, 1072 * 2400, 18_000_000)]   // native phone
    [InlineData(QualityPreset.High, 576 * 1280, 14_000_000)]
    [InlineData(QualityPreset.High, 1072 * 2400, 24_000_000)]
    [InlineData(QualityPreset.Highest, 1920 * 864, 30_000_000)]
    [InlineData(QualityPreset.Highest, 1072 * 2400, 36_000_000)]
    [InlineData(QualityPreset.Balanced, 576 * 1280, 6_000_000)]
    [InlineData(QualityPreset.Balanced, 1920 * 1080, 10_000_000)]
    [InlineData(QualityPreset.Saver, 576 * 1280, 3_000_000)]
    [InlineData(QualityPreset.Saver, 1920 * 1080, 4_000_000)]
    public void InitialBitrate_ScalesWithPictureSize(QualityPreset preset, int pixels, int expected) =>
        Assert.Equal(expected, new BitrateController(preset, pixels: pixels).CurrentBps);

    [Fact]
    public void UnknownSize_KeepsThePreviousDefaults() =>
        Assert.Equal(14_000_000, new BitrateController(QualityPreset.Auto).CurrentBps);

    [Fact]
    public void WebCeiling_StillCapsHighResolutions() =>
        Assert.Equal(8_000_000, new BitrateController(QualityPreset.Auto, 8_000_000, 1072 * 2400).CurrentBps);

    [Fact]
    public void StartIsClampedIntoThePresetBounds() =>
        Assert.Equal(12_000_000, new BitrateController(QualityPreset.Balanced, pixels: 1072 * 2400).CurrentBps);
}
