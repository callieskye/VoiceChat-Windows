using System.Globalization;
using System.Text;

namespace VoiceChat;

/// What we keep from a car's page in Search Records.
public sealed record CarDetails(string Vehicle, string Color)
{
    public string? Suspect { get; init; }                    // where the pictures are saved
    public bool Sharp { get; init; }                         // the suspect is Roblox's own picture, not the small one off the screen
    public string? Car { get; init; }
    public int CarSpan { get; init; }                        // how much of the car that view shows; a wider one replaces it
    public DateTime? Checked { get; init; }                  // when its page last showed the colour
}

/// A car's page. The owner's name is only used to find their picture: it's never saved or logged.
public sealed record RecordPage(string Plate, string Vehicle, string Color)
{
    public Box Area { get; init; }                           // the part of the page we need
    public Box? Suspect { get; init; }
    public Box Car { get; init; }                            // the part with the turning car
    public string? Username { get; init; }                   // both places on the page agree
    public IReadOnlyList<string> Guesses { get; init; } = [];        // what each place said
    public string? DisplayName { get; init; }
}

/// The car cut out of its plain blue box, and how wide it is there.
public sealed record CarShot(Picture Image, int Width);

/// Reads a car's page in the game's Search Records.
public static class Records
{
    /// Finds the page by its headings. Null when it isn't showing.
    public static RecordPage? Page(IReadOnlyList<ScreenText> texts)
    {
        Box? Heading(string name) => texts.FirstOrDefault(t => BoloList.Letters(t.S) == name)?.Box;
        if (Heading("vehicleinformation") is not { } head) return null;
        double unit = head.W;
        // Rows sit at fixed steps under the heading: 0 car, 1 plate, 2 colour, 3 owner.
        string? RowAt(int n)
        {
            double y = head.MidY + unit * (0.232 + 0.231 * n);
            var cells = texts.Where(t => Math.Abs(t.Box.MidY - y) < unit * 0.09 && Math.Abs(t.Box.MidX - head.MidX - unit * 0.09) < unit * 0.35).OrderBy(t => t.Box.X).ToList();
            return cells.Count > 0 && cells.All(t => t.Confidence >= 0.5) ? string.Join(' ', cells.Select(t => t.S)) : null;
        }
        // Long names reach the "Tt" icon beside them, which then gets read as part of the name.
        if (RowAt(0) is not { } named || RowAt(1) is not { } plated || BoloList.CleanPlate(plated) is not { } plate || RowAt(2) is not { } color) return null;
        var vehicle = BoloList.PlainLetters(Text.Replace(named, @"^T{2}\s+", ""));

        var area = new Box(head.MidX - unit * 3.1, head.Y - unit * 0.1, unit * 4.05, unit * 2.1);
        var page = new RecordPage(plate, vehicle, color) { Area = area };
        double end = head.MidY + unit;
        if (Heading("ownerinformation") is { } owner)
        {
            double w = owner.W, y = owner.MidY + w * 0.586, rowY = head.MidY + unit * 0.925;
            end = owner.Y;
            static string? Longest(IEnumerable<ScreenText> cells) => cells.Select(t => CleanUsername(t.S)).OfType<string>().MaxBy(s => s.Length);
            // The username is on the page twice, each with an icon that may get read along with it.
            var second = Longest(texts.Where(t => Math.Abs(t.Box.MidY - y) < w * 0.07 && (t.Box.MidX - owner.MidX) / w is >= -0.4 and < 0.95 && t.Confidence >= 0.3));
            var first = Longest(texts.Where(t => Math.Abs(t.Box.MidY - rowY) < unit * 0.09 && Math.Abs(t.Box.MidX - head.MidX - unit * 0.09) < unit * 0.5 && t.Confidence >= 0.3));
            var display = texts.Where(t => Math.Abs(t.Box.MidY - owner.MidY - w * 0.79) < w * 0.07 && Math.Abs(t.Box.MidX - owner.MidX) < w * 0.12).ToList();
            page = page with
            {
                Suspect = new(owner.MidX - w * 1.02, owner.MidY + w * 0.16, w * 0.51, w * 0.49),
                Username = first is not null && second is not null && LookTheSame(first, second) ? first : null,
                Guesses = new[] { first, second }.OfType<string>().ToList(),
                DisplayName = display is [{ Confidence: >= 0.5 } one] ? one.S : null,
            };
        }
        // Everything left of the vehicle rows and above the owner heading; the car's blue box is in there.
        return page with { Car = new(area.X, area.Y, Math.Max(1, head.MidX - unit * 0.94 - area.X), Math.Max(1, end - area.Y)) };
    }

    /// A Roblox username out of what was read: icon dropped, accents dropped, gaps turned back into underscores.
    public static string? CleanUsername(string raw)
    {
        var plain = new string(raw.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        int start = 0;
        while (start < plain.Length && !char.IsAsciiLetterOrDigit(plain[start])) start++;
        var name = plain[start..].Trim().Replace(' ', '_').Keep(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        return name.Length is >= 3 and <= 26 ? name : null;
    }

    /// Equal once l, I and 1, O and 0, and underscores are treated as the same.
    public static bool LookTheSame(string a, string b)
    {
        static string Fold(string s) => s.ToLowerInvariant().Replace("_", "").Replace('l', '1').Replace('i', '1').Replace('o', '0');
        return Fold(a) == Fold(b);
    }

    /// Cars get repainted, and the game's list doesn't show colours: look at the page again after this long.
    private static readonly TimeSpan ColorLasts = TimeSpan.FromMinutes(10);

    /// Everything about this car is saved and its colour was seen lately, so "BOLO update" can skip its page. When in doubt, it gets opened.
    public static bool CanSkip(Car row, IEnumerable<Car> cars, IReadOnlyDictionary<string, CarDetails> details, DateTime now)
    {
        static string Digits(string s) => s.Keep(char.IsDigit);
        var same = cars.Where(c => Car.Key(c.Plate) == Car.Key(row.Plate) && Digits(c.Vehicle) == Digits(row.Vehicle) && PlateSync.Misread(c, row)).Select(c => c.Id);
        return same.Prepend(row.Id).Any(id => details.TryGetValue(id, out var d) && d is { Color.Length: > 0, Suspect: not null, Car: not null, CarSpan: > 0, Checked: { } at } && now - at < ColorLasts);
    }

    // The pictures

    /// False while the suspect's picture is still loading (an empty, evenly shaded box).
    public static bool HasSomeone(Picture p)
    {
        const int size = 48;
        if (p.W < size / 2 || p.H < size / 2) return false;
        // The empty box only changes top to bottom, so look for rows that change left to right.
        int busy = 0;
        for (int y = 0; y < size; y++)
        {
            int low = 255, high = 0;
            for (int x = 3; x < size - 3; x++)
            {
                int x0 = x * p.W / size, x1 = Math.Max(x0 + 1, (x + 1) * p.W / size), y0 = y * p.H / size, y1 = Math.Max(y0 + 1, (y + 1) * p.H / size), sum = 0;
                for (int py = y0; py < y1; py++) for (int px = x0; px < x1; px++) { var (r, g, b) = p.Rgb(px, py); sum += (r * 3 + g * 6 + b) / 10; }
                int gray = sum / ((x1 - x0) * (y1 - y0));
                low = Math.Min(low, gray);
                high = Math.Max(high, gray);
            }
            if (high - low > 25) busy++;
        }
        return busy > size / 4;
    }

    private static (int First, int Last)? Ends(int[] counts, int more)
    {
        int first = Array.FindIndex(counts, n => n > more);
        return first < 0 ? null : (first, Array.FindLastIndex(counts, n => n > more));
    }

    /// Nothing while the car is still loading, or when something covers the box.
    public static CarShot? Shot(Picture p)
    {
        int w = p.W, h = p.H;
        if (w <= 40 || h <= 40) return null;
        // The box is the only big patch of this light blue. Less red also counts: a Mac's screen shows the same blue a little greyer.
        bool Blue(int x, int y) { var (r, g, b) = p.Rgb(x, y); return r is > 90 and < 156 && Math.Abs(g - 171) < 22 && Math.Abs(b - 193) < 26; }
        int[] rows = new int[h], columns = new int[w];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (Blue(x, y)) { rows[y]++; columns[x]++; }
        int wide = rows.Max() / 2, tall = columns.Max() / 2;
        if (wide <= 20 || tall <= 20 || Ends(rows, wide) is not { } up || Ends(columns, tall) is not { } side) return null;
        if ((double)(side.Last - side.First) / Math.Max(1, up.Last - up.First) is < 1.4 or > 2.5) return null;
        int left0 = side.First + 4, right0 = side.Last - 4, top0 = up.First + 4, bottom0 = up.Last - 4;
        if (!Blue(left0, top0) || !Blue(right0, top0) || !Blue(left0, bottom0) || !Blue(right0, bottom0)) return null;      // covered
        var back = p.Rgb(left0, top0);
        Array.Clear(rows);
        Array.Clear(columns);
        for (int y = top0; y <= bottom0; y++)
            for (int x = left0; x <= right0; x++)
            {
                var (r, g, b) = p.Rgb(x, y);
                if (Math.Abs(r - back.R) + Math.Abs(g - back.G) + Math.Abs(b - back.B) > 36) { rows[y]++; columns[x]++; }
            }
        if (Ends(rows, 2) is not { } v || Ends(columns, 2) is not { } c) return null;
        if (c.Last - c.First <= (side.Last - side.First) / 6 || v.Last - v.First <= (up.Last - up.First) / 10) return null;
        double space = (side.Last - side.First) * 0.025;
        var box = new Box(c.First, v.First, c.Last - c.First + 1, v.Last - v.First + 1).Inset(-space, -space).Within(new(left0, top0, right0 - left0 + 1, bottom0 - top0 + 1));
        return p.Crop(box) is { } cut ? new(cut, c.Last - c.First + 1) : null;
    }

    /// Cuts off the see-through space around an avatar so the body fills the picture. The fourth byte says how solid a pixel is.
    public static Picture Trimmed(Picture p)
    {
        // Count solid pixels, so a stray speck doesn't keep the empty space.
        int[] rows = new int[p.H], columns = new int[p.W];
        for (int y = 0, i = 3; y < p.H; y++) for (int x = 0; x < p.W; x++, i += 4) if (p.Bytes[i] > 40) { rows[y]++; columns[x]++; }
        if (Ends(rows, 2) is not { } v || Ends(columns, 2) is not { } c) return p;
        return p.Crop(new Box(c.First, v.First, c.Last - c.First + 1, v.Last - v.First + 1).Inset(-8, -8)) ?? p;
    }

    /// "ABC123 Chevlon Corbeta 8 2023", safe as a file's name.
    public static string FileName(Car car)
    {
        var name = car.Vehicle.Keep(c => char.IsLetterOrDigit(c) || c is ' ' or '-');
        return $"{Car.Key(car.Plate)} {name[..Math.Min(60, name.Length)]}".Trim();
    }
}
