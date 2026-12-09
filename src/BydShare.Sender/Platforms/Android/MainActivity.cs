using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media.Projection;
using Android.OS;
using Android.Runtime;
using BydShare.Sender.Cast;

namespace BydShare.Sender;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private const int ProjectionRequestCode = 4101;
    private const int PermissionsRequestCode = 4102;
    private const int StartupNotificationRequestCode = 4103;
    private const int AudioRequestCode = 4104;

    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;

        if (AppSettings.ListenOnLaunch && CastStatus.State == CastState.Idle) EnsureNotificationsThenListen();
        HandleIntent(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleIntent(intent);
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this)) Current = null;
        base.OnDestroy();
    }

    private void HandleIntent(Intent? intent)
    {
        if (intent?.Action != ConsentNotifier.ActionRequestCast) return;
        intent.SetAction(Intent.ActionMain); // consume, so a rotation/recreate doesn't re-trigger it
        RequestCast();
    }

    /// <summary>
    /// Android 13+ silently drops notifications without POST_NOTIFICATIONS, which would hide the "tap to start"
    /// prompt, so ask for it up front (before the listener starts), not only when casting.
    /// </summary>
    private void EnsureNotificationsThenListen()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions([Manifest.Permission.PostNotifications], StartupNotificationRequestCode);
            return;
        }
        StartListener();
    }

    private void StartListener()
    {
        try
        {
            StartForegroundService(new Intent(this, typeof(ScreenCastService)).SetAction(ScreenCastService.ActionListen));
        }
        catch (Exception ex)
        {
            BydLog.W($"Could not start listener: {ex.Message}");
        }
    }

    /// <summary>Step 1: runtime permissions, step 2: projection consent, step 3: service (after consent).</summary>
    public void RequestCast()
    {
        var missing = new List<string>();
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            missing.Add(Manifest.Permission.PostNotifications);
        if (AppSettings.AudioEnabled && CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            missing.Add(Manifest.Permission.RecordAudio);

        if (missing.Count > 0)
        {
            RequestPermissions(missing.ToArray(), PermissionsRequestCode);
            return;
        }
        LaunchProjectionConsent();
    }

    /// <summary>Asks for the recording permission (needed for audio capture); the system dialog may not show after repeated denials.</summary>
    public void RequestRecordAudio()
    {
        if (CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
            RequestPermissions([Manifest.Permission.RecordAudio], AudioRequestCode);
    }

    public void StopCast() => StopService(new Intent(this, typeof(ScreenCastService)));

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        // Casting still works without them (no notification / no audio), so continue either way.
        if (requestCode == PermissionsRequestCode) LaunchProjectionConsent();
        else if (requestCode == StartupNotificationRequestCode) StartListener(); // listen either way; the page shows a hint if denied
    }

#pragma warning disable CS0672, CA1422 // OnActivityResult is the simplest hook for the projection consent intent
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ProjectionRequestCode) return;

        if (resultCode == Result.Ok && data != null)
        {
            ProjectionGrant.Set((int)resultCode, data);
            // Projection is obtained inside the service AFTER startForeground (required on Android 14+).
            StartForegroundService(new Intent(this, typeof(ScreenCastService)));
        }
        else if (CastStatus.State == CastState.Idle)
        {
            CastStatus.Set(CastState.Idle, "Snímanie obrazovky nebolo povolené");
        }
    }
#pragma warning restore CS0672, CA1422

    private void LaunchProjectionConsent()
    {
        var manager = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
        // Android 14+ defaults the dialog to "share one app"; request the whole default display instead.
        var intent = OperatingSystem.IsAndroidVersionAtLeast(34)
            ? manager.CreateScreenCaptureIntent(MediaProjectionConfig.CreateConfigForDefaultDisplay())
            : manager.CreateScreenCaptureIntent();
        StartActivityForResult(intent, ProjectionRequestCode);
    }
}
