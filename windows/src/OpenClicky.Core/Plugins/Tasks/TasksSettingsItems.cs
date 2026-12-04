// The rows of Paramètres › Encoche for Pley Tasks: the island's Tasks module (« Tâches ») and the floating widget
// (« Widget des tâches »). SettingsCatalog adds them and SettingsLayout places the two groups; the rows themselves are
// drawn by Windows/Plugins/Tasks/TasksSettingsRows.cs. Every choice is also in the widget's « … » menu.

using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Plugins.Tasks;

public static class TasksSettingsItems
{
    /// <summary>The groups' titles, already in French (SettingsSectionTitles shows them as they are).</summary>
    public const string IslandGroup = "Tâches dans l’encoche";
    public const string WidgetGroup = "Widget des tâches";

    public const string BaseId = "tasks.base";
    public const string IslandViewId = "tasks.island.view";
    public const string IslandMaxVisibleId = "tasks.island.maxVisible";
    public const string IslandFieldsId = "tasks.island.fields";
    public const string IslandShowCountId = "tasks.island.showCount";
    public const string IslandDefaultId = "tasks.island.default";
    public const string IslandOpeningId = "tasks.island.opening";

    public const string WidgetEnabledId = "tasks.widget.enabled";
    public const string WidgetModeId = "tasks.widget.mode";
    public const string WidgetOpacityId = "tasks.widget.opacity";
    public const string WidgetAnchorId = "tasks.widget.anchor";
    public const string WidgetPassiveId = "tasks.widget.passive";
    public const string WidgetFullScreenId = "tasks.widget.hideInFullScreen";
    public const string WidgetViewId = "tasks.widget.view";
    public const string WidgetMaxTasksId = "tasks.widget.maxTasks";
    public const string WidgetFieldsId = "tasks.widget.fields";
    public const string WidgetHoverDelayId = "tasks.widget.hoverDelay";

    public static IReadOnlyList<string> IslandIds { get; } =
        [BaseId, IslandViewId, IslandMaxVisibleId, IslandFieldsId, IslandShowCountId, IslandOpeningId, IslandDefaultId];

    public static IReadOnlyList<string> WidgetIds { get; } =
        [WidgetEnabledId, WidgetModeId, WidgetOpacityId, WidgetAnchorId, WidgetPassiveId, WidgetFullScreenId,
         WidgetViewId, WidgetMaxTasksId, WidgetFieldsId, WidgetHoverDelayId];

    /// <summary>The opacities the floating window offers (the menu offers the same).</summary>
    public static IReadOnlyList<(double Opacity, string Title)> OpacityChoices { get; } =
        [(1.0, "100 %"), (0.9, "90 %"), (0.75, "75 %"), (0.6, "60 %"), (0.45, "45 %")];

    /// <summary>The closest offered opacity, so the picker always shows a choice.</summary>
    public static double NearestOpacity(double opacity) =>
        OpacityChoices.Select(choice => choice.Opacity).OrderBy(choice => Math.Abs(choice - opacity)).First();

    public static IReadOnlyList<SettingsItem> Items()
    {
        string[] tasks = ["tâches", "taches", "tasks", "todo", "à faire", "pley tasks", "obsidian", "base"];
        SettingsItem Item(string id, string title, string detail, string[] keywords) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = [.. keywords, .. tasks],
        };
        return
        [
            Item(BaseId, "Base Obsidian", "La base de tâches lue par l’encoche, le widget et le gestionnaire. Vos tâches restent des fichiers Markdown de votre coffre.",
                ["coffre", "vault", "bases", "connecter", "créer"]),
            Item(IslandViewId, "Vue affichée", "Les tâches que montre le module Tâches de l’encoche.", ["vue", "view", "aujourd’hui", "filtre"]),
            Item(IslandMaxVisibleId, "Tâches visibles", "Au-delà, une ligne « N autres tâches » ouvre le gestionnaire.", ["nombre", "maximum", "liste"]),
            Item(IslandFieldsId, "Informations affichées", "Ce qui s’affiche sous le titre de chaque tâche.",
                ["échéance", "priorité", "projet", "étiquettes", "tags", "date"]),
            Item(IslandShowCountId, "Nombre près de la poignée", "Le nombre de tâches restantes à côté de la poignée de l’encoche fermée.",
                ["compteur", "nombre", "poignée", "badge", "restantes"]),
            Item(IslandOpeningId, "Ouverture de l’encoche", "Au survol, l’encoche s’ouvre quand le pointeur reste posé sur la poignée ; au clic, seulement quand vous cliquez. Ce choix vaut pour toute l’encoche.",
                ["survol", "clic", "hover", "click", "ouvrir"]),
            Item(IslandDefaultId, "Ouvrir l’encoche sur les tâches", "L’encoche ouverte montre d’abord vos tâches plutôt que l’accueil.",
                ["défaut", "default", "accueil", "premier"]),
            Item(WidgetEnabledId, "Widget flottant", "Vos tâches toujours visibles sur le bureau, sans jamais prendre le clavier ni couvrir la barre des tâches.",
                ["widget", "flottant", "épingler", "bureau", "desktop", "permanent"]),
            Item(WidgetModeId, "Apparence", "Pastille compacte, tâches transparentes ou fenêtre flottante.",
                ["pastille", "compact", "transparent", "fenêtre", "mode"]),
            Item(WidgetOpacityId, "Opacité de la fenêtre", "En mode fenêtre flottante.", ["opacité", "transparence", "opacity"]),
            Item(WidgetAnchorId, "Position", "Un coin de l’écran, ou la place où vous l’avez glissé.",
                ["coin", "position", "ancrage", "écran", "déplacer"]),
            Item(WidgetPassiveId, "Mode passif", "Les clics traversent le widget vers la fenêtre derrière. La petite poignée le rend utilisable un moment.",
                ["passif", "clics", "traversant", "discret", "poignée"]),
            Item(WidgetFullScreenId, "Masquer en plein écran", "Le widget se cache pendant une vidéo, une présentation ou un jeu en plein écran.",
                ["plein écran", "concentration", "masquer", "jeu", "vidéo", "présentation"]),
            Item(WidgetViewId, "Vue du widget", "Les tâches que montre le widget.", ["vue", "view", "filtre"]),
            Item(WidgetMaxTasksId, "Tâches dans le widget", "Le nombre de tâches listées.", ["nombre", "maximum"]),
            Item(WidgetFieldsId, "Informations du widget", "Ce qui s’affiche sous le titre de chaque tâche.",
                ["échéance", "priorité", "projet", "étiquettes"]),
            Item(WidgetHoverDelayId, "Délai d’ouverture au survol", "Le temps que le pointeur reste sur la pastille avant que la liste s’ouvre. Un simple passage n’ouvre rien.",
                ["survol", "délai", "hover", "pastille"]),
        ];
    }
}
