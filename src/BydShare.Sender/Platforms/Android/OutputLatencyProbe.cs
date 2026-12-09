using Android.Media;
using Android.Runtime;
using BydShare.Protocol;

namespace BydShare.Sender.Cast;

/// <summary>
/// Measures how long the phone's own media output takes from the mixer to the speaker / Bluetooth device.
///
/// Why it matters for lip sync: a video app on the phone (Netflix, TV apps, YouTube) shows each picture when its
/// sound is heard on the phone's current audio output. With Bluetooth media to the car that output is 150-300 ms
/// late, so the app deliberately shows the pictures that much later than it hands the sound to the mixer.
/// Playback capture takes the sound at the mixer, i.e. before that delay, so in the captured stream the sound runs
/// ahead of the picture by exactly the output latency. Adding it to the audio PTS restores the pairing the app intended.
///
/// The value comes from AudioTrack.getLatency() (hidden but used through reflection by ExoPlayer for the same purpose)
/// minus the track's own buffer, on a track that is created but never played.
/// </summary>
internal static class OutputLatencyProbe
{
    public const int MaxMs = 400;
    private static IntPtr _getLatency;
    private static bool _unavailable;

    /// <returns>Output latency in ms (0..<see cref="MaxMs"/>), or null when it cannot be read.</returns>
    public static int? MeasureMs()
    {
        if (_unavailable || !OperatingSystem.IsAndroidVersionAtLeast(23)) return null;
        AudioTrack? track = null;
        try
        {
            int rate = ProtocolConstants.AudioSampleRate;
            int minBuffer = AudioTrack.GetMinBufferSize(rate, ChannelOut.Stereo, Encoding.Pcm16bit);
            track = new AudioTrack.Builder()
                .SetAudioAttributes(new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.Media)!
                    .SetContentType(AudioContentType.Movie)!
                    .Build()!)!
                .SetAudioFormat(new AudioFormat.Builder()
                    .SetEncoding(Encoding.Pcm16bit)!
                    .SetSampleRate(rate)!
                    .SetChannelMask(ChannelOut.Stereo)!
                    .Build()!)!
                .SetBufferSizeInBytes(minBuffer)!
                .SetTransferMode(AudioTrackMode.Stream)!
                .Build();

            if (_getLatency == IntPtr.Zero)
            {
                IntPtr cls = JNIEnv.FindClass("android/media/AudioTrack");
                try { _getLatency = JNIEnv.GetMethodID(cls, "getLatency", "()I"); }
                finally { JNIEnv.DeleteGlobalRef(cls); }
            }
            int totalMs = JNIEnv.CallIntMethod(track.Handle, _getLatency);
            int bufferMs = (int)(track.BufferSizeInFrames * 1000L / rate);
            return Math.Clamp(totalMs - bufferMs, 0, MaxMs);
        }
        catch (Exception ex)
        {
            _unavailable = true;
            BydLog.W($"Output latency unavailable: {ex.Message}");
            return null;
        }
        finally
        {
            try { track?.Release(); track?.Dispose(); } catch (Exception) { /* best effort */ }
        }
    }
}
