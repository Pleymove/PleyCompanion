// Spoken conversation commands, recognised on this PC and never sent to an AI provider (like NoteVoiceCommands):
// « nouvelle conversation », « réponds par écrit », « réponds à l’oral », « réponds à l’oral et par écrit »,
// « garde cette conversation dans mes notes », « reprends la conversation précédente », « ouvre l’historique des
// conversations », « arrête l’écoute ». Each pattern is a whole turn, so a question that only mentions these words
// (« comment écrire une conversation en anglais ? ») is still a question.

using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Conversations;

public abstract record ConversationVoiceCommand
{
    public sealed record NewConversation : ConversationVoiceCommand;
    public sealed record SetAnswerMode(AnswerMode Mode) : ConversationVoiceCommand;
    public sealed record KeepInNotes : ConversationVoiceCommand;
    public sealed record ResumePrevious : ConversationVoiceCommand;
    public sealed record ShowHistory : ConversationVoiceCommand;
    public sealed record StopListening : ConversationVoiceCommand;
}

public static partial class ConversationVoiceCommands
{
    // Run on NoteSearch.Fold(text): lower case and no accents.
    private const string Lead = @"^(?:(?:pley|ok pley|dis pley)\s*,?\s*)?(?:(?:est-ce que )?(?:tu peux|peux-tu|pourrais-tu|tu pourrais)\s+)?";
    private const string Please = @"(?:\s*,?\s*(?:s'il te plait|s'il vous plait|stp|merci))?$";

    [GeneratedRegex(Lead + @"(?:(?:commence|commencer|demarre|demarrer|lance|lancer|ouvre|ouvrir|on (?:commence|demarre|passe a))\s+(?:une\s+)?)?(?:nouvelle|autre) conversation" + Please)]
    private static partial Regex NewConversationPattern();

    [GeneratedRegex(Lead + @"(?:repond|reponds|repondre|reponse|reponses|parle|parler)\s+(?:moi\s+|-moi\s+)?(?:(?:a l'oral|a voix haute|oralement)\s+et\s+(?:par ecrit|a l'ecrit)|(?:par ecrit|a l'ecrit)\s+et\s+(?:a l'oral|oralement)|en mixte|en mode mixte)" + Please)]
    private static partial Regex MixedPattern();

    [GeneratedRegex(Lead + @"(?:repond|reponds|repondre|reponse|reponses|ecris|ecrire)\s+(?:moi\s+|-moi\s+)?(?:seulement\s+|uniquement\s+)?(?:par ecrit|a l'ecrit|en mode ecrit|sans (?:la )?voix|en silence)" + Please)]
    private static partial Regex WrittenPattern();

    [GeneratedRegex(Lead + @"(?:repond|reponds|repondre|reponse|reponses|parle|parler)\s+(?:moi\s+|-moi\s+)?(?:seulement\s+|uniquement\s+)?(?:a l'oral|oralement|a voix haute|en mode oral|avec (?:la|ta) voix)" + Please)]
    private static partial Regex SpokenPattern();

    [GeneratedRegex(Lead + @"(?:repond|reponds|repondre|reponse|reponses)\s+(?:en mode\s+)?(?:automatique|auto)" + Please)]
    private static partial Regex AutomaticPattern();

    [GeneratedRegex(Lead + @"(?:garde|garder|enregistre|enregistrer|sauvegarde|sauvegarder|mets|mettre|copie|copier|conserve|conserver)\s+(?:cette|la|notre|toute la|toute cette)\s+conversation(?:\s+(?:en|dans|comme)\s+(?:une\s+)?(?:note|mes notes|pley notes|les notes))?" + Please)]
    private static partial Regex KeepInNotesPattern();

    [GeneratedRegex(Lead + @"(?:reprends|reprendre|reprenons|continue|continuer|continuons|rouvre|rouvrir)\s+(?:la|notre)\s+(?:conversation|discussion)\s+(?:precedente|d'avant|d'hier|derniere)" + Please)]
    private static partial Regex ResumePattern();

    [GeneratedRegex(Lead + @"(?:ouvre|ouvrir|affiche|afficher|montre|montrer)(?:-moi|\s+moi)?\s+(?:l'historique des conversations|l'historique de(?:s)? (?:nos )?conversations|mes conversations|nos conversations|les conversations)" + Please)]
    private static partial Regex HistoryPattern();

    [GeneratedRegex(Lead + @"(?:arrete|arreter|coupe|couper|desactive|desactiver|stoppe|stopper)\s+(?:l'ecoute|le micro|le microphone|la conversation continue|le mode mains libres|les mains libres|d'ecouter)" + Please)]
    private static partial Regex StopListeningPattern();

    /// <summary>The command in a transcript, or null when it is a question like any other.</summary>
    public static ConversationVoiceCommand? Parse(string? transcript)
    {
        var text = NoteSearch.Fold((transcript ?? "").Trim().TrimEnd('.', '!', '?', '…').Trim()).Replace('’', '\'');
        if (text.Length == 0 || text.Length > 120) return null;
        if (NewConversationPattern().IsMatch(text)) return new ConversationVoiceCommand.NewConversation();
        if (MixedPattern().IsMatch(text)) return new ConversationVoiceCommand.SetAnswerMode(AnswerMode.Mixed);
        if (WrittenPattern().IsMatch(text)) return new ConversationVoiceCommand.SetAnswerMode(AnswerMode.Written);
        if (SpokenPattern().IsMatch(text)) return new ConversationVoiceCommand.SetAnswerMode(AnswerMode.Spoken);
        if (AutomaticPattern().IsMatch(text)) return new ConversationVoiceCommand.SetAnswerMode(AnswerMode.Auto);
        if (KeepInNotesPattern().IsMatch(text)) return new ConversationVoiceCommand.KeepInNotes();
        if (ResumePattern().IsMatch(text)) return new ConversationVoiceCommand.ResumePrevious();
        if (HistoryPattern().IsMatch(text)) return new ConversationVoiceCommand.ShowHistory();
        if (StopListeningPattern().IsMatch(text)) return new ConversationVoiceCommand.StopListening();
        return null;
    }
}
