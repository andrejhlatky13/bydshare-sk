using Android.Content;
using Android.Media;
using Stream = Android.Media.Stream;
using BydShare.Core;

namespace BydShare.Sender.Cast;

/// <summary>
/// Silences the phone's own media output while BydShare streams its audio to the car, so the sound is not heard
/// twice (once through the car's BydShare player and once through Bluetooth media / the phone speaker).
///
/// How it works: audio playback capture (AudioPlaybackCapture) copies the players' audio BEFORE the media stream
/// volume / stream mute is applied (same loop-back render mechanism scrcpy's "--audio-dup" uses, which is documented as
/// "not affected by system volume"). So muting STREAM_MUSIC silences the phone but the captured stream keeps its full level.
/// A stream MUTE (ADJUST_MUTE) is used rather than volume 0: the volume index stays as it was and Bluetooth
/// absolute-volume devices are not sent a "volume 0".
///
/// Only STREAM_MUSIC is ever touched. STREAM_VOICE_CALL / STREAM_RING / STREAM_NOTIFICATION / STREAM_ALARM are never changed.
/// While a call is active (AudioManager mode IN_CALL / IN_COMMUNICATION) the mute is released and re-applied after it
/// when streaming continues.
///
/// Safety: the "we muted" flag and the volume index are persisted, so if the app died while muted the next start restores.
/// </summary>
internal sealed class LocalAudioMuter
{
    private const string ActiveKey = "local_mute_active";
    private const string IndexKey = "local_mute_saved_index";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    public static LocalAudioMuter Instance { get; } = new();

    private readonly object _lock = new();
    private bool _streaming;
    private bool _weMuted;
    private bool _usedZeroIndex; // the vendor ignored the stream mute: volume index 0 was used instead
    private bool _lastReported;
    private Timer? _timer;

    /// <summary>True while the phone's media output is silenced (by us, or already muted by the user).</summary>
    public bool IsMuted { get; private set; }

    /// <summary>Raised (on any thread) when <see cref="IsMuted"/> changes, so the UI can show whether the phone is silent.</summary>
    public event Action? Changed;

    private static AudioManager? Audio =>
        Android.App.Application.Context.GetSystemService(Context.AudioService) as AudioManager;

    /// <summary>Audio is (true) or is no longer (false) flowing to the car.</summary>
    public void SetStreaming(bool streaming)
    {
        lock (_lock)
        {
            _streaming = streaming;
            Apply();
        }
    }

    /// <summary>The user toggled the setting while a stream may be running.</summary>
    public void SettingChanged()
    {
        lock (_lock) Apply();
    }

    /// <summary>Service destroyed / app dying: always give the media sound back.</summary>
    public void Release()
    {
        lock (_lock)
        {
            _streaming = false;
            Apply();
        }
    }

    /// <summary>On process start: if the previous process died while the phone was muted, restore now.</summary>
    public void RecoverIfNeeded()
    {
        try
        {
            if (!Preferences.Default.Get(ActiveKey, false)) return;
            lock (_lock)
            {
                if (_weMuted) return;
                var audio = Audio;
                if (audio != null) Restore(audio, Preferences.Default.Get(IndexKey, 0));
                Preferences.Default.Set(ActiveKey, false);
                BydLog.W("Previous run ended while the phone was muted: media sound restored");
            }
        }
        catch (Exception ex)
        {
            BydLog.W($"Mute recovery failed: {ex.Message}");
        }
    }

    // ---- internals (call with _lock held) ----

    private void Apply()
    {
        try
        {
            var audio = Audio;
            if (audio == null) return;

            bool setting = AppSettings.MuteLocalAudio;
            bool inCall = InCall(audio);
            bool wantMuted = LocalMutePolicy.ShouldBeMuted(_streaming, setting, inCall);

            if (wantMuted)
            {
                if (!_weMuted) Mute(audio);
                else if (!IsSilent(audio)) Silence(audio); // a volume key / car volume knob / the system unmuted it
            }
            else if (_weMuted)
            {
                Unmute(audio);
            }
            SetReported(wantMuted && IsSilent(audio));

            if (LocalMutePolicy.NeedsWatching(_streaming, setting)) EnsureTimer();
            else StopTimer();
        }
        catch (Exception ex)
        {
            BydLog.W($"Local mute update failed: {ex.Message}");
        }
    }

    private bool IsSilent(AudioManager audio) =>
        audio.IsStreamMute(Stream.Music) || (_usedZeroIndex && audio.GetStreamVolume(Stream.Music) == 0);

    private void SetReported(bool muted)
    {
        IsMuted = muted;
        if (muted == _lastReported) return;
        _lastReported = muted;
        try { Changed?.Invoke(); } catch (Exception ex) { BydLog.W($"Mute status update failed: {ex.Message}"); }
    }

    /// <summary>
    /// Stream mute first (keeps the volume index, nothing is sent to a Bluetooth device). Some vendor builds ignore it for
    /// the active route; then the music volume index is set to 0, which they always honour (the saved index is restored later).
    /// </summary>
    private void Silence(AudioManager audio)
    {
        audio.AdjustStreamVolume(Stream.Music, Adjust.Mute, 0);
        if (audio.IsStreamMute(Stream.Music)) { _usedZeroIndex = false; return; }
        if (!_usedZeroIndex) BydLog.W("Stream mute did not take effect: using volume 0 instead");
        _usedZeroIndex = true;
        audio.SetStreamVolume(Stream.Music, 0, 0);
    }

    private static bool InCall(AudioManager audio) => audio.Mode is Mode.InCall or Mode.InCommunication;

    private void Mute(AudioManager audio)
    {
        if (audio.IsStreamMute(Stream.Music)) return; // already silent (the user's own mute): leave it alone
        int index = audio.GetStreamVolume(Stream.Music);
        Preferences.Default.Set(IndexKey, index);
        Preferences.Default.Set(ActiveKey, true);
        _usedZeroIndex = false;
        Silence(audio);
        _weMuted = true;
        BydLog.D($"Phone media muted while streaming (saved index {index}, volume-0 fallback: {_usedZeroIndex})");
    }

    private void Unmute(AudioManager audio)
    {
        Restore(audio, Preferences.Default.Get(IndexKey, 0));
        _weMuted = false;
        _usedZeroIndex = false;
        Preferences.Default.Set(ActiveKey, false);
        BydLog.D("Phone media sound restored");
    }

    private static void Restore(AudioManager audio, int savedIndex)
    {
        audio.AdjustStreamVolume(Stream.Music, Adjust.Unmute, 0);
        if (LocalMutePolicy.ShouldRestoreIndex(savedIndex, audio.GetStreamVolume(Stream.Music), audio.IsStreamMute(Stream.Music)))
            audio.SetStreamVolume(Stream.Music, savedIndex, 0);
    }

    private void EnsureTimer() =>
        _timer ??= new Timer(_ => { lock (_lock) Apply(); }, null, PollInterval, PollInterval);

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
