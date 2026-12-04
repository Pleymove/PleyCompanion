// Pley Tasks (0.14): spoken and typed task commands, recognised on this PC and never sent to an AI provider (like the
// note and memory commands). Each pattern is a whole turn that starts with the command, so a question that only
// mentions these words (« comment terminer une tâche planifiée Windows ? ») is still a question.
//
//   « Ajoute une tâche : appeler Marc demain à 14h »        → Add (quick add reads the date, #étiquettes, !priorité)
//   « Ajoute acheter du pain à ma liste de tâches »          → Add
//   « Rappelle-moi d’appeler Marc demain à 14h »             → Add with a reminder at that moment
//   « Qu’ai-je à faire aujourd’hui ? », « Mes tâches de demain », « Quelles tâches sont en retard ? » → List
//   « Termine cette tâche », « Coche la tâche appeler Marc » → Complete
//   « Reporte cette tâche à demain », « Décale la tâche devis de deux jours » → Postpone
//   « Rappelle-moi cette tâche dans une heure »              → Remind
//   « Transforme ta réponse en tâches »                      → AnswerToTasks (always confirmed before anything is written)
//   « Ouvre mes tâches »                                     → OpenManager
//   « Oui » / « Non » after a proposal, « Annule ça » after a change → Confirm, Decline, Undo (acted on only then)
//
// « Aide-moi à organiser ma journée » is not a command: it is a question for the assistant, which then gets the tasks
// as data (TaskPrompt) and may only propose changes.

using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.TaskAssistant;

/// <summary>Which tasks a spoken list asks for.</summary>
public enum TaskListRequest
{
    /// <summary>Today's and the late ones (« qu’ai-je à faire aujourd’hui ? »).</summary>
    Today,
    Tomorrow,
    Overdue,
    ThisWeek,
    Upcoming,
    InProgress,
    Done,
}

public abstract record TaskVoiceCommand
{
    /// <summary>A new task; <paramref name="Text"/> is read by quick add (date, hour, #étiquette, !priorité).</summary>
    public sealed record Add(string Text, bool WithReminder = false) : TaskVoiceCommand;

    public sealed record List(TaskListRequest Request) : TaskVoiceCommand;

    /// <summary>Null title: « cette tâche », the one just spoken about.</summary>
    public sealed record Complete(string? Title) : TaskVoiceCommand;

    /// <summary>To a moment (« à demain ») or by a span (« de deux jours »); neither said means tomorrow.</summary>
    public sealed record Postpone(string? Title, TaskMoment? To, int ByDays) : TaskVoiceCommand;

    /// <summary>Null moment: when the task is due if it has an hour still to come, otherwise in one hour.</summary>
    public sealed record Remind(string? Title, TaskMoment? At) : TaskVoiceCommand;

    public sealed record AnswerToTasks : TaskVoiceCommand;
    public sealed record OpenManager : TaskVoiceCommand;
    public sealed record Confirm : TaskVoiceCommand;
    public sealed record Decline : TaskVoiceCommand;
    public sealed record Undo : TaskVoiceCommand;
}

public static partial class TaskVoiceCommands
{
    // Run on NoteSearch.Fold(text): lower case, no accents, same length, so groups index the original text.
    private const string Lead = @"^(?:(?:pley|ok pley|dis pley)\s*,?\s*)?(?:(?:est-ce que )?(?:tu peux|peux-tu|pourrais-tu|tu pourrais|je veux que tu|j'aimerais que tu|il faut que tu)\s+)?";
    private const string Please = @"(?:\s*,?\s*(?:s'il te plait|s'il vous plait|stp|merci))?$";
    private const string ThisTask = @"(?:(?:cette|la|ma|ta)\s+(?:derniere\s+)?tache)";

    [GeneratedRegex(Lead + @"(?:ajoute|ajouter|rajoute|rajouter|cree|creer|mets|mettre|note|noter|inscris|inscrire|programme|programmer)(?:-moi|\s+moi)?\s+(?:une|la|cette)\s+(?:nouvelle\s+)?tache\s*(?::|,|-|\bpour\b|\bqui dit\b|\bde\b(?!\s+(?:demain|lundi|mardi|mercredi|jeudi|vendredi|samedi|dimanche)\b)|\bd'|\bconsistant a\b)?\s*(?<text>.+?)" + Please)]
    private static partial Regex AddPattern();

    [GeneratedRegex(Lead + @"nouvelle tache\s*(?::|,|-)?\s*(?<text>.+?)" + Please)]
    private static partial Regex NewTaskPattern();

    [GeneratedRegex(Lead + @"(?:ajoute|ajouter|rajoute|rajouter|mets|mettre|inscris|inscrire|note|noter)\s+(?<text>.+?)\s+(?:a|dans|sur)\s+(?:ma|mes|la|les)\s+(?:liste de taches|liste des taches|liste a faire|taches|to-?do(?: list)?)" + Please)]
    private static partial Regex AddToListPattern();

    [GeneratedRegex(Lead + @"(?:rappelle(?:-|\s)moi|fais(?:-|\s)moi penser|pense a me rappeler)\s+(?:de\s+|d'|a\s+|qu'il faut\s+|que je dois\s+)(?<text>.+?)" + Please)]
    private static partial Regex RemindToPattern();

    [GeneratedRegex(Lead + @"(?:qu'est-ce que j'ai|qu'est ce que j'ai|qu'ai-je|qu'ai je|que dois-je|que dois je|qu'est-ce que je dois|j'ai quoi|qu'y a-t-il|qu'est-ce qu'il y a)\s+(?:a faire|de prevu|faire|au programme)(?:\s+(?<when>aujourd'hui|ce matin|cet apres-midi|ce soir|demain|cette semaine))?" + Please)]
    private static partial Regex WhatToDoPattern();

    [GeneratedRegex(Lead + @"(?:(?:quelles sont|c'est quoi|donne|donne-moi|lis|lis-moi|dis-moi|rappelle-moi|rappelle moi|enumere)\s+)?(?:mes|les)\s+taches(?:\s+(?<when>d'aujourd'hui|du jour|pour aujourd'hui|de demain|pour demain|en retard|de la semaine|de cette semaine|a venir|terminees|faites|en cours))?" + Please)]
    private static partial Regex MyTasksPattern();

    [GeneratedRegex(Lead + @"(?:quelles taches sont en retard|qu'est-ce qui est en retard|est-ce que j'ai des taches en retard|ai-je des taches en retard|j'ai des taches en retard|qu'est-ce que j'ai en retard)" + Please)]
    private static partial Regex OverduePattern();

    [GeneratedRegex(Lead + @"(?:(?:termine|terminer|coche|cocher|valide|valider|marque|marquer|finis|finir|clos|clore)\s+" + ThisTask + @"(?:\s+(?<title>.+?))??(?:\s+comme\s+(?:faite|terminee|fait|termine|finie))?|(?:j'ai|jai)\s+(?:termine|fini|fait|accompli)\s+" + ThisTask + @"(?:\s+(?<title>.+?))?|c'est fait pour\s+" + ThisTask + @"(?:\s+(?<title>.+?))?)" + Please)]
    private static partial Regex CompletePattern();

    [GeneratedRegex(Lead + @"(?:reporte|reporter|decale|decaler|repousse|repousser|deplace|deplacer|remets|remettre)\s+" + ThisTask + @"(?<rest>.*?)" + Please)]
    private static partial Regex PostponePattern();

    [GeneratedRegex(@"^(?<title>.*?)\s*(?:de|d')\s*(?<n>\d{1,3}|un|une|deux|trois|quatre|cinq|six|sept|huit|neuf|dix|quinze)\s+(?<unit>jours?|semaines?)$")]
    private static partial Regex ByDaysPattern();

    [GeneratedRegex(Lead + @"(?:(?:rappelle(?:-|\s)moi|fais(?:-|\s)moi penser a)\s+" + ThisTask + @"|(?:mets|mettre|ajoute|ajouter|programme|programmer|cree|creer|pose|poser)\s+un\s+rappel\s+(?:sur|pour|a)\s+" + ThisTask + @")(?<rest>.*?)" + Please)]
    private static partial Regex RemindPattern();

    [GeneratedRegex(Lead + @"(?:(?:transforme|transformer|convertis|convertir|change|changer|mets|mettre|ajoute|ajouter|garde|garder|fais|faire|decoupe|decouper)\s+(?:ta|cette|la|ton|ce)\s+(?:derniere\s+)?(?:reponse|liste|plan|programme|planning|proposition)\s+(?:en|dans|a|comme)\s+(?:des\s+|mes\s+)?(?:taches|liste de taches|pley tasks)|fais(?:-|\s)en des taches|ajoute (?:ca|cela|tout ca|tout cela) (?:a|dans) mes taches)" + Please)]
    private static partial Regex AnswerToTasksPattern();

    [GeneratedRegex(Lead + @"(?:ouvre|ouvrir|affiche|afficher|montre|montrer)(?:-moi|\s+moi)?\s+(?:pley tasks|le gestionnaire (?:de|des) taches|ma liste de taches|mes listes de taches|mes taches)" + Please)]
    private static partial Regex OpenPattern();

    [GeneratedRegex(@"^(?:(?:oui|ouais|d'accord|ok|okay)(?:\s*,?\s*(?:vas-y|vas y|fais-le|fais le|ajoute-les|ajoute les|cree-les|cree les|c'est bon|parfait|merci))?|vas-y|vas y|confirme|je confirme|c'est bon|valide|parfait|fais-le|fais le|ajoute-les|ajoute les|cree-les|cree les)" + Please)]
    private static partial Regex ConfirmPattern();

    [GeneratedRegex(@"^(?:non|non merci|annule|laisse tomber|pas maintenant|surtout pas|ne fais rien|n'ajoute rien|oublie)" + Please)]
    private static partial Regex DeclinePattern();

    [GeneratedRegex(Lead + @"(?:annule|annuler|defais|defaire)\s+(?:ca|cela|la derniere (?:modification|action|tache)|ce que tu viens de faire|la modification|cette modification)" + Please)]
    private static partial Regex UndoPattern();

    /// <summary>The command in a transcript, or null when it is a question like any other.</summary>
    public static TaskVoiceCommand? Parse(string? transcript, DateTime now)
    {
        var original = (transcript ?? "").Trim().TrimEnd('.', '!', '?', '…').Trim();
        if (original.Length == 0 || original.Length > 500) return null;
        var folded = NoteSearch.Fold(original);

        if (ConfirmPattern().IsMatch(folded)) return new TaskVoiceCommand.Confirm();
        if (DeclinePattern().IsMatch(folded)) return new TaskVoiceCommand.Decline();
        if (UndoPattern().IsMatch(folded)) return new TaskVoiceCommand.Undo();
        if (AnswerToTasksPattern().IsMatch(folded)) return new TaskVoiceCommand.AnswerToTasks();
        if (OpenPattern().IsMatch(folded)) return new TaskVoiceCommand.OpenManager();
        if (OverduePattern().IsMatch(folded)) return new TaskVoiceCommand.List(TaskListRequest.Overdue);
        if (WhatToDoPattern().Match(folded) is { Success: true } whatToDo) return new TaskVoiceCommand.List(Request(whatToDo.Groups["when"].Value));
        if (MyTasksPattern().Match(folded) is { Success: true } myTasks) return new TaskVoiceCommand.List(Request(myTasks.Groups["when"].Value));
        if (CompletePattern().Match(folded) is { Success: true } complete) return new TaskVoiceCommand.Complete(Title(original, complete));
        if (RemindPattern().Match(folded) is { Success: true } remind)
        {
            var split = TaskWhen.Split(Group(original, remind, "rest"), now);
            return new TaskVoiceCommand.Remind(NullIfEmpty(split.Rest), split.Moment);
        }
        if (PostponePattern().Match(folded) is { Success: true } postpone)
        {
            var rest = Group(original, postpone, "rest");
            if (ByDaysPattern().Match(NoteSearch.Fold(rest)) is { Success: true } by && TaskWhen.Number(by.Groups["n"].Value) is { } count and > 0)
            {
                var days = by.Groups["unit"].Value.StartsWith('s') ? count * 7 : count;
                return new TaskVoiceCommand.Postpone(NullIfEmpty(Clean(rest[..by.Groups["title"].Length])), null, Math.Min(days, 3660));
            }
            var split = TaskWhen.Split(rest, now);
            return new TaskVoiceCommand.Postpone(NullIfEmpty(split.Rest), split.Moment, split.Moment is null ? 1 : 0);
        }
        if (RemindToPattern().Match(folded) is { Success: true } remindTo && Group(original, remindTo, "text") is { Length: > 0 } toDo)
            return new TaskVoiceCommand.Add(Capitalize(toDo), WithReminder: true);
        foreach (var pattern in new[] { AddPattern(), NewTaskPattern(), AddToListPattern() })
            if (pattern.Match(folded) is { Success: true } add && Group(original, add, "text") is { Length: > 0 } text)
                return new TaskVoiceCommand.Add(Capitalize(text));
        return null;
    }

    private static TaskListRequest Request(string when) => when switch
    {
        "demain" or "de demain" or "pour demain" => TaskListRequest.Tomorrow,
        "en retard" => TaskListRequest.Overdue,
        "cette semaine" or "de la semaine" or "de cette semaine" => TaskListRequest.ThisWeek,
        "a venir" => TaskListRequest.Upcoming,
        "terminees" or "faites" => TaskListRequest.Done,
        "en cours" => TaskListRequest.InProgress,
        _ => TaskListRequest.Today,
    };

    private static string? Title(string original, Match match) => NullIfEmpty(Group(original, match, "title"));

    private static string Group(string original, Match match, string name)
    {
        var group = match.Groups[name];
        if (!group.Success || group.Length == 0) return "";
        return Clean(original.Substring(group.Index, group.Length));
    }

    private static string Clean(string text) => text.Trim().Trim('«', '»', '"', '“', '”', ',', ':', '-').Trim();

    private static string? NullIfEmpty(string text)
    {
        var clean = Clean(text);
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>« appeler Marc » → « Appeler Marc »: a task reads like a list item.</summary>
    public static string Capitalize(string text)
    {
        var clean = Clean(text);
        return clean.Length == 0 ? clean : char.ToUpper(clean[0], System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + clean[1..];
    }
}
