using VoiceChat;

int bad = 0;
void Check(bool ok, string name) { if (!ok) { bad++; Console.WriteLine("FAIL " + name); } }

// The Mac version's answers to thousands of phrases. The Windows version has to give the same ones.
static string Show(Act a) => a switch
{
    Act.Type t => "type:" + t.Message,
    Act.TypeHere t => $"here:{t.Message}:{t.Heading ?? "-"}",
    Act.SavePlate s => "save:" + s.Plate,
    Act.ReadPlates => "read", Act.ClearPlates => "clear", Act.ScanScreen => "scan",
    Act.UpdateBolos u => u.All ? "update all" : "update",
    Act.Problem p => "problem:" + p.Message,
    Act.DuringStop => "stop", Act.GoAhead => "go", Act.StopWaiting => "nevermind",
    Act.NotACommand n => "no:" + n.Said,
    _ => "-",
};
static string ShowStop(StopCommand? c) => c?.Kind switch
{
    null => "-", StopKind.RunPlate => "run:" + (c.Plate ?? "-"), StopKind.CheckBolo => "bolo", StopKind.CodeFour => "four",
    StopKind.MoreUnits => "units", StopKind.Fleeing => "flee", StopKind.Custody => "custody", _ => "clear",
};
Car[] few = [new("SHUSH", "Strugatti Ettore 2020"), new("KUD-395", "4-Wheeler"), new("ABC123"), new("RUNNER", "Red Kovac Heladera 2023"), new("KUD-395", "Falcon Stallion")];
Car[] many = [.. few, .. Enumerable.Range(0, 7).Select(i => new Car($"LNG-11{i}", $"Bullhorn Determinator SFP Fury Widebody {2010 + i}"))];
string[] triggers = ["dispatch", "me"], own = ["shots fired", "pizza time"];
(Car[] Cars, string[] Phrases, bool Police, Car? Next)[] setups = [([], [], true, null), (few, own, true, few[2]), (many, own, false, null)];
int phrases = 0;
foreach (var want in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "mac-answers.txt")))
{
    var line = want[..want.IndexOf('\t')];
    var got = new List<string> { line };
    foreach (var (cars, mine, police, next) in setups)
    {
        Act Do(string s) => Commands.Interpret(s, triggers, "[R]", police, cars, mine, next);
        got.Add(Show(Do(line)));
        foreach (var waiting in new[] { true, false }) { var (act, still) = Commands.Hear(line, waiting, Do); got.Add(Show(act) + (still ? "+" : "")); }
    }
    var said = Stops.Command(line);
    got.Add(ShowStop(said));
    got.Add(string.Concat(new[] { Commands.IsForApp(line, triggers), Commands.IsWake(line), Commands.IsSavingPlate(line) }.Select(b => b ? "1" : "0")));
    var stop = new TrafficStop("northbound on Rockport Rd") { Plate = "KUD-395", Car = "blue sedan", CarSure = line.Length % 2 == 0, Bolo = line.Length % 3 == 0 ? Bolo.Wanted : Bolo.Clear };
    got.Add((said is null ? null : Stops.Message(said, stop, new Place(line.Length % 5 == 0 ? null : "Freedom Ave"), "[R]")) ?? "-");
    got.Add(Stops.PlaceIn(line) ?? "-");
    phrases++;
    var answer = string.Join('\t', got);
    if (answer != want && bad++ < 12) Console.WriteLine($"DIFFERENT\n  mac {want}\n  win {answer}");
}

// The whole app, with a pretend Windows.
{
    var host = new Pretend();
    var saved = new Settings();
    var brain = new Brain(saved, host);
    string Say(string s) { host.Typed.Clear(); brain.Handle(s); return string.Join("|", host.Typed); }
    Check(Say("dispatch show me on duty") == "[R] Dispatch, show me 10-8", "types a command");
    Check(Say("dispatch") == "" && brain.WaitingForCommand && host.Resting, "waits after dispatch");
    Check(Say("i like turtles") == "" && brain.WaitingForCommand, "keeps waiting");
    Check(Say("copy that") == "[R] Dispatch, 10-4" && !brain.WaitingForCommand && !host.Resting, "then takes the command");
    Say("dispatch"); Check(Say("never mind") == "" && !brain.WaitingForCommand, "never mind");
    Say("save plate a b c one two three"); Say("save plate runner");
    Check(brain.Shown.Select(c => c.Plate).SequenceEqual(["RUNNER", "ABC123"]), "saved plates, newest first");
    Check(Say("bolo 2") == "[R] All units, BOLO: plate ABC123. Driver wanted." && brain.Shown.Count == 1 && brain.Numbered.Count == 2, "called out, off the popup");
    host.AppInFront = true; Check(Say("bolo 1") == "" && brain.Shown.Count == 1, "never types into its own window"); host.AppInFront = false;
    Check(Say("traffic stop northbound") == "[R] Traffic stop, northbound" && brain.Stop?.Place == "northbound", "traffic stop");
    Check(Say("run plate") == "" && Say("run plate x y z 7 8 9") == "" && brain.Stop?.Plate == "XYZ789", "plate read out");
    Check(Say("suspect fleeing") == "[R] All units, suspect fleeing, northbound, plate XYZ789" && brain.Stop!.Fleeing, "fleeing");
    Check(Say("code four") == "[R] Code 4 on my traffic stop, northbound" && !brain.Stop!.Fleeing, "code 4");
    Check(Say("clear") == "[R] Clear from traffic stop, show me 10-8" && brain.Stop is null && Say("clear") == "", "clear");
    Check(Say("traffic stop at the bank") == "[R] Traffic stop at the bank" && brain.Stop?.Place == "at the bank", "stop with a place");
    Check(Say("bolo update") == "" && Say("check bolo") == "", "not on Windows yet, so nothing typed");

    var file = Path.Combine(Path.GetTempPath(), "voicechat-test-" + Guid.NewGuid(), "settings.json");
    saved.Opener = ChatOpener.Slash; saved.Save(file); saved.Save(file);
    var back = Settings.Load(file);
    Check(back.Opener == ChatOpener.Slash && back.Cars.SequenceEqual(saved.Cars) && back.Waiting.SequenceEqual(saved.Waiting), "settings come back");
    File.WriteAllText(file, "{ broken"); Check(Settings.Load(file).RadioTag == "[R]", "a broken file starts fresh");
    File.WriteAllText(file, "{\"Cars\":null}"); Check(Settings.Load(file).Cars.Count == 0, "missing parts are fine");
    Directory.Delete(Path.GetDirectoryName(file)!, true);
}

// Reading the game, with a pretend one. All at the same time, because most of it is waiting.
{
    static Car Number(int i) => new($"{(char)('A' + i)}{(char)('Z' - i)}{(char)('A' + i * 7 % 26)}-{100 + i * 37}", $"{new[] { "Falcon Stallion", "Chevlon Corbeta", "Kovac Heladera", "Navara Horizon", "Strugatti Ettore" }[i % 5]} {2001 + i}");
    var results = new System.Collections.Concurrent.ConcurrentQueue<(bool Ok, string Name)>();
    Task Play(string name, PretendGame game, Func<Brain, Pretend, Settings, Action<bool, string>, Task> test, Settings? settings = null) => OneThread.Run(async () =>
    {
        var host = new Pretend();
        var log = new List<string>();
        var brain = new Brain(settings ??= new(), host, game, text => { lock (log) log.Add(text); });
        brain.Started();
        brain.Watch();
        await test(brain, host, settings, (ok, what) => results.Enqueue((ok, $"{name}: {what}" + (ok ? "" : $"\n   typed {string.Join(" | ", host.Typed)}\n   did {string.Join(" ", game.Did)}\n   shown {string.Join(" | ", host.Shown.TakeLast(6))}\n   log {string.Join("\n       ", log.TakeLast(8))}"))));
        if (log.Any(l => l.StartsWith("ERROR"))) results.Enqueue((false, name + ": " + log.First(l => l.StartsWith("ERROR"))));
    });
    static async Task<bool> Soon(Func<bool> done, double seconds = 30) { var end = DateTime.UtcNow.AddSeconds(seconds); while (!done()) { if (DateTime.UtcNow > end) return false; await Task.Delay(20); } return true; }
    var five = Enumerable.Range(0, 5).Select(Number).ToList();
    var twenty = Enumerable.Range(0, 20).Select(Number).ToList();

    await Task.WhenAll(
        Play("wanted car", new() { Cars = [.. five], OnRoad = five[3].Plate }, async (brain, host, saved, check) =>
        {
            brain.Handle("traffic stop");
            check(await Soon(() => host.Typed.Count == 1) && host.Typed[0] == $"[R] Traffic stop, northbound on Rockport Rd, plate {five[3].Plate}", "one message with the street and the plate");
            brain.Handle("run plate");
            check(await Soon(() => host.Typed.Count == 2) && host.Typed[1] == $"[R] Plate {five[3].Plate} is wanted", "looks it up and says so");
            check(brain.Stop?.Bolo == Bolo.Wanted && saved.Cars.Count == 5, "the list gets saved on the way");
            check(brain.Shown.Select(c => c.Plate).SequenceEqual(five.Where(c => c != five[3]).Select(c => c.Plate)), "in the game's order, the called one off the popup");
        }),
        Play("not wanted", new() { Cars = [.. twenty], OnRoad = "QQQ-555" }, async (brain, host, _, check) =>
        {
            brain.Handle("traffic stop southbound");
            check(await Soon(() => host.Typed.Count == 1) && host.Typed[0] == "[R] Traffic stop, southbound on Rockport Rd, plate QQQ-555", "the direction you say wins");
            brain.Handle("run plate");
            check(await Soon(() => brain.Stop?.Bolo == Bolo.Clear) && await Soon(() => host.Shown.Any(s => s.StartsWith("NOT WANTED"))) && host.Typed.Count == 1, "goes down the whole list, types nothing");
        }),
        Play("wanted, far down", new() { Cars = [.. twenty], OnRoad = twenty[17].Plate }, async (brain, host, _, check) =>
        {
            brain.Handle("traffic stop at the bank");
            check(await Soon(() => host.Typed.Count == 1) && host.Typed[0] == $"[R] Traffic stop at the bank, plate {twenty[17].Plate}", "a place you say is kept");
            brain.Handle("run plate");
            check(await Soon(() => host.Typed.Count == 2) && host.Typed[1].StartsWith($"[R] Plate {twenty[17].Plate} is wanted"), "found at the bottom of a long list");
        }),
        Play("update", new() { Cars = [.. twenty] }, async (brain, host, saved, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Shown.SequenceEqual(twenty), "every car, in the game's order");
            check(!game.Tablet && game.Did.SequenceEqual(["Zero", .. twenty.SelectMany(c => new[] { c.Plate, "back" }), "X"]), "opens every car once, in order, and closes the tablet");
            check(twenty.All(c => brain.Details(c) is { Color: "Blue", Car: not null, CarSpan: > 0, Suspect: not null }), "a colour, a car and a suspect for each one");
            game.Did.Clear();
            game.Cars.RemoveAt(11); game.Cars.RemoveAt(0);
            host.Shown.Clear();
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Shown.SequenceEqual(game.Cars) && host.Typed.Count == 0, "cars that left the game's list go away");
            check(game.Did.SequenceEqual(["Zero", "X"]), "cars it just saw aren't opened again");
        }),
        Play("login page", new() { Cars = [.. five], Login = true }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Shown.SequenceEqual(five) && ((PretendGame)brain.Playing!).Did.SequenceEqual(["Zero", "submit", .. five.SelectMany(c => new[] { c.Plate, "back" }), "X"]), "clicks SUBMIT, then carries on");
        }),
        Play("repainted", new() { Cars = [.. five] }, async (brain, host, saved, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            brain.Handle("bolo update");
            await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED")));
            game.Colors[five[2].Plate] = "Pink"; game.Did.Clear(); host.Shown.Clear();
            brain.Handle("bolo update all");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && game.Did.Count == 12 && brain.Details(five[2])?.Color == "Pink", "“all” opens every car and sees the new colour");
            brain.Handle("bolo 3");
            check(await Soon(() => host.Typed.Count == 1) && host.Typed[0] == $"[R] All units, BOLO: Pink {five[2].Vehicle}, plate {five[2].Plate}. Driver wanted.", "the colour goes in the message");
            foreach (var (id, d) in saved.Details.ToList()) saved.Details[id] = d with { Checked = DateTime.UtcNow.AddMinutes(-11) };
            game.Colors[five[4].Plate] = "Green"; game.Did.Clear(); host.Shown.Clear();
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Details(five[4])?.Color == "Green", "colours are checked again after 10 minutes");
        }),
        Play("pages that don't open", new() { Cars = [.. twenty], NoPages = true }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Shown.SequenceEqual(twenty) && !((PretendGame)brain.Playing!).Tablet, "still saves the whole list");
        }),
        Play("no Back button", new() { Cars = [.. five], NoBack = true }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            var did = ((PretendGame)brain.Playing!).Did;
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && did.Count(d => d == "home") == 5 && !did.Any(d => d.StartsWith("MISSED")), "uses the house button");
        }),
        Play("gone when clicked", new() { Cars = [.. five], TakenOff = [five[1].Plate] }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("BOLOS UPDATED"))) && brain.Shown.SequenceEqual(five.Where(c => c != five[1])), "taken off, and the rest goes on");
        }),
        Play("you open a car", new() { Cars = [.. five], Tablet = true }, async (brain, host, saved, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            await Soon(() => brain.Shown.Count == 5);
            game.OpenPage(five[3]);
            check(await Soon(() => brain.Details(five[3]) is { Color: "Blue", Car: not null, Sharp: true }) && host.Asked.SequenceEqual(["sometester_1"]), "colour, car and one lookup on Roblox");
            game.OpenPage(new("ZZZ-999", "Falcon Stallion 2099"));
            await Task.Delay(1500);
            check(saved.Details.Count == 1 && brain.Shown.Count == 5 && game.Did.IsEmpty, "cars that aren't wanted are left alone, and it never clicks");
            check(!System.Text.Json.JsonSerializer.Serialize(saved).Contains("tester", StringComparison.OrdinalIgnoreCase), "the owner's name isn't saved");
        }),
        Play("no Roblox lookups", new() { Cars = [.. five], Tablet = true }, async (brain, host, _, check) =>
        {
            await Soon(() => brain.Shown.Count == 5);
            ((PretendGame)brain.Playing!).OpenPage(five[0]);
            await Soon(() => brain.Details(five[0])?.Suspect is not null);
            check(host.Asked.Count == 0 && brain.Details(five[0]) is { Sharp: false, Suspect: not null }, "switched off: only the small picture off the screen");
        }, new() { Avatars = false }),
        Play("you open the list", new() { Cars = [.. five] }, async (brain, host, _, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            game.Tablet = true;
            check(await Soon(() => brain.Shown.SequenceEqual(five)), "saved by itself");
            brain.Delete(five[1]);
            await Task.Delay(1500);
            check(brain.Shown.Count == 4, "a deleted one stays away");
            game.Cars.RemoveAt(0);
            check(await Soon(() => brain.Shown.Count == 3) && game.Did.IsEmpty && game.Tablet, "one that left goes away, and it never clicks");
        }),
        Play("PANIC", new() { Cars = [.. five] }, async (brain, host, _, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            await Task.Delay(700);
            var start = DateTime.UtcNow;
            game.Red = "You Died!";
            check(await Soon(() => game.Panics == 1) && DateTime.UtcNow - start < TimeSpan.FromSeconds(3) && game.Did.SequenceEqual(["Y", "panic"]), $"Y, then PANIC ({(DateTime.UtcNow - start).TotalMilliseconds:0} ms)");
            await Task.Delay(1500);
            check(game.Panics == 1 && game.Did.Count == 2, "only once");
            game.Red = null;
            await Task.Delay(4500);
            game.Radio = true;
            await Task.Delay(700);
            game.Red = "You Died!";
            check(await Soon(() => game.Panics == 2) && game.Did.SequenceEqual(["Y", "panic", "panic"]), "again next time, and no Y when the radio is out already");
        }),
        Play("other red words", new(), async (brain, _, _, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            await Task.Delay(700);
            game.Red = "FIRE SALE";
            check(await Soon(() => game.Did.Count == 2), "looks") ;
            await Task.Delay(1500);
            check(game.Panics == 0 && !game.Radio && game.Did.SequenceEqual(["Y", "Y"]), "no PANIC, the radio is put back, and it isn't fooled twice");
        }),
        Play("PANIC during an update", new() { Cars = [.. twenty] }, async (brain, host, _, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            brain.Handle("bolo update");
            await Soon(() => brain.Shown.Count > 8);
            game.Red = "You Died!";
            check(await Soon(() => game.Panics == 1), "PANIC goes first");
            await Task.Delay(1500);
            check(!host.Shown.Any(s => s.StartsWith("BOLOS UPDATED")) && !game.Did.Any(d => d.StartsWith("MISSED")), "the update stops");
        }),
        Play("say stop", new() { Cars = [.. twenty] }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            await Soon(() => brain.Shown.Count > 8);
            brain.Handle("stop");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("UPDATE STOPPED")), 6) && brain.Shown.Count < 20, "stops");
        }),
        Play("Stop button", new() { Cars = [.. five] }, async (brain, host, _, check) =>
        {
            var game = (PretendGame)brain.Playing!;
            brain.Handle("traffic stop");
            await Task.Delay(300);
            brain.Stopped();
            game.OnRoad = "QQQ-555"; game.Red = "You Died!"; game.Tablet = true;
            await Task.Delay(2500);
            check(game.Did.IsEmpty && brain.Shown.Count == 0 && brain.Stop?.Plate is null, "nothing is read, pressed or clicked after it");
        }),
        Play("switched off", new() { Cars = [.. five], OnRoad = "QQQ-555", Red = "You Died!", Tablet = true }, async (brain, host, _, check) =>
        {
            brain.Handle("traffic stop");
            brain.Handle("bolo update");
            await Task.Delay(2500);
            check(host.Typed.SequenceEqual(["[R] Traffic stop"]) && ((PretendGame)brain.Playing!).Did.IsEmpty && brain.Shown.Count == 0, "never looks, presses or clicks");
        }, new() { ReadScreen = false }),
        Play("another window", new() { Cars = [.. five], Red = "You Died!", Tablet = true, Front = false }, async (brain, host, _, check) =>
        {
            brain.Handle("traffic stop");
            await Task.Delay(2000);
            check(host.Typed.Count == 1 && ((PretendGame)brain.Playing!).Did.IsEmpty && brain.Shown.Count == 0, "typing works, the rest waits for the game");
        }),
        Play("busy hands", new() { Cars = [.. five], Busy = true }, async (brain, host, _, check) =>
        {
            brain.Handle("bolo update");
            check(await Soon(() => host.Shown.Any(s => s.StartsWith("TRY AGAIN")), 12) && ((PretendGame)brain.Playing!).Did.IsEmpty, "never grabs the mouse while you drive");
        }));
    foreach (var (ok, name) in results) Check(ok, name);
    Console.WriteLine($"pretend game: {results.Count(r => r.Ok)} of {results.Count} checks good");

    Check(Reading.Join([("Falcon", new(0, 0, 50, 10)), ("Stallion", new(54, 0, 60, 10)), ("ABC", new(200, 0, 25, 10)), ("-", new(225.5, 4, 4, 3)), ("123", new(230, 0, 25, 10))]).Select(t => t.S).SequenceEqual(["Falcon Stallion", "ABC-123"]), "words become columns");
    var lean = new Picture(80, 40, new byte[80 * 40 * 4]).Zoomed(new(2, 1.3, 18), out var undo);
    var middle = undo(new(lean.W / 2.0, lean.H / 2.0));
    Check(Math.Abs(middle.X - 40) < 1 && Math.Abs(middle.Y - 20) < 1, "a turned picture keeps its middle");
}
Console.WriteLine(bad == 0 ? $"all good: {phrases} phrases, same answers as the Mac version" : $"{bad} wrong of {phrases}");
return bad == 0 ? 0 : 1;

sealed class Pretend : IHost
{
    public List<string> Typed { get; } = [];
    public bool Resting { get; private set; }
    public bool AppInFront { get; set; }
    public List<string> Asked { get; } = [];
    public string? SavePicture(Picture picture, string name) => name + ".png";
    public async Task<string?> SaveAvatar(RecordPage page, string name) { Asked.Add(page.Username ?? "?"); await Task.Delay(100); return name + ".png"; }
    public List<string> Shown { get; } = [];
    public void Show(string title, string text, Mood mood, double seconds) => Shown.Add(title + ": " + text);
    public void Rest(string title, string text) => Resting = true;
    public void EndRest() => Resting = false;
    public void Hide() { }
    public void Say(string text) { }
    public void Type(string message) => Typed.Add(message);
    public void Changed() { }
}
