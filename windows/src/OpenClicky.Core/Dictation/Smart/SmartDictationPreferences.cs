// Dictée intelligente : les réglages, dans %LOCALAPPDATA%\PleyCompanion\dictation\smart-dictation.json,
// lisible et modifiable à la main comme styles.json et dictionary.json.
//
// Un fichier absent donne les valeurs par défaut, qui gardent la dictée d'avant : mode « Style de
// l'application », aucun aperçu, historique conservé sans limite comme avant. Un fichier illisible
// ou trop gros est ignoré (valeurs par défaut) et n'est jamais écrasé tant que la personne n'a rien
// enregistré : elle peut le réparer. Chaque valeur est bornée à la lecture (consignes de 4 000
// caractères, 40 applications, durée de conservation connue).

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Dictation.Smart;

/// <summary>Le contenu de smart-dictation.json. Les noms des champs sont stables.</summary>
public sealed record SmartDictationPreferences
{
    public const int CurrentVersion = 1;
    public const int MaximumPromptLength = 4000;
    public const int MaximumCopyOnlyApps = 40;

    /// <summary>Les durées de conservation proposées, en jours ; 0 garde tout (comportement d'avant).</summary>
    public static IReadOnlyList<int> RetentionChoices { get; } = [0, 1, 7, 30, 90, 365];

    [JsonPropertyName("version")] public int Version { get; init; } = CurrentVersion;
    /// <summary>Le mode actif (DictationModes.Id), « app-style » par défaut.</summary>
    [JsonPropertyName("mode")] public string ModeId { get; init; } = DictationModeKind.AppStyle.Id();
    /// <summary>Consignes personnalisées, par clé (« mode.concise », « transform.translate »). Une clé absente garde la consigne par défaut.</summary>
    [JsonPropertyName("prompts")] public Dictionary<string, string> PromptOverrides { get; init; } = new(StringComparer.Ordinal);
    /// <summary>La langue de « Traduire » (code ISO court).</summary>
    [JsonPropertyName("translateTo")] public string TranslateTo { get; init; } = "en";
    /// <summary>Montrer le texte dans l'orbe avant de l'insérer (bouton Coller).</summary>
    [JsonPropertyName("previewBeforeInsert")] public bool PreviewBeforeInsert { get; init; }
    /// <summary>Jours de conservation de l'historique des dictées (0 : sans limite). Les dictées épinglées restent.</summary>
    [JsonPropertyName("historyRetentionDays")] public int HistoryRetentionDays { get; init; }
    /// <summary>Applications (nom du processus) où l'insertion directe ne marche pas : le texte est seulement copié.</summary>
    [JsonPropertyName("copyOnlyApps")] public List<string> CopyOnlyApps { get; init; } = [];

    /// <summary>Raccourcis personnalisés par action (SmartHotkeys.Actions) ; chaîne vide : désactivé ; absent : raccourci par défaut.</summary>
    [JsonPropertyName("hotkeys")] public Dictionary<string, string> Hotkeys { get; init; } = new(StringComparer.Ordinal);

    [JsonIgnore] public DictationModeKind Mode => DictationModes.ModeFromId(ModeId);

    /// <summary>La consigne utilisée pour une clé : la personnalisée si elle n'est pas vide, sinon celle par défaut.</summary>
    public string Prompt(string key)
    {
        if (PromptOverrides.TryGetValue(key, out var custom) && custom.Trim().Length > 0) return custom.Trim();
        return DictationModes.DefaultPrompt(key);
    }

    public bool IsCustomized(string key) => PromptOverrides.TryGetValue(key, out var custom) && custom.Trim().Length > 0;

    /// <summary>L'application doit recevoir le texte par le presse-papiers seulement.</summary>
    public bool IsCopyOnly(string? appProcessName)
    {
        if (appProcessName is not { Length: > 0 } name) return false;
        var bare = WithoutExe(name);
        return CopyOnlyApps.Any(app => string.Equals(WithoutExe(app.Trim()), bare, StringComparison.OrdinalIgnoreCase));
    }

    private static string WithoutExe(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    /// <summary>Les valeurs ramenées dans leurs bornes ; ce qui est inconnu reprend la valeur par défaut.</summary>
    public SmartDictationPreferences Sanitized()
    {
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in PromptOverrides ?? [])
        {
            if (!DictationModes.CustomizablePromptKeys.Contains(key) || value is null) continue;
            var trimmed = value.Trim();
            if (trimmed.Length == 0) continue;
            prompts[key] = trimmed.Length > MaximumPromptLength ? trimmed[..MaximumPromptLength] : trimmed;
        }
        var apps = (CopyOnlyApps ?? [])
            .Where(app => !string.IsNullOrWhiteSpace(app))
            .Select(app => app.Trim())
            .Where(app => app.Length <= 260 && app.IndexOfAny(InvalidProcessNameCharacters) < 0 && !app.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaximumCopyOnlyApps)
            .ToList();
        var hotkeys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (action, value) in Hotkeys ?? [])
        {
            if (!SmartHotkeys.Actions.Contains(action)) continue;
            var text = value?.Trim() ?? "";
            if (text.Length == 0) hotkeys[action] = "";
            else if (HotkeyGesture.TryParse(text, out var gesture)) hotkeys[action] = gesture.Stored;
        }
        return this with
        {
            Version = CurrentVersion,
            Hotkeys = hotkeys,
            ModeId = DictationModes.ModeFromId(ModeId).Id(),
            PromptOverrides = prompts,
            TranslateTo = DictationModes.Language(TranslateTo).Code,
            HistoryRetentionDays = RetentionChoices.Contains(HistoryRetentionDays) ? HistoryRetentionDays : 0,
            CopyOnlyApps = apps,
        };
    }

    public static SmartDictationPreferences Default { get; } = new();

    /// <summary>Les caractères interdits dans un nom de fichier Windows (la liste de Linux est plus courte, d'où la liste explicite).</summary>
    private static readonly char[] InvalidProcessNameCharacters = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
}

/// <summary>Lit et écrit smart-dictation.json ; prévient quand les réglages changent.</summary>
public sealed class SmartDictationStore
{
    public const string FileName = "smart-dictation.json";
    /// <summary>Au-delà, le fichier n'est pas lu (protection contre un fichier corrompu ou malveillant).</summary>
    public const long MaximumFileBytes = 256 * 1024;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 8 };

    private readonly object gate = new();
    private SmartDictationPreferences current;

    public string FilePath { get; }

    /// <summary>Le fichier existait mais n'a pas pu être lu : la fenêtre le dit, et il n'est pas écrasé sans action de la personne.</summary>
    public string? LoadProblem { get; private set; }

    public event Action<SmartDictationPreferences>? Changed;

    public SmartDictationStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(OpenClickyPaths.DictationDirectory, FileName);
        (current, LoadProblem) = Load(FilePath);
    }

    public SmartDictationPreferences Current
    {
        get { lock (gate) return current; }
    }

    public static (SmartDictationPreferences Preferences, string? Problem) Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return (SmartDictationPreferences.Default, null);
            if (info.Length > MaximumFileBytes) return (SmartDictationPreferences.Default, $"{FileName} est trop gros ({info.Length / 1024} Ko) : réglages par défaut utilisés.");
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<SmartDictationPreferences>(json, ReadOptions);
            if (parsed is null) return (SmartDictationPreferences.Default, $"{FileName} est vide : réglages par défaut utilisés.");
            return (parsed.Sanitized(), null);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Write($"smart dictation: {FileName} unreadable ({error.GetType().Name}); defaults used");
            return (SmartDictationPreferences.Default, $"{FileName} est illisible : réglages par défaut utilisés. Corrige-le ou enregistre de nouveaux réglages.");
        }
    }

    /// <summary>Change les réglages et les enregistre. False si l'écriture a échoué (les réglages restent changés pour cette session).</summary>
    public bool Update(Func<SmartDictationPreferences, SmartDictationPreferences> change)
    {
        SmartDictationPreferences updated;
        lock (gate)
        {
            updated = change(current).Sanitized();
            current = updated;
        }
        var saved = Save(updated);
        if (saved) LoadProblem = null;
        Changed?.Invoke(updated);
        return saved;
    }

    public void Reload()
    {
        var (loaded, problem) = Load(FilePath);
        lock (gate) current = loaded;
        LoadProblem = problem;
        Changed?.Invoke(loaded);
    }

    private bool Save(SmartDictationPreferences preferences)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(preferences, WriteOptions));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"smart dictation: could not save {FileName} ({error.GetType().Name})");
            return false;
        }
    }
}
