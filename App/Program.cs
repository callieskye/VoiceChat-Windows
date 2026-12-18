using System.IO;
using System.Windows;

namespace VoiceChat;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var only = new Mutex(true, "VoiceChat.OnlyOne", out bool first);
        if (!first)                                          // two of them would type everything twice
        {
            MessageBox.Show("VoiceChat is already open.", "VoiceChat");
            return;
        }
        _ = Native.timeBeginPeriod(1);                       // without this, Windows stretches every short wait
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            // So a friend can send us what went wrong.
            var log = Path.Combine(Path.GetTempPath(), "VoiceChat-error.txt");
            try { File.WriteAllText(log, e.Exception.ToString()); } catch (IOException) { }
            MessageBox.Show($"Something went wrong: {e.Exception.Message}\n\nDetails are in {log}", "VoiceChat");
            e.Handled = true;
            app.Shutdown(1);
        };
        var window = new MainWindow();
        app.MainWindow = window;                             // the popups are windows too, and were made first
        app.Run(window);
    }
}
