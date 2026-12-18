using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceChat;

internal enum Corner { Top, Left, Right }

/// A small panel over the game. Clicks go through it and it never takes the keyboard.
internal sealed class Overlay : Window
{
    private const double Gap = 24;
    private readonly Corner spot;

    public Overlay(Corner spot)
    {
        this.spot = spot;
        Title = "VoiceChat overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        SizeChanged += (_, _) => Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int style = -20;
        const nint clicksGoThrough = 0x20, noTaskbar = 0x80, neverActive = 0x08000000;
        var window = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(window, style, Native.GetWindowLongPtr(window, style) | clicksGoThrough | noTaskbar | neverActive);
        // The app reads the game's screen: its own popups must not be in that picture. They're not in screenshots or recordings either.
        Native.SetWindowDisplayAffinity(window, 0x11);
    }

    /// Null hides it.
    public void Present(UIElement? content)
    {
        if (content is null) { Hide(); return; }
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(209, 0, 0, 0)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 12, 16, 12),
            Child = content,
        };
        Show();
        Topmost = false;                                     // back above the game, if it came forward
        Topmost = true;
    }

    private void Place()
    {
        var screen = SystemParameters.WorkArea;
        Left = spot switch { Corner.Left => screen.Left + Gap, Corner.Right => screen.Right - ActualWidth - Gap, _ => screen.Left + (screen.Width - ActualWidth) / 2 };
        Top = spot switch
        {
            Corner.Left => screen.Top + screen.Height * 0.22,
            Corner.Right => Math.Max(screen.Top + Gap, Math.Min(screen.Top + (screen.Height - ActualHeight) / 2, screen.Bottom - screen.Height * 0.25 - ActualHeight)),
            _ => screen.Top + Gap,
        };
    }
}

/// The banner at the top. One that rests comes back whenever nothing else is showing.
internal sealed class Banner
{
    private readonly Overlay overlay = new(Corner.Top);
    private readonly DispatcherTimer timer = new();
    private (string Title, string Text)? resting;

    public Banner() => timer.Tick += (_, _) => Hide();

    public void Show(string title, string text, Mood mood, double seconds)
    {
        overlay.Present(Looks.Banner(title, text, mood));
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.Start();
    }

    public void Rest(string title, string text) { resting = (title, text); Hide(); }
    public void EndRest() => resting = null;

    public void Hide()
    {
        timer.Stop();
        overlay.Present(resting is { } r ? Looks.Banner(r.Title, r.Text, Mood.Hearing) : null);
    }
}

/// What the popups look like.
internal static class Looks
{
    private static SolidColorBrush Paint(byte r, byte g, byte b) { var p = new SolidColorBrush(Color.FromRgb(r, g, b)); p.Freeze(); return p; }
    private static readonly Brush Blue = Paint(64, 156, 255), Green = Paint(60, 210, 100), Orange = Paint(255, 159, 10), Yellow = Paint(255, 204, 0),
        Red = Paint(255, 69, 58), Soft = Paint(190, 190, 190), PlateBlue = Paint(20, 64, 148), PlateWhite = Paint(247, 247, 247), Ink = Paint(15, 15, 15),
        Gray = Paint(150, 150, 150), Sky = Paint(126, 172, 194), Night = Paint(20, 26, 41), PhotoBack = Paint(204, 204, 204);

    internal static TextBlock Words(string text, double size, Brush? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Brushes.White, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    private static StackPanel Stack(Orientation way, double gap, params UIElement?[] parts)
    {
        var stack = new StackPanel { Orientation = way };
        foreach (var part in parts.OfType<FrameworkElement>())
        {
            if (stack.Children.Count > 0) part.Margin = way == Orientation.Vertical ? new Thickness(0, gap, 0, 0) : new Thickness(gap, 0, 0, 0);
            stack.Children.Add(part);
        }
        return stack;
    }

    private static Border Badge(string text, Brush color) => new()
    {
        Background = color, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center,
        Child = Words(text, 13, Ink, bold: true),
    };

    public static UIElement Banner(string title, string text, Mood mood)
    {
        var color = mood switch { Mood.Hearing => Blue, Mood.Done => Green, _ => Orange };
        var stack = Stack(Orientation.Vertical, 2, Words(title, 12, color, bold: true), Words(text, 19, bold: true));
        stack.Width = 428;
        return stack;
    }

    /// Looks like the plates on the cars in the game, so the two are easy to compare.
    private static Border Plate(string plate, double height)
    {
        var strip = new Border
        {
            Background = PlateBlue, Height = height * 0.22,
            Child = new Border { Background = Orange, Width = height * 0.2, Height = height * 0.12, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, height * 0.14, 0) },
        };
        DockPanel.SetDock(strip, Dock.Top);
        var letters = new Viewbox
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(height * 0.1, 0, height * 0.1, 0),
            Child = new TextBlock { Text = plate, FontFamily = new FontFamily("Arial"), FontWeight = FontWeights.Bold, FontSize = height * 0.6, Foreground = Ink },
        };
        return new Border
        {
            Width = height * 2.75, Height = height, Background = PlateWhite, CornerRadius = new CornerRadius(3), BorderBrush = Soft, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, Child = new DockPanel { Children = { strip, letters } },
        };
    }

    /// Every row has the same boxes: the suspect on the left; the plate, the car's name and the car on the right.
    public static UIElement? Plates(List<Car> cars, Func<Car, CarDetails?> details)
    {
        if (cars.Count == 0) return null;
        var top = cars.Take(10).Select(c => (Car: c, More: details(c))).ToList();
        bool pictures = top.Any(t => t.More?.Suspect is not null || t.More?.Car is not null);
        // Big pictures, but smaller ones when a long list wouldn't fit on the screen.
        double tall = Math.Clamp((SystemParameters.WorkArea.Height * 0.75 - 70) / top.Count - 6, 60, 154);
        double plate = pictures ? Math.Clamp(tall * 0.29, 22, 44) : 40, wide = 33 + plate * 2.75;
        var rows = new List<UIElement?> { Words("SAVED PLATES", 12, Yellow, bold: true) };
        foreach (var (place, (car, more)) in top.Index())
        {
            var number = Badge($"{place + 1}", Yellow);      // say "BOLO 1" for this one
            number.Width = 26;
            number.Padding = new Thickness(0, 2, 0, 2);
            ((TextBlock)number.Child).TextAlignment = TextAlignment.Center;
            var name = OneLine(car.Vehicle, 11, Soft);
            (name.Width, name.Height) = (wide, 14);
            var right = Stack(Orientation.Vertical, 3, Stack(Orientation.Horizontal, 7, number, Plate(car.Plate, plate)),
                pictures || car.Vehicle.Length > 0 ? name : null, pictures ? CarBox(more, wide, Math.Max(18, tall - plate - 20)) : null);
            rows.Add(pictures ? Stack(Orientation.Horizontal, 10, Suspect(more, tall), right) : right);
        }
        if (cars.Count > 10) rows.Add(Words($"+{cars.Count - 10} more", 12, Soft));
        return Stack(Orientation.Vertical, 6, [.. rows]);
    }

    /// Shrinks to fit instead of wrapping.
    private static Viewbox OneLine(string text, double size, Brush color, bool bold = false) => new()
    {
        Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock { Text = text, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal },
    };

    private static Image? Photo(string? path, Thickness margin)
    {
        if (Pictures.Load(path) is not { } image) return null;
        var photo = new Image { Source = image, Stretch = Stretch.Uniform, Margin = margin };
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
        return photo;
    }

    private static TextBlock Missing(double size, Brush color) => new() { Text = "?", FontSize = size, FontWeight = FontWeights.Bold, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    private static Border Suspect(CarDetails? more, double tall) => new()
    {
        Width = tall * 0.62, Height = tall, CornerRadius = new CornerRadius(6), Background = PhotoBack,
        Child = (UIElement?)Photo(more?.Suspect, new Thickness(4)) ?? Missing(tall * 0.35, Gray),
    };

    /// The car on the game's light blue, with its colour in the same size letters on every row.
    private static Border CarBox(CarDetails? more, double wide, double height)
    {
        double strip = Math.Clamp(height * 0.25, 12, 19);
        var color = OneLine(more?.Color is { Length: > 0 } known ? known : "Not checked yet", strip * 0.72, more?.Color is { Length: > 0 } ? Brushes.White : Soft, bold: true);
        color.HorizontalAlignment = HorizontalAlignment.Center;
        var bottom = new Border { Background = Night, Height = strip, CornerRadius = new CornerRadius(0, 0, 6, 6), Padding = new Thickness(4, 0, 4, 0), Child = color };
        DockPanel.SetDock(bottom, Dock.Bottom);
        var car = new Border { Background = Sky, CornerRadius = new CornerRadius(6, 6, 0, 0), Child = (UIElement?)Photo(more?.Car, new Thickness(2, 0, 2, 0)) ?? Missing((height - strip) * 0.5, Brushes.White) };
        return new Border { Width = wide, Height = height, Child = new DockPanel { Children = { bottom, car } } };
    }

    public static UIElement? StopPanel(TrafficStop? stop)
    {
        if (stop is null) return null;
        var rows = new List<UIElement?>
        {
            Words(stop.Fleeing ? "SUSPECT FLEEING" : "TRAFFIC STOP ACTIVE", 15, stop.Fleeing ? Red : Green, bold: true),
            stop.Place.Length == 0 ? null : Words(Phrase.Capital(stop.Place), 13),
            stop.Plate is { } plate ? Plate(plate, 44) : Words("No plate yet", 18, Soft, bold: true),
            stop.Car is { } car ? Words(car, 13) : null,
            stop.Bolo switch
            {
                Bolo.Check => Words("On your saved list, but that can be old. Say “check BOLO”.", 11, Orange),
                Bolo.Checking => Words("Checking the game's list…", 13, Blue, bold: true),
                Bolo.Wanted => Words("WANTED", 18, Red, bold: true),
                Bolo.Clear => Words("Not wanted", 15, Green, bold: true),
                _ => null,
            },
        };
        rows.AddRange(stop.Log.TakeLast(5).Select(line => Words($"{line.Time:t}  {line.Text}", 11, Soft)));
        rows.Add(Words("YOU CAN SAY", 12, Yellow, bold: true));
        rows.AddRange(Stops.Help.Select(h => Stack(Orientation.Horizontal, 8, Words($"“{h.Say}”", 13, bold: true), Words(h.What, 11, Soft))));
        var panel = Stack(Orientation.Vertical, 6, [.. rows]);
        panel.Width = 262;
        return panel;
    }
}
