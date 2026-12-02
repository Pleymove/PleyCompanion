// The assistant's name (2026-11-01): people can call it what they like ("Dyna", "Professor Pip") in Settings →
// Clicky. The models are told who they are by it: every system prompt that names the assistant goes through
// Introduce, which swaps "you're openclicky" for the chosen name and adds one line asking the model to answer to it.
// The app itself (its files, folders, the backend) stays OpenClicky in the code. Since 0.14 the default name
// is said to the models as "Pley" (the name the island and the welcome already show), so the assistant never
// introduces itself as OpenClicky.

using System.Text.RegularExpressions;

namespace OpenClicky.Core.Configuration;

public static partial class AssistantName
{
    public const string Default = "OpenClicky";
    public const int MaximumLength = 30;

    /// <summary>The name the models are given while the person kept the default (the island's "Pley").</summary>
    public const string SpokenDefault = "Pley";

    /// <summary>shell.json's `assistantName`, cleaned (letters, digits, spaces, '-' and '.', at most 30), else "OpenClicky".</summary>
    public static string Current => Pinned ?? Cleaned(OpenClickyConfiguration.Settings.AssistantName) ?? Default;

    /// <summary>The name the models hear: the chosen one, or <see cref="SpokenDefault"/> for the default.</summary>
    public static string Introduced => string.Equals(Current, Default, StringComparison.OrdinalIgnoreCase) ? SpokenDefault : Current;

    /// <summary>A name that wins over shell.json: the tests pin the default so a renamed install doesn't change their prompts.</summary>
    internal static string? Pinned { get; set; }

    /// <summary>A name fit to be said and shown; null when nothing usable is left.</summary>
    public static string? Cleaned(string? raw)
    {
        if (raw is null) return null;
        var kept = string.Join(' ', Unwanted().Replace(raw, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (kept.Length > MaximumLength) kept = kept[..MaximumLength].TrimEnd();
        return kept.Length == 0 ? null : kept;
    }

    /// <summary>
    /// <paramref name="prompt"/> with the assistant called <paramref name="name"/> (default: <see cref="Current"/>): "you're
    /// openclicky" / "You are OpenClicky" become the name, and a line asks the model to answer to it. The default name
    /// only becomes <see cref="SpokenDefault"/> in the persona, with no added line.
    /// </summary>
    public static string Introduce(string prompt, string? name = null)
    {
        name ??= Current;
        // The default name only swaps the persona: the prompt keeps its shape (its last lines stay last).
        if (string.Equals(name, Default, StringComparison.OrdinalIgnoreCase))
            return PersonaCapitalized().Replace(PersonaLowercase().Replace(prompt, $"you're {SpokenDefault}"), $"You are {SpokenDefault}");
        var renamed = PersonaLowercase().Replace(prompt, $"you're {name}");
        renamed = PersonaCapitalized().Replace(renamed, $"You are {name}");
        return renamed + $"\n\nyour name is {name}. answer to it, and say it when they ask who you are (you run in PleyCompanion, the app they installed).";
    }

    [GeneratedRegex(@"[^\p{L}\p{N} .\-']+")]
    private static partial Regex Unwanted();

    [GeneratedRegex(@"you're openclicky", RegexOptions.IgnoreCase)]
    private static partial Regex PersonaLowercase();

    [GeneratedRegex(@"You are OpenClicky")]
    private static partial Regex PersonaCapitalized();
}
