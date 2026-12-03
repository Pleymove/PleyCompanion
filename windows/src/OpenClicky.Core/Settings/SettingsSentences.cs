// The rules and sentences the Settings rows read, kept out of the views so they can be tested:
// the clean-up switch (DictationCleanUpRow), the Your words page's engine sentence
// (WordsPageView.engineSentenceInSentenceCase, sentenceCased), the provider keys of Fournisseurs IA
// (KeyProvider), the plan rows (PlanSubscriptionRow.detail), the account rows
// (BackendEngineUsageRow, PlanSummary, the sidebar foot), "Answers come from"'s "Now:" line, the
// account form's rules (EmailAccountForm.canSubmitEmail / canSubmitCode, AccountWorkSlot), and the
// window's appearance (followAppearanceSetting).

using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Settings;

public static class DictationCleanUp
{
    /// <summary>
    /// The switch is on exactly when takes are polished: an upgrader whose two old settings disagree
    /// sees what the takes do, not one half of it.
    /// </summary>
    public static bool SwitchShowsOn(DictationSettings settings) => DictationEngineResolver.WantsModelPolish(settings);

    /// <summary>One switch sets both settings underneath (online takes, and takes heard on this PC).</summary>
    public static void SetSwitch(DictationSettings settings, bool isOn)
    {
        settings.PolishWithModel = isOn;
        settings.ChoosePolishOfflineTakes(isOn);
    }

    /// <summary>The row's copy. There is no on-device model on Windows, so the words are always tidied online.</summary>
    public static string Detail(bool hasModel)
    {
        var needsModelNote = hasModel ? "" : " Demande une clé d’IA (Paramètres → Fournisseurs IA).";
        return "Ajoute la ponctuation et corrige les nombres. Vos mots sont envoyés en ligne pour être mis au propre, ils apparaissent quand vous relâchez. Désactivé : les mots s’écrivent directement pendant que vous parlez." + needsModelNote;
    }
}

public static class WordsPageSentences
{
    /// <summary>Where a take's voice and words go, as the Your words page shows it.</summary>
    public static string EngineSentenceInSentenceCase(DictationSettings settings, bool hasPolisher)
    {
        var history = settings.Incognito ? "Navigation privée : rien n’est enregistré." : "Votre historique reste sur ce PC.";
        if (!settings.Engine.IsOnDevice()) return settings.Engine.AudioDestinationSentence() + " " + history;
        if (DictationEngineResolver.WantsModelPolish(settings) && hasPolisher)
            return "Votre voix reste sur ce PC ; les mots passent par un modèle pour être mis au propre. " + history;
        return settings.Incognito ? "Votre voix reste sur ce PC, et rien n’est enregistré." : "Votre voix et votre historique restent sur ce PC.";
    }

    /// <summary>The same, lower case (the rule the Mac's tests pin down).</summary>
    public static string EngineSentence(DictationSettings settings, bool hasPolisher) =>
        EngineSentenceInSentenceCase(settings, hasPolisher).ToLower(CultureInfo.InvariantCulture);

    private static readonly (string Lowercase, string Proper)[] ProperNames =
    [
        ("openclicky", "OpenClicky"), ("openai", "OpenAI"), ("assemblyai", "AssemblyAI"), ("sarvam", "Sarvam"), ("pc", "PC"), ("windows", "Windows"),
    ];

    /// <summary>
    /// The resolver's reasons are written in lower case ("needs your sarvam key") for the orb; this
    /// page writes sentences, so the first letter and the product names get their capitals.
    /// </summary>
    public static string SentenceCased(string lowercaseSentence)
    {
        var sentence = lowercaseSentence;
        foreach (var (lowercase, proper) in ProperNames)
        {
            sentence = Regex.Replace(sentence, $@"\b{lowercase}\b", proper);
        }
        return sentence.Length == 0 ? sentence : char.ToUpper(sentence[0], CultureInfo.CurrentCulture) + sentence[1..];
    }

    /// <summary>"1 mot" / "12 mots": what the try-it box counts (French: 0 and 1 are singular).</summary>
    public static string WordCount(string text)
    {
        var count = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return Plural(count, "mot");
    }

    /// <summary>"1 dictée" / "12 dictées": the unit is a French singular noun; 0 and 1 stay singular, a plural adds an s (not after s, x or z).</summary>
    public static string Plural(int count, string unit)
    {
        if (count is 0 or 1) return $"{count} {unit}";
        var plural = unit.EndsWith('s') || unit.EndsWith('x') || unit.EndsWith('z') ? unit : unit + "s";
        return $"{count.ToString("N0", CultureInfo.CurrentCulture)} {plural}";
    }

    /// <summary>"Impossible de terminer : pas de clé", or "Impossible de terminer".</summary>
    public static string FailureLine(TakeRecord take)
    {
        var reason = take.FailureReason?.Trim();
        return string.IsNullOrEmpty(reason) ? "Impossible de terminer" : $"Impossible de terminer : {reason}";
    }

    /// <summary>The take's detail line: "13 Oct 2026, 3:04 PM · 4 s · sarvam · Pasted".</summary>
    public static string TakeDetailLine(TakeRecord take, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var parts = new List<string> { take.CreatedAt.LocalDateTime.ToString("d MMM yyyy, t", culture) };
        if (take.DurationSeconds > 0) parts.Add($"{Math.Round(take.DurationSeconds).ToString(CultureInfo.InvariantCulture)} s");
        if (!string.IsNullOrEmpty(take.Engine)) parts.Add(take.Engine);
        switch (take.PasteOutcome)
        {
            case TakePasteOutcome.Verified: parts.Add("Collé"); break;
            case TakePasteOutcome.Posted: parts.Add("Collé (non confirmé)"); break;
            case TakePasteOutcome.LeftInOrb: parts.Add("Laissé dans l’orbe"); break;
            case TakePasteOutcome.LeftOnPasteboard: parts.Add("Copié dans le presse-papiers"); break;
        }
        return string.Join(" · ", parts);
    }

    public sealed record DayGroup(string Title, DateTime Day, IReadOnlyList<TakeRecord> Takes);

    /// <summary>Takes a section per day, newest day first: "Aujourd’hui", "Hier", else "Lundi 12 oct." (in the current culture).</summary>
    public static IReadOnlyList<DayGroup> GroupedByDay(IEnumerable<TakeRecord> takes, DateTime? today = null, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var todayDate = (today ?? DateTime.Now).Date;
        return takes
            .GroupBy(take => take.CreatedAt.LocalDateTime.Date)
            .OrderByDescending(group => group.Key)
            .Select(group =>
            {
                var title = group.Key == todayDate ? "Aujourd’hui"
                    : group.Key == todayDate.AddDays(-1) ? "Hier"
                    : CapitalizedFirstLetter(group.Key.ToString("dddd d MMM", culture), culture);
                return new DayGroup(title, group.Key, group.ToList());
            })
            .ToList();
    }

    private static string CapitalizedFirstLetter(string text, CultureInfo culture) =>
        text.Length == 0 ? text : char.ToUpper(text[0], culture) + text[1..];

    /// <summary>When and where an answer's source take was said: "3:04 PM · Outlook", with the date before yesterday.</summary>
    public static string SourceLabel(TakeRecord take, string? appName, DateTime? today = null, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var todayDate = (today ?? DateTime.Now).Date;
        var created = take.CreatedAt.LocalDateTime;
        var timeText = created.ToString("t", culture);
        var when = created.Date >= todayDate.AddDays(-1) ? timeText : created.ToString("d MMM", culture) + " " + timeText;
        return appName is null ? when : $"{when} · {appName}";
    }
}

/// <summary>A provider a key can be saved for (Fournisseurs IA): where it lives in shell.json and how its row reads.</summary>
public enum ProviderKey
{
    OpenAI, Anthropic, OpenRouter, Gemini, Groq, Mistral, Xai, Sarvam, ElevenLabs, GoogleCloud, AmazonPolly, Spotify,
}

public static class ProviderKeys
{
    public static IReadOnlyList<ProviderKey> AllCases { get; } = Enum.GetValues<ProviderKey>();

    public static string Title(this ProviderKey provider) => provider switch
    {
        ProviderKey.OpenAI => "OpenAI",
        ProviderKey.Anthropic => "Anthropic (Claude)",
        ProviderKey.OpenRouter => "OpenRouter",
        ProviderKey.Gemini => "Google Gemini",
        ProviderKey.Groq => "Groq",
        ProviderKey.Mistral => "Mistral",
        ProviderKey.Xai => "xAI (Grok)",
        ProviderKey.Sarvam => "Sarvam",
        ProviderKey.ElevenLabs => "ElevenLabs",
        ProviderKey.GoogleCloud => "Voix Google Cloud",
        ProviderKey.AmazonPolly => "Amazon Polly",
        _ => "Spotify",
    };

    public static string Detail(this ProviderKey provider) => provider switch
    {
        ProviderKey.OpenAI => "Réponses, voix rapide et mains libres.",
        ProviderKey.Anthropic => "Claude répond à vos questions sur l’écran.",
        ProviderKey.OpenRouter => "Une seule clé pour Claude, GPT, Gemini, Llama et d’autres.",
        ProviderKey.Gemini => "Réponses et voix. Depuis Google AI Studio.",
        ProviderKey.Groq => "Réponses très rapides sur des modèles ouverts.",
        ProviderKey.Mistral => "Les modèles de Mistral.",
        ProviderKey.Xai => "Grok, de xAI.",
        ProviderKey.Sarvam => "Lit les réponses d’une voix naturelle (Bulbul), et fournit le moteur de dictée Sarvam pour les langues indiennes.",
        ProviderKey.ElevenLabs => "Lit les réponses avec une voix ElevenLabs, sur votre propre compte ElevenLabs.",
        ProviderKey.GoogleCloud => "Lit les réponses. Demande une clé d’API Google Cloud avec l’API Text-to-Speech activée ; une clé AI Studio ne convient pas.",
        ProviderKey.AmazonPolly => "Lit les réponses avec les voix neuronales d’Amazon. Collez identifiant de clé:clé secrète, puis :région si ce n’est pas us-east-1.",
        _ => "Trouve le morceau demandé. Collez identifiant client:secret client depuis developer.spotify.com ; sans clé, une recherche simple est utilisée.",
    };

    public static string Placeholder(this ProviderKey provider) => provider switch
    {
        ProviderKey.OpenAI => "sk-…",
        ProviderKey.Anthropic => "sk-ant-…",
        ProviderKey.OpenRouter => "sk-or-…",
        ProviderKey.Gemini => "AIza…",
        ProviderKey.Groq => "gsk_…",
        ProviderKey.Mistral => "Clé Mistral",
        ProviderKey.Xai => "xai-…",
        ProviderKey.Sarvam => "Clé Sarvam",
        ProviderKey.ElevenLabs => "sk_…",
        ProviderKey.GoogleCloud => "AIza…",
        ProviderKey.AmazonPolly => "AKIA…:secret",
        _ => "id:secret",
    };

    public static string? StoredKey(this ProviderKey provider, OpenClickyShellSettings shell) => provider switch
    {
        ProviderKey.OpenAI => shell.OpenaiApiKey,
        ProviderKey.Anthropic => shell.AnthropicApiKey,
        ProviderKey.OpenRouter => shell.OpenRouterApiKey,
        ProviderKey.Gemini => shell.GeminiApiKey,
        ProviderKey.Groq => shell.GroqApiKey,
        ProviderKey.Mistral => shell.MistralApiKey,
        ProviderKey.Xai => shell.XaiApiKey,
        ProviderKey.Sarvam => shell.SarvamKey,
        ProviderKey.ElevenLabs => shell.ElevenLabsApiKey,
        ProviderKey.GoogleCloud => shell.GoogleCloudApiKey,
        ProviderKey.AmazonPolly => shell.AmazonPollyCredentials,
        _ => shell.SpotifyCredentials,
    };

    public static void Store(this ProviderKey provider, OpenClickyShellSettings shell, string? key)
    {
        switch (provider)
        {
            case ProviderKey.OpenAI: shell.OpenaiApiKey = key; break;
            case ProviderKey.Anthropic: shell.AnthropicApiKey = key; break;
            case ProviderKey.OpenRouter: shell.OpenRouterApiKey = key; break;
            case ProviderKey.Gemini: shell.GeminiApiKey = key; break;
            case ProviderKey.Groq: shell.GroqApiKey = key; break;
            case ProviderKey.Mistral: shell.MistralApiKey = key; break;
            case ProviderKey.Xai: shell.XaiApiKey = key; break;
            case ProviderKey.Sarvam: shell.SarvamKey = key; break;
            case ProviderKey.ElevenLabs: shell.ElevenLabsApiKey = key; break;
            case ProviderKey.GoogleCloud: shell.GoogleCloudApiKey = key; break;
            case ProviderKey.AmazonPolly: shell.AmazonPollyCredentials = key; break;
            default: shell.SpotifyCredentials = key; break;
        }
    }

    /// <summary>The saved key, trimmed; null when none.</summary>
    public static string? SavedKey(this ProviderKey provider, OpenClickyShellSettings shell)
    {
        var key = provider.StoredKey(shell)?.Trim();
        return string.IsNullOrEmpty(key) ? null : key;
    }

    /// <summary>"••••abcd": the last four characters only.</summary>
    public static string Masked(string key) => "••••" + (key.Length <= 4 ? key : key[^4..]);

    /// <summary>The source this key answers questions as; the voice-only keys answer nothing.</summary>
    public static AnswerSource? AnswerSource(this ProviderKey provider) => provider switch
    {
        ProviderKey.OpenAI => Providers.AnswerSource.OpenAI,
        ProviderKey.Anthropic => Providers.AnswerSource.Anthropic,
        ProviderKey.OpenRouter => Providers.AnswerSource.OpenRouter,
        ProviderKey.Gemini => Providers.AnswerSource.Gemini,
        ProviderKey.Groq => Providers.AnswerSource.Groq,
        ProviderKey.Mistral => Providers.AnswerSource.Mistral,
        ProviderKey.Xai => Providers.AnswerSource.Xai,
        _ => null,
    };

    /// <summary>The voice this key speaks answers in (SpeechVoiceChoice raw value), for its Test button.</summary>
    public static string? SpeechVoiceId(this ProviderKey provider) => provider switch
    {
        ProviderKey.Sarvam => "sarvam",
        ProviderKey.ElevenLabs => "elevenlabs",
        ProviderKey.GoogleCloud => "google",
        ProviderKey.AmazonPolly => "polly",
        _ => null,
    };

    /// <summary>The providers the "Add a key" menu offers: those without a key; Sarvam only in India.</summary>
    public static IReadOnlyList<ProviderKey> Unsaved(OpenClickyShellSettings shell, AppRegion region) =>
        AllCases.Where(provider => provider.SavedKey(shell) is null && (provider != ProviderKey.Sarvam || region.OffersIndianOptions())).ToList();

    public static IReadOnlyList<ProviderKey> Saved(OpenClickyShellSettings shell) =>
        AllCases.Where(provider => provider.SavedKey(shell) is not null).ToList();
}

public static class PlanSubscription
{
    public static string GetItUrl(AnswerSource plan) =>
        plan == AnswerSource.ClaudeCodePlan ? "https://claude.com/product/claude-code" : "https://developers.openai.com/codex/cli";

    /// <summary>The plan row's copy (PlanSubscriptionRow.detail); null status is still checking.</summary>
    public static string Detail(AnswerSource plan, PlanCliStatus? status, bool isOn)
    {
        var command = plan == AnswerSource.ClaudeCodePlan ? "claude" : "codex login";
        return status switch
        {
            null => "Vérification…",
            PlanCliStatus.NotInstalled => plan == AnswerSource.ClaudeCodePlan ? "Claude Code n’est pas installé sur ce PC." : "Codex n’est pas installé sur ce PC.",
            PlanCliStatus.InstalledSignedOut => $"Installé, mais non connecté. Lancez « {command} » dans un terminal et connectez-vous.",
            _ => isOn ? "Connecté. Répond avec votre abonnement quand il est choisi (Paramètres → Assistant)." : "Connecté. Activez pour répondre avec votre abonnement.",
        };
    }

    public static bool IsOn(AnswerSource plan, OpenClickyShellSettings shell) =>
        plan == AnswerSource.ClaudeCodePlan ? shell.UseClaudeCodePlan == true : shell.UseCodexPlan == true;
}

public static class AccountRows
{
    /// <summary>"Now: …" under "Answers come from": who answers a Claude-lane question with these credentials.</summary>
    public static string NowAnswering(ProviderCredentials credentials)
    {
        var route = ProviderRouter.Route(ProviderCapability.Claude, credentials);
        return route.Kind switch
        {
            ProviderRouteKind.AnthropicDirect => AnswerSource.Anthropic.DisplayName(),
            ProviderRouteKind.Backend => AnswerSource.OpenClickyAccount.DisplayName(),
            ProviderRouteKind.AnswerProvider => route.Source!.Value.DisplayName(),
            ProviderRouteKind.OpenAIDirect => AnswerSource.OpenAI.DisplayName(),
            _ => "rien n’est encore configuré",
        };
    }

    /// <summary>The "OpenAI and AssemblyAI" row's copy and badge.</summary>
    public static (string Detail, string Badge) BackendEngineUsage(bool usesOwnKeys, bool hasAccountToken)
    {
        if (usesOwnKeys)
        {
            return (hasAccountToken
                ? "OpenAI fonctionne directement avec votre propre clé, sans décompte. AssemblyAI passe par votre compte."
                : "OpenAI fonctionne directement avec votre propre clé, sans décompte. AssemblyAI demande un compte.", "Votre clé");
        }
        return hasAccountToken
            ? ("Par le service hérité d’OpenClicky, décompté de votre quota gratuit.", "Quota")
            : ("Par le service hérité d’OpenClicky. Demande un compte ou votre propre clé OpenAI.", "Compte requis");
    }

    /// <summary>What the "Free allowance" row shows.</summary>
    public sealed record PlanSummaryState(string Trailing, string? Caption, double? FractionUsed, string? Details);

    public static PlanSummaryState PlanSummary(BillingSummary? summary, string? errorText, bool usesOwnKeys, bool hasAccountToken)
    {
        if (summary is not null)
        {
            if (summary.Byok) return new("Vos clés", "Rien n’est décompté : chaque requête utilise votre propre clé.", null, null);
            if (!summary.IsMetered) return new("Sans décompte", "Ce serveur ne décompte rien : chaque requête passe sans quota.", null, null);
            if (summary.IsSwitchedOff) return new("En pause", BillingSummary.SwitchedOffMessage, null, null);
            var fraction = Math.Clamp(summary.FractionUsed, 0, 1);
            return new($"{(int)Math.Round(summary.FractionUsed * 100, MidpointRounding.AwayFromZero)} % utilisés", null, fraction, summary.UsageDetails());
        }
        if (usesOwnKeys) return new("Vos clés", "Aucun compte nécessaire : vos clés de shell.json vont directement à OpenAI et Anthropic, et rien n’est décompté.", null, null);
        // No sign-in, so there is no allowance to fetch (waiting for a summary said Loading… forever).
        if (!hasAccountToken) return new("Connectez-vous pour voir l’utilisation", null, 0, null);
        return new(errorText ?? "Chargement…", null, null, null);
    }

    /// <summary>"prasanth" for a signed-in address, else the first name and the last initial ("Prasanth S."), else "Vous".</summary>
    public static string AccountName(string? email, string? fullUserName)
    {
        if (email is not null) return email.Split('@')[0];
        var nameParts = (fullUserName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (nameParts.Length == 0) return "Vous";
        if (nameParts.Length > 1) return $"{nameParts[0]} {char.ToUpper(nameParts[^1][0], CultureInfo.CurrentCulture)}.";
        return nameParts[0];
    }

    public static string AccountInitial(string accountName) =>
        accountName.Length == 0 ? "?" : accountName[..1].ToUpper(CultureInfo.CurrentCulture);

    /// <summary>The sidebar foot's second line.</summary>
    public static string AccountStanding(bool isSignedInWithEmail, bool isGuestWithoutEmail) =>
        isSignedInWithEmail ? "Connecté" : isGuestWithoutEmail ? "Essai gratuit" : "Personnel · sans compte";

    /// <summary>"••••abcd", or "Aucun" with no token.</summary>
    public static string MaskedToken(string? token) => token is null ? "Aucun" : ProviderKeys.Masked(token);
}

public static class EmailAccountFormRules
{
    /// <summary>Something before an @ and a dot after it.</summary>
    public static bool CanSubmitEmail(string raw)
    {
        var email = raw.Trim();
        var at = email.IndexOf('@');
        if (at <= 0) return false;
        return email[(at + 1)..].Contains('.');
    }

    /// <summary>Exactly six digits, spaces ignored.</summary>
    public static bool CanSubmitCode(string raw)
    {
        var digits = new string(raw.Where(character => !char.IsWhiteSpace(character)).ToArray());
        return digits.Length == 6 && digits.All(char.IsAsciiDigit);
    }
}

/// <summary>
/// Holds the one sign-up or sign-in a form runs at a time. Start refuses while one is running and
/// says so synchronously, before the work has had a chance to run a single line.
/// </summary>
public sealed class AccountWorkSlot
{
    private CancellationTokenSource? cancellation;

    public bool IsRunning { get; private set; }

    public bool Start(Func<CancellationToken, Task> work)
    {
        if (IsRunning) return false;
        IsRunning = true;
        var source = new CancellationTokenSource();
        cancellation = source;
        _ = RunAsync(work, source);
        return true;
    }

    private async Task RunAsync(Func<CancellationToken, Task> work, CancellationTokenSource source)
    {
        try { await work(source.Token); }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Write($"account: work failed: {error.Message}"); }
        finally
        {
            IsRunning = false;
            if (cancellation == source) cancellation = null;
            source.Dispose();
        }
    }

    public void Cancel()
    {
        try { cancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}

/// <summary>Light or dark for a window, as the dictation Appearance setting says (System follows Windows).</summary>
public static class WindowAppearance
{
    public static bool IsDark(DictationAppearance appearance, bool systemIsDark) => appearance switch
    {
        DictationAppearance.Dark => true,
        DictationAppearance.Light => false,
        _ => systemIsDark,
    };

    /// <summary>
    /// Keeps a window light, dark or matching the system as the setting says: applied now, and again
    /// on every change of the setting (followAppearanceSetting). Dispose to stop following.
    /// </summary>
    public static IDisposable Follow(DictationSettings settings, Action<DictationAppearance> apply)
    {
        apply(settings.Appearance);
        void OnChanged(object? sender, PropertyChangedEventArgs arguments)
        {
            if (arguments.PropertyName == nameof(DictationSettings.Appearance)) apply(settings.Appearance);
        }
        settings.PropertyChanged += OnChanged;
        return new Subscription(() => settings.PropertyChanged -= OnChanged);
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? disposeAction = dispose;

        public void Dispose() => Interlocked.Exchange(ref disposeAction, null)?.Invoke();
    }
}

/// <summary>Voice words shown in Settings, in French (Mission 5, French only).</summary>
public static class VoiceSentences
{
    private static readonly Dictionary<string, string> GeminiTraits = new(StringComparer.Ordinal)
    {
        ["soft"] = "douce", ["friendly"] = "amicale", ["gravelly"] = "rocailleuse", ["smooth"] = "fluide", ["firm"] = "ferme",
        ["breezy"] = "légère", ["bright"] = "lumineuse", ["easy-going"] = "décontractée", ["informative"] = "informative",
        ["breathy"] = "soufflée", ["clear"] = "claire", ["excitable"] = "enjouée", ["mature"] = "mûre", ["upbeat"] = "entraînante",
        ["youthful"] = "jeune", ["forward"] = "directe", ["lively"] = "vive", ["knowledgeable"] = "experte", ["even"] = "posée",
        ["warm"] = "chaleureuse", ["gentle"] = "délicate", ["casual"] = "naturelle",
    };

    /// <summary>A Gemini voice's trait ("firm") in French ("ferme"); an unknown one is shown as it is.</summary>
    public static string GeminiTrait(string trait) => GeminiTraits.TryGetValue(trait, out var french) ? french : trait;

    /// <summary>Every English trait the table knows (for the tests).</summary>
    public static IReadOnlyCollection<string> KnownGeminiTraits => GeminiTraits.Keys;
}
