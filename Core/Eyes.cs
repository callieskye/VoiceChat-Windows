namespace VoiceChat;

public enum GameKey { Zero, Y }

/// The game's window, and the keys and mouse in it. Every place is in the window's own pixels. The tests use a pretend one.
public interface IGame
{
    bool InFront { get; }
    (int W, int H)? Size { get; }
    /// How much bigger Windows draws things: 1, 1.25, 1.5...
    double Scale { get; }
    /// A picture of part of the window, or of all of it. Null when it can't be seen.
    Picture? Look(Box? area = null);
    /// The text in a picture, with boxes in its own pixels. Used from several threads at once.
    List<ScreenText> Read(Picture picture, Zoom zoom);

    void Press(GameKey key);
    void Click(Spot at);                                     // puts the mouse back afterwards
    void QuickClick(Spot at, bool ready = false);            // `ready`: the mouse is there already
    void Scroll(Spot at, int lines);                         // up is more than 0
    void MoveMouse(Spot at);
    Spot? Mouse { get; }
    Task Finished();                                         // everything asked for so far is typed and clicked
    bool HandsBusy { get; }                                  // you're driving, walking or holding a mouse button
}

/// Finds things in the game's window. Once it has found the BOLO list it only looks at that spot, which is faster.
/// Pictures are thrown away right after they're read.
/// A car's page, and the pictures on it.
public sealed record Record(RecordPage Page, Picture? Suspect, CarShot? Car);

public sealed class Eyes(IGame game, Action<string> log)
{
    private const double Tall = 1964;                        // the Mac screen everything was measured on

    private (int W, int H) size;
    private Box? area, header;                               // where the list and the words "Car BOLOs" were last seen
    private Picture? lastPicture;
    private BoloPanel? lastPanel;
    private Box? recordArea;                                 // where a car's page was last seen
    private Picture? lastRecordPicture;
    private Record? lastRecord;
    private DateTime lastSearch, lastDeathSearch;
    private double deathX = 0.5;                             // the message's middle, across the window
    private string lastNote = "";

    public bool KnowsTablet => header is not null;
    /// Looks in a row where the list didn't change at all: the tablet has stopped moving.
    public int Steady { get; private set; }
    /// While the app is clicking: until then, only watch the known spot. Searching the whole window takes longer.
    public DateTime SearchAfter { get; set; }
    public Spot? PanicKnown { get; set; }                    // where the button was when it last worked

    private Box Window() => new(0, 0, size.W, size.H);
    private double K => size.H / Tall;
    /// Text has to be about as big as on the Mac's sharper screen before it can be read well.
    private Zoom Closer(double zoom) => new(zoom * Math.Max(1, 1 / K));
    /// Parts of the game grow with the window and parts stay the same size, so more than one size is tried.
    private List<double> Sizes()
    {
        var all = new List<double>();
        foreach (double k in new[] { K, 0.5, 0.5 * game.Scale }) if (all.All(o => Math.Abs(o / k - 1) > 0.08)) all.Add(k);
        return all;
    }

    /// False when there's no game to look at. A window that changed size means every spot moved.
    private bool Ready()
    {
        if (!game.InFront || game.Size is not { W: > 300, H: > 200 } now) return false;
        if (now != size)
        {
            size = now;
            area = header = null;
            recordArea = null;
            lastPicture = lastRecordPicture = null;
            PanicKnown = null;
        }
        return true;
    }

    private void Note(string text) { if (text != lastNote) { lastNote = text; log(text); } }

    // The BOLO list

    /// Where to click for each car on the list, by car.
    public Dictionary<string, Spot> RowSpots { get; private set; } = [];

    /// The list or a car's page, if one is showing. `thorough` searches the whole window right away.
    public async Task<(BoloPanel? List, Record? Page)> Tablet(bool thorough)
    {
        if (!Ready()) return default;
        if (area is { } at && await LookAt(at) is { } panel) return (panel, null);
        if (recordArea is { } there && await LookAtRecord(there) is { } record) return (null, record);
        Steady = 0;
        var now = DateTime.UtcNow;
        if (area is not null && recordArea is not null && now < SearchAfter) return default;
        if (!thorough && now - lastSearch < TimeSpan.FromSeconds(area is null || recordArea is null ? 1.5 : 5)) return default;
        lastSearch = now;
        var zoom = Closer(1);
        var (found, page) = await Task.Run(() =>
        {
            if (game.Look() is not { } all) return (null, null);
            var texts = game.Read(all, zoom);
            return BoloList.Panel(texts) is { } list ? (list, (RecordPage?)null) : (null, Records.Page(texts));
        });
        if (page is not null)
        {
            if (recordArea is null) log("found a car page");
            var part = page.Area.Within(Window()).Whole();
            recordArea = part;
            return (null, await LookAtRecord(part));
        }
        if (found is null) return default;
        var spot = found.Area.Within(Window()).Whole();
        if (area is null) log("found the list");
        area = spot;
        header = found.Header;
        return (await LookAt(spot), null);
    }

    private async Task<Record?> LookAtRecord(Box at)
    {
        var (before, known) = (lastRecordPicture, lastRecord);
        var zoom = Closer(1.3);
        (lastRecordPicture, lastRecord) = await Task.Run(() =>
        {
            if (game.Look(at) is not { } p) return (null, null);
            if (p.SameAs(before)) return (before, known);
            if (!BoloList.LooksLikeList(p) || Records.Page(game.Read(p, zoom)) is not { } page) return (p, null);
            return (p, new Record(page, page.Suspect is { } s ? p.Crop(s) : null, p.Crop(page.Car) is { } box ? Records.Shot(box) : null));
        });
        return lastRecord;
    }

    /// The yellow Back button, if it's really there.
    public async Task<Spot?> BackSpot()
    {
        if (await OpenTablet() is not { } tablet || header is not { } h) return null;
        var button = BoloList.BackButton(tablet.Close, h);
        return await Task.Run(() => game.Look(button) is { } p && BoloList.IsYellow(p) ? new Spot(button.MidX, button.MidY) : (Spot?)null);
    }

    private async Task<BoloPanel?> LookAt(Box at)
    {
        var (before, known) = (lastPicture, lastPanel);
        var zoom = Closer(2);
        var (picture, panel) = await Task.Run(() =>
        {
            if (game.Look(at) is not { } p) return (null, null);
            if (p.SameAs(before)) return (before, known);    // same picture: same answer, no need to read it again
            return (p, BoloList.LooksLikeList(p) ? BoloList.Read(p, part => game.Read(part, zoom)) : null);
        });
        if (picture is null) return null;
        bool same = ReferenceEquals(picture, before);
        (lastPicture, lastPanel) = (picture, panel);
        if (panel is null) return null;
        Steady = same ? Steady + 1 : 0;
        header = panel.Header.Moved(at.X, at.Y);
        RowSpots = [];
        foreach (var (row, spot) in panel.Rows.Zip(panel.Spots)) RowSpots.TryAdd(new Car(row.Plate, row.Vehicle).Id, new(at.X + spot.X, at.Y + spot.Y));
        Note("list: " + string.Join(", ", panel.Rows.Select(r => $"{r.Plate} ({r.Vehicle})")) + (panel.Complete ? "" : "  UNREAD: " + string.Join(" / ", panel.Unread)));
        return panel;
    }

    /// The middle of the list, for scrolling.
    public Spot? ListSpot => header is { } h ? new(h.MidX, h.MidY + 1.2 * h.W) : null;

    /// Null unless the tablet is open right now.
    public async Task<(Spot Home, Spot Close)?> OpenTablet()
    {
        if (!Ready() || header is not { } h) return null;
        var search = BoloList.CloseSearch(h);
        if (search.X < 0 || search.Y < 0) return null;
        var found = await Task.Run(() => game.Look(search) is { } p && BoloList.FindClose(p, h.W) is { } s ? new Spot(search.X + s.X, search.Y + s.Y) : (Spot?)null);
        return found is { } x ? (BoloList.HomeSpot(x, h), x) : null;
    }

    /// SUBMIT on the tablet's login page, which is filled in already.
    public async Task<Spot?> SubmitSpot()
    {
        if (!Ready()) return null;
        var zoom = Closer(1);
        return await Task.Run(() => game.Look() is { } p ? BoloList.LoginButton(p, game.Read(p, zoom)) : null);
    }

    // The street and the cars

    /// The street name and direction from the bottom left corner.
    public async Task<Place> Where(bool quiet = false)
    {
        if (!Ready()) return new();
        var sizes = Sizes();
        var corner = new Box(0, size.H * 0.55, Math.Min(size.W, 420 * sizes.Max()), size.H * 0.45).Whole().Within(Window());
        var zoom = Closer(1);
        var (place, note) = await Task.Run(() =>
        {
            var note = "can't see the game";
            return (game.Look(corner) is { } p ? MiniMap.Read(p, game.Read(p, zoom), sizes, n => note = n) : new(), note);
        });
        if (!quiet) log("WHERE: " + note);
        return place;
    }

    /// Plates on the cars in front of you. Null when the game or the road can't be seen.
    public async Task<List<SeenPlate>?> Plates(IReadOnlyList<Car> known, int turn)
    {
        if (!Ready()) return null;
        var view = new Box(size.W * 0.12, size.H * 0.18, size.W * 0.76, size.H * 0.67).Whole();
        double k = K, more = Math.Max(1, 1 / K);
        var start = DateTime.UtcNow;
        var seen = await Task.Run(() => game.Look(view) is not { } p ? null
            : PlateEye.OnCars(PlateEye.ReadPieces(p, PlateEye.Looks[turn % PlateEye.Looks.Length], more, game.Read), known, b => PlateEye.DarkOnLight(b, p, k)));
        log($"STOP look {turn}: {(seen is null ? "tablet open" : seen.Count == 0 ? "no plate" : string.Join(", ", seen.Select(s => $"{s.Plate} {(int)s.Box.W}px")))}, {(int)(DateTime.UtcNow - start).TotalMilliseconds}ms");
        return seen;
    }

    // PANIC

    /// Is "You Died!" showing? Only the colours are checked, so `Title` still has to be read. Null when the game can't be seen.
    public async Task<(bool Maybe, Picture? Title)?> Death()
    {
        if (!Ready()) return null;
        var sizes = Sizes();
        double k = sizes.Max();
        // The message slides up from the bottom, so a strip as tall as the window is watched. It can be dragged, so now and then the whole window is searched too.
        var strip = new Box(size.W * deathX - 130 * k, 0, 260 * k, size.H).Whole().Within(Window());
        bool everywhere = DateTime.UtcNow - lastDeathSearch > TimeSpan.FromSeconds(0.25);
        if (everywhere) lastDeathSearch = DateTime.UtcNow;
        var window = Window();
        return await Task.Run<(bool, Picture?)?>(() =>
        {
            if (game.Look(strip) is not { } p) return null;
            foreach (double s in sizes)
                foreach (var title in Alarm.Titles(p, s)) return (true, p.Crop(title.Inset(-40 * s, -25 * s)));
            if (!everywhere || game.Look() is not { } all) return (false, null);
            bool half = all.H > 1400;
            var small = half ? all.Half() : all;
            foreach (double s in sizes)
                foreach (var title in Alarm.Titles(small, half ? s / 2 : s).Take(3))
                {
                    var box = title.Times(half ? 2 : 1);
                    deathX = box.MidX / window.W;
                    return (true, all.Crop(box.Inset(-60 * s, -30 * s)));
                }
            return (false, null);
        });
    }

    public Task<bool> SaysDied(Picture title)
    {
        var zoom = Closer(1.2);
        return Task.Run(() => Alarm.SaysDied(game.Read(title, zoom)));
    }

    /// The PANIC button on the radio in the bottom right corner. `quick` looks only at the spot where it was last time.
    public async Task<Spot?> PanicSpot(bool quick = false)
    {
        if (!Ready()) return null;
        var sizes = Sizes();
        double k = sizes.Max();
        var corner = quick && PanicKnown is { } last ? new Box(last.X - 90 * k, last.Y - 40 * k, 180 * k, 80 * k) : new Box(size.W * 0.75, size.H * 0.6, size.W * 0.25, size.H * 0.4);
        var at = corner.Whole().Within(Window());
        return await Task.Run(() =>
        {
            if (game.Look(at) is not { } p) return (Spot?)null;
            foreach (double s in sizes) if (Alarm.PanicButton(p, s) is { } found) return new Spot(at.X + found.X, at.Y + found.Y);
            return null;
        });
    }
}
