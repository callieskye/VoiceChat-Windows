using static VoiceChat.Text;

namespace VoiceChat;

/// One car on the game's list. `Clear` means it was read with full confidence: safe to use on the first look.
public sealed record Row(string Plate, string Vehicle, bool Clear = false);

/// The yellow bar beside a long list. 0 is the top of the list and 1 is the bottom.
public sealed record ScrollBar(double Start, double End)
{
    public bool AtTop => Start < 0.02;
    public bool AtBottom => End > 0.98;
}

/// What was read off the game's "Car BOLOs" page.
public sealed class BoloPanel
{
    public List<Row> Rows { get; } = [];
    public List<Spot> Spots { get; } = [];                   // the car's name in each row, where a click opens its page
    public bool Complete { get; set; } = true;               // false when a row was there but its plate couldn't be read
    public List<string> Unread { get; } = [];                // what those rows looked like, for the log
    public Box Area { get; set; }                            // the whole list
    public Box Header { get; init; }                         // the words "Car BOLOs"
    public ScrollBar? Bar { get; set; }                      // null when everything fits, so there's nothing to scroll
    public bool Solid { get; set; } = true;                  // every row between the first and the last one was read
    public bool CutTop { get; set; }                         // a row is halfway out of the list there
    public bool CutBottom { get; set; }
    /// Nothing is hidden above the first row, or below the last one.
    public bool FromTop => Solid && !CutTop && Bar?.AtTop == true;
    public bool ToBottom => Solid && !CutBottom && Bar?.AtBottom == true && Rows.Count >= 6;      // fewer: still filling in
}

/// Finds and reads the game's "Car BOLOs" page, and the buttons on the tablet around it.
public static class BoloList
{
    internal static string Letters(string s) => s.ToLowerInvariant().Keep(char.IsLetter);

    private const string Odd = "АВСЕНІКМОРЅТХУасеіıорѕху", Normal = "ABCEHIKMOPSTXYaceiiopsxy";
    /// Car names are in plain letters, but a reader sometimes answers with Cyrillic ones that look the same.
    public static string PlainLetters(string s) => new(s.Select(c => Odd.IndexOf(c) is >= 0 and var i ? Normal[i] : c).ToArray());

    /// Is `cut` the plate `whole` with letters missing? BC123 and B123 are both ABC123 cut off.
    public static bool IsCut(string cut, string whole)
    {
        if (cut.Length < 2 || cut.Length >= whole.Length) return false;
        if (whole.Contains(cut, StringComparison.Ordinal)) return true;
        // Letters lost in the middle: the numbers at the end must be the same.
        static (string Front, string Digits) Split(string s) { var front = s.TrimEnd([.. "0123456789"]); return (front, s[front.Length..]); }
        var (a, b) = (Split(cut), Split(whole));
        if (a.Digits.Length < 2 || a.Digits != b.Digits) return false;
        int at = 0;
        foreach (char c in a.Front)
        {
            int i = b.Front.IndexOf(c, at);
            if (i < 0) return false;
            at = i + 1;
        }
        return true;
    }

    public static string? CleanPlate(string raw)
    {
        var parts = Words(raw.ToUpperInvariant()).ToList();
        // The little plate icon, sometimes read with brackets or Cyrillic letters.
        if (parts.Count > 1 && PlainLetters(parts[0]).Keep(char.IsLetter) == "ABC") parts.RemoveAt(0);
        var s = string.Concat(parts).Replace('–', '-').Replace('—', '-').Keep(c => char.IsAsciiLetterOrDigit(c) || c == '-');
        // AAA-111 plates: sort out look-alikes such as O and 0.
        var halves = s.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (halves is [{ Length: 3 } left, { Length: 3 } right])
        {
            static string Swap(string t, string from, string to) => new(t.Select(c => from.IndexOf(c) is >= 0 and var i ? to[i] : c).ToArray());
            s = Swap(left, "015826", "OISBZG") + "-" + Swap(right, "OQDILSBZG", "000115826");
        }
        return Car.Key(s).Length is >= 2 and <= 10 ? s : null;
    }

    private static Box? HeaderIn(IEnumerable<ScreenText> texts) =>
        texts.FirstOrDefault(t => Letters(t.S.Replace('0', 'o')) is "carbolos" or "carbolo")?.Box;

    /// Null when the page isn't showing. `read` reads a picture and gives boxes in its pixels.
    public static BoloPanel? Read(Picture image, Func<Picture, List<ScreenText>> read)
    {
        var texts = read(image);
        if (HeaderIn(texts) is not { } header) return null;
        // Read the plates again by themselves. The ABC icon beside them makes the first letters get cut off, above all on plates that start with ABC.
        double unit = header.W;
        var column = new Box(header.MidX + unit * 1.25, header.MaxY, unit * 0.95, unit * 2.3).Within(image.Bounds).Whole();
        var alone = new List<ScreenText>();
        if (column.W > 10 && column.H > 10 && image.Crop(column) is { } crop)
            alone = read(crop).Select(t => t with { Box = t.Box.Moved(column.X, column.Y) }).ToList();
        if (Panel(MergePlates(texts, alone)) is not { } panel) return null;
        panel.Area = panel.Area.Within(image.Bounds).Whole();
        panel.Bar = Bar(image, header);
        if (panel.Bar is not null) panel.Complete = false;   // more cars than fit
        return panel;
    }

    /// Puts the two reads of the plates together.
    public static List<ScreenText> MergePlates(List<ScreenText> texts, List<ScreenText> alone)
    {
        if (HeaderIn(texts) is not { } header) return texts;
        var all = texts.ToList();
        foreach (var second in alone)
        {
            if (CleanPlate(second.S) is not { } clean) continue;
            var b = Car.Key(clean);
            int i = all.FindIndex(t => Math.Abs(t.Box.MidY - second.Box.MidY) < header.W * 0.08 && (t.Box.MidX - header.MidX) / header.W >= 1.3);
            if (i < 0) { all.Add(second); continue; }
            if (CleanPlate(all[i].S) is not { } first) { all[i] = second; continue; }
            var a = Car.Key(first);
            if (a == b) all[i] = all[i] with { Confidence = Math.Max(all[i].Confidence, second.Confidence) };
            else if (a == "ABC" + b || IsCut(a, b)) all[i] = second;         // the icon got stuck to the plate, or letters got cut off: never made up
            else if (!IsCut(b, a))
            {
                var better = second.Confidence >= all[i].Confidence ? second : all[i];
                all[i] = better with { Confidence = Math.Min(better.Confidence, 0.9) };      // not sure: wait for a second look
            }
        }
        return all;
    }

    public static BoloPanel? Panel(List<ScreenText> texts)
    {
        if (HeaderIn(texts) is not { } header) return null;
        double unit = header.W;
        var panel = new BoloPanel { Header = header, Area = new(header.MidX - unit * 2.2, header.Y - unit * 0.1, unit * 4.4, unit * 2.55) };

        // Columns are measured in header widths from the header's centre, so any screen size works.
        double Column(ScreenText t) => (t.Box.MidX - header.MidX) / unit;
        var cells = texts.Where(t => t.Box.MidY > header.MaxY && t.Box.MidY < header.MidY + unit * 2.35 && Column(t) is >= -1.8 and < 2.4).OrderBy(t => t.Box.MidY);

        // Group the text into rows. A gap means a whole row couldn't be read.
        var lines = new List<List<ScreenText>>();
        double lastY = header.MidY;
        foreach (var cell in cells)
        {
            if (lines.Count > 0 && cell.Box.MidY - lines[^1][0].Box.MidY < unit * 0.11) lines[^1].Add(cell);
            else
            {
                if (cell.Box.MidY - lastY > unit * 0.42) { panel.Complete = panel.Solid = false; panel.Unread.Add("(gap)"); }
                lines.Add([cell]);
            }
            lastY = cell.Box.MidY;
        }

        // Game plates are all capitals. Small letters there mean another window is covering the list.
        if (lines.SelectMany(l => l).Any(t => Column(t) >= 1.3 && t.S.Count(char.IsLower) >= 2))
        {
            panel.Complete = panel.Solid = false;
            panel.Unread.Clear();
            panel.Unread.Add("another window is in the way");
            return panel;
        }
        // Where rows can be, from the header's centre. The first one sits at 0.33 until the list is scrolled.
        double Height(List<ScreenText> line) => (line.Average(t => t.Box.MidY) - header.MidY) / unit;
        if (lines.Count > 0 && Height(lines[0]) > 0.385) { panel.Complete = false; panel.CutTop = true; panel.Unread.Add("(scrolled)"); }
        foreach (var line in lines)
        {
            // Scrolled halfway out of the list: only part of the letters show, so whatever it says is wrong.
            if (Height(line) is < 0.275 or >= 2.26)
            {
                panel.Complete = false;
                if (Height(line) < 1) panel.CutTop = true; else panel.CutBottom = true;
                panel.Unread.Add("(cut off)");
                continue;
            }
            var vehicle = string.Join(' ', line.Where(t => Column(t) < 0.9).OrderBy(t => t.Box.X).Select(t => PlainLetters(t.S)));
            var worst = line.Where(t => Column(t) is < 0.9 or >= 1.3).Select(t => t.Confidence).DefaultIfEmpty(0).Min();      // not the icon
            var plate = line.FirstOrDefault(t => Column(t) >= 1.3) is { } cell ? CleanPlate(cell.S) : null;
            if (worst >= 0.5 && vehicle.Length > 0 && plate is not null)
            {
                var id = new Car(plate, vehicle).Id;
                if (panel.Rows.Any(r => new Car(r.Plate, r.Vehicle).Id == id)) continue;
                panel.Rows.Add(new(plate, vehicle, worst >= 0.99 && vehicle.All(char.IsAscii)));
                panel.Spots.Add(new(header.MidX - unit * 0.35, line.Average(t => t.Box.MidY)));
            }
            else
            {
                panel.Complete = panel.Solid = false;
                panel.Unread.Add(string.Join(' ', line.Select(t => t.S)));
            }
        }
        return panel;
    }

    /// Looks just right of the rows for the longest stretch of dull yellow.
    public static ScrollBar? Bar(Picture image, Box h)
    {
        double u = h.W, top = h.MidY + 0.2 * u, tall = 2.138 * u;
        var strip = new Box(h.MidX + 2.0 * u, top, 0.3 * u, tall).Whole().Within(image.Bounds);
        if (strip.W <= 4 || strip.H <= tall * 0.8 || image.Crop(strip) is not { } p) return null;
        int bestFrom = 0, best = 0;
        for (int x = 0; x < p.W; x++)
        {
            int from = 0, length = 0;
            for (int y = 0; y < p.H; y++)
            {
                var (r, g, b) = p.Rgb(x, y);
                if (r > 95 && g > 85 && r - b > 25 && Math.Abs(r - g) < 45)
                {
                    if (length == 0) from = y;
                    if (++length > best) (bestFrom, best) = (from, length);
                }
                else length = 0;
            }
        }
        return best > tall * 0.06 ? new(bestFrom / tall, (bestFrom + best) / tall) : null;
    }

    /// Quick colour check, so a picture of the game world isn't read for nothing. The list is dark blue.
    public static bool LooksLikeList(Picture p)
    {
        int blue = 0, total = 0;
        for (int y = 0; y < p.H; y += 6)
            for (int x = 0; x < p.W; x += 6)
            {
                var (r, _, b) = p.Rgb(x, y);
                if (b > r + 12 && b < 150) blue++;
                total++;
            }
        return blue * 2 > total;
    }

    // The tablet's buttons

    /// Where to look for the red X. The title's width isn't read exactly, so this is only roughly right.
    public static Box CloseSearch(Box h) => new Box(h.MidX + 1.5 * h.W, h.MidY - 3.5 * h.W, 1.1 * h.W, 0.85 * h.W).Whole();

    /// The middle of the tablet's red X. Null when the tablet isn't open, so nothing else ever gets clicked.
    public static Spot? FindClose(Picture p, double u)
    {
        int w = p.W, h = p.H;
        if (w <= 10 || h <= 10) return null;
        bool Red(int x, int y) { var (r, g, b) = p.Rgb(x, y); return r > 140 && g < 80 && b < 100; }
        bool Navy(int x, int y) { if (!p.Has(x, y)) return false; var (r, _, b) = p.Rgb(x, y); return b > r + 12 && b < 110; }
        var done = new bool[w * h];
        int best = 0;
        Spot? spot = null;
        for (int y0 = 0; y0 < h; y0++)
            for (int x0 = 0; x0 < w; x0++)
            {
                if (done[y0 * w + x0] || !Red(x0, y0)) continue;
                var todo = new Stack<(int X, int Y)>([(x0, y0)]);
                int n = 0, x1 = x0, x2 = x0, y1 = y0, y2 = y0;
                done[y0 * w + x0] = true;
                while (todo.TryPop(out var at))
                {
                    var (x, y) = at;
                    n++; x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); y1 = Math.Min(y1, y); y2 = Math.Max(y2, y);
                    foreach (var (a, b) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                        if (p.Has(a, b) && !done[b * w + a] && Red(a, b)) { done[b * w + a] = true; todo.Push((a, b)); }
                }
                double bw = x2 - x1 + 1, bh = y2 - y1 + 1, filled = n / (bw * bh);
                int gap = Math.Max(3, (int)(u * 0.04));
                // As big as the X, about square, mostly gaps, and on the dark blue bar.
                if (bw / u is < 0.1 or > 0.3 || bh / u is < 0.1 or > 0.3 || bw / bh is < 0.7 or > 1.4 || filled is < 0.2 or > 0.75) continue;
                int navy = new[] { (x1 - gap, (y1 + y2) / 2), (x2 + gap, (y1 + y2) / 2), ((x1 + x2) / 2, y1 - gap), ((x1 + x2) / 2, y2 + gap) }.Count(s => Navy(s.Item1, s.Item2));
                if (navy >= 3 && n > best) (best, spot) = (n, new Spot(x1 + bw / 2, y1 + bh / 2));
            }
        return spot;
    }

    /// The house button, from the X and the words "Car BOLOs". Going by how far apart those are is exact.
    public static Spot HomeSpot(Spot close, Box header)
    {
        double u = (header.MidY - close.Y) / 3.04;
        return new(close.X - 9.09 * u, close.Y + 0.5 * u);
    }

    /// The yellow "< Back" button on a car's page.
    public static Box BackButton(Spot close, Box header)
    {
        double u = (header.MidY - close.Y) / 3.04;
        return new Box(close.X - 8.61 * u, close.Y - 0.07 * u, 0.4 * u, 0.14 * u).Whole();
    }

    /// The yellow SUBMIT button on the tablet's "Database Login" page, which the game fills in by itself. Null unless the title and the button are both there.
    public static Spot? LoginButton(Picture image, List<ScreenText> texts)
    {
        if (texts.FirstOrDefault(t => Letters(t.S) == "databaselogin")?.Box is not { } title) return null;
        if (texts.FirstOrDefault(t => Letters(t.S) == "submit" && t.Box.Y > title.MaxY && Math.Abs(t.Box.MidX - title.MidX) < title.W)?.Box is not { } submit) return null;
        return image.Crop(submit.Inset(-submit.W * 0.5, -submit.H * 0.2)) is { } button && IsYellow(button) ? new(submit.MidX, submit.MidY) : null;
    }

    /// Mostly yellow, with some dark letters.
    public static bool IsYellow(Picture p)
    {
        int yellow = 0;
        for (int y = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++) { var (r, g, b) = p.Rgb(x, y); if (r > 190 && g > 150 && b < 140) yellow++; }
        return yellow * 2 > p.W * p.H;
    }

    /// What one look at the list says about a plate. Null when it can't tell. `all` means nothing is hidden further down.
    public static Bolo? Verdict(string plate, IEnumerable<string> list, bool all)
    {
        var key = Car.Key(plate);
        var keys = list.Select(Car.Key).ToList();
        if (keys.Contains(key)) return Bolo.Wanted;
        if (keys.Any(k => Distance(k, key) <= 1)) return null;               // could be this plate, read badly
        return all ? Bolo.Clear : null;
    }
}
