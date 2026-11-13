using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;

namespace YandexNotificationBridge;

// Reads the bitmaps supplied by Maps in its RemoteViews. No screen capture.
// Recognize keeps the strict single-arrow contract checked by the on-device
// fixtures; RecognizeCell reads a whole lane cell (compound arrows, lane types,
// unknown direction). Both fail closed so that lane positions cannot shift.
internal static class LaneRecognizer
{
    private static readonly (string Name, string Code)[] Directions =
    [ ("straightahead", "S"), ("left90", "L"), ("right90", "R"), ("left180", "U"), ("right45", "SR") ];
    private static readonly Dictionary<string, bool[]> Templates = new();
    // Every sign the navigator draws inside one lane cell. The name is the
    // resource suffix, the token is the Lanes grammar (protocol/lanes-design.md).
    private static readonly (string Name, string Token)[] LaneSigns =
    [
        ("straightahead", "S"), ("left45", "SL"), ("left90", "L"), ("left135", "L135"),
        ("left180", "U"), ("right45", "SR"), ("right90", "R"), ("right135", "R135"),
        ("right180", "UR"), ("leftshift", "SHL"), ("rightshift", "SHR"),
        ("leftfromright", "LFR"), ("rightfromleft", "RFL")
    ];
    private static readonly (string Name, int Kind)[] LaneTypes =
    [
        ("bus", 1), ("bus_ru", 1), ("bus_en", 1),
        ("tram", 2), ("tram_letter", 2), ("tram_icon", 2),
        ("bike", 3), ("bike_icon", 3), ("taxi", 4)
    ];
    private static readonly string[] Sizes = ["large", "small", "large_24", "small_24"];

    internal static string? Recognize(Context maps, Drawable drawable)
    {
        var (all, bright) = Masks(drawable);
        if (all is null) return null;
        bool selected = bright is not null;
        var live = bright ?? all;
        var scores = new Dictionary<string, double>();
        foreach (var direction in Directions)
        {
            double score = 0;
            foreach (string suffix in new[] { "large", "small", "large_24", "small_24" })
            {
                string name = "context_lane_" + direction.Name + "_" + suffix;
                if (!Templates.TryGetValue(name, out var template))
                {
                    int id = maps.Resources?.GetIdentifier(name, "drawable", NavigationSource.PackageName) ?? 0;
                    if (id == 0) continue;
                    using var reference = maps.GetDrawable(id);
                    if (reference is null || Masks(reference).All is not { } mask) continue;
                    Templates[name] = template = mask;
                }
                int intersection = 0, union = 0;
                for (int i = 0; i < live.Length; i++)
                {
                    if (live[i] && template[i]) intersection++;
                    if (live[i] || template[i]) union++;
                }
                score = Math.Max(score, union == 0 ? 0 : (double)intersection / union);
            }
            scores[direction.Code] = score;
        }
        var ranked = scores.OrderByDescending(p => p.Value).ToArray();
        if (ranked[0].Value < .85 || ranked[0].Value - ranked[1].Value < .12) return null;
        return ranked[0].Key + (selected ? "!" : "");
    }

    // Reads a whole lane cell, not a single glyph: up to two direction signs plus
    // an optional lane class pictogram. Everything else still yields null so that
    // an unknown sign drops the whole row instead of shifting lane positions.
    internal static LaneCell? RecognizeCell(Context maps, Drawable drawable)
    {
        var (all, bright) = Masks(drawable);
        if (all is null) return null;
        bool selected = bright is not null;
        var live = bright ?? all;
        int kind = 0;
        bool[]? residual = live;
        if (LaneClass(maps, live) is { } typing)
        {
            kind = typing.Kind;
            residual = Crop(Subtract(live, typing.Mask));
        }
        // A typed lane without a readable direction keeps the cell and reports
        // mask 0; an unreadable extra sign still drops the row.
        if (residual is null) return kind == 0 ? null : new LaneCell(0, kind, selected);
        if (DirectionMask(maps, residual) is { } mask) return new LaneCell(mask, kind, selected);
        if (UnknownDirection(maps, residual)) return new LaneCell(0, kind, selected);
        return null;
    }

    private static (int Kind, bool[] Mask)? LaneClass(Context maps, bool[] live)
    {
        int kind = 0;
        double best = 0;
        bool[]? matched = null;
        foreach (var type in LaneTypes)
            foreach (string size in Sizes)
            {
                if (Template(maps, "context_lane_" + type.Name + "_" + size) is not { } template) continue;
                double score = Score(live, template);
                if (score < .82 || score <= best) continue;
                best = score;
                kind = type.Kind;
                matched = template;
            }
        return matched is null ? null : (kind, matched);
    }

    private static ushort? DirectionMask(Context maps, bool[] live)
    {
        const double accept = .85, margin = .12;
        var singles = new (ushort Mask, bool[]? Template, double Score)[LaneSigns.Length];
        double best = 0, second = 0;
        ushort bestMask = 0;
        for (int i = 0; i < LaneSigns.Length; i++)
        {
            ushort mask = LaneMatcher.Bit(LaneSigns[i].Token);
            var (template, score) = BestTemplate(maps, live, LaneSigns[i].Name);
            singles[i] = (mask, template, score);
            if (score > best) { second = best; best = score; bestMask = mask; }
            else if (score > second) second = score;
        }
        if (best >= accept && best - second >= margin) return bestMask;
        // A compound lane is two glyphs in one bitmap, so only their union can
        // reach the acceptance score; a single glyph would score far below it.
        // The union is scored in place to keep the hot path allocation-free.
        double pair = 0, pairSecond = 0;
        ushort pairMask = 0;
        for (int i = 0; i < singles.Length; i++)
            for (int j = i + 1; j < singles.Length; j++)
            {
                if (singles[i].Template is not { } first || singles[j].Template is not { } other) continue;
                double score = UnionScore(live, first, other);
                if (score > pair) { pairSecond = pair; pair = score; pairMask = (ushort)(singles[i].Mask | singles[j].Mask); }
                else if (score > pairSecond) pairSecond = score;
            }
        // A pair must also beat the second-best pair, otherwise two unrelated
        // glyphs with similar overlap would be accepted as one lane.
        return pair >= accept && pair - best >= margin && pair - pairSecond >= margin ? pairMask : null;
    }

    private static bool UnknownDirection(Context maps, bool[] live)
    {
        foreach (string size in Sizes)
            if (Template(maps, "context_lane_unknowndirection_" + size) is { } template && Score(live, template) >= .85)
                return true;
        return false;
    }

    private static (bool[]? Template, double Score) BestTemplate(Context maps, bool[] live, string name)
    {
        bool[]? best = null;
        double score = 0;
        foreach (string size in Sizes)
        {
            if (Template(maps, "context_lane_" + name + "_" + size) is not { } template) continue;
            double candidate = Score(live, template);
            if (candidate <= score) continue;
            score = candidate;
            best = template;
        }
        return (best, score);
    }

    private static bool[]? Template(Context maps, string name)
    {
        if (Templates.TryGetValue(name, out var cached)) return cached;
        int id = maps.Resources?.GetIdentifier(name, "drawable", NavigationSource.PackageName) ?? 0;
        if (id == 0) return null;
        using var drawable = maps.GetDrawable(id);
        if (drawable is null || Masks(drawable).All is not { } mask) return null;
        Templates[name] = mask;
        return mask;
    }

    private static double Score(bool[] live, bool[] candidate)
    {
        int intersection = 0, union = 0;
        for (int i = 0; i < live.Length; i++)
        {
            if (live[i] && candidate[i]) intersection++;
            if (live[i] || candidate[i]) union++;
        }
        return union == 0 ? 0 : (double)intersection / union;
    }

    private static double UnionScore(bool[] live, bool[] first, bool[] second)
    {
        int intersection = 0, union = 0;
        for (int i = 0; i < live.Length; i++)
        {
            bool candidate = first[i] | second[i];
            if (live[i] && candidate) intersection++;
            if (live[i] || candidate) union++;
        }
        return union == 0 ? 0 : (double)intersection / union;
    }

    private static bool[] Subtract(bool[] live, bool[] part)
    {
        var remaining = new bool[live.Length];
        for (int i = 0; i < remaining.Length; i++) remaining[i] = live[i] && !part[i];
        return remaining;
    }

    private static bool[]? Crop(bool[] mask)
    {
        const int size = 64;
        int left = size, top = size, right = -1, bottom = -1, count = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (mask[y * size + x])
                { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y); count++; }
        if (count < 24 || right <= left || bottom <= top) return null;
        var cropped = new bool[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                cropped[y * size + x] = mask[(top + y * (bottom - top + 1) / size) * size + left + x * (right - left + 1) / size];
        return cropped;
    }

    private static (bool[]? All, bool[]? Bright) Masks(Drawable drawable)
    {
        const int size = 128;
        using var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        using var original = new Rect(drawable.Bounds);
        try { drawable.SetBounds(0, 0, size, size); drawable.Draw(canvas); }
        finally { drawable.Bounds = original; }
        var pixels = new int[size * size];
        bitmap.GetPixels(pixels, 0, size, 0, 0, size, size);
        bool Present(int p, bool bright)
        {
            int alpha = (int)((uint)p >> 24);
            int light = Math.Max((p >> 16) & 255, Math.Max((p >> 8) & 255, p & 255));
            return bright ? alpha * light / 255 >= 180 : alpha >= 48;
        }
        bool[]? Normalize(bool bright)
        {
            int left = size, top = size, right = -1, bottom = -1, count = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (Present(pixels[y * size + x], bright))
                    { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y); count++; }
            if (count < 24 || right <= left || bottom <= top) return null;
            const int normalized = 64;
            var mask = new bool[normalized * normalized];
            for (int y = 0; y < normalized; y++)
                for (int x = 0; x < normalized; x++)
                    mask[y * normalized + x] = Present(pixels[(top + y * (bottom - top + 1) / normalized) * size + left + x * (right - left + 1) / normalized], bright);
            return mask;
        }
        return (Normalize(false), Normalize(true));
    }
}
