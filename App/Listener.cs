using System.Globalization;
using System.Speech.Recognition;

namespace VoiceChat;

/// Listens with the speech recognition that's built into Windows. Your voice stays on this PC.
/// Everything here runs on the window's thread.
internal sealed class Listener : IDisposable
{
    public event Action<string>? Hearing;                    // the words so far
    public event Action<string>? Heard;                      // one finished phrase
    public event Action<string>? Failed;
    public event Action<int>? Loudness;                      // 0 to 100

    private SpeechRecognitionEngine? engine;
    private bool wanted, muted, active;

    public bool Running => wanted;

    /// Throws InvalidOperationException, with words for you, when it can't listen.
    public void Start(IEnumerable<string> commandWords, IEnumerable<string> phrases)
    {
        Stop();
        var english = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.Name == "en-US")
            ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == "en")
            ?? throw new InvalidOperationException("Windows has no English speech recognition. Add English (United States) in Settings > Time & language > Speech.");
        var made = new SpeechRecognitionEngine(english);
        foreach (var grammar in Grammars(english.Culture, commandWords, phrases)) made.LoadGrammar(grammar);
        made.EndSilenceTimeout = TimeSpan.FromSeconds(0.6);
        made.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1);          // you may not be done yet
        try { made.SetInputToDefaultAudioDevice(); }
        catch (InvalidOperationException e)
        {
            made.Dispose();
            throw new InvalidOperationException("No microphone found. Plug one in, and allow desktop apps to use it in Settings > Privacy & security > Microphone.", e);
        }
        made.SpeechHypothesized += (_, e) => { if (!muted) Hearing?.Invoke(e.Result.Text); };
        made.SpeechRecognized += (_, e) => { if (!muted && Sure(e.Result)) Heard?.Invoke(e.Result.Text); };
        made.AudioLevelUpdated += (_, e) => Loudness?.Invoke(e.AudioLevel);
        made.RecognizeCompleted += (sender, e) =>
        {
            if (sender != engine) return;
            active = false;
            if (wanted && e.Error is not null)
            {
                Stop();
                Failed?.Invoke("The microphone stopped working. Press Start again.");
                return;
            }
            if (wanted && e.InputStreamEnded)
            {
                Stop();
                Failed?.Invoke("The microphone was unplugged. Press Start again.");
                return;
            }
            Match();
        };
        engine = made;
        wanted = true;
        Match();
    }

    public void Stop()
    {
        wanted = false;
        active = false;
        var old = engine;
        engine = null;
        old?.Dispose();
    }

    /// Don't listen while the app itself is talking.
    public bool Muted
    {
        set { muted = value; Match(); }
    }

    private void Match()
    {
        if (engine is null) return;
        if (wanted && !muted && !active)
        {
            active = true;
            engine.RecognizeAsync(RecognizeMode.Multiple);
        }
        else if (active && muted) engine.RecognizeAsyncCancel();             // RecognizeCompleted comes next
    }

    /// A command is picked from a short list, so a noise can look like one: those need to be surer.
    private static bool Sure(RecognitionResult result) => result.Confidence >= (result.Grammar.Name == "commands" ? 0.55f : 0.25f);

    private static IEnumerable<Grammar> Grammars(CultureInfo culture, IEnumerable<string> commandWords, IEnumerable<string> phrases)
    {
        GrammarBuilder Say(params object[] parts)
        {
            var g = new GrammarBuilder { Culture = culture };
            foreach (var part in parts)
            {
                switch (part)
                {
                    case string words: g.Append(words); break;
                    case Choices one: g.Append(one); break;
                    case (Choices many, int least, int most): g.Append(new GrammarBuilder(many) { Culture = culture }, least, most); break;
                    case Free: g.AppendDictation(); break;
                }
            }
            return g;
        }
        Grammar Commands(GrammarBuilder g) => new(g) { Name = "commands", Priority = 10 };
        Grammar Open(GrammarBuilder g) => new(g) { Name = "open", Priority = 5 };

        var wake = new Choices("dispatch");
        var always = new Choices("traffic stop", "traffic stop northbound", "traffic stop southbound", "traffic stop eastbound", "traffic stop westbound",
            "read plates", "clear the list", "clear plates", "never mind", "cancel", "forget it",
            "run plate", "check bolo", "check the bolo list", "bolo update", "stop the update", "stop", "scan my screen", "code 4", "more units", "I need more units", "suspect fleeing", "suspect is fleeing", "one in custody", "suspect in custody", "clear", "end traffic stop",
            "bolo", "bolo all", "keep an eye on license plate", "officers be on the lookout for license plate");
        var toDispatch = new Choices([.. VoiceChat.Commands.Templates, .. phrases]);
        var tenCode = new Choices(Enumerable.Range(1, 99).Select(n => $"10 {n}").ToArray());
        var place = new Choices(Enumerable.Range(1, 10).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray());
        var letter = new Choices([.. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()),
            "alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliet", "kilo", "lima", "mike", "november", "oscar", "papa", "quebec",
            "romeo", "sierra", "tango", "uniform", "victor", "whiskey", "x-ray", "yankee", "zulu", "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"]);

        yield return Commands(Say((wake, 0, 1), always));
        yield return Commands(Say(wake));
        yield return Commands(Say((wake, 0, 1), toDispatch));
        yield return Commands(Say((wake, 0, 1), (new Choices("show me", "I'm"), 0, 1), tenCode));
        yield return Commands(Say((wake, 0, 1), "bolo", (new Choices("number"), 0, 1), (place, 1, 3)));
        yield return Commands(Say((wake, 0, 1), new Choices("save plate", "run plate", "bolo plate"), (letter, 2, 8)));
        yield return Open(Say((wake, 0, 1), new Choices("bolo for", "officers be on the lookout for", "traffic stop at"), new Free()));
        foreach (var word in commandWords.Append("slash").Distinct()) yield return Open(Say(word, new Free()));
        // Everything else you say has somewhere to go, so it isn't squeezed into a command.
        yield return new DictationGrammar { Name = "talk", Weight = 0.6f };
    }

    private sealed record Free;

    public void Dispose() => Stop();
}
