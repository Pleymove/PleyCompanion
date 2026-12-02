// Routines in the launcher (Alt + Espace), through the shared ILauncherProvider contract (Launcher/LauncherProviders.cs).
//
// - One row per routine, found by its name or its alias (the exact alias comes first, score 100).
// - « routine » or « routines » takes the launcher for itself (ClaimsQuery): every routine, then « Créer une routine ».
// - Enter calls the launch delegate: the Windows side shows the preview and the progress, and runs RoutineRunner.
//   Nothing here runs an action itself.
// - Ctrl + K: Modifier (Ctrl + E), Prévisualiser (Ctrl + Y, the plan is also in the preview pane), Dupliquer,
//   Supprimer (asked first).

using System.Globalization;
using System.Text;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Routines;

public sealed class RoutineLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "routines";
    public const string Category = "Routines";

    /// <summary>Score of the routines shown when nothing is typed.</summary>
    public const int EmptyQueryScore = 2;

    /// <summary>Routines shown when nothing is typed.</summary>
    public const int MaxEmptyRows = 4;

    private const string NewGlyph = "";      // Add
    private const string EditGlyph = "";     // Edit
    private const string PreviewGlyph = "";  // Preview
    private const string CopyGlyph = "";     // Copy

    /// <summary>The keywords that list every routine (« routine travail » searches "travail").</summary>
    public static readonly IReadOnlySet<string> ScopeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "routine", "routines",
    };

    private readonly RoutineStore store;
    private readonly ActionRegistry registry;
    private readonly Action<Routine> launch;
    private readonly Action<Routine>? edit;
    private readonly Action<string>? create;
    private readonly Action<Routine>? preview;

    /// <param name="launch">Shows the preview and runs the routine (on the UI thread).</param>
    /// <param name="edit">Opens the routine in the editor; no « Modifier » action without it.</param>
    /// <param name="create">Opens the editor on a new routine, named with what was typed after « routine »; no « Créer » row without it.</param>
    /// <param name="preview">Opens a full preview window; without it, Ctrl + Y keeps the launcher open on the preview pane.</param>
    public RoutineLauncherProvider(RoutineStore store, ActionRegistry registry, Action<Routine> launch,
        Action<Routine>? edit = null, Action<string>? create = null, Action<Routine>? preview = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        this.launch = launch ?? throw new ArgumentNullException(nameof(launch));
        this.edit = edit;
        this.create = create;
        this.preview = preview;
    }

    public string Id => ProviderId;

    public int Order => 35;

    public bool ClaimsQuery(LauncherQuery query) => ScopeKeywords.Contains(query.Keyword);

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var routines = store.All;
        if (query.IsEmpty)
        {
            foreach (var routine in routines.OrderByDescending(r => r.UpdatedAt).Take(MaxEmptyRows))
                yield return Row(routine, EmptyQueryScore);
            yield break;
        }

        if (ClaimsQuery(query))
        {
            var term = query.Argument;
            foreach (var routine in routines)
            {
                var score = term.Length == 0 ? EmptyQueryScore : Score(routine, term);
                if (score > 0) yield return Row(routine, score);
            }
            if (create is not null)
            {
                var name = term.Length > Routine.MaxNameLength ? term[..Routine.MaxNameLength] : term;
                yield return name.Length == 0
                    ? new LauncherItem($"{ProviderId}:new", "Créer une routine", "Commande · Routines", NewGlyph, Category, 1,
                        new LauncherAction("Créer", _ => create("")))
                    // Built from what was typed: never remembered by the launcher.
                    : new LauncherItem($"{ProviderId}:new-named", $"Créer la routine « {name} »", "Commande · Routines", NewGlyph, Category, 1,
                        new LauncherAction("Créer", _ => create(name))) { IsPrivate = true };
            }
            yield break;
        }

        foreach (var routine in routines)
        {
            var score = Score(routine, query.Trimmed);
            if (score > 0) yield return Row(routine, score);
        }
        if (create is not null && CommandScore(query.Trimmed) is > 0 and var commandScore)
            yield return new LauncherItem($"{ProviderId}:new", "Créer une routine", "Commande · Routines", NewGlyph, Category, commandScore,
                new LauncherAction("Créer", _ => create("")));
    }

    /// <summary>A routine by its launcher id (« routines:… »), even renamed.</summary>
    public LauncherItem? Find(string id)
    {
        var prefix = ProviderId + ":";
        if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
        return store.Find(id[prefix.Length..]) is { } routine ? Row(routine, 100) : null;
    }

    /// <summary>The exact alias scores 100; otherwise the best of the name and the alias on LauncherSearch's scale.</summary>
    public static int Score(Routine routine, string query)
    {
        var term = Fold(query.Trim());
        if (term.Length == 0) return 0;
        var alias = Fold(routine.Alias ?? "");
        if (alias.Length > 0 && alias == term) return 100;
        var name = LauncherSearch.Score(Fold(routine.Name), term);
        var byAlias = alias.Length > 0 ? Math.Min(LauncherSearch.Score(alias, term), 85) : 0;
        return Math.Max(name, byAlias);
    }

    private LauncherItem Row(Routine routine, int score)
    {
        var id = routine.Id;
        var plan = RoutinePlan.Build(routine, registry);
        var subtitle = new StringBuilder("Routine · ").Append(routine.Steps.Count).Append(routine.Steps.Count > 1 ? " étapes" : " étape");
        if (routine.Alias is { Length: > 0 } alias) subtitle.Append(" · « ").Append(alias).Append(" »");
        if (plan.HasSensitiveSteps) subtitle.Append(" · confirmation demandée");
        if (!plan.CanRun) subtitle.Append(" · à corriger");
        if (routine.Description.Length > 0) subtitle.Append(" · ").Append(routine.Description);

        var facts = new List<LauncherFact> { new("Étapes", routine.Steps.Count.ToString(CultureInfo.InvariantCulture)) };
        if (plan.HasSensitiveSteps) facts.Add(new("À confirmer", plan.SensitiveCount.ToString(CultureInfo.InvariantCulture)));
        if (routine.Alias is { Length: > 0 } shown) facts.Add(new("Alias", shown));

        Routine Current() => store.Find(id) ?? routine;

        var actions = new List<LauncherAction>();
        if (edit is not null)
            actions.Add(new LauncherAction("Modifier", _ => edit(Current())) { Shortcut = LauncherShortcut.Edit, Glyph = EditGlyph });
        actions.Add(preview is not null
            ? new LauncherAction("Prévisualiser", _ => preview(Current())) { Shortcut = LauncherShortcut.Preview, Glyph = PreviewGlyph }
            : new LauncherAction("Prévisualiser", _ => { }, KeepOpen: true) { Shortcut = LauncherShortcut.Preview, Glyph = PreviewGlyph });
        actions.Add(new LauncherAction("Dupliquer", _ => store.Duplicate(id), KeepOpen: true)
        {
            Glyph = CopyGlyph,
            Done = $"Routine « {routine.Name} » dupliquée.",
        });
        actions.Add(new LauncherAction("Supprimer la routine", _ => store.Delete(id), KeepOpen: true)
        {
            Shortcut = LauncherShortcut.Delete,
            IsDestructive = true,
            Confirm = new LauncherConfirmation($"Supprimer la routine « {routine.Name} » ?", "Cette action est définitive."),
            Done = $"Routine « {routine.Name} » supprimée.",
        });

        return new LauncherItem($"{ProviderId}:{id}", routine.Name, subtitle.ToString(), routine.Glyph, Category, score,
            new LauncherAction("Lancer", _ => launch(Current())))
        {
            Actions = actions,
            Preview = new LauncherPreview(plan.ToText()) { Title = routine.Name, Facts = facts },
        };
    }

    /// <summary>« Créer une routine » for a typed command that fits it well, never on a fuzzy hit.</summary>
    private static int CommandScore(string text)
    {
        var term = Fold(text);
        if (term.Length < 3) return 0;
        var best = new[] { "Créer une routine", "Nouvelle routine", "Ajouter une routine" }
            .Max(name => LauncherSearch.Score(Fold(name), term));
        return best >= 60 ? Math.Min(best, 80) : 0;
    }

    /// <summary>Upper case without accents: « Création » → « CREATION ».</summary>
    private static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToUpperInvariant(c));
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
