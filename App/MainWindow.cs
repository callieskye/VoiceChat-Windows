using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VoiceChat;

/// The app's window, and everything the brain needs from Windows.
internal sealed class MainWindow : Window, IHost
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceChat");
    private static readonly string SettingsFile = Path.Combine(Folder, "settings.json");

    private readonly Settings settings = Settings.Load(SettingsFile);
    private readonly Brain brain;
    private readonly Listener listener = new();
    private readonly Voice voice = new();
    private readonly Typer typer = new();
    private readonly Game game;
    private readonly Log log = new(Path.Combine(Folder, "log.txt"));
    private readonly Banner banner = new();
    private readonly Overlay platesPopup = new(Corner.Right), stopPopup = new(Corner.Left);

    private readonly Button start = new() { Padding = new Thickness(18, 6, 18, 6), IsDefault = true };
    private readonly TextBlock state = new() { FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = Small(), heard = Small(), sent = Small();
    private readonly ProgressBar loudness = new() { Height = 6, Maximum = 100, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel plates = new();
    private readonly Button endStop = new() { Content = "End traffic stop", Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left };

    public MainWindow()
    {
        brain = new Brain(settings, this, game = new Game(typer), log.Write);
        Title = "VoiceChat";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.CanMinimize;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Layout() };

        start.Click += (_, _) => Toggle();
        endStop.Click += (_, _) => brain.EndStop();
        listener.Hearing += brain.Hearing;
        listener.Heard += brain.Handle;
        listener.Failed += brain.Stopped;
        listener.Loudness += level => loudness.Value = level;
        voice.Talking += talking => listener.Muted = talking;
        typer.Problem += why => Dispatcher.BeginInvoke(() => Show("NOT TYPED", why, Mood.Problem, 4));
        Changed();
        Loaded += (_, _) =>
        {
            Show("VOICECHAT", "Press Start, then say “dispatch”.", Mood.Hearing, 10);
            brain.Watch();
        };
    }

    private void Toggle()
    {
        if (listener.Running)
        {
            voice.Hush();
            listener.Stop();
            brain.Stopped();
            return;
        }
        try
        {
            listener.Start(brain.CommandWords, Commands.ParsePhrases(settings.Phrases));
            brain.Started();
        }
        catch (InvalidOperationException e) { brain.Stopped(e.Message); }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        listener.Dispose();
        voice.Dispose();
        Save();
        base.OnClosing(e);
    }

    private void Save()
    {
        try { settings.Save(SettingsFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Couldn't save your settings: " + e.Message; }
    }

    // For the brain

    public void Show(string title, string text, Mood mood, double seconds) => banner.Show(title, text, mood, seconds);
    public void Rest(string title, string text) => banner.Rest(title, text);
    public void EndRest() => banner.EndRest();
    void IHost.Hide() => banner.Hide();
    public void Say(string text) => voice.Say(text);
    public void Type(string message) => typer.Send(message, settings.Opener, settings.PressEnter);
    public string? SavePicture(Picture picture, string name) => Pictures.Save(picture, name);
    public Task<string?> SaveAvatar(RecordPage page, string name) => Pictures.SaveAvatar(page, name);
    public bool AppInFront => Native.OwnWindowInFront;

    private string? savedPlates;
    public void Changed()
    {
        start.Content = listener.Running ? "Stop" : "Start";
        state.Text = listener.Running ? "Listening" : "Off";
        state.Foreground = listener.Running ? Brushes.Green : Brushes.Gray;
        if (!listener.Running) loudness.Value = 0;
        status.Text = brain.Status;
        heard.Text = "Heard: " + (brain.Heard.Length == 0 ? "–" : brain.Heard);
        sent.Text = "Typed: " + (brain.Sent.Length == 0 ? "–" : brain.Sent);
        endStop.Visibility = brain.Stop is null ? Visibility.Collapsed : Visibility.Visible;
        stopPopup.Present(Looks.StopPanel(brain.Stop));

        // This also runs for every word you say: only touch the plates when they changed.
        var now = string.Join('\n', brain.Numbered.Select(c => c.Id)) + "\n\n" + string.Join('\n', brain.Shown.Select(c => c.Id))
            + "\n\n" + string.Join('\n', brain.Numbered.Select(c => brain.Details(c) is { } d ? $"{d.Color} {d.Suspect} {d.Sharp} {d.Car} {d.CarSpan}" : "-"));
        if (now == savedPlates) return;
        bool first = savedPlates is null;
        savedPlates = now;
        platesPopup.Present(Looks.Plates(brain.Shown, brain.Details));
        ListPlates();
        if (!first) Save();
    }

    // What the window looks like

    private static TextBlock Small(string text = "") => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) };

    private StackPanel Layout()
    {
        DockPanel.SetDock(start, Dock.Right);
        var all = new StackPanel { Margin = new Thickness(20) };
        void Add(params UIElement[] parts) { foreach (var part in parts) all.Children.Add(part); }
        void Line() => Add(new Separator { Margin = new Thickness(0, 12, 0, 8) });

        Add(new DockPanel { Children = { start, state } }, loudness, status);
        Line();
        Add(heard, sent);
        Line();
        Add(Box("Extra command words (optional)", settings.Triggers, v => settings.Triggers = v),
            Small("“Dispatch” always works. Separate extras with commas. Press Stop and Start after changing them."),
            Box("Your own dispatch phrases (optional)", settings.Phrases, v => settings.Phrases = v),
            Small("Only known commands get typed: duty, 10-codes, en route, on scene, backup, copy that, traffic stop and BOLO 1, 2, 3. Add more with commas, like: shots fired"),
            Box("“Dispatch” becomes", settings.RadioTag, v => settings.RadioTag = v));
        var opener = new ComboBox { ItemsSource = new[] { "T, then /", "T only", "/ only" }, SelectedIndex = (int)settings.Opener, Margin = new Thickness(0, 4, 0, 4) };
        opener.SelectionChanged += (_, _) => { settings.Opener = (ChatOpener)opener.SelectedIndex; Save(); };
        Add(Heading("Open chat with"), opener,
            Tick("Police radio talk (10-8, 10-4…)", settings.PoliceTalk, v => settings.PoliceTalk = v),
            Tick("Press Enter to send", settings.PressEnter, v => settings.PressEnter = v),
            Tick("Read it back out loud", settings.TalkBack, v => settings.TalkBack = v));
        Line();
        Add(Heading("In the game"),
            Tick("Read the game's screen (BOLO list, plates, streets)", settings.ReadScreen, v => settings.ReadScreen = v),
            Tick("Check if a stopped car is still wanted by itself (presses 0)", settings.AutoBolo, v => settings.AutoBolo = v),
            Tick("Hit PANIC on the radio when I die (presses Y)", settings.AutoPanic, v => settings.AutoPanic = v),
            Tick("Get the suspect's picture from Roblox", settings.Avatars, v => settings.Avatars = v),
            Small("This one asks Roblox for the avatar, with the username on the car's page. No login, and the name isn't saved."),
            Small(Game.CanRead ? "Pictures of the game stay on this PC. Only the cars and suspects are kept, in Pictures\\VoiceChat Suspects." : "Windows can't read text in English yet. Add English (United States) in Settings > Time & language > Language, then open VoiceChat again."));
        Line();
        Add(endStop, plates);
        return all;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) };

    private StackPanel Box(string title, string value, Action<string> set)
    {
        var box = new TextBox { Text = value, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 0) };
        box.TextChanged += (_, _) => set(box.Text);
        box.LostKeyboardFocus += (_, _) => Save();
        return new StackPanel { Children = { Heading(title), box } };
    }

    private CheckBox Tick(string title, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = title, IsChecked = value, Margin = new Thickness(0, 6, 0, 0) };
        box.Click += (_, _) => { set(box.IsChecked == true); Save(); };
        return box;
    }

    private void ListPlates()
    {
        plates.Children.Clear();
        plates.Children.Add(Heading("Saved plates"));
        var cars = brain.Numbered;
        if (cars.Count == 0) { plates.Children.Add(Small("None yet. Say “save plate” and the number.")); return; }
        foreach (var (place, car) in cars.Index())
        {
            var delete = new Button { Content = "Delete", Padding = new Thickness(8, 2, 8, 2) };
            delete.Click += (_, _) => brain.Delete(car);
            DockPanel.SetDock(delete, Dock.Right);
            plates.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { delete, new TextBlock { Text = $"{place + 1}.  {car.Plate}  {brain.Details(car)?.Color} {car.Vehicle}", VerticalAlignment = VerticalAlignment.Center } } });
        }
        var clear = new Button { Content = "Clear all", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        clear.Click += (_, _) => brain.ClearPlates();
        plates.Children.Add(clear);
    }
}
