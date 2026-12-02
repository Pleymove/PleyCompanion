// Window management in Alt + Espace (Mission 4, 2 December 2026): find an open window and switch to it, list the
// windows of one application (« fen code »), and lay out the window that was in front before the launcher opened
// (halves, quarters, thirds, centred, maximised, another screen), Raycast-style.
//
// Window rows are IsPrivate: their titles (a document name, a mail subject) never reach launcher.json. The layout
// commands have stable ids (« windows:cmd:left-half ») so they can be favourites, aliases or global shortcuts.
// Search runs on the launcher's thread at each keystroke, so it never reads the window list itself: the list (and each
// application's name, read from its executable) is read on a worker when the launcher opens (Prepare) and again at most
// once a second while the person types; Search uses the last list read (Revue Codex, PR #49).

using System.Globalization;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Windowing;

public sealed class WindowsLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "windows";
    public const string CategoryName = "Fenêtres";
    public const string CommandPrefix = "windows:cmd:";

    /// <summary>A window found outside the « fen » keyword never outranks an application typed exactly.</summary>
    public const int MaxUnscopedScore = 80;

    /// <summary>Layout commands rank below applications and the person's own rows.</summary>
    public const int MaxCommandScore = 75;

    /// <summary>How long a read of the window list is reused while the person types.</summary>
    public static readonly TimeSpan SnapshotLifetime = TimeSpan.FromSeconds(1);

    private const string WindowGlyph = "";

    /// <summary>Scope keywords, folded (accents removed) and lower case. « win » only claims when followed by a space.</summary>
    private static readonly HashSet<string> ScopeKeywords = new(StringComparer.Ordinal) { "fen", "fenetre", "fenetres" };

    private const string LooseScopeKeyword = "win";

    /// <summary>One layout command on the window that was in front.</summary>
    public sealed record WindowCommand(string Slug, string Title, string Glyph, IReadOnlyList<string> Keywords,
        WindowPlacement? Placement = null, int ScreenStep = 0)
    {
        public string Id => CommandPrefix + Slug;
    }

    /// <summary>Every layout command, in the order they are listed when several match.</summary>
    public static readonly IReadOnlyList<WindowCommand> Commands =
    [
        new("left-half", "Fenêtre : moitié gauche", "", ["gauche", "moitie", "left", "half", "snap", "placer", "ancrer"], WindowPlacement.LeftHalf),
        new("right-half", "Fenêtre : moitié droite", "", ["droite", "moitie", "right", "half", "snap", "placer", "ancrer"], WindowPlacement.RightHalf),
        new("top-half", "Fenêtre : moitié haute", "", ["haut", "haute", "moitie", "top", "half", "snap", "placer"], WindowPlacement.TopHalf),
        new("bottom-half", "Fenêtre : moitié basse", "", ["bas", "basse", "moitie", "bottom", "half", "snap", "placer"], WindowPlacement.BottomHalf),
        new("top-left", "Fenêtre : quart en haut à gauche", "", ["quart", "coin", "quadrant", "haut", "gauche", "top", "left", "corner", "snap"], WindowPlacement.TopLeft),
        new("top-right", "Fenêtre : quart en haut à droite", "", ["quart", "coin", "quadrant", "haut", "droite", "top", "right", "corner", "snap"], WindowPlacement.TopRight),
        new("bottom-left", "Fenêtre : quart en bas à gauche", "", ["quart", "coin", "quadrant", "bas", "gauche", "bottom", "left", "corner", "snap"], WindowPlacement.BottomLeft),
        new("bottom-right", "Fenêtre : quart en bas à droite", "", ["quart", "coin", "quadrant", "bas", "droite", "bottom", "right", "corner", "snap"], WindowPlacement.BottomRight),
        new("left-third", "Fenêtre : tiers gauche", "", ["tiers", "gauche", "third", "left", "snap"], WindowPlacement.LeftThird),
        new("center-third", "Fenêtre : tiers central", "", ["tiers", "centre", "central", "milieu", "third", "center", "middle", "snap"], WindowPlacement.CenterThird),
        new("right-third", "Fenêtre : tiers droit", "", ["tiers", "droit", "droite", "third", "right", "snap"], WindowPlacement.RightThird),
        new("center", "Centrer la fenêtre", "", ["centrer", "centre", "milieu", "center", "middle"], WindowPlacement.Center),
        new("almost-maximize", "Agrandir presque en plein écran", "", ["agrandir", "presque", "maximiser", "grand", "almost", "maximize", "large"], WindowPlacement.AlmostMaximize),
        new("maximize", "Agrandir la fenêtre", "", ["agrandir", "maximiser", "plein", "ecran", "maximize", "fullscreen", "zoom"], WindowPlacement.Maximize),
        new("restore", "Restaurer la fenêtre", "", ["restaurer", "taille", "normale", "restore", "unmaximize"], WindowPlacement.Restore),
        new("minimize", "Réduire la fenêtre", "", ["reduire", "masquer", "cacher", "minimiser", "minimize", "hide"], WindowPlacement.Minimize),
        new("next-screen", "Déplacer la fenêtre vers l’écran suivant", "", ["ecran", "suivant", "moniteur", "deplacer", "envoyer", "monitor", "display", "screen", "next", "move"], ScreenStep: 1),
        new("previous-screen", "Déplacer la fenêtre vers l’écran précédent", "", ["ecran", "precedent", "moniteur", "deplacer", "envoyer", "monitor", "display", "screen", "previous", "move"], ScreenStep: -1),
    ];

    private readonly IWindowManager windows;
    private readonly Func<DateTimeOffset> now;
    private readonly Action<string>? log;
    private readonly Func<Action, Task> background;
    private readonly object gate = new();
    private volatile IReadOnlyList<SwitchableWindow> snapshot = [];
    private DateTimeOffset? snapshotTakenAt;
    private bool refreshing;

    /// <param name="background">Runs a read of the window list off the UI thread (Task.Run); tests pass an inline runner.</param>
    public WindowsLauncherProvider(IWindowManager windows, Func<DateTimeOffset>? now = null, Action<string>? log = null,
        Func<Action, Task>? background = null)
    {
        this.windows = windows;
        this.now = now ?? (() => DateTimeOffset.UtcNow);
        this.log = log;
        this.background = background ?? (work => Task.Run(work));
    }

    /// <summary>The launcher is opening: read the window list on a worker, so it is ready when « fen » is typed.</summary>
    public void Prepare() => Snapshot();

    public string Id => ProviderId;

    public int Order => 12;

    public bool ClaimsQuery(LauncherQuery query) => IsScoped(query);

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (IsScoped(query)) return ScopedRows(query.Argument);
        if (query.Trimmed.Length < 2) return [];
        var term = Fold(query.Trimmed);
        var rows = new List<LauncherItem>();
        var open = Snapshot();
        for (int i = 0; i < open.Count; i++)
        {
            var score = Math.Min(MaxUnscopedScore, WindowScore(open[i], term));
            if (score > 0) rows.Add(Row(open[i], score));
        }
        rows.AddRange(CommandRows(term));
        return rows;
    }

    public LauncherItem? Find(string id)
    {
        if (Commands.FirstOrDefault(command => command.Id == id) is { } command) return CommandRow(command, MaxCommandScore);
        if (!id.StartsWith(ProviderId + ":", StringComparison.Ordinal)) return null;
        return Snapshot().FirstOrDefault(window => WindowId(window.Handle) == id) is { } found ? Row(found, 1) : null;
    }

    /// <summary>« windows:1a2b3c » for a window handle.</summary>
    public static string WindowId(nint handle) => ProviderId + ":" + ((long)handle).ToString("x", CultureInfo.InvariantCulture);

    private static bool IsScoped(LauncherQuery query)
    {
        var keyword = Fold(query.Keyword);
        if (ScopeKeywords.Contains(keyword)) return true;
        // « win » alone could be the start of an application (WinRAR): it only claims once a space follows it.
        return keyword == LooseScopeKeyword && query.Text.TrimStart().Length > keyword.Length;
    }

    private IEnumerable<LauncherItem> ScopedRows(string argument)
    {
        var open = Snapshot();
        var rows = new List<LauncherItem>();
        var term = Fold(argument);
        for (int i = 0; i < open.Count; i++)
        {
            // Nothing typed after the keyword: every window, front to back.
            var score = term.Length == 0 ? Math.Max(1, 100 - i) : WindowScore(open[i], term);
            if (score > 0) rows.Add(Row(open[i], score));
        }
        if (term.Length > 0) rows.AddRange(CommandRows(term));
        return rows;
    }

    /// <summary>The last list read. When it is older than <see cref="SnapshotLifetime"/>, a new read starts on a worker.</summary>
    private IReadOnlyList<SwitchableWindow> Snapshot()
    {
        var at = now();
        lock (gate)
        {
            var fresh = snapshotTakenAt is { } taken && at - taken < SnapshotLifetime && at >= taken;
            if (fresh || refreshing) return snapshot;
            refreshing = true;
            snapshotTakenAt = at;
        }
        try
        {
            background(Refresh).ContinueWith(task =>
                log?.Invoke($"windows provider: listing failed: {task.Exception?.GetBaseException().GetType().Name}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        catch (Exception error)
        {
            log?.Invoke($"windows provider: could not start listing: {error.GetType().Name}: {error.Message}");
            lock (gate) refreshing = false;
        }
        return snapshot;
    }

    private void Refresh()
    {
        try
        {
            snapshot = windows.SwitchableWindows() ?? [];
        }
        catch (Exception error)
        {
            log?.Invoke($"windows provider: listing failed: {error.GetType().Name}: {error.Message}");
            snapshot = [];
        }
        finally
        {
            lock (gate) refreshing = false;
        }
    }

    private static int WindowScore(SwitchableWindow window, string term) =>
        Math.Max(LauncherSearch.Score(Fold(window.Title), term), LauncherSearch.Score(Fold(window.AppName), term));

    private IEnumerable<LauncherItem> CommandRows(string term)
    {
        foreach (var command in Commands)
        {
            var score = CommandScore(command, term);
            if (score > 0) yield return CommandRow(command, Math.Min(MaxCommandScore, score));
        }
    }

    /// <summary>
    /// How well a command matches: its title (prefix or contained), one of its keywords, or every typed word starting
    /// one of its words (« moitie gau », « left half »). Loose letter-by-letter matches are ignored: too many false hits.
    /// </summary>
    internal static int CommandScore(WindowCommand command, string foldedTerm)
    {
        if (foldedTerm.Length < 2) return 0;
        var title = Fold(command.Title);
        var best = Strong(LauncherSearch.Score(title, foldedTerm));
        foreach (var keyword in command.Keywords) best = Math.Max(best, Strong(LauncherSearch.Score(keyword, foldedTerm)));
        var words = foldedTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (best == 0 && words.Length > 1)
        {
            var vocabulary = title.Split(new[] { ' ', ':', '’', '\'' }, StringSplitOptions.RemoveEmptyEntries).Concat(command.Keywords).ToList();
            if (words.All(word => vocabulary.Any(known => known.StartsWith(word, StringComparison.OrdinalIgnoreCase)))) best = 65;
        }
        return best;
    }

    private static int Strong(int score) => score >= 60 ? score : 0;

    private LauncherItem CommandRow(WindowCommand command, int score) =>
        new(command.Id, command.Title, "Fenêtre au premier plan avant le lanceur", command.Glyph, CategoryName, score,
            new LauncherAction("Appliquer", invocation => RunCommand(command, invocation.TargetWindow)));

    private void RunCommand(WindowCommand command, nint target)
    {
        if (target == 0) throw new InvalidOperationException("Aucune fenêtre n’était au premier plan avant l’ouverture du lanceur.");
        var done = command.Placement is { } placement ? windows.Place(target, placement) : windows.MoveToScreen(target, command.ScreenStep);
        if (!done) throw new InvalidOperationException(Refused);
    }

    private const string Refused =
        "Windows n’a pas permis de déplacer cette fenêtre. Elle est peut-être fermée, ou ouverte par une application lancée en administrateur.";

    private LauncherItem Row(SwitchableWindow window, int score)
    {
        var title = window.Title.Length > 0 ? window.Title : window.AppName;
        var handle = window.Handle;
        var state = window.IsMinimized ? "réduite" : window.IsMaximized ? "agrandie" : null;
        var subtitle = $"{window.AppName} · écran {window.ScreenIndex + 1}" + (state is null ? "" : $" · {state}");
        return new LauncherItem(WindowId(handle), title, subtitle, WindowGlyph, CategoryName, score,
            new LauncherAction("Basculer vers la fenêtre", _ => Require(windows.Activate(handle))),
            new LauncherAction("Fenêtres de cette application", invocation => invocation.SetQuery($"fen {window.AppName}"), KeepOpen: true)
            {
                Glyph = "",
            })
        {
            IsPrivate = true,
            IconPath = window.ExecutablePath,
            Actions =
            [
                new LauncherAction("Placer à gauche", _ => Require(windows.Place(handle, WindowPlacement.LeftHalf))) { Glyph = "" },
                new LauncherAction("Placer à droite", _ => Require(windows.Place(handle, WindowPlacement.RightHalf))) { Glyph = "" },
                new LauncherAction("Agrandir", _ => Require(windows.Place(handle, WindowPlacement.Maximize))) { Glyph = "" },
                new LauncherAction("Centrer", _ => Require(windows.Place(handle, WindowPlacement.Center))) { Glyph = "" },
                new LauncherAction("Déplacer vers l’écran suivant", _ => Require(windows.MoveToScreen(handle, 1))) { Glyph = "" },
                new LauncherAction("Fermer la fenêtre", _ => Require(windows.Close(handle)))
                {
                    Glyph = "",
                    IsDestructive = true,
                    Confirm = new LauncherConfirmation($"Fermer la fenêtre « {Shorten(title)} » ?",
                        "L’application peut vous demander d’enregistrer.", "Fermer"),
                },
            ],
            Preview = new LauncherPreview
            {
                Title = title,
                Facts =
                [
                    new("Application", window.AppName),
                    new("Écran", $"Écran {window.ScreenIndex + 1}"),
                    new("Taille", window.IsMinimized ? "—" : $"{window.Bounds.Width} × {window.Bounds.Height}"),
                    new("État", window.IsMinimized ? "Réduite" : window.IsMaximized ? "Agrandie" : "Normale"),
                ],
            },
        };
    }

    private static void Require(bool done)
    {
        if (!done) throw new InvalidOperationException(Refused);
    }

    private static string Shorten(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 60 ? line : line[..57].TrimEnd() + "…";
    }

    private static string Fold(string text) => LauncherActions.Fold(text).ToLowerInvariant();
}
