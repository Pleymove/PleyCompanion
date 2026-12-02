// Pley Memory in Alt + Espace. While the memory is on: « mem » lists the memories (Enter copies one, Suppr forgets
// it), « mem <texte> » finds them, and the Obsidian notes that match when the vault is read, and offers to remember the
// text, and « retiens <texte> » keeps it directly. Both are ranked by KnowledgeSearch. While it is off, its keywords
// still answer, with no memory shown: a row that opens Pley Memory to switch it on, and the Obsidian assistant (0.14,
// so the feature is found). Rows are private (never remembered by the launcher). Outside its keywords it shows
// nothing, so a launcher search stays quiet.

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

    public bool ClaimsQuery(LauncherQuery query) => Keywords.Contains(NoteSearch.Fold(query.Keyword));

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (!ClaimsQuery(query)) return [];
        if (!IsOn)
            return
            [
                new LauncherItem($"{ProviderId}:open", "Activer Pley Memory", "Désactivée · l’assistant retiendra ce que vous lui demandez, sur ce PC uniquement",
                    Glyph, Category, 20, new LauncherAction("Ouvrir", _ => showWindow())) { IsPrivate = true },
                ObsidianRow(8),
            ];
        var keyword = NoteSearch.Fold(query.Keyword);
        var text = query.Argument;
        var rows = new List<LauncherItem>();
        if (text.Length > 0) rows.Add(RememberRow(text, keyword == "retiens" ? 100 : 40));
        if (keyword == "retiens") return rows;
        var searching = KnowledgeSearch.QueryRoots(text).Count > 0;
        var facts = MemoryPrompt.Rank(memory.Store.Facts, text)
            .Where(entry => !searching || entry.Score > 0)
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.Fact.UpdatedAt)
            .Take(LauncherProviderRegistry.MaxPerScope)
            .ToList();
        for (var index = 0; index < facts.Count; index++) rows.Add(Row(facts[index].Fact, 60 - index));
        if (searching && memory.Settings.VaultPath is { } vault)
        {
            var notes = memory.SearchVault(text, 5);
            for (var index = 0; index < notes.Count; index++) rows.Add(NoteRow(vault, notes[index], 35 - index));
        }
        rows.Add(new LauncherItem($"{ProviderId}:open", "Ouvrir Pley Memory", $"{memory.Store.Count} souvenir{(memory.Store.Count > 1 ? "s" : "")} sur ce PC",
            Glyph, Category, 10, new LauncherAction("Ouvrir", _ => showWindow())) { IsPrivate = true });
        rows.Add(ObsidianRow(8));
        return rows;
    }

    private static LauncherItem ObsidianRow(int score) =>
        new($"{ProviderId}:obsidian", "Assistant Obsidian", "Trouver vos coffres, en créer un, ou installer Obsidian (facultatif)", "", Category, score,
            new LauncherAction("Ouvrir", _ => PleyMemoryHub.Window?.ShowObsidianSetup())) { IsPrivate = true };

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

    private static LauncherItem NoteRow(string vault, VaultExcerpt note, int score) =>
        new($"{ProviderId}:note:{note.RelativePath}", note.Title, $"Note Obsidian · {note.RelativePath}", "", Category, score,
            new LauncherAction("Ouvrir la note", _ => PleyMemoryHub.Window?.OpenVaultNote(vault, note.RelativePath)))
        {
            IsPrivate = true,
            Preview = new LauncherPreview(note.Excerpt) { Title = note.Title },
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
