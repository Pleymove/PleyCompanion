//
//  SettingsDataCategory.cs
//  PleyCompanion (Mes données)
//
//  The person's settings: preferences.json and the portable fields of shell.json, never a key, a token or a
//  password. Two lists decide what travels:
//
//  - shell.json is read through an allow list (PortableShellFields): the voice, the language, who answers, the
//    drawing choices. Everything else stays on this PC: keys and tokens, server addresses, the command run as the
//    agent, the folders it may write to, the account's e-mail.
//  - preferences.json travels whole except secrets (SecretFilter, on names and values) and the keys that describe
//    this PC rather than the person (LocalOnlyPrefixes: update state, window frames, one-time migrations, tours).
//
//  Restoring sets only the settings the backup holds; a setting that is the same here is skipped; one that differs
//  is replaced only when the person chose « Remplacer » (« Garder les deux » keeps this PC's: a setting has one value).
//

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.DataLibrary;

public sealed class SettingsDataCategory : ItemCategory<SettingsDataCategory.Setting>
{
    public const string Format = "pleycompanion-settings";
    public const int Version = 1;
    public const int MaxSettings = 2_000;
    public const int MaxValueBytes = 64 * 1024;

    /// <summary>One setting: in which file (« preferences » or « shell »), its name and its JSON value.</summary>
    public sealed record Setting(string Source, string Key, JsonNode? Value)
    {
        public string Json => Value?.ToJsonString() ?? "null";
    }

    /// <summary>shell.json's fields that hold no secret, no address and nothing that runs: the only ones exported.</summary>
    public static IReadOnlySet<string> PortableShellFields { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "assistantName", "answerSource", "answerModels", "model", "speechVoice", "language", "transcriptionProvider", "parakeetModel",
        "realtimeProvider", "localVoiceKeepReady", "localVoiceProgressive", "dictationKeepReady", "handsFreeInterrupt", "kokoroSpeaker",
        "geminiVoice", "voiceSeconds", "drawingSource", "drawingModel", "drawingDetail", "drawingInstructions", "drawingScriptFont",
        "markerShortcut", "pieceMaker", "pieceMakerModel", "emailApp", "useClaudeCodePlan", "useCodexPlan",
        // 0.15 (Fournisseurs IA): the chosen backup answer source. Restored only once this version knows the field.
        "answerFallbackSource",
        // 0.14 (assistant vocal avancé): whether conversations are kept, and for how long. Restored only once this
        // version of the app knows the field (CanSetShellField).
        "conversationHistory", "conversationRetentionDays",
    };

    /// <summary>Preferences that describe this PC or its history, not the person's choices: never exported nor restored.</summary>
    public static IReadOnlyList<string> LocalOnlyPrefixes { get; } =
    [
        "openclicky.updates.", "pley.updates.", "updates.", "about.autoUpdate", "openclicky.window.", "dictation.orb.position",
        "openclicky.firstRunTour.", "openclicky.settingsTourPlayed", "pointer.lookMigrated", "account.", "openclicky.account.",
        "dictation.lastPinnedLanguage", "data.lastPrune",
        // Pley Sync: this PC's folder and choices (the synchronised settings never carry the synchronisation itself).
        "sync.",
    ];

    private readonly Preferences preferences;
    private readonly string shellFilePath;
    private readonly Action? shellChanged;

    /// <param name="shellChanged">Called after shell.json was written (OpenClickyConfiguration.Reload for the app's own file).</param>
    public SettingsDataCategory(Preferences preferences, string shellFilePath, StoreThread storeThread, Action? shellChanged = null) : base(storeThread)
    {
        this.preferences = preferences;
        this.shellFilePath = shellFilePath;
        this.shellChanged = shellChanged;
    }

    public override string Id => "settings";
    public override string Title => "Réglages";
    public override string Description => "Vos choix dans les paramètres, sans aucune clé API, jeton, mot de passe ni adresse de serveur.";
    public override string Glyph => "";
    public override DataCategoryKind Kind => DataCategoryKind.Settings;
    public override bool CanClear => false;
    public override string ClearWarning => "";
    protected override bool SupportsKeepBoth => false;

    protected override IReadOnlyList<string> Files => [preferences.FilePath, shellFilePath];

    public static bool IsPortablePreference(string key) =>
        !string.IsNullOrEmpty(key) && key.Length <= 200 && !LocalOnlyPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal))
        && !SecretFilter.IsSecretName(key);

    private static bool IsPortable(string source, string key, JsonNode? value) =>
        (source == "shell" ? PortableShellFields.Contains(key) : IsPortablePreference(key))
        && !SecretFilter.ContainsSecret(value)
        && (value?.ToJsonString().Length ?? 4) <= MaxValueBytes;

    protected override IReadOnlyList<Setting> CurrentItems()
    {
        var settings = new List<Setting>();
        foreach (var key in preferences.Keys.Order(StringComparer.Ordinal))
        {
            var value = preferences.Object(key);
            if (IsPortable("preferences", key, value)) settings.Add(new Setting("preferences", key, value));
        }
        if (OpenClickyConfiguration.ReadSettingsFile(shellFilePath) is OpenClickyConfiguration.SettingsFileReading.Readable readable)
        {
            foreach (var (key, value) in readable.JsonObject.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (value is not null && IsPortable("shell", key, value)) settings.Add(new Setting("shell", key, value.DeepClone()));
            }
        }
        return settings;
    }

    protected override byte[] Serialize(IReadOnlyList<Setting> items)
    {
        JsonObject Section(string source) => new(items.Where(item => item.Source == source)
            .Select(item => KeyValuePair.Create(item.Key, item.Value?.DeepClone())));
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["preferences"] = Section("preferences"),
            ["shell"] = Section("shell"),
        }, BackupJson.Options);
    }

    protected override ParsedItems<Setting> Parse(byte[] bytes)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(bytes, documentOptions: BackupJson.DocumentOptions); }
        catch (JsonException) { return new([], [], "Cette partie de la sauvegarde n’est pas un JSON valide."); }
        if (root is not JsonObject obj || BackupEntryJson.Text(obj, "format") != Format) return new([], [], "Cette partie de la sauvegarde a un format inconnu.");
        if (obj["version"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version < 1) return new([], [], "Cette partie de la sauvegarde a un format inconnu.");
        if (version > Version) return new([], [], "Cette partie vient d’une version plus récente de PleyCompanion.");
        var settings = new List<Setting>();
        var rejected = new List<string>();
        foreach (var source in new[] { "preferences", "shell" })
        {
            if (obj[source] is not JsonObject section) continue;
            foreach (var (key, value) in section)
            {
                if (settings.Count >= MaxSettings) return new([], [], "Cette partie contient trop de réglages : elle est refusée.");
                if (!IsPortable(source, key, value))
                {
                    // A secret or a local-only setting planted in a backup is dropped, and said once.
                    rejected.Add(SecretFilter.IsSecretName(key) || SecretFilter.ContainsSecret(value)
                        ? "Un réglage qui ressemblait à une clé ou à un jeton a été ignoré."
                        : $"Le réglage « {Shorten(key)} » ne se restaure pas sur un autre PC : ignoré.");
                    continue;
                }
                settings.Add(new Setting(source, key, value?.DeepClone()));
            }
        }
        return new(settings, rejected.Distinct().ToList());
    }

    protected override string KeyOf(Setting item) => item.Source + ":" + item.Key;
    protected override string ContentOf(Setting item) => KeyOf(item) + "=" + item.Json;
    protected override string TitleOf(Setting item) => item.Key;
    protected override string SensitiveTextOf(Setting item) => item.Json;

    // shell.json is written once at the end of a restore, through OpenClickyConfiguration.Update (it keeps unknown fields).
    private List<Setting>? pendingShell;

    protected override void BeginRestore() => pendingShell = [];

    protected override void EndRestore()
    {
        var changes = pendingShell;
        pendingShell = null;
        if (changes is not { Count: > 0 }) return;
        var written = OpenClickyConfiguration.Update(shellFilePath, settings =>
        {
            foreach (var change in changes) SetShellField(settings, change.Key, change.Value);
        });
        if (written) shellChanged?.Invoke();
    }

    protected override bool Add(Setting incoming, bool beside) => Apply(incoming);
    protected override bool Replace(Setting mine, Setting incoming) => Apply(incoming);

    private bool Apply(Setting setting)
    {
        if (setting.Source == "shell")
        {
            // Checked now (the value must fit the field's type), written at the end.
            if (!CanSetShellField(setting.Key, setting.Value)) return false;
            pendingShell?.Add(setting);
            return pendingShell is not null;
        }
        preferences.SetJson(setting.Key, setting.Value);
        return true;
    }

    private static PropertyInfo? ShellProperty(string field) => typeof(OpenClickyShellSettings).GetProperties()
        .FirstOrDefault(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == field && property.CanWrite);

    private static bool CanSetShellField(string field, JsonNode? value)
    {
        if (!PortableShellFields.Contains(field) || ShellProperty(field) is not { } property) return false;
        try
        {
            _ = value is null ? null : value.Deserialize(property.PropertyType, OpenClickyShellSettings.JsonOptions);
            return value is not null || Nullable.GetUnderlyingType(property.PropertyType) is not null || !property.PropertyType.IsValueType;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void SetShellField(OpenClickyShellSettings settings, string field, JsonNode? value)
    {
        if (ShellProperty(field) is not { } property) return;
        try { property.SetValue(settings, value?.Deserialize(property.PropertyType, OpenClickyShellSettings.JsonOptions)); }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) { }
    }

    /// <summary>Pley Sync: a preference removed on another PC goes back to its default here. A field of shell.json has no
    /// « absent » state: it stays (and its value comes back on the other PCs).</summary>
    protected override bool Remove(Setting mine)
    {
        if (mine.Source == "shell") return false;
        preferences.Remove(mine.Key);
        return true;
    }

    protected override int RemoveAll() => 0;
}
