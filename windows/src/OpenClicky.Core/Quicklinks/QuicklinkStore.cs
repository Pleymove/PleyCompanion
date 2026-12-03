// The quicklinks on this PC: one small JSON file, %LOCALAPPDATA%\PleyCompanion\quicklinks.json, read once
// and rewritten whole (atomically) after each change. Nothing here ever deletes the person's links by
// accident: a file that cannot be read is copied aside before anything new is written, and a file written
// by a newer PleyCompanion is left untouched.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Quicklinks;

/// <summary>The result of an add or an edit.</summary>
/// <param name="Link">The link as saved (in memory at least), or null when the draft was refused.</param>
/// <param name="Errors">One French message per faulty field.</param>
/// <param name="SaveError">Set when the link was kept in memory but could not be written to disk.</param>
public sealed record QuicklinkEditResult(Quicklink? Link, IReadOnlyDictionary<QuicklinkField, string> Errors, string? SaveError = null)
{
    public bool Succeeded => Link is not null;
}

/// <summary>What an import did. Existing links are never changed by an import.</summary>
public sealed record QuicklinkImportReport(int Added, int Duplicates, IReadOnlyList<string> Rejected, string? SaveError)
{
    /// <summary>One French sentence for the window's status line.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Added == 0 ? "Aucun lien ajouté" : Added == 1 ? "1 lien ajouté" : $"{Added} liens ajoutés" };
            if (Duplicates > 0) parts.Add(Duplicates == 1 ? "1 déjà présent" : $"{Duplicates} déjà présents");
            if (Rejected.Count > 0) parts.Add(Rejected.Count == 1 ? "1 lien ignoré" : $"{Rejected.Count} liens ignorés");
            return string.Join(", ", parts) + "." + (SaveError is null ? "" : " " + SaveError);
        }
    }
}

/// <summary>Thread-safe. <see cref="Changed"/> is raised on the thread that made the change, outside the lock.</summary>
public sealed class QuicklinkStore
{
    public const int FileVersion = 1;
    public const int MaxLinks = 500;

    /// <summary>%LOCALAPPDATA%\PleyCompanion\quicklinks.json</summary>
    public static string DefaultFilePath => Path.Combine(OpenClickyPaths.AppDataDirectory, "quicklinks.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly IReadOnlyDictionary<QuicklinkField, string> NoErrors = new Dictionary<QuicklinkField, string>();

    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now;
    private List<Quicklink> links;

    public QuicklinkStore(string filePath, Func<DateTimeOffset>? now = null, bool seedDefaults = true)
    {
        FilePath = filePath;
        this.now = now ?? (() => DateTimeOffset.Now);
        links = Load(seedDefaults);
    }

    public string FilePath { get; }

    /// <summary>The links in the order they were added.</summary>
    public IReadOnlyList<Quicklink> Links
    {
        get { lock (gate) return links.ToList(); }
    }

    /// <summary>Why the saved file was not used as is, in French; null when all went well.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>False when writing would destroy something (an unreadable or newer file): changes stay in memory.</summary>
    public bool CanSave { get; private set; } = true;

    /// <summary>The links changed (added, edited, removed, starred or opened).</summary>
    public event Action? Changed;

    public Quicklink? Find(string id)
    {
        lock (gate) return links.FirstOrDefault(link => link.Id == id);
    }

    /// <param name="preferredId">An identity to keep (a link restored from a backup), used only when no link here has it.</param>
    public QuicklinkEditResult Add(QuicklinkDraft draft, string? preferredId = null)
    {
        var checkedDraft = draft.Validate();
        if (!checkedDraft.IsValid) return new(null, checkedDraft.Errors);
        Quicklink link;
        string? saveError;
        lock (gate)
        {
            if (links.Count >= MaxLinks)
                return new(null, new Dictionary<QuicklinkField, string> { [QuicklinkField.Name] = $"{MaxLinks} liens rapides au maximum." });
            var at = now();
            link = new Quicklink
            {
                Id = preferredId is { Length: > 0 and <= 64 } && preferredId.All(char.IsAsciiLetterOrDigit) && links.All(existing => existing.Id != preferredId)
                    ? preferredId : Guid.NewGuid().ToString("N"),
                Name = checkedDraft.Name,
                Url = checkedDraft.Url!,
                Icon = checkedDraft.Icon,
                Keywords = checkedDraft.Keywords,
                Favorite = checkedDraft.Favorite,
                CreatedAt = at,
                UpdatedAt = at,
            };
            links.Add(link);
            saveError = SaveLocked();
        }
        Changed?.Invoke();
        return new(link, NoErrors, saveError);
    }

    public QuicklinkEditResult Update(string id, QuicklinkDraft draft)
    {
        var checkedDraft = draft.Validate();
        if (!checkedDraft.IsValid) return new(null, checkedDraft.Errors);
        Quicklink link;
        string? saveError;
        lock (gate)
        {
            var index = links.FindIndex(l => l.Id == id);
            if (index < 0)
                return new(null, new Dictionary<QuicklinkField, string> { [QuicklinkField.Name] = "Ce lien n’existe plus." });
            link = links[index] with
            {
                Name = checkedDraft.Name,
                Url = checkedDraft.Url!,
                Icon = checkedDraft.Icon,
                Keywords = checkedDraft.Keywords,
                Favorite = checkedDraft.Favorite,
                UpdatedAt = now(),
            };
            links[index] = link;
            saveError = SaveLocked();
        }
        Changed?.Invoke();
        return new(link, NoErrors, saveError);
    }

    /// <summary>
    /// Adds imported links in one save, never changing an existing one: a link whose address is already saved
    /// (ignoring case) is a duplicate, as in Raycast; an invalid one is skipped with its reason.
    /// </summary>
    public QuicklinkImportReport Import(IEnumerable<QuicklinkDraft> drafts)
    {
        int added = 0, duplicates = 0;
        var rejected = new List<string>();
        string? saveError = null;
        lock (gate)
        {
            if (!CanSave) return new QuicklinkImportReport(0, 0, [LoadProblem ?? "Les liens rapides ne peuvent pas être modifiés."], null);
            var at = now();
            foreach (var draft in drafts)
            {
                var checkedDraft = draft.Validate();
                var label = string.IsNullOrWhiteSpace(draft.Name) ? draft.Url : draft.Name.Trim();
                if (!checkedDraft.IsValid)
                {
                    rejected.Add($"{label} : {checkedDraft.Errors.Values.First()}");
                    continue;
                }
                if (links.Any(link => string.Equals(link.Url, checkedDraft.Url, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicates++;
                    continue;
                }
                if (links.Count >= MaxLinks)
                {
                    rejected.Add($"{label} : {MaxLinks} liens rapides au maximum.");
                    continue;
                }
                links.Add(new Quicklink
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = checkedDraft.Name,
                    Url = checkedDraft.Url!,
                    Icon = checkedDraft.Icon,
                    Keywords = checkedDraft.Keywords,
                    Favorite = checkedDraft.Favorite,
                    CreatedAt = at,
                    UpdatedAt = at,
                });
                added++;
            }
            if (added > 0) saveError = SaveLocked();
        }
        if (added > 0) Changed?.Invoke();
        return new QuicklinkImportReport(added, duplicates, rejected, saveError);
    }

    /// <summary>Removes one link; false when it was not there.</summary>
    public bool Remove(string id)
    {
        lock (gate)
        {
            if (links.RemoveAll(link => link.Id == id) == 0) return false;
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public bool SetFavorite(string id, bool favorite)
    {
        lock (gate)
        {
            var index = links.FindIndex(l => l.Id == id);
            if (index < 0 || links[index].Favorite == favorite) return false;
            links[index] = links[index] with { Favorite = favorite, UpdatedAt = now() };
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Counts an opening, so the links used most rise in the launcher.</summary>
    public void RecordOpened(string id)
    {
        lock (gate)
        {
            var index = links.FindIndex(l => l.Id == id);
            if (index < 0) return;
            links[index] = links[index] with { OpenCount = links[index].OpenCount + 1, LastOpenedAt = now() };
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>The links offered on first launch, all searchable by keyword ("g météo", "yt chats").</summary>
    public static IReadOnlyList<QuicklinkDraft> DefaultDrafts { get; } =
    [
        new("Recherche Google", "https://www.google.com/search?q={query}", "g, google", "search"),
        new("YouTube", "https://www.youtube.com/results?search_query={query}", "yt, youtube, vidéo", "video"),
        new("Wikipédia", "https://fr.wikipedia.org/w/index.php?search={query}", "wiki, wikipédia", "document"),
        new("Google Maps", "https://www.google.com/maps/search/{query}", "maps, carte, plan", "map"),
        new("Traduire avec DeepL", "https://www.deepl.com/translator#auto/fr/{query}", "deepl, traduire, traduction", "translate"),
    ];

    // MARK: Disk

    private sealed class FileShape
    {
        public int Version { get; set; } = FileVersion;
        public List<StoredLink?>? Links { get; set; }
    }

    /// <summary>Every field optional, so one damaged entry never makes the whole file unreadable.</summary>
    private sealed class StoredLink
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Url { get; set; }
        public string? Icon { get; set; }
        public List<string?>? Keywords { get; set; }
        public bool Favorite { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public DateTimeOffset? LastOpenedAt { get; set; }
        public int OpenCount { get; set; }
    }

    private List<Quicklink> Load(bool seedDefaults)
    {
        string json;
        try
        {
            if (!File.Exists(FilePath)) return seedDefaults ? Seed() : [];
            json = File.ReadAllText(FilePath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Locked or forbidden: never write over a file we could not read.
            CanSave = false;
            LoadProblem = "Les liens rapides n’ont pas pu être lus. Vos modifications ne seront pas enregistrées avant le prochain démarrage.";
            AppLog.Write($"quicklinks: not read ({error.GetType().Name})");
            return [];
        }

        FileShape? shape;
        try { shape = JsonSerializer.Deserialize<FileShape>(json, JsonOptions); }
        catch (JsonException error)
        {
            AppLog.Write($"quicklinks: unreadable file ({error.Message})");
            return SetAsideAndStartEmpty();
        }
        if (shape is null) return SetAsideAndStartEmpty();
        if (shape.Version > FileVersion)
        {
            CanSave = false;
            LoadProblem = "Les liens rapides ont été enregistrés par une version plus récente de PleyCompanion. Ils sont affichés, mais vos modifications ne seront pas enregistrées.";
        }

        var loaded = new List<Quicklink>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var dropped = 0;
        var at = now();
        foreach (var stored in shape.Links ?? [])
        {
            if (stored is null || string.IsNullOrWhiteSpace(stored.Name) || string.IsNullOrWhiteSpace(stored.Url)) { dropped++; continue; }
            var id = string.IsNullOrWhiteSpace(stored.Id) || !seenIds.Add(stored.Id) ? Guid.NewGuid().ToString("N") : stored.Id;
            seenIds.Add(id);
            loaded.Add(new Quicklink
            {
                Id = id,
                Name = stored.Name.Trim(),
                // Kept as written, even when it would be refused today: opening checks it again.
                Url = stored.Url.Trim(),
                Icon = QuicklinkIcons.IsKnown(stored.Icon) ? stored.Icon! : QuicklinkIcons.Default,
                Keywords = QuicklinkDraft.ParseKeywords(string.Join(' ', (stored.Keywords ?? []).Where(k => k is not null))),
                Favorite = stored.Favorite,
                CreatedAt = stored.CreatedAt ?? at,
                UpdatedAt = stored.UpdatedAt ?? stored.CreatedAt ?? at,
                LastOpenedAt = stored.LastOpenedAt,
                OpenCount = Math.Max(0, stored.OpenCount),
            });
        }
        if (dropped > 0 && CanSave)
        {
            // The next save would forget the damaged entries: keep the original file first.
            var copy = CopyAside();
            LoadProblem = copy is null
                ? $"{dropped} lien(s) abîmé(s) ignoré(s)."
                : $"{dropped} lien(s) abîmé(s) ignoré(s). Le fichier d’origine est conservé : {copy}";
        }
        return loaded;
    }

    private List<Quicklink> Seed()
    {
        var at = now();
        return DefaultDrafts.Select(draft => draft.Validate()).Select(valid => new Quicklink
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = valid.Name,
            Url = valid.Url!,
            Icon = valid.Icon,
            Keywords = valid.Keywords,
            CreatedAt = at,
            UpdatedAt = at,
        }).ToList();
    }

    private List<Quicklink> SetAsideAndStartEmpty()
    {
        var copy = CopyAside();
        if (copy is null)
        {
            CanSave = false;
            LoadProblem = "Le fichier des liens rapides est illisible et n’a pas pu être mis de côté. Il n’a pas été modifié.";
        }
        else
        {
            LoadProblem = $"Le fichier des liens rapides était illisible. Une copie est conservée : {copy}";
        }
        return [];
    }

    /// <summary>quicklinks.json → quicklinks.illisible-20261201-090000.json beside it; null when that failed.</summary>
    private string? CopyAside()
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
            var copy = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(FilePath)}.illisible-{now():yyyyMMdd-HHmmss}{Path.GetExtension(FilePath)}");
            File.Copy(FilePath, copy, overwrite: false);
            return copy;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"quicklinks: could not keep a copy ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>Writes every link; returns a French message when it could not.</summary>
    private string? SaveLocked()
    {
        if (!CanSave) return LoadProblem ?? "Les liens rapides ne peuvent pas être enregistrés.";
        try
        {
            var shape = new FileShape
            {
                Version = FileVersion,
                Links = links.Select(link => (StoredLink?)new StoredLink
                {
                    Id = link.Id,
                    Name = link.Name,
                    Url = link.Url,
                    Icon = link.Icon,
                    Keywords = link.Keywords.Select(k => (string?)k).ToList(),
                    Favorite = link.Favorite,
                    CreatedAt = link.CreatedAt,
                    UpdatedAt = link.UpdatedAt,
                    LastOpenedAt = link.LastOpenedAt,
                    OpenCount = link.OpenCount,
                }).ToList(),
            };
            AtomicFile.WriteAllBytes(FilePath, JsonSerializer.SerializeToUtf8Bytes(shape, JsonOptions));
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"quicklinks: could not save ({error.GetType().Name})");
            return "Le lien est gardé pour cette session, mais n’a pas pu être enregistré sur le disque.";
        }
    }
}
