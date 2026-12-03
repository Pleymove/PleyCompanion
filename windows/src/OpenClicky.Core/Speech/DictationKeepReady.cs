// Parakeet kept in memory between takes (shell.json "dictationKeepReady"). By default the model loads when Ctrl + Win
// is pressed and its helper ends after three quiet minutes, so the first take after a pause waits for the load (about
// 2.5 s for Ultra on the CI runner) unless the take outlasts it. "always" loads it a few seconds after start-up and
// touches it every two minutes, at the cost of the model's memory for as long as the app runs. Low memory still frees
// it; it then waits for the next take before it is kept again.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech;

public enum DictationKeepReady
{
    /// <summary>Loaded when a take starts, freed after the helper's quiet spell (0.12.x behaviour).</summary>
    OnTake,
    /// <summary>Loaded at start-up and kept.</summary>
    Always,
}

public static class DictationKeepReadyChoices
{
    public static DictationKeepReady FromStored(string? stored) =>
        string.Equals(stored?.Trim(), "always", StringComparison.OrdinalIgnoreCase) ? DictationKeepReady.Always : DictationKeepReady.OnTake;

    public static string? StoredValue(DictationKeepReady choice) => choice == DictationKeepReady.Always ? "always" : null;

    public static DictationKeepReady Current() => FromStored(OpenClickyConfiguration.Settings.DictationKeepReady);
}

/// <summary>Touches the selected Parakeet model on a timer while "always" is chosen.</summary>
public sealed class DictationKeeper : IDisposable
{
    /// <summary>Well inside the helper's 180 s quiet spell.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(120);
    /// <summary>Start-up first: the window, the hook and the island come before a model load.</summary>
    public static readonly TimeSpan FirstLoadAfter = TimeSpan.FromSeconds(8);

    private readonly Func<DictationKeepReady> choice;
    private readonly Func<ParakeetDictation?> model;
    private readonly Timer timer;

    public DictationKeeper(Func<DictationKeepReady>? choice = null, Func<ParakeetDictation?>? model = null)
    {
        this.choice = choice ?? DictationKeepReadyChoices.Current;
        this.model = model ?? (() => ParakeetDictation.Current);
        timer = new Timer(_ => Tick(), null, FirstLoadAfter, TouchEvery);
    }

    /// <summary>One pass: when "always" is chosen and the selected model is downloaded, load it or keep it loaded.</summary>
    public void Tick()
    {
        try
        {
            if (choice() != DictationKeepReady.Always) return;
            if (model() is not { IsModelInstalled: true } parakeet) return;
            parakeet.KeepReady();
        }
        catch (Exception error)
        {
            AppLog.Write($"dictation keep-ready: {error.GetType().Name}");
        }
    }

    public void Dispose() => timer.Dispose();
}
