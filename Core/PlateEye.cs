namespace VoiceChat;

/// A plate seen on a car, and where.
public sealed record SeenPlate(string Plate, Box Box, bool Saved = false, bool Custom = false)       // custom: not the usual ABC-123 kind
{
    /// How close it is. The usual kind wins a near tie, and SAMPLE is only on parked show cars.
    public double Size => Box.W * (Plate == "SAMPLE" ? 0.4 : Custom ? 0.7 : 1);
}

/// Finds license plates on the cars in front of you.
public static class PlateEye
{
    /// How one look is taken: how many overlapping pieces, and how each is changed.
    public sealed record Look(int Cols, int Rows, Zoom Zoom);

    /// Every look is different, because each one catches plates the others miss.
    public static readonly Look[] Looks = MakeLooks();
    private static Look[] MakeLooks()
    {
        Look near = new(4, 3, new(2)), far = new(5, 4, new(3));              // these two catch the most
        Look huge = new(1, 1, new(1)), close = new(2, 2, new(1));            // right up against the plate, it doesn't fit in a piece
        return [near, far, huge, close, near, far, huge, close, new(4, 3, new(2, 1.8)), near, far, huge, new(4, 3, new(2, 1.3, 18)), near, far, close, new(4, 3, new(2, 1.3, -18))];
    }

    /// Reads small text in a big picture by zooming in on overlapping pieces. `more` makes up for a screen with fewer pixels.
    public static List<ScreenText> ReadPieces(Picture image, Look look, double more, Func<Picture, Zoom, List<ScreenText>> read)
    {
        double w = image.W / (look.Cols - 0.15 * (look.Cols - 1)), h = image.H / (look.Rows - 0.15 * (look.Rows - 1));
        var found = new List<ScreenText>[look.Cols * look.Rows];
        // Half the processor at most: the game needs it too.
        Parallel.For(0, found.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            var piece = new Box(i % look.Cols * w * 0.85, i / look.Cols * h * 0.85, w, h).Whole().Within(image.Bounds);
            found[i] = image.Crop(piece) is not { } crop ? [] : read(crop, look.Zoom with { Scale = look.Zoom.Scale * more })
                .Select(t => t with { Box = t.Box.Moved(piece.X, piece.Y) })
                // Cut off by the edge of the piece: half a plate. The piece next to it has all of it.
                .Where(t => !(t.Box.X < piece.X + 2 && piece.X > 0) && !(t.Box.MaxX > piece.MaxX - 2 && piece.MaxX < image.W)).ToList();
        });
        return found.SelectMany(f => f).ToList();
    }

    private static readonly HashSet<string> Tablet = ["carbolos", "vehicleinformation", "ownerinformation", "searchrecords", "dashboard", "activityboard"];

    /// Plates in a picture of the game world. Null while the tablet is open: those plates are on a list, not on a car.
    /// `onPlate` says whether the text at a spot is dark letters on a light plate, which is how custom plates are told from other words.
    public static List<SeenPlate>? OnCars(IReadOnlyCollection<ScreenText> texts, IReadOnlyCollection<Car> known, Func<Box, bool>? onPlate = null)
    {
        if (texts.Any(t => Tablet.Contains(BoloList.Letters(t.S)))) return null;
        var seen = new List<SeenPlate>();
        foreach (var t in texts)
        {
            if (t.Confidence < 0.5 || t.S.Any(char.IsLower) || BoloList.CleanPlate(t.S) is not { } plate) continue;
            var key = Car.Key(plate);
            if (key.Length >= 4 && known.FirstOrDefault(c => Car.Key(c.Plate) == key) is { } car) seen.Add(new(car.Plate, t.Box, Saved: true));
            else if (key.Length == 6 && key[..3].All(char.IsAsciiLetterUpper) && key[3..].All(char.IsAsciiDigit) && (plate == key || plate[3] == '-' && plate.Length == 7))
                seen.Add(new(key[..3] + "-" + key[3..], t.Box));
            else if (IsCustom(plate) && onPlate?.Invoke(t.Box) == true) seen.Add(new(plate, t.Box, Custom: true));
        }
        // Wanted cars first, then the closest one.
        return seen.OrderByDescending(s => s.Saved).ThenByDescending(s => s.Size).ToList();
    }

    /// Words that are on cars and signs but aren't plates.
    private static readonly string[] NotPlates = ["POLICE", "SHERIFF", "TROOPER", "STATE", "FIRE", "RESCUE", "MEDIC", "AMBULANCE", "EMS", "DOT", "TAXI", "STOP", "ONLY", "OPEN", "CLOSED",
        "EXIT", "ENTER", "SALE", "YIELD", "SPEED", "LIMIT", "PARKING", "BANK", "SHOP", "BUS", "CITY", "RIVER", "LIBERTY", "COUNTY", "ELS", "LERPRC", "MAP", "MPH"];

    private static bool IsCustom(string plate)
    {
        var key = Car.Key(plate);
        return key.Length is >= 3 and <= 8 && key.Any(char.IsLetter) && !NotPlates.Any(n => n == key || (n.Length >= 5 && Text.Distance(n, key) <= 1));
    }

    /// Dark letters on a light plate. Compared with its own background, because at night the white part of a plate is a dark grey.
    /// Measured in the game: plates are 59% light or more, buttons and signs under 56%. `k` is the size of the screen next to a Mac's.
    public static bool DarkOnLight(Box box, Picture image, double k)
    {
        if (box.W < 40 * k || image.Crop(box.Inset(box.W * 0.04, box.H * 0.12)) is not { W: >= 12, H: >= 5 } p) return false;
        int n = p.W * p.H;
        var bright = new int[n];
        var tint = new double[n];
        for (int i = 0; i < n; i++)
        {
            int b = p.Bytes[i * 4], g = p.Bytes[i * 4 + 1], r = p.Bytes[i * 4 + 2], top = Math.Max(r, Math.Max(g, b));
            bright[i] = (r * 3 + g * 6 + b) / 10;
            tint[i] = (double)(top - Math.Min(r, Math.Min(g, b))) / Math.Max(top, 1);
        }
        var order = bright.Order().ToArray();
        int high = order[n * 9 / 10], low = order[n / 10], light = 0;
        if (high < 45 || low * 4 > high) return false;
        double tints = 0;
        for (int i = 0; i < n; i++) if (bright[i] > (high + low) / 2) { light++; tints += tint[i]; }
        return (double)light / n >= 0.56 && tints / light < 0.3;
    }
}

/// Adds up several looks. One look can misread a letter; the plate it keeps reading is the right one.
public sealed class PlateVotes
{
    private sealed class Vote(SeenPlate s) { public readonly string Plate = s.Plate; public readonly bool Custom = s.Custom; public int Count = 1; public double Size = s.Size; public bool Saved = s.Saved; }
    private readonly List<Vote> votes = [];

    public void Add(IEnumerable<SeenPlate> seen)
    {
        foreach (var s in seen.DistinctBy(s => Car.Key(s.Plate)))            // pieces overlap: one vote a look
        {
            if (votes.Find(v => Car.Key(v.Plate) == Car.Key(s.Plate)) is { } v)
            {
                v.Count++;
                v.Size = s.Size;                                             // how close it is now
                v.Saved |= s.Saved;
            }
            else votes.Add(new(s));
        }
    }

    /// A wanted car first, then the closest one. `sure` needs two looks that agree (three for a custom plate, which could be any word),
    /// and a clear win over anything that looks almost the same, such as TEA-485 and TEA-483.
    public string? Best(bool sure) => votes.Where(v =>
    {
        var key = Car.Key(v.Plate);
        if (votes.Any(o => Car.Key(o.Plate) is var k && k.Length > key.Length && k.Contains(key))) return false;        // "PLE" is only part of "SAMPLE"
        int rival = votes.Where(o => o.Plate != v.Plate && Text.Distance(Car.Key(o.Plate), key) <= 2).Select(o => o.Count).DefaultIfEmpty(0).Max();
        return sure ? v.Count >= (v.Custom && !v.Saved ? 3 : 2) && (rival == 0 || v.Count >= rival + 2) : v.Count >= rival;
    }).OrderByDescending(v => v.Saved).ThenByDescending(v => v.Size).ThenByDescending(v => v.Count).FirstOrDefault()?.Plate;
}
