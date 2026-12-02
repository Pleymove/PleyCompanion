//
//  ClipSecrets.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Copies that look like a secret are not recorded (setting « Ignorer les clés et mots de passe
//  probables », on by default). Only well-known shapes are matched, so ordinary text is never
//  mistaken for one: a private key block, and the token formats of the big services (GitHub, OpenAI,
//  Anthropic, AWS, Google, Slack, Stripe, JSON Web Tokens). A copied password itself has no shape;
//  it is caught by the password managers' markers and the app exclusions instead.
//

using System.Text.RegularExpressions;

namespace OpenClicky.Core.ClipHistory;

public static class ClipSecrets
{
    /// <summary>
    /// How long one search may run. The patterns are linear, so this only guards against the unforeseen; it was 100 ms,
    /// which a loaded PC can spend just compiling the search on its first use (0.14): a copy was then wrongly taken for
    /// a secret. Whatever the limit, a search that runs out of time still counts as a secret (fail closed).
    /// </summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private const string TokensPattern =
        @"(?<![A-Za-z0-9_\-])(?:" +
        @"gh[pousr]_[A-Za-z0-9]{36,}" +                       // GitHub
        @"|github_pat_[A-Za-z0-9_]{40,}" +
        @"|sk-ant-[A-Za-z0-9_\-]{20,}" +                       // Anthropic
        @"|sk-(?:proj-|svcacct-)?[A-Za-z0-9_\-]{32,}" +        // OpenAI
        @"|(?:AKIA|ASIA)[0-9A-Z]{16}" +                         // AWS access key id
        @"|AIza[0-9A-Za-z_\-]{35}" +                            // Google API key
        @"|xox[abposr]-[A-Za-z0-9\-]{10,}" +                    // Slack
        @"|(?:sk|rk)_live_[0-9A-Za-z]{20,}" +                   // Stripe
        @"|glpat-[A-Za-z0-9_\-]{20,}" +                         // GitLab
        @"|eyJ[A-Za-z0-9_\-]{10,}\.eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}" + // JWT
        @")(?![A-Za-z0-9_\-])";

    private const string PrivateKeyPattern = @"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?-----";

    private static readonly Regex Tokens = new(TokensPattern, Options, MatchTimeout);

    private static readonly Regex PrivateKey = new(PrivateKeyPattern, Options, MatchTimeout);

    /// <summary>True when the text holds a private key or a known token anywhere. A search that runs too long counts as a secret.</summary>
    public static bool LooksLikeSecret(string text) => LooksLikeSecret(text, PrivateKey, Tokens);

    /// <summary>The same search with its own time limit (tests: the shapes without the clock, and the fail-closed path).</summary>
    internal static bool LooksLikeSecret(string text, TimeSpan matchTimeout) =>
        LooksLikeSecret(text, new Regex(PrivateKeyPattern, RegexOptions.CultureInvariant, matchTimeout),
            new Regex(TokensPattern, RegexOptions.CultureInvariant, matchTimeout));

    private static bool LooksLikeSecret(string text, Regex privateKey, Regex tokens)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            return privateKey.IsMatch(text) || tokens.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }
}
