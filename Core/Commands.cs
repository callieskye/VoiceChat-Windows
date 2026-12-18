using static VoiceChat.Text;

namespace VoiceChat;

/// What to do about something you said.
public abstract record Act
{
    public sealed record Type(string Message) : Act;                        // send this to game chat
    public sealed record TypeHere(string Message, string? Heading) : Act;   // same, with the street and direction added
    public sealed record SavePlate(string Plate) : Act;
    public sealed record ReadPlates : Act;
    public sealed record ClearPlates : Act;
    public sealed record ScanScreen : Act;
    public sealed record UpdateBolos(bool All) : Act;
    public sealed record Problem(string Message) : Act;                     // understood, but can't do it
    public sealed record DuringStop(StopCommand Command) : Act;
    public sealed record GoAhead : Act;                                     // just "dispatch": wait for the command
    public sealed record StopWaiting : Act;                                 // "never mind"
    public sealed record NotACommand(string Said) : Act;                    // said to dispatch, but not on the list: never typed
    public sealed record Ignore : Act;
}

/// Understands what you say. The rules are the same as in the Mac version's Commands.swift.
public static class Commands
{
    private const string DispatchWord = @"^(dispatch\b[,.\s]*)+";
    private const string SaveWords = @"^(save|safe|record|remember|log|add)\s+((a|the|this|that)\s+)?(license\s+)?plates?\b(\s+numbers?\b)?(\s+is\b)?\s*";
    private const string ReadWords = @"^(read|say|what are|what's|tell me)\s+((me|back|all|the|my|saved|last)\s+)*(license\s+)?plates?\b";
    /// Must be the whole phrase, so "clear plate ABC 123" doesn't wipe everything.
    private const string ClearWords = @"^(clear|delete|erase|wipe|empty)\s+((out|all|of|the|my|saved|license)\s+)*(plates|list|plates? list)(\s+out)?[.!]?$";
    private const string ScanWords = @"^(scan|look at|check|read|update)\s+((the|my|this)\s+)*(screen|bolos?|bolo list|car bolos?|list|plates list)\b";
    private const string UpdateWords = @"^((car )?(bolos?|polos?|bollos?|bowlo|bolo's|volo|solo)( list)? (update|updates|updated|up date|refresh)( (all|everything|every one|everyone|every car|all of them|all cars|all the cars))?|(update|refresh) ((the|my|all|every|of) )*(car )?(bolos?|polos?|bolo's)( list)?)( please)?$";
    private const string CallWords = @"^(officers?|all units|all officers|attention officers|bolo|b\.?o\.?l\.?o\.?)\b";
    private const string LookWords = @"\b(look\s?outs?|look|bolo|keep\s+(an|your)\s+eyes?(\s+(out|open))?)\b";
    private const string TrafficStop = @"^((i'm|i am|we're|we are)\s+)?((doing|making|starting|initiating|conducting|on)\s+)?(a\s+)?traffic stop\b";

    /// The only things "dispatch ..." will type, besides lookout calls and your own phrases.
    private static readonly string[] Allowed =
    [
        @"^(show|mark|put)\s+me\s+((as|back|now)\s+)*((on|off)\s+)?duty\b",
        @"^(show|mark|put)\s+me\b.*\b(10[- ]\d{1,2}|en route|on route|on my way|on (the )?scene)\b",
        @"^((i'm|i am|we're|we are)\s+)?(now\s+)?(on|off) duty$",
        @"^((i'm|i am|we're|we are)\s+)?(now\s+)?(en route|on route|on my way|on (the )?scene)\b",
        @"^((i'm|i am|we're|we are)\s+)?10[- ]\d{1,2}\b",
        @"^((i|we)\s+)?(need|send|requesting|request)\s+(some\s+)?(backup|back up)\b",
        @"^(okay|ok|copy|copy that|got it|roger|roger that)$",
        TrafficStop,
    ];

    /// Commands a slip of the tongue, or a misheard word, can be corrected to.
    public static readonly string[] Templates =
    [
        "show me on duty", "show me off duty", "show me duty", "on duty", "off duty", "i'm on duty", "i'm off duty",
        "show me en route", "show me on scene", "i'm en route", "i'm on scene", "i'm on my way", "en route", "on scene",
        "i need backup", "send backup", "requesting backup", "copy that", "roger that", "traffic stop",
    ];
    public static readonly string[] LookoutTemplates = ["keep an eye on license plate", "be on the lookout for license plate", "officers be on the lookout for license plate"];

    private static readonly Dictionary<string, string> NumberWords = new()
    {
        ["one"] = "1", ["to"] = "2", ["too"] = "2", ["two"] = "2", ["three"] = "3", ["for"] = "4", ["four"] = "4", ["five"] = "5",
        ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["ate"] = "8", ["nine"] = "9",
    };

    /// Phrases typed in the app's box, separated by commas.
    public static List<string> ParsePhrases(string s) => s.Split(',').Select(PlainWords).Where(p => p.Length > 0).ToList();

    public static string PlainWords(string s) =>
        string.Join(' ', Words(new string(s.ToLowerInvariant().Replace('’', '\'').Select(c => char.IsLetterOrDigit(c) || c is '\'' or '-' ? c : ' ').ToArray())));

    public static bool IsAllowed(string said, IReadOnlyCollection<string> phrases)
    {
        var s = PlainWords(said);
        return Allowed.Any(p => Has(p, s)) || phrases.Any(p => s == p || s.StartsWith(p + " ", StringComparison.Ordinal));
    }

    /// "show me on dirty" -> "show me on duty". Null when nothing is close, or two commands are equally close.
    public static string? Autofilled(string said, IReadOnlyCollection<string> phrases)
    {
        var s = PlainWords(said);
        foreach (var (word, digit) in NumberWords) s = Replace(s, $@"\b(ten|10)[- ]{word}\b", "10-" + digit);
        s = Replace(s, @"^((show|mark|put) me )?10([1-9]\d?)$", "${1}10-${3}");
        s = Replace(s, @"\bof duty\b", "off duty");
        if (IsAllowed(s, phrases)) return s;

        var words = Words(s);
        int best = int.MaxValue;
        var found = new HashSet<string>();
        foreach (var goal in Templates.Concat(LookoutTemplates).Concat(phrases))
        {
            int count = Words(goal).Length;
            for (int n = Math.Max(1, count - 1); n <= count + 1 && n <= words.Length; n++)
            {
                var rest = string.Join(' ', words.Skip(n));
                // Only a place may follow ("at the bank"), or a plate after a lookout call.
                if (rest.Length > 0 && !LookoutTemplates.Contains(goal) && !Has(@"^(at|to|on|in|near|by|from|behind|for)\b", rest)) continue;
                int off = Distance(string.Join(' ', words.Take(n)), goal);
                if (off > (goal.Length + 1) / 4 || off > best) continue;
                if (off < best) { best = off; found.Clear(); }
                found.Add(rest.Length == 0 ? goal : goal + " " + rest);
            }
        }
        return found.Count == 1 ? found.First() : null;
    }

    /// "this patch" and "dispatched" are just "dispatch", misheard. "bolo 1" is often heard as "polo one" or "below 1".
    private static string FixDispatch(string s)
    {
        s = Replace(s, @"^\s*((dispatch|all units)[,\s]+)?(polos?|bolos|bollo|bowlo|bo low|bolow|below|volo|solo|yolo)(?=[,\s]+(number\s+)?(\d|won|one|two|to|too|three|for|four|five|six|seven|eight|nine|ten)\b|[,\s]+(number\s+)?\d)", "${1}bolo");
        return Replace(s, @"^\s*(this patch|dis patch|dispatched|dispatches|despatch|the dispatch)\b", "dispatch");
    }

    private static string WithoutDispatch(string s)
    {
        s = s.Trim();
        return Match(DispatchWord, s) is { } m ? m.After(s) : s;
    }

    /// "traffic top" and "trafic shop" are "traffic stop", misheard.
    private static string FixStop(string s) => Replace(PlainWords(s), @"^traff?ic (stop|stops|stopped|top|shop|stock)\b", "traffic stop");

    /// True while you are still reading out a plate, so the app waits longer for you.
    public static bool IsSavingPlate(string heard) => Has(SaveWords, WithoutDispatch(heard));

    /// True once the words so far are clearly meant for the app (shows the popup).
    public static bool IsForApp(string heard, IReadOnlyCollection<string> triggers)
    {
        heard = FixDispatch(heard);
        var first = heard.ToLowerInvariant().Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return triggers.Contains(first) || first == "slash" || first.StartsWith('/')
            || IsSavingPlate(heard) || Has(ReadWords, heard) || Has(CallWords, heard)
            || Has(@"^traffic stop\b", FixStop(heard)) || Has(ClearWords, heard) || Has(ScanWords, heard) || Has(UpdateWords, PlainWords(heard));
    }

    /// Only "dispatch" so far, nothing after it.
    /// "Stop" or "cancel" while the app is going through the BOLO list.
    public static bool IsStopUpdate(string heard) =>
        Has(@"^((dispatch|okay|ok|no) )*(stop|cancel|never ?mind|quit)( (it|that|the|bolo|bolos|update|updating))*$", PlainWords(heard));

    public static bool IsWake(string heard)
    {
        var s = FixDispatch(heard).Trim();
        return Has(DispatchWord, s) && WithoutDispatch(s).Length == 0;
    }

    /// One finished phrase. After "dispatch" it keeps waiting through pauses and things that
    /// aren't commands, until it gets a real one or "never mind".
    public static (Act Act, bool Waiting) Hear(string phrase, bool waiting, Func<string, Act> act)
    {
        if (IsWake(phrase)) return (new Act.GoAhead(), true);
        bool called = Has(DispatchWord, FixDispatch(phrase));
        if ((waiting || called) && Has(@"^(never\s?mind|cancel( that| it)?|forget it|stop listening)$", PlainWords(WithoutDispatch(FixDispatch(phrase)))))
            return (new Act.StopWaiting(), false);
        // After "dispatch" and a pause, "traffic stop" still goes to dispatch.
        var result = act(waiting && Has(@"^traffic stop\b", FixStop(phrase)) ? "dispatch " + phrase : phrase);
        if (waiting && result is Act.Ignore) result = act("dispatch " + Replace(phrase, @"^\s*((um+|uh+|uhm)\b[,\s]*)+", ""));
        return (result, result is Act.Ignore or Act.NotACommand or Act.Problem && (waiting || called));
    }

    /// `cars` is last-to-first: the last one is number 1. `next` is the first one not called out yet.
    public static Act Interpret(string heard, IReadOnlyCollection<string> triggers, string radioTag, bool policeTalk, IReadOnlyList<Car> cars,
                                IReadOnlyCollection<string>? phrases = null, Car? next = null)
    {
        phrases ??= [];
        heard = FixDispatch(heard);
        var text = WithoutDispatch(heard);
        bool toDispatch = Has(DispatchWord, heard);
        if (toDispatch) heard = "dispatch " + text;          // "dispatch... dispatch, show me"
        toDispatch = Has(DispatchWord, heard);

        if (Match(SaveWords, text) is { } save)
            return Car.ParsePlate(save.After(text)) is { } plate ? new Act.SavePlate(plate) : new Act.Problem("Didn't catch the plate. Say it again.");
        if (Has(UpdateWords, PlainWords(text))) return new Act.UpdateBolos(Has(@"\b(all|every\w*)\b", PlainWords(text)));
        if (Has(ScanWords, text)) return new Act.ScanScreen();
        if (Has(ReadWords, text)) return cars.Count == 0 ? new Act.Problem("No plates saved yet.") : new Act.ReadPlates();
        if (Has(ClearWords, text)) return cars.Count == 0 ? new Act.Problem("The list is already empty.") : new Act.ClearPlates();

        bool isCall = Has(CallWords, text) || (toDispatch && Has(@"^(keep|be|stay)\b.*\b(look\s?out|look|eyes?)\b", text));
        if (isCall && Match(LookWords, text) is { } look)
        {
            // Just the word "bolo" in a sentence isn't a call.
            var after = look.After(text);
            if (Has(@"^b\.?o\.?l\.?o", text) && !Has(@"^[\s.,:!?]*$|^[\s,:]*(for|on|all|license|plates?|number)\b", after) && ListNumbers(after) is null)
                return new Act.NotACommand(text);
            return Lookout(after, radioTag, cars, next);
        }

        var stopText = FixStop(text);
        if (Match(toDispatch ? TrafficStop : @"^traffic stop\b", stopText) is { } stop)
        {
            string said = stopText, rest = stop.After(said).Trim(' ');
            string? heading = null;
            if (Match(@"^(going |heading )?(north|south|east|west) ?bound$", rest) is { } way)
            {
                heading = new[] { "north", "south", "east", "west" }.First(way.Value.Contains) + "bound";
                rest = "";
                said = stop.Value;
            }
            // "on a blue sedan" still needs a place. "at the bank" already is one.
            bool needsPlace = rest.Length == 0 || Has(@"^(on|with|for) (a|an|the|this|that)\b", rest);
            if (!toDispatch)                                 // just "traffic stop", like "bolo"
            {
                if (!needsPlace && !Has(@"^(at|on|in|near|by|behind|going|heading|north|south|east|west)", rest)) return new Act.Ignore();
                var message = (Tag(radioTag) + "T" + said[1..]).Keep(CanType);
                return needsPlace ? new Act.TypeHere(message, heading) : new Act.Type(message);
            }
            if (needsPlace && Phrase.ChatCommand("dispatch " + said, ["dispatch"], radioTag, policeTalk) is { } here)
                return new Act.TypeHere(here, heading);
        }

        if (Phrase.ChatCommand(heard, triggers, radioTag, policeTalk) is not { } command) return new Act.Ignore();
        if (!toDispatch || IsAllowed(text, phrases)) return new Act.Type(command);
        if (Autofilled(text, phrases) is not { } better || PlainWords(better) == PlainWords(text)) return new Act.NotACommand(text);
        return Interpret("dispatch " + better, triggers, radioTag, policeTalk, cars, phrases, next);
    }

    internal static string Tag(string radioTag) => radioTag.Trim() is { Length: > 0 } tag ? tag + " " : "";

    /// "1", "number 2", "1 and 3", "one two three" -> places on the list. Null if it isn't just numbers.
    public static List<int>? ListNumbers(string tail)
    {
        var words = Words(PlainWords(tail)).ToList();
        if (words.Count > 1 && words[0] is ("for" or "on")) words.RemoveAt(0);
        bool saidPlate = words.Any(w => w.StartsWith("plate", StringComparison.Ordinal) || w.StartsWith("license", StringComparison.Ordinal));
        words.RemoveAll(w => w is "number" or "numbers" or "and" or "car" or "cars" or "license" or "plate" or "plates");
        var numbers = new List<int>();
        int digits = 0;
        foreach (var word in words)
        {
            var w = word == "won" ? "1" : word == "ten" ? "10" : NumberWords.GetValueOrDefault(word, word);
            if (!w.All(char.IsAsciiDigit) || !int.TryParse(w, out int n) || n <= 0) return null;
            digits += w.Length;
            // "1 2 3" is often heard as 123.
            if (n > 10 && !w.Contains('0')) numbers.AddRange(w.Select(c => c - '0')); else numbers.Add(n);
        }
        if (numbers.Count == 0 || (saidPlate && digits > 2)) return null;      // "plate 4472" is a plate
        return numbers.Distinct().ToList();
    }

    private static Act Lookout(string tail, string radioTag, IReadOnlyList<Car> cars, Car? next)
    {
        Act Call(string what) => new Act.Type($"{Tag(radioTag)}All units, BOLO: {what}".Keep(CanType));
        string Describe(IEnumerable<string> names, string plate)
        {
            var all = string.Join(" and ", names.Where(n => n.Length > 0));
            return (all.Length == 0 ? "" : all + ", ") + "plate " + plate;
        }
        Act CallPlates(IEnumerable<Car> some) => Call("plates " + string.Join(", ", Car.UniquePlates(some)) + ". Drivers wanted.");
        // All the cars given share one plate.
        Act CallCars(IEnumerable<Car> same) => Call(Describe(same.Select(c => c.Vehicle), same.First().Plate) + ". Driver wanted.");
        List<Car> Known(string? plate) => plate is null ? [] : cars.Where(c => Car.Key(c.Plate) == plate).Reverse().ToList();

        var rest = tail;
        if (Match(@"^\s*(for|on)\b\s*", rest) is { } lead) rest = lead.After(rest);
        rest = rest.Trim(' ', '.', ',', '!', '?', ':');

        if (Known(Car.ParsePlate(rest)).Count == 0 && ListNumbers(tail) is { } numbers)
        {
            if (cars.Count == 0) return new Act.Problem("No plate saved yet.");
            if (numbers.FirstOrDefault(n => n > cars.Count) is > 0 and var wrong) return new Act.Problem($"There's no number {wrong} right now.");
            var picked = numbers.Select(n => cars[^n]).ToList();
            if (picked.Count == 1) return CallCars(picked);
            var all = string.Join("; ", picked.Select(c => Describe([c.Vehicle], c.Plate))) + ". Drivers wanted.";
            return all.Length <= 160 ? Call(all) : CallPlates(picked);         // chat cuts off long messages
        }
        if (Match(@"\b(license\s+plates?|licenses?|plates?)\b(\s+numbers?\b)?", rest) is { } label)
        {
            // A plate said out loud wins over the saved one. Real plates have a digit.
            if (Car.ParsePlate(label.After(rest)) is { } said)
            {
                var known = Known(said);
                if (known.Count > 0) return CallCars(known);
                bool number = said.Any(char.IsAsciiDigit);
                // A name plate said or heard a little wrong: "runer" is RUNNER. Plates with numbers are typed as said.
                if (!number && said.Length >= 4)
                {
                    var near = cars.Where(c => Distance(Car.Key(c.Plate), said) <= (said.Length >= 6 ? 2 : 1)).Reverse().ToList();
                    if (near.Select(c => Car.Key(c.Plate)).Distinct().Count() == 1) return CallCars(near);
                }
                if (number && !Has(@"\b(saved?|memory)\b", rest)) return Call(Describe([], said));
            }
        }
        else if (rest.Length > 0 && !Has(@"^(it|that|this|them|all)$", rest) && !Has(@"\b(saved|memory)\b", rest))
        {
            var known = Known(Car.ParsePlate(rest));                           // "bolo for runner"
            if (known.Count > 0) return CallCars(known);
            if (Match(@"^(a|an|the)\s+", rest) is { } article) rest = article.After(rest);
            return Call(rest);                                                 // "...lookout for a red truck"
        }
        if ((next ?? cars.LastOrDefault()) is not { } last) return new Act.Problem("No plate saved yet. Say: save plate, then the number.");
        if (Has(@"\ball\b", rest) && cars.Count > 1) return CallPlates(cars.TakeLast(10));
        return CallCars([last]);
    }
}
