using Android.App;
using Android.Runtime;

namespace BydShare.Sender;

[Application]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        // If the last run died while the phone's media sound was muted for streaming, give it back right away.
        Cast.LocalAudioMuter.Instance.RecoverIfNeeded();
        // Best effort: a crash must not leave the phone muted.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Cast.LocalAudioMuter.Instance.Release();
        AndroidEnvironment.UnhandledExceptionRaiser += (_, _) => Cast.LocalAudioMuter.Instance.Release();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
