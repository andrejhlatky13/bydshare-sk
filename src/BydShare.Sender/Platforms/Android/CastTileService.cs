using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Service.QuickSettings;

namespace BydShare.Sender.Cast;

/// <summary>Quick Settings tile "BydShare": starts (consent flow) or stops casting.</summary>
[Service(Name = "com.bydshare.sender.CastTileService", Label = "BydShare", Exported = true,
    Permission = "android.permission.BIND_QUICK_SETTINGS_TILE", Icon = "@android:drawable/ic_media_play")]
[IntentFilter(["android.service.quicksettings.action.QS_TILE"])]
public class CastTileService : TileService
{
    private readonly Handler _main = new(Looper.MainLooper!);

    public override void OnStartListening()
    {
        base.OnStartListening();
        CastStatus.Changed += OnStatusChanged;
        UpdateTile();
    }

    public override void OnStopListening()
    {
        CastStatus.Changed -= OnStatusChanged;
        base.OnStopListening();
    }

    public override void OnClick()
    {
        base.OnClick();
        if (CastStatus.IsProjecting)
        {
            StopService(new Intent(this, typeof(ScreenCastService)));
            return;
        }

        var intent = new Intent(this, typeof(MainActivity))
            .SetAction(ConsentNotifier.ActionRequestCast)
            .SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            var pending = PendingIntent.GetActivity(this, 3, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
            StartActivityAndCollapse(pending);
        }
        else
        {
#pragma warning disable CA1422 // Intent overload is the only one before API 34
            StartActivityAndCollapse(intent);
#pragma warning restore CA1422
        }
    }

    // CastStatus changes arrive from background threads; Tile APIs belong on the main looper.
    private void OnStatusChanged() => _main.Post(UpdateTile);

    private void UpdateTile()
    {
        var tile = QsTile;
        if (tile == null) return;
        tile.State = CastStatus.IsProjecting ? TileState.Active : TileState.Inactive;
        tile.Label = "BydShare";
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            tile.Subtitle = CastStatus.IsProjecting ? "Zrkadlí sa" : "Zastavené";
        tile.Icon = Icon.CreateWithResource(this, Android.Resource.Drawable.IcMediaPlay);
        tile.UpdateTile();
    }
}
