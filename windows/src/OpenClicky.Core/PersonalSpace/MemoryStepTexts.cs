// Step 6 of the welcome, « Donnez une mémoire à votre assistant » (4 December 2026): why Obsidian is worth it, said
// honestly. The assistant does not learn or retrain itself: it gets more context (memories the person chose, excerpts
// of their notes) with each question. The vault stays on the PC; excerpts go to the chosen AI provider only if allowed.

namespace OpenClicky.Core.PersonalSpace;

public static class MemoryStepTexts
{
    public const string Title = "Donnez une mémoire à votre assistant";

    public const string Lead =
        "Obsidian est un second cerveau numérique : un coffre de notes Markdown, sur votre PC, que PleyCompanion sait lire et écrire. " +
        "Il devient le lieu où vivent vos notes, vos tâches, vos souvenirs et vos connaissances.";

    public const string Spoken = "Avec Obsidian, votre assistant peut s’appuyer sur vos notes et vos souvenirs.";

    public static IReadOnlyList<(string Glyph, string Title, string Text)> Benefits { get; } =
    [
        ("", "Tout au même endroit", "Centralisez vos connaissances personnelles, vos projets et vos idées."),
        ("", "De simples fichiers", "Vos notes sont des fichiers Markdown : lisibles sans PleyCompanion, avec n’importe quel éditeur, pour toujours."),
        ("", "Plus de contexte", "L’assistant tient compte de vos notes et des souvenirs que vous choisissez : préférences, informations importantes."),
        ("", "Vos échanges utiles", "Gardez l’historique des échanges que vous voulez conserver, et retrouvez-les plus tard."),
        ("", "Tâches et projets", "Pley Tasks range vos tâches dans une base Obsidian, avec l’encoche et le widget flottant."),
        ("", "Vos données, votre contrôle", "Le coffre est un dossier de votre PC. Vous choisissez ce que l’assistant lit, écrit et utilise."),
    ];

    public const string Honesty =
        "Les réponses deviennent plus pertinentes parce que l’assistant reçoit, avec votre question, les souvenirs et les extraits de notes utiles. " +
        "Le modèle d’IA lui-même ne se réentraîne pas : il ne garde rien de vos données.";

    public const string Privacy =
        "Le coffre reste sur votre PC. Si vous autorisez l’assistant à utiliser vos notes, seuls de courts extraits pertinents sont envoyés au fournisseur IA que vous avez configuré. " +
        "Les notes marquées #prive ne sont jamais lues.";

    public const string WithoutAi =
        "Sans fournisseur IA, le coffre sert déjà à vos notes et à vos tâches. L’assistant en profitera dès que vous en connecterez un.";

    public const string Optional = "Cette étape est facultative : vos notes fonctionnent déjà sur ce PC, sans Obsidian.";

    public const string SetupButton = "Configurer mon espace Obsidian";

    public const string AlreadySet = "Votre espace Obsidian est configuré.";
}
