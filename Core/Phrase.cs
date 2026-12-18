using System.Text.RegularExpressions;

namespace VoiceChat;

/// Small helpers for text. The rules are the same as in the Mac version.
public static class Text
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    public static Match? Match(string pattern, string s)
    {
        var m = Regex.Match(s, pattern, Plain);
        return m.Success ? m : null;
    }
    public static bool Has(string pattern, string s) => Regex.IsMatch(s, pattern, Plain);
    public static string Replace(string s, string pattern, string with) => Regex.Replace(s, pattern, with, Plain);
    public static string After(this Match m, string s) => s[(m.Index + m.Length)..];
    public static string[] Words(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    public static string Keep(this string s, Func<char, bool> want) => new(s.Where(want).ToArray());

    /// Can this be typed in the game's chat?
    public static bool CanType(char c) => c is >= ' ' and <= 'z';

    /// How many letters must be changed, added or removed to turn a into b.
    public static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 0; i < a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i + 1;
            for (int j = 0; j < b.Length; j++)
            {
                int next = Math.Min(Math.Min(row[j] + 1, row[j + 1] + 1), diagonal + (a[i] == b[j] ? 0 : 1));
                diagonal = row[j + 1];
                row[j + 1] = next;
            }
        }
        return row[b.Length];
    }
}

/// Turns what was heard into a chat command.
public static class Phrase
{
    /// "dispatch show me duty" -> "[R] Show me On duty". "slash me waves" -> "/me waves". Null if it wasn't meant for chat.
    public static string? ChatCommand(string heard, IReadOnlyCollection<string> triggers, string radioTag = "[R]", bool policeTalk = true)
    {
        var text = heard.Replace('’', '\'').Trim().TrimEnd('.', ',', '!', '?');
        bool saidSlash = false;
        if (text.StartsWith('/')) { saidSlash = true; text = text[1..]; }
        else if (text.StartsWith("slash ", StringComparison.OrdinalIgnoreCase)) { saidSlash = true; text = text[6..]; }

        var words = Text.Words(text);
        if (words.Length == 0) return null;
        var first = words[0].ToLowerInvariant().Trim('.', ',', '!', '?', ':', ';');
        if (first.Length == 0 || !(saidSlash || triggers.Contains(first))) return null;

        var tag = radioTag.Trim();
        if (first == "dispatch" && !saidSlash && tag.Length > 0)
        {
            var spoken = string.Join(' ', words.Skip(1));
            if (spoken.Length == 0) return null;
            return $"{tag} {(policeTalk ? "Dispatch, " + PoliceMessage(spoken) : RadioMessage(spoken))}".Keep(Text.CanType);
        }
        words[0] = first;
        return ("/" + string.Join(' ', words)).Keep(Text.CanType);
    }

    /// What you say (left) -> what gets typed (right). Checked top to bottom; "^...$" means it must be the whole message.
    private static readonly (string Said, string Typed)[] PoliceCodes =
    [
        (@"\b10 (\d{1,2})\b", "10-$1"),
        (@"^(okay|ok|copy|copy that|got it|roger|roger that)$", "10-4"),
        (@"\boff duty\b", "10-7"),
        (@"\bon duty\b", "10-8"),
        (@"\bshow me duty\b", "show me 10-8"),
        (@"\b(en route|on route|on my way)\b", "10-76"),
        (@"\b(on scene|on the scene)\b", "10-23"),
        (@"\b(i need|need|send) (backup|back up)\b", "requesting backup"),
    ];
    private static string PoliceMessage(string s) => PoliceCodes.Aggregate(s, (t, code) => Text.Replace(t, code.Said, code.Typed));

    private static string RadioMessage(string s)
    {
        s = Text.Replace(s, @"\bshow me duty\b", "show me On duty");
        s = Text.Replace(s, @"\bon duty\b", "On duty");
        return Capital(Text.Replace(s, @"\boff duty\b", "Off duty"));
    }

    public static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// One letter alone is a stray key press: "i" would type every sentence that starts with "I".
    public static List<string> ParseTriggers(string s) =>
        s.ToLowerInvariant().Split([',', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1).ToList();
}
