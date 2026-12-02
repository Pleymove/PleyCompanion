// System commands in Alt + Espace (Mission 4): session, Windows settings pages, usual folders, volume, mute, sound
// output and « Informations système ». Rows show when what is typed matches a title or a search word; « sys » alone
// lists them all, « sys wifi » searches only among them. « vol 40 » (or « volume 40 », « son 40 ») sets the volume.
//
// Search is in memory (the catalog is fixed). Running a command calls ISystemControl after the launcher has hidden;
// sensitive commands (sleep, sign out, restart, shut down, empty the recycle bin) carry the launcher's question.
// Volume steps and mute keep the launcher open and say the new level in its status line.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.SystemCommands;

public sealed partial class SystemCommandsLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "system";

    /// <summary>The keywords that list the system commands only (« sys wifi »).</summary>
    public static readonly IReadOnlySet<string> ScopeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "sys", "systeme", "système", "system",
    };

    public const int VolumeStep = 10;

    private readonly ISystemControl control;
    private readonly Action<string>? log;
    private readonly Func<Action, Task> background;

    /// <param name="background">
    /// Runs the commands that can take seconds (emptying the recycle bin, going to sleep) off the UI thread (Task.Run);
    /// tests pass an inline runner.
    /// </param>
    public SystemCommandsLauncherProvider(ISystemControl control, Action<string>? log = null, Func<Action, Task>? background = null)
    {
        this.control = control;
        this.log = log;
        this.background = background ?? (work => Task.Run(work));
    }

    public string Id => ProviderId;

    /// <summary>After the calculator (5) and before Pley Notes (20).</summary>
    public int Order => 15;

    public bool ClaimsQuery(LauncherQuery query) => ScopeKeywords.Contains(query.Keyword);

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (query.IsEmpty) yield break;
        var scoped = ClaimsQuery(query);
        var term = scoped ? query.Argument : query.Trimmed;
        if (!scoped && ParseVolume(term) is { } level)
        {
            yield return VolumeRow(level);
        }
        var position = 0;
        foreach (var command in SystemCommandCatalog.All)
        {
            position++;
            int score;
            if (scoped && term.Length == 0) score = Math.Max(10, 60 - position);
            else score = Score(command, term);
            if (score > 0) yield return Row(command, score);
        }
    }

    public LauncherItem? Find(string id) => SystemCommandCatalog.Find(id) is { } command ? Row(command, 50) : null;

    /// <summary>
    /// How well the typed text matches a command: its title, then its search words. A query of several words matches
    /// when every word is found in the title or the search words (« parametres son » → « Paramètres du son »).
    /// </summary>
    public static int Score(SystemCommand command, string term)
    {
        if (term.Trim().Length == 0) return 0;
        var best = LauncherSearch.ScoreAny(command.Title, command.Keywords, term);
        // The letters-in-order match is too loose for commands that stop the PC: keep real matches only.
        if (best > 0 && best < 60) best = 0;
        if (best == 0)
        {
            var words = Fold(term).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1)
            {
                var haystack = Fold(command.Title + " " + string.Join(' ', command.Keywords));
                if (words.All(word => haystack.Contains(word, StringComparison.Ordinal))) best = 55;
            }
        }
        // Short searches do not offer to stop the PC: « a » or « re » should not put « Arrêter » on the screen.
        if (command.IsSensitive && Fold(term).Length < 3 && best < 100) best = 0;
        return best;
    }

    /// <summary>« vol 40 », « volume 40 % », « son 40 » → 40; null for anything else.</summary>
    public static int? ParseVolume(string text)
    {
        var match = VolumePattern().Match(Fold(text));
        if (!match.Success) return null;
        return int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value <= 100 ? value : null;
    }

    [GeneratedRegex(@"^(?:vol|volume|son|sound)\s+(\d{1,3})\s*%?$")]
    private static partial Regex VolumePattern();

    private LauncherItem VolumeRow(int level) =>
        new($"{SystemCommandCatalog.Prefix}volume-set", $"Régler le volume à {level} %", "Sortie audio par défaut", "",
            SystemCommandCatalog.SystemCategory, 98,
            new LauncherAction("Régler le volume", invocation => Report(invocation, control.SetVolume(level),
                $"Volume : {level} %.", "Aucune sortie audio n’a été trouvée."), KeepOpen: true))
        {
            // Built from what was typed: never remembered.
            IsPrivate = true,
        };

    private LauncherItem Row(SystemCommand command, int score)
    {
        var primary = new LauncherAction(PrimaryHint(command), invocation => Run(command, invocation), KeepOpen: KeepsOpen(command))
        {
            Glyph = command.Glyph,
            Confirm = command.Confirm,
            IsDestructive = command.IsDestructive,
        };
        var actions = new List<LauncherAction>();
        LauncherAction? secondary = null;
        LauncherPreview? preview = null;
        Func<CancellationToken, Task<LauncherPreview?>>? loadPreview = null;
        switch (command.Kind)
        {
            case SystemCommandKind.SettingsPage when command.SettingsAddress is { } address:
                secondary = new LauncherAction("Copier l’adresse", invocation => invocation.CopyText(address));
                break;
            case SystemCommandKind.SystemInfo:
                secondary = new LauncherAction("Ouvrir « À propos de ce PC »", _ => control.OpenSettingsPage("ms-settings:about"));
                loadPreview = token => Task.Run(() => (LauncherPreview?)SystemInfoText.Preview(control.ReadSystemInfo()), token);
                break;
            case SystemCommandKind.VolumeUp or SystemCommandKind.VolumeDown or SystemCommandKind.ToggleMute or SystemCommandKind.ChooseAudioOutput:
                secondary = new LauncherAction("Ouvrir les paramètres du son", _ => control.OpenSettingsPage("ms-settings:sound"));
                break;
        }
        if (command.IsSensitive)
            preview = new LauncherPreview(command.Confirm?.Detail ?? command.Subtitle) { Title = command.Title };
        return new LauncherItem(command.Id, command.Title, command.Subtitle, command.Glyph, command.Category, score, primary, secondary)
        {
            Actions = actions,
            Preview = preview,
            LoadPreview = loadPreview,
        };
    }

    private static string PrimaryHint(SystemCommand command) => command.Kind switch
    {
        SystemCommandKind.LockSession => "Verrouiller",
        SystemCommandKind.Sleep => "Mettre en veille",
        SystemCommandKind.SignOut => "Se déconnecter",
        SystemCommandKind.Restart => "Redémarrer",
        SystemCommandKind.ShutDown => "Arrêter",
        SystemCommandKind.EmptyRecycleBin => "Vider la corbeille",
        SystemCommandKind.VolumeUp => "Monter",
        SystemCommandKind.VolumeDown => "Baisser",
        SystemCommandKind.ToggleMute => "Couper ou réactiver",
        SystemCommandKind.ChooseAudioOutput => "Choisir une sortie",
        SystemCommandKind.SystemInfo => "Copier les informations",
        _ => "Ouvrir",
    };

    /// <summary>Sound commands keep the launcher open, so the new level shows and the step can be repeated.</summary>
    private static bool KeepsOpen(SystemCommand command) => command.Kind is SystemCommandKind.VolumeUp or
        SystemCommandKind.VolumeDown or SystemCommandKind.ToggleMute or SystemCommandKind.ChooseAudioOutput;

    private void Run(SystemCommand command, LauncherInvocation invocation)
    {
        try
        {
            switch (command.Kind)
            {
                case SystemCommandKind.LockSession: Check(control.LockSession(), command); break;
                case SystemCommandKind.Sleep: InBackground(command, control.Sleep); break;
                case SystemCommandKind.SignOut: Check(control.SignOut(), command); break;
                case SystemCommandKind.Restart: Check(control.Restart(), command); break;
                case SystemCommandKind.ShutDown: Check(control.ShutDown(), command); break;
                case SystemCommandKind.EmptyRecycleBin: InBackground(command, control.EmptyRecycleBin); break;
                case SystemCommandKind.TaskManager: Check(control.OpenTaskManager(), command); break;
                case SystemCommandKind.SettingsPage when command.SettingsAddress is { } address:
                    Check(control.OpenSettingsPage(address), command);
                    break;
                case SystemCommandKind.Folder when command.Folder is { } folder: Check(control.OpenFolder(folder), command); break;
                case SystemCommandKind.VolumeUp or SystemCommandKind.VolumeDown:
                    StepVolume(invocation, command.Kind == SystemCommandKind.VolumeUp ? VolumeStep : -VolumeStep);
                    break;
                case SystemCommandKind.ToggleMute:
                    if (control.IsMuted() is not { } muted) { invocation.Notify("Aucune sortie audio n’a été trouvée."); break; }
                    Report(invocation, control.SetMuted(!muted), muted ? "Son réactivé." : "Son coupé.", "Le son n’a pas pu être modifié.");
                    break;
                case SystemCommandKind.ChooseAudioOutput:
                    // The « audio » provider lists the outputs for this search (AudioOutputsLauncherProvider).
                    invocation.SetQuery(AudioOutputsLauncherProvider.ListQuery);
                    break;
                case SystemCommandKind.SystemInfo:
                    invocation.CopyText(SystemInfoText.Text(control.ReadSystemInfo()));
                    break;
            }
        }
        catch (Exception error)
        {
            log?.Invoke($"system command {command.Id} failed: {error.GetType().Name}: {error.Message}");
            invocation.Notify("La commande n’a pas pu aboutir.");
        }
    }

    private void StepVolume(LauncherInvocation invocation, int step)
    {
        if (control.GetVolume() is not { } current) { invocation.Notify("Aucune sortie audio n’a été trouvée."); return; }
        var level = NextVolume(current, step);
        Report(invocation, control.SetVolume(level), $"Volume : {level} %.", "Le volume n’a pas pu être modifié.");
    }

    /// <summary>The next level on the step's grid (37 + 10 → 40, 37 − 10 → 30), kept within 0–100.</summary>
    public static int NextVolume(int current, int step)
    {
        if (step == 0) return Math.Clamp(current, 0, 100);
        var size = Math.Abs(step);
        var snapped = step > 0 ? (current / size + 1) * size : (int)Math.Ceiling(current / (double)size - 1) * size;
        return Math.Clamp(snapped, 0, 100);
    }

    /// <summary>
    /// A command that may take seconds (a full recycle bin, sleep returns only on wake-up) runs on a worker, so the
    /// launcher and the companion stay responsive; a failure is logged (Revue Codex, PR #49).
    /// </summary>
    private void InBackground(SystemCommand command, Func<bool> work)
    {
        background(() =>
        {
            try { Check(work(), command); }
            catch (Exception error) { log?.Invoke($"system command {command.Id} failed: {error.GetType().Name}: {error.Message}"); }
        });
    }

    private void Check(bool done, SystemCommand command)
    {
        if (!done) log?.Invoke($"system command {command.Id} was refused by Windows");
    }

    private static void Report(LauncherInvocation invocation, bool done, string success, string failure) =>
        invocation.Notify(done ? success : failure);

    internal static string Fold(string text) => LauncherSearch.Fold(text).ToLowerInvariant();
}
