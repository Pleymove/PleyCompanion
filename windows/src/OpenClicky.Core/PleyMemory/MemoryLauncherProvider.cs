// Pley Memory in Alt + Espace, only while the memory is on: « mem » lists the memories (Enter copies one, Suppr forgets
// it), « mem <texte> » finds them and offers to remember the text, and « retiens <texte> » keeps it directly. Rows are
// private (never remembered by the launcher). Outside its keywords it shows nothing, so a launcher search stays quiet.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PleyMemory;

public sealed class MemoryLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "memory";
    public const string Category = "Pley Memory";
    public const string Glyph = "";   // Lightbulb
    public static readonly IReadOnlyList<string> Keywords = ["mem", "memoire", "memory", "souvenir", "souvenirs", "retiens"];

    private readonly PleyMemoryService memory;
    private readonly Action showWindow;
    private readonly Action<string> copy;

    public MemoryLauncherProvider(PleyMemoryService memory, Action showWindow, Action<string> copy)
    {
        this.memory = memory;
        this.showWindow = showWindow;
        this.copy = copy;
    }

    public string Id => ProviderId;

    public int Order => 46;

    private bool IsOn => memory.Settings.Enabled;

    public bool ClaimsQuery(LauncherQuery query) => IsOn && Keywords.Contains(NoteSearch.Fold(query.Keyword));

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (!ClaimsQuery(query)) return [];
        var keyword = NoteSearch.Fold(query.Keyword);
        var text = query.Argument;
        var rows = new List<LauncherItem>();
        if (text.Length > 0) rows.Add(RememberRow(text, keyword == "retiens" ? 100 : 40));
        if (keyword == "retiens") return rows;
        var roots = MemoryRelevance.Roots(MemoryRelevance.Words(text));
        var facts = memory.Store.Facts
            .Select(fact => (Fact: fact, Score: roots.Count == 0 ? 1 : MemoryRelevance.Score(roots, fact.Text)))
            .Where(entry => entry.Score > 0)
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.Fact.UpdatedAt)
            .Take(LauncherProviderRegistry.MaxPerScope);
        rows.AddRange(facts.Select(entry => Row(entry.Fact, 50 + entry.Score)));
        rows.Add(new LauncherItem($"{ProviderId}:open", "Ouvrir Pley Memory", $"{memory.Store.Count} souvenir{(memory.Store.Count > 1 ? "s" : "")} sur ce PC",
            Glyph, Category, 10, new LauncherAction("Ouvrir", _ => showWindow())) { IsPrivate = true });
        return rows;
    }

    public LauncherItem? Find(string id)
    {
        if (!IsOn || !id.StartsWith(ProviderId + ":", StringComparison.Ordinal)) return null;
        return memory.Store.Get(id[(ProviderId.Length + 1)..]) is { } fact ? Row(fact, 1) : null;
    }

    private LauncherItem RememberRow(string text, int score) =>
        new($"{ProviderId}:remember", $"Retenir : « {MemoryText.Shorten(MemoryText.Clean(text), 70)} »", "Ajouter à Pley Memory, sur ce PC uniquement",
            "", Category, score, new LauncherAction("Retenir", invocation => memory.Remember(text, MemorySources.Launcher), KeepOpen: false))
        {
            IsPrivate = true,
        };

    private LauncherItem Row(MemoryFact fact, int score) =>
        new($"{ProviderId}:{fact.Id}", fact.Title, $"{MemoryKinds.Title(fact.Kind)} · {fact.UpdatedAt.LocalDateTime:d MMM yyyy}", Glyph, Category, score,
            new LauncherAction("Copier", invocation =>
            {
                copy(fact.Text);
                invocation.CopyText(fact.Text);
            }),
            new LauncherAction("Ouvrir Pley Memory", _ => showWindow()))
        {
            IsPrivate = true,
            Preview = new LauncherPreview(fact.Text)
            {
                Title = MemoryKinds.Title(fact.Kind),
                Facts = [new LauncherFact("Ajouté", fact.CreatedAt.LocalDateTime.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")))],
            },
            Actions =
            [
                new LauncherAction("Oublier ce souvenir", _ => memory.Store.Delete(fact.Id), KeepOpen: true)
                {
                    Shortcut = LauncherShortcut.Delete,
                    IsDestructive = true,
                    Confirm = new LauncherConfirmation($"Oublier « {fact.Title} » ?", "Il est effacé de ce PC.", "Oublier"),
                    Done = "Souvenir oublié.",
                },
            ],
        };
}
