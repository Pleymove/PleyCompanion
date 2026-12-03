// Où en est l’accueil, gardé dans les préférences (clé « pley.onboarding »), et quand il s’ouvre tout seul.
//
// Règles (Mission 6) :
// - Installation neuve (profil créé à ce lancement) : l’accueil s’ouvre tout seul, une fois.
// - Profil existant (mise à jour, profil restauré) sans état d’accueil : jamais d’ouverture automatique. Une mise à
//   jour normale ne relance donc jamais l’accueil.
// - Accueil interrompu (application fermée en cours de route, ou « Plus tard ») : il se rouvre à l’étape atteinte,
//   au plus MaxAutomaticResumes fois, puis attend la personne (Paramètres › Général › Relancer la visite guidée).
//   Seul l’accueil d’une installation neuve reprend ainsi : une visite relancée par la personne puis interrompue
//   ne se rouvre jamais seule (elle la relance quand elle veut), ni au lancement suivant ni après une mise à jour.
// - Accueil terminé ou ignoré : plus jamais d’ouverture automatique.
// - Exécution automatisée (GitHub Actions) : jamais, sauf PLEY_TEST_WELCOME_TOUR=1 (FirstRunTourController.IsAutomatedRun).
//
// Relancer la visite ne touche à aucun réglage : seul cet état est réécrit.

using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Onboarding;

public enum OnboardingStatus
{
    /// <summary>En cours : l’application a été fermée pendant l’accueil si elle redémarre dans cet état.</summary>
    InProgress,
    /// <summary>« Plus tard » : la personne reprendra au prochain lancement.</summary>
    Paused,
    Completed,
    /// <summary>« Ignorer la visite » : plus d’ouverture automatique.</summary>
    Dismissed,
}

/// <summary>L’état enregistré. Les noms des champs JSON sont figés.</summary>
public sealed record OnboardingState
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("version")] public int Version { get; init; } = CurrentVersion;
    [JsonPropertyName("status")] public string Status { get; init; } = "inProgress";
    /// <summary>« newProfile » (installation neuve) ou « replay » (relancée par la personne).</summary>
    [JsonPropertyName("origin")] public string Origin { get; init; } = "newProfile";
    [JsonPropertyName("step")] public string? Step { get; init; }
    [JsonPropertyName("modules")] public string[] Modules { get; init; } = [];
    [JsonPropertyName("done")] public string[] Done { get; init; } = [];
    [JsonPropertyName("skipped")] public string[] Skipped { get; init; } = [];
    [JsonPropertyName("automaticResumes")] public int AutomaticResumes { get; init; }
    [JsonPropertyName("voice")] public bool Voice { get; init; } = true;
    [JsonPropertyName("updatedAt")] public DateTimeOffset? UpdatedAt { get; init; }

    [JsonIgnore]
    public OnboardingStatus StatusValue => Status switch
    {
        "paused" => OnboardingStatus.Paused,
        "completed" => OnboardingStatus.Completed,
        "dismissed" => OnboardingStatus.Dismissed,
        _ => OnboardingStatus.InProgress,
    };

    public static string RawValue(OnboardingStatus status) => status switch
    {
        OnboardingStatus.Paused => "paused",
        OnboardingStatus.Completed => "completed",
        OnboardingStatus.Dismissed => "dismissed",
        _ => "inProgress",
    };

    /// <summary>Les modules enregistrés (valeurs inconnues ignorées), ou ceux par défaut si aucun n’est lisible.</summary>
    [JsonIgnore]
    public IReadOnlyList<OnboardingModule> ModuleValues
    {
        get
        {
            var modules = Modules.Select(OnboardingSteps.ModuleFromRaw).OfType<OnboardingModule>().Distinct().ToArray();
            return Modules.Length == 0 ? OnboardingSteps.DefaultModules : modules;
        }
    }

    [JsonIgnore]
    public bool IsUnfinished => StatusValue is OnboardingStatus.InProgress or OnboardingStatus.Paused;
}

/// <summary>Lecture et écriture de l’état dans les préférences.</summary>
public sealed class OnboardingStore(Preferences preferences)
{
    public const string PreferenceKey = "pley.onboarding";

    public Preferences Preferences { get; } = preferences;

    /// <summary>L’état enregistré ; null s’il n’y en a pas ou s’il est illisible (traité comme un profil existant).</summary>
    public OnboardingState? Load() => Preferences.GetJson<OnboardingState>(PreferenceKey);

    public void Save(OnboardingState state) => Preferences.SetJson(PreferenceKey, state with { UpdatedAt = DateTimeOffset.UtcNow });
}

public enum OnboardingLaunch
{
    None,
    /// <summary>Installation neuve : l’accueil commence.</summary>
    StartFresh,
    /// <summary>Accueil interrompu : il reprend à l’étape atteinte.</summary>
    Resume,
    /// <summary>« Relancer la visite guidée » : jamais décidé au lancement, seulement à la demande de la personne.</summary>
    Replay,
}

public static class OnboardingLaunchPolicy
{
    /// <summary>Nombre de lancements où un accueil interrompu se rouvre tout seul.</summary>
    public const int MaxAutomaticResumes = 2;

    /// <summary>Valeur du champ « origin » d’une visite relancée par la personne.</summary>
    public const string ReplayOrigin = "replay";

    /// <summary>Ce que fait le lancement : voir les règles en tête de fichier.</summary>
    public static OnboardingLaunch Decide(bool profileIsNew, OnboardingState? state, bool isAutomatedRun)
    {
        if (isAutomatedRun) return OnboardingLaunch.None;
        if (state is null) return profileIsNew ? OnboardingLaunch.StartFresh : OnboardingLaunch.None;
        if (!state.IsUnfinished || state.Origin == ReplayOrigin) return OnboardingLaunch.None;
        return state.AutomaticResumes < MaxAutomaticResumes ? OnboardingLaunch.Resume : OnboardingLaunch.None;
    }
}
