//
//  ContentCategories.cs
//  PleyCompanion (Mes données)
//
//  Notes, snippets and quicklinks as backup categories. Each one writes its own small JSON shape (not its store's
//  file: window positions, use counts and the bin stay on this PC) and restores through its store's ordinary
//  methods, so every rule a hand-typed item follows (lengths, abbreviations, http/https only) applies to an
//  imported one too.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.DataLibrary;

/// <summary>Reading helpers shared by the categories: a JSON root with « format », « version » and a list.</summary>
internal static class BackupEntryJson
{
    /// <summary>The list under <paramref name="listName"/> of a root of <paramref name="format"/>, or why not (French).</summary>
    public static (JsonArray? Items, string? Problem) ReadList(byte[] bytes, string format, int version, string listName, int maxItems)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(bytes, documentOptions: BackupJson.DocumentOptions); }
        catch (JsonException) { return (null, "Cette partie de la sauvegarde n’est pas un JSON valide."); }
        if (root is not JsonObject obj || Text(obj, "format") != format) return (null, "Cette partie de la sauvegarde a un format inconnu.");
        if (obj["version"] is not JsonValue v || !v.TryGetValue<int>(out var found) || found < 1)
            return (null, "Cette partie de la sauvegarde a un format inconnu.");
        if (found > version) return (null, "Cette partie vient d’une version plus récente de PleyCompanion.");
        if (obj[listName] is not JsonArray items) return (null, "Cette partie de la sauvegarde est vide ou abîmée.");
        if (items.Count > maxItems) return (null, $"Cette partie contient plus de {maxItems} éléments : elle est refusée.");
        return (items, null);
    }

    public static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static bool Flag(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    public static DateTimeOffset? Date(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date : null;

    public static IReadOnlyList<string> Strings(JsonObject obj, string name, int max) =>
        obj[name] is JsonArray array
            ? array.OfType<JsonValue>().Select(value => value.TryGetValue<string>(out var text) ? text : null).OfType<string>().Take(max).ToList()
            : [];

    public static byte[] Write(string format, int version, string listName, JsonArray items) =>
        JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["format"] = format, ["version"] = version, [listName] = items }, BackupJson.Options);
}

// MARK: - Notes

/// <summary>Pley Notes: the notes, without the bin, the windows' positions or the assistant's temporary answers.</summary>
public sealed class NotesDataCategory(PleyNotesStore store, StoreThread storeThread) : ItemCategory<NotesDataCategory.Note>(storeThread)
{
    public const string Format = "pleycompanion-notes";
    public const int Version = 1;
    public const int MaxNotes = 20_000;
    public const int MaxContentLength = 1_000_000;
    public const int MaxTitleLength = 300;

    public sealed record Note(string Id, string Title, string Content, bool Favorite, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt);

    public override string Id => "notes";
    public override string Title => "Notes";
    public override string Description => "Les notes de Pley Notes et le bloc-notes, sans la corbeille.";
    public override string Glyph => "";
    public override string ClearWarning => "Mettre toutes les notes à la corbeille ? Elles y restent 30 jours avant d’être effacées.";

    protected override IReadOnlyList<string> Files => [store.FilePath];

    protected override IReadOnlyList<Note> CurrentItems() =>
        store.Notes.Where(note => note.IsKept).Select(note => new Note(note.Id, note.Title, note.Content, note.Favorite, note.CreatedAt, note.UpdatedAt)).ToList();

    protected override byte[] Serialize(IReadOnlyList<Note> items) => BackupEntryJson.Write(Format, Version, "notes", new JsonArray(items.Select(note =>
        (JsonNode)new JsonObject
        {
            ["id"] = note.Id,
            ["title"] = note.Title,
            ["content"] = note.Content,
            ["favorite"] = note.Favorite,
            ["createdAt"] = note.CreatedAt?.ToString("O"),
            ["updatedAt"] = note.UpdatedAt?.ToString("O"),
        }).ToArray()));

    protected override ParsedItems<Note> Parse(byte[] bytes)
    {
        var (items, problem) = BackupEntryJson.ReadList(bytes, Format, Version, "notes", MaxNotes);
        if (items is null) return new([], [], problem);
        var notes = new List<Note>();
        var rejected = new List<string>();
        foreach (var node in items)
        {
            if (node is not JsonObject obj) { rejected.Add("Une note illisible a été ignorée."); continue; }
            var id = BackupEntryJson.Text(obj, "id");
            var title = BackupEntryJson.Text(obj, "title") ?? "";
            var content = BackupEntryJson.Text(obj, "content");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || content is null)
            { rejected.Add("Une note sans identifiant ou sans texte a été ignorée."); continue; }
            if (content.Length > MaxContentLength || title.Length > MaxTitleLength)
            { rejected.Add($"« {Shorten(title)} » est trop longue et a été ignorée."); continue; }
            if (title.Any(char.IsControl)) title = new string(title.Where(c => !char.IsControl(c)).ToArray());
            notes.Add(new Note(id, title.Trim(), content.Replace("\0", ""), BackupEntryJson.Flag(obj, "favorite"),
                BackupEntryJson.Date(obj, "createdAt"), BackupEntryJson.Date(obj, "updatedAt")));
        }
        return new(notes, rejected);
    }

    protected override string KeyOf(Note item) => item.Id;
    protected override string ContentOf(Note item) => item.Title + "\u0001" + item.Content;
    protected override string VersionOf(Note item) => ContentOf(item) + "\u0001" + item.Favorite;
    protected override string TitleOf(Note item) => item.Title.Length > 0 ? item.Title : item.Content;

    protected override bool Add(Note incoming, bool beside)
    {
        if (store.IsReadOnly) return false;
        // The island's notepad is one note: a backup's « Bloc-notes » fills it when it is empty here.
        if (!beside && incoming.Id == PleyNotesStore.ScratchpadId && store.Find(PleyNotesStore.ScratchpadId) is null)
        {
            store.UpdateScratchpad(incoming.Content);
            return true;
        }
        // A note of the same identity in the bin (removed here, changed on another PC): it comes back with the new text,
        // rather than as a second note under another identity.
        if (!beside && store.Find(incoming.Id) is { IsDeleted: true } binned)
        {
            store.Restore(binned.Id);
            return Replace(new Note(binned.Id, binned.Title, binned.Content, binned.Favorite, binned.CreatedAt, binned.UpdatedAt), incoming);
        }
        var title = beside ? $"{incoming.Title} {BesideMark("(importée)")}".Trim() : incoming.Title;
        // A normal add keeps the backup's identity, so a later restore of the same backup finds this note again.
        var created = store.Create(title, incoming.Content, NoteOrigin.Personal, isKept: true, window: store.NewWindow(isOpen: false),
            preferredId: beside || incoming.Id == PleyNotesStore.ScratchpadId ? null : incoming.Id);
        if (incoming.Favorite) store.SetFavorite(created.Id, true);
        return true;
    }

    protected override bool Replace(Note mine, Note incoming)
    {
        if (store.IsReadOnly) return false;
        if (store.Find(mine.Id) is { IsDeleted: true }) store.Restore(mine.Id);
        var done = store.Edit(mine.Id, incoming.Title, incoming.Content);
        if (done) store.SetFavorite(mine.Id, incoming.Favorite);
        return done;
    }

    // Pley Sync: a store that could not read notes.json is read-only, and never synchronised.
    // Notes kept in the Obsidian vault travel with the vault's own synchronisation: one mechanism per file (Espace personnel).
    public override bool CanSync => !store.IsReadOnly && !store.VaultIsSource;

    public override string? SyncedElsewhere => store.VaultIsSource ? "Vos notes sont dans votre coffre Obsidian : elles passent d’un PC à l’autre avec la synchronisation du coffre." : null;

    /// <summary>notes.json.illisible-20261202-090000 and the like (PleyNotesStore.SetAside).</summary>
    public override IReadOnlyList<string>? SyncRecoveryMarks => Sync.SetAsideFiles.All(store.FilePath, Path.GetFileName(store.FilePath) + ".illisible-*");

    // Pley Sync: a note removed on another PC goes to this PC's bin too (30 days to get it back).
    protected override bool Remove(Note mine) => !store.IsReadOnly && store.MoveToBin(mine.Id);

    protected override int RemoveAll()
    {
        if (store.IsReadOnly) return 0;
        var removed = 0;
        foreach (var note in store.Notes) if (store.MoveToBin(note.Id)) removed++;
        return removed;
    }
}

// MARK: - Snippets

/// <summary>Snippets (« Extraits »): title, text, keywords, abbreviation, category and favourite; use counts stay here.</summary>
public sealed class SnippetsDataCategory(SnippetStore store, StoreThread storeThread) : ItemCategory<Snippet>(storeThread)
{
    /// <summary>The copy of an unreadable file, or of one with damaged entries, kept beside it before the store went on.</summary>
    public override IReadOnlyList<string>? SyncRecoveryMarks => Sync.SetAsideFiles.UnreadableCopies(store.FilePath);

    public override string Id => "snippets";
    public override string Title => "Extraits";
    public override string Description => "Les textes réutilisables du lanceur, avec leurs abréviations.";
    public override string Glyph => "";
    public override string ClearWarning => "Supprimer tous les extraits ? Cette action est définitive.";

    protected override IReadOnlyList<string> Files => [store.FilePath];
    protected override IReadOnlyList<Snippet> CurrentItems() => store.All;

    // The export is the snippets' own exchange format, readable by the Extraits window's import too.
    protected override byte[] Serialize(IReadOnlyList<Snippet> items) => SnippetExchange.Export(items);

    protected override ParsedItems<Snippet> Parse(byte[] bytes)
    {
        if (bytes.LongLength > SnippetExchange.MaxImportBytes) return new([], [], "Les extraits de cette sauvegarde sont trop volumineux.");
        JsonNode? root;
        try { root = JsonNode.Parse(bytes, documentOptions: BackupJson.DocumentOptions); }
        catch (JsonException) { return new([], [], "Cette partie de la sauvegarde n’est pas un JSON valide."); }
        if (root is not JsonObject obj || BackupEntryJson.Text(obj, "format") != SnippetStore.FormatName || obj["snippets"] is not JsonArray array)
            return new([], [], "Cette partie de la sauvegarde a un format inconnu.");
        if (obj["version"] is JsonValue version && version.TryGetValue<int>(out var number) && number > SnippetStore.FormatVersion)
            return new([], [], "Cette partie vient d’une version plus récente de PleyCompanion.");
        if (array.Count > SnippetExchange.MaxImportCount) return new([], [], $"Cette partie contient plus de {SnippetExchange.MaxImportCount} extraits.");
        var snippets = new List<Snippet>();
        var rejected = new List<string>();
        foreach (var node in array)
        {
            if (node is not JsonObject entry || BackupEntryJson.Text(entry, "content") is not { } content
                || !Guid.TryParse(BackupEntryJson.Text(entry, "id"), out var id))
            { rejected.Add("Un extrait illisible a été ignoré."); continue; }
            var draft = new SnippetDraft(BackupEntryJson.Text(entry, "title") ?? "", content,
                BackupEntryJson.Strings(entry, "keywords", SnippetRules.MaxKeywords + 1), BackupEntryJson.Text(entry, "abbreviation"),
                BackupEntryJson.Text(entry, "category"), BackupEntryJson.Flag(entry, "favorite"));
            // Checked as if typed (lengths, characters), without comparing abbreviations here: that is the store's job.
            var validation = SnippetRules.Validate(draft with { Abbreviation = null }, []);
            if (!validation.IsValid) { rejected.Add($"« {Shorten(draft.Title.Length > 0 ? draft.Title : content)} » : {validation.Errors[0]}"); continue; }
            var cleaned = validation.Cleaned!;
            snippets.Add(new Snippet
            {
                Id = id, Title = cleaned.Title, Content = cleaned.Content, Keywords = cleaned.Keywords ?? [],
                Abbreviation = string.IsNullOrWhiteSpace(draft.Abbreviation) ? null : draft.Abbreviation.Trim(),
                Category = cleaned.Category, IsFavorite = cleaned.IsFavorite,
            });
        }
        return new(snippets, rejected);
    }

    protected override string KeyOf(Snippet item) => item.Id.ToString("N");
    protected override string ContentOf(Snippet item) => item.Title.ToLowerInvariant() + "\u0001" + item.Content;
    protected override string VersionOf(Snippet item) => string.Join("\u0001", item.Title, item.Content, string.Join('\u0002', item.Keywords),
        item.Abbreviation ?? "", item.Category ?? "", item.IsFavorite);
    protected override string TitleOf(Snippet item) => item.Title.Length > 0 ? item.Title : item.Content;

    private static SnippetDraft Draft(Snippet snippet, string? title = null, bool keepAbbreviation = true) =>
        new(title ?? snippet.Title, snippet.Content, snippet.Keywords, keepAbbreviation ? snippet.Abbreviation : null, snippet.Category, snippet.IsFavorite);

    protected override bool Add(Snippet incoming, bool beside)
    {
        var draft = beside ? Draft(incoming, $"{incoming.Title} {BesideMark("(importé)")}".Trim(), keepAbbreviation: false) : Draft(incoming);
        // A normal add keeps the backup's identity, so a later restore of the same backup finds this snippet again.
        Guid? id = beside ? null : incoming.Id;
        var change = store.Add(draft, id);
        // An abbreviation already taken here: the snippet comes without it rather than not at all.
        if (!change.Succeeded && draft.Abbreviation is not null) change = store.Add(draft with { Abbreviation = null }, id);
        return change.Succeeded;
    }

    protected override bool Replace(Snippet mine, Snippet incoming)
    {
        var change = store.Update(mine.Id, Draft(incoming));
        if (!change.Succeeded && incoming.Abbreviation is not null) change = store.Update(mine.Id, Draft(incoming, keepAbbreviation: false));
        return change.Succeeded;
    }

    protected override bool Remove(Snippet mine) => store.Delete(mine.Id) is not null;

    protected override int RemoveAll() => store.All.Count(snippet => store.Delete(snippet.Id) is not null);
}

// MARK: - Quicklinks

/// <summary>Quicklinks (« Liens rapides »): name, address, keywords, icon and favourite.</summary>
public sealed class QuicklinksDataCategory(QuicklinkStore store, StoreThread storeThread) : ItemCategory<Quicklink>(storeThread)
{
    /// <summary>The copy of an unreadable file, or of one with damaged entries, kept beside it before the store went on.</summary>
    public override IReadOnlyList<string>? SyncRecoveryMarks => Sync.SetAsideFiles.UnreadableCopies(store.FilePath);

    public const string Format = "pleycompanion-quicklinks";
    public const int Version = 1;

    public override string Id => "quicklinks";
    public override string Title => "Liens rapides";
    public override string Description => "Les sites et recherches ouverts depuis le lanceur.";
    public override string Glyph => "";
    public override string ClearWarning => "Supprimer tous les liens rapides ? Cette action est définitive.";

    protected override IReadOnlyList<string> Files => [store.FilePath];
    protected override IReadOnlyList<Quicklink> CurrentItems() => store.Links;

    protected override byte[] Serialize(IReadOnlyList<Quicklink> items) => BackupEntryJson.Write(Format, Version, "links", new JsonArray(items.Select(link =>
        (JsonNode)new JsonObject
        {
            ["id"] = link.Id,
            ["name"] = link.Name,
            ["url"] = link.Url,
            ["icon"] = link.Icon,
            ["keywords"] = new JsonArray(link.Keywords.Select(keyword => (JsonNode)keyword).ToArray()),
            ["favorite"] = link.Favorite,
        }).ToArray()));

    protected override ParsedItems<Quicklink> Parse(byte[] bytes)
    {
        var (items, problem) = BackupEntryJson.ReadList(bytes, Format, Version, "links", QuicklinkStore.MaxLinks);
        if (items is null) return new([], [], problem);
        var links = new List<Quicklink>();
        var rejected = new List<string>();
        foreach (var node in items)
        {
            if (node is not JsonObject obj || BackupEntryJson.Text(obj, "id") is not { Length: > 0 and <= 64 } id)
            { rejected.Add("Un lien illisible a été ignoré."); continue; }
            var draft = new QuicklinkDraft(BackupEntryJson.Text(obj, "name") ?? "", BackupEntryJson.Text(obj, "url") ?? "",
                string.Join(' ', BackupEntryJson.Strings(obj, "keywords", QuicklinkDraft.MaxKeywords + 1)),
                BackupEntryJson.Text(obj, "icon"), BackupEntryJson.Flag(obj, "favorite"));
            // http and https only, a real host: the same check as a link typed by hand.
            var validation = draft.Validate();
            if (!validation.IsValid) { rejected.Add($"« {Shorten(draft.Name)} » : {validation.Errors.Values.First()}"); continue; }
            links.Add(new Quicklink
            {
                Id = id, Name = validation.Name, Url = validation.Url!, Icon = validation.Icon,
                Keywords = validation.Keywords, Favorite = validation.Favorite,
            });
        }
        return new(links, rejected);
    }

    protected override string KeyOf(Quicklink item) => item.Id;
    protected override string ContentOf(Quicklink item) => item.Name.ToLowerInvariant() + "\u0001" + item.Url;
    protected override string VersionOf(Quicklink item) => string.Join("\u0001", item.Name, item.Url, item.Icon ?? "",
        string.Join('\u0002', item.Keywords), item.Favorite);
    protected override string TitleOf(Quicklink item) => item.Name;
    protected override string SensitiveTextOf(Quicklink item) => item.Url;

    private static QuicklinkDraft Draft(Quicklink link, string? name = null) =>
        new(name ?? link.Name, link.Url, string.Join(' ', link.Keywords), link.Icon, link.Favorite);

    protected override bool Add(Quicklink incoming, bool beside)
    {
        var name = beside ? $"{incoming.Name} {BesideMark("(importé)")}" : incoming.Name;
        if (name.Length > QuicklinkDraft.MaxNameLength) name = name[..QuicklinkDraft.MaxNameLength];
        // A normal add keeps the backup's identity, so a later restore of the same backup finds this link again.
        return store.Add(Draft(incoming, name), beside ? null : incoming.Id).Succeeded;
    }

    protected override bool Replace(Quicklink mine, Quicklink incoming) => store.Update(mine.Id, Draft(incoming)).Succeeded;

    protected override bool Remove(Quicklink mine) => store.Remove(mine.Id);

    protected override int RemoveAll() => store.Links.Count(link => store.Remove(link.Id));
}
