// The launcher's system commands, described as data (Mission 4, « Launcher avancé », 2 December 2026).
//
// Each command has a stable id (« system:lock »), a French title, search words in French and English, a Segoe Fluent
// Icons glyph, the permission it needs (the extension registry's names: system.session, system.settings, system.audio,
// system.info, files.read) and, when it is sensitive, the question the launcher asks first. Nothing here runs anything:
// SystemCommandsLauncherProvider turns a command into a launcher row, and ISystemControl does the Windows side.
// The extensions architecture (Core/Extensions, internal extension « pley.systeme ») wraps the same provider.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.SystemCommands;

public enum SystemCommandKind
{
    LockSession,
    Sleep,
    SignOut,
    Restart,
    ShutDown,
    EmptyRecycleBin,
    TaskManager,
    SettingsPage,
    Folder,
    VolumeUp,
    VolumeDown,
    ToggleMute,
    ChooseAudioOutput,
    SystemInfo,
}

/// <summary>Permission names shared with the extensions registry (Core/Extensions/ExtensionPermissions.cs).</summary>
public static class SystemPermissions
{
    public const string Session = "system.session";
    public const string Settings = "system.settings";
    public const string Audio = "system.audio";
    public const string Info = "system.info";
    public const string Files = "files.read";
}

/// <param name="Id">Stable and prefixed by the provider (« system:lock »): remembered in favourites, aliases and shortcuts.</param>
/// <param name="Keywords">Extra search words, written without accents (French and English).</param>
public sealed record SystemCommand(
    string Id,
    string Title,
    string Subtitle,
    string Glyph,
    string Category,
    SystemCommandKind Kind,
    string Permission,
    IReadOnlyList<string> Keywords)
{
    /// <summary>The « ms-settings: » page of a <see cref="SystemCommandKind.SettingsPage"/> command.</summary>
    public string? SettingsAddress { get; init; }

    /// <summary>The folder of a <see cref="SystemCommandKind.Folder"/> command.</summary>
    public SystemFolder? Folder { get; init; }

    /// <summary>Asked before running: every command that ends the session, restarts, stops the PC or deletes.</summary>
    public LauncherConfirmation? Confirm { get; init; }

    /// <summary>Deletes something (the recycle bin): shown in the danger colour and always confirmed.</summary>
    public bool IsDestructive { get; init; }

    /// <summary>Sensitive commands are never run by a global shortcut without the launcher's question.</summary>
    public bool IsSensitive => Confirm != null || IsDestructive;
}

public static class SystemCommandCatalog
{
    public const string SystemCategory = "Système";
    public const string SettingsCategory = "Paramètres Windows";
    public const string FoldersCategory = "Dossiers";

    public const string Prefix = "system:";

    private static SystemCommand Session(string id, string title, string subtitle, string glyph, SystemCommandKind kind,
        string[] keywords, LauncherConfirmation? confirm = null) =>
        new(Prefix + id, title, subtitle, glyph, SystemCategory, kind, SystemPermissions.Session, keywords) { Confirm = confirm };

    private static SystemCommand Settings(string id, string title, string address, string glyph, params string[] keywords) =>
        new(Prefix + "settings-" + id, title, "Paramètres Windows", glyph, SettingsCategory, SystemCommandKind.SettingsPage,
            SystemPermissions.Settings, keywords) { SettingsAddress = address };

    private static SystemCommand OpenFolder(string id, string title, SystemFolder folder, string glyph, params string[] keywords) =>
        new(Prefix + "folder-" + id, title, "Dossier", glyph, FoldersCategory, SystemCommandKind.Folder, SystemPermissions.Files,
            keywords) { Folder = folder };

    /// <summary>Every command, in the order shown when « sys » is typed alone.</summary>
    public static IReadOnlyList<SystemCommand> All { get; } =
    [
        Session("lock", "Verrouiller la session", "Comme Windows + L", "", SystemCommandKind.LockSession,
            ["verrouiller", "verrou", "lock", "bloquer", "session", "ecran de verrouillage"]),
        Session("sleep", "Mettre en veille", "Le PC se met en veille", "", SystemCommandKind.Sleep,
            ["veille", "sleep", "suspendre", "dormir"],
            new LauncherConfirmation("Mettre le PC en veille ?", "Les applications restent ouvertes.", "Mettre en veille")),
        Session("sign-out", "Se déconnecter", "Ferme la session Windows", "", SystemCommandKind.SignOut,
            ["deconnecter", "deconnexion", "sign out", "logout", "log off", "fermer la session"],
            new LauncherConfirmation("Se déconnecter de Windows ?", "Les applications ouvertes seront fermées ; elles peuvent vous demander d’enregistrer.", "Se déconnecter")),
        Session("restart", "Redémarrer", "Redémarre le PC", "", SystemCommandKind.Restart,
            ["redemarrer", "restart", "reboot", "relancer le pc"],
            new LauncherConfirmation("Redémarrer le PC ?", "Les applications ouvertes seront fermées ; elles peuvent vous demander d’enregistrer.", "Redémarrer")),
        Session("shutdown", "Arrêter le PC", "Éteint l’ordinateur", "", SystemCommandKind.ShutDown,
            ["arreter", "eteindre", "shutdown", "shut down", "power off", "arret"],
            new LauncherConfirmation("Arrêter le PC ?", "Les applications ouvertes seront fermées ; elles peuvent vous demander d’enregistrer.", "Arrêter")),
        new(Prefix + "empty-recycle-bin", "Vider la corbeille", "Supprime définitivement les fichiers de la corbeille", "",
            SystemCategory, SystemCommandKind.EmptyRecycleBin, SystemPermissions.Session, ["vider", "corbeille", "recycle bin", "empty trash", "poubelle"])
        {
            IsDestructive = true,
            Confirm = new LauncherConfirmation("Vider la corbeille ?", "Les fichiers de la corbeille seront supprimés définitivement.", "Vider"),
        },
        new(Prefix + "task-manager", "Ouvrir le gestionnaire des tâches", "Applications, processus et performances", "",
            SystemCategory, SystemCommandKind.TaskManager, SystemPermissions.Settings, ["gestionnaire des taches", "task manager", "taskmgr", "processus", "performances"]),
        new(Prefix + "volume-up", "Monter le volume", "+ 10 %", "", SystemCategory, SystemCommandKind.VolumeUp, SystemPermissions.Audio,
            ["volume", "son", "plus fort", "augmenter", "volume up", "louder"]),
        new(Prefix + "volume-down", "Baisser le volume", "− 10 %", "", SystemCategory, SystemCommandKind.VolumeDown, SystemPermissions.Audio,
            ["volume", "son", "moins fort", "diminuer", "volume down", "quieter"]),
        new(Prefix + "mute", "Couper ou réactiver le son", "Sortie audio par défaut", "", SystemCategory, SystemCommandKind.ToggleMute, SystemPermissions.Audio,
            ["muet", "mute", "unmute", "couper le son", "reactiver le son", "silence", "son"]),
        new(Prefix + "audio-output", "Changer de périphérique audio", "Haut-parleurs, casque, écran…", "", SystemCategory, SystemCommandKind.ChooseAudioOutput, SystemPermissions.Audio,
            ["sortie audio", "peripherique audio", "haut-parleurs", "casque", "enceinte", "audio output", "speakers", "headphones"]),
        new(Prefix + "info", "Informations système", "Windows, processeur, mémoire, disque", "", SystemCategory, SystemCommandKind.SystemInfo, SystemPermissions.Info,
            ["informations systeme", "infos", "system info", "a propos", "memoire", "ram", "processeur", "cpu", "version de windows", "disque"]),

        Settings("home", "Ouvrir les paramètres Windows", "ms-settings:", "", "parametres", "settings", "reglages", "windows"),
        Settings("network", "Paramètres réseau", "ms-settings:network-status", "", "reseau", "network", "internet", "ethernet", "connexion"),
        Settings("wifi", "Paramètres Wi-Fi", "ms-settings:network-wifi", "", "wifi", "wi-fi", "sans fil", "wireless"),
        Settings("vpn", "Paramètres VPN", "ms-settings:network-vpn", "", "vpn"),
        Settings("bluetooth", "Bluetooth et appareils", "ms-settings:bluetooth", "", "bluetooth", "appareils", "devices"),
        Settings("sound", "Paramètres du son", "ms-settings:sound", "", "son", "sound", "audio", "micro", "microphone"),
        Settings("display", "Paramètres d’affichage", "ms-settings:display", "", "affichage", "ecran", "display", "resolution", "echelle", "luminosite"),
        Settings("night-light", "Éclairage nocturne", "ms-settings:nightlight", "", "eclairage nocturne", "night light", "lumiere bleue"),
        Settings("personalization", "Personnalisation", "ms-settings:personalization", "", "personnalisation", "fond d'ecran", "arriere-plan", "theme", "wallpaper"),
        Settings("colors", "Couleurs et mode sombre", "ms-settings:colors", "", "couleurs", "mode sombre", "mode clair", "dark mode", "theme"),
        Settings("taskbar", "Barre des tâches", "ms-settings:taskbar", "", "barre des taches", "taskbar"),
        Settings("multitasking", "Multitâche et ancrage", "ms-settings:multitasking", "", "multitache", "ancrage", "snap", "bureaux virtuels"),
        Settings("update", "Windows Update", "ms-settings:windowsupdate", "", "mise a jour", "windows update", "update"),
        Settings("apps", "Applications installées", "ms-settings:appsfeatures", "", "applications installees", "desinstaller", "uninstall", "apps"),
        Settings("startup", "Applications au démarrage", "ms-settings:startupapps", "", "demarrage", "startup", "lancement"),
        Settings("default-apps", "Applications par défaut", "ms-settings:defaultapps", "", "applications par defaut", "default apps", "navigateur par defaut"),
        Settings("power", "Alimentation et batterie", "ms-settings:powersleep", "", "alimentation", "batterie", "power", "battery", "economie d'energie"),
        Settings("storage", "Stockage", "ms-settings:storagesense", "", "stockage", "disque", "storage", "espace disque"),
        Settings("privacy", "Confidentialité et sécurité", "ms-settings:privacy", "", "confidentialite", "privacy", "securite", "autorisations"),
        Settings("notifications", "Notifications", "ms-settings:notifications", "", "notifications", "ne pas deranger", "do not disturb"),
        Settings("date-time", "Date et heure", "ms-settings:dateandtime", "", "date", "heure", "fuseau horaire", "time"),
        Settings("language", "Langue et région", "ms-settings:regionlanguage", "", "langue", "region", "clavier", "language", "keyboard"),
        Settings("mouse", "Souris", "ms-settings:mousetouchpad", "", "souris", "mouse", "curseur"),
        Settings("printers", "Imprimantes et scanners", "ms-settings:printers", "", "imprimante", "printer", "scanner"),
        Settings("accounts", "Comptes", "ms-settings:yourinfo", "", "compte", "account", "utilisateur"),
        Settings("about", "À propos de ce PC", "ms-settings:about", "", "a propos", "about", "nom du pc", "specifications"),

        OpenFolder("desktop", "Bureau", SystemFolder.Desktop, "", "bureau", "desktop"),
        OpenFolder("documents", "Documents", SystemFolder.Documents, "", "documents", "mes documents"),
        OpenFolder("downloads", "Téléchargements", SystemFolder.Downloads, "", "telechargements", "downloads"),
        OpenFolder("pictures", "Images", SystemFolder.Pictures, "", "images", "photos", "pictures"),
        OpenFolder("music", "Musique", SystemFolder.Music, "", "musique", "music"),
        OpenFolder("videos", "Vidéos", SystemFolder.Videos, "", "videos"),
        OpenFolder("home", "Dossier personnel", SystemFolder.Home, "", "dossier personnel", "home", "utilisateur", "profil"),
        OpenFolder("this-pc", "Ce PC", SystemFolder.ThisPC, "", "ce pc", "this pc", "poste de travail", "lecteurs", "disques"),
        OpenFolder("recycle-bin", "Corbeille", SystemFolder.RecycleBin, "", "corbeille", "recycle bin", "poubelle"),
        OpenFolder("app-data", "Données de PleyCompanion", SystemFolder.AppData, "", "donnees pleycompanion", "dossier pley", "app data"),
    ];

    /// <summary>The command with this id, or null.</summary>
    public static SystemCommand? Find(string id) => All.FirstOrDefault(command => command.Id == id);
}
