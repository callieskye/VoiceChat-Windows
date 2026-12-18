namespace VoiceChat;

/// Traffic stops: the plate, the street, the side panel and what you say during one.
public sealed partial class Brain
{
    /// How long "traffic stop" looks for a plate before the message goes out without it.
    private static readonly double PlateWait = 8;

    private bool startingStop, hurryStop;
    private int looking;                                     // goes up when a new search for the plate starts, which ends the old one
    private (Place Place, DateTime Time)? lastPlace;

    private void Remember(Place place)
    {
        if (place.Street is not null) lastPlace = (MiniMap.Best(place, lastPlace, DateTime.UtcNow), DateTime.UtcNow);
    }

    /// Reads the map. If it's hidden, uses where you were a moment ago, or tries for 2 more seconds.
    private async Task<Place> WhereYouAre()
    {
        if (eyes is null || !Seeing) return new();
        for (int turn = 0; turn < 5; turn++)
        {
            if (turn > 0) await Pause(0.4);
            var now = await eyes.Where();
            var best = MiniMap.Best(now, lastPlace, DateTime.UtcNow);
            Remember(now);
            if (best.Street is not null) return best;
        }
        return new();
    }

    /// Scans for the plate first, so the one message has the street and the plate. If no plate can be read in time, it goes out without one.
    private async Task StartStop(string command, string? said, string? heading)
    {
        var place = new Place(Heading: heading);
        var stop = BeginStop(said ?? place.Words ?? "");
        if (!Seeing) { Send(said is null ? place.AddedTo(command) : command); return; }
        host.Show("SCANNING THE PLATE", "Keep the car in view.", Mood.Hearing, PlateWait);
        startingStop = true;
        hurryStop = false;
        Go(WatchCar(stop));
        var street = said is null ? WhereYouAre() : Task.FromResult(new Place());        // at the same time
        await Until(PlateWait, () => Stop != stop || stop.Plate is not null || hurryStop);
        var read = await street;
        if (Stop != stop) return;                            // cleared, or a new stop began
        startingStop = false;
        if (said is null)
        {
            place = heading is null ? read : read with { Heading = heading };
            stop.Place = place.Words ?? "";
            if (read.Street is null) Go(FindPlace(stop)); else Note("Location: " + stop.Place);
        }
        if (game?.InFront != true) { Tell("NOT TYPED", "You left the game. Go back and say “traffic stop” again.", Mood.Problem, 4); host.Changed(); return; }
        Send(Stops.WithPlate(said is null ? place.AddedTo(command) : command, stop.Plate));
        host.Changed();
    }

    private TrafficStop BeginStop(string place)
    {
        var stop = Stop = new TrafficStop(place);
        Note("Stop started" + (place.Length == 0 ? "" : ", " + place));
        return stop;
    }

    public void EndStop()
    {
        Stop = null;
        startingStop = false;
        host.Changed();
    }

    private void Note(string text)
    {
        Stop?.Log.Add((DateTime.Now, text));
        host.Changed();
    }

    /// The map was hidden: fill the street in on the panel once it shows.
    private async Task FindPlace(TrafficStop stop)
    {
        for (int i = 0; i < 20 && Stop == stop; i++)
        {
            await Pause(1);
            if (await WhereYouAre() is not { Street: not null } place || Stop != stop) continue;
            stop.Place = place.Words!;
            Note("Location: " + stop.Place);
            return;
        }
    }

    /// Looks for the plate for about a minute, or until it has it.
    private async Task WatchCar(TrafficStop stop)
    {
        int mine = ++looking;
        var votes = new PlateVotes();
        for (int turn = 0; turn < 90 && eyes is not null && looking == mine && Stop == stop && stop.Plate is null; turn++)
        {
            if (Seeing && await eyes.Plates(settings.Cars, turn) is { } seen) votes.Add(seen);
            if (!On || looking != mine || Stop != stop || stop.Plate is not null) return;
            if (votes.Best(sure: true) is { } plate)
            {
                Found(plate);
                if (stop.Bolo == Bolo.Check && settings.AutoBolo) Go(CheckAfterwards(stop));
                return;
            }
            await Pause(startingStop ? 0.05 : 0.35);
        }
    }

    private async Task CheckAfterwards(TrafficStop stop)
    {
        await Until(5, () => !startingStop);                 // the message goes first
        await game!.Finished();
        await CheckBolo(stop, asked: false);
    }

    /// "Run plate" looks again, so it's the car in front of you now.
    private async Task ScanPlate(TrafficStop stop)
    {
        looking++;
        var votes = new PlateVotes();
        for (int turn = 0; turn < 7 && votes.Best(sure: true) is null && Stop == stop; turn++)
        {
            if (await eyes!.Plates(settings.Cars, turn) is not { } seen) break;
            votes.Add(seen);
        }
        if (Stop != stop) return;
        if ((votes.Best(sure: true) ?? (stop.Plate is null ? votes.Best(sure: false) : null)) is { } plate) Found(plate);
        else if (stop.Plate is null) Go(WatchCar(stop));
    }

    private void Found(string plate)
    {
        if (Stop is not { } stop || (stop.Plate is { } old && Car.Key(old) == Car.Key(plate))) return;
        var known = Numbered.FirstOrDefault(c => Car.Key(c.Plate) == Car.Key(plate));
        stop.Plate = known?.Plate ?? plate;
        stop.Car = known?.Vehicle is { Length: > 0 } ? Described(known).Vehicle : null;                 // a different plate is a different car
        stop.CarSure = stop.Car is not null;
        stop.Bolo = known is null ? Bolo.None : Bolo.Check;
        notThere = 0;
        Note($"Plate {stop.Plate}" + (known is null ? "" : " is on your saved list"));
    }

    private async Task During(StopCommand said)
    {
        if (Stop is not { } stop) return;
        if (startingStop && said.Kind != StopKind.Clear)     // "traffic stop" is still looking for the plate: send that first
        {
            if (said is { Kind: StopKind.RunPlate, Plate: { } early }) { Found(early); stop.PlateFixed = true; }
            hurryStop = true;
            await Until(4, () => !startingStop);
            if (Stop != stop) return;
        }
        var here = new Place();
        switch (said.Kind)
        {
            case StopKind.RunPlate:
                if (said.Plate is { } plate) { Found(plate); stop.PlateFixed = true; }
                else if (Seeing && !stop.PlateFixed)
                {
                    host.Show("LOOKING FOR THE PLATE", "Keep the car in view.", Mood.Hearing, 3);
                    await ScanPlate(stop);
                    if (Stop != stop) return;
                }
                if (stop.Plate is null) { Tell("NO PLATE FOUND", "Get closer, or say “run plate” and read it out.", Mood.Problem, 4); return; }
                if (!Seeing) { Tell("PLATE ADDED", stop.Plate, Mood.Done, 3, $"Plate {stop.Plate} is on this stop. Check it on the MDT."); return; }
                await CheckBolo(stop, asked: true);
                break;
            case StopKind.CheckBolo:
                if (stop.Plate is null) Tell("NO PLATE YET", "Say “run plate” first.", Mood.Problem, 3);
                else if (CanSee()) await CheckBolo(stop, asked: true);
                return;
            case StopKind.MoreUnits or StopKind.Fleeing:
                if (said.Kind == StopKind.Fleeing) stop.Fleeing = true;
                if (Seeing) here = await WhereYouAre();
                break;
            case StopKind.CodeFour or StopKind.Custody: stop.Fleeing = false; break;
        }
        if (Stop != stop || Stops.Message(said, stop, here, settings.RadioTag) is not { } message) return;
        Send(message);
        Note(message[Commands.Tag(settings.RadioTag).Length..]);
        if (said.Kind == StopKind.Clear) EndStop();
    }
}
