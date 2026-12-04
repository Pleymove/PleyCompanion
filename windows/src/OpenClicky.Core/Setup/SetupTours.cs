// Les visites guidées contextuelles (Mission G) : quand une fonction facultative est configurée après l’accueil, sa carte
// « Découvrir » lance la visite de cette fonction, et d’elle seule. Chaque mission qui possède une visite l’inscrit ici
// (la visite IA, la visite Obsidian, l’essai de dictée…) ; tant qu’aucune n’est inscrite pour une fonction, l’application
// garde une visite de repli simple (ouvrir l’endroit où la fonction se découvre), fournie par AppComposition.
//
// Une visite inscrite remplace le repli. Inscrire une deuxième visite pour la même fonction remplace la première.

namespace OpenClicky.Core.Setup;

public sealed class SetupTourRegistry
{
    private readonly object gate = new();
    private readonly Dictionary<SetupFeature, Action> tours = [];
    private readonly Dictionary<SetupFeature, Action> fallbacks = [];

    /// <summary>Le registre de l’application.</summary>
    public static SetupTourRegistry Shared { get; } = new();

    /// <summary>La visite d’une fonction, inscrite par la mission qui la possède. Dispose pour la retirer.</summary>
    public IDisposable Register(SetupFeature feature, Action start)
    {
        lock (gate) tours[feature] = start;
        return new Registration(() =>
        {
            lock (gate)
            {
                if (tours.TryGetValue(feature, out var current) && current == start) tours.Remove(feature);
            }
        });
    }

    /// <summary>Le repli quand aucune visite n’est inscrite.</summary>
    public void SetFallback(SetupFeature feature, Action start)
    {
        lock (gate) fallbacks[feature] = start;
    }

    public bool Has(SetupFeature feature)
    {
        lock (gate) return tours.ContainsKey(feature) || fallbacks.ContainsKey(feature);
    }

    /// <summary>La visite inscrite, sinon le repli, sinon rien.</summary>
    public bool Start(SetupFeature feature)
    {
        Action? start;
        lock (gate) start = tours.GetValueOrDefault(feature) ?? fallbacks.GetValueOrDefault(feature);
        if (start is null) return false;
        start();
        return true;
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        private Action? disposeAction = dispose;

        public void Dispose() => Interlocked.Exchange(ref disposeAction, null)?.Invoke();
    }
}

/// <summary>Les actions des cartes, à partir de délégués (l’application) et du registre des visites.</summary>
public sealed class DelegateSetupActions(Action<SetupFeature> configure, SetupTourRegistry? tours = null) : ISetupActions
{
    private readonly SetupTourRegistry tours = tours ?? SetupTourRegistry.Shared;

    public void Configure(SetupFeature feature) => configure(feature);

    public bool HasTour(SetupFeature feature) => tours.Has(feature);

    public void StartTour(SetupFeature feature)
    {
        if (!tours.Start(feature)) configure(feature);
    }
}
