#if DEBUG
using Android.Content;
using System.Text;
using System.Text.Json.Nodes;
using YandexNotificationBridge;

namespace YandexHudHeadUnit;

// Explicit ADB test only. Records what the app would put on the characteristic,
// one JSONL line per 250 ms: the encoded frame, its fragmentation chunks with the
// real gaps, the group list, the full bridge snapshot, the last raw mod payload and
// why the lane group is absent. Nothing is transmitted, so a run works with no HUD
// attached. Excluded from the distributable Release APK.
internal static class LaneRunProbe
{
    private const int PeriodMs = 250;
    private const int ChunkGapMs = 50;
    private const int MinMtu = 23;
    private const int MaxMtu = 517;

    internal static async Task RunAsync(Context context, int seconds = 120, int mtu = 23, string? directory = null)
    {
        string dir = string.IsNullOrWhiteSpace(directory) ? context.CacheDir!.AbsolutePath : directory!;
        string path = Path.Combine(dir, "lane-run.jsonl");
        try
        {
            Directory.CreateDirectory(dir);
            using var output = new StreamWriter(path, false);
            int samples = Math.Clamp(seconds, 1, 3600) * 1000 / PeriodMs;
            int clampedMtu = Math.Clamp(mtu, MinMtu, MaxMtu);
            var encoder = new Esp32HudEncoder();
            for (int seq = 1; seq <= samples; seq++)
            {
                try
                {
                    var state = await BridgeHub.ReadAsync();
                    long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    long mono = Android.OS.SystemClock.ElapsedRealtime();
                    byte[] frame = encoder.BuildState(state, true, now);
                    var chunks = Esp32HudProtocol.Fragment(frame, clampedMtu);
                    string line = Describe(state, frame, chunks, clampedMtu, mono, now, seq);
                    await output.WriteLineAsync(line);
                    await output.FlushAsync();
                }
                catch (Exception ex) { Android.Util.Log.Error("YhudLaneRun", ex.ToString()); }
                await Task.Delay(PeriodMs);
            }
            Android.Util.Log.Info("YhudLaneRun", "lane run complete samples=" + samples + " path=" + path);
        }
        catch (Exception ex) { Android.Util.Log.Error("YhudLaneRun", ex.ToString()); }
    }

    private static string Describe(YandexNotificationBridge.BridgeState state, byte[] frame,
        IReadOnlyList<byte[]> chunks, int mtu, long mono, long now, int seq)
    {
        var groups = GroupIds(frame);
        // Group ids are the protocol ids, not their ordinal: G2 (lanes v1) is 0x03
        // and G12 (lanes v2) is 0x0D. Group 0x02 is G1, the maneuver — testing for
        // "2" made every frame look like it carried lanes.
        bool hasLanes = groups.Contains("3") || groups.Contains("13");
        string? lanesSkip = hasLanes
            ? null
            : state.Lanes is null ? "no-row" : "lane-group-missing";

        var chunkNodes = new JsonArray();
        for (int i = 0; i < chunks.Count; i++)
            chunkNodes.Add(new JsonObject
            {
                ["i"] = i,
                ["at"] = i * ChunkGapMs,
                ["hex"] = Convert.ToHexString(chunks[i]),
            });

        var groupNodes = new JsonArray();
        foreach (var id in groups) groupNodes.Add(id);

        var snapshot = new JsonObject
        {
            ["Active"] = state.Active,
            ["Mode"] = state.Mode,
            ["Maneuver"] = state.Maneuver,
            ["NextManeuver"] = state.NextManeuver,
            ["NextTurnDistanceMeters"] = state.NextTurnDistanceMeters,
            ["Road"] = state.Road,
            ["Lanes"] = state.Lanes,
            ["LanesObservedAtUnixMilliseconds"] = state.LanesObservedAtUnixMilliseconds,
            ["NextLanes"] = state.NextLanes,
            ["NextLanesObservedAtUnixMilliseconds"] = state.NextLanesObservedAtUnixMilliseconds,
            ["RemainingDistanceMeters"] = state.RemainingDistanceMeters,
            ["RemainingTimeSeconds"] = state.RemainingTimeSeconds,
            ["Source"] = state.Source,
            ["SourceTimestamp"] = state.SourceTimestamp,
            ["ModPayloadVersion"] = state.ModPayloadVersion,
        };

        var line = new JsonObject
        {
            ["t"] = mono,
            ["wall"] = now,
            ["seq"] = seq,
            ["mtu"] = mtu,
            ["frameLen"] = frame.Length,
            ["frame"] = Convert.ToHexString(frame),
            ["chunks"] = chunkNodes,
            ["groups"] = groupNodes,
            ["hasLanesGroup"] = hasLanes,
            ["lanesSkip"] = lanesSkip,
            ["state"] = snapshot,
            ["raw"] = NaviModState.LastRawPayload,
        };
        return line.ToJsonString();
    }

    private static List<string> GroupIds(byte[] message)
    {
        var ids = new List<string>(12);
        int i = 8;
        while (i + 2 <= message.Length - 2)
        {
            byte group = message[i];
            byte length = message[i + 1];
            if (i + 2 + length > message.Length - 2) { ids.Add("bad"); break; }
            ids.Add(group.ToString());
            i += 2 + length;
        }
        return ids;
    }
}
#endif
