// The French titles of the settings' sections and groups (Mission 8, « paramètres entièrement en français »,
// 2 December 2026). The English names in SettingsLayout and SettingsCatalog stay as they are, because they are keys:
// rows find their group by them, the window picks a section's icon by them, and the tests name them. Only what is
// drawn changes: a page calls Display(title) where it shows a section's or a group's title. A title already in
// French, or one this table does not know, is shown as it is.

namespace OpenClicky.Core.Settings;

public static class SettingsSectionTitles
{
    private static readonly Dictionary<string, string> French = new(StringComparer.Ordinal)
    {
        // Groups of SettingsLayout
        ["Your writing"] = "Votre écriture",
        ["Microphone"] = "Microphone",
        ["More"] = "Plus de réglages",
        ["Look"] = "Apparence",
        ["When it appears"] = "Quand elle apparaît",
        ["Talking"] = "Parler à l’assistant",
        ["Hands-free"] = "Mains libres",
        ["Pointer"] = "Curseur",
        ["Your models"] = "Vos modèles",
        ["Tiles"] = "Tuiles",
        ["Tools"] = "Outils",
        ["Your keys"] = "Vos clés",
        ["Permissions"] = "Autorisations",
        ["What it keeps"] = "Ce qui est conservé",
        ["Sidebar"] = "Barre latérale",
        ["Where things live"] = "Emplacement des données",
        ["Window"] = "Fenêtre",
        ["Tours"] = "Visites guidées",
        ["Help"] = "Aide",
        // Sections given by the catalog's rows
        ["Language"] = "Langue",
        ["Voice"] = "Voix",
        ["Fast voice"] = "Voix rapide",
        ["Doing things"] = "Actions",
        ["On the island"] = "Dans l’encoche",
        ["Dictation"] = "Dictée",
        ["Clicky"] = "Assistant",
        ["Subscriptions"] = "Abonnements",
        ["Plan & usage"] = "Abonnement et usage",
        ["Backend"] = "Serveur",
        // Pages opened from a row (DictationSection.SidebarTitle)
        ["Your words"] = "Vos mots",
        ["How it writes"] = "Comment il écrit",
    };

    /// <summary>The title to draw for a section or group key: its French name, or the key itself.</summary>
    public static string Display(string? title) =>
        string.IsNullOrEmpty(title) ? title ?? "" : French.TryGetValue(title, out var shown) ? shown : title;

    /// <summary>Every key the table translates (for the tests).</summary>
    public static IReadOnlyCollection<string> Keys => French.Keys;
}
