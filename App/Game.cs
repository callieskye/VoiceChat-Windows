using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace VoiceChat;

/// The Roblox window: pictures of it, the text in them, and the keys and mouse. Only works while it's in front.
internal sealed class Game(Typer typer) : IGame
{
    // The window in front

    private nint checkedWindow;
    private bool checkedIsGame;
    private readonly Lock one = new();

    private nint Window
    {
        get
        {
            var window = Native.GetForegroundWindow();
            lock (one)
            {
                if (window == checkedWindow) return checkedIsGame ? window : 0;
                checkedWindow = window;
                checkedIsGame = false;
                _ = Native.GetWindowThreadProcessId(window, out uint id);
                try
                {
                    using var process = Process.GetProcessById((int)id);
                    checkedIsGame = process.ProcessName.StartsWith("RobloxPlayer", StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }      // it just closed
                return checkedIsGame ? window : 0;
            }
        }
    }

    /// The inside of the window, on the screen.
    private Native.Rect? Inside()
    {
        var window = Window;
        var corner = new Native.Point();
        if (window == 0 || !Native.GetClientRect(window, out var r) || !Native.ClientToScreen(window, ref corner) || r.Right < 1 || r.Bottom < 1) return null;
        return new() { Left = corner.X, Top = corner.Y, Right = corner.X + r.Right, Bottom = corner.Y + r.Bottom };
    }

    public bool InFront => Window != 0;
    public (int W, int H)? Size => Inside() is { } r ? (r.Right - r.Left, r.Bottom - r.Top) : null;
    public double Scale => Window is not 0 and var w && Native.GetDpiForWindow(w) is > 0 and var dpi ? dpi / 96.0 : 1;

    // Looking

    public Picture? Look(Box? area = null)
    {
        if (Inside() is not { } r) return null;
        var whole = new Box(0, 0, r.Right - r.Left, r.Bottom - r.Top);
        var a = (area ?? whole).Whole().Within(whole);
        int w = (int)a.W, h = (int)a.H, x = (int)a.X, y = (int)a.Y;
        if (w < 1 || h < 1) return null;
        nint screen = Native.GetDC(0), memory = Native.CreateCompatibleDC(screen), bitmap = 0, old = 0;
        try
        {
            var info = new Native.BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };      // minus: top row first
            bitmap = Native.CreateDIBSection(memory, info, 0, out nint bits, 0, 0);
            if (bitmap == 0) return null;
            old = Native.SelectObject(memory, bitmap);
            const uint copy = 0x00CC0020;
            if (!Native.BitBlt(memory, 0, 0, w, h, screen, r.Left + x, r.Top + y, copy)) return null;
            var bytes = new byte[w * h * 4];
            Marshal.Copy(bits, bytes, 0, bytes.Length);
            return new(w, h, bytes, x, y);
        }
        finally
        {
            if (old != 0) Native.SelectObject(memory, old);
            if (bitmap != 0) Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            _ = Native.ReleaseDC(0, screen);
        }
    }

    // Reading, with the text reader that's built into Windows

    private static readonly Language? English = OcrEngine.AvailableRecognizerLanguages.OrderBy(l => l.LanguageTag == "en-US" ? 0 : 1)
        .FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    public static bool CanRead => English is not null;
    private static readonly ConcurrentBag<OcrEngine> Readers = [];           // one for each picture being read at the same time

    public List<ScreenText> Read(Picture picture, Zoom zoom) =>
        CanRead ? Reading.Read(picture, zoom, (int)OcrEngine.MaxImageDimension, Words) : [];

    private static IEnumerable<IReadOnlyList<(string, Box)>> Words(Picture p)
    {
        if (!Readers.TryTake(out var reader)) reader = OcrEngine.TryCreateFromLanguage(English);
        if (reader is null) return [];
        try
        {
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(p.Bytes.AsBuffer(), BitmapPixelFormat.Bgra8, p.W, p.H, BitmapAlphaMode.Premultiplied);
            var found = reader.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();
            return found.Lines.Select(l => (IReadOnlyList<(string, Box)>)l.Words.Select(w =>
                (w.Text, new Box(w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height))).ToList()).ToList();
        }
        finally { Readers.Add(reader); }
    }

    // Keys and mouse. Each step lasts about two frames, so the game sees it.

    public void Press(GameKey key) => typer.Do(() => { if (InFront) Typer.Tap(key == GameKey.Zero ? (ushort)0x0B : (ushort)0x15); });

    public void MoveMouse(Spot at) => typer.Do(() => Move(at));

    public void QuickClick(Spot at, bool ready = false) => typer.Do(() =>
    {
        if (!ready) { Move(at with { X = at.X - 3 }); Thread.Sleep(17); }    // a small wiggle, or the game may not notice the mouse arriving
        if (!Move(at)) return;
        Thread.Sleep(ready ? 17 : 34);
        Typer.Post(new Native.MouseInput { Flags = Native.LeftDown });
        Thread.Sleep(34);
        Typer.Post(new Native.MouseInput { Flags = Native.LeftUp });
    });

    public void Click(Spot at) => typer.Do(() => There(at, () =>
    {
        Typer.Post(new Native.MouseInput { Flags = Native.LeftDown });
        Thread.Sleep(50);
        Typer.Post(new Native.MouseInput { Flags = Native.LeftUp });
        Thread.Sleep(50);
    }));

    public void Scroll(Spot at, int lines) => typer.Do(() => There(at, () =>
    {
        for (int i = 0; i < Math.Abs(lines) && InFront; i++)
        {
            Typer.Post(new Native.MouseInput { Flags = Native.Wheel, Data = unchecked((uint)(lines > 0 ? 120 : -120)) });
            Thread.Sleep(30);
        }
    }));

    /// Goes there, does it, and puts the mouse back.
    private void There(Spot at, Action act)
    {
        var before = Mouse;
        Move(at with { X = at.X - 3 });
        Thread.Sleep(40);
        if (!Move(at)) return;
        Thread.Sleep(60);
        act();
        Thread.Sleep(60);
        if (before is { } b) Move(b);
    }

    /// False when the game isn't in front, so nothing else ever gets clicked.
    private bool Move(Spot at)
    {
        if (Inside() is not { } r) return false;
        // Windows counts the mouse over all screens together, from 0 to 65535.
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), wide = Native.GetSystemMetrics(78), tall = Native.GetSystemMetrics(79);
        double x = Math.Clamp(r.Left + at.X, r.Left, r.Right - 1), y = Math.Clamp(r.Top + at.Y, r.Top, r.Bottom - 1);
        Typer.Post(new Native.MouseInput
        {
            X = (int)Math.Ceiling((x - left) * 65536 / wide), Y = (int)Math.Ceiling((y - top) * 65536 / tall),
            Flags = Native.Move | Native.Absolute | Native.WholeDesk,
        });
        return true;
    }

    public Spot? Mouse => Inside() is { } r && Native.GetCursorPos(out var p) ? new(p.X - r.Left, p.Y - r.Top) : null;

    public Task Finished()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        typer.Do(done.SetResult);
        return done.Task;
    }

    /// W A S D, Q, E, space, shift, the arrows and both mouse buttons.
    private static readonly int[] Hands = [0x57, 0x41, 0x53, 0x44, 0x51, 0x45, 0x20, 0x10, 0x25, 0x26, 0x27, 0x28, 0x01, 0x02];
    public bool HandsBusy => Hands.Any(k => Native.GetAsyncKeyState(k) < 0);
}
