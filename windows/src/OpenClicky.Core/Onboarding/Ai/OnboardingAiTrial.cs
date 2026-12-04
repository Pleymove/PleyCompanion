// Étape 5 de l’accueil : l’essai réel de l’assistant, une fois un fournisseur connecté et vérifié.
//
// Règles (message de Pierre du 4 décembre 2026) :
// - jamais d’essai tant qu’aucun fournisseur n’a répondu à un vrai test : on ne demande pas d’essayer ce qui ne peut
//   pas marcher ;
// - avec une reconnaissance vocale installée : Ctrl + Windows pour parler (essai proposé), et Double Ctrl pour écrire ;
//   sans voix de synthèse installée, Estelle est proposée, sinon la réponse reste écrite ;
// - sans reconnaissance vocale : Double Ctrl pour écrire (essai proposé), en expliquant que la voix demande un modèle ;
// - la réussite n’est déclarée qu’à la réception d’une vraie réponse de l’assistant, après le début de l’essai.
//   Aucune réussite simulée : ni un clic sur « J’ai essayé », ni une question sans réponse ne comptent.

using OpenClicky.Core.Answers;

namespace OpenClicky.Core.Onboarding.Ai;

/// <summary>Comment la personne essaie l’assistant.</summary>
public enum OnboardingAiTrialMode
{
    /// <summary>Aucun fournisseur vérifié : pas d’essai, seulement les démonstrations.</summary>
    Unavailable,
    /// <summary>Ctrl + Windows (voix) proposé, Double Ctrl (écrit) présenté aussi.</summary>
    Voice,
    /// <summary>Double Ctrl (écrit) seulement : aucune reconnaissance vocale installée.</summary>
    Written,
}

/// <summary>Ce que le PC sait faire pour l’essai.</summary>
/// <param name="CanListen">Un modèle de reconnaissance vocale est installé.</param>
/// <param name="CanSpeak">Une voix de synthèse locale (Estelle ou une autre) est installée.</param>
public sealed record OnboardingAiSpeech(bool CanListen, bool CanSpeak);

/// <summary>Le plan de l’essai : son mode, les touches, la question suggérée et ce qu’il faut dire à côté.</summary>
/// <param name="SuggestedQuestion">Une question qui marche avec ce fournisseur (avec l’écran s’il le voit).</param>
/// <param name="OffersEstelle">Proposer, facultativement, d’installer la voix Estelle.</param>
/// <param name="Notes">Les phrases d’explication à afficher (voix absente, vision absente…).</param>
public sealed record OnboardingAiTrialPlan(
    OnboardingAiTrialMode Mode,
    string TalkKeys,
    string WriteKeys,
    string SuggestedQuestion,
    bool OffersEstelle,
    IReadOnlyList<string> Notes);

public static class OnboardingAiTrialPlanner
{
    public const string WriteKeys = "Ctrl deux fois";

    public const string ScreenQuestion = "Que vois-tu sur mon écran ?";
    public const string TextQuestion = "Donne-moi trois idées pour bien commencer ma journée.";

    /// <summary>
    /// Le plan de l’essai. <paramref name="verified"/> est le dernier test réel valable du fournisseur qui répond
    /// (même clé, même modèle), null s’il n’y en a pas ou s’il a échoué.
    /// </summary>
    public static OnboardingAiTrialPlan Plan(ProviderCheck? verified, OnboardingAiSpeech speech, string talkKeys, string writeKeys = WriteKeys)
    {
        var notes = new List<string>();
        if (verified is not { Works: true })
        {
            notes.Add("Connectez un fournisseur et réussissez son test pour essayer l’assistant. Les démonstrations restent disponibles.");
            return new(OnboardingAiTrialMode.Unavailable, talkKeys, writeKeys, TextQuestion, false, notes);
        }
        var seesScreen = verified.Vision == true;
        var question = seesScreen ? ScreenQuestion : TextQuestion;
        if (verified.Vision == false)
            notes.Add("Votre modèle ne voit pas les images : l’assistant répondra sans regarder l’écran. Choisissez un modèle qui voit les images pour la compréhension de l’écran et le curseur.");
        if (!speech.CanListen)
        {
            notes.Add($"Pour parler à l’assistant avec {talkKeys}, installez un modèle de reconnaissance vocale (étape « Parlez au lieu de taper » ou Paramètres › Modèles vocaux). En attendant, écrivez-lui.");
            return new(OnboardingAiTrialMode.Written, talkKeys, writeKeys, question, false, notes);
        }
        if (!speech.CanSpeak)
            notes.Add("Aucune voix n’est installée pour lire les réponses : elles s’afficheront par écrit. Vous pouvez installer Estelle, la voix française recommandée, si vous le souhaitez.");
        return new(OnboardingAiTrialMode.Voice, talkKeys, writeKeys, question, !speech.CanSpeak, notes);
    }
}

/// <summary>Où en est l’essai.</summary>
public enum OnboardingAiTrialPhase
{
    /// <summary>L’essai n’a pas commencé (pas de fournisseur vérifié, ou étape pas encore affichée).</summary>
    Idle,
    /// <summary>L’essai attend une question.</summary>
    Waiting,
    /// <summary>Une question est partie : l’assistant réfléchit.</summary>
    Asked,
    /// <summary>Une vraie réponse est arrivée.</summary>
    Succeeded,
    /// <summary>La question est restée sans réponse (échec, annulation) : on peut réessayer.</summary>
    NoAnswer,
}

/// <summary>Une réponse que l’assistant a vraiment donnée (CompanionManager.AssistantAnswered).</summary>
/// <param name="Typed">La question a été écrite (Double Ctrl) plutôt que dite.</param>
public sealed record OnboardingAiAnswer(bool Typed, string Question, string Answer, DateTimeOffset At);

/// <summary>
/// Suit l’essai à partir des événements réels de l’assistant. Logique pure, sans minuterie ni interface : la vue lui
/// passe les événements et affiche <see cref="Phase"/>.
/// </summary>
public sealed class OnboardingAiTrialWatcher
{
    /// <summary>En dessous, une « réponse » n’en est pas une (un signe, un mot vide).</summary>
    public const int MinimumAnswerCharacters = 2;

    private DateTimeOffset? startedAt;

    public OnboardingAiTrialPhase Phase { get; private set; } = OnboardingAiTrialPhase.Idle;

    /// <summary>La réponse qui a validé l’essai.</summary>
    public OnboardingAiAnswer? Success { get; private set; }

    /// <summary>La phase a changé.</summary>
    public event Action? Changed;

    /// <summary>
    /// L’essai commence : seules les réponses arrivées à partir de maintenant comptent. Une réussite déjà obtenue
    /// reste acquise (revenir sur l’étape ne la fait pas perdre).
    /// </summary>
    public void Start(DateTimeOffset now)
    {
        if (Phase == OnboardingAiTrialPhase.Succeeded) return;
        startedAt = now;
        Set(OnboardingAiTrialPhase.Waiting);
    }

    /// <summary>L’étape est quittée : plus rien n’est compté jusqu’au prochain Start.</summary>
    public void Stop()
    {
        startedAt = null;
        if (Phase != OnboardingAiTrialPhase.Succeeded) Set(OnboardingAiTrialPhase.Idle);
    }

    /// <summary>L’assistant commence à traiter une question (état « réfléchit »).</summary>
    public void QuestionStarted()
    {
        if (startedAt is null || Phase == OnboardingAiTrialPhase.Succeeded) return;
        Set(OnboardingAiTrialPhase.Asked);
    }

    /// <summary>L’assistant est revenu au repos. Sans réponse reçue entre-temps, la question n’a rien donné.</summary>
    public void AssistantIdle()
    {
        if (Phase == OnboardingAiTrialPhase.Asked) Set(OnboardingAiTrialPhase.NoAnswer);
    }

    /// <summary>Une réponse réelle de l’assistant. Retourne vrai si elle valide l’essai.</summary>
    public bool Answered(OnboardingAiAnswer answer)
    {
        if (startedAt is not { } since || Phase == OnboardingAiTrialPhase.Succeeded) return false;
        if (answer.At < since) return false;
        if (answer.Question.Trim().Length == 0 || answer.Answer.Trim().Length < MinimumAnswerCharacters) return false;
        Success = answer;
        Set(OnboardingAiTrialPhase.Succeeded);
        return true;
    }

    private void Set(OnboardingAiTrialPhase phase)
    {
        if (Phase == phase) return;
        Phase = phase;
        Changed?.Invoke();
    }

    /// <summary>La phrase d’état sous l’essai.</summary>
    public static string Sentence(OnboardingAiTrialPhase phase, OnboardingAiTrialMode mode, OnboardingAiAnswer? success) => phase switch
    {
        OnboardingAiTrialPhase.Waiting => mode == OnboardingAiTrialMode.Voice
            ? "À vous : maintenez les touches, posez votre question, puis relâchez. Vous pouvez aussi l’écrire : appuyez deux fois sur Ctrl."
            : "À vous : appuyez deux fois sur Ctrl, écrivez votre question, puis appuyez sur Entrée.",
        OnboardingAiTrialPhase.Asked => "Question reçue : l’assistant prépare sa réponse…",
        OnboardingAiTrialPhase.NoAnswer => "Aucune réponse n’est arrivée cette fois. Vérifiez votre connexion, puis réessayez.",
        OnboardingAiTrialPhase.Succeeded => success?.Typed == true
            ? "Bravo ! Votre assistant vous a répondu. Vous pourrez lui écrire depuis n’importe quelle application."
            : "Bravo ! Votre assistant vous a répondu. Vous pourrez lui parler depuis n’importe quelle application.",
        _ => "",
    };
}
