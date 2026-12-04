// What an extension may do, declared in its manifest and shown to the person before it is turned on.
//
// The names are stable strings ("clipboard.write"): they are written in manifests and in extensions.json, so a
// permission is never renamed or given another meaning, only added. Unknown names make a manifest invalid: an
// extension cannot ask for something this version of PleyCompanion does not know how to limit.

namespace OpenClicky.Core.Extensions;

public enum ExtensionPermission
{
    /// <summary>Reads the clipboard history (« pp »).</summary>
    ClipboardRead,

    /// <summary>Puts text on the clipboard.</summary>
    ClipboardWrite,

    NotesRead,
    NotesWrite,
    DrawingsRead,

    /// <summary>Searches and opens local files.</summary>
    FilesRead,

    /// <summary>Opens http and https addresses in the default browser.</summary>
    WebOpen,

    /// <summary>Starts installed applications (Start menu and App Paths only, never a command line).</summary>
    AppsLaunch,

    SystemAudio,

    /// <summary>Locks the session.</summary>
    SystemSession,

    /// <summary>Opens Windows Settings pages, the Task Manager and similar system windows.</summary>
    SystemSettings,

    SystemInfo,

    /// <summary>Moves, switches and resizes other applications' windows.</summary>
    WindowsManage,

    /// <summary>Types text into the window that was in front.</summary>
    TextInsert,

    /// <summary>Opens PleyCompanion's own windows (Settings, dictation, assistant).</summary>
    PleyApp,

    /// <summary>Reads the tasks of the base connected in Pley Tasks (0.14).</summary>
    TasksRead,

    /// <summary>Adds tasks to the base connected in Pley Tasks (0.14).</summary>
    TasksWrite,
}

public static class ExtensionPermissions
{
    private static readonly (ExtensionPermission Permission, string Name, string Label, bool Sensitive)[] Table =
    [
        (ExtensionPermission.ClipboardRead, "clipboard.read", "Lire l’historique du presse-papiers", true),
        (ExtensionPermission.ClipboardWrite, "clipboard.write", "Copier du texte dans le presse-papiers", false),
        (ExtensionPermission.NotesRead, "notes.read", "Lire vos notes", false),
        (ExtensionPermission.NotesWrite, "notes.write", "Créer et modifier des notes", false),
        (ExtensionPermission.DrawingsRead, "drawings.read", "Lire vos dessins enregistrés", false),
        (ExtensionPermission.FilesRead, "files.read", "Rechercher et ouvrir vos fichiers", true),
        (ExtensionPermission.WebOpen, "web.open", "Ouvrir des pages web dans votre navigateur", false),
        (ExtensionPermission.AppsLaunch, "apps.launch", "Lancer des applications installées", false),
        (ExtensionPermission.SystemAudio, "system.audio", "Régler le volume et la sortie audio", false),
        (ExtensionPermission.SystemSession, "system.session", "Verrouiller la session Windows", true),
        (ExtensionPermission.SystemSettings, "system.settings", "Ouvrir les paramètres et outils de Windows", false),
        (ExtensionPermission.SystemInfo, "system.info", "Lire les informations du système", false),
        (ExtensionPermission.WindowsManage, "windows.manage", "Déplacer et activer les fenêtres des autres applications", true),
        (ExtensionPermission.TextInsert, "text.insert", "Écrire du texte dans la fenêtre active", true),
        (ExtensionPermission.PleyApp, "pley.app", "Ouvrir les fenêtres de PleyCompanion", false),
        (ExtensionPermission.TasksRead, "tasks.read", "Lire vos tâches Pley Tasks", false),
        (ExtensionPermission.TasksWrite, "tasks.write", "Ajouter des tâches à votre base Pley Tasks", false),
    ];

    public static IReadOnlyList<ExtensionPermission> All { get; } = Table.Select(row => row.Permission).ToList();

    /// <summary>The manifest name ("clipboard.write").</summary>
    public static string Name(this ExtensionPermission permission) => Row(permission).Name;

    /// <summary>What it allows, in French, for the management window.</summary>
    public static string Label(this ExtensionPermission permission) => Row(permission).Label;

    /// <summary>Reads private data or acts on other applications: shown in the warning colour and asked about.</summary>
    public static bool IsSensitive(this ExtensionPermission permission) => Row(permission).Sensitive;

    /// <summary>The permission called <paramref name="name"/> (exact, lower case), or null when this version does not know it.</summary>
    public static ExtensionPermission? Parse(string? name)
    {
        var wanted = (name ?? "").Trim();
        foreach (var row in Table)
            if (string.Equals(row.Name, wanted, StringComparison.Ordinal)) return row.Permission;
        return null;
    }

    private static (ExtensionPermission Permission, string Name, string Label, bool Sensitive) Row(ExtensionPermission permission)
    {
        foreach (var row in Table)
            if (row.Permission == permission) return row;
        throw new ArgumentOutOfRangeException(nameof(permission), permission, null);
    }
}

/// <summary>Thrown when an extension uses something its manifest did not ask for.</summary>
public sealed class ExtensionPermissionException(string extensionId, ExtensionPermission permission)
    : InvalidOperationException($"L’extension {extensionId} n’a pas la permission « {permission.Name()} ».")
{
    public string ExtensionId { get; } = extensionId;
    public ExtensionPermission Permission { get; } = permission;
}
