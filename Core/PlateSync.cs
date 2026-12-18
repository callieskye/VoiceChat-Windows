namespace VoiceChat;

/// Keeps our cars matching the game's BOLO list. Only cars that have been seen in the game's list are ever removed.
public sealed class PlateSync(IEnumerable<Car>? cars = null, IEnumerable<string>? fromGame = null, IEnumerable<string>? confirmed = null)
{
    public List<Car> Cars { get; set; } = [.. cars ?? []];
    public HashSet<string> FromGame { get; } = [.. fromGame ?? []];          // ids seen in the game's list
    public HashSet<string> Confirmed { get; } = [.. confirmed ?? []];        // ids whose plate was read on the car's own page
    private Dictionary<string, int> streak = [];                             // looks in a row
    private readonly Dictionary<string, int> votes = [];                     // how often each was read
    private readonly Dictionary<string, DateTime> missing = [];              // when it was first not there
    private DateTime lastLook = DateTime.MinValue;
    private readonly HashSet<(string, string)> together = [];                // look-alikes seen side by side: really two cars

    private static (string, string) Pair(string a, string b) => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);

    /// One look at the open list. `sure` adds new cars at once instead of on the second look. `complete` means the whole list shows.
    /// A long list shows one stretch at a time: `solid` when no row in it was missed, `top` and `bottom` when it reaches the end there.
    public (List<Car> Added, List<Car> Removed) Update(IReadOnlyList<Row> rows, IReadOnlyCollection<Car>? skipping = null, bool sure = false,
        bool complete = true, ScrollBar? bar = null, bool solid = false, bool top = false, bool bottom = false, DateTime? now = null)
    {
        var dismissed = skipping ?? [];
        var time = now ?? DateTime.UtcNow;
        var before = Cars.ToList();
        var shown = rows.Select(r => new Car(r.Plate, r.Vehicle)).ToList();
        var seen = shown.Select(c => c.Id).ToHashSet();
        streak = seen.ToDictionary(id => id, id => streak.GetValueOrDefault(id) + 1);
        for (int i = 0; i < shown.Count; i++)
            for (int j = i + 1; j < shown.Count; j++)
                if (Misread(shown[i], shown[j])) together.Add(Pair(shown[i].Id, shown[j].Id));

        for (int n = shown.Count - 1; n >= 0; n--)           // top of the game's list ends up newest
        {
            var car = shown[n];
            var id = car.Id;
            votes[id] = votes.GetValueOrDefault(id) + 1;
            if (dismissed.Any(d => d.Id == id)) continue;
            bool known = Cars.Any(c => c.Id == id);
            int held = streak[id];
            bool ready = sure || rows[n].Clear || held >= 2;

            // A near miss of a car you deleted is that car, read badly.
            if (!known && dismissed.Any(d => !seen.Contains(d.Id) && Misread(d, car) && !together.Contains(Pair(d.Id, id)))) continue;

            // You saved this plate by voice: now we know which car it is.
            if (!known && ready && Cars.FindIndex(c => c.Vehicle.Length == 0 && !FromGame.Contains(c.Id) && Car.Key(c.Plate) == Car.Key(car.Plate)) is >= 0 and var mine)
            {
                Cars[mine] = car;
                FromGame.Add(id);
                continue;
            }

            // Nearly the same as one that isn't showing right now, and never both at once: one is a misread.
            var twin = Cars.Where(c => FromGame.Contains(c.Id) && !seen.Contains(c.Id) && Misread(c, car) && !together.Contains(Pair(c.Id, id))).MinBy(c => Difference(c, car));
            if (twin is not null)
            {
                // Letters get cut off, not made up: a longer plate wins, and a shorter one never does. Otherwise whichever was read most often wins.
                // The car's own page beats everything.
                string fresh = Car.Key(car.Plate), old = Car.Key(twin.Plate);
                bool longer = BoloList.IsCut(old, fresh), shorter = BoloList.IsCut(fresh, old);
                if (!Confirmed.Contains(twin.Id) && !shorter && ((longer && ready) || (held >= 20 && fresh != old) || (held >= 2 && votes[id] > votes.GetValueOrDefault(twin.Id)))) Drop(twin.Id);
                else
                {
                    Forget(id);                              // keep its votes, it may still win
                    seen.Add(twin.Id);
                    continue;
                }
            }
            if (!known)
            {
                if (!ready) continue;
                Cars.Add(car);
            }
            FromGame.Add(id);
        }

        // Same order as the game's list. Ours is shown last-to-first, so the top car goes last. Plates you saved yourself stay above them.
        var place = new Dictionary<string, int>();
        for (int i = 0; i < shown.Count; i++) place.TryAdd(shown[i].Id, i);
        var list = Cars.Where(c => FromGame.Contains(c.Id)).Reverse().ToList();
        foreach (var car in list.Where(c => !place.ContainsKey(c.Id)))
            if (shown.FindIndex(r => Misread(r, car) && Cars.All(c => c.Id != r.Id)) is >= 0 and var row) place[car.Id] = row;
        var here = list.Where(c => place.ContainsKey(c.Id)).OrderBy(c => place[c.Id]).ToList();
        // Cars we had already that show in the same order as before. One that left and came back at the bottom isn't one of them.
        var had = before.Select(c => c.Id).ToHashSet();
        var index = new Dictionary<string, int>();
        for (int i = 0; i < list.Count; i++) index.TryAdd(list[i].Id, i);
        var kept = LongestRise(here.Where(c => had.Contains(c.Id)).Select(c => index[c.Id]).ToList());

        var gone = new HashSet<string>();
        if (complete)                                        // wait for a full, clean look: a row it couldn't read might be one of ours
        {
            gone = FromGame.Where(id => !seen.Contains(id)).ToHashSet();
            if (here.Count == list.Count) Arrange(here);
        }
        else if (here.Count > 0)
        {
            // The hidden ones stay above, below or between the same cars as before.
            List<Car> above = [], below = [];
            var after = new Dictionary<int, List<Car>>();
            for (int i = 0; i < list.Count; i++)
            {
                if (place.ContainsKey(list[i].Id)) continue;
                if (kept.Count == 0) (bar?.AtTop == true ? below : above).Add(list[i]);      // only new ones: you scrolled down to them
                else if (i < kept[0])
                {
                    if (top) gone.Add(list[i].Id);
                    (bar?.AtTop == true && !top ? below : above).Add(list[i]);
                }
                else if (i > kept[^1])
                {
                    if (bottom) gone.Add(list[i].Id);
                    (bar?.AtBottom == true && !bottom ? above : below).Add(list[i]);
                }
                else                                         // its neighbours are side by side now, so it left the list
                {
                    if (solid) gone.Add(list[i].Id);
                    int last = kept.Last(k => k < i);
                    if (!after.TryGetValue(last, out var more)) after[last] = more = [];
                    more.Add(list[i]);
                }
            }
            Arrange([.. above, .. here.SelectMany(c => after.GetValueOrDefault(index[c.Id], []).Prepend(c)), .. below]);
        }
        // Gone means not there for a while, in one sitting: time with the list closed doesn't count.
        if (time - lastLook > TimeSpan.FromSeconds(3)) missing.Clear();
        lastLook = time;
        foreach (var id in seen) missing.Remove(id);
        foreach (var id in gone.Where(id => !seen.Contains(id)))
        {
            missing.TryAdd(id, time);
            if (time - missing[id] >= TimeSpan.FromSeconds(0.8)) Drop(id);
        }
        return (Cars.Except(before).ToList(), before.Except(Cars).ToList());
    }

    /// `list` is the game's cars, top first.
    private void Arrange(List<Car> list) => Cars = [.. list.AsEnumerable().Reverse(), .. Cars.Where(c => !FromGame.Contains(c.Id))];

    /// The most numbers that go up, in the order given: 5 6 0 7 gives 5 6 7.
    public static List<int> LongestRise(List<int> numbers)
    {
        var best = new List<List<int>>();
        foreach (int n in numbers) best.Add([.. best.Where(b => b[^1] < n).MaxBy(b => b.Count) ?? [], n]);
        return best.MaxBy(b => b.Count) ?? [];
    }

    public void Drop(string id)
    {
        Forget(id);
        votes.Remove(id);
        Confirmed.Remove(id);
    }

    /// The car's own page showed its real plate.
    public void Confirm(Car old, Car real)
    {
        if (old != real && Cars.IndexOf(old) is >= 0 and var i)
        {
            bool game = FromGame.Contains(old.Id);
            if (Cars.Any(c => c.Id == real.Id)) Cars.RemoveAt(i); else Cars[i] = real;
            Drop(old.Id);
            if (game) FromGame.Add(real.Id);
        }
        Confirmed.Add(real.Id);
    }

    private void Forget(string id)
    {
        Cars.RemoveAll(c => c.Id == id);
        FromGame.Remove(id);
        missing.Remove(id);
    }

    /// Could one of these be a bad read of the other?
    public static bool Misread(Car a, Car b)
    {
        string p = Car.Key(a.Plate), q = Car.Key(b.Plate), x = a.Vehicle.ToLowerInvariant(), y = b.Vehicle.ToLowerInvariant();
        // Same plate: only a letter or two off in the car's name, or it's simply another car.
        if (p == q) return a.Id != b.Id && x.Length > 0 && y.Length > 0 && Text.Distance(x, y) <= 2;
        int d = Text.Distance(p, q);
        bool alike = d == 1 || (d == 2 && Math.Min(p.Length, q.Length) >= 6) || BoloList.IsCut(p, q) || BoloList.IsCut(q, p);
        return alike && Text.Distance(x, y) * 2 <= Math.Max(x.Length, y.Length);
    }

    private static int Difference(Car a, Car b) =>
        Text.Distance(Car.Key(a.Plate), Car.Key(b.Plate)) + Text.Distance(a.Vehicle.ToLowerInvariant(), b.Vehicle.ToLowerInvariant());
}
