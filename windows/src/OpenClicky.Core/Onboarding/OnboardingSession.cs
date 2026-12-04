// Un passage dans l’accueil : la visite choisie, l’étape affichée, et l’état enregistré à chaque pas, pour reprendre là
// où la personne s’est arrêtée si l’application se ferme. La fenêtre (OpenClicky.Windows/Onboarding) ne fait
// qu’afficher l’étape courante et appeler ces méthodes. Aucun réglage n’est changé ici.
//
// Trois façons de quitter une étape : « Suivant » (Next, l’étape est vue), « Passer » (Skip, seulement une étape
// facultative) et « Précédent » (Back). À part, une étape peut être réussie (Achieve) : son exercice a vraiment
// fonctionné (le défi du launcher, une dictée, une note créée, une vraie réponse de l’IA). Le récapitulatif s’en sert.

namespace OpenClicky.Core.Onboarding;

public sealed class OnboardingSession
{
    private readonly OnboardingStore store;
    private readonly HashSet<OnboardingStep> done = [];
    private readonly HashSet<OnboardingStep> skipped = [];
    private readonly HashSet<OnboardingStep> achieved = [];
    private int automaticResumes;
    private bool voice;
    private string? demoNote;

    private OnboardingSession(OnboardingStore store, string origin, OnboardingTour tour, bool voice)
    {
        this.store = store;
        Origin = origin;
        Tour = tour;
        this.voice = voice;
        Steps = OnboardingSteps.Plan(tour);
    }

    /// <summary>L’étape, une réussite ou l’état ont changé.</summary>
    public event Action? Changed;

    /// <summary>Une étape vient d’être réussie pour la première fois de ce passage.</summary>
    public event Action<OnboardingStep>? Achieved;

    /// <summary>« newProfile » ou « replay ».</summary>
    public string Origin { get; }

    public OnboardingTour Tour { get; }

    public IReadOnlyList<OnboardingStep> Steps { get; }

    public int Index { get; private set; }

    public OnboardingStep Current => Steps[Index];

    public OnboardingStatus Status { get; private set; } = OnboardingStatus.InProgress;

    public bool IsFirst => Index == 0;

    public bool IsLast => Index == Steps.Count - 1;

    public bool IsOver => Status is OnboardingStatus.Completed or OnboardingStatus.Dismissed or OnboardingStatus.Paused;

    /// <summary>« Passer » n’existe que sur une étape facultative qui n’est pas la dernière.</summary>
    public bool CanSkip => OnboardingSteps.IsOptional(Current) && !IsLast;

    public bool WasDone(OnboardingStep step) => done.Contains(step);

    public bool WasSkipped(OnboardingStep step) => skipped.Contains(step);

    public bool WasAchieved(OnboardingStep step) => achieved.Contains(step);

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

    /// <summary>
    /// La note de démonstration de l’étape 4, tant que la personne n’a pas choisi de la garder ou de la supprimer
    /// (null ensuite). Gardée dans l’état pour la proposer encore à la fin, même après une reprise.
    /// </summary>
    public string? DemoNoteId
    {
        get => demoNote;
        set
        {
            if (demoNote == value) return;
            demoNote = value;
            Save();
        }
    }

    /// <summary>« Étape 3 sur 7 », pour l’en-tête et les lecteurs d’écran.</summary>
    public string Progress => $"Étape {Index + 1} sur {Steps.Count}";

    /// <summary>Un accueil neuf (installation neuve) ou relancé par la personne : il part de la première étape de la visite.</summary>
    public static OnboardingSession Start(OnboardingStore store, bool isReplay, OnboardingTour tour = OnboardingTour.General)
    {
        var previous = store.Load();
        // Une visite relancée garde le choix « voix ou texte » de la précédente.
        var session = new OnboardingSession(store, isReplay ? OnboardingLaunchPolicy.ReplayOrigin : "newProfile", tour, previous?.Voice ?? true);
        // Les réussites d’un passage précédent restent acquises : relancer la visite ne les efface pas.
        if (previous is not null)
        {
            Fill(session.achieved, previous.Achieved);
            session.demoNote = previous.DemoNote;
        }
        session.Save();
        return session;
    }

    /// <summary>Reprend un accueil interrompu à l’étape atteinte ; <paramref name="automatic"/> compte une réouverture automatique.</summary>
    public static OnboardingSession Resume(OnboardingStore store, OnboardingState state, bool automatic)
    {
        var origin = state.Origin == OnboardingLaunchPolicy.ReplayOrigin ? OnboardingLaunchPolicy.ReplayOrigin : "newProfile";
        var session = new OnboardingSession(store, origin, state.TourValue, state.Voice)
        {
            automaticResumes = state.AutomaticResumes + (automatic ? 1 : 0),
            demoNote = state.DemoNote,
        };
        Fill(session.done, state.Done);
        Fill(session.skipped, state.Skipped);
        Fill(session.achieved, state.Achieved);
        session.skipped.ExceptWith(session.done);
        var index = OnboardingSteps.StepFromRaw(state.Step) is { } saved ? IndexOf(session.Steps, saved) : 0;
        session.Index = Math.Max(0, index);
        session.Save();
        return session;
    }

    private static void Fill(HashSet<OnboardingStep> target, IEnumerable<string> raw)
    {
        foreach (var step in raw.Select(OnboardingSteps.StepFromRaw).OfType<OnboardingStep>()) target.Add(step);
    }

    private static int IndexOf(IReadOnlyList<OnboardingStep> steps, OnboardingStep step)
    {
        for (var index = 0; index < steps.Count; index++) if (steps[index] == step) return index;
        // L’étape n’est pas dans cette visite : la suivante qui y est.
        for (var index = 0; index < steps.Count; index++) if (steps[index] > step) return index;
        return steps.Count - 1;
    }

    /// <summary>« Suivant » (« Commencer » sur la bienvenue) : l’étape est vue ; sur la dernière, l’accueil est terminé.</summary>
    public void Next()
    {
        if (IsOver) return;
        done.Add(Current);
        skipped.Remove(Current);
        Advance();
    }

    /// <summary>« Passer » : seulement sur une étape facultative.</summary>
    public void Skip()
    {
        if (IsOver || !CanSkip) return;
        if (!done.Contains(Current)) skipped.Add(Current);
        Advance();
    }

    /// <summary>« Précédent ».</summary>
    public void Back()
    {
        if (IsOver || Index == 0) return;
        Index--;
        Save();
        Changed?.Invoke();
    }

    /// <summary>Va directement à une étape de la visite (l’indicateur de progression, « Revoir la présentation »).</summary>
    public void GoTo(OnboardingStep step)
    {
        if (IsOver || !Steps.Contains(step)) return;
        Index = IndexOf(Steps, step);
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// L’exercice de cette étape a vraiment réussi. Une étape peut réussir même quand elle n’est pas affichée (la commande
    /// « Découvrir Pley » lancée depuis Alt + Espace pendant que la personne lit une autre étape). Renvoie true la
    /// première fois seulement : la célébration ne se rejoue pas.
    /// </summary>
    public bool Achieve(OnboardingStep step)
    {
        if (Status is OnboardingStatus.Completed or OnboardingStatus.Dismissed) return false;
        if (!achieved.Add(step)) return false;
        Save();
        Achieved?.Invoke(step);
        Changed?.Invoke();
        return true;
    }

    /// <summary>« Plus tard », la croix ou Échap : l’accueil reprendra à cette étape.</summary>
    public void Later() => End(OnboardingStatus.Paused);

    /// <summary>« Ignorer la visite » : plus d’ouverture automatique.</summary>
    public void Dismiss() => End(OnboardingStatus.Dismissed);

    /// <summary>« Terminer la présentation » : l’accueil est fini, où qu’on soit.</summary>
    public void Finish()
    {
        if (IsOver) return;
        done.Add(Current);
        skipped.Remove(Current);
        End(OnboardingStatus.Completed);
    }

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
        Tour = OnboardingSteps.RawValue(Tour),
        Step = OnboardingSteps.RawValue(Current),
        Done = Ordered(done),
        Skipped = Ordered(skipped),
        Achieved = Ordered(achieved),
        DemoNote = demoNote,
        AutomaticResumes = automaticResumes,
        Voice = voice,
    });

    private static string[] Ordered(IEnumerable<OnboardingStep> steps) =>
        steps.OrderBy(step => (int)step).Select(OnboardingSteps.RawValue).ToArray();
}
