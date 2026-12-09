using BydShare.Core;

namespace BydShare.Core.Tests;

public class BitrateControllerTests
{
    private static readonly LinkSample Healthy = new(0, 0, 5);
    private static readonly LinkSample Congested = new(4, 0, 10);

    [Theory]
    [InlineData(QualityPreset.Auto, 14_000_000)]
    [InlineData(QualityPreset.High, 20_000_000)]
    [InlineData(QualityPreset.Highest, 30_000_000)]
    [InlineData(QualityPreset.Balanced, 10_000_000)]
    [InlineData(QualityPreset.Saver, 4_000_000)]
    public void Presets_HaveExpectedStart(QualityPreset preset, int expected) =>
        Assert.Equal(expected, new BitrateController(preset).CurrentBps);

    [Fact]
    public void Congestion_CutsByQuarterImmediately()
    {
        var c = new BitrateController(QualityPreset.Auto);
        Assert.Equal(10_500_000, c.Update(Congested));
        Assert.Equal(10_500_000, c.CurrentBps);
    }

    [Theory]
    [InlineData(0, 3, 10.0)]   // drops
    [InlineData(3, 0, 10.0)]   // queue growth
    [InlineData(0, 0, 80.0)]   // slow send
    public void EachCongestionSignal_Triggers(int pending, int dropped, double sendMs)
    {
        var c = new BitrateController(QualityPreset.Auto);
        Assert.NotNull(c.Update(new LinkSample(pending, dropped, sendMs)));
    }

    [Fact]
    public void NeverDropsBelowFloor()
    {
        var c = new BitrateController(QualityPreset.Saver);
        for (int i = 0; i < 40; i++) c.Update(Congested);
        Assert.Equal(BitrateController.AbsoluteMinBps, c.CurrentBps);
        Assert.Null(c.Update(Congested));
    }

    [Fact]
    public void AutoFloorKeepsPictureSharp()
    {
        var c = new BitrateController(QualityPreset.Auto);
        for (int i = 0; i < 40; i++) c.Update(Congested);
        Assert.Equal(4_000_000, c.CurrentBps);
    }

    [Fact]
    public void AutoCeilingIs24Mbps()
    {
        var c = new BitrateController(QualityPreset.Auto);
        for (int i = 0; i < 200; i++) c.Update(Healthy);
        Assert.Equal(24_000_000, c.CurrentBps);
    }

    [Fact]
    public void PresetFloorIsRespected()
    {
        var c = new BitrateController(QualityPreset.High);
        for (int i = 0; i < 40; i++) c.Update(Congested);
        Assert.Equal(8_000_000, c.CurrentBps);
    }

    [Fact]
    public void RaisesOnlyAfterRunOfHealthySamples_ByAdditiveStep()
    {
        var c = new BitrateController(QualityPreset.Auto);
        for (int i = 0; i < 2; i++) Assert.Null(c.Update(Healthy));
        Assert.Equal(15_000_000, c.Update(Healthy));
    }

    [Fact]
    public void CongestionResetsHealthyRun()
    {
        var c = new BitrateController(QualityPreset.Auto);
        for (int i = 0; i < 2; i++) c.Update(Healthy);
        c.Update(Congested);
        Assert.Null(c.Update(Healthy));
    }

    [Fact]
    public void NeverExceedsCeiling()
    {
        var c = new BitrateController(QualityPreset.Balanced);
        for (int i = 0; i < 200; i++) c.Update(Healthy);
        Assert.Equal(12_000_000, c.CurrentBps);
    }

    [Fact]
    public void EncoderRange_ClampsCurrentAndFuture()
    {
        var c = new BitrateController(QualityPreset.Auto);
        c.SetEncoderRange(1_000_000, 8_000_000);
        Assert.Equal(8_000_000, c.CurrentBps);
        for (int i = 0; i < 100; i++) c.Update(Healthy);
        Assert.Equal(8_000_000, c.CurrentBps);
    }

    [Fact]
    public void MildGrowthIsNeutral()
    {
        var c = new BitrateController(QualityPreset.Auto);
        for (int i = 0; i < 20; i++) Assert.Null(c.Update(new LinkSample(1, 0, 30)));
    }
}

public class StatsCalculatorTests
{
    [Fact]
    public void FirstUpdate_IsBaselineOnly()
    {
        var s = new StatsCalculator().Update(1000, 100, 50_000, 0, 12);
        Assert.Equal(0, s.Fps);
        Assert.Equal(0, s.BitrateKbps);
        Assert.Equal(12, s.RttMs);
    }

    [Fact]
    public void ComputesRatesOverInterval()
    {
        var calc = new StatsCalculator();
        calc.Update(0, 0, 0, 0, 5);
        var s = calc.Update(1000, 60, 1_500_000, 3, 8);
        Assert.Equal(60, s.Fps, 3);
        Assert.Equal(12_000, s.BitrateKbps);
        Assert.Equal(3, s.DroppedFrames);
        Assert.Equal(8, s.RttMs);
    }

    [Fact]
    public void CounterReset_DoesNotGoNegative()
    {
        var calc = new StatsCalculator();
        calc.Update(0, 100, 10_000, 0, 1);
        var s = calc.Update(1000, 5, 100, 0, 1);
        Assert.Equal(0, s.Fps);
        Assert.Equal(0, s.BitrateKbps);
    }

    [Fact]
    public void UnevenInterval_ScalesCorrectly()
    {
        var calc = new StatsCalculator();
        calc.Update(0, 0, 0, 0, 1);
        Assert.Equal(30, calc.Update(500, 15, 0, 0, 1).Fps, 3);
    }
}

public class BitrateCeilingTests
{
    [Fact]
    public void WebCeiling_CapsStartAndGrowth()
    {
        var c = new BitrateController(QualityPreset.Auto, ceilingBps: 8_000_000);
        Assert.Equal(8_000_000, c.CurrentBps);
        for (int i = 0; i < 100; i++) c.Update(new LinkSample(0, 0, 1));
        Assert.Equal(8_000_000, c.CurrentBps);
    }

    [Fact]
    public void Ceiling_BelowPresetFloor_StillHonoured()
    {
        var c = new BitrateController(QualityPreset.High, ceilingBps: 6_000_000);
        Assert.Equal(6_000_000, c.CurrentBps);
    }

    [Fact]
    public void Ceiling_AboveAbsoluteMax_DoesNotRaiseLimits()
    {
        var c = new BitrateController(QualityPreset.Highest, ceilingBps: 50_000_000);
        for (int i = 0; i < 200; i++) c.Update(new LinkSample(0, 0, 1));
        Assert.Equal(BitrateController.AbsoluteMaxBps, c.CurrentBps);
    }
}
