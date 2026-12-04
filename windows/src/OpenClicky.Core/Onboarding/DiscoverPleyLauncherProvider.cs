// La commande de démonstration « Découvrir Pley » du launcher (Alt + Espace), pour le défi de l’étape 2 de l’accueil.
//
// Elle n’ouvre aucune application, ne lance aucun programme et ne touche pas au bureau : elle prévient l’accueil
// (OnboardingHub.NotifyDiscovered), qui note la réussite et joue sa célébration ; hors de l’accueil, l’application
// joue seulement la célébration. Elle reste disponible après l’accueil, comme démonstration dans l’aide.
//
// Elle n’apparaît qu’à une vraie recherche (deux lettres au moins, bonne correspondance), jamais quand rien n’est tapé.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Onboarding;

public sealed class DiscoverPleyLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "pley.discover";
    public const string ItemId = ProviderId + ":demo";
    public const string Title = "Découvrir Pley";
    public const string Subtitle = "Démonstration · Défi de l’accueil, rien ne s’ouvre";
    public const string Category = "Aide";
    private const string Glyph = "";

    /// <summary>Les mots qui trouvent aussi la commande.</summary>
    public static IReadOnlyList<string> Keywords { get; } = ["Découvrir", "Pley", "Démonstration", "Défi", "Aide", "Visite guidée", "Accueil"];

    /// <summary>Sous ce score, la commande reste cachée : ni lettres dans le désordre, ni une seule lettre.</summary>
    public const int MinimumScore = 60;

    private readonly Action discovered;

    /// <param name="discovered">Appelé quand la personne lance la commande ; par défaut <see cref="OnboardingHub.NotifyDiscovered"/>.</param>
    public DiscoverPleyLauncherProvider(Action? discovered = null) => this.discovered = discovered ?? OnboardingHub.NotifyDiscovered;

    public string Id => ProviderId;

    /// <summary>Après les notes (20), les liens rapides (30) et les extraits (40).</summary>
    public int Order => 45;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (query.Trimmed.Length < 2) yield break;
        var score = LauncherSearch.ScoreAny(Title, Keywords, query.Trimmed);
        if (score < MinimumScore) yield break;
        yield return Row(score);
    }

    public LauncherItem? Find(string id) => id == ItemId ? Row(50) : null;

    private LauncherItem Row(int score) => new(ItemId, Title, Subtitle, Glyph, Category, score,
        new LauncherAction("Lancer la démonstration", _ => discovered()))
    {
        Preview = new LauncherPreview("Une commande de démonstration : elle n’ouvre rien, elle vous félicite d’avoir trouvé le launcher.")
        {
            Title = Title,
        },
    };
}
