namespace VoiceChat;

/// The wanted cars' own pages: their colour and pictures, and "BOLO update", which opens them.
public sealed partial class Brain
{
    /// The car page that's open in the game right now.
    private sealed class OpenPage(string key)
    {
        public readonly string Key = key;
        public readonly DateTime Since = DateTime.UtcNow;
        public bool Looked, SuspectDone;
        public string? CarId, Asked;                         // its name may be read a little differently on the list
    }
    private OpenPage? openPage;

    public CarDetails? Details(Car car) => settings.Details.GetValueOrDefault(car.Id);

    /// "Pink Kovac Heladera 2023" for lookout calls.
    private Car Described(Car car) => car.Vehicle.Length > 0 && Details(car) is { Color.Length: > 0 } d ? car with { Vehicle = $"{d.Color} {car.Vehicle}" } : car;

    /// Which saved car a page belongs to, allowing for a letter read wrong.
    private Car? SavedCar(Car page)
    {
        var same = settings.Cars.Where(c => Car.Key(c.Plate) == Car.Key(page.Plate)).ToList();
        if ((same.Find(c => c.Id == page.Id) ?? same.Find(c => PlateSync.Misread(c, page)) ?? same.Find(c => c.Vehicle.Length == 0)) is { } car) return car;
        // Its plate was read wrong off the list, like B-123 for ABC-123.
        var close = settings.Cars.Where(c => sync.FromGame.Contains(c.Id) && !sync.Confirmed.Contains(c.Id) && PlateSync.Misread(c, page)).ToList();
        return close.Count == 1 ? close[0] : null;
    }

    private void Swap(Car old, Car now)
    {
        settings.Cars = settings.Cars.ConvertAll(c => c == old ? now : c);
        settings.Waiting = settings.Waiting.ConvertAll(c => c == old ? now : c);
    }

    /// A car's page is open, by you or by the app. Keep its colour and pictures if it's one of the saved cars.
    private void Update(Record record)
    {
        var page = record.Page;
        var shown = new Car(page.Plate, page.Vehicle);
        if (openPage?.Key != shown.Id)
        {
            openPage = new(shown.Id);
            Log($"car page: {page.Plate} ({page.Color} {page.Vehicle}), saved car: {SavedCar(shown) is not null}, owner names read: {page.Guesses.Count}, agree: {page.Username is not null}");
            return;                                          // act on the second look, in case this one was mid-change
        }
        // Looking the car up during a stop: its record has the real name and colour.
        var full = $"{page.Color} {page.Vehicle}";
        if (Stop is { } stop && (stop.Plate is null ? !updating : Car.Key(stop.Plate) == Car.Key(page.Plate)) && stop.Car != full)
        {
            if (stop.Plate is null) Found(page.Plate);
            (stop.Car, stop.CarSure, stop.PlateFixed) = (full, true, true);
            Note($"Record: {page.Plate}, {full}");
        }
        if (SavedCar(shown) is not { } car) return;
        if (car.Vehicle.Length == 0)                         // saved by voice: now we know which car it is
        {
            var named = car with { Vehicle = page.Vehicle };
            Swap(car, named);
            car = named;
        }
        var real = Car.Key(page.Plate) == Car.Key(car.Plate) ? car : car with { Plate = page.Plate };
        sync.Cars = settings.Cars;
        sync.Confirm(car, real);
        settings.Confirmed = [.. sync.Confirmed];
        if (real != car)
        {
            Log($"CORRECTED {car.Plate} to {real.Plate} from its page");
            settings.Details.Remove(car.Id);
            settings.Waiting = settings.Waiting.ConvertAll(c => c == car ? real : c);
            settings.Cars = sync.Cars;
            settings.FromGame = [.. sync.FromGame];
            car = real;
        }
        var open = openPage;
        var now = DateTime.UtcNow;
        var before = Details(car);
        var next = (before ?? new(page.Vehicle, page.Color)) with { Vehicle = page.Vehicle, Color = page.Color, Checked = now };
        if (before is not null && before.Color != page.Color) next = next with { CarSpan = 0 };          // repainted: take a new picture
        // Give the pictures a moment to load before keeping them.
        if (now - open.Since >= TimeSpan.FromSeconds(updating ? 0.3 : 0.6))
        {
            // The car turns, so keep whichever view shows the most of it.
            if (record.Car is { } shot && shot.Width * 100L > next.CarSpan * 103L && host.SavePicture(shot.Image, Records.FileName(car) + " car") is { } saved)
                next = next with { Car = saved, CarSpan = shot.Width };
            if (!open.SuspectDone && record.Suspect is { } suspect && Records.HasSomeone(suspect))
            {
                open.SuspectDone = true;
                // The small picture is only a stand-in until the sharp one arrives.
                if (!next.Sharp) next = next with { Suspect = host.SavePicture(suspect, Records.FileName(car)) ?? next.Suspect };
            }
        }
        settings.Details[car.Id] = next;
        open.Looked = true;
        open.CarId = car.Id;
        var ask = string.Join(' ', page.Username is { } sure ? [sure] : page.Guesses);
        if (settings.Avatars && ask.Length > 0 && (page.Username is not null || page.DisplayName is not null) && open.Asked != ask)
        {
            open.Asked = ask;
            Go(FetchAvatar(page, car));
        }
        if (before is null || before with { Checked = next.Checked } != next) host.Changed();
    }

    private async Task FetchAvatar(RecordPage page, Car car)
    {
        var path = await host.SaveAvatar(page, Records.FileName(car));
        Log($"ROBLOX PICTURE {(path is null ? "not found" : "saved")} for {car.Plate}");
        if (path is null || !settings.Cars.Contains(car)) return;
        settings.Details[car.Id] = (Details(car) ?? new(page.Vehicle, page.Color)) with { Suspect = path, Sharp = true };
        host.Changed();
    }

    /// "BOLO update": opens the page of each new car, and of cars whose colour wasn't checked lately. "BOLO update all" opens every car.
    private async Task UpdateBolos(bool all)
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
            var walk = new Walk();
            if (shown)
            {
                await Until(1.2, () => eyes!.Steady >= 1);   // the tablet slides in: wait until it stops
                await Until(1, () => listLook?.Bar is not null || AllShowing);
                await ScrollToTop();
                await OpenEach(all, walk);
            }
            bool end = walk.End && !cancel && game.InFront;
            if (end)                                         // cars are only known to be gone after seeing all of the list
            {
                var old = settings.Cars.Where(c => sync.FromGame.Contains(c.Id) && !seenInUpdate.Any(s => s.Id == c.Id || PlateSync.Misread(s, c))).ToList();
                KeepCalled(old);
                foreach (var car in old) { sync.Drop(car.Id); settings.Cars.Remove(car); settings.Waiting.Remove(car); }
                settings.FromGame = [.. sync.FromGame];
                if (old.Count > 0) Log("REMOVED " + string.Join(", ", old.Select(c => c.Plate)));
            }
            if (opened && !cancel) { await CloseTablet(); if (mouse is { } was) game.MoveMouse(was); }
            Log($"BOLO UPDATE: {(end ? "finished" : cancel ? "cancelled" : shown ? "didn't finish" : "list never showed")}, {walk.Good} of {walk.Done.Count - walk.Gone} pages saved, {walk.Skipped.Count} skipped");
            if (cancel) { if (On && !deathHandled) Tell("UPDATE STOPPED", "Say “BOLO update” to start again.", Mood.Done, 4); }
            else if (!shown) Tell("COULDN'T OPEN THE LIST", "Press 0 and open Car BOLOs, then try again.", Mood.Problem, 5);
            else if (!end) Tell("UPDATE DIDN'T FINISH", "Say “BOLO update” to try again.", Mood.Problem, 4);
            else if (walk.NoPages) Tell("BOLOS UPDATED", "The list is saved, but the cars' pages didn't open.", Mood.Problem, 5);
            else if (walk.Done.Count + walk.Skipped.Count == 0) Tell("NO BOLOS RIGHT NOW", "The list is empty.", Mood.Done, 5);
            else
            {
                int total = walk.Done.Count - walk.Gone;
                Tell("BOLOS UPDATED", (total == 0 ? "Nothing new." : walk.Good == total ? $"All {total} done." : $"{walk.Good} of {total} done.")
                    + (walk.Skipped.Count == 0 ? "" : $" {walk.Skipped.Count} already saved."), Mood.Done, 5);
            }
        }
        finally { updating = checking = scrolling = false; host.Changed(); }
    }

    private sealed class Walk
    {
        public readonly List<Car> Done = [];
        public readonly HashSet<string> Skipped = [];
        public int Good, Gone;
        public bool End, NoPages;                            // NoPages: they won't open, so only the list itself is read
    }

    /// Goes down the list and opens the cars that need it.
    private async Task OpenEach(bool all, Walk walk)
    {
        int lines = 3, scrolls = 0, failed = 0;
        bool lookedAgain = false;
        Spot? back = null;
        while (!cancel && game!.InFront && walk.Done.Count < 60)
        {
            var rows = listLook?.Cars ?? [];
            // Done already, or the same car read a little differently this time.
            var left = rows.Where(r => !walk.Done.Any(d => d.Id == r.Id || (PlateSync.Misread(d, r) && rows.All(o => o.Id != d.Id)))).Where(r =>
            {
                if (walk.NoPages) return false;
                if (all || !Records.CanSkip(r, settings.Cars, settings.Details, DateTime.UtcNow)) return true;
                walk.Skipped.Add(r.Id);
                return false;
            }).ToList();
            if (left.Count == 0 || !eyes!.RowSpots.TryGetValue(left[0].Id, out var spot))
            {
                if (!lookedAgain)                            // the list may still be filling in: look once more
                {
                    lookedAgain = true;
                    var since = DateTime.UtcNow.AddSeconds(0.25);
                    await Until(0.7, () => ListSince(since));
                    continue;
                }
                if (listLook?.Bar is not { } bar || bar.AtBottom) { walk.End = left.Count == 0; return; }
                if (left.Count > 0 || ++scrolls > 30 || !await ScrollList(-lines)) return;
                lookedAgain = false;
                if (listLook?.Bar is not { } now) continue;
                double moved = (now.Start - bar.Start) * 8 / Math.Max(0.05, now.End - now.Start);          // about 8 cars show at once: move 6
                if (moved > 0.2 && !now.AtBottom) lines = Math.Clamp((int)(lines * 6 / moved), 1, 12);
                continue;
            }
            var car = left[0];
            lookedAgain = false;
            walk.Done.Add(car);
            host.Show($"BOLO UPDATE  {walk.Done.Count}", car.Plate, Mood.Hearing, 8);
            bool isNew = !settings.Cars.Any(c => (c.Id == car.Id || PlateSync.Misread(c, car)) && Details(c)?.Car is not null);
            openPage = null;
            var clicked = DateTime.UtcNow;
            // Done waiting when the page opens, or the game took the car off the list.
            bool Vanished() => ListSince(clicked.AddSeconds(0.4)) && listLook!.Value.Cars.All(c => c.Id != car.Id);
            eyes.SearchAfter = clicked.AddSeconds(0.7);
            game.QuickClick(spot);
            await Until(1.5, () => openPage is not null || Vanished() || cancel);
            if (openPage is null && !Vanished() && !cancel && ListSince(DateTime.UtcNow.AddSeconds(-0.5)) && eyes.RowSpots.TryGetValue(car.Id, out var again))
            {
                game.Click(again);                           // the game missed it: click slower
                await Until(2.5, () => openPage is not null || Vanished() || cancel);
            }
            if (cancel) return;
            var left0 = DateTime.UtcNow;
            if (openPage is null)
            {
                if (Vanished()) { walk.Gone++; seenInUpdate.RemoveWhere(c => c.Id == car.Id); continue; }
                Log($"BOLO UPDATE: the page of {car.Plate} didn't open");
                walk.Gone++;
                walk.NoPages = ++failed >= 2 && walk.Good == 0;
                if (!ListSince(left0.AddSeconds(-0.5)) && !await GoHome(left0)) return;
                continue;
            }
            // A car seen before only needs its colour checked. A new one stays a little longer for a good picture.
            if (await Until(isNew ? 3 : 1.5, () => cancel || (openPage is { Looked: true, CarId: { } id } page && settings.Details.TryGetValue(id, out var d)
                && d.Car is not null && d.CarSpan > 0 && d.Suspect is not null && (!isNew || DateTime.UtcNow - page.Since > TimeSpan.FromSeconds(0.7))))) walk.Good++;
            if (cancel) return;
            // Back to the list. If Back leads somewhere else, the house button gets there.
            var leaving = DateTime.UtcNow;
            back ??= await eyes.BackSpot();                  // it stays in one place while the tablet is open
            if (back is { } button)
            {
                eyes.SearchAfter = leaving.AddSeconds(0.6);
                game.QuickClick(button);
                await Until(1.4, () => ListSince(leaving.AddSeconds(0.15)) || cancel);
            }
            if (!cancel && !ListSince(leaving.AddSeconds(0.15))) { back = null; if (!await GoHome(leaving)) return; }
        }
    }

    /// The house button leads back to the list from any page.
    private async Task<bool> GoHome(DateTime since)
    {
        for (int i = 0; i < 2 && !cancel && await eyes!.OpenTablet() is { } tablet; i++)
        {
            game!.Click(tablet.Home);
            if (await Until(2.5, () => ListSince(since.AddSeconds(0.15)) || cancel)) return !cancel;
        }
        return false;
    }
}
