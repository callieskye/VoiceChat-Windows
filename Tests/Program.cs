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
Console.WriteLine(bad == 0 ? $"all good: {phrases} phrases, same answers as the Mac version" : $"{bad} wrong of {phrases}");
return bad == 0 ? 0 : 1;

sealed class Pretend : IHost
{
    public List<string> Typed { get; } = [];
    public bool Resting { get; private set; }
    public bool AppInFront { get; set; }
    public void Show(string title, string text, Mood mood, double seconds) { }
    public void Rest(string title, string text) => Resting = true;
    public void EndRest() => Resting = false;
    public void Hide() { }
    public void Say(string text) { }
    public void Type(string message) => Typed.Add(message);
    public void Changed() { }
}
