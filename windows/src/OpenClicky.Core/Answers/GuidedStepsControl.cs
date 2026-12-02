// The person stays in charge of a guide (0.14). Clicky shows a step, waits for the person to do it,
// and goes on when it can; it never clicks in their place unless they ask it to in their own words.
// Pure rules, unit-tested in GuidedStepsControlTests; CompanionManager.AskLane wires them:
//
// - GuidedStepClickPolicy: whether the ask lane's `click` tool is offered. Never on the guide's own
//   "what's next?", and during a guide only when the person's own question asks Clicky to act for them
//   (« clique pour moi », « fais-le pour moi », "click it for me").
// - GuidedStepStatus: the step indicator on the island, in French (« Étape 2 · à toi de jouer… »).
// - GuidedStepVoiceCommand: « c’est fait », « suivant », « répète », « arrête le guide »… said or typed
//   while a step waits, recognized on this PC (nothing is sent for them).

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Answers;

/// <summary>Words of a request, lowercased, without accents or punctuation, for the matching below.</summary>
internal static class GuidedStepText
{
    /// <summary>
    /// « Fais-le, s’il te plaît ! » → "fais le s il te plait": accents dropped, apostrophes, hyphens and
    /// punctuation turned into spaces, spaces collapsed.
    /// </summary>
    public static string Normalized(string text)
    {
        var decomposed = (text ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? character : ' ');
        }
        return string.Join(' ', builder.ToString().Normalize(NormalizationForm.FormC)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>When the ask lane may offer the model its `click` tool, with a guide under way or not.</summary>
public static class GuidedStepClickPolicy
{
    /// <summary>
    /// <paramref name="isGuidedStepContinuation"/>: the question is OpenClicky's own "what's next?" (or « répète »'s
    /// relance), never the person's words: no click. <paramref name="guideUnderWay"/>: a guide was waiting for a step
    /// or fetching one when the person asked: no click unless <paramref name="personAskedToClick"/>. Outside a guide
    /// the tool is offered as before (the quick actions decide that).
    /// </summary>
    public static bool OffersClickTool(bool isGuidedStepContinuation, bool guideUnderWay, bool personAskedToClick)
    {
        if (isGuidedStepContinuation) return false;
        return !guideUnderWay || personAskedToClick;
    }

    /// <summary>The French verbs of acting for someone, in the forms said or typed; the same list for asking and refusing.</summary>
    private const string FrenchActVerbs =
        "clique|cliques|cliquez|cliquer|clic|appuie|appuies|appuyez|appuyer|fais|faites|faire|ouvre|ouvres|ouvrez|ouvrir"
        + "|selectionne|selectionnes|selectionnez|selectionner|coche|coches|cochez|cocher";

    /// <summary>The English verbs of acting for someone, for asking and refusing alike.</summary>
    private const string EnglishActVerbs = "click|press|tap|do|open|select|hit|check";

    /// <summary>
    /// "Don't click", « ne clique pas », « clique pas pour moi », « ne sélectionne jamais à ma place », « ne pas cliquer »:
    /// never a request to act, whatever follows. Every verb that can ask is also one that can refuse, with or without « ne »
    /// (a « clique pas ici » next to a request also refuses: when in doubt, no click).
    /// </summary>
    private static readonly Regex Negation = new(
        @"\b(ne|n) (le |la |les |l |y |me |m )?(" + FrenchActVerbs + @")\b.{0,20}\b(pas|jamais|plus)\b"
        + @"|\b(" + FrenchActVerbs + @")\b( (le|la|les|l|y|ca|dessus|rien))? (pas|jamais|plus|rien)\b"
        + @"|\bne (pas|jamais|plus) (le |la |les |l |y )?(" + FrenchActVerbs + @")\b"
        + @"|\b(don t|dont|do not|never|please don t) (" + EnglishActVerbs + @")\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex[] ActForMe =
    [
        // « clique pour moi », « fais-le pour moi », « appuie dessus à ma place », « ouvre-le pour moi »
        new(@"\b(clique|cliques|cliquez|cliquer|clic|appuie|appuies|appuyez|appuyer|fais|faites|ouvre|ouvrez|ouvrir|selectionne|selectionnez|coche|cochez)\b.{0,30}\b(pour moi|a ma place)\b",
            RegexOptions.CultureInvariant),
        // « vas-y clique », « allez-y, appuie », « vas-y fais-le »
        new(@"\b(vas y|va y|allez y|go)\b (clique|cliques|cliquez|appuie|appuyez|fais le|faites le|fais ca)\b", RegexOptions.CultureInvariant),
        // « tu peux cliquer », « peux-tu le faire », « pourrais-tu cliquer dessus »
        new(@"\b(tu peux|peux tu|tu pourrais|pourrais tu|vous pouvez|pouvez vous|vous pourriez|pourriez vous)\b ((le |la |les |l |y )?(cliquer|appuyer)|le faire|faire ca|faire cela)\b",
            RegexOptions.CultureInvariant),
        // « clique toi-même », « fais-le toi-même »
        new(@"\b(clique|cliquez|appuie|appuyez|fais le|faites le)\b (toi meme|vous meme)\b", RegexOptions.CultureInvariant),
        // "click it for me", "do it for me", "press that button for me"
        new(@"\b(click|press|tap|do|open|select|hit)\b.{0,30}\bfor me\b", RegexOptions.CultureInvariant),
        // "can you click it", "could you press that", "would you do it"
        new(@"\b(can|could|would|will) you (please )?(click|press|tap|do it|do that|hit)\b", RegexOptions.CultureInvariant),
        // "go ahead and click", "go ahead, click it", "you click it", "click it yourself"
        new(@"\bgo ahead (and )?(click|press|tap|do it)\b|\byou (click|press|do) it\b|\b(click|press|do) it yourself\b", RegexOptions.CultureInvariant),
    ];

    /// <summary>
    /// Whether the person's own question asks Clicky to act in their place: « clique pour moi », « fais-le pour moi »,
    /// « vas-y clique », « tu peux cliquer dessus ? », "click it for me", "go ahead and click". Case, accents and
    /// punctuation do not matter. « Comment je clique ? » or « ne clique pas pour moi » are not.
    /// </summary>
    public static bool AsksToActForThem(string request)
    {
        var words = GuidedStepText.Normalized(request);
        if (words.Length == 0 || Negation.IsMatch(words)) return false;
        return ActForMe.Any(pattern => pattern.IsMatch(words));
    }
}

/// <summary>Why a guide ended, for the island.</summary>
public enum GuidedStepEndReason
{
    /// <summary>The last step was given (a reply without the marker).</summary>
    Finished,
    /// <summary>Esc, « arrête le guide », the stop button, or the "what's next?" failed.</summary>
    Stopped,
    /// <summary>Nothing done for <see cref="GuidedStepRules.IdleSecondsBeforeGivingUp"/> seconds.</summary>
    GaveUp,
    /// <summary><see cref="GuidedStepRules.MaximumSteps"/> steps were given.</summary>
    StepLimit,
}

/// <summary>The guide's step indicator on the island, in French.</summary>
public static class GuidedStepStatus
{
    /// <summary>The step waits for the person. Held a little past the watcher's own give-up time, which takes it away first.</summary>
    public static readonly double WaitingHoldSeconds = GuidedStepRules.IdleSecondsBeforeGivingUp + 5;
    /// <summary>Looking at the new screen for the next step; the reply (a step or the end) replaces it sooner.</summary>
    public const double LookingHoldSeconds = 30;
    public const double EndedHoldSeconds = 4;

    /// <summary>« Étape 2 · à toi de jouer · Échap pour arrêter »</summary>
    public static string Waiting(int step) => $"Étape {Numbered(step)} · à vous de jouer · Échap pour arrêter";

    /// <summary>« Étape 2 faite · je regarde l’écran… »</summary>
    public static string Looking(int step) => $"Étape {Numbered(step)} faite · je regarde l’écran…";

    /// <summary>« Étape 2 · je regarde à nouveau… »: the same step is shown again (« répète », « je ne trouve pas »).</summary>
    public static string LookingAgain(int step) => $"Étape {Numbered(step)} · je regarde à nouveau…";

    public static string Ended(GuidedStepEndReason reason) => reason switch
    {
        GuidedStepEndReason.Finished => "Guide terminé",
        GuidedStepEndReason.GaveUp => $"Guide arrêté · rien fait depuis {GuidedStepRules.IdleSecondsBeforeGivingUp / 60:0} min",
        GuidedStepEndReason.StepLimit => $"Guide arrêté · {GuidedStepRules.MaximumSteps} étapes au maximum",
        _ => "Guide arrêté",
    };

    private static int Numbered(int step) => Math.Max(step, 1);
}

/// <summary>What the person said or typed about the step waiting.</summary>
public enum GuidedStepCommand
{
    /// <summary>« C’est fait », « suivant », "done": the step counts as done (as a click would, without a position).</summary>
    Done,
    /// <summary>« Répète », « je ne trouve pas », « où ça ? »: show the same step again.</summary>
    Repeat,
    /// <summary>« Arrête le guide », « stop »: the guide ends, as Esc ends it.</summary>
    Stop,
}

/// <summary>
/// Short commands said or typed while a guide waits for a step, recognized on this PC. Only a whole utterance
/// counts (politeness around it aside): « c’est fait comment, un tableur ? » is a question, not « c’est fait ».
/// </summary>
public static class GuidedStepVoiceCommand
{
    private static readonly Dictionary<string, GuidedStepCommand> Phrases = Build(
        (GuidedStepCommand.Done,
        [
            "c est fait", "fait", "c fait", "ca y est", "c est bon", "c est ok", "voila", "voila c est fait",
            "suivant", "etape suivante", "a la suivante", "la suite", "et apres", "on continue", "continue", "continuons",
            "j ai fait", "je l ai fait", "j ai clique",
            "done", "next", "next step", "i did it", "i ve done it", "did it", "go on", "continue please", "what s next",
        ]),
        (GuidedStepCommand.Repeat,
        [
            "repete", "repetes", "repetez", "repete stp", "tu peux repeter", "peux tu repeter", "vous pouvez repeter",
            "redis", "redis moi", "redis le", "encore", "encore une fois", "remontre", "remontre moi", "montre moi encore",
            "montre moi", "je ne trouve pas", "je trouve pas", "j ai pas trouve", "je n ai pas trouve", "je ne vois pas",
            "je vois pas", "je ne le vois pas", "je le vois pas", "je ne le trouve pas", "je le trouve pas",
            "ou ca", "ou", "c est ou", "ou est ce", "ou ca exactement", "ou est il", "ou est elle",
            "repeat", "repeat that", "say that again", "say again", "again", "where", "where is it", "where s that",
            "i can t find it", "i cant find it", "i don t see it", "i dont see it", "show me again",
        ]),
        (GuidedStepCommand.Stop,
        [
            "arrete le guide", "arrete", "arretez", "arrete toi", "arretons", "on arrete", "on arrete la", "stop",
            "stoppe", "stop le guide", "stoppe le guide", "laisse tomber", "laissez tomber", "annule", "annule le guide",
            "termine le guide", "fin du guide", "c est bon arrete", "stop the guide", "stop guiding", "end the guide",
            "cancel", "never mind", "nevermind", "quit",
        ]));

    /// <summary>Politeness or hesitation around a command that does not change it (« ok c’est bon », « euh répète stp »).</summary>
    private static readonly string[][] LeadingFiller =
    [
        ["ok"], ["okay"], ["oui"], ["bon"], ["alors"], ["euh"], ["eh"], ["hop"], ["voila"], ["et", "voila"], ["d", "accord"],
        ["bah"], ["ben"], ["pley"], ["clicky"], ["yes"], ["yeah"], ["alright"], ["so"], ["um"], ["uh"], ["hey"], ["please"],
    ];

    private static readonly string[][] TrailingFiller =
    [
        ["merci"], ["stp"], ["svp"], ["s", "il", "te", "plait"], ["s", "il", "vous", "plait"], ["please"], ["thanks"],
        ["thank", "you"], ["pley"], ["clicky"], ["la"], ["maintenant"], ["now"],
    ];

    /// <summary>The command <paramref name="transcript"/> is, or null for anything else (a real question).</summary>
    public static GuidedStepCommand? Parse(string transcript)
    {
        var words = GuidedStepText.Normalized(transcript).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // A command is a few words; a sentence is a question even when it starts like one.
        if (words.Length == 0 || words.Length > 8) return null;
        var start = 0;
        var end = words.Length;
        while (start < end)
        {
            if (Phrases.TryGetValue(string.Join(' ', words[start..end]), out var command)) return command;
            if (Peel(words, start, end, LeadingFiller, fromStart: true) is { } leading) start += leading;
            else if (Peel(words, start, end, TrailingFiller, fromStart: false) is { } trailing) end -= trailing;
            else return null;
        }
        return null;
    }

    /// <summary>
    /// Whether a guide waits for its step now: its watcher is on, or a press or a typed request just stopped it to
    /// listen (it stops the watcher before the words arrive), less than the give-up time ago.
    /// </summary>
    public static bool GuideIsWaiting(bool watcherIsOn, double? secondsSinceTheWaitWasInterrupted) =>
        watcherIsOn || secondsSinceTheWaitWasInterrupted is >= 0 and < GuidedStepRules.IdleSecondsBeforeGivingUp;

    private static int? Peel(string[] words, int start, int end, string[][] fillers, bool fromStart)
    {
        foreach (var filler in fillers)
        {
            if (filler.Length >= end - start) continue;
            var at = fromStart ? start : end - filler.Length;
            if (filler.Select((word, index) => words[at + index] == word).All(same => same)) return filler.Length;
        }
        return null;
    }

    private static Dictionary<string, GuidedStepCommand> Build(params (GuidedStepCommand Command, string[] Phrases)[] groups)
    {
        var phrases = new Dictionary<string, GuidedStepCommand>(StringComparer.Ordinal);
        foreach (var (command, list) in groups)
        {
            foreach (var phrase in list) phrases[phrase] = command;
        }
        return phrases;
    }
}
