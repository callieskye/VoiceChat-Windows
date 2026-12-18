namespace VoiceChat;

/// One car on the list. Several cars can share a plate, so the car's name is part of who it is.
public sealed record Car(string Plate, string Vehicle = "")      // the name is empty when you saved the plate by voice
{
    public string Id => Key(Plate) + "|" + Vehicle.ToLowerInvariant().Keep(char.IsLetterOrDigit);

    /// Same plate with or without the dash.
    public static string Key(string plate) => plate.ToUpperInvariant().Keep(char.IsLetterOrDigit);

    /// Each plate once, in the same order.
    public static List<string> UniquePlates(IEnumerable<Car> cars) => cars.Select(c => c.Plate).DistinctBy(Key).ToList();

    private static readonly Dictionary<string, string> Spoken = new()
    {
        ["alpha"] = "A", ["alfa"] = "A", ["adam"] = "A", ["bravo"] = "B", ["boy"] = "B", ["bee"] = "B", ["charlie"] = "C", ["see"] = "C", ["sea"] = "C",
        ["delta"] = "D", ["david"] = "D", ["echo"] = "E", ["foxtrot"] = "F", ["golf"] = "G", ["hotel"] = "H", ["india"] = "I", ["juliet"] = "J",
        ["juliett"] = "J", ["jay"] = "J", ["kilo"] = "K", ["kay"] = "K", ["lima"] = "L", ["mike"] = "M", ["november"] = "N", ["oscar"] = "O",
        ["papa"] = "P", ["quebec"] = "Q", ["queue"] = "Q", ["romeo"] = "R", ["are"] = "R", ["sierra"] = "S", ["tango"] = "T", ["tea"] = "T",
        ["uniform"] = "U", ["you"] = "U", ["victor"] = "V", ["whiskey"] = "W", ["xray"] = "X", ["yankee"] = "Y", ["why"] = "Y", ["zulu"] = "Z",
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["to"] = "2", ["too"] = "2", ["three"] = "3", ["four"] = "4", ["for"] = "4", ["five"] = "5",
        ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["dash"] = "", ["space"] = "",
    };

    /// "ABC 123", "alpha bravo charlie one two three" -> "ABC123"
    public static string? ParsePlate(string s)
    {
        var joined = new string(s.ToLowerInvariant().Replace("x-ray", "xray").Replace("x ray", "xray").Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' ').ToArray());
        var plate = string.Concat(Text.Words(joined).Select(w => Spoken.GetValueOrDefault(w, w.ToUpperInvariant())));
        return plate.Length is >= 2 and <= 10 ? plate : null;
    }

    /// "ABC123" -> "A, B, C, 1, 2, 3" so the voice spells it out.
    public static string Spelled(string plate) => string.Join(", ", Key(plate).AsEnumerable());
}
