namespace BydShare.Sender.Cast;

public enum CastState
{
    /// <summary>Nothing running.</summary>
    Idle,
    /// <summary>Listening for the receiver, no screen-capture consent yet.</summary>
    Listening,
    /// <summary>Consent given, waiting for the receiver to connect.</summary>
    WaitingForClient,
    Streaming,
}

/// <summary>Process-wide cast status published by the service and observed by the UI.</summary>
public static class CastStatus
{
    public static CastState State { get; private set; } = CastState.Idle;
    public static string Message { get; private set; } = "Zastavené";

    /// <summary>True while the screen capture consent is active (casting or ready to cast).</summary>
    public static bool IsProjecting => State is CastState.WaitingForClient or CastState.Streaming;

    public static event Action? Changed;

    public static void Set(CastState state, string message)
    {
        State = state;
        Message = message;
        Changed?.Invoke();
    }
}
