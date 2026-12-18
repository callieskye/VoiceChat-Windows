namespace VoiceChat;

public readonly record struct Spot(double X, double Y);

/// A rectangle, y going down.
public readonly record struct Box(double X, double Y, double W, double H)
{
    public double MidX => X + W / 2;
    public double MidY => Y + H / 2;
    public double MaxX => X + W;
    public double MaxY => Y + H;
    public bool Empty => W <= 0 || H <= 0;

    public Box Inset(double dx, double dy) => new(X + dx, Y + dy, W - 2 * dx, H - 2 * dy);
    public Box Moved(double dx, double dy) => new(X + dx, Y + dy, W, H);
    public Box Times(double k) => new(X * k, Y * k, W * k, H * k);
    /// Out to whole pixels.
    public Box Whole()
    {
        double x = Math.Floor(X), y = Math.Floor(Y);
        return new(x, y, Math.Ceiling(MaxX) - x, Math.Ceiling(MaxY) - y);
    }
    public Box Within(Box o)
    {
        double x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        return new(x, y, Math.Max(0, Math.Min(MaxX, o.MaxX) - x), Math.Max(0, Math.Min(MaxY, o.MaxY) - y));
    }
}

/// Text found in a picture.
public sealed record ScreenText(string S, Box Box, double Confidence = 1);

/// Plain pixels, top row first: blue, green, red and one spare each. X and Y say where in the game's window it was cut out.
public sealed class Picture(int w, int h, byte[] bytes, int x = 0, int y = 0)
{
    public int W => w;
    public int H => h;
    public int X => x;
    public int Y => y;
    public byte[] Bytes => bytes;
    public Box Bounds => new(0, 0, w, h);

    public bool Has(int px, int py) => px >= 0 && py >= 0 && px < w && py < h;

    public (int R, int G, int B) Rgb(int px, int py)
    {
        int i = (py * w + px) * 4;
        return (bytes[i + 2], bytes[i + 1], bytes[i]);
    }

    /// How white a pixel is: its darkest colour, or 0 when it has a tint.
    public int White(int px, int py)
    {
        if (!Has(px, py)) return 0;
        var (r, g, b) = Rgb(px, py);
        int low = Math.Min(r, Math.Min(g, b));
        return Math.Max(r, Math.Max(g, b)) - low > 40 ? 0 : low;
    }

    public bool SameAs(Picture? o) => o is not null && o.W == w && o.H == h && o.X == x && o.Y == y && o.Bytes.AsSpan().SequenceEqual(bytes);

    /// Null when there's nothing of it in the picture.
    public Picture? Crop(Box area)
    {
        var a = area.Whole().Within(Bounds);
        int cw = (int)a.W, ch = (int)a.H, cx = (int)a.X, cy = (int)a.Y;
        if (cw < 1 || ch < 1) return null;
        var cut = new byte[cw * ch * 4];
        for (int row = 0; row < ch; row++) Buffer.BlockCopy(bytes, ((cy + row) * w + cx) * 4, cut, row * cw * 4, cw * 4);
        return new(cw, ch, cut, x + cx, y + cy);
    }

    /// Every second pixel.
    public Picture Half()
    {
        int hw = w / 2, hh = h / 2;
        var small = new byte[hw * hh * 4];
        for (int py = 0; py < hh; py++)
            for (int px = 0; px < hw; px++) Buffer.BlockCopy(bytes, (py * 2 * w + px * 2) * 4, small, (py * hw + px) * 4, 4);
        return new(hw, hh, small, x, y);
    }

    /// Bigger and straightened, for reading small text. `back` turns a spot in the new picture into one in this picture.
    public Picture Zoomed(Zoom zoom, out Func<Spot, Spot> back)
    {
        double turn = zoom.Turn * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn), sx = zoom.Scale * zoom.Stretch, sy = zoom.Scale;
        // Turned about its middle, then stretched.
        int nw = Math.Max(1, (int)((Math.Abs(w * cos) + Math.Abs(h * sin)) * sx)), nh = Math.Max(1, (int)((Math.Abs(w * sin) + Math.Abs(h * cos)) * sy));
        double mx = w / 2.0, my = h / 2.0;
        Spot Back(Spot p)
        {
            double dx = (p.X - nw / 2.0) / sx, dy = (p.Y - nh / 2.0) / sy;
            return new(mx + dx * cos - dy * sin, my + dx * sin + dy * cos);
        }
        back = Back;
        var big = new byte[nw * nh * 4];
        double stepX = cos / sx, stepY = sin / sx;
        for (int py = 0; py < nh; py++)
        {
            var start = Back(new(0.5, py + 0.5));
            for (int px = 0; px < nw; px++)
            {
                double fx = start.X + px * stepX - 0.5, fy = start.Y + px * stepY - 0.5;
                int to = (py * nw + px) * 4;
                big[to + 3] = 255;
                if (fx < -1 || fy < -1 || fx > w || fy > h) continue;
                int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                int ax = (int)((fx - x0) * 256), ay = (int)((fy - y0) * 256);
                int left = Math.Clamp(x0, 0, w - 1), right = Math.Clamp(x0 + 1, 0, w - 1), top = Math.Clamp(y0, 0, h - 1) * w, low = Math.Clamp(y0 + 1, 0, h - 1) * w;
                int a = (top + left) * 4, b = (top + right) * 4, c = (low + left) * 4, d = (low + right) * 4;
                for (int i = 0; i < 3; i++)
                    big[to + i] = (byte)(((bytes[a + i] * (256 - ax) + bytes[b + i] * ax) * (256 - ay) + (bytes[c + i] * (256 - ax) + bytes[d + i] * ax) * ay) >> 16);
            }
        }
        return new(nw, nh, big);
    }
}

/// How a picture is changed before it's read: bigger, wider (for plates seen from the side) and turned (for plates that lean).
public sealed record Zoom(double Scale = 1, double Stretch = 1, double Turn = 0);

/// Turns the single words Windows finds into pieces of text like the rest of the app expects.
public static class Reading
{
    /// Reads `picture` with `words`, which gives each line's words from left to right. The boxes come back in the picture's own pixels.
    public static List<ScreenText> Read(Picture picture, Zoom zoom, int biggest, Func<Picture, IEnumerable<IReadOnlyList<(string Text, Box Box)>>> words)
    {
        double fits = biggest / (1.5 * Math.Max(picture.W * zoom.Stretch, picture.H));
        var used = zoom with { Scale = Math.Min(zoom.Scale, fits) };
        var found = new List<ScreenText>();
        foreach (var line in words(picture.Zoomed(used, out var back)))
        {
            foreach (var t in Join(line))
            {
                var mid = back(new(t.Box.MidX, t.Box.MidY));
                double w = t.Box.W / (used.Scale * used.Stretch), h = t.Box.H / used.Scale;
                found.Add(t with { Box = new(mid.X - w / 2, mid.Y - h / 2, w, h) });
            }
        }
        return found;
    }

    /// Windows doesn't say how sure it is, so nothing counts as certain: new things need a second look.
    public const double Unsure = 0.9;

    /// Words in one line that are far apart are in different columns. Ones that nearly touch are one word, like "ABC" "-" "123".
    public static List<ScreenText> Join(IReadOnlyList<(string Text, Box Box)> words)
    {
        var all = new List<ScreenText>();
        foreach (var (text, box) in words)
        {
            if (all.Count > 0)
            {
                var last = all[^1];
                double tall = Math.Max(last.Box.H, box.H), gap = box.X - last.Box.MaxX;
                if (gap < tall * 1.1)
                {
                    double top = Math.Min(last.Box.Y, box.Y);
                    all[^1] = last with
                    {
                        S = last.S + (gap < tall * 0.12 ? "" : " ") + text,
                        Box = new(last.Box.X, top, box.MaxX - last.Box.X, Math.Max(last.Box.MaxY, box.MaxY) - top),
                    };
                    continue;
                }
            }
            all.Add(new(text, box, Unsure));
        }
        // A little wider than the letters, like the boxes the sizes in this app were measured with.
        return all.Select(t => t with { Box = t.Box.Inset(-t.Box.H * 0.1, 0) }).ToList();
    }
}
