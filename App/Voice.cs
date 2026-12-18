using System.Speech.Synthesis;

namespace VoiceChat;

/// Reads things out loud and reports when it starts and stops, so the mic can ignore it.
internal sealed class Voice : IDisposable
{
    public event Action<bool>? Talking;
    private readonly SpeechSynthesizer? synth;
    private Prompt? current;

    public Voice()
    {
        try
        {
            synth = new SpeechSynthesizer();
            synth.SetOutputToDefaultAudioDevice();
            synth.SpeakCompleted += (_, e) =>
            {
                if (e.Prompt != current) return;             // a newer one took over
                current = null;
                Talking?.Invoke(false);
            };
        }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException) { synth = null; }      // no speakers or no voice: stay quiet
    }

    public void Say(string text)
    {
        if (synth is null) return;
        synth.SpeakAsyncCancelAll();
        current = new Prompt(text);
        Talking?.Invoke(true);
        synth.SpeakAsync(current);
    }

    public void Hush()
    {
        current = null;
        synth?.SpeakAsyncCancelAll();
        Talking?.Invoke(false);
    }

    public void Dispose() => synth?.Dispose();
}
