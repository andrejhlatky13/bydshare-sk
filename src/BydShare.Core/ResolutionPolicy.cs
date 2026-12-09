namespace BydShare.Core;

/// <summary>How sharp the receiver wants the picture (the "الدقة" setting).</summary>
public enum ResolutionMode { Auto, P720, P1080, Native }

/// <summary>
/// Turns the resolution setting into the bounding box the receiver announces in its Hello (as screen width and
/// height; no protocol change). The phone fits its screen inside that box without ever upscaling
/// (<see cref="BydShare.Protocol.VideoSizing.Compute"/>), so the box is a maximum, never a promise.
/// </summary>
public static class ResolutionPolicy
{
    /// <summary>Auto never asks for less than this on either axis, so the long edge of the phone is at least 1280 px.</summary>
    public const int AutoFloorEdge = 1280;
    public const int P720LongEdge = 1280;
    public const int P1080LongEdge = 1920;

    /// <summary>"No limit": larger than any phone; the encoder's capabilities still cap the result.</summary>
    public const int NativeBox = 16384;

    /// <param name="receiverWidth">The receiver's real pixel width (viewport x DPR on the web).</param>
    /// <param name="receiverHeight">The receiver's real pixel height.</param>
    public static (int Width, int Height) TargetBox(ResolutionMode mode, int receiverWidth, int receiverHeight) => mode switch
    {
        // The receiver's own pixels, but a floor so a small viewport (e.g. 416x944) still gets a sharp picture.
        ResolutionMode.Auto => (Math.Max(receiverWidth, AutoFloorEdge), Math.Max(receiverHeight, AutoFloorEdge)),
        // Square boxes: the long edge of the phone is limited whichever way it is held.
        ResolutionMode.P720 => (P720LongEdge, P720LongEdge),
        ResolutionMode.P1080 => (P1080LongEdge, P1080LongEdge),
        ResolutionMode.Native => (NativeBox, NativeBox),
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static string Label(ResolutionMode mode) => mode switch
    {
        ResolutionMode.Auto => "Automaticky",
        ResolutionMode.P720 => "720p",
        ResolutionMode.P1080 => "1080p",
        _ => "Pôvodné (najvyššia kvalita)",
    };

    /// <summary>Tolerant conversion from a stored value; unknown values fall back to Auto.</summary>
    public static ResolutionMode FromStored(int value) =>
        Enum.IsDefined(typeof(ResolutionMode), value) ? (ResolutionMode)value : ResolutionMode.Auto;
}
