using System.Buffers.Binary;
using System.Text;
using LaneGrammar = YandexNotificationBridge.LaneMatcher;
using LaneV2 = YandexNotificationBridge.LaneCell;
using SourceState = YandexNotificationBridge.BridgeState;

namespace YandexHudHeadUnit;

// Encoder for the frozen ESP32 HUD BLE protocol v1. This file is deliberately
// Android-free so the console test project can exercise it without a device.
internal static class Esp32HudProtocol
{
    // The mod repeats the last lane row about every 5 s (measured 2026-11-23),
    // so a snapshot is judged stale a little later than that: the window only
    // has to outlive the repeat interval, not the whole guidance.
    internal const int ManeuverFreshMs = 6000;
    internal const int CameraFreshMs = 10000;
    internal const int ManeuverHoldMs = 4000;
    internal const int MaxTextBytes = 64;

    // A type=1 message MUST NOT exceed 197 bytes (protocol section 7.1 rule 14).
    internal const int MaxSnapshotBytes = 197;

    // Whole groups the encoder may drop for the budget, in the order rule 14 fixes.
    // G15 goes first: the second lane set is not drawn in this iteration.
    private static readonly byte[] DroppableGroups =
    [
        Esp32HudProtocolConstants.GroupG15_LANES_NEXT,
        Esp32HudProtocolConstants.GroupG10_META,
        Esp32HudProtocolConstants.GroupG7_ROAD_EVENT,
        Esp32HudProtocolConstants.GroupG6_CAMERA,
        Esp32HudProtocolConstants.GroupG5_SPEED_LIMIT
    ];

    // G2 carries exactly one simple direction per cell (protocol section 7.1 rule 13).
    private static readonly (ushort Mask, byte Direction)[] SimpleLaneDirections =
    [
        (Esp32HudProtocolConstants.LaneManeuverMaskStraight, Esp32HudProtocolConstants.LANE_DIRECTION_STRAIGHT),
        (Esp32HudProtocolConstants.LaneManeuverMaskLeft90, Esp32HudProtocolConstants.LANE_DIRECTION_LEFT),
        (Esp32HudProtocolConstants.LaneManeuverMaskRight90, Esp32HudProtocolConstants.LANE_DIRECTION_RIGHT),
        (Esp32HudProtocolConstants.LaneManeuverMaskRight45, Esp32HudProtocolConstants.LANE_DIRECTION_SLIGHT_RIGHT),
        (Esp32HudProtocolConstants.LaneManeuverMaskLeft180, Esp32HudProtocolConstants.LANE_DIRECTION_U_TURN_LEFT)
    ];

    // One bit per direction, bits 13..15 are reserved (protocol section 6.7).
    private const ushort LaneMaskBits = 0x1FFF;

    internal static byte ModeOf(SourceState state) => state.Mode switch
    {
        "route" when state.Active => Esp32HudProtocolConstants.MODE_ROUTE,
        "route" => Esp32HudProtocolConstants.MODE_IDLE,
        "free" => Esp32HudProtocolConstants.MODE_FREE,
        "idle" => Esp32HudProtocolConstants.MODE_IDLE,
        _ => state.Active ? Esp32HudProtocolConstants.MODE_ROUTE : Esp32HudProtocolConstants.MODE_IDLE
    };

    internal static byte KindOf(string? maneuver) => maneuver switch
    {
        "Left" => Esp32HudProtocolConstants.MANEUVER_KIND_LEFT,
        "Right" => Esp32HudProtocolConstants.MANEUVER_KIND_RIGHT,
        "LeftWide" or "LeftFork" => Esp32HudProtocolConstants.MANEUVER_KIND_LEFT_WIDE,
        "RightWide" or "RightFork" => Esp32HudProtocolConstants.MANEUVER_KIND_RIGHT_WIDE,
        "LeftSharp" => Esp32HudProtocolConstants.MANEUVER_KIND_LEFT_SHARP,
        "RightSharp" => Esp32HudProtocolConstants.MANEUVER_KIND_RIGHT_SHARP,
        "UTurnLeft" => Esp32HudProtocolConstants.MANEUVER_KIND_U_TURN_LEFT,
        "UTurnRight" => Esp32HudProtocolConstants.MANEUVER_KIND_U_TURN_RIGHT,
        "Straight" => Esp32HudProtocolConstants.MANEUVER_KIND_STRAIGHT,
        "Finish" => Esp32HudProtocolConstants.MANEUVER_KIND_FINISH,
        "Rerouting" => Esp32HudProtocolConstants.MANEUVER_KIND_REROUTING,
        "Roundabout" => Esp32HudProtocolConstants.MANEUVER_KIND_ROUNDABOUT,
        _ => 0
    };

    internal static bool IsFresh(long stamp, long now, int maxAgeMs) =>
        stamp > 0 && stamp <= now + 5000 && now - stamp <= maxAgeMs;

    internal static byte[] EncodeState(SourceState state, bool lanesEnabled, long now, uint sequence,
        bool includeMeta = true) =>
        EncodeSnapshot(state, now, sequence,
            lanesEnabled ? ParseLanes(state.Lanes, state.LanesObservedAtUnixMilliseconds, now) : null,
            includeMeta);

    // Lanes arrive pre-parsed so a caller can pass wire-ready cells (including a
    // lane kind the Lanes grammar cannot express yet) without touching the string.
    // nextLanes is the lane set of the following intersection (G15) and etaMinutes
    // the arrival time as minutes from local midnight (G16); both are optional
    // additive groups.
    internal static byte[] EncodeSnapshot(SourceState state, long now, uint sequence,
        IReadOnlyList<LaneV2>? lanesV2, bool includeMeta = true,
        IReadOnlyList<LaneV2>? nextLanes = null, int? etaMinutes = null)
    {
        var groups = CollectGroups(state, now, lanesV2, includeMeta, nextLanes, etaMinutes);
        var message = BuildMessage(Esp32HudProtocolConstants.TypeStateSnapshot, sequence, groups);
        if (message.Length <= MaxSnapshotBytes) return message;

        // Rule 14: drop whole groups greedily, stop at the first snapshot that fits.
        foreach (byte group in DroppableGroups)
        {
            if (!DropGroup(groups, group)) continue;
            message = BuildMessage(Esp32HudProtocolConstants.TypeStateSnapshot, sequence, groups);
            if (message.Length <= MaxSnapshotBytes) return message;
        }
        return message;
    }

    private static List<(byte Group, byte[] Value)> CollectGroups(SourceState state, long now,
        IReadOnlyList<LaneV2>? lanesV2, bool includeMeta,
        IReadOnlyList<LaneV2>? nextLanes = null, int? etaMinutes = null)
    {
        var groups = new List<(byte Group, byte[] Value)>(11);
        byte mode = ModeOf(state);
        bool route = mode == Esp32HudProtocolConstants.MODE_ROUTE;
        bool free = mode == Esp32HudProtocolConstants.MODE_FREE;
        bool driving = route || free;
        bool fresh = IsFresh(state.ObservedAtUnixMilliseconds, now, ManeuverFreshMs);
        bool rerouting = state.Maneuver == "Rerouting";

        AddGroup(groups, Esp32HudProtocolConstants.GroupG0_SESSION, [mode]);

        if (route && fresh)
        {
            byte kind = KindOf(state.Maneuver);
            if (kind != 0)
            {
                uint distance = kind == Esp32HudProtocolConstants.MANEUVER_KIND_REROUTING
                    ? 0
                    : (uint)Clamp(state.NextTurnDistanceMeters, 0, 2_000_000);
                var value = new byte[5];
                value[0] = kind;
                BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(1), distance);
                AddGroup(groups, Esp32HudProtocolConstants.GroupG1_MANEUVER, value);
            }

            if (state.Maneuver == "Roundabout" && state.RoundaboutExit is >= 1 and <= 99)
                AddGroup(groups, Esp32HudProtocolConstants.GroupG11_ROUNDABOUT_EXIT, [(byte)state.RoundaboutExit]);

            // G14: the maneuver after the current one. Absent means "there is
            // no next maneuver", and the receiver clears the arrow it drew.
            if (KindOf(state.NextManeuver) is var nextKind and not 0 and not Esp32HudProtocolConstants.MANEUVER_KIND_REROUTING)
            {
                var nextValue = new byte[5];
                nextValue[0] = nextKind;
                BinaryPrimitives.WriteUInt32LittleEndian(nextValue.AsSpan(1),
                    (uint)Clamp(state.NextManeuverDistanceMeters, 0, 2_000_000));
                AddGroup(groups, Esp32HudProtocolConstants.GroupG14_NEXT_MANEUVER, nextValue);
            }
            if (!rerouting && EncodeLanes(lanesV2) is { } lanes)
            {
                AddGroup(groups, lanes.Group, lanes.Value);
                // G17 rides with the main set only: it describes the cells of G12
                // (protocol 5.17), so a G2 panel never carries it.
                if (lanes.Group == Esp32HudProtocolConstants.GroupG12_LANES_V2 &&
                    TryEncodeLanesEmphasis(lanesV2, out var emphasis))
                {
                    AddGroup(groups, Esp32HudProtocolConstants.GroupG17_LANES_EMPHASIS, emphasis);
                }
            }

            // G15: the next intersection's lanes, always in the G12 layout (spec
            // 5.15) — a simple next set is not downgraded to G2, because G2 is the
            // main panel. It never repeats the main set: a duplicate only costs
            // budget, and the receiver would store what it already draws.
            if (!rerouting && TryEncodeLanesV2(nextLanes, out var nextLaneBytes) &&
                !SameLanes(lanesV2, nextLanes))
            {
                AddGroup(groups, Esp32HudProtocolConstants.GroupG15_LANES_NEXT, nextLaneBytes);
            }

            // G16: arrival time as minutes from local midnight; the HUD formats
            // the clock. Out of range means "no ETA", never a wrapped value.
            if (etaMinutes is >= 0 and <= 1439)
                AddU16(groups, Esp32HudProtocolConstants.GroupG16_ETA_LOCAL, (ushort)etaMinutes.Value);

            AddText(groups, Esp32HudProtocolConstants.GroupG3_NEXT_STREET, state.Road);
        }

        if (driving)
        {
            AddText(groups, Esp32HudProtocolConstants.GroupG4_CURRENT_STREET, state.CurrentRoad);

            if (state.SpeedLimitKph is >= 5 and <= 200)
                AddGroup(groups, Esp32HudProtocolConstants.GroupG5_SPEED_LIMIT, [(byte)state.SpeedLimitKph]);
        }

        if (driving && !rerouting &&
            IsFresh(state.CameraObservedAtUnixMilliseconds, now, CameraFreshMs) &&
            state.CameraDistanceMeters is >= 1 and <= 5000)
        {
            AddU16(groups, Esp32HudProtocolConstants.GroupG6_CAMERA, (ushort)state.CameraDistanceMeters);
        }

        if (driving && RoadEventKind(state.RoadEvent) is { } eventKind)
        {
            var value = new byte[3];
            value[0] = eventKind;
            BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(1), (ushort)Clamp(state.RoadEventDistanceMeters, 0, 5000));
            AddGroup(groups, Esp32HudProtocolConstants.GroupG7_ROAD_EVENT, value);
        }

        if (route && fresh && Remaining(state.RemainingDistanceMeters, state.RemainingTimeSeconds) is { } remaining)
        {
            var value = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(value, remaining.Distance);
            BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(4), remaining.Time);
            AddGroup(groups, Esp32HudProtocolConstants.GroupG8_REMAINING, value);
        }

        if (includeMeta && state.ObservedAtUnixMilliseconds > 0)
        {
            var value = new byte[10];
            value[0] = state.Source == "screen"
                ? Esp32HudProtocolConstants.G10_SOURCE_SCREEN
                : Esp32HudProtocolConstants.G10_SOURCE_NOTIFICATION;
            value[1] = (byte)(state.ScreenReaderConnected ? 1 : 0);
            BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(2), state.ObservedAtUnixMilliseconds);
            AddGroup(groups, Esp32HudProtocolConstants.GroupG10_META, value);
        }

        return groups;
    }

    // Rule 13: G2 only when every cell holds one simple direction and no lane kind;
    // a compound cell, an unknown sign or a lane class goes out as G12. Never both.
    private static (byte Group, byte[] Value)? EncodeLanes(IReadOnlyList<LaneV2>? lanes)
    {
        if (lanes is null || lanes.Count is < 1 or > LaneGrammar.MaxLanes) return null;
        if (TryEncodeSimpleLanes(lanes, out var g2))
            return (Esp32HudProtocolConstants.GroupG2_LANES, g2);
        if (TryEncodeLanesV2(lanes, out var g12))
            return (Esp32HudProtocolConstants.GroupG12_LANES_V2, g12);
        return null;
    }

    // G17 (spec 5.17): one dim_mask per G12 cell. A cell without a dimmed
    // direction contributes 0, and a set where every cell is fully highlighted
    // omits the group entirely, so a plain panel costs nothing.
    private static bool TryEncodeLanesEmphasis(IReadOnlyList<LaneV2>? lanes, out byte[] value)
    {
        value = [];
        if (lanes is null || lanes.Count is < 1 or > LaneGrammar.MaxLanes) return false;
        bool any = false;
        for (int i = 0; i < lanes.Count; i++)
        {
            LaneV2 lane = lanes[i];
            if ((lane.DimMask & ~lane.Mask) != 0) return false;
            if (lane.DimMask != 0) any = true;
        }
        if (!any) return false;
        var bytes = new byte[1 + 2 * lanes.Count];
        bytes[0] = (byte)lanes.Count;
        for (int i = 0; i < lanes.Count; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1 + 2 * i), lanes[i].DimMask);
        value = bytes;
        return true;
    }

    private static bool TryEncodeSimpleLanes(IReadOnlyList<LaneV2> lanes, out byte[] value)
    {
        value = [];
        var bytes = new byte[1 + lanes.Count];
        bytes[0] = (byte)lanes.Count;
        for (int i = 0; i < lanes.Count; i++)
        {
            LaneV2 lane = lanes[i];
            byte direction = 0;
            if (lane.Kind == 0)
            {
                foreach (var simple in SimpleLaneDirections)
                {
                    if (simple.Mask != lane.Mask) continue;
                    direction = simple.Direction;
                    break;
                }
            }
            if (direction == 0) return false;   // unknown sign, compound cell or a lane kind
            bytes[1 + i] = (byte)(direction | (lane.Recommended ? 0x80 : 0));
        }
        value = bytes;
        return true;
    }

    // Two lane sets are the same panel when every cell matches in mask, kind and
    // recommendation; the sender uses this to keep G15 from repeating G12.
    private static bool SameLanes(IReadOnlyList<LaneV2>? left, IReadOnlyList<LaneV2>? right)
    {
        if (left is null || right is null) return false;
        if (left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
        {
            if (left[i].Mask != right[i].Mask) return false;
            if (left[i].Kind != right[i].Kind) return false;
            if (left[i].Recommended != right[i].Recommended) return false;
            if (left[i].DimMask != right[i].DimMask) return false;
        }
        return true;
    }

    // The G15 layout is the G12 layout, so a next set always uses this form even
    // when every cell is a single simple direction (spec 5.15).
    private static bool TryEncodeLanesV2(IReadOnlyList<LaneV2>? lanes, out byte[] value)
    {
        value = [];
        if (lanes is null || lanes.Count is < 1 or > LaneGrammar.MaxLanes) return false;
        var bytes = new byte[1 + 3 * lanes.Count];
        bytes[0] = (byte)lanes.Count;
        for (int i = 0; i < lanes.Count; i++)
        {
            LaneV2 lane = lanes[i];
            // Reserved mask bits or a kind outside four bits would make the group
            // absent on the receiver, so such cells are not encoded at all.
            if ((lane.Mask & ~LaneMaskBits) != 0 || lane.Kind is < 0 or > 0x0F) return false;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1 + 3 * i), lane.Mask);
            bytes[3 + 3 * i] = (byte)(lane.Kind |
                (lane.Recommended ? (int)Esp32HudProtocolConstants.LaneV2FlagsRecommended : 0));
        }
        value = bytes;
        return true;
    }

    internal static byte[] EncodePosition(HudLocation location, uint sequence)
    {
        var value = new byte[36];
        BinaryPrimitives.WriteDoubleLittleEndian(value, location.Latitude);
        BinaryPrimitives.WriteDoubleLittleEndian(value.AsSpan(8), location.Longitude);
        WriteFloat(value.AsSpan(16), location.SpeedMetersPerSecond);
        WriteFloat(value.AsSpan(20), location.BearingDegrees);
        WriteFloat(value.AsSpan(24), location.AccuracyMeters);
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(28), location.TimestampUnixMilliseconds);
        var groups = new List<(byte Group, byte[] Value)>(1);
        AddGroup(groups, Esp32HudProtocolConstants.GroupG9_POSITION, value);
        return BuildMessage(Esp32HudProtocolConstants.TypePosition, sequence, groups);
    }

    internal static byte[] EncodeIdle(uint sequence)
    {
        var groups = new List<(byte Group, byte[] Value)>(1);
        AddGroup(groups, Esp32HudProtocolConstants.GroupG0_SESSION, [Esp32HudProtocolConstants.MODE_IDLE]);
        return BuildMessage(Esp32HudProtocolConstants.TypeStateSnapshot, sequence, groups);
    }

    internal static IReadOnlyList<byte[]> Fragment(byte[] message, int mtu)
    {
        if (mtu < 7) throw new ArgumentOutOfRangeException(nameof(mtu));
        if (message.Length <= mtu - 3) return [message];
        int dataPerChunk = mtu - 6;
        int total = (message.Length + dataPerChunk - 1) / dataPerChunk;
        if (total > 255) throw new InvalidOperationException("fragment count exceeds 255");
        var chunks = new byte[total][];
        for (int i = 0; i < total; i++)
        {
            int offset = i * dataPerChunk;
            int count = Math.Min(dataPerChunk, message.Length - offset);
            var chunk = new byte[3 + count];
            chunk[0] = Esp32HudProtocolConstants.FragmentMagic;
            chunk[1] = (byte)i;
            chunk[2] = (byte)total;
            message.AsSpan(offset, count).CopyTo(chunk.AsSpan(3));
            chunks[i] = chunk;
        }
        return chunks;
    }

    internal static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    private static byte[] BuildMessage(byte type, uint sequence, List<(byte Group, byte[] Value)> groups)
    {
        int size = 8 + 2;
        foreach (var group in groups) size += 2 + group.Value.Length;
        var message = new byte[size];
        message[0] = Esp32HudProtocolConstants.Version;
        message[1] = type;
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(2), sequence);
        // bytes 6..7 are reserved zero
        int offset = 8;
        foreach (var group in groups)
        {
            message[offset] = group.Group;
            message[offset + 1] = (byte)group.Value.Length;
            group.Value.CopyTo(message, offset + 2);
            offset += 2 + group.Value.Length;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(message.Length - 2),
            Crc16(message.AsSpan(0, message.Length - 2)));
        return message;
    }

    private static bool DropGroup(List<(byte Group, byte[] Value)> groups, byte group) =>
        groups.RemoveAll(entry => entry.Group == group) > 0;

    private static void AddGroup(List<(byte Group, byte[] Value)> groups, byte group, ReadOnlySpan<byte> value) =>
        groups.Add((group, value.ToArray()));

    private static void AddU16(List<(byte Group, byte[] Value)> groups, byte group, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        AddGroup(groups, group, bytes);
    }

    private static void AddText(List<(byte Group, byte[] Value)> groups, byte group, string? text)
    {
        var bytes = Utf8(text);
        if (bytes.Length > 0) AddGroup(groups, group, bytes);
    }

    private static byte[] Utf8(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is < 0x20 or 0x7F) continue;   // control characters/newlines
            if (rune.Value > 0xFFFF) continue;            // surrogate pairs / emoji
            builder.Append(rune.ToString());
        }
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        if (bytes.Length <= MaxTextBytes) return bytes;
        int length = MaxTextBytes;
        while (length > 0 && (bytes[length] & 0xC0) == 0x80) length--;
        return bytes[..length];
    }

    // Lanes grammar (protocol section 5.12): comma-separated cells, each a set of
    // directions or "?", an optional "!" and an optional ":kind". The 5 s window
    // is shared with the maneuver, and an absent group means "no lanes".
    private static IReadOnlyList<LaneV2>? ParseLanes(string? lanes, long stamp, long now)
    {
        if (!IsFresh(stamp, now, ManeuverFreshMs) || string.IsNullOrEmpty(lanes)) return null;
        return LaneGrammar.TryParseList(lanes, out var cells) ? cells : null;
    }

    private static byte? RoadEventKind(string? roadEvent) => roadEvent switch
    {
        "ДТП" or "accident" => Esp32HudProtocolConstants.ROAD_EVENT_KIND_ACCIDENT,
        "Дорожные работы" or "roadworks" => Esp32HudProtocolConstants.ROAD_EVENT_KIND_ROADWORKS,
        "Перекрытие" or "closed" => Esp32HudProtocolConstants.ROAD_EVENT_KIND_CLOSED,
        "Опасность" or "hazard" => Esp32HudProtocolConstants.ROAD_EVENT_KIND_HAZARD,
        "Лежачий полицейский" or "speed_bump" => Esp32HudProtocolConstants.ROAD_EVENT_KIND_SPEED_BUMP,
        _ => null
    };

    private static (uint Distance, uint Time)? Remaining(double distance, double seconds)
    {
        if (!double.IsFinite(distance) || !double.IsFinite(seconds) ||
            distance < 0 || distance > 50_000_000 || seconds < 0 || seconds > 3_000_000)
            return null;
        uint d = (uint)Math.Round(distance, MidpointRounding.AwayFromZero);
        uint t = (uint)Math.Round(seconds, MidpointRounding.AwayFromZero);
        return d == 0 && t == 0 ? null : (d, t);
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : 0;

    private static void WriteFloat(Span<byte> destination, double? value)
    {
        if (value is { } number && double.IsFinite(number))
            BinaryPrimitives.WriteSingleLittleEndian(destination, (float)number);
        else
            BinaryPrimitives.WriteInt32LittleEndian(destination, unchecked((int)0x7FC00000));
    }
}

// Stateful sender: per-type sequence counters and the 4 s G1 hold policy.
internal sealed class Esp32HudEncoder
{
    private uint _stateSequence;
    private uint _positionSequence;
    private HeldManeuver? _hold;

    private readonly record struct HeldManeuver(string Maneuver, uint Distance, string? Street, long AtMs);

    internal byte[] BuildState(SourceState state, bool lanesEnabled, long now, bool includeMeta = true)
    {
        var (maneuver, distance, road) = ApplyHold(state, now);
        var effective = state with { Maneuver = maneuver, NextTurnDistanceMeters = distance, Road = road };
        return Esp32HudProtocol.EncodeState(effective, lanesEnabled, now, ++_stateSequence, includeMeta);
    }

    internal byte[] BuildPosition(HudLocation location) =>
        Esp32HudProtocol.EncodePosition(location, ++_positionSequence);

    internal byte[] BuildIdle()
    {
        _hold = null;
        return Esp32HudProtocol.EncodeIdle(++_stateSequence);
    }

    private (string? Maneuver, double Distance, string? Road) ApplyHold(SourceState state, long now)
    {
        if (Esp32HudProtocol.ModeOf(state) != Esp32HudProtocolConstants.MODE_ROUTE)
        {
            _hold = null;
            return (state.Maneuver, state.NextTurnDistanceMeters, state.Road);
        }

        byte kind = Esp32HudProtocol.KindOf(state.Maneuver);
        bool fresh = Esp32HudProtocol.IsFresh(state.ObservedAtUnixMilliseconds, now, Esp32HudProtocol.ManeuverFreshMs);
        if (kind != 0 && fresh)
        {
            uint distance = kind == Esp32HudProtocolConstants.MANEUVER_KIND_REROUTING
                ? 0
                : (uint)Math.Clamp(state.NextTurnDistanceMeters, 0, 2_000_000);
            _hold = new HeldManeuver(state.Maneuver!, distance, state.Road, now);
            return (state.Maneuver, state.NextTurnDistanceMeters, state.Road);
        }

        if (_hold is { } held && now - held.AtMs <= Esp32HudProtocol.ManeuverHoldMs &&
            held.Distance > 0 &&
            (string.IsNullOrEmpty(state.Road) || string.Equals(held.Street, state.Road, StringComparison.Ordinal)))
            return (held.Maneuver, held.Distance, held.Street);

        _hold = null;
        return (state.Maneuver, state.NextTurnDistanceMeters, state.Road);
    }
}
