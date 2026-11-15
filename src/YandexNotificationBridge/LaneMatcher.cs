using System.Text;

namespace YandexNotificationBridge;

// Intermediate lane row shared by the notification reader and the ESP32 encoder:
//   list = cell ("," cell)*
//   cell = (dir ["+" dir] | "?") ["!"] ["~" dir ("+" dir)*] [":" kind]
// dir tokens: S straight, SL left45, L left90, L135 left135, U left180,
// SR right45, R right90, R135 right135, UR right180, SHL/SHR shift,
// LFR left from the right lane, RFL right from the left lane; "?" is an unknown
// direction (mask 0). kind: bus, tram, bike, taxi.
// "~" lists the directions of the same cell drawn dimmed (protocol G17): the
// highlighted direction is mask & ~dim. A cell without "~" is highlighted as a
// whole, which is the plain G12 behaviour.
// Only LaneRecognizer touches bitmaps, so this file compiles without Android.
internal readonly record struct LaneCell(ushort Mask, int Kind, bool Recommended, ushort DimMask = 0);

internal static class LaneMatcher
{
    // G12 carries 1..8 lanes left to right without gaps (protocol section 5.12).
    internal const int MaxLanes = 8;

    // Lane classes the Navigator recognizer produces (protocol section 6.8).
    // Values 5..15 reach the HUD through the encoder, never through this grammar.
    internal const int MaxKind = 4;

    // One bit per direction, ordered from straight to the periphery
    // (protocol section 6.7). The order is also the canonical token order.
    private static readonly (string Token, ushort Bit)[] Directions =
    [
        ("S", 0x0001), ("SL", 0x0002), ("L", 0x0004), ("L135", 0x0008),
        ("U", 0x0010), ("SR", 0x0020), ("R", 0x0040), ("R135", 0x0080),
        ("UR", 0x0100), ("SHL", 0x0200), ("SHR", 0x0400), ("LFR", 0x0800),
        ("RFL", 0x1000)
    ];
    private static readonly (string Token, int Kind)[] Kinds =
    [ ("bus", 1), ("tram", 2), ("bike", 3), ("taxi", 4) ];
    private const ushort KnownMask = 0x1FFF;

    // Upper bound of directions in one intermediate cell. G12 carries the full
    // mask, so more than one direction per cell is legal; the cap keeps junk
    // out without rejecting a genuine "straight + left + right" cell.
    internal const int MaxDirectionsPerCell = 4;

    internal static ushort Bit(string token)
    {
        foreach (var direction in Directions)
            if (string.Equals(direction.Token, token, StringComparison.Ordinal)) return direction.Bit;
        throw new ArgumentException("Unknown lane direction token: " + token, nameof(token));
    }

    internal static bool TryParseCell(string? text, out LaneCell cell)
    {
        cell = default;
        if (string.IsNullOrEmpty(text)) return false;
        int index = 0;
        ushort mask = 0;
        int signs = 0;
        if (text[index] == '?')
            index++;
        else
            while (true)
            {
                if (!TryDirection(text, ref index, out ushort bit)) return false;
                if ((mask & bit) != 0) return false;
                mask |= bit;
                signs++;
                if (index == text.Length || text[index] != '+') break;
                if (signs == MaxDirectionsPerCell) return false;
                index++;
            }
        bool recommended = index < text.Length && text[index] == '!';
        if (recommended) index++;
        ushort dim = 0;
        if (index < text.Length && text[index] == '~')
        {
            index++;
            while (true)
            {
                if (!TryDirection(text, ref index, out ushort bit)) return false;
                if ((dim & bit) != 0) return false;
                dim |= bit;
                if (index == text.Length || text[index] != '+') break;
                index++;
            }
            // A dimmed direction the cell does not lead to makes no sense, and
            // protocol 5.17 drops such a G17 on the receiving side anyway.
            if ((dim & ~mask) != 0) return false;
        }
        int kind = 0;
        if (index < text.Length && text[index] == ':')
        {
            index++;
            if (!TryKind(text.AsSpan(index), out kind)) return false;
            index = text.Length;
        }
        if (index != text.Length) return false;
        cell = new LaneCell(mask, kind, recommended, dim);
        return true;
    }

    internal static bool TryParseList(string? text, out IReadOnlyList<LaneCell> cells)
    {
        cells = Array.Empty<LaneCell>();
        if (string.IsNullOrEmpty(text)) return false;
        var parts = text.Split(',');
        if (parts.Length is < 1 or > MaxLanes) return false;
        var parsed = new LaneCell[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!TryParseCell(parts[i], out parsed[i])) return false;
        cells = parsed;
        return true;
    }

    internal static bool HasRecommendation(IReadOnlyList<LaneCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (int i = 0; i < cells.Count; i++)
            if (cells[i].Recommended) return true;
        return false;
    }

    internal static string FormatCell(LaneCell cell)
    {
        if (!IsValid(cell)) throw new ArgumentOutOfRangeException(nameof(cell), cell, "Lane cell is outside the Lanes grammar.");
        var text = new StringBuilder(8);
        if (cell.Mask == 0) text.Append('?');
        else
        {
            bool first = true;
            foreach (var direction in Directions)
            {
                if ((cell.Mask & direction.Bit) == 0) continue;
                if (!first) text.Append('+');
                text.Append(direction.Token);
                first = false;
            }
        }
        if (cell.Recommended) text.Append('!');
        if (cell.DimMask != 0)
        {
            text.Append('~');
            bool firstDim = true;
            foreach (var direction in Directions)
            {
                if ((cell.DimMask & direction.Bit) == 0) continue;
                if (!firstDim) text.Append('+');
                text.Append(direction.Token);
                firstDim = false;
            }
        }
        if (cell.Kind != 0) text.Append(':').Append(KindName(cell.Kind));
        return text.ToString();
    }

    internal static string Serialize(IReadOnlyList<LaneCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var parts = new string[cells.Count];
        for (int i = 0; i < cells.Count; i++) parts[i] = FormatCell(cells[i]);
        return string.Join(",", parts);
    }

    private static bool TryDirection(string text, ref int index, out ushort bit)
    {
        bit = 0;
        foreach (var direction in Directions)
        {
            int end = index + direction.Token.Length;
            if (end > text.Length) continue;
            if (string.CompareOrdinal(text, index, direction.Token, 0, direction.Token.Length) != 0) continue;
            // The longest match wins: "L" is only a token when no digit or second
            // letter follows it, so "L135" and "SL" are never split.
            if (end < text.Length && text[end] is not ('+' or '!' or ':')) continue;
            index = end;
            bit = direction.Bit;
            return true;
        }
        return false;
    }

    private static bool TryKind(ReadOnlySpan<char> token, out int kind)
    {
        foreach (var entry in Kinds)
        {
            if (!token.SequenceEqual(entry.Token)) continue;
            kind = entry.Kind;
            return true;
        }
        kind = 0;
        return false;
    }

    private static bool IsValid(LaneCell cell) =>
        (cell.Mask & ~KnownMask) == 0 && CountBits(cell.Mask) <= 2 && cell.Kind is >= 0 and <= MaxKind &&
        (cell.DimMask & ~cell.Mask) == 0;

    private static int CountBits(ushort mask)
    {
        int count = 0;
        for (int value = mask; value != 0; value &= value - 1) count++;
        return count;
    }

    private static string KindName(int kind)
    {
        foreach (var entry in Kinds)
            if (entry.Kind == kind) return entry.Token;
        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lane kind.");
    }
}
