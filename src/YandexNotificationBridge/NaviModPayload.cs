namespace YandexNotificationBridge;

// Broadcast payload of the modded Navigator (YandexHUD/tools/NaviMod): one
// string of fields separated by \u0001; a missing value is "null" or "".
// Pure C# so the console test projects can exercise it without Android.
// The field order is fixed by HudBridge.smali (tools/NaviMod/README.ru.md):
// flag, action, distance, description, lanes, kinds, camera, etaDistance,
// etaTime, arrival, progress, trafficSeconds, trafficSignal, timestamp.
internal static class NaviModPayload
{
    internal const string ActionPanel = "ru.yandex.yandexnavi.hud.GUIDANCE_PANEL";
    internal const string ActionSpeedLimit = "ru.yandex.yandexnavi.hud.SPEED_LIMIT";

    // Broadcasts are pushed by the native guidance engine only when something
    // changes; a silent gap cannot be told from "navigation ended", so each kind
    // of data carries its own lifetime instead of expiring the whole snapshot:
    //  - the panel (maneuver, camera, ETA) changes every few seconds on a route;
    //  - lanes change only when the road layout changes, and the Navigator can
    //    stay quiet for half a minute between two lane panels;
    //  - the speed limit changes once per road.
    internal const int SnapshotTtlMs = 3000;
    // The exit number of a roundabout arrives on a single frame: the mod reads it
    // from the maneuver view, which can live in a different Navigator process than
    // the one that sends the one-hertz stream, so that process sees the number
    // once and never again for this ring. While the roundabout maneuver stays on
    // both sides the digit is still true, so it is held for as long as driving the
    // ring can take, instead of the usual three seconds a snapshot lives.
    internal const int RoundaboutExitHoldMs = 90000;
    internal const int LanesTtlMs = 120000;
    // Grace period for "no lanes" from a single view: the other lane views are
    // empty in the current guidance mode and would otherwise blank the row.
    internal const int LanesClearDelayMs = 2500;
    // How long a full lane row survives a one-cell fragment from another view.
    internal const int LanesFragmentGraceMs = 5000;
    internal const int SpeedLimitTtlMs = 300000;
    // A lane row belongs to one junction. The Navigator drops the lane panel the
    // moment the maneuver it referred to is behind, but the mod publishes a row
    // only when a view reports one, so nothing announces the loss: the row stayed
    // on the HUD for the rest of the run. Two cheap signals say the junction is
    // gone without any new hook in the mod: the guidance action changed, or the
    // distance to the maneuver grew past where the row was read (a repeated turn
    // keeps the same action, but the driver has driven through it).
    internal const double ManeuverAdvanceMeters = 120;
    // The mod is considered present while its broadcasts keep arriving; the
    // value is longer than the panel TTL because a paused guidance panel can be
    // silent for a while without the mod being gone.
    internal const int ModPresenceTtlMs = 30000;

    // Fixed prefix of the payload: flag, action, distance, description, lanes,
    // kinds. Everything after it is optional.
    private const int FieldKinds = 5;

    internal static BridgeState? Parse(string? data, long receivedAtUnixMilliseconds)
    {
        if (string.IsNullOrEmpty(data)) return null;
        var fields = data.Split('\u0001');
        // HudBridge sends the same leading fields for every path (flag, action,
        // distance, description, lanes, kinds); the trailing fields differ
        // between the background panel and the in-app balloon, and the panel may
        // add fields later. Read the timestamp from the end and treat the middle
        // fields as optional so a longer payload is not dropped.
        if (fields.Length <= FieldKinds) return null;
        long sourceTimestamp = fields.Length > FieldKinds + 1 &&
            long.TryParse(fields[^1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long parsed)
            ? parsed : receivedAtUnixMilliseconds;

        string? maneuver = MapManeuver(fields[1]);
        double? distance = ParseDistanceMeters(fields[2]);
        double? camera = fields.Length > 6 ? ParseDistanceMeters(fields[6]) : null;
        double? etaDistance = fields.Length > 7 ? ParseDistanceMeters(fields[7]) : null;
        double? etaTime = fields.Length > 8 ? ParseDurationSeconds(fields[8]) : null;
        // The in-app lane payload (v=h5) carries one more leading field than the
        // panel one: its lane set lands in field 5 and the kinds in field 6, so a
        // fixed pair of offsets dropped every lane packet the mod sent from the
        // UI hooks. Pick the pair by content instead of by index.
        int iLanes = string.IsNullOrEmpty(fields[4]) && fields.Length > 5 ? 5 : 4;
        string? lanes = TranslateLanes(fields[iLanes], iLanes + 1 < fields.Length ? fields[iLanes + 1] : "");
        // The mod appends the next maneuver right before the timestamp:
        // ... | nextAction | nextDistance | [v2: nextLanes | nextKinds] | ts. The
        // mod sends a raw drawable id there (its own classification is unreliable
        // across Navigator builds), so an action name and an id are both accepted.
        // Payload v2 has 18 fields; the tail is nextAction, nextDistance,
        // nextLanes, nextKinds, timestamp. An older 16-field build stops after
        // nextDistance, so the offsets are chosen by the payload length rather
        // than hardcoded: reading v1 with v2 offsets would take lanes for a
        // maneuver.
        //
        // The maneuver payload (17 fields) puts the next maneuver right before the
        // trailing pair of empty slots and the timestamp, so both shapes keep the
        // same distance from the end: nextAction, then nextDistance. Reading them
        // by a fixed index instead lost the next maneuver on every lane packet,
        // which is why G14 never arrived.
        bool v2 = fields.Length >= 18;
        // 17 and 18 field payloads end with ... nextAction, nextDistance, [nextLanes,
        // nextKinds,] timestamp, so both keep the same distance from the end. Only
        // the legacy 16-field panel stopped right after the timestamp offset, and
        // reading the maneuver payload with its offsets lost the next maneuver on
        // every frame — that is why G14 never arrived.
        int iNextAction = fields.Length >= 17 ? fields.Length - 5 : fields.Length - 3;
        int iNextDistance = fields.Length >= 17 ? fields.Length - 4 : fields.Length - 2;
        string? nextManeuver = fields.Length >= 3
            ? MapManeuver(fields[iNextAction]) ?? MapManeuverId(fields[iNextAction])
            : null;
        // The SDK list sometimes still holds the current maneuver in the "next"
        // slot right after it is entered; showing it twice reads as a wrong
        // arrow, so a duplicate is reported as "no next maneuver".
        if (nextManeuver is not null && maneuver is not null && nextManeuver == maneuver)
            nextManeuver = null;
        double nextDistance = nextManeuver is null ? 0 : ParseDistanceMeters(fields[iNextDistance]) ?? 0;
        // v2 fields 16/17: the lane set of the next intersection. "-" is the
        // mod's explicit "no next lane set", an absent pair means an older build.
        string? nextLanes = v2 ? TranslateLanes(fields[fields.Length - 3], fields[fields.Length - 2]) : null;

        // The roundabout exit number rides in field 4, which every other
        // maneuver leaves empty; the panel payload is the only one that sets it,
        // and only while a roundabout is the current maneuver.
        int roundaboutExit = 0;
        if (maneuver == "Roundabout" && fields.Length > 5 &&
            int.TryParse(fields[4], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int exitNumber) &&
            exitNumber is >= 1 and <= 99)
        {
            roundaboutExit = exitNumber;
        }

        bool active = maneuver is not null || lanes is not null || nextLanes is not null ||
            camera is not null || etaDistance is not null || etaTime is not null;
        if (!active) return null;

        return new BridgeState(
            Active: true, Maneuver: maneuver,
            NextTurnDistanceMeters: distance ?? 0, Road: null,
            RemainingDistanceMeters: etaDistance ?? 0, RemainingTimeSeconds: etaTime ?? 0,
            UpdatedAtUnixMilliseconds: receivedAtUnixMilliseconds, Sequence: 0,
            ObservedAtUnixMilliseconds: receivedAtUnixMilliseconds,
            CameraDistanceMeters: camera ?? 0,
            CameraObservedAtUnixMilliseconds: camera is null ? 0 : receivedAtUnixMilliseconds,
            Source: "navimod", Mode: "route", SourceTimestamp: sourceTimestamp,
            Lanes: lanes,
            LanesObservedAtUnixMilliseconds: lanes is null ? 0 : receivedAtUnixMilliseconds,
            NextLanes: nextLanes,
            NextLanesObservedAtUnixMilliseconds: nextLanes is null ? 0 : receivedAtUnixMilliseconds,
            ModPayloadVersion: v2 ? 2 : 1,
            NextManeuver: nextManeuver, NextManeuverDistanceMeters: nextDistance,
            RoundaboutExit: roundaboutExit);
    }

    // NaviKit Action enum -> internal maneuver label understood by
    // Esp32HudProtocol.KindOf and the C1 direction encoding.
    // The upcoming maneuver arrives as a drawable id (context_ra_turn_back_left,
    // context_ra_in_circular_movement, ...), so the same table is applied to the
    // id text: the Navigator would otherwise need a classifier in smali.
    internal static string? MapManeuverId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id == "null") return null;
        string value = id.ToLowerInvariant();
        if (value.Contains("turn_back")) return value.Contains("left") ? "UTurnLeft" : "UTurnRight";
        if (value.Contains("left135")) return "LeftSharp";
        if (value.Contains("right135")) return "RightSharp";
        if (value.Contains("left45")) return "LeftWide";
        if (value.Contains("right45")) return "RightWide";
        if (value.Contains("circular")) return "Roundabout";
        if (value.Contains("finish")) return "Finish";
        if (value.Contains("exit_left")) return "Left";
        if (value.Contains("exit_right")) return "Right";
        if (value.Contains("left")) return "Left";
        if (value.Contains("right")) return "Right";
        if (value.Contains("straight")) return "Straight";
        return null;
    }

    internal static string? MapManeuver(string action) => action switch
    {
        "LEFT" or "TURN_LEFT" => "Left",
        "RIGHT" or "TURN_RIGHT" => "Right",
        "SLIGHT_LEFT" => "LeftWide",
        "SLIGHT_RIGHT" => "RightWide",
        "HARD_LEFT" => "LeftSharp",
        "HARD_RIGHT" => "RightSharp",
        "UTURN_LEFT" => "UTurnLeft",
        "UTURN_RIGHT" => "UTurnRight",
        "STRAIGHT" or "DRIVE_STRAIGHT" => "Straight",
        "FINISH" => "Finish",
        // An exit from a roundabout or from a motorway is a normal turn in the
        // HUD arrow; only entering/leaving the ring itself is drawn as a circle.
        "EXIT_LEFT" => "Left",
        "EXIT_RIGHT" => "Right",
        "ENTER_ROUNDABOUT" or "LEAVE_ROUNDABOUT" or "EXIT_ROUNDABOUT" => "Roundabout",
        "FORK_LEFT" => "LeftFork",
        "FORK_RIGHT" => "RightFork",
        _ => null
    };

    // "150 м" -> 150, "1,2 км" -> 1200, "1 км 500 м" -> 1500; anything else
    // (including "на месте" and empty) is no value.
    internal static double? ParseDistanceMeters(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string cleaned = text.Replace('\u00A0', ' ').Replace('\u202F', ' ')
            .Replace(',', '.').Trim();
        double total = 0;
        bool any = false;
        foreach (var match in System.Text.RegularExpressions.Regex.Matches(cleaned,
            @"(?<num>\d+(?:\.\d+)?)\s*(?<unit>км|км\.|km|m|м)\.?",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (match is not System.Text.RegularExpressions.Match m ||
                !double.TryParse(m.Groups["num"].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double value)) continue;
            if (m.Groups["unit"].Value.Equals("км", StringComparison.OrdinalIgnoreCase) ||
                m.Groups["unit"].Value.Equals("км.", StringComparison.OrdinalIgnoreCase) ||
                m.Groups["unit"].Value.Equals("km", StringComparison.OrdinalIgnoreCase))
                value *= 1000;
            total += value;
            any = true;
        }
        return any ? total : null;
    }

    // "18 мин" -> 1080, "1 ч 20 мин" -> 4800, "30 сек" -> 30.
    internal static double? ParseDurationSeconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string cleaned = text.Replace('\u00A0', ' ').Replace('\u202F', ' ').Trim();
        double total = 0;
        bool any = false;
        foreach (var match in System.Text.RegularExpressions.Regex.Matches(cleaned,
            @"(?<num>\d+)\s*(?<unit>ч|час[а-я]*|мин|сек|м|с)\.?",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (match is not System.Text.RegularExpressions.Match m ||
                !double.TryParse(m.Groups["num"].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double value)) continue;
            total += m.Groups["unit"].Value.ToLowerInvariant() switch
            {
                "ч" or "час" or "часа" or "часов" or "h" => value * 3600,
                "сек" or "с" or "s" => value,
                _ => value * 60
            };
            any = true;
        }
        return any ? total : null;
    }

    // "60", "60 км/ч" -> 60; anything else is no value.
    internal static int? ParseSpeedLimit(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string cleaned = text.Replace('\u00A0', ' ').Trim();
        var match = System.Text.RegularExpressions.Regex.Match(cleaned, @"(?<num>\d+)");
        if (!match.Success) return null;
        if (!int.TryParse(match.Groups["num"].Value, out int value)) return null;
        return value;
    }

    // True when the cell really describes lanes: a grammar token, a drawable id
    // ("context_lane_right90_large"), or a LaneDirection enum name.
    private static bool IsLaneCell(string cell)
    {
        if (LaneMatcher.TryParseCell(cell, out _)) return true;
        if (cell.Contains("lane", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var part in cell.Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (MapDirection(part.TrimStart('!')) is not null) return true;
        return false;
    }

    // Mod lanes ("!RIGHT;LEFT|STRAIGHT;STRAIGHT", kind ids aligned by ';') ->
    // intermediate grammar ("R!,L+S,S") understood by LaneMatcher. A cell with
    // more than two directions is accepted by LaneMatcher and always goes out
    // as G12 (mask), never as G2.
    internal static string? TranslateLanes(string? dirs, string? kinds)
    {
        // "-" is the lane hook's explicit "the Navigator has no lane panel now".
        if (string.IsNullOrWhiteSpace(dirs) || dirs == "null" || dirs == "-") return null;
        var cells = dirs.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (cells.Length is < 1 or > LaneMatcher.MaxLanes) return null;
        // A payload field that holds something else (the panel writes "1" into the
        // same slot) is not a lane list: every real cell either names a drawable id,
        // a LaneDirection enum, or already parses as the grammar.
        if (!cells.Any(IsLaneCell))
            return null;
        var kindParts = (kinds ?? "").Split(';');
        var cellsOut = new List<string>();
        for (int i = 0; i < cells.Length; i++)
        {
            // The mod may append the lane kind to the cell itself (":bus"), which
            // is how the in-app hook reports it; the separate kinds field is used
            // when the SDK path fills it.
            var cellText = cells[i];
            int colon = cellText.IndexOf(':');
            string kindText = i < kindParts.Length ? kindParts[i] : "";
            if (colon >= 0)
            {
                kindText = cellText[(colon + 1)..];
                cellText = cellText[..colon];
            }
            // The mod also publishes a payload whose lane field is already the
            // intermediate grammar ("S", "L+S!", "R!"): a token that LaneMatcher
            // understands is passed through instead of being read as a drawable id,
            // otherwise "S" fell through to the type-only branch below.
            if (LaneMatcher.TryParseCell(cellText, out _))
            {
                int passthroughKind = MapKind(kindText);
                cellsOut.Add(cellText + (passthroughKind > 0 ? ":" + KindName(passthroughKind) : ""));
                continue;
            }
            var ids = cellText.Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(d => d.Trim()).Where(d => d.Length > 0).ToList();
            // One cell of the Navigator panel is one position on the road, even
            // when it shows several arrows: the highlighted direction and the
            // secondary (dimmed) ones belong to the same lane, so they stay in a
            // single G12 record and the HUD draws them inside one cell.
            string? primaryId = ids.FirstOrDefault(d => d.StartsWith('!'));
            var secondaryIds = ids.Where(d => !d.StartsWith('!')).ToList();
            var primaryToken = primaryId is null ? null : MapDirection(primaryId.TrimStart('!'));
            var secondaryTokens = secondaryIds.Select(d => MapDirection(d))
                .Where(t => t is not null).Distinct().ToList();
            // The Navigator repeats the highlighted direction inside the secondary
            // list, so without this the same arrow would be drawn twice.
            if (primaryToken is not null) secondaryTokens.RemoveAll(t => t == primaryToken);
            int kind = MapKind(kindText);
            string kindSuffix = kind > 0 ? ":" + KindName(kind) : "";

            var cellTokens = new List<string>();
            if (primaryToken is not null)
            {
                // One cell: the highlighted direction first, then the alternatives
                // of the same cell, then the "~" list that marks them dimmed.
                string mask = string.Join("+", new[] { primaryToken }.Concat(secondaryTokens));
                string dim = secondaryTokens.Count > 0 ? "~" + string.Join("+", secondaryTokens) : "";
                cellTokens.Add(mask + "!" + dim + kindSuffix);
            }
            else if (secondaryTokens.Count > 0)
            {
                // No highlight at all: the whole set is an alternative.
                cellTokens.Add(string.Join("+", secondaryTokens) + kindSuffix);
            }
            else
            {
                // A cell that carries only a lane kind (bus, tram, bike) has no
                // direction of its own in the data, and the Navigator draws it as
                // "straight ahead". Publishing it as an unknown direction made the
                // whole set collapse to "?" and the HUD panel went blank, so the
                // type-only cell keeps the straight arrow and its kind icon.
                cellTokens.Add("S" + kindSuffix);
            }
            cellsOut.AddRange(cellTokens);
        }
        if (cellsOut.Count > LaneMatcher.MaxLanes) return null;
        string translated = string.Join(",", cellsOut);
        return LaneMatcher.TryParseList(translated, out var parsed) ? translated : null;
    }

    // LaneDirection enum name -> grammar token (LaneMatcher order). The in-app
    // balloon (hook H5) carries drawable ids instead of enums, e.g.
    // "context_lane_left45_large"; they are mapped by their name fragments.
    internal static string? MapDirection(string name)
    {
        string? exact = name switch
        {
            "STRAIGHT_AHEAD" => "S",
            "LEFT45" => "SL",
            "LEFT90" => "L",
            "LEFT135" => "L135",
            "LEFT180" => "U",
            "RIGHT45" => "SR",
            "RIGHT90" => "R",
            "RIGHT135" => "R135",
            "RIGHT180" => "UR",
            "LEFT_SHIFT" => "SHL",
            "RIGHT_SHIFT" => "SHR",
            "LEFT_FROM_RIGHT" => "LFR",
            "RIGHT_FROM_LEFT" => "RFL",
            _ => null
        };
        return exact ?? MapDirectionId(name);
    }

    // Drawable name fragments, longest/most specific first: "rightfromleft" and
    // "leftfromright" must win over the plain left/right checks.
    internal static string? MapDirectionId(string id)
    {
        if (string.IsNullOrEmpty(id) || id == "null") return null;
        string value = id.ToLowerInvariant();
        if (value.Contains("leftfromright")) return "LFR";
        if (value.Contains("rightfromleft")) return "RFL";
        if (value.Contains("leftshift")) return "SHL";
        if (value.Contains("rightshift")) return "SHR";
        // The in-app balloons carry drawable ids, and their vocabulary is not the
        // enum one: "context_lane_turn_left_large", "context_lane_turnaround_...".
        if (value.Contains("uturn") || value.Contains("u_turn") || value.Contains("turnaround") ||
            value.Contains("turn_around")) return "U";
        if (value.Contains("left180")) return "U";
        if (value.Contains("right180")) return "UR";
        if (value.Contains("left135")) return "L135";
        if (value.Contains("right135")) return "R135";
        if (value.Contains("left90") || value.Contains("turn_left") || value.Contains("left_turn")) return "L";
        if (value.Contains("right90") || value.Contains("turn_right") || value.Contains("right_turn")) return "R";
        if (value.Contains("left45")) return "SL";
        if (value.Contains("right45")) return "SR";
        if (value.Contains("straight")) return "S";
        return null;
    }

    // Lane kind image id (ResourceId.internalId, e.g. "lane_kind_bus_*") ->
    // protocol lane_kind value. The exact id format comes from the H2 probe.
    internal static int MapKind(string imageId)
    {
        if (string.IsNullOrEmpty(imageId) || imageId == "null") return 0;
        if (imageId.Contains("tram", StringComparison.OrdinalIgnoreCase)) return 2;
        if (imageId.Contains("bike", StringComparison.OrdinalIgnoreCase)) return 3;
        if (imageId.Contains("taxi", StringComparison.OrdinalIgnoreCase)) return 4;
        if (imageId.Contains("bus", StringComparison.OrdinalIgnoreCase)) return 1;
        return 0;
    }

    private static string KindName(int kind) => kind switch
    {
        1 => "bus", 2 => "tram", 3 => "bike", 4 => "taxi", _ => ""
    };
}

// Holder of the latest mod snapshot; BridgeHub serves it while fresh and
// falls back to the screen/notification readers when it expires. The panel
// (maneuver/eta/camera) and the lane row arrive as separate broadcasts: the
// in-app balloon sends lanes only, the background panel sends the rest without
// lanes. They are merged here so a panel update never wipes fresh lanes.
internal static class NaviModState
{
    private static BridgeState _panel = BridgeState.Inactive;
    private static string? _lanes;
    private static long _lanesAt;
    private static long _lanesClearAt;
    private static string? _lanesManeuver;
    private static double _lanesDistance;
    private static int _speedKph;
    private static long _speedAt;
    private static long _etaAt;
    private static long _nextAt;
    private static long _exitAt;
    private static int _exitNumber;
    private static string? _lastRawPayload;

    // Last payload as the mod sent it, before any interpretation. Used by the
    // lane run probe so a replay can show what the mod actually published.
    internal static string? LastRawPayload => _lastRawPayload;

    internal static bool Apply(string data, long receivedAtUnixMilliseconds)
    {
        _lastRawPayload = data;
        // Four different views can report lanes, and some of them are empty in
        // the current guidance mode. A single empty report must not wipe a row
        // that another view is drawing, so "-" only schedules a hide; a real row
        // arriving within the grace period cancels it.
        var raw = data.Split('\u0001');
        if (raw.Length > 4 && raw[4] == "-")
            _lanesClearAt = receivedAtUnixMilliseconds + NaviModPayload.LanesClearDelayMs;

        if (NaviModPayload.Parse(data, receivedAtUnixMilliseconds) is not { } state) return false;

        // Drop a row that belongs to a junction already behind us before a new
        // row can be adopted below, so a stale set never outlives its maneuver.
        if (_lanes is not null && state.Maneuver is not null)
        {
            // The row can be published while the maneuver is still unknown (a
            // lane-only report). Adopt the first maneuver we see as the base,
            // otherwise both checks below stay disabled for the whole row.
            if (_lanesManeuver is null)
            {
                _lanesManeuver = state.Maneuver;
                _lanesDistance = state.NextTurnDistanceMeters;
            }

            bool actionChanged = state.Maneuver != _lanesManeuver;
            bool junctionPassed = state.Maneuver == _lanesManeuver &&
                state.NextTurnDistanceMeters > _lanesDistance + NaviModPayload.ManeuverAdvanceMeters;
            if (actionChanged || junctionPassed)
            {
                _lanes = null;
                _lanesAt = 0;
                _lanesClearAt = 0;
                _lanesManeuver = null;
                _lanesDistance = 0;
            }
        }

        if (state.Lanes is not null)
        {
            // A view can report a partial set while the panel is being rebuilt:
            // one plain cell, no highlighted arrow, while another view has just
            // published the whole row. Replacing the row with that fragment made
            // the HUD show a single straight arrow instead of the real set, so a
            // one-cell set without a recommendation only wins when the stored row
            // is already stale.
            bool fragment = state.Lanes.IndexOf(',') < 0 &&
                            state.Lanes.IndexOf('!') < 0 &&
                            _lanes is not null && _lanes.IndexOf(',') >= 0 &&
                            receivedAtUnixMilliseconds - _lanesAt <= NaviModPayload.LanesFragmentGraceMs;
            if (!fragment)
            {
                _lanes = state.Lanes;
                _lanesAt = receivedAtUnixMilliseconds;
                _lanesClearAt = 0;
                // Remember which junction this row describes: the row is only
                // valid while that maneuver is still ahead (see Fresh).
                _lanesManeuver = state.Maneuver ?? _panel.Maneuver;
                _lanesDistance = state.Maneuver is not null
                    ? state.NextTurnDistanceMeters
                    : _panel.NextTurnDistanceMeters;
            }
        }
        var next = WithSpeedLimit(state with { Lanes = null }, receivedAtUnixMilliseconds);
        // The mod reports the same guidance action twice a second in two shapes:
        // the panel (road, destination ETA, camera, roundabout exit) and the
        // maneuver (action and distance only). The two arrive alternately, so
        // replacing the stored snapshot wholesale made the HUD alternate as
        // well: the remaining distance/time, the next maneuver and the
        // roundabout exit number blinked once a second. Each group keeps the last
        // value it published until that value ages out.
        long age = receivedAtUnixMilliseconds;
        if (next.RemainingDistanceMeters > 0 || next.RemainingTimeSeconds > 0)
            _etaAt = age;
        else if (_panel.RemainingDistanceMeters > 0 && age - _etaAt <= NaviModPayload.SnapshotTtlMs)
            next = next with
            {
                RemainingDistanceMeters = _panel.RemainingDistanceMeters,
                RemainingTimeSeconds = _panel.RemainingTimeSeconds
            };
        if (next.NextManeuver is not null)
            _nextAt = age;
        else if (_panel.NextManeuver is not null && age - _nextAt <= NaviModPayload.SnapshotTtlMs)
            next = next with
            {
                NextManeuver = _panel.NextManeuver,
                NextManeuverDistanceMeters = _panel.NextManeuverDistanceMeters
            };
        if (next.RoundaboutExit > 0)
        {
            _exitNumber = next.RoundaboutExit;
            _exitAt = age;
        }
        // An exit number belongs to one roundabout: carrying it onto a different
        // maneuver would print "exit 2" for a plain turn. The number is reported
        // only while the Navigator is on the exit leg of the ring, and a lane-only
        // broadcast (maneuver absent) lands in between, so the stored digit is held
        // for as long as driving the ring can take and dropped by any other action.
        else if (next.Maneuver is null && _exitNumber > 0 &&
                 age - _exitAt <= NaviModPayload.RoundaboutExitHoldMs)
            next = next with { RoundaboutExit = _exitNumber };
        else if (next.Maneuver == "Roundabout" && _exitNumber > 0 &&
                 age - _exitAt <= NaviModPayload.RoundaboutExitHoldMs)
            next = next with { RoundaboutExit = _exitNumber };
        else if (next.Maneuver is not null)
            _exitNumber = 0;
        _panel = next;
        return true;
    }

    private static void ClearSpeedLimit()
    {
        Volatile.Write(ref _speedKph, 0);
        Volatile.Write(ref _speedAt, 0);
    }

    // Presence of the mod: every guidance broadcast carries the mod version in
    // "v". The app behaves the same without it (notification reader), but the UI
    // and the probe need to say which Navigator is running, because foreground
    // lanes only exist with the mod.
    internal static string? ModVersion { get; private set; }
    internal static long ModSeenAt { get; private set; }

    internal static void MarkMod(string? version, long receivedAtUnixMilliseconds)
    {
        if (!string.IsNullOrWhiteSpace(version)) ModVersion = version;
        ModSeenAt = receivedAtUnixMilliseconds;
    }

    internal static bool ModActive(long now) => ModSeenAt >= now - NaviModPayload.ModPresenceTtlMs;

    internal static void ApplySpeedLimit(string? value, long receivedAtUnixMilliseconds)
    {
        if (NaviModPayload.ParseSpeedLimit(value) is not { } kph) return;
        Volatile.Write(ref _speedKph, kph);
        Volatile.Write(ref _speedAt, receivedAtUnixMilliseconds);
        _panel = WithSpeedLimit(_panel, receivedAtUnixMilliseconds);
    }

    private static BridgeState WithSpeedLimit(BridgeState state, long receivedAtUnixMilliseconds)
    {
        int kph = Volatile.Read(ref _speedKph);
        long at = Volatile.Read(ref _speedAt);
        return kph is >= 5 and <= 200 && receivedAtUnixMilliseconds - at <= NaviModPayload.SpeedLimitTtlMs
            ? state with { SpeedLimitKph = kph } : state;
    }

    internal static BridgeState? Fresh(long now)
    {
        var panel = _panel;
        bool panelFresh = panel.ObservedAtUnixMilliseconds >= now - NaviModPayload.SnapshotTtlMs;
        // While the guidance panel keeps arriving the Navigator is still guiding
        // and still drawing the same lane row, so the row's stamp follows the
        // panel. Otherwise a row published once would age out on the HUD five
        // seconds later even though the panel never left the screen. When the
        // guidance stops, nothing refreshes the stamp and the row expires.
        long lanesAt = _lanesAt;
        if (_lanes is not null && panelFresh && panel.ObservedAtUnixMilliseconds > lanesAt)
            lanesAt = panel.ObservedAtUnixMilliseconds;
        bool lanesFresh = _lanes is not null && lanesAt >= now - NaviModPayload.LanesTtlMs &&
            (_lanesClearAt == 0 || now < _lanesClearAt);
        if (!panelFresh && !lanesFresh)
        {
            // The speed limit has its own TTL and its own hook, so it keeps
            // reaching the HUD while the guidance panel is silent (foreground,
            // rerouting): publish a route state that carries only G5.
            int kph = Volatile.Read(ref _speedKph);
            long at = Volatile.Read(ref _speedAt);
            if (kph is >= 5 and <= 200 && at >= now - NaviModPayload.SpeedLimitTtlMs)
                return BridgeState.Inactive with
                {
                    Active = true, Mode = "route", SpeedLimitKph = kph,
                    ObservedAtUnixMilliseconds = at, UpdatedAtUnixMilliseconds = at
                };
            return null;
        }
        var state = panelFresh
            ? panel
            : BridgeState.Inactive with
            {
                Active = true, Mode = "route",
                ObservedAtUnixMilliseconds = _lanesAt, UpdatedAtUnixMilliseconds = _lanesAt
            };
        if (lanesFresh)
            state = state with { Lanes = _lanes, LanesObservedAtUnixMilliseconds = lanesAt };
        return state;
    }
}
