using BydShare.Core;

namespace BydShare.Core.Tests;

public class AudioPtsMapTests
{
    [Fact]
    public void MapsFramesBackToSenderPts()
    {
        var m = new AudioPtsMap(48000);
        m.AddChunk(1_000_000, 480); // 10 ms
        m.AddChunk(1_010_000, 480);
        Assert.Equal(1_000_000, m.PtsAt(0));
        Assert.Equal(1_005_000, m.PtsAt(240));
        Assert.Equal(1_010_000, m.PtsAt(480));
        Assert.Equal(960, m.WrittenFrames);
    }

    [Fact]
    public void UnknownBeyondWrittenOrNegative()
    {
        var m = new AudioPtsMap(48000);
        m.AddChunk(5, 480);
        Assert.Null(m.PtsAt(480));
        Assert.Null(m.PtsAt(-1));
    }

    [Fact]
    public void SilenceHoldsThePreviousEnd_ThenAudioContinues()
    {
        var m = new AudioPtsMap(48000);
        m.AddChunk(1_000_000, 480);
        m.AddSilence(4800); // 100 ms inserted
        m.AddChunk(1_010_000, 480);
        Assert.Equal(1_010_000, m.PtsAt(480 + 100));   // inside silence: end of the first chunk
        Assert.Equal(1_010_000, m.PtsAt(480 + 4800));  // first frame of the next chunk
        Assert.Equal(1_015_000, m.PtsAt(480 + 4800 + 240));
    }

    [Fact]
    public void ForgetsBeyondCapacity()
    {
        var m = new AudioPtsMap(48000, capacity: 2);
        m.AddChunk(0, 480);
        m.AddChunk(10_000, 480);
        m.AddChunk(20_000, 480);
        Assert.Null(m.PtsAt(0));
        Assert.Equal(20_000, m.PtsAt(960));
    }
}

public class AvSyncControllerTests
{
    private static AvCorrection? Feed(AvSyncController c, double lead, ref long now, int offset = 0, int skippable = 0, int frames = AvSyncController.MinSamples)
    {
        AvCorrection? last = null;
        for (int i = 0; i < frames; i++)
        {
            now += 50;
            last = c.Observe(lead, offset, now, skippable) ?? last;
        }
        return last;
    }

    [Fact]
    public void InSync_NoCorrection()
    {
        var c = new AvSyncController();
        long now = 0;
        Assert.Null(Feed(c, 10, ref now));
        Assert.Equal(0, c.VideoHoldMs);
    }

    [Fact]
    public void SoundAhead_DelaysTheSound()
    {
        var c = new AvSyncController();
        long now = 0;
        var r = Feed(c, 180, ref now);
        Assert.Equal(new AvCorrection(180, 0), r);
    }

    [Fact]
    public void SoundBehind_SkipsQueuedSoundFirst()
    {
        var c = new AvSyncController();
        long now = 0;
        var r = Feed(c, -100, ref now, skippable: 300);
        Assert.Equal(new AvCorrection(-100, 0), r);
    }

    [Fact]
    public void SoundBehind_NothingToSkip_HoldsVideoUpToTheCap()
    {
        var c = new AvSyncController();
        long now = 0;
        var r = Feed(c, -300, ref now, skippable: 40);
        Assert.Equal(new AvCorrection(-40, AvSyncController.DefaultMaxVideoHoldMs), r);
    }

    [Fact]
    public void SoundAhead_ReleasesVideoHoldBeforeDelayingSound()
    {
        var c = new AvSyncController();
        long now = 0;
        Feed(c, -80, ref now);
        Assert.Equal(80, c.VideoHoldMs);
        now += AvSyncController.SettleMs;
        var r = Feed(c, 100, ref now);
        Assert.Equal(new AvCorrection(20, 0), r);
    }

    [Fact]
    public void UserOffset_PositiveMeansSoundLater()
    {
        var c = new AvSyncController();
        long now = 0;
        Assert.Equal(new AvCorrection(200, 0), Feed(c, 0, ref now, offset: 200));
    }

    [Fact]
    public void ImplausibleLead_IsIgnored()
    {
        var c = new AvSyncController();
        long now = 0;
        Assert.Null(Feed(c, 5_000_000, ref now));
    }

    [Fact]
    public void LargeDelay_IsStepLimited()
    {
        var c = new AvSyncController();
        long now = 0;
        Assert.Equal(AvSyncController.MaxAudioDelayStepMs, Feed(c, 1500, ref now)!.Value.AudioShiftMs);
    }

    [Fact]
    public void NoAudio_ReleasesHoldAfterAWhile()
    {
        var c = new AvSyncController();
        long now = 0;
        Feed(c, -60, ref now);
        Assert.Equal(60, c.VideoHoldMs);
        Assert.Null(c.NoAudio(now + 10));
        Assert.Equal(new AvCorrection(0, 0), c.NoAudio(now + AvSyncController.NoAudioReleaseMs + 1));
    }

    [Fact]
    public void DecoderStarvation_LowersTheHoldCap()
    {
        var c = new AvSyncController();
        long now = 0;
        Feed(c, -500, ref now);
        Assert.Equal(120, c.VideoHoldMs);
        c.OnDecoderStarved();
        Assert.Equal(100, c.VideoHoldMs);
        Assert.Equal(100, c.HoldCapMs);
    }

    [Theory]
    [InlineData(13, 20)]
    [InlineData(-9, 0)]
    [InlineData(-700, -500)]
    [InlineData(999, 500)]
    public void Offset_SnapsAndClamps(double input, int expected) => Assert.Equal(expected, AvSyncOffset.Snap(input));

    [Fact]
    public void Offset_LabelsAreSlovak()
    {
        Assert.Contains("neskôr", AvSyncOffset.Label(40));
        Assert.Contains("skôr", AvSyncOffset.Label(-40));
    }
}

public class JitterBufferSyncTests
{
    private const int BytesPerMs = 192;

    [Fact]
    public void CarriesPts()
    {
        var jb = new JitterBuffer(BytesPerMs, targetMs: 10);
        jb.Push(new byte[BytesPerMs * 10], BytesPerMs * 10, 777);
        Assert.True(jb.TryPop(out _, out _, out var pts));
        Assert.Equal(777, pts);
    }

    [Fact]
    public void DropMs_SkipsWholeOldChunks_KeepsNewest()
    {
        var jb = new JitterBuffer(BytesPerMs, targetMs: 10, maxMs: 1000);
        for (int i = 0; i < 5; i++) jb.Push(new byte[BytesPerMs * 10], BytesPerMs * 10, i);
        Assert.Equal(30, jb.DropMs(35));
        Assert.Equal(20, jb.BufferedMs);
        Assert.True(jb.TryPop(out _, out _, out var pts));
        Assert.Equal(3, pts);
        Assert.Equal(0, jb.DropMs(100)); // only the newest chunk is left
    }

    [Fact]
    public void RaisedTarget_KeepsDeliberateDelay()
    {
        var jb = new JitterBuffer(BytesPerMs, targetMs: 50, maxMs: 150);
        jb.SetTarget(250, 350);
        for (int i = 0; i < 30; i++) jb.Push(new byte[BytesPerMs * 10], BytesPerMs * 10);
        Assert.Equal(300, jb.BufferedMs); // under the raised cap, nothing dropped
        Assert.Equal(0, jb.DroppedChunks);
    }
}
