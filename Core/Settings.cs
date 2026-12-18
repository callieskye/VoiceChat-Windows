using System.Text.Json;

namespace VoiceChat;

public enum ChatOpener { TThenSlash, T, Slash }

/// Everything the app remembers, kept in one small file on this PC.
public sealed class Settings
{
    public List<Car> Cars { get; set; } = [];
    public List<Car> Waiting { get; set; } = [];             // not called out yet
    public List<string> FromGame { get; set; } = [];         // cars that came off the game's list, by id
    public List<string> Confirmed { get; set; } = [];        // cars whose plate was read on their own page
    public Dictionary<string, CarDetails> Details { get; set; } = [];        // by car
    public bool Avatars { get; set; } = true;
    public bool ReadScreen { get; set; } = true;
    public bool AutoBolo { get; set; } = true;
    public bool AutoPanic { get; set; } = true;
    public string Triggers { get; set; } = "";
    public string Phrases { get; set; } = "";
    public string RadioTag { get; set; } = "[R]";
    public bool PoliceTalk { get; set; } = true;
    public bool PressEnter { get; set; } = true;
    public bool TalkBack { get; set; } = true;
    public ChatOpener Opener { get; set; } = ChatOpener.TThenSlash;

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true };

    /// A missing or broken file just means starting fresh.
    public static Settings Load(string path)
    {
        try
        {
            var read = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new();
            read.Cars ??= []; read.Waiting ??= []; read.FromGame ??= []; read.Confirmed ??= []; read.Details ??= []; read.Triggers ??= ""; read.Phrases ??= ""; read.RadioTag ??= "[R]";
            return read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var draft = path + ".new";                           // never leaves half a file behind
        File.WriteAllText(draft, JsonSerializer.Serialize(this, Readable));
        File.Move(draft, path, overwrite: true);
    }
}
