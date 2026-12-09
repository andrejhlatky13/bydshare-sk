using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using BydShare.Core;
using BydShare.Receiver.Mirror;

namespace BydShare.Receiver;

/// <summary>
/// Launches the app at boot so it can auto-connect once the phone's hotspot is joined. From Android 10 an
/// activity start from the background is blocked unless the app may "display over other apps"; in that case a
/// full-screen-intent notification ("tap to open") is posted as a fallback. Only the system sends these
/// broadcasts, so the receiver is not exported.
/// </summary>
[BroadcastReceiver(Name = "com.bydshare.receiver.BootReceiver", Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, "android.intent.action.QUICKBOOT_POWERON", Intent.ActionMyPackageReplaced])]
public class BootReceiver : BroadcastReceiver
{
    private const string ChannelId = "bydshare_open";
    private const int NotificationId = 4301;

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null) return;
        var launch = new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask);
        try
        {
            context.StartActivity(launch);
            BydLog.D($"Launch requested on {intent?.Action}");
        }
        catch (Exception ex)
        {
            BydLog.E("Boot launch failed", ex);
        }

        if (BootLaunchPolicy.ShouldPostFallbackNotification((int)Build.VERSION.SdkInt, !OperatingSystem.IsAndroidVersionAtLeast(23) || Settings.CanDrawOverlays(context)))
            PostOpenNotification(context, launch);
    }

    private static void PostOpenNotification(Context context, Intent launch)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        try
        {
            var manager = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
            manager.CreateNotificationChannel(new NotificationChannel(ChannelId, "BydShare", NotificationImportance.High));

            var pending = PendingIntent.GetActivity(context, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            var notification = new Notification.Builder(context, ChannelId)
                .SetContentTitle("BydShare")
                .SetContentText("BydShare je pripravený – ťukni pre otvorenie")
                .SetSmallIcon(Android.Resource.Drawable.IcMediaPlay)
                .SetContentIntent(pending)
                .SetFullScreenIntent(pending, true)
                .SetCategory(Notification.CategoryCall)
                .SetAutoCancel(true)
                .Build();
            manager.Notify(NotificationId, notification);
        }
        catch (Exception ex)
        {
            BydLog.W($"Fallback notification failed: {ex.Message}");
        }
    }
}
