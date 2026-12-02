// The routines on this PC: one small JSON file, %LOCALAPPDATA%\PleyCompanion\routines.json, read once and rewritten
// whole (atomically) after each change.
//
// File format (field names are stable, camelCase):
//   { "version": 1, "routines": [ { "id", "name", "glyph", "alias", "description",
//       "steps": [ { "actionId", "arguments": { "key": "value" }, "continueOnError", "label" } ],
//       "createdAt", "updatedAt" } ] }
//
// Nothing here ever loses the person's routines by accident:
// - a missing file is an empty list;
// - an unreadable file is renamed « routines.json.broken-<date> » beside it before anything new is written; when it
//   cannot be renamed, the store stays read-only and the file is left as it is;
// - a file written by a newer PleyCompanion, or larger than 1 Mo, is never rewritten (read-only).

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Routines;

/// <summary>The result of a save or a duplicate.</summary>
/// <param name="Routine">The routine as saved (in memory at least), or null when it was refused.</param>
/// <param name="Errors">Why it was refused, in French.</param>
/// <param name="SaveError">Set when the routine was kept in memory but could not be written to disk.</param>
public sealed record RoutineSaveResult(Routine? Routine, IReadOnlyList<string> Errors, string? SaveError = null)
{
    public bool Succeeded => Routine is not null;

    internal static RoutineSaveResult Refused(params string[] errors) => new(null, errors);
}

/// <summary>Thread-safe. <see cref="Changed"/> is raised on the thread that made the change, outside the lock.</summary>
public sealed class RoutineStore
{
    public const int FileVersion = 1;
    public const int MaxRoutines = 200;

    /// <summary>Larger files are neither read nor written.</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>%LOCALAPPDATA%\PleyCompanion\routines.json</summary>
    public static string DefaultFilePath => Path.Combine(OpenClickyPaths.AppDataDirectory, "routines.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now;
    private List<Routine> routines = [];

    /// <param name="loadNow">
    /// False at app startup: the store starts empty and <see cref="Load"/> is called on a worker thread, so the file is
    /// never read on the UI thread. A change made before that reads the file first, so nothing saved is lost.
    /// </param>
    public RoutineStore(string filePath, Func<DateTimeOffset>? now = null, bool loadNow = true)
    {
        FilePath = filePath;
        this.now = now ?? (() => DateTimeOffset.Now);
        if (loadNow) Load();
    }

    public string FilePath { get; }

    /// <summary>The file has been read (or found missing, unreadable or too new).</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// Reads the file once; later calls do nothing. Raises <see cref="Changed"/> when routines were read, so the
    /// launcher and the editor show them.
    /// </summary>
    public void Load()
    {
        bool found;
        lock (gate)
        {
            if (IsLoaded) return;
            EnsureLoadedLocked();
            found = routines.Count > 0 || LoadProblem is not null;
        }
        if (found) Changed?.Invoke();
    }

    private void EnsureLoadedLocked()
    {
        if (IsLoaded) return;
        routines = ReadFile();
        IsLoaded = true;
    }

    /// <summary>Why the saved file was not used as is, in French; null when all went well.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>The file was written by a newer version, is too large, or could not be read: nothing is changed.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>Where an unreadable file was moved, when it was.</summary>
    public string? BrokenFilePath { get; private set; }

    /// <summary>The routines changed (saved, deleted, duplicated).</summary>
    public event Action? Changed;

    /// <summary>Every routine, in the order it was created.</summary>
    public IReadOnlyList<Routine> All
    {
        get { lock (gate) return routines.ToList(); }
    }

    public Routine? Find(string id)
    {
        lock (gate) return routines.FirstOrDefault(r => r.Id == id);
    }

    /// <summary>
    /// Creates the routine (no id, or an id not saved yet) or replaces the one with its id. Sets UpdatedAt, and
    /// CreatedAt for a new one. Checks the routine's shape and alias here; the actions are checked by RoutineValidator.
    /// </summary>
    public RoutineSaveResult Save(Routine routine)
    {
        ArgumentNullException.ThrowIfNull(routine);
        var cleaned = Clean(routine);
        var shape = cleaned.CheckShape();
        if (shape.Count > 0) return new(null, shape);
        Routine saved;
        string? saveError;
        lock (gate)
        {
            EnsureLoadedLocked();
            if (IsReadOnly) return RoutineSaveResult.Refused(ReadOnlyMessage);
            if (RoutineValidator.AliasConflict(cleaned, routines) is { } aliasError) return RoutineSaveResult.Refused(aliasError);
            var at = now();
            var index = cleaned.Id.Length == 0 ? -1 : routines.FindIndex(r => r.Id == cleaned.Id);
            if (index < 0)
            {
                if (routines.Count >= MaxRoutines) return RoutineSaveResult.Refused($"{MaxRoutines} routines au maximum.");
                saved = cleaned with
                {
                    Id = cleaned.Id.Length == 0 ? Routine.NewId() : cleaned.Id,
                    CreatedAt = cleaned.CreatedAt == default ? at : cleaned.CreatedAt,
                    UpdatedAt = at,
                };
                routines.Add(saved);
            }
            else
            {
                saved = cleaned with { CreatedAt = routines[index].CreatedAt, UpdatedAt = at };
                routines[index] = saved;
            }
            saveError = SaveLocked();
        }
        Changed?.Invoke();
        return new(saved, [], saveError);
    }

    /// <summary>Removes one routine; false when it was not there or the store is read-only.</summary>
    public bool Delete(string id)
    {
        lock (gate)
        {
            EnsureLoadedLocked();
            if (IsReadOnly) return false;
            if (routines.RemoveAll(r => r.Id == id) == 0) return false;
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>A copy under a new id, named « … (copie) », without the alias (aliases are unique).</summary>
    public RoutineSaveResult Duplicate(string id)
    {
        lock (gate) EnsureLoadedLocked();
        var original = Find(id);
        if (original is null) return RoutineSaveResult.Refused("Cette routine n’existe plus.");
        const string suffix = " (copie)";
        var name = original.Name.Length + suffix.Length > Routine.MaxNameLength
            ? original.Name[..(Routine.MaxNameLength - suffix.Length)].TrimEnd() + suffix
            : original.Name + suffix;
        return Save(original with
        {
            Id = "",
            Name = name,
            Alias = null,
            CreatedAt = default,
            Steps = original.Steps.Select(step => step with { Arguments = new(step.Arguments, StringComparer.Ordinal) }).ToList(),
        });
    }

    private string ReadOnlyMessage => LoadProblem ?? "Les routines sont en lecture seule.";

    /// <summary>Trimmed name, alias and labels, and steps copied so later changes to the caller's objects do not leak in.</summary>
    private static Routine Clean(Routine routine) => routine with
    {
        Id = (routine.Id ?? "").Trim(),
        Name = (routine.Name ?? "").Trim(),
        Glyph = string.IsNullOrWhiteSpace(routine.Glyph) ? Routine.DefaultGlyph : routine.Glyph.Trim(),
        Alias = Routine.CleanAlias(routine.Alias),
        Description = (routine.Description ?? "").Trim(),
        Steps = (routine.Steps ?? []).Select(step => step with
        {
            ActionId = (step.ActionId ?? "").Trim(),
            Arguments = new(step.Arguments ?? new(), StringComparer.Ordinal),
            Label = string.IsNullOrWhiteSpace(step.Label) ? null : step.Label.Trim(),
        }).ToList(),
    };

    // MARK: Disk

    private sealed class FileShape
    {
        public int Version { get; set; } = FileVersion;
        public List<StoredRoutine?>? Routines { get; set; }
    }

    /// <summary>Every field optional, so one damaged entry never makes the whole file unreadable.</summary>
    private sealed class StoredRoutine
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Glyph { get; set; }
        public string? Alias { get; set; }
        public string? Description { get; set; }
        public List<StoredStep?>? Steps { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
    }

    private sealed class StoredStep
    {
        public string? ActionId { get; set; }
        public Dictionary<string, string?>? Arguments { get; set; }
        public bool ContinueOnError { get; set; }
        public string? Label { get; set; }
    }

    private List<Routine> ReadFile()
    {
        string json;
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists) return [];
            if (info.Length > MaxFileBytes)
            {
                IsReadOnly = true;
                LoadProblem = "Le fichier des routines dépasse 1 Mo. Il n’a pas été lu ni modifié.";
                AppLog.Write("routines: file larger than 1 MB, left untouched");
                return [];
            }
            json = File.ReadAllText(FilePath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Locked or forbidden: never write over a file we could not read.
            IsReadOnly = true;
            LoadProblem = "Les routines n’ont pas pu être lues. Elles ne seront pas modifiées avant le prochain démarrage.";
            AppLog.Write($"routines: not read ({error.GetType().Name})");
            return [];
        }

        FileShape? shape;
        try { shape = JsonSerializer.Deserialize<FileShape>(json, JsonOptions); }
        catch (JsonException error)
        {
            AppLog.Write($"routines: unreadable file (line {error.LineNumber})");
            return SetAsideAndStartEmpty();
        }
        if (shape is null) return SetAsideAndStartEmpty();
        if (shape.Version > FileVersion)
        {
            IsReadOnly = true;
            LoadProblem = "Les routines ont été enregistrées par une version plus récente de PleyCompanion. Elles sont affichées, mais ne peuvent pas être modifiées.";
        }

        var loaded = new List<Routine>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var at = now();
        foreach (var stored in shape.Routines ?? [])
        {
            if (stored is null || string.IsNullOrWhiteSpace(stored.Name)) continue;
            var id = string.IsNullOrWhiteSpace(stored.Id) || seenIds.Contains(stored.Id.Trim()) ? Routine.NewId() : stored.Id.Trim();
            seenIds.Add(id);
            loaded.Add(new Routine
            {
                Id = id,
                Name = stored.Name.Trim(),
                Glyph = string.IsNullOrWhiteSpace(stored.Glyph) ? Routine.DefaultGlyph : stored.Glyph,
                Alias = Routine.CleanAlias(stored.Alias),
                Description = stored.Description?.Trim() ?? "",
                // Kept as written, even when an action is unknown today: the validator reports it, nothing runs it.
                Steps = (stored.Steps ?? []).Where(step => step is not null).Select(step => new RoutineStep
                {
                    ActionId = step!.ActionId?.Trim() ?? "",
                    Arguments = (step.Arguments ?? []).Where(pair => pair.Value is not null)
                        .ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.Ordinal),
                    ContinueOnError = step.ContinueOnError,
                    Label = string.IsNullOrWhiteSpace(step.Label) ? null : step.Label.Trim(),
                }).ToList(),
                CreatedAt = stored.CreatedAt ?? at,
                UpdatedAt = stored.UpdatedAt ?? stored.CreatedAt ?? at,
            });
        }
        return loaded;
    }

    private List<Routine> SetAsideAndStartEmpty()
    {
        var moved = MoveAside();
        if (moved is null)
        {
            IsReadOnly = true;
            LoadProblem = "Le fichier des routines est illisible et n’a pas pu être mis de côté. Il n’a pas été modifié.";
        }
        else
        {
            BrokenFilePath = moved;
            LoadProblem = $"Le fichier des routines était illisible. Il est conservé ici : {moved}";
        }
        return [];
    }

    /// <summary>routines.json → routines.json.broken-20261202-090000 beside it (never over another file); null when that failed.</summary>
    private string? MoveAside()
    {
        try
        {
            var stamp = now().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var target = $"{FilePath}.broken-{stamp}";
            for (var attempt = 2; File.Exists(target) && attempt < 100; attempt++)
                target = $"{FilePath}.broken-{stamp}-{attempt}";
            File.Move(FilePath, target, overwrite: false);
            return target;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"routines: could not move the unreadable file aside ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>Writes every routine; returns a French message when it could not.</summary>
    private string? SaveLocked()
    {
        if (IsReadOnly) return ReadOnlyMessage;
        try
        {
            var shape = new FileShape
            {
                Version = FileVersion,
                Routines = routines.Select(routine => (StoredRoutine?)new StoredRoutine
                {
                    Id = routine.Id,
                    Name = routine.Name,
                    Glyph = routine.Glyph,
                    Alias = routine.Alias,
                    Description = routine.Description,
                    Steps = routine.Steps.Select(step => (StoredStep?)new StoredStep
                    {
                        ActionId = step.ActionId,
                        Arguments = step.Arguments.ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.Ordinal),
                        ContinueOnError = step.ContinueOnError,
                        Label = step.Label,
                    }).ToList(),
                    CreatedAt = routine.CreatedAt,
                    UpdatedAt = routine.UpdatedAt,
                }).ToList(),
            };
            var json = JsonSerializer.Serialize(shape, JsonOptions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
                return "Les routines dépassent 1 Mo : la dernière modification n’a pas été enregistrée sur le disque.";
            AtomicFile.WriteAllText(FilePath, json);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"routines: could not write ({error.GetType().Name})");
            return "Les routines n’ont pas pu être enregistrées sur le disque.";
        }
    }
}
