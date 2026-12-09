namespace BydShare.Protocol;

public static class ProtocolConstants
{
    public const int DefaultPort = 27183;

    /// <summary>HTTP + WebSocket port serving the web receiver (same packets as the TCP protocol).</summary>
    public const int WebPort = 27184;

    /// <summary>Optional HTTPS twin of <see cref="WebPort"/> (self-signed): browsers only enable WebCodecs in secure contexts.</summary>
    public const int WebSecurePort = 27185;
    public const string NsdServiceType = "_bydshare._tcp";
    public const int ProtocolVersion = 2;
    public const int HeaderSize = 14;
    public const int MaxPayloadSize = 8 * 1024 * 1024;

    // Audio is fixed-format PCM16 so Config needs no audio fields.
    public const int AudioSampleRate = 48000;
    public const int AudioChannels = 2;
    public const int AudioChunkMs = 10;
    public const int AudioFrameBytes = AudioChannels * 2;
    public const int AudioBytesPerMs = AudioSampleRate / 1000 * AudioFrameBytes;
    public const int AudioChunkBytes = AudioBytesPerMs * AudioChunkMs;
}
