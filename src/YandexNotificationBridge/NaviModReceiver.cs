using Android.Content;
using Android.Util;

namespace YandexNotificationBridge;

// Receives the guidance broadcasts of the modded Navigator (tools/NaviMod).
// Registered dynamically in HudService with RECEIVER_EXPORTED: the sender is
// a different package (the Navigator mod), so the receiver must be exported.
internal sealed class NaviModReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action is null) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (intent.Action == NaviModPayload.ActionSpeedLimit)
        {
            // "v" of this broadcast is the speed value, not the mod version.
            string? speed = intent.GetStringExtra("v");
            NaviModState.MarkMod(null, now);
            NaviModState.ApplySpeedLimit(speed, now);
            Log.Info("YandexHudMod", "speed limit broadcast: " + (speed ?? "null"));
            return;
        }
        if (intent.Action == NaviModPayload.ActionPanel && intent.GetStringExtra("d") is { } data)
        {
            NaviModState.MarkMod(intent.GetStringExtra("v"), now);
            bool applied = NaviModState.Apply(data, now);
            Log.Info("YandexHudMod", "panel broadcast v=" + (intent.GetStringExtra("v") ?? "-") +
                " applied=" + applied +
                " fields=" + (data.Split('\u0001').Length) + " data=" + data.Replace('\u0001', '|'));
        }
    }
}
