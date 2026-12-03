// L’accueil de PleyCompanion (0.14, Mission 6) : ses étapes et les modules que la personne choisit.
//
// L’accueil est court et modulable. La page de bienvenue et la page « Confidentialité et raccourcis » sont toujours
// là ; tout le reste vient de modules cochés sur la page de bienvenue, cochés par défaut pour l’essentiel et décochés
// pour le facultatif (Raycast, Pley Memory et Obsidian, Pley Sync). Chaque étape peut être passée.
//
// Les identifiants (RawValue) sont écrits dans les préférences : ne jamais les renommer.

namespace OpenClicky.Core.Onboarding;

/// <summary>Les étapes de l’accueil, dans l’ordre où elles se présentent.</summary>
public enum OnboardingStep
{
    Welcome,
    Provider,
    Hardware,
    VoiceModels,
    Microphone,
    Assistant,
    Cursor,
    Launcher,
    RaycastImport,
    Memory,
    Obsidian,
    Sync,
    Privacy,
}

/// <summary>Ce que la personne coche sur la page de bienvenue : chaque module apporte une ou plusieurs étapes.</summary>
public enum OnboardingModule
{
    Provider,
    Voice,
    Assistant,
    Cursor,
    Launcher,
    Raycast,
    Memory,
    Sync,
}

/// <summary>Un module tel que la page de bienvenue le présente.</summary>
public sealed record OnboardingModuleInfo(
    OnboardingModule Module,
    string Title,
    string Summary,
    bool IsOptional,
    IReadOnlyList<OnboardingStep> Steps);

public static class OnboardingSteps
{
    /// <summary>Les modules, dans l’ordre de la page de bienvenue.</summary>
    public static IReadOnlyList<OnboardingModuleInfo> Modules { get; } =
    [
        new(OnboardingModule.Provider, "Fournisseur IA", "Choisir qui répond à vos questions et tester la connexion.", false,
            [OnboardingStep.Provider]),
        new(OnboardingModule.Voice, "Voix et dictée", "Modèles vocaux adaptés à votre PC, puis test du microphone et de la dictée.", false,
            [OnboardingStep.Hardware, OnboardingStep.VoiceModels, OnboardingStep.Microphone]),
        new(OnboardingModule.Assistant, "Assistant vocal", "Parler à PleyCompanion et lui poser des questions sur votre écran.", false,
            [OnboardingStep.Assistant]),
        new(OnboardingModule.Cursor, "Curseur et annotations", "Le curseur animé qui vous montre où cliquer et annote l’écran.", false,
            [OnboardingStep.Cursor]),
        new(OnboardingModule.Launcher, "Launcher, liens rapides et extraits", "Alt + Espace pour tout lancer, chercher et coller.", false,
            [OnboardingStep.Launcher]),
        new(OnboardingModule.Raycast, "Import depuis Raycast", "Reprendre vos extraits et liens rapides de Raycast.", true,
            [OnboardingStep.RaycastImport]),
        new(OnboardingModule.Memory, "Pley Memory et Obsidian", "Une mémoire locale, et si vous le voulez un coffre Obsidian.", true,
            [OnboardingStep.Memory, OnboardingStep.Obsidian]),
        new(OnboardingModule.Sync, "Pley Sync", "Synchroniser vos données entre vos PC, chiffrées.", true,
            [OnboardingStep.Sync]),
    ];

    /// <summary>Les modules cochés quand la personne ne change rien : tout sauf le facultatif.</summary>
    public static IReadOnlyList<OnboardingModule> DefaultModules { get; } =
        Modules.Where(module => !module.IsOptional).Select(module => module.Module).ToArray();

    public static OnboardingModuleInfo Info(OnboardingModule module) => Modules.First(info => info.Module == module);

    /// <summary>
    /// Les étapes du parcours pour ces modules : bienvenue d’abord, confidentialité et raccourcis en dernier, et entre
    /// les deux les étapes des modules choisis, dans l’ordre de <see cref="OnboardingStep"/>, sans doublon.
    /// </summary>
    public static IReadOnlyList<OnboardingStep> Plan(IEnumerable<OnboardingModule> modules)
    {
        var chosen = modules.ToHashSet();
        var middle = Modules.Where(module => chosen.Contains(module.Module))
            .SelectMany(module => module.Steps)
            .Distinct()
            .OrderBy(step => (int)step);
        return [OnboardingStep.Welcome, .. middle, OnboardingStep.Privacy];
    }

    public static string RawValue(OnboardingStep step) => step switch
    {
        OnboardingStep.Welcome => "welcome",
        OnboardingStep.Provider => "provider",
        OnboardingStep.Hardware => "hardware",
        OnboardingStep.VoiceModels => "voiceModels",
        OnboardingStep.Microphone => "microphone",
        OnboardingStep.Assistant => "assistant",
        OnboardingStep.Cursor => "cursor",
        OnboardingStep.Launcher => "launcher",
        OnboardingStep.RaycastImport => "raycastImport",
        OnboardingStep.Memory => "memory",
        OnboardingStep.Obsidian => "obsidian",
        OnboardingStep.Sync => "sync",
        _ => "privacy",
    };

    public static OnboardingStep? StepFromRaw(string? raw) =>
        Enum.GetValues<OnboardingStep>().Cast<OnboardingStep?>().FirstOrDefault(step => RawValue(step!.Value) == raw);

    public static string RawValue(OnboardingModule module) => module switch
    {
        OnboardingModule.Provider => "provider",
        OnboardingModule.Voice => "voice",
        OnboardingModule.Assistant => "assistant",
        OnboardingModule.Cursor => "cursor",
        OnboardingModule.Launcher => "launcher",
        OnboardingModule.Raycast => "raycast",
        OnboardingModule.Memory => "memory",
        _ => "sync",
    };

    public static OnboardingModule? ModuleFromRaw(string? raw) =>
        Enum.GetValues<OnboardingModule>().Cast<OnboardingModule?>().FirstOrDefault(module => RawValue(module!.Value) == raw);
}
