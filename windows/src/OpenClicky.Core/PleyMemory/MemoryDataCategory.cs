// Pley Memory in « Mes données »: measured, backed up, restored (with the same checks as a memory said aloud: never a
// secret, at most MaximumFacts) and erased. The Obsidian vault is the person's own folder and is never touched here.
// Pley Sync carries it between PCs too (category « memory »): a memory removed on one PC is removed on the others, and
// one changed on two PCs keeps both sentences. The store is only synchronised once read, and read well (MemoryStore.CanSync).

using System.Text.Json.Nodes;
using OpenClicky.Core.DataLibrary;

namespace OpenClicky.Core.PleyMemory;

public sealed class MemoryDataCategory(Func<MemoryStore?> store, string filePath, StoreThread storeThread) : ItemCategory<MemoryFact>(storeThread)
{
    public const string Format = "pleycompanion-memory-backup";
    public const int Version = 1;

    public override string Id => "memory";
    public override string Title => "Pley Memory";
    public override string Description => "Ce que vous avez demandé à l’assistant de retenir. Le coffre Obsidian n’est jamais modifié ici.";
    public override string Glyph => "";
    public override string ClearWarning => "Effacer tous les souvenirs de Pley Memory ? Cette action est définitive. Le fichier du coffre Obsidian n’est pas modifié.";

    protected override IReadOnlyList<string> Files => [filePath];

    protected override IReadOnlyList<MemoryFact> CurrentItems() => store()?.Facts ?? [];

    protected override byte[] Serialize(IReadOnlyList<MemoryFact> items) => BackupEntryJson.Write(Format, Version, "facts", new JsonArray(items.Select(fact =>
        (JsonNode)new JsonObject
        {
            ["id"] = fact.Id,
            ["text"] = fact.Text,
            ["kind"] = MemoryKinds.Id(fact.Kind),
            ["createdAt"] = fact.CreatedAt.ToString("O"),
            ["updatedAt"] = fact.UpdatedAt.ToString("O"),
        }).ToArray()));

    protected override ParsedItems<MemoryFact> Parse(byte[] bytes)
    {
        var (items, problem) = BackupEntryJson.ReadList(bytes, Format, Version, "facts", MemoryStore.MaximumFacts);
        if (items is null) return new([], [], problem);
        var facts = new List<MemoryFact>();
        var rejected = new List<string>();
        foreach (var node in items)
        {
            if (node is not JsonObject obj || BackupEntryJson.Text(obj, "id") is not { Length: > 0 and <= 64 } id
                || !id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            { rejected.Add("Un souvenir illisible a été ignoré."); continue; }
            var text = MemoryText.Clean(BackupEntryJson.Text(obj, "text"));
            if (text.Length == 0) { rejected.Add("Un souvenir vide a été ignoré."); continue; }
            if (MemoryText.LooksLikeSecret(text)) { rejected.Add($"« {MemoryText.Shorten(text, 30)} » ressemble à un secret : ignoré."); continue; }
            var created = BackupEntryJson.Date(obj, "createdAt") ?? DateTimeOffset.UnixEpoch;
            facts.Add(new MemoryFact(id, text, MemoryKinds.FromId(BackupEntryJson.Text(obj, "kind")), created,
                BackupEntryJson.Date(obj, "updatedAt") ?? created, MemorySources.Backup));
        }
        return new(facts, rejected);
    }

    protected override string KeyOf(MemoryFact item) => item.Id;
    protected override string ContentOf(MemoryFact item) => MemoryText.Comparable(item.Text);
    protected override string VersionOf(MemoryFact item) => ContentOf(item) + "\u0001" + MemoryKinds.Id(item.Kind);
    protected override string TitleOf(MemoryFact item) => item.Title;

    // Pley Sync keeps this PC's version of a memory changed on two PCs before the other's takes its place; one sentence
    // can't be kept twice, so the copy is added once the other version has replaced it (Replace).
    private MemoryFact? copyAfterReplace;

    public override bool CanSync => store() is { } memory && memory.CanSync;

    /// <summary>memory.json.illisible-20261202-090000 and the like (MemoryFileStorage.SetAside), still there after a restart:
    /// Pley Sync then takes the memories back from the other PCs instead of sending their removal (integration of #61).</summary>
    public override IReadOnlyList<string>? SyncRecoveryMarks => Sync.SetAsideFiles.All(filePath, Path.GetFileName(filePath) + ".illisible-*");

    protected override bool Add(MemoryFact incoming, bool beside)
    {
        if (store() is not { } memory) return false;
        if (beside && memory.Get(incoming.Id) is { } here && MemoryText.Comparable(here.Text) == MemoryText.Comparable(incoming.Text))
        {
            // Both versions must fit, or nothing changes: the conflict waits for the next synchronisation (Revue Codex).
            if (!memory.CanWrite || memory.Count >= MemoryStore.MaximumFacts) return false;
            copyAfterReplace = here;
            return true;
        }
        // The same sentence twice is one memory: « keep both » adds a new identity only when the text differs.
        return memory.Add(incoming.Text, incoming.Kind, MemorySources.Backup, beside ? null : incoming.Id).Succeeded;
    }

    protected override bool Replace(MemoryFact mine, MemoryFact incoming)
    {
        if (store() is not { } memory) return false;
        var copy = copyAfterReplace;
        copyAfterReplace = null;
        var replaced = memory.Update(mine.Id, incoming.Text, incoming.Kind).Change is MemoryChange.Updated or MemoryChange.AlreadyKnown;
        if (replaced && copy?.Id == mine.Id) memory.Add(copy.Text, copy.Kind, MemorySources.Backup);
        return replaced;
    }

    protected override bool Remove(MemoryFact mine) => store()?.Delete(mine.Id) ?? false;

    /// <summary>A restore is written at once, so a measure or a quit right after finds it on disk.</summary>
    protected override void EndRestore()
    {
        try { store()?.Save(); }
        catch (Exception error) { Configuration.AppLog.Write($"memory: save after restore failed ({error.GetType().Name})"); }
    }

    protected override int RemoveAll() => store()?.DeleteAll() ?? 0;
}
