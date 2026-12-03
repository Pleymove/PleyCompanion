//
//  SnippetStore.cs
//  PleyCompanion (Extraits de texte)
//
//  The snippets, kept in memory and in one JSON file on this PC:
//  %LOCALAPPDATA%\PleyCompanion\snippets\snippets.json. Every change is written at once (atomically),
//  after the previous file was kept as snippets.json.bak, so a crash or a bad edit never costs more
//  than the last change. Nothing here ever deletes the person's data:
//  - a file that cannot be read is copied aside (snippets.illisible-<date>.json) before the store
//    starts empty, and if that copy fails the store refuses to write rather than overwrite it;
//  - a file written by a newer PleyCompanion (a Beta, then a return to Stable) is read as far as it
//    can be and never written, so going back a version does not lose fields it does not know.
//  Safe from any thread; Changed is raised on the thread that made the change, outside the lock.
//

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Snippets;

/// <summary>Why the store could not use its file as it is.</summary>
public enum SnippetStoreProblem
{
    None,
    /// <summary>The file is not valid JSON or could not be read: a copy was set aside and the store started empty.</summary>
    Unreadable,
    /// <summary>The file was unreadable and could not even be copied aside: the store does not write, to keep it.</summary>
    UnreadableNotSetAside,
    /// <summary>A newer version wrote the file: it is read, never written.</summary>
    NewerFormat,
}

/// <summary>The result of an add or an edit: the saved snippet, or the reasons it was refused (French).</summary>
public sealed record SnippetChange(Snippet? Snippet, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Snippet is not null;

    internal static SnippetChange Refused(params string[] errors) => new(null, errors);
}

/// <summary>What an import did. Existing snippets are never changed by an import.</summary>
public sealed record SnippetImportReport(int Added, int Duplicates, int AbbreviationsDropped, IReadOnlyList<string> Rejected)
{
    /// <summary>One French sentence for the window's status line.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Added == 0 ? "Aucun extrait ajouté" : Added == 1 ? "1 extrait ajouté" : $"{Added} extraits ajoutés" };
            if (Duplicates > 0) parts.Add(Duplicates == 1 ? "1 déjà présent" : $"{Duplicates} déjà présents");
            if (AbbreviationsDropped > 0) parts.Add(AbbreviationsDropped == 1 ? "1 abréviation retirée car déjà prise" : $"{AbbreviationsDropped} abréviations retirées car déjà prises");
            if (Rejected.Count > 0) parts.Add(Rejected.Count == 1 ? "1 extrait ignoré" : $"{Rejected.Count} extraits ignorés");
            return string.Join(", ", parts) + ".";
        }
    }
}

public sealed class SnippetStore
{
    /// <summary>The file format this version reads and writes.</summary>
    public const int FormatVersion = 1;

    /// <summary>The "format" field of the file and of exports.</summary>
    public const string FormatName = "pleycompanion-snippets";

    /// <summary>%LOCALAPPDATA%\PleyCompanion\snippets</summary>
    public static string DefaultDirectory => Path.Combine(OpenClickyPaths.AppDataDirectory, "snippets");

    /// <summary>%LOCALAPPDATA%\PleyCompanion\snippets\snippets.json</summary>
    public static string DefaultFilePath => Path.Combine(DefaultDirectory, "snippets.json");

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object stateLock = new();
    private readonly Func<DateTimeOffset> now;
    private List<Snippet> snippets = [];

    public SnippetStore(string? filePath = null, Func<DateTimeOffset>? now = null)
    {
        FilePath = filePath ?? DefaultFilePath;
        this.now = now ?? (() => DateTimeOffset.Now);
        Load();
    }

    public string FilePath { get; }

    public string BackupPath => FilePath + ".bak";

    public SnippetStoreProblem Problem { get; private set; }

    /// <summary>Where the unreadable file was copied, when it was.</summary>
    public string? SetAsidePath { get; private set; }

    /// <summary>True when the file must not be written (see <see cref="SnippetStoreProblem"/>).</summary>
    public bool IsReadOnly => Problem is SnippetStoreProblem.NewerFormat or SnippetStoreProblem.UnreadableNotSetAside;

    /// <summary>The last write's error, in French, or null when the file is up to date.</summary>
    public string? LastSaveError { get; private set; }

    /// <summary>A French sentence about <see cref="Problem"/> for the window, or null.</summary>
    public string? ProblemMessage => Problem switch
    {
        SnippetStoreProblem.Unreadable => $"Le fichier des extraits était illisible. Une copie a été conservée : {SetAsidePath}",
        SnippetStoreProblem.UnreadableNotSetAside => "Le fichier des extraits est illisible et n’a pas pu être copié. Les modifications ne seront pas enregistrées pour ne rien écraser.",
        SnippetStoreProblem.NewerFormat => "Ces extraits ont été enregistrés par une version plus récente de PleyCompanion. Ils restent consultables, mais les modifications sont désactivées pour ne rien perdre.",
        _ => null,
    };

    /// <summary>Something changed (added, edited, deleted, favourite, use count, import).</summary>
    public event Action? Changed;

    /// <summary>A copy of every snippet, in the file's order (oldest first).</summary>
    public IReadOnlyList<Snippet> All
    {
        get { lock (stateLock) return snippets.ToArray(); }
    }

    public int Count
    {
        get { lock (stateLock) return snippets.Count; }
    }

    public Snippet? Get(Guid id)
    {
        lock (stateLock) return snippets.Find(snippet => snippet.Id == id);
    }

    /// <summary>The snippet whose abbreviation is exactly <paramref name="abbreviation"/> (case-sensitive), or null.</summary>
    public Snippet? FindByAbbreviation(string abbreviation)
    {
        lock (stateLock) return snippets.Find(snippet => snippet.Abbreviation == abbreviation);
    }

    /// <summary>The categories in use, sorted the French way.</summary>
    public IReadOnlyList<string> Categories
    {
        get
        {
            lock (stateLock)
            {
                return snippets.Select(snippet => snippet.Category).OfType<string>()
                    .Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .Order(StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), ignoreCase: true))
                    .ToArray();
            }
        }
    }

    /// <param name="preferredId">An identity to keep (a snippet restored from a backup), used only when no snippet here has it.</param>
    public SnippetChange Add(SnippetDraft draft, Guid? preferredId = null)
    {
        Snippet added;
        lock (stateLock)
        {
            if (ReadOnlyRefusal() is { } refusal) return refusal;
            var validation = SnippetRules.Validate(draft, snippets);
            if (!validation.IsValid) return new SnippetChange(null, validation.Errors);
            var cleaned = validation.Cleaned!;
            var time = now();
            added = new Snippet
            {
                Id = preferredId is { } wanted && wanted != Guid.Empty && snippets.All(existing => existing.Id != wanted) ? wanted : Guid.NewGuid(),
                Title = cleaned.Title,
                Content = cleaned.Content,
                Keywords = cleaned.Keywords ?? [],
                Abbreviation = cleaned.Abbreviation,
                Category = cleaned.Category,
                IsFavorite = cleaned.IsFavorite,
                CreatedAt = time,
                UpdatedAt = time,
            };
            snippets.Add(added);
            SaveLocked();
        }
        Changed?.Invoke();
        return new SnippetChange(added, []);
    }

    public SnippetChange Update(Guid id, SnippetDraft draft)
    {
        Snippet updated;
        lock (stateLock)
        {
            if (ReadOnlyRefusal() is { } refusal) return refusal;
            var index = snippets.FindIndex(snippet => snippet.Id == id);
            if (index < 0) return SnippetChange.Refused("Cet extrait n’existe plus.");
            var validation = SnippetRules.Validate(draft, snippets.Where(snippet => snippet.Id != id));
            if (!validation.IsValid) return new SnippetChange(null, validation.Errors);
            var cleaned = validation.Cleaned!;
            var existing = snippets[index];
            updated = existing with
            {
                Title = cleaned.Title,
                Content = cleaned.Content,
                Keywords = cleaned.Keywords ?? [],
                Abbreviation = cleaned.Abbreviation,
                Category = cleaned.Category,
                IsFavorite = cleaned.IsFavorite,
                UpdatedAt = now(),
            };
            snippets[index] = updated;
            SaveLocked();
        }
        Changed?.Invoke();
        return new SnippetChange(updated, []);
    }

    /// <summary>Removes a snippet and returns it, so the window can offer to undo (<see cref="Restore"/>). Null when it was not there.</summary>
    public Snippet? Delete(Guid id)
    {
        Snippet removed;
        lock (stateLock)
        {
            if (IsReadOnly) return null;
            var index = snippets.FindIndex(snippet => snippet.Id == id);
            if (index < 0) return null;
            removed = snippets[index];
            snippets.RemoveAt(index);
            SaveLocked();
        }
        Changed?.Invoke();
        return removed;
    }

    /// <summary>Puts back a deleted snippet as it was. Its abbreviation is dropped if another snippet took it meanwhile.</summary>
    public bool Restore(Snippet removed)
    {
        lock (stateLock)
        {
            if (IsReadOnly || snippets.Any(snippet => snippet.Id == removed.Id)) return false;
            var restored = removed;
            if (removed.Abbreviation is { } abbreviation &&
                !SnippetRules.Validate(new SnippetDraft(removed.Title, removed.Content, removed.Keywords, abbreviation), snippets).IsValid)
                restored = removed with { Abbreviation = null };
            snippets.Add(restored);
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public bool SetFavorite(Guid id, bool isFavorite) => Change(id, snippet =>
        snippet.IsFavorite == isFavorite ? null : snippet with { IsFavorite = isFavorite, UpdatedAt = now() });

    /// <summary>Counts a copy, a paste or an expansion (used to rank the launcher's results). Not an edit: UpdatedAt stays.</summary>
    public bool RecordUse(Guid id) => Change(id, snippet => snippet with { UseCount = snippet.UseCount + 1, LastUsedAt = now() });

    /// <summary>
    /// Adds imported snippets without ever changing an existing one: the same title with the same text is a duplicate
    /// and is skipped; an abbreviation already taken is dropped (the snippet is still added); an invalid one is skipped.
    /// </summary>
    public SnippetImportReport Import(IEnumerable<SnippetDraft> drafts)
    {
        int added = 0, duplicates = 0, abbreviationsDropped = 0;
        var rejected = new List<string>();
        lock (stateLock)
        {
            if (IsReadOnly) return new SnippetImportReport(0, 0, 0, [ProblemMessage ?? "Les extraits ne peuvent pas être modifiés."]);
            var time = now();
            foreach (var draft in drafts)
            {
                var title = SnippetRules.CollapseSpaces(draft.Title ?? "");
                if (snippets.Any(snippet => snippet.Content == draft.Content &&
                        (title.Length == 0 || string.Equals(snippet.Title, title, StringComparison.CurrentCultureIgnoreCase))))
                {
                    duplicates++;
                    continue;
                }
                var validation = SnippetRules.Validate(draft, snippets);
                if (!validation.IsValid && draft.Abbreviation is { Length: > 0 })
                {
                    var withoutAbbreviation = SnippetRules.Validate(draft with { Abbreviation = null }, snippets);
                    if (withoutAbbreviation.IsValid)
                    {
                        validation = withoutAbbreviation;
                        abbreviationsDropped++;
                    }
                }
                if (!validation.IsValid)
                {
                    rejected.Add($"{(title.Length > 0 ? title : SnippetRules.FirstLine(draft.Content ?? "", 40))} : {validation.Errors[0]}");
                    continue;
                }
                var cleaned = validation.Cleaned!;
                snippets.Add(new Snippet
                {
                    Id = Guid.NewGuid(),
                    Title = cleaned.Title,
                    Content = cleaned.Content,
                    Keywords = cleaned.Keywords ?? [],
                    Abbreviation = cleaned.Abbreviation,
                    Category = cleaned.Category,
                    IsFavorite = cleaned.IsFavorite,
                    CreatedAt = time,
                    UpdatedAt = time,
                });
                added++;
            }
            if (added > 0) SaveLocked();
        }
        if (added > 0) Changed?.Invoke();
        return new SnippetImportReport(added, duplicates, abbreviationsDropped, rejected);
    }

    private bool Change(Guid id, Func<Snippet, Snippet?> change)
    {
        lock (stateLock)
        {
            if (IsReadOnly) return false;
            var index = snippets.FindIndex(snippet => snippet.Id == id);
            if (index < 0) return false;
            var changed = change(snippets[index]);
            if (changed is null) return false;
            snippets[index] = changed;
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    private SnippetChange? ReadOnlyRefusal() =>
        IsReadOnly ? SnippetChange.Refused(ProblemMessage ?? "Les extraits ne peuvent pas être modifiés.") : null;

    // MARK: the file

    /// <summary>The file's shape: also the export format (see <see cref="SnippetExchange"/>).</summary>
    internal sealed class SnippetFile
    {
        [JsonPropertyName("format")] public string? Format { get; set; }
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("snippets")] public List<Snippet>? Snippets { get; set; }
    }

    private void Load()
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(FilePath)) return;
            bytes = File.ReadAllBytes(FilePath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Locked or denied: nothing was read, so nothing may be written over it.
            AppLog.Write($"snippets: not read ({error.GetType().Name})");
            Problem = SnippetStoreProblem.UnreadableNotSetAside;
            return;
        }
        SnippetFile? file;
        try { file = JsonSerializer.Deserialize<SnippetFile>(bytes, JsonOptions); }
        catch (JsonException error)
        {
            AppLog.Write($"snippets: file is not valid JSON ({error.Message})");
            SetAside();
            return;
        }
        if (file?.Snippets is null)
        {
            SetAside();
            return;
        }
        if (file.Version > FormatVersion) Problem = SnippetStoreProblem.NewerFormat;
        snippets = Sanitized(file.Snippets);
    }

    /// <summary>Keeps what can be used of a loaded list: an id for each, no duplicate id, keywords never null.</summary>
    internal static List<Snippet> Sanitized(IEnumerable<Snippet?> loaded)
    {
        var kept = new List<Snippet>();
        var ids = new HashSet<Guid>();
        foreach (var snippet in loaded)
        {
            if (snippet is null) continue;
            var fixedUp = snippet with
            {
                Id = snippet.Id == Guid.Empty || ids.Contains(snippet.Id) ? Guid.NewGuid() : snippet.Id,
                Title = snippet.Title ?? "",
                Content = snippet.Content ?? "",
                Keywords = snippet.Keywords?.Where(keyword => !string.IsNullOrWhiteSpace(keyword)).ToArray() ?? [],
                UseCount = Math.Max(0, snippet.UseCount),
            };
            ids.Add(fixedUp.Id);
            kept.Add(fixedUp);
        }
        return kept;
    }

    private void SetAside()
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        var copy = Path.Combine(directory, $"snippets.illisible-{now():yyyyMMdd-HHmmss}.json");
        try
        {
            File.Copy(FilePath, copy, overwrite: false);
            SetAsidePath = copy;
            Problem = SnippetStoreProblem.Unreadable;
            AppLog.Write("snippets: unreadable file copied aside, starting empty");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Problem = SnippetStoreProblem.UnreadableNotSetAside;
            AppLog.Write($"snippets: unreadable file could not be copied aside ({error.GetType().Name}); store is read-only");
        }
    }

    private void SaveLocked()
    {
        if (IsReadOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            if (File.Exists(FilePath)) File.Copy(FilePath, BackupPath, overwrite: true);
            AtomicFile.WriteAllBytes(FilePath, Serialize(snippets));
            LastSaveError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LastSaveError = "Les extraits n’ont pas pu être enregistrés sur le disque. La prochaine modification réessaiera.";
            AppLog.Write($"snippets: not saved ({error.GetType().Name}: {error.Message})");
        }
    }

    internal static byte[] Serialize(IEnumerable<Snippet> snippets) =>
        JsonSerializer.SerializeToUtf8Bytes(new SnippetFile { Format = FormatName, Version = FormatVersion, Snippets = snippets.ToList() }, JsonOptions);
}
