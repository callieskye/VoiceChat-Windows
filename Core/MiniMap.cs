namespace VoiceChat;

/// Where you are, read off the corner of the game: the street name and the mini map under it.
public static class MiniMap
{
    /// What was just read, filled in from the last good read when the map was hidden. Older than 20 seconds is too old.
    public static Place Best(Place now, (Place Place, DateTime Time)? last, DateTime at)
    {
        if (last is not { } l || at - l.Time > TimeSpan.FromSeconds(20)) return now;
        if (now.Street is null) return l.Place;
        return now.Heading is null && now.Street == l.Place.Street ? l.Place : now;
    }

    public static string Bound(double degrees) =>
        new[] { "northbound", "eastbound", "southbound", "westbound" }[(int)Math.Floor((degrees + 360 + 45) / 90) % 4];

    /// The white arrow in the middle of the map: where it is and which way it points, in degrees clockwise from up.
    public static (Spot Center, double Degrees)? Arrow(Picture p, Spot middle, double k)
    {
        int reach = (int)(16 * k), mx = (int)middle.X, my = (int)middle.Y;
        var done = new HashSet<int>();
        List<(double X, double Y, double V)>? spots = null;
        double nearest = 14 * k;
        for (int y0 = my - reach; y0 <= my + reach; y0++)
            for (int x0 = mx - reach; x0 <= mx + reach; x0++)
            {
                if (p.White(x0, y0) <= 170 || !done.Add(y0 * p.W + x0)) continue;
                var todo = new Stack<(int X, int Y)>([(x0, y0)]);
                var now = new List<(double X, double Y, double V)>();
                while (now.Count < 2000 && todo.TryPop(out var at))
                {
                    var (x, y) = at;
                    now.Add((x, y, p.White(x, y) - 120));
                    foreach (var (a, b) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                        if (p.White(a, b) > 170 && done.Add(b * p.W + a)) todo.Push((a, b));
                }
                if (now.Count / (k * k) is < 18 or > 160) continue;
                double distance = Math.Sqrt(Math.Pow(now.Average(s => s.X) - middle.X, 2) + Math.Pow(now.Average(s => s.Y) - middle.Y, 2));
                if (distance < nearest) (nearest, spots) = (distance, now);
            }
        if (spots is null) return null;
        double sum = spots.Sum(s => s.V), cx = spots.Sum(s => s.X * s.V) / sum, cy = spots.Sum(s => s.Y * s.V) / sum, xx = 0, yy = 0, xy = 0;
        foreach (var s in spots) { double dx = s.X - cx, dy = s.Y - cy; xx += dx * dx * s.V; yy += dy * dy * s.V; xy += dx * dy * s.V; }
        // It is longer than it is wide, and its tip is the thin end.
        double gap = Math.Sqrt((xx - yy) * (xx - yy) + 4 * xy * xy), wide = (xx + yy + gap) / 2, narrow = (xx + yy - gap) / 2;
        if (narrow <= 0 || wide / narrow <= 1.25) return null;
        double angle = 0.5 * Math.Atan2(2 * xy, xx - yy), ax = Math.Cos(angle), ay = Math.Sin(angle);
        if (spots.Sum(s => Math.Pow((s.X - cx) * ax + (s.Y - cy) * ay, 3) * s.V) < 0) (ax, ay) = (-ax, -ay);
        return (new(cx, cy), Math.Atan2(ax, -ay) * 180 / Math.PI);
    }

    /// Where the N sits on the map's dark edge, in degrees clockwise from up. Null if it can't be found for sure.
    public static double? North(Picture p, Spot center, double k)
    {
        var bright = new List<(int Side, double At, double Degrees)>();
        int r = (int)(105 * k), cx = (int)Math.Round(center.X, MidpointRounding.AwayFromZero), cy = (int)Math.Round(center.Y, MidpointRounding.AwayFromZero);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                int ax = Math.Abs(dx), ay = Math.Abs(dy);
                if (Math.Max(ax, ay) < 101 * k || Math.Min(ax, ay) > 86 * k || p.White(cx + dx, cy + dy) <= 150) continue;
                int side = ay > ax ? (dy < 0 ? 0 : 2) : (dx > 0 ? 1 : 3);
                bright.Add((side, side % 2 == 0 ? dx : dy, Math.Atan2(dx, -dy) * 180 / Math.PI));
            }
        int enough = Math.Max(5, (int)(6 * k * k));
        if (bright.Count(b => b.Side == 0 && Math.Abs(b.At) <= 8 * k) >= enough) return 0;
        // The map may turn instead of the arrow: look for one small bright spot on the edge.
        var best = bright.Select(b => bright.Where(o => o.Side == b.Side && Math.Abs(o.At - b.At) <= 6 * k).ToList()).MaxBy(l => l.Count);
        if (best is null || best.Count < enough || best.Count * 10 < bright.Count * 7) return null;
        return best.Select(b => b.Degrees).Order().ElementAt(best.Count / 2);
    }

    /// Not a message that pops up above the map, such as "Patrolling; +10 XP".
    public static bool StreetLike(string s)
    {
        var words = new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ');
        return s.All(c => char.IsLetterOrDigit(c) || " .'-&".Contains(c)) && !words.Any(w => w is "xp" or "patrolling" or "patrol" or "mph" or "cash" or "earned");
    }

    /// `image` is the bottom left of the game. A scale is how big the map is drawn; the first one that fits counts.
    public static Place Read(Picture image, List<ScreenText> texts, IEnumerable<double> scales, Action<string>? note = null)
    {
        int possible = 0;
        foreach (double k in scales)
        {
            var streets = texts.Where(t => t.Confidence >= 0.5 && t.Box.X < 70 * k && t.Box.H >= 9 * k && t.Box.H <= 48 * k && StreetLike(t.S)
                && t.S.Count(char.IsLetter) >= 3 && char.IsUpper(t.S[0]) && t.S.Any(char.IsLower)).ToList();
            possible = Math.Max(possible, streets.Count);
            // The real street name is the one with the map's arrow right below it.
            foreach (var t in streets.OrderByDescending(t => t.Box.MidY))
            {
                if (Arrow(image, new(t.Box.X + 105 * k, t.Box.MidY + 122 * k), k) is not { } arrow) continue;
                var north = North(image, arrow.Center, k);
                note?.Invoke($"street {t.S}, arrow {(int)arrow.Degrees}, N at {(north is { } n ? (int)n : "not found")}, scale {k:0.00}");
                return new(t.S, north is { } at ? Bound((arrow.Degrees - at) % 360) : null);
            }
        }
        note?.Invoke($"no street with a map under it, {possible} possible, in {image.W}x{image.H}");
        return new();
    }
}
