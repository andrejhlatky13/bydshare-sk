namespace BydShare.Core;

/// <summary>
/// Decisions for "mute the phone's own media sound while streaming to the car" (the capture of the stream
/// is taken before the media stream volume/mute, so the car still gets full-level audio).
/// </summary>
public static class LocalMutePolicy
{
    /// <summary>
    /// The phone's media stream is muted only while audio really flows to the car, the user wants it,
    /// and no call is active (in a call the media stream is released so call audio is never affected).
    /// </summary>
    public static bool ShouldBeMuted(bool streamingAudio, bool settingOn, bool inCall) =>
        streamingAudio && settingOn && !inCall;

    /// <summary>Whether the polling timer must run (streaming with the setting on, call or not).</summary>
    public static bool NeedsWatching(bool streamingAudio, bool settingOn) => streamingAudio && settingOn;

    /// <summary>
    /// Some vendor builds implement a stream mute as "volume index 0". After unmuting, the saved index is put back
    /// only in that case (the index is 0 although it was louder before) so a deliberate change by the user is kept.
    /// </summary>
    public static bool ShouldRestoreIndex(int savedIndex, int currentIndex, bool stillMuted) =>
        !stillMuted && savedIndex > 0 && currentIndex == 0;
}
