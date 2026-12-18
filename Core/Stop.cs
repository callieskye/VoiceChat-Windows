using static VoiceChat.Text;

namespace VoiceChat;

public enum StopKind { RunPlate, CheckBolo, CodeFour, MoreUnits, Fleeing, Custody, Clear }

/// Something you said during a traffic stop. `Plate` is only for "run plate", when you read it out.
public sealed record StopCommand(StopKind Kind, string? Plate = null);

/// Where you are.
public sealed record Place(string? Street = null, string? Heading = null)
{
    /// "northbound on Rockport Rd"
    public string? Words => (Heading, Street) switch
    {
        (null, null) => null,
        (null, _) => "on " + Street,
        (_, null) => Heading,
        _ => $"{Heading} on {Street}",
    };

    /// "[R] Traffic stop" -> "[R] Traffic stop, northbound on Rockport Rd"
    public string AddedTo(string message) => Words is { } words ? message + (Heading is null ? " " : ", ") + words.Keep(CanType) : message;
}

/// Is the car wanted? Your saved list can be old, so only the game's own list decides.
public enum Bolo { None, Check, Checking, Wanted, Clear }

/// A traffic stop that's going on right now.
public sealed class TrafficStop(string place)
{
    public DateTime Start { get; } = DateTime.Now;
    public string Place { get; set; } = place;               // "northbound on Rockport Rd", or "" when unknown
    public string? Plate { get; set; }
    public bool PlateFixed { get; set; }                     // you read it out, so the screen doesn't change it
    public string? Car { get; set; }
    public bool CarSure { get; set; }                        // only a name that's certain gets typed
    public Bolo Bolo { get; set; }
    public bool Fleeing { get; set; }
    public List<(DateTime Time, string Text)> Log { get; } = [];
}

public static class Stops
{
    /// The list on the panel.
    public static readonly (string Say, string What)[] Help =
    [
        ("Run plate", "is it wanted?"), ("Check BOLO", "checks again"), ("Code 4", "all good"), ("More units", "call for help"),
        ("Suspect fleeing", "they took off"), ("One in custody", "arrested"), ("Clear", "ends the stop"),
    ];

    public static StopCommand? Command(string heard)
    {
        var s = Replace(Commands.PlainWords(heard), @"^((dispatch|um+|uh+)\s+)+", "");
        if (Match(@"^(run|check|scan|read) ((the|that|this|a|his|her|their|license|my) )*(plates?|tags?)\b( numbers?\b)?", s) is { } run)
            return new(StopKind.RunPlate, Car.ParsePlate(run.After(s)));
        if (Has(@"^(check|look at|open) ((the|my|that|for) )*(car )?(bolos?|bollos?|polos?|bolo's|wanted)( list)?( again)?$", s)
            || Has(@"^(is (he|she|it|the car)|are they) (still )?wanted$", s)) return new(StopKind.CheckBolo);
        if (Has(@"^((we're|i'm|we are|i am|it's) )?(all )?(code|coat|cold) ?(4|four|for)$", s)) return new(StopKind.CodeFour);
        if (Has(@"^((i|we) )?((need|send|requesting|request|get) )?(me )?(a |some )?(more|another|additional|extra) (units?|officers?|cops?|backup)\b", s)) return new(StopKind.MoreUnits);
        const string gone = "(flee|fleeing|fled|flees|running|ran|taking off|took off|driving off|drove off|driving away|drove away|getting away|got away|on the run)";
        if (Has($@"^((the|my) )?(suspects?|driver|car|vehicle|he|she|they)( is| are| has)? {gone}\b", s)
            || Has($@"^(he's|she's|they're|suspect's|driver's) {gone}\b", s)) return new(StopKind.Fleeing);
        if (Has(@"^((i have|i got|we have|we got|got) )?(one|1|the suspect|suspect|the driver|driver)( is)? (in custody|arrested|under arrest|detained)$", s)) return new(StopKind.Custody);
        if (Has(@"^((i'm|we're|i am|we are) )?(all )?(clear|cleared|done|finished)( (from|of|with) (the |this |my )?(traffic )?stop)?$", s)
            || Has(@"^(clear|end|finish|cancel|close) (the |this |my )?(traffic )?stop$", s)
            || Has(@"^(the |this )?traffic stop (is )?(clear|cleared|over|done|finished|complete)$", s)) return new(StopKind.Clear);
        return null;
    }

    /// What goes in the chat. `here` is where you are now; the stop keeps where it began. Null when there's nothing to type.
    public static string? Message(StopCommand command, TrafficStop stop, Place here, string radioTag)
    {
        var at = stop.Place.Length == 0 ? "" : ", " + stop.Place;
        var now = here.Words is { } words ? ", " + words : at;
        var car = stop.CarSure && stop.Car is { } name ? ", " + name : "";
        var text = command.Kind switch
        {
            StopKind.RunPlate when stop.Plate is { } plate && stop.Bolo == Bolo.Wanted => $"Plate {plate} is wanted{car}",
            StopKind.CodeFour => "Code 4 on my traffic stop" + at,
            StopKind.MoreUnits => "Need more units at my traffic stop" + now,
            StopKind.Fleeing => "All units, suspect fleeing" + now + car + (stop.Plate is { } p ? ", plate " + p : ""),
            StopKind.Custody => "One in custody" + at,
            StopKind.Clear => "Clear from traffic stop, show me 10-8",
            _ => null,
        };
        return text is null ? null : (Commands.Tag(radioTag) + text).Keep(CanType);
    }

    /// The message that starts a stop, with the plate at the end.
    public static string WithPlate(string message, string? plate) => plate is null ? message : message + ", plate " + plate.Keep(CanType);

    /// The place in a message that starts a stop. Null when it isn't one.
    public static string? PlaceIn(string message) => Match(@"^(\[[^\]]*\] )?(Dispatch, )?traffic stop\b[, ]*", message)?.After(message);
}
