// The common action registry: the things PleyCompanion knows how to do on the person's behalf, each with typed
// parameters, one permission and a sensitivity. Extensions declare their actions here; routines (Core/Routines),
// declarative commands and later the assistant chain them by id.
//
// Rules:
// - An action takes typed arguments, never a command line: an application by its name (Start menu), an http(s)
//   address, a folder or a file the person chose. A file that would run code (.exe, .bat, .ps1, .lnk…) is refused.
// - Sensitive actions (they open a file, lock the session, act on other windows) are always confirmed before they run.
// - RunAsync never throws: a failure, a refusal or a cancellation comes back as an ActionResult in French.

using System.Globalization;

namespace OpenClicky.Core.Extensions;

public enum ActionParameterKind
{
    Text,

    /// <summary>An absolute http or https address.</summary>
    Url,

    /// <summary>An installed application's name (« Visual Studio Code »), found through the Start menu.</summary>
    Application,

    /// <summary>A full folder path.</summary>
    Folder,

    /// <summary>A full file path; never a program or a script.</summary>
    File,

    /// <summary>A whole number between Minimum and Maximum.</summary>
    Number,

    /// <summary>One of Choices.</summary>
    Choice,
}

public sealed record ActionParameter(string Key, string Label, ActionParameterKind Kind, bool Required = true)
{
    public int MaxLength { get; init; } = 2000;
    public int Minimum { get; init; }
    public int Maximum { get; init; } = 3600;
    public IReadOnlyList<string> Choices { get; init; } = [];
    public string? Placeholder { get; init; }
}

/// <summary>An action's arguments by parameter key; missing keys read as "".</summary>
public sealed class ActionArguments
{
    private readonly Dictionary<string, string> values;

    public ActionArguments(IReadOnlyDictionary<string, string>? values = null) =>
        this.values = values is null ? new(StringComparer.Ordinal) : new(values, StringComparer.Ordinal);

    public static ActionArguments Empty { get; } = new();

    public string this[string key] => values.TryGetValue(key, out var value) ? value : "";

    public int Number(string key, int fallback = 0) =>
        int.TryParse(this[key].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : fallback;

    public IReadOnlyDictionary<string, string> Values => values;
}

/// <summary>How an action ended.</summary>
public sealed record ActionResult(bool Succeeded, string Message)
{
    public static ActionResult Ok(string message = "") => new(true, message);
    public static ActionResult Failed(string message) => new(false, message);
}

/// <summary>What a running action may use, besides its own captured services.</summary>
public sealed class ActionContext
{
    /// <summary>A short line for the progress display (« Ouverture de Visual Studio Code… »).</summary>
    public Action<string> Report { get; init; } = _ => { };

    /// <summary>Written to the app log; never a note's or the clipboard's contents.</summary>
    public Action<string> Log { get; init; } = _ => { };

    public static ActionContext None { get; } = new();
}

/// <summary>One action of the registry.</summary>
/// <param name="Id">Stable, « domaine.verbe » (« apps.open », « notes.create »); written in routines, never renamed.</param>
/// <param name="Title">In French, as shown in the routine editor (« Ouvrir une application »).</param>
public sealed record ActionDefinition(
    string Id,
    string Title,
    string Description,
    string Glyph,
    ExtensionPermission Permission,
    Func<ActionArguments, ActionContext, CancellationToken, Task<ActionResult>> Run)
{
    public IReadOnlyList<ActionParameter> Parameters { get; init; } = [];

    /// <summary>Confirmed before it runs, in the launcher, in a routine's preview and when the routine runs.</summary>
    public bool IsSensitive { get; init; }

    /// <summary>One line describing what this step will do with these arguments (« Ouvrir https://exemple.fr »).</summary>
    public Func<ActionArguments, string>? Describe { get; init; }

    /// <summary>The extension that declared it; set by the registry.</summary>
    public string ExtensionId { get; init; } = "";
}

public sealed class ActionRegistry
{
    /// <summary>Files that would run code when opened: refused by File parameters.</summary>
    public static readonly IReadOnlySet<string> ExecutableExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
        ".msi", ".msp", ".msc", ".scr", ".pif", ".cpl", ".lnk", ".url", ".reg", ".jar", ".dll", ".sys", ".inf", ".appref-ms",
        ".application", ".gadget", ".scf", ".ws", ".sct", ".xll", ".appx", ".msix", ".appxbundle", ".msixbundle", ".ps1xml",
        ".settingcontent-ms", ".library-ms", ".search-ms", ".diagcab", ".vb", ".py", ".pyw", ".sh",
    };

    private readonly object gate = new();
    private readonly Dictionary<string, ActionDefinition> actions = new(StringComparer.Ordinal);
    private Func<string, bool> isAvailable = _ => true;

    /// <summary>Decides whether an extension's actions can be used now (enabled and compatible); set by the extension host.</summary>
    public void SetAvailability(Func<string, bool> available) => isAvailable = available ?? (_ => true);

    public void Register(string extensionId, ActionDefinition action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            if (actions.ContainsKey(action.Id)) throw new InvalidOperationException($"An action named {action.Id} is already registered.");
            actions[action.Id] = action with { ExtensionId = extensionId };
        }
    }

    /// <summary>Every action, available or not, by title.</summary>
    public IReadOnlyList<ActionDefinition> All
    {
        get { lock (gate) return actions.Values.OrderBy(a => a.Title, StringComparer.CurrentCulture).ToList(); }
    }

    /// <summary>The actions whose extension is turned on.</summary>
    public IReadOnlyList<ActionDefinition> Available => All.Where(a => isAvailable(a.ExtensionId)).ToList();

    public ActionDefinition? Find(string id)
    {
        lock (gate) return actions.TryGetValue(id ?? "", out var action) ? action : null;
    }

    public bool IsAvailable(ActionDefinition action) => isAvailable(action.ExtensionId);

    /// <summary>Why these arguments cannot run this action, in French; empty when they can.</summary>
    public IReadOnlyList<string> Validate(string actionId, ActionArguments arguments)
    {
        if (Find(actionId) is not { } action) return [$"Action inconnue : « {actionId} »."];
        var errors = new List<string>();
        if (!IsAvailable(action)) errors.Add($"« {action.Title} » vient d’une extension désactivée.");
        foreach (var parameter in action.Parameters)
        {
            if (CheckParameter(parameter, arguments[parameter.Key]) is { } error) errors.Add(error);
        }
        return errors;
    }

    /// <summary>One argument's problem, or null.</summary>
    public static string? CheckParameter(ActionParameter parameter, string? raw)
    {
        var value = (raw ?? "").Trim();
        if (value.Length == 0) return parameter.Required ? $"« {parameter.Label} » est obligatoire." : null;
        if (value.Length > parameter.MaxLength) return $"« {parameter.Label} » dépasse {parameter.MaxLength} caractères.";
        switch (parameter.Kind)
        {
            case ActionParameterKind.Url:
                return ExtensionTemplate.IsSafeUrl(value, out _) ? null : $"« {parameter.Label} » doit être une adresse http:// ou https://.";
            case ActionParameterKind.Application:
                return value.IndexOfAny(['\\', '/', '"', '|', '<', '>', '&', '%']) >= 0 || value.Contains("..", StringComparison.Ordinal)
                    ? $"« {parameter.Label} » est le nom d’une application installée, pas un chemin ni une commande." : null;
            case ActionParameterKind.Folder:
                return IsFullPath(value) ? null : $"« {parameter.Label} » doit être un chemin de dossier complet (C:\\…).";
            case ActionParameterKind.File:
                if (!IsFullPath(value)) return $"« {parameter.Label} » doit être un chemin de fichier complet (C:\\…).";
                return IsExecutable(value) ? $"« {parameter.Label} » ne peut pas être un programme ni un script." : null;
            case ActionParameterKind.Number:
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= parameter.Minimum && number <= parameter.Maximum
                    ? null : $"« {parameter.Label} » doit être un nombre entre {parameter.Minimum} et {parameter.Maximum}.";
            case ActionParameterKind.Choice:
                return parameter.Choices.Contains(value) ? null : $"« {parameter.Label} » doit être l’un de : {string.Join(", ", parameter.Choices)}.";
            default:
                return value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t') ? $"« {parameter.Label} » contient des caractères invalides." : null;
        }
    }

    /// <summary>A file that would run code when opened (by its extension, including « fichier.pdf.exe » and « fichier.exe. »).</summary>
    public static bool IsExecutable(string path)
    {
        var name = path.Trim().TrimEnd('.', ' ');
        var extension = Path.GetExtension(name);
        return extension.Length > 0 && ExecutableExtensions.Contains(extension);
    }

    /// <summary>A rooted local or network path (« C:\… », « \\serveur\… »), without wildcards or device names.</summary>
    public static bool IsFullPath(string path)
    {
        if (path.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0) return false;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        var isDrive = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
        var isShare = path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length > 2;
        return isDrive || isShare;
    }

    /// <summary>The step as the person will read it in a preview.</summary>
    public string Describe(string actionId, ActionArguments arguments)
    {
        if (Find(actionId) is not { } action) return $"Action inconnue ({actionId})";
        try
        {
            if (action.Describe?.Invoke(arguments) is { Length: > 0 } text) return text;
        }
        catch (Exception) { }
        var first = action.Parameters.Select(p => arguments[p.Key]).FirstOrDefault(v => v.Length > 0);
        return first is null ? action.Title : $"{action.Title} : {first}";
    }

    /// <summary>
    /// Runs an action after checking it: availability, arguments, and for a sensitive one the confirmation.
    /// <paramref name="confirm"/> answers the question for sensitive actions; without it they are refused.
    /// </summary>
    public async Task<ActionResult> RunAsync(string actionId, ActionArguments arguments, ActionContext? context = null,
        Func<ActionDefinition, string, Task<bool>>? confirm = null, CancellationToken cancellation = default)
    {
        context ??= ActionContext.None;
        if (Find(actionId) is not { } action) return ActionResult.Failed($"Action inconnue : « {actionId} ».");
        var errors = Validate(actionId, arguments);
        if (errors.Count > 0) return ActionResult.Failed(errors[0]);
        if (cancellation.IsCancellationRequested) return ActionResult.Failed("Annulé.");
        if (action.IsSensitive)
        {
            var asked = confirm is not null && await SafeConfirm(confirm, action, Describe(actionId, arguments)).ConfigureAwait(false);
            if (!asked) return ActionResult.Failed($"« {action.Title} » n’a pas été confirmée.");
        }
        try
        {
            var result = await action.Run(arguments, context, cancellation).ConfigureAwait(false);
            return result ?? ActionResult.Ok();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return ActionResult.Failed("Annulé.");
        }
        catch (Exception error)
        {
            context.Log($"action {action.Id} failed: {error.GetType().Name}: {error.Message}");
            return ActionResult.Failed($"« {action.Title} » a échoué.");
        }
    }

    private static async Task<bool> SafeConfirm(Func<ActionDefinition, string, Task<bool>> confirm, ActionDefinition action, string description)
    {
        try { return await confirm(action, description).ConfigureAwait(false); }
        catch (Exception) { return false; }
    }
}
