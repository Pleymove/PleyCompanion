// What the launcher remembers about the person's own use (gestion du launcher, night of 1 December 2026):
// favourites shown on the home view, frequently used rows, ranking by use (on by default, can be turned off),
// personal aliases (« vs » → Visual Studio Code), personal keywords (« impots » → several rows) and personal global shortcuts.
//
// Stored in %LOCALAPPDATA%\PleyCompanion\launcher.json, on this PC only, written on a worker thread a moment after the
// last change (never on the launcher's thread); the window flushes it when it closes and when the app exits. Rows are remembered by the provider's stable
// id ("notes:…", "apps:…", "files:…"), with their title so the launcher can find them again. A row marked
// LauncherItem.IsPrivate (clipboard contents) is never remembered.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Launcher;

/// <summary>A row as the launcher saw it, for remembering it.</summary>
public sealed record LauncherSeen(string Key, string Title, string Subtitle = "", string Glyph = "", string Category = "");

/// <summary>One remembered row.</summary>
public sealed record LauncherMemory
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string Category { get; init; } = "";
    public int Uses { get; init; }
    public DateTimeOffset? LastUsed { get; init; }

    /// <summary>When it was added to the favourites; null when it is not one. Favourites keep this order.</summary>
    public DateTimeOffset? FavoriteSince { get; init; }

    public string? Alias { get; init; }
    public LauncherHotkey? Hotkey { get; init; }

    /// <summary>Personal search words (« impots », « banque »): typing the start of one finds the row. Several rows may share one.</summary>
    public IReadOnlyList<string>? Keywords { get; init; }

    [JsonIgnore] public bool IsFavorite => FavoriteSince != null;

    /// <summary>Kept whatever its use: a favourite, an alias or a shortcut is the person's own choice.</summary>
    [JsonIgnore] public bool IsPinnedByChoice => IsFavorite || Alias != null || Hotkey != null || Keywords is { Count: > 0 };
}

public sealed class LauncherPersonalization
{
    public const int CurrentVersion = 1;

    /// <summary>Rows kept only for their use; favourites, aliases and shortcuts are always kept.</summary>
    public const int MaxRemembered = 300;

    public const int MaxAliasLength = 24;

    /// <summary>Personal keywords per row; each one follows the alias rules (one word, 24 characters at most).</summary>
    public const int MaxKeywords = 8;

    /// <summary>%LOCALAPPDATA%\PleyCompanion\launcher.json</summary>
    public static string DefaultFilePath => Path.Combine(OpenClickyPaths.AppDataDirectory, "launcher.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed class FileShape
    {
        public int Version { get; set; } = CurrentVersion;
        public bool RankByUsage { get; set; } = true;
        public List<LauncherMemory> Items { get; set; } = [];
    }

    private readonly object gate = new();
    private readonly object writeGate = new();
    private readonly TimeSpan saveDelay;
    private readonly string? filePath;
    private readonly Func<DateTimeOffset> now;
    private readonly Dictionary<string, LauncherMemory> items = new(StringComparer.Ordinal);
    private bool rankByUsage = true;
    private bool canSave = true;
    private bool savePending, saveScheduled;

    /// <summary>How long changes are grouped before launcher.json is written, off the calling thread.</summary>
    public static readonly TimeSpan DefaultSaveDelay = TimeSpan.FromMilliseconds(400);

    /// <param name="filePath">Null keeps everything in memory (tests, probes).</param>
    /// <param name="saveDelay">
    /// Changes apply in memory at once; the file is written on a worker thread after this pause, so a burst of
    /// changes is one write and the launcher never waits for the disk. Zero writes synchronously (tests).
    /// </param>
    public LauncherPersonalization(string? filePath, Func<DateTimeOffset>? now = null, TimeSpan? saveDelay = null)
    {
        this.filePath = filePath;
        this.now = now ?? (() => DateTimeOffset.Now);
        this.saveDelay = saveDelay ?? DefaultSaveDelay;
        Load();
    }

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>Set when the file could not be read: the launcher still works, and the file is left untouched.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>Set when the last change could not be written to disk (kept in memory until the launcher closes).</summary>
    public string? SaveProblem { get; private set; }

    /// <summary>Rows used more often or more recently come first among the matches (« Classement selon l’usage »).</summary>
    public bool RankByUsage
    {
        get { lock (gate) return rankByUsage; }
    }

    public void SetRankByUsage(bool enabled) => Change(() => rankByUsage = enabled);

    public LauncherMemory? Find(string key)
    {
        lock (gate) return items.GetValueOrDefault(key);
    }

    public IReadOnlyList<LauncherMemory> All
    {
        get { lock (gate) return items.Values.ToList(); }
    }

    // MARK: - Use

    public void RecordUse(LauncherSeen seen)
    {
        if (!Rememberable(seen)) return;
        Change(() => Update(seen, memory => memory with { Uses = Math.Min(memory.Uses + 1, 10_000), LastUsed = now() }));
    }

    /// <summary>
    /// How strongly a row is preferred: recent use counts more than old use (like the browsers' « frecency »).
    /// 0 for a row never used.
    /// </summary>
    public double Frecency(string key)
    {
        lock (gate) return items.TryGetValue(key, out var memory) ? Frecency(memory, now()) : 0;
    }

    public static double Frecency(LauncherMemory memory, DateTimeOffset at)
    {
        if (memory.Uses <= 0 || memory.LastUsed is not { } last) return 0;
        var days = (at - last).TotalDays;
        double recency = days switch { <= 1 => 120, <= 4 => 100, <= 14 => 70, <= 31 => 50, <= 90 => 30, _ => 10 };
        return recency * Math.Min(memory.Uses, 30);
    }

    /// <summary>The most used rows that are not favourites, best first.</summary>
    public IReadOnlyList<LauncherMemory> Frequent(int max)
    {
        lock (gate)
        {
            var at = now();
            return items.Values.Where(memory => !memory.IsFavorite && memory.Uses > 0)
                .OrderByDescending(memory => Frecency(memory, at)).ThenByDescending(memory => memory.LastUsed)
                .Take(Math.Max(0, max)).ToList();
        }
    }

    /// <summary>« Retirer des fréquents »: forgets the use, keeps a favourite, an alias or a shortcut.</summary>
    public void ForgetUse(string key) => Change(() =>
    {
        if (items.TryGetValue(key, out var memory)) Put(memory with { Uses = 0, LastUsed = null });
    });

    /// <summary>« Effacer l’historique des fréquents »: forgets every use.</summary>
    public void ClearUses() => Change(() =>
    {
        foreach (var memory in items.Values.ToList()) Put(memory with { Uses = 0, LastUsed = null });
    });

    // MARK: - Favourites

    public IReadOnlyList<LauncherMemory> Favorites
    {
        get { lock (gate) return items.Values.Where(memory => memory.IsFavorite).OrderBy(memory => memory.FavoriteSince).ToList(); }
    }

    public bool IsFavorite(string key) => Find(key)?.IsFavorite == true;

    /// <summary>Adds the row to the favourites or takes it out; returns true when it is now a favourite.</summary>
    public bool ToggleFavorite(LauncherSeen seen)
    {
        if (!Rememberable(seen)) return false;
        var favorite = false;
        Change(() => Update(seen, memory =>
        {
            favorite = !memory.IsFavorite;
            return memory with { FavoriteSince = favorite ? now() : null };
        }));
        return favorite;
    }

    // MARK: - Aliases

    /// <summary>The alias as stored: trimmed, lower case, accents removed.</summary>
    public static string NormalizeAlias(string alias) => LauncherActions.Fold(alias).ToLowerInvariant();

    /// <summary>Why this alias cannot be used, or null. Empty means « remove the alias ».</summary>
    public string? AliasProblem(string key, string alias)
    {
        var normalized = NormalizeAlias(alias);
        if (normalized.Length == 0) return null;
        if (normalized.Length > MaxAliasLength) return $"Un alias fait au plus {MaxAliasLength} caractères.";
        if (normalized.Any(char.IsWhiteSpace)) return "Un alias est un seul mot, sans espace (par exemple « vs »).";
        if (!normalized.All(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or '.' or '+' or '#'))
            return "Un alias n’utilise que des lettres, des chiffres et - _ . + #.";
        lock (gate)
        {
            var owner = items.Values.FirstOrDefault(memory => memory.Key != key && memory.Alias == normalized);
            return owner is null ? null : $"« {normalized} » est déjà l’alias de « {owner.Title} ».";
        }
    }

    /// <summary>Sets or removes (empty) the row's alias. Returns the problem when it was refused.</summary>
    public string? SetAlias(LauncherSeen seen, string alias)
    {
        if (!Rememberable(seen)) return "Ce résultat ne peut pas recevoir d’alias.";
        if (AliasProblem(seen.Key, alias) is { } problem) return problem;
        var normalized = NormalizeAlias(alias);
        Change(() => Update(seen, memory => memory with { Alias = normalized.Length == 0 ? null : normalized }));
        return null;
    }

    /// <summary>The row whose alias is exactly what was typed (case and accents ignored), or null.</summary>
    public LauncherMemory? ByAlias(string text)
    {
        var normalized = NormalizeAlias(text);
        if (normalized.Length == 0) return null;
        lock (gate) return items.Values.FirstOrDefault(memory => memory.Alias == normalized);
    }

    // MARK: - Keywords

    /// <summary>The keywords as stored: split on commas, semicolons and spaces, folded like an alias, without repeats.</summary>
    public static IReadOnlyList<string> ParseKeywords(string text) =>
        text.Split([',', ';', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeAlias).Where(word => word.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Why these keywords cannot be used, or null. Empty means « remove the keywords ».</summary>
    public static string? KeywordsProblem(string text)
    {
        var words = ParseKeywords(text);
        if (words.Count > MaxKeywords) return $"Au plus {MaxKeywords} mots-clés par résultat.";
        foreach (var word in words)
        {
            if (word.Length > MaxAliasLength) return $"Un mot-clé fait au plus {MaxAliasLength} caractères (« {word[..12]}… »).";
            if (!word.All(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or '.' or '+' or '#'))
                return $"« {word} » : un mot-clé n’utilise que des lettres, des chiffres et - _ . + #.";
        }
        return null;
    }

    /// <summary>Sets or removes (empty) the row's keywords. Returns the problem when they were refused.</summary>
    public string? SetKeywords(LauncherSeen seen, string text)
    {
        if (!Rememberable(seen)) return "Ce résultat ne peut pas recevoir de mots-clés.";
        if (KeywordsProblem(text) is { } problem) return problem;
        var words = ParseKeywords(text);
        Change(() => Update(seen, memory => memory with { Keywords = words.Count == 0 ? null : words }));
        return null;
    }

    /// <summary>
    /// Rows with a keyword for what was typed: each typed word (two letters at least) starts one of the row's keywords.
    /// A keyword typed in full comes first, then the most used rows.
    /// </summary>
    public IReadOnlyList<LauncherMemory> ByKeyword(string text, int max = 5)
    {
        var typed = ParseKeywords(text);
        if (typed.Count == 0 || typed.Sum(word => word.Length) < 2) return [];
        var at = now();
        lock (gate)
        {
            return items.Values
                .Where(memory => memory.Keywords is { Count: > 0 } words
                    && typed.All(word => words.Any(keyword => keyword.StartsWith(word, StringComparison.Ordinal))))
                .OrderByDescending(memory => typed.All(word => memory.Keywords!.Contains(word)))
                .ThenByDescending(memory => Frecency(memory, at))
                .ThenBy(memory => memory.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(Math.Max(0, max))
                .ToList();
        }
    }

    // MARK: - Shortcuts

    public IReadOnlyList<LauncherMemory> WithHotkeys
    {
        get { lock (gate) return items.Values.Where(memory => memory.Hotkey != null).ToList(); }
    }

    /// <summary>The other rows' shortcuts, for <see cref="LauncherHotkeys.Check"/>.</summary>
    public IReadOnlyList<LauncherHotkeyOwner> HotkeyOwners(string? exceptKey = null)
    {
        lock (gate)
            return items.Values.Where(memory => memory.Hotkey != null && memory.Key != exceptKey)
                .Select(memory => new LauncherHotkeyOwner(memory.Hotkey!, $"« {memory.Title} »")).ToList();
    }

    /// <summary>Sets (after the rules and the conflicts) or removes (null) the row's shortcut. Returns the problem when refused.</summary>
    public string? SetHotkey(LauncherSeen seen, LauncherHotkey? hotkey)
    {
        if (!Rememberable(seen)) return "Ce résultat ne peut pas recevoir de raccourci.";
        if (hotkey != null && LauncherHotkeys.Check(hotkey, HotkeyOwners(seen.Key)) is { } problem) return problem;
        Change(() => Update(seen, memory => memory with { Hotkey = hotkey }));
        return null;
    }

    /// <summary>Removes a shortcut by key, for example one Windows refused at startup.</summary>
    public void ClearHotkey(string key) => Change(() =>
    {
        if (items.TryGetValue(key, out var memory)) Put(memory with { Hotkey = null });
    });

    // MARK: - Storage

    private static bool Rememberable(LauncherSeen seen) => !string.IsNullOrWhiteSpace(seen.Key) && seen.Key.Length <= 2048;

    private void Update(LauncherSeen seen, Func<LauncherMemory, LauncherMemory> change)
    {
        var current = items.GetValueOrDefault(seen.Key) ?? new LauncherMemory { Key = seen.Key };
        // The row's latest title and look, so the home view shows it as it is now.
        current = current with
        {
            Title = seen.Title.Length > 0 ? Trim(seen.Title, 200) : current.Title,
            Subtitle = Trim(seen.Subtitle, 300),
            Glyph = seen.Glyph.Length > 0 ? seen.Glyph : current.Glyph,
            Category = seen.Category.Length > 0 ? seen.Category : current.Category,
        };
        Put(change(current));
    }

    private void Put(LauncherMemory memory)
    {
        if (memory.Uses <= 0 && !memory.IsPinnedByChoice) items.Remove(memory.Key);
        else items[memory.Key] = memory;
    }

    private void Change(Action change)
    {
        bool schedule = false;
        lock (gate)
        {
            change();
            Prune();
            if (filePath is not null && canSave)
            {
                savePending = true;
                schedule = saveDelay > TimeSpan.Zero && !saveScheduled;
                if (schedule) saveScheduled = true;
            }
        }
        if (saveDelay <= TimeSpan.Zero) Flush();
        else if (schedule) _ = SaveLaterAsync();
        Changed?.Invoke();
    }

    private async Task SaveLaterAsync()
    {
        try
        {
            await Task.Delay(saveDelay).ConfigureAwait(false);
            lock (gate) saveScheduled = false;
            Flush();
        }
        catch (Exception error)
        {
            AppLog.Write($"launcher personalization: deferred save failed ({error.GetType().Name})");
        }
    }

    /// <summary>
    /// Writes the pending changes now, on the calling thread (when the launcher closes or the app exits).
    /// Writes are serialized; does nothing when there is nothing to write.
    /// </summary>
    public void Flush()
    {
        lock (writeGate)
        {
            FileShape shape;
            lock (gate)
            {
                if (!savePending || filePath is null || !canSave) return;
                savePending = false;
                shape = new FileShape { RankByUsage = rankByUsage, Items = items.Values.OrderBy(memory => memory.Key, StringComparer.Ordinal).ToList() };
            }
            Save(shape);
        }
    }

    private void Prune()
    {
        var used = items.Values.Where(memory => !memory.IsPinnedByChoice).ToList();
        if (used.Count <= MaxRemembered) return;
        var at = now();
        foreach (var memory in used.OrderByDescending(memory => Frecency(memory, at)).ThenByDescending(memory => memory.LastUsed).Skip(MaxRemembered))
            items.Remove(memory.Key);
    }

    private void Load()
    {
        if (filePath is null || !File.Exists(filePath)) return;
        try
        {
            var shape = JsonSerializer.Deserialize<FileShape>(File.ReadAllBytes(filePath), JsonOptions) ?? new FileShape();
            if (shape.Version > CurrentVersion)
            {
                canSave = false;
                LoadProblem = "Les préférences du lanceur viennent d’une version plus récente de PleyCompanion : elles sont lues mais pas modifiées.";
            }
            rankByUsage = shape.RankByUsage;
            foreach (var memory in shape.Items ?? [])
                if (memory is { Key.Length: > 0 })
                    items[memory.Key] = memory with
                    {
                        Alias = memory.Alias is { } alias ? NormalizeAlias(alias) : null,
                        Keywords = memory.Keywords is { Count: > 0 } words ? ParseKeywords(string.Join(' ', words)) : null,
                    };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            canSave = false;
            LoadProblem = "Les préférences du lanceur (favoris, alias, raccourcis) n’ont pas pu être lues. Le fichier n’a pas été modifié.";
            AppLog.Write($"launcher personalization: load failed ({error.GetType().Name})");
        }
    }

    private void Save(FileShape shape)
    {
        try
        {
            AtomicFile.WriteAllBytes(filePath!, JsonSerializer.SerializeToUtf8Bytes(shape, JsonOptions));
            SaveProblem = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SaveProblem = "Les préférences du lanceur n’ont pas pu être enregistrées.";
            lock (gate) savePending = true; // tried again on the next change or when the launcher closes
            AppLog.Write($"launcher personalization: save failed ({error.GetType().Name})");
        }
    }

    private static string Trim(string text, int max)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= max ? line : line[..max];
    }
}
