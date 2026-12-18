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
    bool AppInFront { get; }                                 // our own window has the keyboard, not the game
    void Changed();                                          // the status, the plates or the stop changed
}

/// Decides what happens with everything you say. Used from one thread only.
public sealed class Brain(Settings settings, IHost host)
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
        host.Show("LISTENING", "Say “dispatch”, then your command.", Mood.Done, 4);
        host.Changed();
    }

    public void Stopped(string why = "Stopped.")
    {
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
        bool wasWaiting = WaitingForCommand;
        var numbered = Numbered;
        var (act, waiting) = Commands.Hear(phrase, wasWaiting, s =>
            Stop is not null && Stops.Command(s) is { } said
                ? new Act.DuringStop(said)
                : Commands.Interpret(s, CommandWords, settings.RadioTag, settings.PoliceTalk, numbered.AsEnumerable().Reverse().ToList(),
                                     Commands.ParsePhrases(settings.Phrases), numbered.FirstOrDefault(settings.Waiting.Contains)));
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
            case Act.ScanScreen or Act.UpdateBolos:
                Tell("NOT ON WINDOWS YET", "Reading the game's BOLO list is coming later.", Mood.Problem, 4);
                break;
            case Act.DuringStop said:
                if (InGame(phrase)) During(said.Command);
                break;
            case Act.TypeHere here:
                if (!InGame(here.Message, wasWaiting)) break;
                var place = new Place(Heading: here.Heading);
                BeginStop(place.Words ?? "");
                Send(place.AddedTo(here.Message));
                break;
            case Act.Type type:
                if (!InGame(type.Message, wasWaiting)) break;
                if (Stops.PlaceIn(type.Message) is { } at) BeginStop(at);
                Send(type.Message);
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
        Tell("PLATE SAVED", plate, Mood.Done, 4, $"Saved plate {plate}.");
    }

    public void Delete(Car car)
    {
        settings.Cars.Remove(car);
        settings.Waiting.Remove(car);
        host.Changed();
    }

    public void ClearPlates()
    {
        settings.Cars = [];
        settings.Waiting = [];
        host.Changed();
    }

    // Traffic stops

    private void BeginStop(string place)
    {
        Stop = new TrafficStop(place);
        Note("Stop started" + (place.Length == 0 ? "" : ", " + place));
    }

    public void EndStop()
    {
        Stop = null;
        host.Changed();
    }

    private void Note(string text) => Stop?.Log.Add((DateTime.Now, text));

    private void During(StopCommand said)
    {
        if (Stop is not { } stop) return;
        switch (said.Kind)
        {
            case StopKind.RunPlate when said.Plate is { } plate:
                var known = Numbered.FirstOrDefault(c => Car.Key(c.Plate) == Car.Key(plate));
                stop.Plate = known?.Plate ?? plate;
                stop.Car = known?.Vehicle is { Length: > 0 } name ? name : null;
                stop.CarSure = stop.Car is not null;
                stop.Bolo = known is null ? Bolo.None : Bolo.Check;
                Note($"Plate {stop.Plate}" + (known is null ? "" : " is on your saved list"));
                Tell("PLATE ADDED", stop.Plate, Mood.Done, 3, $"Plate {stop.Plate} is on this stop. Check it on the MDT.");
                return;
            case StopKind.RunPlate:
                Tell("READ THE PLATE OUT", "Like: run plate, A B C 1 2 3.", Mood.Problem, 4);
                return;
            case StopKind.CheckBolo:
                Tell("NOT ON WINDOWS YET", "Press 0 and check the list yourself.", Mood.Problem, 4);
                return;
            case StopKind.Fleeing: stop.Fleeing = true; break;
            case StopKind.CodeFour or StopKind.Custody: stop.Fleeing = false; break;
        }
        if (Stops.Message(said, stop, new Place(), settings.RadioTag) is not { } message) return;
        Send(message);
        Note(message[Commands.Tag(settings.RadioTag).Length..]);
        if (said.Kind == StopKind.Clear) Stop = null;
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
