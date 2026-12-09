using BydShare.Core;

namespace BydShare.Core.Tests;

public class LocalMutePolicyTests
{
    [Theory]
    [InlineData(true, true, false, true)]   // streaming audio, setting on, no call -> mute
    [InlineData(true, true, true, false)]   // call active -> released
    [InlineData(true, false, false, false)] // setting off
    [InlineData(false, true, false, false)] // not streaming
    [InlineData(false, false, false, false)]
    public void ShouldBeMuted(bool streaming, bool setting, bool inCall, bool expected) =>
        Assert.Equal(expected, LocalMutePolicy.ShouldBeMuted(streaming, setting, inCall));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void NeedsWatching(bool streaming, bool setting, bool expected) =>
        Assert.Equal(expected, LocalMutePolicy.NeedsWatching(streaming, setting));

    [Theory]
    [InlineData(8, 0, false, true)]  // vendor mute was "index 0": put 8 back
    [InlineData(8, 8, false, false)] // index untouched
    [InlineData(8, 5, false, false)] // user changed it on purpose
    [InlineData(8, 0, true, false)]  // still muted by someone else
    [InlineData(0, 0, false, false)] // nothing to restore
    public void ShouldRestoreIndex(int saved, int current, bool muted, bool expected) =>
        Assert.Equal(expected, LocalMutePolicy.ShouldRestoreIndex(saved, current, muted));
}
