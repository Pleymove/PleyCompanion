// Sound outputs in Alt + Espace (« Changer de périphérique audio »): typing « sortie », « audio », « casque » or
// « haut-parleurs » lists the active outputs, the current one first; typing a device's name finds it. Enter makes it
// the default output for every use. Listing the devices asks Windows (a few milliseconds of COM calls), so this is a
// slow provider (AsyncLauncherProviders.cs): it is asked after a short pause, off the UI thread.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.SystemCommands;

public sealed class AudioOutputsLauncherProvider : IAsyncLauncherProvider
{
    public const string ProviderId = "audio";
    public const string CategoryName = "Sortie audio";
    public const string Prefix = "audio:";

    /// <summary>What « Changer de périphérique audio » types to list the outputs.</summary>
    public const string ListQuery = "sortie audio";

    /// <summary>Words that list every output (written without accents).</summary>
    public static readonly IReadOnlyList<string> ListWords =
    [
        "sortie", "sortie audio", "audio", "peripherique audio", "haut-parleurs", "haut-parleur", "haut parleurs", "casque",
        "enceinte", "enceintes", "ecouteurs", "speakers", "headphones", "output", "audio output",
    ];

    private readonly ISystemControl control;
    private readonly Action<string>? log;

    public AudioOutputsLauncherProvider(ISystemControl control, Action<string>? log = null)
    {
        this.control = control;
        this.log = log;
    }

    public string Id => ProviderId;

    public int Order => 10;

    public int MinimumQueryLength => 3;

    public TimeSpan Debounce => TimeSpan.FromMilliseconds(60);

    public Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var term = SystemCommandsLauncherProvider.Fold(query.Trimmed);
        var listing = IsListing(term);
        IReadOnlyList<AudioOutputDevice> devices = control.AudioOutputs();
        cancellation.ThrowIfCancellationRequested();
        var rows = new List<LauncherItem>();
        var position = 0;
        foreach (var device in devices.OrderByDescending(device => device.IsDefault))
        {
            position++;
            var score = listing ? Math.Max(20, 80 - position) : LauncherSearch.Score(device.Name, term);
            // A device's name is matched only by real matches, never by scattered letters.
            if (!listing && score < 70) continue;
            rows.Add(Row(device, score));
        }
        return Task.FromResult<IReadOnlyList<LauncherItem>>(rows);
    }

    public Task<LauncherItem?> FindAsync(string id, CancellationToken cancellation)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<LauncherItem?>(null);
        var deviceId = id[Prefix.Length..];
        var device = control.AudioOutputs().FirstOrDefault(candidate => candidate.Id == deviceId);
        return Task.FromResult(device is null ? null : (LauncherItem?)Row(device, 50));
    }

    /// <summary>True when the words ask for the list of outputs (« sortie », « casque », « audio output »).</summary>
    public static bool IsListing(string foldedTerm)
    {
        if (foldedTerm.Length < 3) return false;
        return ListWords.Any(word => word.StartsWith(foldedTerm, StringComparison.Ordinal) || foldedTerm == word ||
            (foldedTerm.StartsWith(word + " ", StringComparison.Ordinal) && word.Length >= 5));
    }

    private LauncherItem Row(AudioOutputDevice device, int score) =>
        new(Prefix + device.Id, device.Name, device.IsDefault ? "Sortie audio actuelle" : "Sortie audio", device.IsDefault ? "" : "",
            CategoryName, score,
            new LauncherAction("Utiliser cette sortie", invocation =>
            {
                bool done;
                try { done = control.SetDefaultAudioOutput(device.Id); }
                catch (Exception error)
                {
                    log?.Invoke($"audio output change failed: {error.GetType().Name}: {error.Message}");
                    done = false;
                }
                invocation.Notify(done ? $"Sortie audio : {device.Name}." : "Windows n’a pas accepté ce changement de sortie.");
            }, KeepOpen: true) { Glyph = "" },
            new LauncherAction("Ouvrir les paramètres du son", _ => control.OpenSettingsPage("ms-settings:sound")));
}
