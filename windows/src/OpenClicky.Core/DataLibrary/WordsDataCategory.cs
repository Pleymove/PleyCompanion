//
//  WordsDataCategory.cs
//  PleyCompanion (Mes données)
//
//  « Vos mots » of dictation: the personal dictionary (names and terms spelled your way), the spoken shortcuts and
//  the writing styles of each app. Backed up in the dictation folder's own JSON shapes; restored through
//  DictationSpaceStore.Update, which writes the three files whole.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Dictation;

namespace OpenClicky.Core.DataLibrary;

public sealed class WordsDataCategory(DictationSpaceStore store, StoreThread storeThread) : ItemCategory<WordsDataCategory.Word>(storeThread)
{
    public const string Format = "pleycompanion-words";
    public const int Version = 1;
    public const int MaxItems = 10_000;
    public const int MaxTextLength = 20_000;

    /// <summary>One item: a dictionary term, a spoken shortcut or a style, with its JSON as the dictation files hold it.</summary>
    public sealed record Word(string Kind, string Key, string Title, string Text, JsonNode Json);

    public override string Id => "words";
    public override string Title => "Mots et styles de dictée";
    public override string Description => "Votre dictionnaire personnel, vos raccourcis vocaux et le style d’écriture de chaque application.";
    public override string Glyph => "";
    public override string ClearWarning => "Effacer votre dictionnaire personnel et vos raccourcis vocaux ? Les styles d’écriture sont gardés.";

    protected override IReadOnlyList<string> Files => [store.DirectoryPath];

    private static Word Term(DictionaryTerm term) =>
        new("term", term.Id.ToString("N"), term.Written, term.Written + "\u0001" + string.Join('|', term.HeardAs), JsonSerializer.SerializeToNode(term)!);

    private static Word Shortcut(SpokenShortcut shortcut) =>
        new("shortcut", shortcut.Id.ToString("N"), shortcut.Trigger, shortcut.Trigger + "\u0001" + shortcut.Replacement, JsonSerializer.SerializeToNode(shortcut)!);

    private static Word Style(DictationStyle style) =>
        new("style", style.Id, style.Name, style.Name + "\u0001" + style.Tagline + "\u0001" + style.Rules + "\u0001" + style.SentenceCase + style.RemoveFillers + style.PolishWithModel
            + "\u0001" + string.Join('|', style.AppProcessNames), JsonSerializer.SerializeToNode(style)!);

    protected override IReadOnlyList<Word> CurrentItems()
    {
        var space = store.Space;
        return [.. space.Dictionary.Select(Term), .. space.Shortcuts.Select(Shortcut), .. space.Styles.Select(Style)];
    }

    protected override byte[] Serialize(IReadOnlyList<Word> items)
    {
        JsonArray Of(string kind) => new(items.Where(item => item.Kind == kind).Select(item => item.Json.DeepClone()).ToArray());
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["dictionary"] = Of("term"),
            ["shortcuts"] = Of("shortcut"),
            ["styles"] = Of("style"),
        }, BackupJson.Options);
    }

    protected override ParsedItems<Word> Parse(byte[] bytes)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(bytes, documentOptions: BackupJson.DocumentOptions); }
        catch (JsonException) { return new([], [], "Cette partie de la sauvegarde n’est pas un JSON valide."); }
        if (root is not JsonObject obj || BackupEntryJson.Text(obj, "format") != Format) return new([], [], "Cette partie de la sauvegarde a un format inconnu.");
        if (obj["version"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version < 1) return new([], [], "Cette partie de la sauvegarde a un format inconnu.");
        if (version > Version) return new([], [], "Cette partie vient d’une version plus récente de PleyCompanion.");
        var words = new List<Word>();
        var rejected = new List<string>();
        void Read<T>(string list, Func<T, Word?> check) where T : class
        {
            if (obj[list] is not JsonArray array) return;
            foreach (var node in array)
            {
                if (words.Count >= MaxItems) { rejected.Add("Trop de mots dans la sauvegarde : la suite est ignorée."); return; }
                T? item = null;
                try { item = node?.Deserialize<T>(); }
                catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException or FormatException) { }
                if (item is null || check(item) is not { } word) { rejected.Add("Un mot ou un style illisible a été ignoré."); continue; }
                words.Add(word);
            }
        }
        Read<DictionaryTerm>("dictionary", term =>
            term.Id != Guid.Empty && term.Written.Trim().Length is > 0 and <= 200 && term.HeardAs.Count <= 50 && term.HeardAs.All(heard => heard.Length <= 200)
                ? Term(new DictionaryTerm(term.Written.Trim(), term.HeardAs.Where(heard => heard.Trim().Length > 0).Select(heard => heard.Trim()), term.Id, term.CreatedAt))
                : null);
        Read<SpokenShortcut>("shortcuts", shortcut =>
            shortcut.Id != Guid.Empty && shortcut.Trigger.Trim().Length is > 0 and <= 200 && shortcut.Replacement.Length <= MaxTextLength
                ? Shortcut(new SpokenShortcut(shortcut.Trigger.Trim(), shortcut.Replacement, shortcut.Id, shortcut.CreatedAt))
                : null);
        Read<DictationStyle>("styles", style =>
            style.Id.Length is > 0 and <= 64 && style.Name.Trim().Length is > 0 and <= 120 && style.Rules.Length <= MaxTextLength
            && style.Tagline.Length <= 500 && style.AppProcessNames.Count <= 200 && style.AppProcessNames.All(name => name.Length <= 260)
                ? Style(style.Clone())
                : null);
        return new(words, rejected.Distinct().ToList());
    }

    protected override string KeyOf(Word item) => item.Kind + ":" + item.Key;
    protected override string ContentOf(Word item) => item.Kind + ":" + item.Text;
    protected override string TitleOf(Word item) => item.Title;

    // A restore collects its changes and writes the three files once (DictationSpaceStore.Update).
    private List<(Word Word, bool Beside, bool Remove, string Mark)>? pending;

    protected override void BeginRestore() => pending = [];

    protected override void EndRestore()
    {
        var changes = pending;
        pending = null;
        if (changes is not { Count: > 0 }) return;
        store.Update(space =>
        {
            foreach (var (word, beside, remove, mark) in changes)
            {
                if (remove)
                {
                    // Pley Sync: removed on another PC.
                    switch (word.Kind)
                    {
                        case "term": space.Dictionary.RemoveAll(existing => existing.Id.ToString("N") == word.Key); break;
                        case "shortcut": space.Shortcuts.RemoveAll(existing => existing.Id.ToString("N") == word.Key); break;
                        case "style": space.Styles.RemoveAll(existing => existing.Id == word.Key); break;
                    }
                    continue;
                }
                switch (word.Kind)
                {
                    case "term":
                        var term = word.Json.Deserialize<DictionaryTerm>()!;
                        if (beside) term = new DictionaryTerm(term.Written, term.HeardAs);
                        space.Dictionary.RemoveAll(existing => existing.Id == term.Id);
                        space.Dictionary.Add(term);
                        break;
                    case "shortcut":
                        var shortcut = word.Json.Deserialize<SpokenShortcut>()!;
                        if (beside) shortcut = new SpokenShortcut(shortcut.Trigger, shortcut.Replacement);
                        space.Shortcuts.RemoveAll(existing => existing.Id == shortcut.Id);
                        space.Shortcuts.Add(shortcut);
                        break;
                    case "style":
                        var style = word.Json.Deserialize<DictationStyle>()!;
                        if (beside)
                        {
                            style.Id = Guid.NewGuid().ToString().ToUpperInvariant();
                            style.Name = $"{style.Name} {mark}";
                            // An app belongs to one style: the copy starts with none.
                            style.AppProcessNames = [];
                        }
                        else
                        {
                            // The restored style takes its apps back from whichever style has them here.
                            foreach (var other in space.Styles.Where(existing => existing.Id != style.Id))
                                other.AppProcessNames.RemoveAll(name => style.AppProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase));
                        }
                        var index = space.Styles.FindIndex(existing => existing.Id == style.Id);
                        if (index >= 0) space.Styles[index] = style; else space.Styles.Add(style);
                        break;
                }
            }
        });
    }

    protected override bool Add(Word incoming, bool beside)
    {
        // The mark is read now (« (importé) », or a sync's conflict copy): the files are written once, at the end.
        pending?.Add((incoming, beside, false, BesideMark("(importé)")));
        return pending is not null;
    }

    protected override bool Remove(Word mine)
    {
        pending?.Add((mine, false, true, ""));
        return pending is not null;
    }

    protected override bool Replace(Word mine, Word incoming) => Add(incoming, beside: false);

    protected override int RemoveAll()
    {
        var space = store.Space;
        var count = space.Dictionary.Count + space.Shortcuts.Count;
        store.Update(changed =>
        {
            changed.Dictionary.Clear();
            changed.Shortcuts.Clear();
        });
        return count;
    }

    /// <summary>Only the dictionary and the shortcuts count as items (the styles are always there).</summary>
    public override DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, _, complete) = DiskUsage.Measure(Files, cancellationToken);
        var count = StoreThread.Run(() => store.Space.Dictionary.Count + store.Space.Shortcuts.Count);
        return new DataUsage(bytes, count, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }
}
