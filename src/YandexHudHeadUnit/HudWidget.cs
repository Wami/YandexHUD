#if PHONE
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;

namespace YandexHudHeadUnit;

// Home-screen widget: one tap to connect to the saved HUD, one tap to exit.
// Start must go through the activity because Android 12+ blocks a
// foreground-service start from a background broadcast. Stop uses the
// broadcast receiver: it only stops the service and never needs a visible UI.
[BroadcastReceiver(Name = BuildFlavor.ComponentNamespace + ".HudWidget", Exported = true, Label = BuildFlavor.AppLabel,
    Icon = "@drawable/hud_icon")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hud_widget_provider")]
public sealed class HudWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null || appWidgetManager is null || appWidgetIds is null) return;
        foreach (int id in appWidgetIds) appWidgetManager.UpdateAppWidget(id, Build(context));
    }

    internal static RemoteViews Build(Context context)
    {
        var views = new RemoteViews(context.PackageName!, Resource.Layout.hud_widget);
        views.SetOnClickPendingIntent(Resource.Id.hud_widget_start, Pending(context, HudCommand.Connect, 20));
        views.SetOnClickPendingIntent(Resource.Id.hud_widget_stop, Pending(context, HudCommand.Exit, 21));
        return views;
    }

    private static PendingIntent? Pending(Context context, HudCommand command, int requestCode)
    {
        string? action = HudAutomation.Action(context.PackageName!, command);
        var flags = PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;
        return command == HudCommand.Connect
            ? PendingIntent.GetActivity(context, requestCode,
                new Intent(context, typeof(HudControlActivity)).SetAction(action), flags)
            : PendingIntent.GetBroadcast(context, requestCode,
                new Intent(context, typeof(HudControlReceiver)).SetAction(action), flags);
    }
}
#endif
