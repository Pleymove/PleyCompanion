// Spoken memory commands, recognised on this PC and never sent to an AI provider (like NoteVoiceCommands):
// « souviens-toi que je préfère les réponses courtes », « retiens que mon chat s’appelle Pixel », « n’oublie pas que… »,
// « garde en mémoire que… », « oublie que j’habite à Lyon », « oublie ça » (the last memory kept), « qu’est-ce que tu
// sais sur moi ? » and « ouvre ma mémoire ». Each pattern is a whole turn that starts with the command, so a question
// that only mentions these words (« comment retenir une poésie ? », « rappelle-moi de… ») is still a question.

using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PleyMemory;

public abstract record MemoryVoiceCommand
{
    public sealed record Remember(string Text) : MemoryVoiceCommand;
    public sealed record Forget(string About) : MemoryVoiceCommand;
    public sealed record ForgetLast : MemoryVoiceCommand;
    public sealed record ForgetEverything : MemoryVoiceCommand;
    public sealed record Show : MemoryVoiceCommand;
}

public static partial class MemoryVoiceCommands
{
    // Run on NoteSearch.Fold(text): lower case, no accents, same length, so groups index the original text.
    private const string Lead = @"^(?:(?:pley|ok pley|dis pley)\s*,?\s*)?(?:(?:est-ce que )?(?:tu peux|peux-tu|pourrais-tu|tu pourrais|je veux que tu|j'aimerais que tu)\s+)?";
    private const string Please = @"(?:\s*,?\s*(?:s'il te plait|s'il vous plait|stp|merci))?";

    [GeneratedRegex(Lead + @"(?:souviens-toi|souviens toi|te souvenir|rappelle-toi|rappelle toi|te rappeler|retiens|retenir|memorise|memoriser|n'oublie pas|ne pas oublier|garde en memoire|garder en memoire|garde bien en tete|enregistre dans ta memoire|ajoute a ta memoire|ajoute dans ta memoire|ajoute a ma memoire|note dans ta memoire|mets dans ta memoire)(?:\s*,?\s*(?:bien|aussi))?\s*(?:que\s+|qu'|:\s*|,\s*)(?<text>.+?)" + Please + "$")]
    private static partial Regex RememberPattern();

    [GeneratedRegex(Lead + @"(?:oublie|oublier|efface|effacer|supprime|supprimer|retire|retirer)\s+(?:de ta memoire\s+)?(?:ce que je (?:t'ai|tai) dit sur\s+|ce que tu sais sur\s+|tout ce qui concerne\s+|le souvenir sur\s+|que\s+|qu')(?<about>.+?)" + Please + "$")]
    private static partial Regex ForgetPattern();

    [GeneratedRegex(Lead + @"(?:oublie|oublier|efface|effacer|supprime|supprimer)\s+(?:ca|cela|ce souvenir|ce que je viens de dire|ce que je viens de te dire|le dernier souvenir)" + Please + "$")]
    private static partial Regex ForgetLastPattern();

    [GeneratedRegex(Lead + @"(?:oublie|oublier|efface|effacer|vide|vider|supprime|supprimer)\s+(?:tout ce que tu sais(?: sur moi)?|toute ta memoire|toute ma memoire|ta memoire|ma memoire|tous tes souvenirs|tous les souvenirs)" + Please + "$")]
    private static partial Regex ForgetEverythingPattern();

    [GeneratedRegex(Lead + @"(?:(?:ouvre|ouvrir|affiche|afficher|montre|montrer)(?:-moi|\s+moi)?\s+(?:ta memoire|ma memoire|pley memory|tes souvenirs|mes souvenirs)|qu'est-ce que tu sais (?:sur|de) moi|que sais-tu (?:sur|de) moi|qu'as-tu retenu(?: sur moi)?|qu'est-ce que tu as retenu(?: sur moi)?)" + Please + "$")]
    private static partial Regex ShowPattern();

    /// <summary>The command in a transcript, or null when it is a question like any other.</summary>
    public static MemoryVoiceCommand? Parse(string? transcript)
    {
        var original = (transcript ?? "").Trim().TrimEnd('.', '!', '?', '…').Trim();
        if (original.Length == 0 || original.Length > MemoryText.MaximumLength + 80) return null;
        var folded = NoteSearch.Fold(original);
        if (ForgetEverythingPattern().IsMatch(folded)) return new MemoryVoiceCommand.ForgetEverything();
        if (ForgetLastPattern().IsMatch(folded)) return new MemoryVoiceCommand.ForgetLast();
        if (ShowPattern().IsMatch(folded)) return new MemoryVoiceCommand.Show();
        if (RememberPattern().Match(folded) is { Success: true } remember && Group(original, remember, "text") is { Length: > 0 } text)
            return new MemoryVoiceCommand.Remember(FirstPerson(text));
        if (ForgetPattern().Match(folded) is { Success: true } forget && Group(original, forget, "about") is { Length: > 0 } about)
            return new MemoryVoiceCommand.Forget(about);
        return null;
    }

    private static string Group(string original, Match match, string name)
    {
        var group = match.Groups[name];
        if (!group.Success) return "";
        return original.Substring(group.Index, group.Length).Trim().Trim('«', '»', '"', '“', '”', ',').Trim();
    }

    /// <summary>« je préfère le thé » stays as said, with a capital and a full stop, so it reads well in the list.</summary>
    private static string FirstPerson(string text)
    {
        var clean = MemoryText.Clean(text);
        if (clean.Length == 0) return clean;
        clean = char.ToUpper(clean[0], System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + clean[1..];
        if (!".!?…".Contains(clean[^1])) clean += ".";
        return clean;
    }
}
