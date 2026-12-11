// The Obsidian mini-tour of the welcome (step 6, « Donnez une mémoire à votre assistant », 0.14): a real setup
// assistant in nine pages that covers what Pierre asked for (4 December 2026): explain Obsidian, find it, offer its
// official installation, find the vaults, choose or create one, prepare PleyCompanion's folders and the task base,
// offer to move the notes, set what may be read, written and sent, offer to keep chosen exchanges, check that
// everything really works, then show notes, memory, knowledge, tasks, the island and the floating widget with real
// exercises. Every page can be left; nothing is installed, read or sent without the person's choice.
//
// Where the person stopped is kept in the preferences (« pley.obsidianTour »), apart from the welcome's own state.

using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PersonalSpace;

public enum ObsidianTourStep
{
    Principle,
    Obsidian,
    Vault,
    Prepare,
    Notes,
    Permissions,
    Exchanges,
    Verify,
    Discover,
}

public sealed record ObsidianTourPage(string Title, string Lead, string Spoken);

public sealed record ObsidianTourState
{
    [JsonPropertyName("step")] public string? Step { get; init; }
    [JsonPropertyName("done")] public string[] Done { get; init; } = [];
    [JsonPropertyName("completed")] public bool Completed { get; init; }
    [JsonPropertyName("updatedAt")] public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed class ObsidianTour
{
    public const string PreferenceKey = "pley.obsidianTour";

    private readonly Preferences preferences;
    private readonly HashSet<ObsidianTourStep> done = [];

    public ObsidianTour(Preferences preferences, bool restart = false)
    {
        this.preferences = preferences;
        var state = restart ? null : preferences.GetJson<ObsidianTourState>(PreferenceKey);
        if (state is not null)
        {
            foreach (var step in state.Done.Select(StepFromRaw).OfType<ObsidianTourStep>()) done.Add(step);
            if (!state.Completed && StepFromRaw(state.Step) is { } saved) Index = Steps.IndexOf(saved);
            Completed = state.Completed;
        }
    }

    public static IReadOnlyList<ObsidianTourStep> AllSteps { get; } = Enum.GetValues<ObsidianTourStep>();

    private static List<ObsidianTourStep> Steps { get; } = [.. Enum.GetValues<ObsidianTourStep>()];

    public int Index { get; private set; }

    public ObsidianTourStep Current => Steps[Index];

    public bool IsFirst => Index == 0;

    public bool IsLast => Index == Steps.Count - 1;

    public bool Completed { get; private set; }

    public string Progress => $"Obsidian · {Index + 1} sur {Steps.Count}";

    public bool WasDone(ObsidianTourStep step) => done.Contains(step);

    public event Action? Changed;

    /// <summary>The pages after « Votre coffre » need a vault: « Suivant » waits for one there.</summary>
    public static bool NeedsVault(ObsidianTourStep step) => step > ObsidianTourStep.Vault;

    public void MarkDone(ObsidianTourStep step)
    {
        if (done.Add(step)) Save();
    }

    public void Next()
    {
        done.Add(Current);
        if (IsLast)
        {
            Completed = true;
            Save();
            Changed?.Invoke();
            return;
        }
        Index++;
        Save();
        Changed?.Invoke();
    }

    public void Back()
    {
        if (Index == 0) return;
        Index--;
        Save();
        Changed?.Invoke();
    }

    public void GoTo(ObsidianTourStep step)
    {
        Index = Steps.IndexOf(step);
        Save();
        Changed?.Invoke();
    }

    private void Save() => preferences.SetJson(PreferenceKey, new ObsidianTourState
    {
        Step = RawValue(Current),
        Done = done.OrderBy(step => (int)step).Select(RawValue).ToArray(),
        Completed = Completed,
        UpdatedAt = DateTimeOffset.UtcNow,
    });

    public static string RawValue(ObsidianTourStep step) => step switch
    {
        ObsidianTourStep.Principle => "principle",
        ObsidianTourStep.Obsidian => "obsidian",
        ObsidianTourStep.Vault => "vault",
        ObsidianTourStep.Prepare => "prepare",
        ObsidianTourStep.Notes => "notes",
        ObsidianTourStep.Permissions => "permissions",
        ObsidianTourStep.Exchanges => "exchanges",
        ObsidianTourStep.Verify => "verify",
        _ => "discover",
    };

    public static ObsidianTourStep? StepFromRaw(string? raw) =>
        AllSteps.Cast<ObsidianTourStep?>().FirstOrDefault(step => RawValue(step!.Value) == raw);

    public static ObsidianTourPage Page(ObsidianTourStep step) => step switch
    {
        ObsidianTourStep.Principle => new(
            "Obsidian, votre second cerveau",
            "Obsidian est une application gratuite qui range vos notes dans un dossier de votre PC, appelé coffre. Chaque note est un simple fichier Markdown : vous gardez la main sur vos données, et vous pouvez les ouvrir avec n’importe quel éditeur, même sans PleyCompanion.",
            "Obsidian range vos notes dans un dossier de votre PC. Elles restent à vous."),
        ObsidianTourStep.Obsidian => new(
            "Obsidian sur ce PC",
            "PleyCompanion regarde si Obsidian est installé. L’application n’est pas obligatoire : PleyCompanion sait écrire et lire un coffre tout seul. Elle est utile pour parcourir, relier et éditer vos notes confortablement.",
            "Je regarde si Obsidian est installé."),
        ObsidianTourStep.Vault => new(
            "Votre coffre",
            "Choisissez un coffre trouvé sur ce PC, ou créez-en un nouveau : c’est un dossier ordinaire, dans vos Documents par défaut.",
            "Choisissez votre coffre, ou créez-en un."),
        ObsidianTourStep.Prepare => new(
            "Préparer votre espace",
            "PleyCompanion range tout ce qu’il écrit dans un dossier « PleyCompanion » du coffre : vos notes, votre mémoire et les échanges que vous choisissez de garder. Vos tâches vivent dans une base Obsidian, « Pley Tasks ». Rien d’autre n’est modifié dans votre coffre.",
            "Je prépare les dossiers de PleyCompanion dans votre coffre."),
        ObsidianTourStep.Notes => new(
            "Vos notes dans le coffre",
            "Vos notes Pley Notes peuvent rejoindre le coffre. Elles deviennent des fichiers Markdown, modifiables dans Obsidian comme dans PleyCompanion, et les notes flottantes continuent de fonctionner. Une sauvegarde est faite avant, et chaque note est vérifiée après.",
            "Vos notes peuvent rejoindre le coffre, avec une sauvegarde avant."),
        ObsidianTourStep.Permissions => new(
            "Ce que PleyCompanion peut faire",
            "Vous décidez de ce que PleyCompanion lit et écrit. Le coffre reste sur votre PC. Si vous autorisez l’assistant à utiliser vos notes, seuls de courts extraits utiles à une question sont envoyés au fournisseur IA que vous avez choisi. Une note marquée #prive n’est jamais lue.",
            "Vous décidez de ce que PleyCompanion peut lire et écrire."),
        ObsidianTourStep.Exchanges => new(
            "Garder vos échanges utiles",
            "Une réponse vous a servi ? Vous pourrez la conserver dans votre coffre, en un clic, depuis votre historique. Rien n’est conservé sans votre choix, échange par échange.",
            "Vous pourrez garder les échanges utiles dans votre coffre."),
        ObsidianTourStep.Verify => new(
            "Vérification",
            "PleyCompanion vérifie réellement que tout fonctionne : il écrit, relit et efface un petit fichier de test, contrôle vos notes, votre mémoire et votre base de tâches.",
            "Je vérifie que tout fonctionne."),
        _ => new(
            "Votre espace est prêt",
            "Essayez maintenant : créez une note, ajoutez un souvenir, cherchez dans vos connaissances, ajoutez une tâche. Tout se retrouve aussi dans l’encoche, le widget flottant et Alt + Espace.",
            "Votre espace est prêt. Essayez-le."),
    };
}
