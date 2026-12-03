//
//  RaycastPlaceholders.cs
//  PleyCompanion (import depuis Raycast)
//
//  Raycast's dynamic placeholders, as they appear in its Snippets and Quicklinks exports:
//  {clipboard}, {cursor}, {date}, {date format="yyyy-MM-dd" offset="+2d"}, {uuid},
//  {argument name="query" default="x"}, {snippet name="Signature"}, {clipboard | uppercase}…
//  This file finds them and turns them into what PleyCompanion understands, and says in French what
//  could not be kept, so an import never silently changes what a snippet or a link does.
//  Pure text work: no file, no clipboard, no network.
//

using System.Text;
using System.Text.RegularExpressions;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.Raycast;

/// <summary>One {…} block of a Raycast text: its name, its key="value" attributes and its "| modifier" list.</summary>
public sealed record RaycastPlaceholder(
    string Name,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<string> Modifiers,
    int Index,
    int Length,
    string Raw)
{
    /// <summary>True for a bare {name}, with neither attribute nor modifier.</summary>
    public bool IsBare => Attributes.Count == 0 && Modifiers.Count == 0;

    public string? Attribute(string key) => Attributes.TryGetValue(key, out var value) ? value : null;
}

/// <summary>A converted text and what the conversion could not keep (short French sentences, no duplicates).</summary>
public sealed record RaycastConversion(string Text, IReadOnlyList<string> Notes);

/// <summary>A converted quicklink address, or why it cannot be imported (French).</summary>
public sealed record RaycastLinkConversion(string? Url, string? Error, IReadOnlyList<string> Notes)
{
    public bool IsValid => Url is not null;
}

public static partial class RaycastPlaceholders
{
    /// <summary>How many {snippet name="…"} levels are followed before giving up (a snippet that includes itself).</summary>
    public const int MaxSnippetDepth = 3;

    [GeneratedRegex("""\{\s*(?<name>[A-Za-z][A-Za-z0-9_-]*)(?<attrs>(?:\s+[A-Za-z][A-Za-z0-9_-]*\s*=\s*(?:"(?:[^"\\]|\\.)*"|[^\s"|}]+))*)\s*(?<mods>(?:\|\s*[A-Za-z][A-Za-z0-9_-]*\s*)*)\}""", RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    [GeneratedRegex("""(?<key>[A-Za-z][A-Za-z0-9_-]*)\s*=\s*(?:"(?<quoted>(?:[^"\\]|\\.)*)"|(?<plain>[^\s"|}]+))""", RegexOptions.CultureInvariant)]
    private static partial Regex AttributePair();

    /// <summary>Every placeholder of <paramref name="text"/>, in order.</summary>
    public static IReadOnlyList<RaycastPlaceholder> Find(string? text)
    {
        var found = new List<RaycastPlaceholder>();
        if (string.IsNullOrEmpty(text)) return found;
        foreach (Match match in Token().Matches(text))
        {
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match pair in AttributePair().Matches(match.Groups["attrs"].Value))
            {
                var value = pair.Groups["quoted"].Success
                    ? pair.Groups["quoted"].Value.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal)
                    : pair.Groups["plain"].Value;
                attributes[pair.Groups["key"].Value] = value;
            }
            var modifiers = match.Groups["mods"].Value
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToArray();
            found.Add(new RaycastPlaceholder(match.Groups["name"].Value, attributes, modifiers, match.Index, match.Length, match.Value));
        }
        return found;
    }

    /// <summary>
    /// A Raycast snippet's text in PleyCompanion's terms. {date}, {time}, {datetime}, {day}, {clipboard} and {uuid}
    /// keep working; {cursor} is removed; {snippet name="X"} is replaced by X's text when <paramref name="snippetByName"/>
    /// knows it; anything else stays as written. PleyCompanion-only names ({heure}, {jour}…) are escaped, so a text
    /// that Raycast left alone is not suddenly changed.
    /// </summary>
    public static RaycastConversion ConvertSnippetText(string? text, Func<string, string?>? snippetByName = null, int maxLength = SnippetRules.MaxContentLength)
    {
        var notes = new List<string>();
        var state = new Budget(maxLength);
        var converted = ConvertSnippetText(text ?? "", snippetByName, notes, 0, [], state);
        if (state.Exceeded)
        {
            // Inclusions that multiply (A cites B 100 times, B cites C 100 times…): stop early, keep the references as written.
            notes.Clear();
            state = new Budget(maxLength);
            converted = ConvertSnippetText(text ?? "", null, notes, 0, [], state);
            notes.RemoveAll(note => note.StartsWith("{snippet", StringComparison.Ordinal));
            notes.Insert(0, "les extraits cités ({snippet …}) donneraient un texte trop long : ils sont laissés tels quels.");
            if (state.Exceeded)
            {
                // Too long even without inclusions: kept as it is, the snippet validation rejects it with its own reason.
                converted = text ?? "";
                notes.Clear();
            }
        }
        return new RaycastConversion(converted, notes.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>The longest text a conversion may build; checked before every append, so inclusions cannot blow up.</summary>
    private sealed class Budget(int maxLength)
    {
        public int Remaining { get; set; } = maxLength;
        public bool Exceeded { get; set; }

        public bool Take(int length)
        {
            if (Exceeded || length > Remaining) { Exceeded = true; return false; }
            Remaining -= length;
            return true;
        }
    }

    private static string ConvertSnippetText(string text, Func<string, string?>? snippetByName, List<string> notes, int depth, HashSet<string> including, Budget budget)
    {
        var placeholders = Find(text);
        if (placeholders.Count == 0) return budget.Take(text.Length) ? text : "";
        var output = new StringBuilder(Math.Min(text.Length, 4096));
        var position = 0;
        foreach (var placeholder in placeholders)
        {
            if (!budget.Take(placeholder.Index - position)) return "";
            output.Append(text, position, placeholder.Index - position);
            position = placeholder.Index + placeholder.Length;
            var converted = ConvertSnippetPlaceholder(placeholder, snippetByName, notes, depth, including, budget);
            if (budget.Exceeded) return "";
            output.Append(converted);
        }
        if (!budget.Take(text.Length - position)) return "";
        output.Append(text, position, text.Length - position);
        return output.ToString();
    }

    /// <summary>The replacement for one placeholder. Counts against <paramref name="budget"/>, except an inclusion, counted inside.</summary>
    private static string ConvertSnippetPlaceholder(RaycastPlaceholder placeholder, Func<string, string?>? snippetByName, List<string> notes, int depth, HashSet<string> including, Budget budget)
    {
        var replacement = ReplacementFor(placeholder, snippetByName, notes, depth, including, budget, out var counted);
        if (!counted && !budget.Take(replacement.Length)) return "";
        return replacement;
    }

    private static string ReplacementFor(RaycastPlaceholder placeholder, Func<string, string?>? snippetByName, List<string> notes, int depth, HashSet<string> including, Budget budget, out bool counted)
    {
        counted = false;
        var name = placeholder.Name.ToLowerInvariant();
        switch (name)
        {
            case "date" or "time" or "datetime" or "day":
                if (!placeholder.IsBare)
                    notes.Add($"{placeholder.Raw} : format ou décalage non repris, {{{name}}} donne la valeur du jour au format français.");
                return "{" + name + "}";
            case "clipboard":
                if (!placeholder.IsBare)
                    notes.Add($"{placeholder.Raw} : seul le dernier texte copié est repris ({{clipboard}}).");
                return "{clipboard}";
            case "uuid":
                return "{uuid}";
            case "cursor":
                notes.Add("{cursor} retiré : le curseur reste à la fin du texte inséré.");
                return "";
            case "snippet":
                var title = placeholder.Attribute("name");
                if (title is { Length: > 0 } && snippetByName?.Invoke(title) is { } included &&
                    depth < MaxSnippetDepth && including.Add(title))
                {
                    var inner = ConvertSnippetText(included, snippetByName, notes, depth + 1, including, budget);
                    including.Remove(title);
                    counted = true;
                    return inner;
                }
                notes.Add($"{placeholder.Raw} : extrait introuvable dans le fichier, laissé tel quel.");
                return placeholder.Raw;
            // PleyCompanion-only names: Raycast wrote them as plain text, so they stay plain text ({{heure}} → "{heure}").
            case "heure" or "jour" or "date-heure" or "presse-papiers" when placeholder.IsBare:
                return "{" + placeholder.Raw + "}";
            default:
                notes.Add($"{placeholder.Raw} n’est pas pris en charge par PleyCompanion : laissé tel quel.");
                return placeholder.Raw;
        }
    }

    /// <summary>
    /// A Raycast quicklink's address in PleyCompanion's terms: its one argument ({argument}, {argument name="…"},
    /// the older {query}) becomes {query}; {clipboard} and {selection} become {query} too, so the text is typed after
    /// the link's name. More than one argument, another placeholder, or an address that is not http(s) cannot be imported.
    /// </summary>
    public static RaycastLinkConversion ConvertQuicklinkLink(string? link)
    {
        var text = (link ?? "").Trim();
        if (text.Length == 0) return new(null, "Adresse vide.", []);
        if (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new(null, "Seules les adresses web (http ou https) sont importées : dossiers, fichiers et liens d’application restent dans Raycast.", []);

        var notes = new List<string>();
        var arguments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new StringBuilder(text.Length);
        var position = 0;
        foreach (var placeholder in Find(text))
        {
            output.Append(text, position, placeholder.Index - position);
            position = placeholder.Index + placeholder.Length;
            switch (placeholder.Name.ToLowerInvariant())
            {
                case "argument":
                    arguments.Add("argument:" + (placeholder.Attribute("name") ?? ""));
                    break;
                case "query":
                    arguments.Add("argument:");
                    break;
                case "clipboard" or "selection":
                    arguments.Add(placeholder.Name.ToLowerInvariant());
                    notes.Add($"{placeholder.Raw} remplacé par le texte tapé après le nom du lien.");
                    break;
                default:
                    return new(null, $"La variable {placeholder.Raw} n’est pas prise en charge.", []);
            }
            output.Append("{query}");
        }
        output.Append(text, position, text.Length - position);
        if (arguments.Count > 1)
            return new(null, "Ce lien demande plusieurs textes ; PleyCompanion n’en gère qu’un par lien.", []);
        // Raycast tolerates spaces in an address; a web address does not.
        return new(output.ToString().Replace(" ", "%20", StringComparison.Ordinal), null, notes.Distinct(StringComparer.Ordinal).ToList());
    }
}
