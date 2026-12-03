// Un passage dans l’accueil : les étapes choisies, l’étape affichée, et l’état enregistré à chaque pas, pour reprendre
// là où la personne s’est arrêtée si l’application se ferme. La fenêtre (OpenClicky.Windows/Onboarding) ne fait
// qu’afficher l’étape courante et appeler ces méthodes. Aucun réglage n’est changé ici.

namespace OpenClicky.Core.Onboarding;

public sealed class OnboardingSession
{
    private readonly OnboardingStore store;
    private readonly HashSet<OnboardingStep> done = [];
    private readonly HashSet<OnboardingStep> skipped = [];
    private IReadOnlyList<OnboardingModule> modules;
    private int automaticResumes;
    private bool voice;

    private OnboardingSession(OnboardingStore store, string origin, IReadOnlyList<OnboardingModule> modules, bool voice)
    {
        this.store = store;
        Origin = origin;
        this.modules = modules;
        this.voice = voice;
        Steps = OnboardingSteps.Plan(modules);
    }

    /// <summary>L’étape, les modules ou l’état ont changé.</summary>
    public event Action? Changed;

    /// <summary>« newProfile » ou « replay ».</summary>
    public string Origin { get; }

    public IReadOnlyList<OnboardingStep> Steps { get; private set; }

    public int Index { get; private set; }

    public OnboardingStep Current => Steps[Index];

    public IReadOnlyList<OnboardingModule> Modules => modules;

    public OnboardingStatus Status { get; private set; } = OnboardingStatus.InProgress;

    public bool IsFirst => Index == 0;

    public bool IsLast => Index == Steps.Count - 1;

    public bool IsOver => Status is OnboardingStatus.Completed or OnboardingStatus.Dismissed or OnboardingStatus.Paused;

    public bool WasDone(OnboardingStep step) => done.Contains(step);

    public bool WasSkipped(OnboardingStep step) => skipped.Contains(step);

    /// <summary>Lire les étapes à voix haute (Estelle, ou une voix française du PC, sinon texte seul).</summary>
    public bool Voice
    {
        get => voice;
        set
        {
            if (voice == value) return;
            voice = value;
            Save();
            Changed?.Invoke();
        }
    }

    /// <summary>« 3 sur 9 », pour l’en-tête.</summary>
    public string Progress => $"Étape {Index + 1} sur {Steps.Count}";

    /// <summary>Un accueil neuf (installation neuve) ou relancé par la personne : il part de la bienvenue, modules par défaut.</summary>
    public static OnboardingSession Start(OnboardingStore store, bool isReplay)
    {
        // Une visite relancée garde le choix « voix ou texte » de la précédente.
        var voice = store.Load()?.Voice ?? true;
        var session = new OnboardingSession(store, isReplay ? "replay" : "newProfile", OnboardingSteps.DefaultModules, voice);
        session.Save();
        return session;
    }

    /// <summary>Reprend un accueil interrompu à l’étape atteinte ; <paramref name="automatic"/> compte une réouverture automatique.</summary>
    public static OnboardingSession Resume(OnboardingStore store, OnboardingState state, bool automatic)
    {
        var session = new OnboardingSession(store, state.Origin == "replay" ? "replay" : "newProfile", state.ModuleValues, state.Voice)
        {
            automaticResumes = state.AutomaticResumes + (automatic ? 1 : 0),
        };
        foreach (var step in state.Done.Select(OnboardingSteps.StepFromRaw).OfType<OnboardingStep>()) session.done.Add(step);
        foreach (var step in state.Skipped.Select(OnboardingSteps.StepFromRaw).OfType<OnboardingStep>()) session.skipped.Add(step);
        var index = OnboardingSteps.StepFromRaw(state.Step) is { } saved ? IndexOf(session.Steps, saved) : 0;
        session.Index = Math.Max(0, index);
        session.Save();
        return session;
    }

    private static int IndexOf(IReadOnlyList<OnboardingStep> steps, OnboardingStep step)
    {
        for (var index = 0; index < steps.Count; index++) if (steps[index] == step) return index;
        // L’étape n’est plus dans le parcours : la suivante qui y est.
        for (var index = 0; index < steps.Count; index++) if (steps[index] > step) return index;
        return steps.Count - 1;
    }

    /// <summary>Sur la page de bienvenue : les modules cochés refont le parcours.</summary>
    public void ChooseModules(IEnumerable<OnboardingModule> chosen)
    {
        var current = Current;
        modules = chosen.Distinct().OrderBy(module => (int)module).ToArray();
        Steps = OnboardingSteps.Plan(modules);
        Index = IndexOf(Steps, current);
        Save();
        Changed?.Invoke();
    }

    /// <summary>« Continuer » : l’étape est faite, la suivante s’affiche ; sur la dernière, l’accueil est terminé.</summary>
    public void Next()
    {
        if (IsOver) return;
        done.Add(Current);
        skipped.Remove(Current);
        Advance();
    }

    /// <summary>« Passer cette étape ».</summary>
    public void Skip()
    {
        if (IsOver) return;
        if (!done.Contains(Current)) skipped.Add(Current);
        Advance();
    }

    public void Back()
    {
        if (IsOver || Index == 0) return;
        Index--;
        Save();
        Changed?.Invoke();
    }

    /// <summary>Va directement à une étape du parcours (le sommaire de la fenêtre).</summary>
    public void GoTo(OnboardingStep step)
    {
        if (IsOver || !Steps.Contains(step)) return;
        Index = IndexOf(Steps, step);
        Save();
        Changed?.Invoke();
    }

    /// <summary>« Plus tard » : l’accueil reprendra à cette étape au prochain lancement.</summary>
    public void Later() => End(OnboardingStatus.Paused);

    /// <summary>« Ignorer la visite » : plus d’ouverture automatique.</summary>
    public void Dismiss() => End(OnboardingStatus.Dismissed);

    private void Advance()
    {
        if (IsLast)
        {
            End(OnboardingStatus.Completed);
            return;
        }
        Index++;
        Save();
        Changed?.Invoke();
    }

    private void End(OnboardingStatus status)
    {
        if (IsOver) return;
        Status = status;
        Save();
        Changed?.Invoke();
    }

    private void Save() => store.Save(new OnboardingState
    {
        Status = OnboardingState.RawValue(Status),
        Origin = Origin,
        Step = OnboardingSteps.RawValue(Current),
        Modules = modules.Select(OnboardingSteps.RawValue).ToArray(),
        Done = done.OrderBy(step => (int)step).Select(OnboardingSteps.RawValue).ToArray(),
        Skipped = skipped.OrderBy(step => (int)step).Select(OnboardingSteps.RawValue).ToArray(),
        AutomaticResumes = automaticResumes,
        Voice = voice,
    });
}
