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
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex Tokens = new(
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
        @")(?![A-Za-z0-9_\-])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);

    private static readonly Regex PrivateKey = new(
        @"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?-----",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);

    /// <summary>True when the text holds a private key or a known token anywhere. A search that runs too long counts as a secret.</summary>
    public static bool LooksLikeSecret(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            return PrivateKey.IsMatch(text) || Tokens.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }
}
