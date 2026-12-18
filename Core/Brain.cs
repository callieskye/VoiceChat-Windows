namespace VoiceChat;

public enum Mood { Hearing, Done, Problem }

/// What the brain needs from Windows. The tests use a pretend one.
public interface IHost
{
    void Show(string title, string text, Mood mood, double seconds);
    void Rest(string title, string text);                    // stays until EndRest
    void EndRest();
    void Hide();
    void Say(string text);
    void Type(string message);
    string? SavePicture(Picture picture, string name);       // where it was saved
    Task<string?> SaveAvatar(RecordPage page, string name);  // the suspect's picture from Roblox
    bool AppInFront { get; }                                 // our own window has the keyboard, not the game
    void Changed();                                          // the status, the plates or the stop changed
}

/// Decides what happens with everything you say. Used from one thread only.
public sealed partial class Brain(Settings settings, IHost host, IGame? game = null, Action<string>? log = null)
{
    public string Status { get; private set; } = "Press Start, then click into your game.";
    public string Heard { get; private set; } = "";
    public string Sent { get; private set; } = "";
    public TrafficStop? Stop { get; private set; }
    public bool WaitingForCommand { get; private set; }

    /// "dispatch" always works, whatever is in the box.
    public List<string> CommandWords => ["dispatch", .. Phrase.ParseTriggers(settings.Triggers)];

    /// What the popup shows, top first: plates not called out yet.
    public List<Car> Shown => settings.Cars.Where(settings.Waiting.Contains).Reverse().ToList();
    /// Everything in "BOLO 1, 2, 3" order: the popup from the top, then the rest.
    public List<Car> Numbered => [.. Shown, .. settings.Cars.Where(c => !settings.Waiting.Contains(c)).Reverse()];

    public void Started()
    {
        Status = "Listening. Click into your game and talk.";
        On = true;
        host.Show("LISTENING", "Say “dispatch”, then your command.", Mood.Done, 4);
        host.Changed();
    }

    public void Stopped(string why = "Stopped.")
    {
        On = false;
        cancel = true;
        EndWait();
        host.Hide();
        Status = why;
        host.Changed();
    }

    /// The words so far, while you're still talking.
    public void Hearing(string text)
    {
        Heard = text;
        if (Commands.IsWake(text)) WaitForCommand();
        else if (WaitingForCommand || Commands.IsForApp(text, CommandWords) || (Stop is not null && Stops.Command(text) is not null))
            host.Show("HEARING YOU", text, Mood.Hearing, 4);
        host.Changed();
    }

    /// One finished phrase.
    public void Handle(string phrase)
    {
        Heard = phrase;
        Do(phrase);
        host.Changed();
    }

    private void Do(string phrase)
    {
        if (updating && Commands.IsStopUpdate(phrase)) { cancel = true; return; }
        bool wasWaiting = WaitingForCommand;
        var numbered = Numbered;
        var (act, waiting) = Commands.Hear(phrase, wasWaiting, s =>
            Stop is not null && Stops.Command(s) is { } said
                ? new Act.DuringStop(said)
                : Commands.Interpret(s, CommandWords, settings.RadioTag, settings.PoliceTalk, numbered.AsEnumerable().Reverse().Select(Described).ToList(),
                                     Commands.ParsePhrases(settings.Phrases), numbered.FirstOrDefault(settings.Waiting.Contains) is { } next ? Described(next) : null));
        if (!waiting) EndWait();
        switch (act)
        {
            case Act.GoAhead:
            case Act.Ignore when waiting:
                WaitForCommand();
                break;
            case Act.NotACommand no when waiting:
                WaitForCommand(no.Said);
                break;
            case Act.StopWaiting:
                Tell("CANCELLED", "Say “dispatch” when you need me.", Mood.Done, 2);
                break;
            case Act.Ignore:
                Status = "Heard you, but it didn't start with a command word.";
                host.Hide();
                break;
            case Act.NotACommand no:
                Tell("NOT TYPED", no.Said, Mood.Problem, 2, "Not on your command list, so it wasn't typed: " + no.Said);
                break;
            case Act.Problem problem:
                if (waiting) WaitForCommand();
                Tell("TRY AGAIN", problem.Message, Mood.Problem, 3);
                if (settings.TalkBack && !Commands.IsSavingPlate(phrase)) host.Say(problem.Message);
                break;
            case Act.SavePlate save:
                SavePlate(save.Plate);
                break;
            case Act.ReadPlates:
                var recent = Car.UniquePlates(numbered).Take(10).ToList();
                Tell("SAVED PLATES", string.Join("   ", recent), Mood.Done, 8);
                if (settings.TalkBack) host.Say("Saved plates. " + string.Join(". ", recent.Select(Car.Spelled)));
                break;
            case Act.ClearPlates:
                ClearPlates();
                Tell("LIST CLEARED", "All saved plates are gone.", Mood.Done, 3);
                break;
            case Act.ScanScreen:
                if (CanSee()) askedToScan = true;
                break;
            case Act.UpdateBolos update:
                if (CanSee()) Go(UpdateBolos(update.All));
                break;
            case Act.DuringStop said:
                if (InGame(phrase)) Go(During(said.Command));
                break;
            case Act.TypeHere here:
                if (!InGame(here.Message, wasWaiting)) break;
                Go(StartStop(here.Message, null, here.Heading));
                break;
            case Act.Type type:
                if (!InGame(type.Message, wasWaiting)) break;
                if (Stops.PlaceIn(type.Message) is { } at) Go(StartStop(type.Message, at, null));
                else Send(type.Message);
                break;
        }
    }

    private void Tell(string title, string text, Mood mood, double seconds, string? status = null)
    {
        Status = status ?? text;
        host.Show(title, text, mood, seconds);
    }

    private void WaitForCommand(string? notOne = null)
    {
        WaitingForCommand = true;
        Status = "Waiting for your command. Say “never mind” to cancel.";
        host.Rest("GO AHEAD", notOne is null ? "Say your command." : $"“{notOne}” isn't a command. Try again, or say “never mind”.");
    }

    private void EndWait()
    {
        WaitingForCommand = false;
        host.EndRest();
    }

    private bool InGame(string message, bool wasWaiting = false)
    {
        if (!host.AppInFront) return true;
        if (wasWaiting) WaitForCommand();
        Tell("CLICK INTO YOUR GAME FIRST", message, Mood.Problem, 3);
        return false;
    }

    // Plates

    private void SavePlate(string plate)
    {
        var same = settings.Cars.Where(c => Car.Key(c.Plate) == plate).ToList();
        if (same.Count == 0) same.Add(new Car(plate));
        settings.Cars = [.. settings.Cars.Except(same), .. same];
        settings.Waiting = [.. settings.Waiting.Except(same), .. same];
        foreach (var old in dismissed.Keys.Where(c => Car.Key(c.Plate) == plate).ToList()) dismissed.Remove(old);
        Tell("PLATE SAVED", plate, Mood.Done, 4, $"Saved plate {plate}.");
    }

    public void Delete(Car car)
    {
        dismissed[car] = DateTime.UtcNow;
        sync.Drop(car.Id);
        settings.Details.Remove(car.Id);
        settings.Cars.Remove(car);
        settings.Waiting.Remove(car);
        host.Changed();
    }

    public void ClearPlates()
    {
        foreach (var car in settings.Cars) dismissed[car] = DateTime.UtcNow;
        sync = new();
        settings.Details = [];
        settings.FromGame = [];
        settings.Confirmed = [];
        settings.Cars = [];
        settings.Waiting = [];
        host.Changed();
    }

    // Typing

    private void Send(string message)
    {
        Sent = message;
        Tell("SENT", message, Mood.Done, 3, "Listening.");
        host.Type(message);
        if (settings.TalkBack) host.Say(ReadBack(message));
        // Called out now, so it leaves the popup. Cars can share a plate: the name says which one.
        var words = message.Split([' ', ',', '.', ';'], StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var called = settings.Waiting.Where(c => words.Contains(c.Plate)).ToList();
        var exact = called.Where(c => c.Vehicle.Length > 0 && message.Contains(c.Vehicle, StringComparison.Ordinal)).ToList();
        settings.Waiting = settings.Waiting.Except(exact.Count == 0 ? called : exact).ToList();
    }

    /// What to say after sending: no [R] tag, and plates spelled out.
    private string ReadBack(string message)
    {
        var tag = Commands.Tag(settings.RadioTag);
        if (tag.Length > 0 && message.StartsWith(tag, StringComparison.Ordinal)) message = message[tag.Length..];
        foreach (var plate in Car.UniquePlates(settings.Cars).OrderByDescending(p => p.Length)) message = message.Replace(plate, Car.Spelled(plate));
        return "Sent. " + message.Replace("/", "");
    }
}
