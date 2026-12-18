using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace VoiceChat;

/// Presses real keys, one at a time, slowly enough for a game to notice.
internal sealed class Typer
{
    private const ushort ShiftScan = 0x2A, EnterScan = 0x1C;
    private readonly BlockingCollection<Action> queue = [];

    /// Called from another thread when Windows didn't let a key through, or you left the game.
    public event Action<string>? Problem;

    public Typer() => new Thread(Work) { IsBackground = true, Name = "typer" }.Start();

    public void Send(string message, ChatOpener opener, bool enter) => Do(() => TypeOut(message, opener, enter));

    /// Clicks and single keys wait their turn here too, so nothing ever happens in the middle of a message.
    public void Do(Action job) => queue.Add(job);

    private void Work()
    {
        foreach (var job in queue.GetConsumingEnumerable())
        {
            try { job(); }
            catch (Stopped e) { Problem?.Invoke(e.Message); }
        }
    }

    public static void Tap(ushort scan) => Tap(Scan(scan));

    public static void Post(Native.MouseInput mouse) => Post(new Native.Input { Type = Native.Mouse, Data = new() { Mouse = mouse } });

    private sealed class Stopped(string why) : Exception(why);

    private static void TypeOut(string message, ChatOpener opener, bool enter)
    {
        // Everything goes to the window that's in front now. If that changes, the rest isn't typed into something else.
        nint game = Native.GetForegroundWindow(), layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(game, out _));
        void Press(char c)
        {
            if (Native.GetForegroundWindow() != game) throw new Stopped("You left the game, so it stopped typing.");
            Typer.Press(c, layout);
        }
        Press(opener == ChatOpener.Slash ? '/' : 't');
        Thread.Sleep(250);                                   // let the chat box open
        if (opener == ChatOpener.TThenSlash && !message.StartsWith('/'))
        {
            Press('/');                                      // T, then /, then the message
            Thread.Sleep(60);
        }
        foreach (char c in message) Press(c);
        if (!enter) return;
        Thread.Sleep(80);
        if (Native.GetForegroundWindow() == game) Tap(Scan(EnterScan));
    }

    private static void Press(char c, nint layout)
    {
        short found = Native.VkKeyScanEx(c, layout);
        int held = found >> 8;
        uint scan = found == -1 || held > 1 ? 0 : Native.MapVirtualKeyEx((uint)(found & 0xFF), 0, layout);
        if (scan == 0)                                       // this keyboard has no simple key for it
        {
            Tap(new Native.KeyInput { Scan = c, Flags = Native.Unicode });
            return;
        }
        bool capsLock = (Native.GetKeyState(0x14) & 1) != 0 && char.IsLetter(c);
        bool shift = (held == 1) != capsLock;
        if (shift) Post(Scan(ShiftScan), up: false);
        try { Tap(Scan((ushort)scan)); }
        finally { if (shift) Post(Scan(ShiftScan), up: true); }
    }

    private static Native.KeyInput Scan(ushort code) => new() { Scan = code, Flags = Native.ScanCode };

    private static void Tap(Native.KeyInput key)
    {
        Post(key, up: false);
        Thread.Sleep(18);
        Post(key, up: true);
        Thread.Sleep(12);
    }

    private static void Post(Native.KeyInput key, bool up)
    {
        if (up) key.Flags |= Native.KeyUp;
        Post(new Native.Input { Type = Native.Keyboard, Data = new() { Key = key } });
    }

    private static void Post(Native.Input input)
    {
        Native.Input[] one = [input];
        if (Native.SendInput(1, one, Marshal.SizeOf<Native.Input>()) != 1) throw new Stopped("Windows didn't let it type. Don't run the game as administrator.");
    }
}
