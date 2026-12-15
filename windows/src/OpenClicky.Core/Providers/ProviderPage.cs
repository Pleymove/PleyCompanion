// What the « Fournisseurs IA » page says, kept out of the WPF view so it can be tested: the main provider and the
// backup the person may choose, who answers now, each provider's state from its last real test (never « works » just
// because a key or an executable is there), and the warning when the backup bills by use.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Providers;

/// <summary>What the last real test of a provider found.</summary>
public enum ProviderCheckState
{
    /// <summary>Set up but never tested with this key, address or plan: nothing is known about whether it answers.</summary>
    NotTested,
    Works,
    Failed,
}

/// <param name="Sentence">« Non testé », « Vérifié le 3 déc. à 10:42 · réponse en 1,2 s. » or the failure.</param>
/// <param name="Capabilities">« Texte ✓ · Vision ✓ · Streaming ✓ · Outils ✓ », only once it was tested.</param>
public sealed record ProviderStatus(ProviderCheckState State, string Sentence, string? Capabilities);

public static class ProviderPage
{
    /// <summary>The picker value for « no pick » (the main provider) or « no backup ».</summary>
    public const string AutomaticId = "auto";
    public const string NoBackupId = "none";

    public const string NotTestedSentence = "Configuré, pas encore testé : appuyez sur « Tester » pour vérifier qu’il répond vraiment.";

    /// <summary>The offered sources set up now (a key, an address, the plan switched on), in the page's order.</summary>
    public static IReadOnlyList<AnswerSource> Configured(ProviderCredentials credentials) =>
        ProviderCatalog.Offered.Where(credentials.CanAnswer).ToList();

    /// <summary>A source in a picker: its name and how it is paid for.</summary>
    public static string ChoiceTitle(AnswerSource source) => $"{source.DisplayName()} · {source.BillingLabel()}";

    /// <summary>« Automatique » then every source set up. A pick that is no longer set up stays visible, saying so.</summary>
    public static IReadOnlyList<(string Id, string Title)> MainChoices(ProviderCredentials credentials)
    {
        var options = new List<(string Id, string Title)> { (AutomaticId, "Automatique (le premier configuré)") };
        options.AddRange(Configured(credentials).Select(source => (source.Id(), ChoiceTitle(source))));
        if (credentials.PreferredAnswerSource is { } picked && options.All(option => option.Id != picked.Id()))
        {
            options.Add((picked.Id(), $"{picked.DisplayName()} ({Unavailable(picked)})"));
        }
        return options;
    }

    /// <summary>« Aucun » then every source set up but the main one. A stale backup stays visible, saying so.</summary>
    public static IReadOnlyList<(string Id, string Title)> BackupChoices(ProviderCredentials credentials)
    {
        var options = new List<(string Id, string Title)> { (NoBackupId, "Aucun") };
        options.AddRange(Configured(credentials).Where(source => source != credentials.PreferredAnswerSource)
            .Select(source => (source.Id(), ChoiceTitle(source))));
        if (credentials.FallbackAnswerSource is { } backup && options.All(option => option.Id != backup.Id()))
        {
            options.Add((backup.Id(), $"{backup.DisplayName()} ({Unavailable(backup)})"));
        }
        return options;
    }

    private static string Unavailable(AnswerSource source) => source.IsRetired() ? "masqué" : "non configuré";

    /// <summary>The shell.json value a main pick writes (null: automatic).</summary>
    public static string? StoredMain(string choiceId) => choiceId == AutomaticId ? null : choiceId;

    /// <summary>The shell.json value a backup pick writes (null: none).</summary>
    public static string? StoredBackup(string choiceId) => choiceId == NoBackupId ? null : choiceId;

    /// <summary>Said under the backup picker when the backup bills by use, so it is never a surprise.</summary>
    public static string? BackupWarning(ProviderCredentials credentials) =>
        credentials.FallbackAnswerSource is { } backup && backup.MayBillPerUse()
            ? $"{backup.DisplayName()} est facturé à l’usage. Il ne répond que si le fournisseur principal échoue avant d’avoir commencé sa réponse, et cette page l’indique."
            : null;

    /// <summary>« Répond maintenant : Mistral · API facturée à l’usage. » or why nothing can answer.</summary>
    public static string NowSentence(ProviderCredentials credentials)
    {
        var route = ProviderRouter.Route(ProviderCapability.Claude, credentials);
        if (route.AnsweringSource is not { } source) return route.UnavailableSentence ?? ProviderRouter.NeedsAnthropicKeySentence;
        var line = $"Répond maintenant : {ChoiceTitle(source)}";
        if (route.StandsInFor is { } main) line += $" (secours, car {main.DisplayName()} {Unavailable(main)})";
        return line + ".";
    }

    /// <summary>The model a source asks: its override in shell.json, else its default; a sentence when it picks for itself.</summary>
    public static string ModelSentence(AnswerSource source, OpenClickyShellSettings shell, string anthropicModel)
    {
        if (source == AnswerSource.Anthropic) return $"Modèle : {anthropicModel}";
        if (shell.AnswerModels is { } models && models.TryGetValue(source.Id(), out var picked) && !string.IsNullOrWhiteSpace(picked))
        {
            return $"Modèle : {picked}";
        }
        return source.DefaultModel() is { } model
            ? $"Modèle : {model} (par défaut)"
            : source switch
            {
                AnswerSource.CodexPlan => "Modèle : celui de Codex par défaut",
                AnswerSource.PleyLocal => LocalLlm.LocalLlmCatalog.Find(LocalLlm.LocalLlmSettings.Current.Model) is { } local
                    ? $"Modèle : {local.DisplayName}, installé sur ce PC"
                    : "Modèle : aucun installé",
                _ => "Modèle : le premier servi qui voit les images",
            };
    }

    /// <summary>The model a question to `source` asks now (null: the source picks its own), the one a test records.</summary>
    public static string? EffectiveModel(AnswerSource source, OpenClickyShellSettings shell, string anthropicModel) =>
        source == AnswerSource.Anthropic ? anthropicModel : PickedModel(source, shell) ?? source.DefaultModel();

    /// <summary>The model override for `source` in shell.json, or null.</summary>
    public static string? PickedModel(AnswerSource source, OpenClickyShellSettings shell) =>
        shell.AnswerModels is { } models && models.TryGetValue(source.Id(), out var picked) && !string.IsNullOrWhiteSpace(picked) ? picked : null;

    /// <summary>Writes (or clears, when blank) the model override for `source`.</summary>
    public static void StoreModel(OpenClickyShellSettings shell, AnswerSource source, string? model)
    {
        var cleaned = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (cleaned is null)
        {
            shell.AnswerModels?.Remove(source.Id());
            if (shell.AnswerModels is { Count: 0 }) shell.AnswerModels = null;
            return;
        }
        shell.AnswerModels ??= [];
        shell.AnswerModels[source.Id()] = cleaned;
    }

    /// <summary>
    /// The state the page shows for `source`: its last real test, if it tested what is set up now (same fingerprint).
    /// A key or an executable being there is never shown as working.
    /// </summary>
    public static ProviderStatus Status(ProviderCheck? check, string? currentFingerprint) => Status(check, currentFingerprint, check?.Model);

    /// <summary>The same, and the test must also have asked `currentModel` (the model changed: « Non testé » again).</summary>
    public static ProviderStatus Status(ProviderCheck? check, string? currentFingerprint, string? currentModel)
    {
        static string? Cleaned(string? model) => string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (check is null || currentFingerprint is null || check.Fingerprint != currentFingerprint || Cleaned(check.Model) != Cleaned(currentModel))
        {
            return new ProviderStatus(ProviderCheckState.NotTested, NotTestedSentence, null);
        }
        var when = When(check.CheckedAt);
        return check.Works
            ? new ProviderStatus(ProviderCheckState.Works, $"Vérifié {when}. {check.Message}", check.CapabilitiesLine)
            : new ProviderStatus(ProviderCheckState.Failed, $"Échec du test {when} : {check.Message}", check.CapabilitiesLine);
    }

    private static readonly string[] Months = ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];

    /// <summary>« le 3 déc. à 10:42 », in this PC's time, without depending on the installed cultures.</summary>
    public static string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return $"le {local.Day} {Months[local.Month - 1]} à {local.Hour:00}:{local.Minute:00}";
    }

    /// <summary>The tag beside a provider's name for its state.</summary>
    public static string StateTag(ProviderCheckState state) => state switch
    {
        ProviderCheckState.Works => "Vérifié",
        ProviderCheckState.Failed => "Échec",
        _ => "Non testé",
    };

    /// <summary>
    /// Shown only when an old shell.json still switches the Claude Code plan on: it no longer answers, and why.
    /// </summary>
    public static string? ClaudeCodeNotice(OpenClickyShellSettings shell) =>
        shell.UseClaudeCodePlan == true ? ProviderCatalog.ClaudeCodeRetiredNote : null;
}
