using System.IO;

namespace VoiceChat;

/// What the app read and did: words and timings only, never pictures. Starts over each time the app opens.
internal sealed class Log(string path)
{
    private const int Most = 2_000_000;
    private readonly Lock one = new();
    private StreamWriter? file;
    private int size;
    private bool off;

    public void Write(string text)
    {
        lock (one)
        {
            if (off) return;
            try
            {
                if (file is null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    file = new StreamWriter(path) { AutoFlush = true };
                }
                file.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
                off = (size += text.Length + 14) > Most;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { off = true; }
        }
    }
}
