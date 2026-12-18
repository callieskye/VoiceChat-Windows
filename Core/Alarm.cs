namespace VoiceChat;

/// Finds the game's "You Died!" message and the orange PANIC button on the radio, by colour, which takes a few milliseconds.
public static class Alarm
{
    private struct Group
    {
        public int N, X1, Y1, X2, Y2;
        public void Add(int x1, int y1, int x2, int y2, int n)
        {
            if (N == 0) (X1, Y1, X2, Y2) = (x1, y1, x2, y2);
            else (X1, Y1, X2, Y2) = (Math.Min(X1, x1), Math.Min(Y1, y1), Math.Max(X2, x2), Math.Max(Y2, y2));
            N += n;
        }
    }

    /// Groups of pixels of one colour. `reach` joins pixels that are up to that far apart, like the letters of a word.
    private static List<(Box Box, int Count)> Groups(Picture p, int reach, Func<int, int, int, bool> match)
    {
        var found = new List<(Box, int)>();
        if (p.W <= 10 || p.H <= 10) return found;
        int gw = p.W / reach + 1, gh = p.H / reach + 1;
        var cell = new Group[gw * gh];
        var bytes = p.Bytes;
        for (int y = 0, i = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++, i += 4)
                if (match(bytes[i + 2], bytes[i + 1], bytes[i])) cell[y / reach * gw + x / reach].Add(x, y, x, y, 1);
        for (int start = 0; start < cell.Length; start++)
        {
            if (cell[start].N == 0) continue;
            var all = new Group();
            var todo = new Stack<int>();
            void Take(int k)
            {
                var c = cell[k];
                all.Add(c.X1, c.Y1, c.X2, c.Y2, c.N);
                cell[k].N = 0;
                todo.Push(k);
            }
            Take(start);
            while (todo.TryPop(out int k))
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = k % gw + dx, y = k / gw + dy;
                        if (x >= 0 && y >= 0 && x < gw && y < gh && cell[y * gw + x].N > 0) Take(y * gw + x);
                    }
            found.Add((new(all.X1, all.Y1, all.X2 - all.X1 + 1, all.Y2 - all.Y1 + 1), all.N));
        }
        return found;
    }

    /// Places that could be the red title: red letters in a line, on a dark box. The words still have to be read.
    public static List<Box> Titles(Picture p, double k)
    {
        bool Dark(double x, double y)
        {
            if (!p.Has((int)x, (int)y)) return false;
            var (r, g, b) = p.Rgb((int)x, (int)y);
            return (r + g + b) / 3 < 75;
        }
        return Groups(p, Math.Max(3, (int)(9 * k)), (r, g, b) => r > 150 && g < 75 && b < 75 && r - Math.Max(g, b) > 100).Where(found =>
        {
            var (box, count) = found;
            int gap = (int)(10 * k);
            if (box.W / k is < 55 or > 190 || box.H / k is < 10 or > 45 || box.W / box.H is < 3 or > 8 || count / (box.W * box.H) is < 0.12 or > 0.8) return false;
            // Dark on every side.
            int dark = new[] { 0.1, 0.5, 0.9 }.Sum(x => (Dark(box.X + box.W * x, (int)box.Y - gap) ? 1 : 0) + (Dark(box.X + box.W * x, (int)box.MaxY + gap) ? 1 : 0))
                + (Dark((int)box.X - gap * 2, box.MidY) ? 1 : 0) + (Dark((int)box.MaxX + gap * 2, box.MidY) ? 1 : 0);
            return dark >= 7;
        }).Select(f => f.Box).ToList();
    }

    public static bool SaysDied(IEnumerable<ScreenText> texts)
    {
        var words = BoloList.Letters(string.Concat(texts.Select(t => t.S)));
        return words.Contains("youdied") || words.Contains("youhavedied");
    }

    /// The middle of the orange PANIC bar on the radio. Null unless it's there.
    public static Spot? PanicButton(Picture p, double k)
    {
        // A wider range than on a Mac, whose screens show the same orange a little duller.
        var bars = Groups(p, 2, (r, g, b) => r >= 180 && g is >= 75 and <= 150 && b <= 95 && r - g > 65)
            .Where(f => f.Box.W / k is >= 70 and <= 170 && f.Box.H / k is >= 13 and <= 34 && f.Box.W / f.Box.H is >= 3.8 and <= 7 && f.Count > f.Box.W * f.Box.H * 0.65).ToList();
        if (bars.Count == 0) return null;
        var best = bars.MaxBy(b => b.Count).Box;
        return new(best.MidX, best.MidY);
    }
}
