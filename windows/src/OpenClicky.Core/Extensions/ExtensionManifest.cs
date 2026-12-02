// The manifest of a PleyCompanion extension (extension.json), its checks and its version rules.
//
// Two kinds of extensions share this manifest:
// - Built-in extensions (calculator, clipboard, notes, drawings, system commands…) are compiled into PleyCompanion
//   and reviewed with it. Their manifest is built in code and describes what they show and may do.
// - Local extensions are a folder in %LOCALAPPDATA%\PleyCompanion\Extensions\<id>\ holding only an extension.json
//   that the person put there. They contain no code: each command opens an address, copies a text or runs an action
//   of the common registry (ExtensionActions.cs), always within the permissions they declare. Nothing is downloaded.
//
// A manifest that does not pass Read is never loaded: the management window shows why, in French.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Extensions;

/// <summary>What a declarative command does when it is run.</summary>
public enum ExtensionRunKind
{
    /// <summary>Opens an http or https address built from a template ("https://fr.wikipedia.org/w/index.php?search={query}").</summary>
    OpenUrl,

    /// <summary>Copies a text built from a template.</summary>
    CopyText,

    /// <summary>Runs an action of the common registry with fixed or templated arguments.</summary>
    Action,
}

/// <summary>A command's behaviour. Templates may use {query} (what was typed after the keyword) and {setting:key}.</summary>
public sealed record ExtensionRun(ExtensionRunKind Kind, string Template = "")
{
    /// <summary>For <see cref="ExtensionRunKind.Action"/>: the registry action ("notes.create").</summary>
    public string ActionId { get; init; } = "";

    /// <summary>For <see cref="ExtensionRunKind.Action"/>: the action's arguments, templates allowed.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
}

/// <summary>A further action on a command's row, in the launcher's Ctrl + K menu.</summary>
public sealed record ExtensionCommandAction(string Title, ExtensionRun Run);

/// <summary>One entry an extension adds to the launcher.</summary>
/// <param name="Id">Unique in the extension: lower-case letters, digits and dashes.</param>
/// <param name="Keywords">Words that find it; the first one also takes the rest of the query as {query} (« wiki paris »).</param>
/// <param name="Run">What Entrée does; null for built-in extensions, whose rows come from their own code.</param>
public sealed record ExtensionCommand(string Id, string Title, string Subtitle, string Glyph, IReadOnlyList<string> Keywords, ExtensionRun? Run = null)
{
    public IReadOnlyList<ExtensionCommandAction> Actions { get; init; } = [];
}

public enum ExtensionSettingKind
{
    Toggle,
    Text,
    Choice,
}

/// <summary>One of an extension's own settings, edited in the management window.</summary>
public sealed record ExtensionSetting(string Key, string Label, ExtensionSettingKind Kind, string Default)
{
    public IReadOnlyList<string> Choices { get; init; } = [];
}

public sealed record ExtensionManifest(
    int Schema,
    string Id,
    string Name,
    string Description,
    string Version,
    string Glyph,
    IReadOnlyList<ExtensionPermission> Permissions,
    IReadOnlyList<ExtensionCommand> Commands)
{
    public string Author { get; init; } = "";

    /// <summary>The oldest PleyCompanion version it works with ("0.13.0"), or null for any.</summary>
    public string? MinAppVersion { get; init; }

    public IReadOnlyList<ExtensionSetting> Settings { get; init; } = [];

    public bool Allows(ExtensionPermission permission) => Permissions.Contains(permission);
}

/// <summary>The outcome of <see cref="ExtensionManifestReader.Read"/>: a manifest, or the reasons it was refused.</summary>
public sealed record ExtensionManifestResult(ExtensionManifest? Manifest, IReadOnlyList<string> Errors)
{
    public bool IsValid => Manifest is not null;
}

public static partial class ExtensionManifestReader
{
    /// <summary>The manifest format this version reads. A higher one is refused as « trop récent ».</summary>
    public const int CurrentSchema = 1;

    public const string FileName = "extension.json";

    /// <summary>Larger files are not even parsed.</summary>
    public const int MaxBytes = 64 * 1024;

    public const int MaxCommands = 50;
    public const int MaxSettings = 20;
    public const int MaxKeywords = 10;
    public const int MaxActionsPerCommand = 6;

    /// <summary>Ids that only built-in extensions use.</summary>
    public const string ReservedPrefix = "pley.";

    public const string DefaultGlyph = ""; // Puzzle

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?){1,3}$")]
    private static partial Regex ExtensionIdPattern();

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]{0,38}[a-z0-9])?$")]
    private static partial Regex CommandIdPattern();

    [GeneratedRegex(@"^[a-z][a-zA-Z0-9]{0,31}$")]
    private static partial Regex SettingKeyPattern();

    [GeneratedRegex(@"^[a-z0-9-]+(\.[a-z0-9-]+)+$")]
    private static partial Regex ActionIdPattern();

    /// <summary>Reads a manifest file's text. <paramref name="builtIn"/> allows the reserved « pley. » prefix.</summary>
    public static ExtensionManifestResult Read(string json, bool builtIn = false)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(json)) return Refused("Le fichier extension.json est vide.");
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) return Refused($"Le fichier extension.json dépasse {MaxBytes / 1024} Ko.");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 });
        }
        catch (JsonException error)
        {
            return Refused($"Le fichier extension.json n’est pas un JSON valide (ligne {(error.LineNumber ?? 0) + 1}).");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Refused("Le fichier extension.json doit contenir un objet.");

            // TryGetInt32 throws on a string or null: check the kind first, so « "schema": "1" » is only an invalid manifest.
            var schema = root.TryGetProperty("schema", out var schemaElement) && schemaElement.ValueKind == JsonValueKind.Number && schemaElement.TryGetInt32(out var number) ? number : 0;
            if (schema < 1) errors.Add("Le champ « schema » est obligatoire (1).");
            else if (schema > CurrentSchema) errors.Add($"Cette extension utilise le format {schema}, trop récent pour cette version de PleyCompanion (format {CurrentSchema}).");

            var id = Text(root, "id", 80);
            if (!ExtensionIdPattern().IsMatch(id)) errors.Add("L’identifiant « id » doit ressembler à « auteur.nom » : lettres minuscules, chiffres et tirets.");
            else if (!builtIn && id.StartsWith(ReservedPrefix, StringComparison.Ordinal)) errors.Add("Les identifiants commençant par « pley. » sont réservés aux extensions intégrées.");

            var name = Text(root, "name", 60);
            if (name.Length == 0) errors.Add("Le nom « name » est obligatoire.");
            var description = Text(root, "description", 300);
            var version = Text(root, "version", 40);
            if (!ExtensionVersion.TryParse(version, out _)) errors.Add("La version « version » doit être de la forme 1.0.0.");
            var minApp = Text(root, "minAppVersion", 40);
            if (minApp.Length > 0 && !ExtensionVersion.TryParse(minApp, out _)) errors.Add("« minAppVersion » doit être de la forme 0.13.0.");

            var permissions = new List<ExtensionPermission>();
            foreach (var raw in Strings(root, "permissions", 20, 40))
            {
                if (ExtensionPermissions.Parse(raw) is { } permission) { if (!permissions.Contains(permission)) permissions.Add(permission); }
                else errors.Add($"Permission inconnue : « {raw} ».");
            }

            var settings = ReadSettings(root, errors);
            var commands = ReadCommands(root, errors, builtIn, settings);
            if (commands.Count == 0 && !builtIn) errors.Add("L’extension doit déclarer au moins une commande.");
            CheckPermissions(commands, permissions, errors);

            if (errors.Count > 0) return new(null, errors);
            return new(new ExtensionManifest(schema, id, name, description, version, Glyph(root, "icon"), permissions, commands)
            {
                Author = Text(root, "author", 80),
                MinAppVersion = minApp.Length > 0 ? minApp : null,
                Settings = settings,
            }, []);
        }

        ExtensionManifestResult Refused(string error) => new(null, [error]);
    }

    /// <summary>The commands' runs that need a permission the manifest does not declare.</summary>
    private static void CheckPermissions(IEnumerable<ExtensionCommand> commands, List<ExtensionPermission> permissions, List<string> errors)
    {
        foreach (var command in commands)
        {
            foreach (var run in RunsOf(command))
            {
                var needed = run.Kind switch
                {
                    ExtensionRunKind.OpenUrl => ExtensionPermission.WebOpen,
                    ExtensionRunKind.CopyText => ExtensionPermission.ClipboardWrite,
                    _ => (ExtensionPermission?)null,
                };
                if (needed is { } permission && !permissions.Contains(permission))
                    errors.Add($"La commande « {command.Id} » a besoin de la permission « {permission.Name()} ».");
            }
        }
    }

    internal static IEnumerable<ExtensionRun> RunsOf(ExtensionCommand command)
    {
        if (command.Run is { } run) yield return run;
        foreach (var action in command.Actions) yield return action.Run;
    }

    private static List<ExtensionSetting> ReadSettings(JsonElement root, List<string> errors)
    {
        var settings = new List<ExtensionSetting>();
        if (!root.TryGetProperty("settings", out var list) || list.ValueKind != JsonValueKind.Array) return settings;
        foreach (var element in list.EnumerateArray().Take(MaxSettings + 1))
        {
            if (settings.Count == MaxSettings) { errors.Add($"Au plus {MaxSettings} réglages par extension."); break; }
            if (element.ValueKind != JsonValueKind.Object) { errors.Add("Chaque réglage doit être un objet."); continue; }
            var key = Text(element, "key", 32);
            if (!SettingKeyPattern().IsMatch(key)) { errors.Add($"Clé de réglage invalide : « {key} »."); continue; }
            if (settings.Any(s => s.Key == key)) { errors.Add($"Le réglage « {key} » est déclaré deux fois."); continue; }
            var kind = Text(element, "type", 20) switch
            {
                "toggle" => ExtensionSettingKind.Toggle,
                "choice" => ExtensionSettingKind.Choice,
                "text" => ExtensionSettingKind.Text,
                _ => (ExtensionSettingKind?)null,
            };
            if (kind is null) { errors.Add($"Le réglage « {key} » doit être de type toggle, text ou choice."); continue; }
            var choices = Strings(element, "choices", 20, 60);
            var fallback = Text(element, "default", 200);
            if (kind == ExtensionSettingKind.Choice && choices.Count == 0) { errors.Add($"Le réglage « {key} » doit proposer des choix."); continue; }
            if (kind == ExtensionSettingKind.Choice && !choices.Contains(fallback)) fallback = choices[0];
            if (kind == ExtensionSettingKind.Toggle && fallback is not ("true" or "false")) fallback = "false";
            var label = Text(element, "label", 60);
            settings.Add(new ExtensionSetting(key, label.Length > 0 ? label : key, kind.Value, fallback) { Choices = choices });
        }
        return settings;
    }

    private static List<ExtensionCommand> ReadCommands(JsonElement root, List<string> errors, bool builtIn, List<ExtensionSetting> settings)
    {
        var commands = new List<ExtensionCommand>();
        if (!root.TryGetProperty("commands", out var list) || list.ValueKind != JsonValueKind.Array) return commands;
        foreach (var element in list.EnumerateArray().Take(MaxCommands + 1))
        {
            if (commands.Count == MaxCommands) { errors.Add($"Au plus {MaxCommands} commandes par extension."); break; }
            if (element.ValueKind != JsonValueKind.Object) { errors.Add("Chaque commande doit être un objet."); continue; }
            var id = Text(element, "id", 40);
            if (!CommandIdPattern().IsMatch(id)) { errors.Add($"Identifiant de commande invalide : « {id} »."); continue; }
            if (commands.Any(c => c.Id == id)) { errors.Add($"La commande « {id} » est déclarée deux fois."); continue; }
            var title = Text(element, "title", 80);
            if (title.Length == 0) { errors.Add($"La commande « {id} » doit avoir un titre."); continue; }
            var keywords = Strings(element, "keywords", MaxKeywords, 30).Select(k => k.ToLowerInvariant()).Distinct().ToList();
            if (keywords.Any(k => k.Contains(' '))) { errors.Add($"Les mots-clés de « {id} » ne doivent pas contenir d’espace."); continue; }
            ExtensionRun? run = null;
            if (element.TryGetProperty("run", out var runElement)) run = ReadRun(runElement, id, errors, settings);
            else if (!builtIn) { errors.Add($"La commande « {id} » doit dire ce qu’elle fait (« run »)."); continue; }
            var actions = new List<ExtensionCommandAction>();
            if (element.TryGetProperty("actions", out var actionList) && actionList.ValueKind == JsonValueKind.Array)
            {
                foreach (var actionElement in actionList.EnumerateArray().Take(MaxActionsPerCommand))
                {
                    var actionTitle = actionElement.ValueKind == JsonValueKind.Object ? Text(actionElement, "title", 60) : "";
                    if (actionTitle.Length == 0) { errors.Add($"Une action de « {id} » n’a pas de titre."); continue; }
                    if (!actionElement.TryGetProperty("run", out var actionRun)) { errors.Add($"L’action « {actionTitle} » de « {id} » ne dit pas ce qu’elle fait."); continue; }
                    if (ReadRun(actionRun, id, errors, settings) is { } parsed) actions.Add(new ExtensionCommandAction(actionTitle, parsed));
                }
            }
            commands.Add(new ExtensionCommand(id, title, Text(element, "subtitle", 120), Glyph(element, "icon"), keywords, run) { Actions = actions });
        }
        return commands;
    }

    private static ExtensionRun? ReadRun(JsonElement element, string commandId, List<string> errors, List<ExtensionSetting> settings)
    {
        if (element.ValueKind != JsonValueKind.Object) { errors.Add($"« run » de « {commandId} » doit être un objet."); return null; }
        var type = Text(element, "type", 20);
        ExtensionRun? run = type switch
        {
            "openUrl" => new ExtensionRun(ExtensionRunKind.OpenUrl, Text(element, "url", 2048)),
            "copyText" => new ExtensionRun(ExtensionRunKind.CopyText, Text(element, "text", 4000, trim: false)),
            "action" => new ExtensionRun(ExtensionRunKind.Action) { ActionId = Text(element, "action", 60), Arguments = Arguments(element) },
            _ => null,
        };
        if (run is null) { errors.Add($"« run.type » de « {commandId} » doit être openUrl, copyText ou action."); return null; }
        if (run.Kind == ExtensionRunKind.OpenUrl && !ExtensionTemplate.IsSafeUrlTemplate(run.Template))
        {
            errors.Add($"L’adresse de « {commandId} » doit commencer par https:// ou http:// suivi d’un nom de site fixe.");
            return null;
        }
        if (run.Kind == ExtensionRunKind.CopyText && run.Template.Length == 0) { errors.Add($"Le texte à copier de « {commandId} » est vide."); return null; }
        if (run.Kind == ExtensionRunKind.Action && !ActionIdPattern().IsMatch(run.ActionId)) { errors.Add($"L’action de « {commandId} » est invalide."); return null; }
        foreach (var key in ExtensionTemplate.SettingKeys(run.Template).Concat(run.Arguments.Values.SelectMany(ExtensionTemplate.SettingKeys)))
        {
            if (!settings.Any(s => s.Key == key)) { errors.Add($"« {commandId} » utilise le réglage inconnu « {key} »."); return null; }
        }
        return run;
    }

    private static Dictionary<string, string> Arguments(JsonElement element)
    {
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!element.TryGetProperty("arguments", out var list) || list.ValueKind != JsonValueKind.Object) return arguments;
        foreach (var property in list.EnumerateObject().Take(12))
        {
            var value = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? "",
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null,
            };
            if (value is not null && property.Name.Length <= 32) arguments[property.Name] = value.Length > 4000 ? value[..4000] : value;
        }
        return arguments;
    }

    private static string Text(JsonElement element, string name, int max, bool trim = true)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        var text = value.GetString() ?? "";
        if (trim) text = text.Trim();
        text = new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());
        return text.Length > max ? text[..max] : text;
    }

    private static List<string> Strings(JsonElement element, string name, int maxCount, int maxLength)
    {
        var list = new List<string>();
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in value.EnumerateArray().Take(maxCount))
        {
            if (item.ValueKind != JsonValueKind.String) continue;
            var text = (item.GetString() ?? "").Trim();
            if (text.Length > 0 && text.Length <= maxLength && !text.Any(char.IsControl)) list.Add(text);
        }
        return list;
    }

    /// <summary>A Segoe Fluent Icons code point, given as « E721 » or as the character itself; the puzzle piece otherwise.</summary>
    private static string Glyph(JsonElement element, string name)
    {
        var raw = Text(element, name, 8);
        if (raw.Length == 1 && raw[0] is >= '' and <= '') return raw;
        if (raw.Length == 4 && int.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) && code is >= 0xE000 and <= 0xF8FF)
            return ((char)code).ToString();
        return DefaultGlyph;
    }
}

/// <summary>Versions in manifests: « 1.2.3 », an optional « -suffixe » ignored for compatibility.</summary>
public readonly record struct ExtensionVersion(int Major, int Minor, int Patch) : IComparable<ExtensionVersion>
{
    public static bool TryParse(string? text, out ExtensionVersion version)
    {
        version = default;
        var core = (text ?? "").Trim().Split('-', 2)[0];
        var parts = core.Split('.');
        if (parts.Length is < 2 or > 3) return false;
        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 6 || !parts[i].All(char.IsAsciiDigit)) return false;
            numbers[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
        }
        version = new ExtensionVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public int CompareTo(ExtensionVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);

    /// <summary>True when <paramref name="appVersion"/> is at least the manifest's minimum (or either does not parse: no claim, no refusal).</summary>
    public static bool IsCompatible(string? minAppVersion, string appVersion) =>
        string.IsNullOrWhiteSpace(minAppVersion) || !TryParse(minAppVersion, out var minimum) || !TryParse(appVersion, out var app) || app.CompareTo(minimum) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
