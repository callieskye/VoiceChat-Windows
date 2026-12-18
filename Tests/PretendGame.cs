using System.Collections.Concurrent;
using VoiceChat;

/// A pretend game on a 1920 x 1080 screen: a tablet with a list that scrolls, a radio, a street, cars and "You Died!".
/// It draws the colours the app looks for, and "reads" the words that are inside a picture.
sealed class PretendGame : IGame
{
    private const double U = 100, MidX = 960, MidY = 420, K = 1080 / 1964.0;                // the words "Car BOLOs"
    private static readonly Spot X = new(MidX + 2.05 * U, MidY - 3.04 * U), Home = new(X.X - 9.09 * U, X.Y + 0.5 * U), Submit = new(960, 600), PanicAt = new(1800, 900);
    private readonly Lock one = new();
    private Task work = Task.CompletedTask;
    private DateTime opened, radioUp;

    public List<Car> Cars = [];
    public string? Street = "Rockport Rd", OnRoad, Red;      // the plate in front of you, and big red words
    public bool Tablet, Login, WrongPage, Radio, Front = true, Busy;
    public Dictionary<string, string> Colors = [];           // by plate; the rest are Blue
    public bool NoPages, NoBack;                             // clicks on a car do nothing; the Back button is gone
    public HashSet<string> TakenOff = [];                    // plates that leave the list the moment they're clicked
    private Car? page;                                       // the car whose page is open
    private DateTime pageAt;
    private const double HeadX = 960, HeadY = 380;           // the words "Vehicle Information", 100 wide
    private static readonly Box BackAt = BoloList.BackButton(X, new(MidX - U / 2, MidY - 6.5, U, 13));
    public int Top, Panics;                                  // the first car that shows
    public readonly ConcurrentQueue<string> Did = new();

    public bool InFront => Front;
    public (int W, int H)? Size => (1920, 1080);
    public double Scale => 1;
    public bool HandsBusy => Busy;
    public Spot? Mouse { get; private set; } = new(5, 5);

    private bool PageShows => Tablet && !Login && page is not null && DateTime.UtcNow - pageAt > TimeSpan.FromSeconds(0.15);
    private bool ListShows => Tablet && !Login && !WrongPage && page is null && DateTime.UtcNow - opened > TimeSpan.FromSeconds(0.25);
    private bool RadioShows => Radio && DateTime.UtcNow - radioUp > TimeSpan.FromSeconds(0.15);
    private IEnumerable<(Car Car, double Y)> Rows => Cars.Skip(Top).Take(8).Select((c, i) => (c, MidY + (0.33 + 0.267 * i) * U));

    public Picture? Look(Box? area = null)
    {
        if (!Front) return null;
        var a = (area ?? new(0, 0, 1920, 1080)).Whole().Within(new(0, 0, 1920, 1080));
        int w = (int)a.W, h = (int)a.H;
        var bytes = new byte[w * h * 4];
        void Fill(Box b, int red, int green, int blue)
        {
            var c = b.Whole().Moved(-a.X, -a.Y).Within(new(0, 0, w, h));
            for (int y = (int)c.Y; y < c.MaxY; y++)
                for (int x = (int)c.X; x < c.MaxX; x++) { int i = (y * w + x) * 4; (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = ((byte)blue, (byte)green, (byte)red, 255); }
        }
        lock (one)
        {
            Fill(new(0, 0, 1920, 1080), 90, 110, 80);
            if (Street is not null)
            {
                // The map under the street's name: a dark edge, an N at the top and an arrow that points up.
                double cx = 20 + 105 * K, cy = 850 + 122 * K;
                Fill(new(cx - 105 * K, cy - 105 * K, 210 * K, 210 * K), 20, 20, 20);
                Fill(new(cx - 99 * K, cy - 99 * K, 198 * K, 198 * K), 90, 90, 90);
                Fill(new(cx - 2, cy - 104 * K, 4, 3), 255, 255, 255);
                for (int i = 0; i < 9; i++) Fill(new(Math.Round(cx) - i / 3, Math.Round(cy) - 5 + i, i / 3 * 2 + 1, 1), 255, 255, 255);
            }
            if (Tablet)
            {
                Fill(new(MidX - 800, MidY - 3.4 * U, 1600, 6 * U), 30, 40, 70);
                for (int i = -9; i <= 9; i++) { Fill(new(X.X + i - 2, X.Y + i, 4, 1), 220, 40, 50); Fill(new(X.X + i - 2, X.Y - i, 4, 1), 220, 40, 50); }
                if (Login) Fill(new(Submit.X - 60, Submit.Y - 12, 120, 24), 240, 200, 60);
                if (PageShows)
                {
                    var ago = DateTime.UtcNow - pageAt;
                    if (!NoBack) Fill(BackAt, 240, 200, 60);
                    Fill(new(670, HeadY, 170, 90), 130, 171, 193);
                    if (ago > TimeSpan.FromSeconds(0.3))     // the car loads, then turns around
                    {
                        double long_ = 80 + 40 * Math.Sin(ago.TotalSeconds * 3);
                        Fill(new(755 - long_ / 2, HeadY + 30, long_, 34), 30, 60, 160);
                    }
                    Fill(new(858, HeadY + 126, 51, 49), 200, 200, 200);
                    if (ago > TimeSpan.FromSeconds(0.4)) Fill(new(874, HeadY + 132, 20, 43), 60, 40, 30);
                }
                if (ListShows)
                {
                    foreach (var (car, y) in Rows)           // so the picture changes when the rows do
                        for (int i = 0; i < 12; i++) Fill(new(MidX + 150 + i * 4, y - 4, 3, 8), 200, 200, (Car.Key(car.Plate)[i % Car.Key(car.Plate).Length] * 37 + i) % 200 + 50);
                    if (Cars.Count > 8)
                    {
                        double tall = 2.138 * U, n = Cars.Count;
                        Fill(new(MidX + 2.15 * U, MidY + 0.2 * U + tall * Top / n, 5, tall * 8 / n), 150, 130, 60);
                    }
                }
            }
            if (RadioShows) Fill(new(PanicAt.X - 33, PanicAt.Y - 6, 66, 12), 255, 120, 20);
            if (Red is not null)
            {
                Fill(new(900, 500, 120, 50), 20, 20, 20);
                for (int i = 0; i < 60; i += 4) Fill(new(930 + i, 515, 2, 14), 235, 20, 20);
            }
        }
        return new(w, h, bytes, (int)a.X, (int)a.Y);
    }

    public List<ScreenText> Read(Picture p, Zoom zoom)
    {
        var all = new List<(string, double X, double Y, double W, double H)>();
        lock (one)
        {
            if (Street is not null) all.Add((Street, 60, 850, 80, 14));
            if (Red is not null) all.Add((Red, 960, 522, 60, 14));
            if (ListShows)
            {
                all.Add(("Car BOLOs", MidX, MidY, U, 13));
                foreach (var (car, y) in Rows) { all.Add((car.Vehicle, MidX - 0.4 * U, y, 110, 9)); all.Add((car.Plate, MidX + 1.7 * U, y, 40, 9)); }
            }
            else if (PageShows)
            {
                all.Add(("Vehicle Information", HeadX, HeadY, 100, 13));
                string[] rows = [page!.Vehicle, page.Plate, Colors.GetValueOrDefault(page.Plate, "Blue"), "sometester_1"];
                foreach (var (i, s) in rows.Index()) all.Add((s, HeadX + 9, HeadY + 23.2 + 23.1 * i, 60, 9));
                all.Add(("Owner Information", HeadX, HeadY + 110, 100, 13));
                all.Add(("sometester_1", HeadX + 10, HeadY + 168.6, 60, 9));
                all.Add(("Some Tester", HeadX, HeadY + 189, 60, 9));
            }
            else if (Tablet && Login) { all.Add(("Database Login", 960, 400, 200, 20)); all.Add(("SUBMIT", Submit.X, Submit.Y, 60, 14)); }
            else if (Tablet) all.Add(("Dashboard", 960, 200, 100, 14));
            if (OnRoad is not null && !Tablet) all.Add((OnRoad, 900, 600, 45, 14));
        }
        return all.Where(t => p.Bounds.Moved(p.X, p.Y) is var b && t.X > b.X && t.X < b.MaxX && t.Y > b.Y && t.Y < b.MaxY)
            .Select(t => new ScreenText(t.Item1, new(t.X - t.W / 2 - p.X, t.Y - t.H / 2 - p.Y, t.W, t.H), Reading.Unsure)).ToList();
    }

    private void Do(double seconds, Action act)
    {
        lock (one) work = work.ContinueWith(async _ => { await Task.Delay(TimeSpan.FromSeconds(seconds)); lock (one) act(); }, TaskScheduler.Default).Unwrap();
    }
    private static bool Near(Spot a, Spot b) => Math.Abs(a.X - b.X) < 10 && Math.Abs(a.Y - b.Y) < 6;

    private void Clicked(Spot at)
    {
        if (Tablet && Near(at, X)) { Did.Enqueue("X"); Tablet = false; page = null; }
        else if (Tablet && Near(at, Home)) { Did.Enqueue("home"); WrongPage = false; page = null; opened = DateTime.UtcNow; }
        else if (Tablet && Login && Near(at, Submit)) { Did.Enqueue("submit"); Login = false; opened = DateTime.UtcNow; }
        else if (PageShows && !NoBack && Math.Abs(at.X - BackAt.MidX) < BackAt.W / 2 && Math.Abs(at.Y - BackAt.MidY) < BackAt.H / 2) { Did.Enqueue("back"); page = null; opened = DateTime.UtcNow.AddSeconds(-0.1); }
        else if (ListShows && Rows.FirstOrDefault(r => Math.Abs(at.Y - r.Y) < 8 && Math.Abs(at.X - MidX + 0.4 * U) < 55).Car is { } car)
        {
            Did.Enqueue(car.Plate);
            if (TakenOff.Contains(car.Plate)) Cars.Remove(car); else if (!NoPages) { page = car; pageAt = DateTime.UtcNow; }
        }
        else if (RadioShows && Near(at, PanicAt)) { Did.Enqueue("panic"); Panics++; Radio = false; }
        else Did.Enqueue($"MISSED {at}");
    }

    /// You click a car on the list yourself.
    public void OpenPage(Car? car) { lock (one) { page = car; pageAt = opened = DateTime.UtcNow; } }

    public void Press(GameKey key) => Do(0.03, () =>
    {
        Did.Enqueue(key.ToString());
        if (key == GameKey.Zero && !Tablet) { Tablet = true; Top = 0; page = null; opened = DateTime.UtcNow; }
        if (key == GameKey.Y) { Radio = !Radio; radioUp = DateTime.UtcNow; }
    });
    public void Click(Spot at) => Do(0.2, () => Clicked(at));
    public void QuickClick(Spot at, bool ready = false) => Do(0.06, () => { Mouse = at; Clicked(at); });
    public void Scroll(Spot at, int lines) => Do(0.1 + Math.Abs(lines) * 0.03, () => { if (ListShows) Top = Math.Clamp(Top - lines, 0, Math.Max(0, Cars.Count - 8)); });
    public void MoveMouse(Spot at) => Do(0, () => Mouse = at);
    public Task Finished() { lock (one) return work; }
}

/// Runs a test the way a window does: one thing at a time, on one thread.
static class OneThread
{
    private sealed class Line : SynchronizationContext
    {
        public readonly BlockingCollection<(SendOrPostCallback, object?)> Jobs = [];
        public override void Post(SendOrPostCallback d, object? state) => Jobs.Add((d, state));
    }

    public static Task Run(Func<Task> test)
    {
        var done = new TaskCompletionSource();
        new Thread(() =>
        {
            var line = new Line();
            SynchronizationContext.SetSynchronizationContext(line);
            var task = test();
            while (!task.IsCompleted) if (line.Jobs.TryTake(out var job, 50)) job.Item1(job.Item2);
            if (task.Exception is { } e) done.SetException(e.InnerExceptions); else done.SetResult();
        }) { IsBackground = true }.Start();
        return done.Task;
    }
}
