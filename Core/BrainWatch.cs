namespace VoiceChat;

/// Watches the game, keeps the saved plates the same as its BOLO list, and hits PANIC when you die.
/// Everything runs on the window's thread; only reading pictures happens beside it.
public sealed partial class Brain
{
    private readonly Eyes? eyes = game is null ? null : new(game, log ?? (_ => { }));
    private PlateSync sync = new(settings.Cars, settings.FromGame);
    private readonly Dictionary<Car, DateTime> dismissed = [];               // cars you deleted while the game still lists them
    private readonly Dictionary<string, DateTime> calledGone = [];           // cars that were called out, then left the list
    private bool askedToScan, updating, checking, scrolling, cancel;
    private (List<Car> Cars, bool Whole, ScrollBar? Bar, DateTime At)? listLook;
    private DateTime? shortSince, listClosed;
    private readonly HashSet<Car> seenInUpdate = [];
    private int notThere;

    private bool deathHandled, radioOut;
    private DateTime deathSeen, radioAt, readFirst;

    public bool On { get; private set; }
    public IGame? Playing => game;
    private bool Seeing => On && eyes is not null && settings.ReadScreen && game!.InFront;

    private void Log(string text) => log?.Invoke(text);
    private static Task Pause(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));

    private static async Task<bool> Until(double seconds, Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done()) { if (DateTime.UtcNow > end) return false; await Pause(0.015); }
        return true;
    }

    /// Runs beside everything else. A problem in one job never stops the app.
    private async void Go(Task job)
    {
        try { await job; }
        catch (Exception e) { Log("ERROR " + e); }
        host.Changed();
    }

    private bool CanSee()
    {
        if (Seeing) return true;
        if (eyes is null || !settings.ReadScreen) Tell("CAN'T SEE THE GAME", "Turn on “Read the game's screen” in VoiceChat.", Mood.Problem, 4);
        else Tell("CLICK INTO YOUR GAME FIRST", "Then say it again.", Mood.Problem, 3);
        return false;
    }

    /// Starts watching, for as long as the app is open.
    public void Watch()
    {
        if (eyes is null) return;
        Go(Loop(LookOnce));
        Go(Loop(WatchForDeath));
        Go(Loop(async () =>                                  // remember the street while you drive
        {
            if (Seeing && !checking) Remember(await eyes.Where(quiet: true));
            return 4;
        }));
    }

    /// `look` says how long to wait before the next one.
    private async Task Loop(Func<Task<double>> look)
    {
        while (true)
        {
            double wait = 1;
            try { wait = await look(); }
            catch (Exception e) { Log("ERROR " + e); }
            await Pause(wait);
        }
    }

    // The BOLO list

    private async Task<double> LookOnce()
    {
        if (!Seeing) { askedToScan = false; return 0.3; }
        bool asked = askedToScan;
        askedToScan = false;
        var panel = await eyes!.List(thorough: asked || checking);
        if (!Seeing) return 0.3;                             // you pressed Stop or left the game in the meantime
        Update(panel, asked);
        return panel is not null ? (checking ? 0.01 : 0.1) : checking ? 0.02 : 0.2;
    }

    /// Never talks: the popups show what changed.
    private void Update(BoloPanel? found, bool asked)
    {
        var now = DateTime.UtcNow;
        if (found is null)                                   // the list isn't open: leave everything alone
        {
            // Closing the game's list and opening it again starts fresh, deleted plates included.
            shortSince = null;
            listClosed ??= now;
            if (now - listClosed > TimeSpan.FromSeconds(1)) dismissed.Clear();
            if (asked) Tell("NO BOLO LIST", "Open Car BOLOs in the game, then try again.", Mood.Problem, 4);
            return;
        }
        Compare(found);
        listClosed = null;
        if (asked) dismissed.Clear();
        // Once a deleted plate has really left the game's list for a while, it may come back as new.
        var ids = found.Rows.Select(r => new Car(r.Plate, r.Vehicle).Id).ToHashSet();
        foreach (var old in dismissed.Keys.ToList())
            if (ids.Contains(old.Id)) dismissed[old] = now;
            else if (now - dismissed[old] > TimeSpan.FromSeconds(5)) dismissed.Remove(old);

        sync.Cars = settings.Cars;
        var (added, removed) = sync.Update(found.Rows, dismissed.Keys, sure: asked, complete: found.Complete && AllShowing && !scrolling,
            bar: found.Bar, solid: found.Solid, top: found.FromTop, bottom: found.ToBottom);
        // The same car with its name read better isn't news: called out stays called out.
        var renamed = new Dictionary<Car, Car>();
        foreach (var car in added)
            if (removed.Find(r => PlateSync.Misread(r, car)) is { } old)
            {
                renamed[car] = old;
                if (calledGone.TryGetValue(old.Id, out var when)) calledGone[car.Id] = when;
            }
        added = added.Where(c => !renamed.ContainsKey(c)).ToList();
        KeepCalled(removed);
        // Back within 10 minutes and already called out: still called out.
        var news = added.Where(c => !(calledGone.TryGetValue(c.Id, out var when) && now - when < TimeSpan.FromMinutes(10)))
            .Concat(renamed.Where(r => settings.Waiting.Contains(r.Value)).Select(r => r.Key));
        var waiting = settings.Waiting.Except(removed).Concat(news).ToHashSet();
        bool changed = !settings.Cars.SequenceEqual(sync.Cars) || added.Count > 0 || removed.Count > 0;
        settings.Cars = sync.Cars;
        settings.Waiting = settings.Cars.Where(waiting.Contains).ToList();
        settings.FromGame = [.. sync.FromGame];
        if (added.Count > 0) Log("ADDED " + string.Join(", ", added.Select(c => $"{c.Plate} ({c.Vehicle})")));
        if (removed.Count > renamed.Count) Log("REMOVED " + string.Join(", ", removed.Except(renamed.Values).Select(c => c.Plate)));
        if (updating) { if (changed) host.Changed(); return; }
        if (added.Count > 0) host.Show("BOLO LIST UPDATED", string.Join("   ", added.AsEnumerable().Reverse().Select(c => c.Plate)), Mood.Done, 4);
        else if (asked) host.Show("BOLO LIST", "Already up to date.", Mood.Done, 3);
        if (changed) host.Changed();
    }

    private void KeepCalled(IEnumerable<Car> gone)
    {
        foreach (var car in gone) if (!settings.Waiting.Contains(car)) calledGone[car.Id] = DateTime.UtcNow;
    }

    /// After scrolling, the game fills the list in bit by bit. Only a list that stays short is really short.
    private bool AllShowing => shortSince is { } since && DateTime.UtcNow - since > TimeSpan.FromSeconds(0.6);

    /// Any time the list is showing, also when you open it yourself: is the stopped car on it?
    private void Compare(BoloPanel found)
    {
        shortSince = found.Rows.Count < 8 ? shortSince ?? DateTime.UtcNow : null;
        if (found.Rows.Count == 0 && !found.Complete) return;
        var cars = found.Rows.Select(r => new Car(r.Plate, r.Vehicle)).ToList();
        if (updating) seenInUpdate.UnionWith(cars);
        bool whole = found.Complete && cars.Count < 8;       // about 8 cars fit; with more, some are hidden below
        listLook = (cars, whole, found.Bar, DateTime.UtcNow);
        if (scrolling || Stop is not { Plate: { } plate } stop) return;
        if (BoloList.Verdict(plate, cars.Select(c => c.Plate), whole && AllShowing) is not { } verdict) return;
        if (verdict == Bolo.Wanted) { notThere = 0; Settle(Bolo.Wanted); }
        else if (++notThere >= 3 && stop.Bolo != Bolo.None) Settle(Bolo.Clear);
    }

    private void Settle(Bolo verdict)
    {
        if (Stop is not { Plate: not null } stop || stop.Bolo == verdict) return;
        stop.Bolo = verdict;
        Note(verdict == Bolo.Wanted ? "Checked the game's BOLO list: wanted" : "Checked the game's BOLO list: not wanted");
    }

    // The tablet

    private bool ListSince(DateTime time) => listLook?.At > time;

    /// Shows the game's list. `Opened` means the app opened the tablet, so it should close it too.
    private async Task<(bool Shown, bool Opened)> OpenList()
    {
        var start = DateTime.UtcNow;
        bool Showing() => ListSince(start);
        bool opened = false;
        // Is it open already? Before it's ever been seen there's no X to look for, so wait for the list instead.
        if (!eyes!.KnowsTablet && await Until(1.5, Showing)) return (true, false);
        if (await eyes.OpenTablet() is null)
        {
            if (cancel || !game!.InFront) return (false, false);
            eyes.SearchAfter = DateTime.UtcNow.AddSeconds(1.1);
            game.Press(GameKey.Zero);
            opened = true;
        }
        if (await Until(2.5, Showing)) return (true, opened);
        // Now and then the game asks you to log in first. It's filled in already, so it only needs SUBMIT.
        for (int i = 0; i < 2 && !cancel && await eyes.SubmitSpot() is { } submit; i++)
        {
            Log("TABLET: login page, clicking SUBMIT");
            game!.Click(submit);
            if (await Until(4, Showing)) return (true, opened);
        }
        if (!cancel && !await Until(1.5, Showing) && await eyes.OpenTablet() is { } tablet)
        {
            Log("TABLET: on another page, clicking home");
            game!.Click(tablet.Home);
            await Until(3, Showing);
        }
        return (Showing(), opened);
    }

    /// Only the X closes it.
    private async Task CloseTablet()
    {
        for (int i = 0; i < 3 && await eyes!.OpenTablet() is { } tablet; i++)
        {
            game!.Click(tablet.Close);
            var end = DateTime.UtcNow.AddSeconds(1.2);
            while (DateTime.UtcNow < end)
            {
                await Pause(0.1);
                if (await eyes.OpenTablet() is null) return;
            }
        }
    }

    /// Scrolls the list and waits until it has stopped. False when it didn't move.
    private async Task<bool> ScrollList(int lines)
    {
        if (cancel || !game!.InFront || eyes!.ListSpot is not { } spot) return false;
        scrolling = true;
        var before = listLook;
        game.Scroll(spot, lines);
        await game.Finished();
        var sent = DateTime.UtcNow.AddSeconds(0.12);
        await Until(1.5, () => ListSince(sent) && eyes.Steady >= 1);
        return listLook is { } now && before is { } old && (!now.Cars.SequenceEqual(old.Cars) || now.Bar != old.Bar);
    }

    /// Goes by the yellow bar beside the list.
    private async Task ScrollToTop()
    {
        for (int i = 0; i < 8 && listLook?.Bar?.AtTop == false; i++) if (!await ScrollList(10)) break;
    }

    /// Goes down a long list, a few cars at a time so none get missed. True once the bottom was seen.
    private async Task<bool> WalkDown(Func<bool> enough)
    {
        int lines = 3;
        for (int turn = 0; turn < 30 && !cancel && !enough(); turn++)
        {
            if (listLook?.Bar is not { } bar) return listLook is not null;                // everything fits
            if (bar.AtBottom) return true;
            if (!await ScrollList(-lines)) return listLook?.Bar?.AtBottom == true;
            if (listLook?.Bar is not { } now) continue;
            double moved = (now.Start - bar.Start) * 8 / Math.Max(0.05, now.End - now.Start);      // about 8 cars show at once: move 6
            if (moved > 0.2 && !now.AtBottom) lines = Math.Clamp((int)(lines * 6 / moved), 1, 12);
        }
        return listLook?.Bar?.AtBottom == true;
    }

    /// True once your hands have been off the keys and mouse for a moment.
    private async Task<bool> HandsOff(double wait, double still, Func<bool> over)
    {
        var since = DateTime.UtcNow;
        return await Until(wait, () =>
        {
            if (game!.HandsBusy || !game.InFront) since = DateTime.UtcNow;
            return DateTime.UtcNow - since > TimeSpan.FromSeconds(still) || over();
        });
    }

    /// "BOLO update": opens the tablet, goes through the whole list, and closes it again.
    private async Task UpdateBolos()
    {
        if (checking) { Tell("ALREADY ON IT", "Say “stop” to cancel.", Mood.Hearing, 2); return; }
        updating = checking = true;
        cancel = false;
        seenInUpdate.Clear();
        try
        {
            host.Show("BOLO UPDATE", "Hands off the mouse. Say “stop” to cancel.", Mood.Hearing, 8);
            if (!await HandsOff(6, 0.3, () => cancel)) { Tell("TRY AGAIN", "Let go of the keys and mouse first.", Mood.Problem, 4); return; }
            var mouse = game!.Mouse;
            var (shown, opened) = cancel ? (false, false) : await OpenList();
            bool end = false;
            if (shown)
            {
                await Until(1.2, () => eyes!.Steady >= 1);   // the tablet slides in: wait until it stops
                await Until(1, () => listLook?.Bar is not null || AllShowing);
                await ScrollToTop();
                end = await WalkDown(() => false) && !cancel && game.InFront;
                await Pause(0.3);
            }
            if (end)                                         // cars are only known to be gone after seeing all of the list
            {
                var old = settings.Cars.Where(c => sync.FromGame.Contains(c.Id) && !seenInUpdate.Any(s => s.Id == c.Id || PlateSync.Misread(s, c))).ToList();
                KeepCalled(old);
                foreach (var car in old) { sync.Drop(car.Id); settings.Cars.Remove(car); settings.Waiting.Remove(car); }
                settings.FromGame = [.. sync.FromGame];
                if (old.Count > 0) Log("REMOVED " + string.Join(", ", old.Select(c => c.Plate)));
            }
            if (opened && !cancel) { await CloseTablet(); if (mouse is { } was) game.MoveMouse(was); }
            Log($"BOLO UPDATE: {(end ? "finished" : cancel ? "cancelled" : shown ? "didn't reach the end" : "list never showed")}, {seenInUpdate.Count} cars");
            if (cancel) { if (On && !deathHandled) Tell("UPDATE STOPPED", "Say “BOLO update” to start again.", Mood.Done, 4); }
            else if (!shown) Tell("COULDN'T OPEN THE LIST", "Press 0 and open Car BOLOs, then try again.", Mood.Problem, 5);
            else if (!end) Tell("UPDATE DIDN'T FINISH", "Say “BOLO update” to try again.", Mood.Problem, 4);
            else Tell("BOLOS UPDATED", settings.FromGame.Count switch { 0 => "The list is empty.", 1 => "1 car on the list.", var n => $"{n} cars on the list." }, Mood.Done, 5);
        }
        finally { updating = checking = scrolling = false; }
    }

    /// Opens the tablet with 0, finds the car on the game's list, and closes it with the X.
    private async Task CheckBolo(TrafficStop stop, bool asked)
    {
        if (checking)                                        // one at a time; that one may have the answer already
        {
            await Until(20, () => !checking);
            if (!asked || checking || Stop != stop || stop.Bolo is Bolo.Wanted or Bolo.Clear) return;
        }
        if (stop.Plate is not { } plate) return;
        var before = stop.Bolo == Bolo.None ? Bolo.None : Bolo.Check;        // what it goes back to without an answer
        bool Over() => Stop != stop || stop.Plate != plate || cancel || !On;
        checking = true;
        cancel = false;                                      // PANIC sets it: then the mouse isn't ours anymore
        try
        {
            // Not while you're driving or walking: wait until your hands are still for a moment.
            bool calm = await HandsOff(asked ? 4 : 20, 0.8, Over);
            if (!calm || Over() || (!asked && stop.Bolo != Bolo.Check))
            {
                Log("BOLO CHECK: skipped, hands busy or game not in front");
                if (asked && !Over()) Tell("COULDN'T CHECK", "Let go of the keys and mouse, then say it again.", Mood.Problem, 4);
                return;
            }
            bool Settled() => stop.Bolo is Bolo.Wanted or Bolo.Clear || Over();
            notThere = 0;
            stop.Bolo = Bolo.Checking;
            host.Show("CHECKING THE BOLO LIST", plate, Mood.Hearing, 6);
            host.Changed();
            var mouse = game!.Mouse;
            var (shown, opened) = await OpenList();
            if (shown)
            {
                await Until(2, () => Settled() || (listLook?.Bar is not null && eyes!.Steady >= 1));
                if (!Settled() && listLook?.Bar is not null)
                {
                    // A long list: go down all of it.
                    await ScrollToTop();
                    var all = new List<string>();
                    Bolo? Now(bool end) { all.AddRange(listLook?.Cars.Select(c => c.Plate) ?? []); return BoloList.Verdict(plate, all, end); }
                    bool end = await WalkDown(() => Over() || Now(false) == Bolo.Wanted);
                    // Only a list seen down to the bottom can say the car isn't on it.
                    if (!Over() && Now(end) is { } verdict) Settle(verdict);
                }
            }
            Log($"BOLO CHECK: {(shown ? "list read" : "list never showed")}, {stop.Bolo}");
            if (opened && !cancel) { await CloseTablet(); if (mouse is { } was) game.MoveMouse(was); }      // if you opened it yourself, it stays open
            if (Over()) return;
            switch (stop.Bolo)
            {
                case Bolo.Wanted: Tell(before == Bolo.None ? "WANTED" : "STILL WANTED", plate, Mood.Done, 4); break;
                case Bolo.Clear: Tell(before == Bolo.None ? "NOT WANTED" : "NOT WANTED ANYMORE", plate, Mood.Done, 4); break;
                default: Tell("COULDN'T CHECK THE LIST", "Press 0 and open Car BOLOs.", Mood.Problem, 5); break;
            }
        }
        finally
        {
            checking = scrolling = false;
            if (stop.Bolo == Bolo.Checking) stop.Bolo = before;
            host.Changed();
        }
    }

    // PANIC

    /// "You Died!" showed up: PANIC goes out once. It can go out again after the message has been gone for a while.
    private async Task<double> WatchForDeath()
    {
        if (!settings.AutoPanic || !Seeing) return 0.3;
        // Knowing whether the radio is out saves a look when it counts.
        if (!deathHandled && DateTime.UtcNow - radioAt > TimeSpan.FromSeconds(0.3)) (radioOut, radioAt) = (await eyes!.PanicSpot(quick: true) is not null, DateTime.UtcNow);
        if (await eyes!.Death() is not { } look || !Seeing) return 0.3;
        if (!look.Maybe || look.Title is null)
        {
            if (deathHandled && DateTime.UtcNow - deathSeen > TimeSpan.FromSeconds(3)) { deathHandled = false; Log("PANIC: the message is gone, ready again"); }
            return deathHandled ? 0.3 : 0.02;
        }
        // Colours fooled it a moment ago: read the words before doing anything.
        if (!deathHandled && DateTime.UtcNow < readFirst && (!await eyes.SaysDied(look.Title) || !Seeing)) return 0.05;
        deathSeen = DateTime.UtcNow;
        if (deathHandled) return 0.5;
        deathHandled = true;
        if (!await Panic(look.Title)) { deathHandled = false; readFirst = DateTime.UtcNow.AddSeconds(30); }
        return 0.3;
    }

    /// Y opens the radio, then PANIC gets clicked. If the radio is out already, Y would put it away.
    /// The words in `title` are read while the radio opens; nothing is clicked before that. False if it wasn't the message after all.
    private async Task<bool> Panic(Picture title)
    {
        var start = DateTime.UtcNow;
        int Ms() => (int)(DateTime.UtcNow - start).TotalMilliseconds;
        static bool Near(Spot? a, Spot? b) => a is { } x && b is { } y && Math.Abs(x.X - y.X) < 3 && Math.Abs(x.Y - y.Y) < 3;
        var died = eyes!.SaysDied(title);
        var mouse = game!.Mouse;
        bool away = !radioOut && DateTime.UtcNow - radioAt < TimeSpan.FromSeconds(0.6);
        var spot = away ? null : await eyes.PanicSpot();
        int tries = 0;
        bool there = false;
        while (spot is null && tries < 2 && game.InFront)
        {
            tries++;
            game.Press(GameKey.Y);
            if (eyes.PanicKnown is { } known) { game.MoveMouse(known); there = true; }
            var pressed = DateTime.UtcNow;
            Spot? last = null;
            while (spot is null && DateTime.UtcNow - pressed < TimeSpan.FromSeconds(1))
            {
                // Where it was last time: that's it. Anywhere else: click once it has stopped moving.
                var now = await eyes.PanicSpot(quick: DateTime.UtcNow - pressed < TimeSpan.FromSeconds(0.3));
                if (now is not null && (Near(now, eyes.PanicKnown) || Near(now, last))) spot = now;
                last = now;
                await Pause(0.005);
            }
        }
        int seen = Ms();
        if (!await died)
        {
            if (tries > 0) game.Press(GameKey.Y);            // put the radio back
            if (mouse is { } m) game.MoveMouse(m);
            Log("PANIC: false alarm, the words weren't there");
            return false;
        }
        cancel = true;                                       // nothing else gets the mouse now
        if (!On) return true;
        if (spot is not { } button || !game.InFront)
        {
            Log($"PANIC: the radio never showed, Y pressed {tries} times, {Ms()}ms");
            Tell("COULDN'T HIT PANIC", "Press Y and click PANIC yourself.", Mood.Problem, 5);
            return true;
        }
        game.QuickClick(button, ready: there && Near(button, eyes.PanicKnown));
        Tell("PANIC", "You died. Calling for help.", Mood.Problem, 4);
        Log($"PANIC: {(tries == 0 ? "radio was out" : $"Y pressed {tries} times")}, button seen at {seen}ms, clicking at {Ms()}ms");
        await game.Finished();
        // The radio goes away by itself after a good click. Still orange: the click missed, so do it slower.
        await Pause(0.4);
        if (await eyes.PanicSpot() is { } again)
        {
            Log("PANIC: still orange, clicking again");
            game.Click(again);
        }
        else eyes.PanicKnown = button;
        if (mouse is { } was) game.MoveMouse(was);
        host.Changed();
        return true;
    }
}
