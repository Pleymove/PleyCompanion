// « Personnaliser votre expérience » (Mission G, 4 décembre 2026) : des cartes discrètes, dans Paramètres › Général et
// depuis l’encoche, pour ce qui n’est pas encore configuré (fournisseur IA, modèle vocal, Obsidian, Pley Sync). Chaque
// carte dit le bénéfice, offre un bouton d’action et une croix qui la masque durablement. Aucune fenêtre surgissante,
// aucune configuration obligatoire.
//
// Règles :
// - Une carte de configuration s’affiche tant que la capacité manque et que la personne ne l’a pas masquée.
// - Une carte masquée ne revient pas au démarrage suivant : l’état est gardé dans les préférences (« pley.suggestions »).
//   « Réafficher les suggestions » efface seulement les masquages.
// - Quand une capacité qui manquait est configurée plus tard (après l’accueil), sa carte devient une seule proposition :
//   la visite guidée de cette fonction, et elle seule. Lancée ou masquée, cette proposition ne revient plus.
// - Pendant l’accueil (installation neuve, accueil pas encore terminé) rien n’est noté : l’accueil présente déjà tout.
//   Une capacité configurée dans l’accueil, ou déjà là lors d’une mise à jour, ne propose donc jamais de visite.
//
// Le modèle est pur (SetupSuggestionRules) pour être testé ; SetupSuggestionCenter le relie aux préférences, aux
// capacités lues sur le PC et aux actions de l’application.

using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Setup;

public enum SetupSuggestionKind
{
    /// <summary>La capacité manque : configurer.</summary>
    Configure,
    /// <summary>La capacité vient d’être configurée : découvrir sa visite guidée.</summary>
    Discover,
}

/// <summary>Une carte telle que les paramètres et l’encoche la dessinent.</summary>
/// <param name="Glyph">Pictogramme Segoe Fluent Icons.</param>
public sealed record SetupSuggestion(SetupFeature Feature, SetupSuggestionKind Kind, string Title, string Benefit, string ActionLabel, string Glyph)
{
    /// <summary>Le nom lu par le Narrateur sur la croix.</summary>
    public string DismissName => $"Masquer la suggestion « {Title} »";
}

/// <summary>L’état enregistré. Les noms des champs JSON sont figés.</summary>
public sealed record SetupSuggestionState
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("version")] public int Version { get; init; } = CurrentVersion;
    /// <summary>Les cartes de configuration masquées par la croix.</summary>
    [JsonPropertyName("dismissed")] public string[] Dismissed { get; init; } = [];
    /// <summary>Les capacités vues manquantes après l’accueil : seules elles peuvent proposer leur visite une fois configurées.</summary>
    [JsonPropertyName("seenMissing")] public string[] SeenMissing { get; init; } = [];
    /// <summary>Les visites proposées puis lancées ou masquées : jamais reproposées.</summary>
    [JsonPropertyName("toursDone")] public string[] ToursDone { get; init; } = [];

    public static SetupSuggestionState Empty { get; } = new();

    public bool IsDismissed(SetupFeature feature) => Dismissed.Contains(SetupFeatures.RawValue(feature));
    public bool WasSeenMissing(SetupFeature feature) => SeenMissing.Contains(SetupFeatures.RawValue(feature));
    public bool IsTourDone(SetupFeature feature) => ToursDone.Contains(SetupFeatures.RawValue(feature));

    /// <summary>Des cartes de configuration masquées (le bouton « Réafficher » sert alors à quelque chose).</summary>
    [JsonIgnore]
    public int DismissedCount => Dismissed.Select(SetupFeatures.FromRaw).OfType<SetupFeature>().Distinct().Count();
}

/// <summary>Les règles, sans état ni effet de bord.</summary>
public static class SetupSuggestionRules
{
    /// <summary>
    /// Note les capacités qui manquent maintenant, sauf pendant l’accueil. Renvoie le même objet quand rien ne change, pour
    /// ne pas réécrire les préférences à chaque lecture.
    /// </summary>
    public static SetupSuggestionState Observe(SetupSuggestionState state, SetupCapabilities capabilities, bool onboardingInProgress)
    {
        if (onboardingInProgress) return state;
        var missing = capabilities.Missing.Select(SetupFeatures.RawValue).Where(raw => !state.SeenMissing.Contains(raw)).ToArray();
        return missing.Length == 0 ? state : state with { SeenMissing = [.. state.SeenMissing, .. missing] };
    }

    /// <summary>
    /// L’accueil va-t-il s’ouvrir ou se rouvrir tout seul ? La même décision que le démarrage
    /// (<see cref="Onboarding.OnboardingLaunchPolicy.Decide"/>) : sur une installation neuve, l’accueil compte comme en
    /// cours avant même d’avoir enregistré son état (il s’ouvre deux secondes après le lancement). Une visite relancée par
    /// la personne, un accueil terminé ou masqué, ou une exécution automatisée ne comptent pas.
    /// </summary>
    public static bool OnboardingInProgress(bool startedWithNewProfile, Onboarding.OnboardingState? state, bool isAutomatedRun) =>
        Onboarding.OnboardingLaunchPolicy.Decide(startedWithNewProfile, state, isAutomatedRun) != Onboarding.OnboardingLaunch.None;

    /// <summary>Les cartes à montrer, dans l’ordre de <see cref="SetupFeature"/>.</summary>
    /// <param name="hasTour">Une visite guidée existe-t-elle pour cette fonction ? Sans visite, pas de carte « Découvrir ».</param>
    public static IReadOnlyList<SetupSuggestion> Cards(SetupSuggestionState state, SetupCapabilities capabilities, Func<SetupFeature, bool> hasTour)
    {
        var cards = new List<SetupSuggestion>();
        foreach (var feature in SetupFeatures.All)
        {
            if (!capabilities.Has(feature))
            {
                if (!state.IsDismissed(feature)) cards.Add(SetupSuggestionTexts.Configure(feature));
            }
            else if (state.WasSeenMissing(feature) && !state.IsTourDone(feature) && hasTour(feature))
            {
                cards.Add(SetupSuggestionTexts.Discover(feature));
            }
        }
        return cards;
    }

    /// <summary>La croix d’une carte : une carte de configuration est masquée, une visite n’est plus proposée.</summary>
    public static SetupSuggestionState Dismiss(SetupSuggestionState state, SetupSuggestion card) =>
        card.Kind == SetupSuggestionKind.Configure ? AddDismissed(state, card.Feature) : MarkTourDone(state, card.Feature);

    /// <summary>La visite proposée a été lancée : elle ne sera plus proposée.</summary>
    public static SetupSuggestionState MarkTourDone(SetupSuggestionState state, SetupFeature feature)
    {
        var raw = SetupFeatures.RawValue(feature);
        return state.ToursDone.Contains(raw) ? state : state with { ToursDone = [.. state.ToursDone, raw] };
    }

    /// <summary>« Réafficher les suggestions » : les cartes de configuration masquées reviennent ; les visites restent faites.</summary>
    public static SetupSuggestionState ShowDismissedAgain(SetupSuggestionState state) =>
        state.Dismissed.Length == 0 ? state : state with { Dismissed = [] };

    private static SetupSuggestionState AddDismissed(SetupSuggestionState state, SetupFeature feature)
    {
        var raw = SetupFeatures.RawValue(feature);
        return state.Dismissed.Contains(raw) ? state : state with { Dismissed = [.. state.Dismissed, raw] };
    }
}

/// <summary>Les textes des cartes, en français, vouvoiement de l’interface.</summary>
public static class SetupSuggestionTexts
{
    /// <summary>Le titre de la section dans Paramètres › Général.</summary>
    public const string SectionTitle = "Personnaliser votre expérience";

    public const string SectionIntro = "Quelques réglages facultatifs pour aller plus loin. Masquez ceux qui ne vous intéressent pas.";

    public const string AllSetTitle = "Tout est prêt";
    public const string AllSetDetail = "Aucune suggestion pour le moment. PleyCompanion vous en proposera si une fonction facultative reste à configurer.";

    public const string ShowAgainLabel = "Réafficher les suggestions";

    /// <summary>L’infobulle du bouton de l’encoche.</summary>
    public static string IslandToolTip(int count) => count switch
    {
        <= 0 => SectionTitle,
        1 => $"{SectionTitle} : 1 suggestion",
        _ => $"{SectionTitle} : {count} suggestions",
    };

    public static SetupSuggestion Configure(SetupFeature feature) => feature switch
    {
        SetupFeature.AiProvider => new(feature, SetupSuggestionKind.Configure, "Configurer un fournisseur IA",
            "Posez vos questions à voix haute ou par écrit, faites expliquer ce qui est à l’écran et reformulez vos textes. Abonnement ChatGPT, clé Claude, OpenRouter ou un autre fournisseur, au choix.",
            "Choisir un fournisseur", ""),
        SetupFeature.SpeechRecognition => new(feature, SetupSuggestionKind.Configure, "Télécharger un modèle vocal",
            "Dictez dans n’importe quelle application et parlez à l’assistant. Le modèle fonctionne sur votre PC : votre voix n’en sort pas.",
            "Choisir un modèle", ""),
        SetupFeature.Obsidian => new(feature, SetupSuggestionKind.Configure, "Connecter Obsidian",
            "Gardez vos notes, vos tâches et la mémoire de l’assistant dans des fichiers Markdown qui restent à vous, sur votre PC.",
            "Connecter un coffre", ""),
        _ => new(feature, SetupSuggestionKind.Configure, "Configurer Pley Sync",
            "Retrouvez vos notes, extraits et liens rapides sur vos autres PC, chiffrés avant de quitter celui-ci.",
            "Configurer la synchronisation", ""),
    };

    public static SetupSuggestion Discover(SetupFeature feature) => feature switch
    {
        SetupFeature.AiProvider => new(feature, SetupSuggestionKind.Discover, "Votre fournisseur IA est prêt",
            "Découvrez en une minute comment parler à l’assistant, lui écrire et lui montrer votre écran.",
            "Lancer la visite", ""),
        SetupFeature.SpeechRecognition => new(feature, SetupSuggestionKind.Discover, "Votre modèle vocal est prêt",
            "Faites un premier essai de dictée et découvrez les raccourcis pour parler au lieu de taper.",
            "Essayer la dictée", ""),
        SetupFeature.Obsidian => new(feature, SetupSuggestionKind.Discover, "Votre coffre Obsidian est relié",
            "Voyez où vont vos notes, vos tâches et vos souvenirs, et ce que l’assistant peut y lire.",
            "Lancer la visite", ""),
        _ => new(feature, SetupSuggestionKind.Discover, "Pley Sync est configuré",
            "Vérifiez ce qui est synchronisé et ajoutez votre autre PC.",
            "Voir la synchronisation", ""),
    };
}

/// <summary>Lecture et écriture de l’état dans les préférences.</summary>
public sealed class SetupSuggestionStore(Preferences preferences)
{
    public const string PreferenceKey = "pley.suggestions";

    public Preferences Preferences { get; } = preferences;

    /// <summary>L’état enregistré ; vide s’il n’y en a pas ou s’il est illisible.</summary>
    public SetupSuggestionState Load() => Preferences.GetJson<SetupSuggestionState>(PreferenceKey) ?? SetupSuggestionState.Empty;

    public void Save(SetupSuggestionState state) => Preferences.SetJson(PreferenceKey, state);
}

/// <summary>
/// Ce que les cartes font dans l’application : ouvrir la configuration d’une fonction (la page Fournisseurs IA, le
/// catalogue vocal, l’assistant Obsidian, Pley Sync), et lancer sa visite guidée.
/// </summary>
public interface ISetupActions
{
    void Configure(SetupFeature feature);

    /// <summary>Une visite guidée existe-t-elle pour cette fonction ?</summary>
    bool HasTour(SetupFeature feature);

    void StartTour(SetupFeature feature);
}

/// <summary>
/// Les suggestions de l’application : un seul objet, partagé par les paramètres et l’encoche, pour qu’une carte masquée
/// d’un côté le soit aussi de l’autre.
/// </summary>
public sealed class SetupSuggestionCenter
{
    private readonly SetupSuggestionStore store;
    private readonly ISetupCapabilitiesSource capabilities;
    private readonly ISetupActions actions;
    private readonly Func<bool> onboardingInProgress;
    private readonly object gate = new();

    public SetupSuggestionCenter(Preferences preferences, ISetupCapabilitiesSource capabilities, ISetupActions actions, Func<bool> onboardingInProgress)
    {
        store = new SetupSuggestionStore(preferences);
        this.capabilities = capabilities;
        this.actions = actions;
        this.onboardingInProgress = onboardingInProgress;
    }

    /// <summary>Celui de l’application, posé par AppComposition ; null dans les sondes et les tests qui ne le créent pas.</summary>
    public static SetupSuggestionCenter? Shared { get; set; }

    /// <summary>Une carte a été masquée, une visite lancée ou les suggestions réaffichées. Peut arriver sur n’importe quel fil.</summary>
    public event Action? Changed;

    /// <summary>Les capacités du moment, sans rien noter (les avis « fournisseur IA nécessaire » des pages).</summary>
    public SetupCapabilities ReadCapabilities() => LastCapabilities = capabilities.Read();

    /// <summary>
    /// Les capacités à la dernière lecture, sans rien relire (le menu de la zone de notification). Avant la première
    /// lecture, tout compte comme configuré : le menu garde alors ses phrases d’avant.
    /// </summary>
    public SetupCapabilities LastCapabilities { get; private set; } = SetupCapabilities.All;

    /// <summary>Les cartes du moment. Lit les capacités et note celles qui manquent (hors accueil).</summary>
    public IReadOnlyList<SetupSuggestion> Current()
    {
        var now = ReadCapabilities();
        SetupSuggestionState state;
        lock (gate)
        {
            var loaded = store.Load();
            state = SetupSuggestionRules.Observe(loaded, now, SafeOnboardingInProgress());
            if (!ReferenceEquals(state, loaded)) store.Save(state);
        }
        var cards = SetupSuggestionRules.Cards(state, now, actions.HasTour);
        LastCount = cards.Count;
        return cards;
    }

    /// <summary>
    /// Le nombre de cartes à la dernière lecture, sans rien relire : l’encoche s’ouvre sans toucher au disque. Mis à jour à
    /// chaque <see cref="Current"/> (les paramètres, <see cref="Refresh"/>).
    /// </summary>
    public int LastCount { get; private set; }

    /// <summary>Relit les cartes hors du fil de l’interface (au démarrage, quand une fonction change).</summary>
    public Task Refresh() => Task.Run(() =>
    {
        try
        {
            _ = Current();
        }
        catch (Exception error)
        {
            AppLog.Write($"setup: suggestions could not be read ({error.GetType().Name})");
        }
    });

    /// <summary>Le nombre de cartes masquées, pour le bouton « Réafficher les suggestions ».</summary>
    public int DismissedCount
    {
        get
        {
            lock (gate) return store.Load().DismissedCount;
        }
    }

    /// <summary>Le bouton d’une carte.</summary>
    public void Act(SetupSuggestion card)
    {
        AppLog.Write($"setup: {SetupFeatures.RawValue(card.Feature)} {(card.Kind == SetupSuggestionKind.Configure ? "configure" : "tour")} chosen");
        if (card.Kind == SetupSuggestionKind.Configure)
        {
            actions.Configure(card.Feature);
            return;
        }
        Update(state => SetupSuggestionRules.MarkTourDone(state, card.Feature));
        actions.StartTour(card.Feature);
    }

    /// <summary>La croix d’une carte.</summary>
    public void Dismiss(SetupSuggestion card)
    {
        AppLog.Write($"setup: {SetupFeatures.RawValue(card.Feature)} suggestion dismissed");
        Update(state => SetupSuggestionRules.Dismiss(state, card));
    }

    /// <summary>« Réafficher les suggestions ».</summary>
    public void ShowDismissedAgain()
    {
        AppLog.Write("setup: dismissed suggestions shown again");
        Update(SetupSuggestionRules.ShowDismissedAgain);
    }

    /// <summary>Une fonction vient d’être configurée ou retirée ailleurs (page Fournisseurs IA, catalogue vocal…) : les cartes se redessinent.</summary>
    public void NotifyCapabilitiesChanged()
    {
        _ = Refresh();
        Changed?.Invoke();
    }

    private void Update(Func<SetupSuggestionState, SetupSuggestionState> change)
    {
        lock (gate)
        {
            var loaded = store.Load();
            var next = change(loaded);
            if (ReferenceEquals(next, loaded)) return;
            store.Save(next);
        }
        _ = Refresh();
        Changed?.Invoke();
    }

    private bool SafeOnboardingInProgress()
    {
        try
        {
            return onboardingInProgress();
        }
        catch (Exception error)
        {
            // Dans le doute, rien n’est noté : au pire une visite n’est pas proposée.
            AppLog.Write($"setup: onboarding state could not be read ({error.GetType().Name})");
            return true;
        }
    }
}
