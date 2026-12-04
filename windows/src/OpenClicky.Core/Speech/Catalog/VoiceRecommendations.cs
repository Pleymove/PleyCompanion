// The five or six models recommended for French, chosen from measurements rather than by hand. Recognition follows
// Handy's published method (README of @handy-computer/models, « How the picks are made »): FLEURS error at the
// benchmarked quant, wait after a 30-second dictation, « Best » balances both, « Fast » is judged on the CPU,
// « Accurate » is the lowest error within 10 seconds. Only models this app can run and that allow professional use
// count. PleyCompanion's own recommendations come first: Voxtral Mini 4B Realtime (Pierre's choice, 4 December 2026), then
// Parakeet Ultra as the lighter alternative, each only when this PC can run it.

namespace OpenClicky.Core.Speech.Catalog;

public enum RecommendationRole
{
    /// <summary>Recommended by PleyCompanion (the preferred setup: Voxtral Mini 4B Realtime, Estelle).</summary>
    Preferred,
    /// <summary>Recommandé aussi, nettement plus léger que le premier (Parakeet Ultra à côté de Voxtral Realtime).</summary>
    Lighter,
    Best,
    Fast,
    Accurate,
}

public sealed record VoiceRecommendation(VoiceCatalogModel Model, IReadOnlyList<RecommendationRole> Roles)
{
    public string Label => string.Join(" · ", Roles.Select(RoleLabel));

    public static string RoleLabel(RecommendationRole role) => role switch
    {
        RecommendationRole.Best => "Meilleur équilibre",
        RecommendationRole.Fast => "Le plus rapide sur CPU",
        RecommendationRole.Accurate => "Le plus précis",
        RecommendationRole.Lighter => "Alternative plus légère",
        _ => "Recommandé",
    };
}

public static class VoiceRecommendations
{
    public const int MaxRecognition = 6;
    public const int MaxSynthesis = 4;
    private const double DictationSeconds = 30;

    /// <summary>The French error rate (%) an entry's sources publish, preferring FLEURS; null: « Non évalué ».</summary>
    public static VoiceModelBenchmark? FrenchError(VoiceCatalogModel model, string language = "fr") =>
        model.Benchmarks
            .Where(b => b.Metric is VoiceModelBenchmark.Metrics.Wer or VoiceModelBenchmark.Metrics.Cer && b.Language == language)
            .OrderBy(b => b.Dataset?.StartsWith("FLEURS", StringComparison.OrdinalIgnoreCase) == true ? 0 : 1)
            .FirstOrDefault();

    /// <summary>The real-time factor measured on the CPU ("CPU" in the hardware) or the GPU; null when not measured.</summary>
    public static VoiceModelBenchmark? Speed(VoiceCatalogModel model, bool gpu) =>
        model.Benchmarks.FirstOrDefault(b => b.Metric == VoiceModelBenchmark.Metrics.Rtf
            && (b.Hardware ?? "").Contains(gpu ? "GPU" : "CPU", StringComparison.Ordinal));

    /// <summary>Seconds to wait after a 30-second dictation, from a real-time factor; null when not measured.</summary>
    public static double? WaitSeconds(VoiceModelBenchmark? rtf) => rtf is { Value: > 0 } ? rtf.Value * DictationSeconds : null;

    public static IReadOnlyList<VoiceRecommendation> Recognition(IEnumerable<VoiceCatalogModel> models, Func<VoiceCatalogModel, bool> canRun,
        string language = "fr")
    {
        var all = models.Where(model => model.Kind == VoiceModelKind.Stt && model.Tier != VoiceModelTier.Candidate).ToList();
        var picks = new List<VoiceRecommendation>();
        // A recommended model this PC cannot run (no engine, too heavy) is left out: the next one, lighter, comes first.
        foreach (var preferred in all.Where(model => model.Tier == VoiceModelTier.Recommended && canRun(model)).OrderBy(model => model.Rank ?? int.MaxValue))
        {
            // Le premier est LE modèle recommandé ; un suivant deux fois plus petit au moins est présenté comme l'alternative légère.
            var lighter = picks.Count > 0 && CatalogBindings.DownloadBytes(preferred) > 0
                && CatalogBindings.DownloadBytes(preferred) * 2 <= CatalogBindings.DownloadBytes(picks[0].Model);
            picks.Add(new(preferred, [lighter ? RecommendationRole.Lighter : RecommendationRole.Preferred]));
        }

        // Handy's pool: runnable, allowed at work, measured in this language under 20 % error.
        var pool = all.Where(model => model.Origin == VoiceCatalogModel.Origins.Handy && model.License.CommercialUse == CommercialUse.Allowed
                && model.Tier != VoiceModelTier.Experimental && canRun(model) && FrenchError(model, language) is { Value: < 20 })
            .ToList();
        void Add(VoiceCatalogModel? model, RecommendationRole role)
        {
            if (model is null) return;
            var index = picks.FindIndex(pick => pick.Model.Id == model.Id);
            if (index >= 0) picks[index] = picks[index] with { Roles = [.. picks[index].Roles, role] };
            else picks.Add(new(model, [role]));
        }
        double Error(VoiceCatalogModel model) => FrenchError(model, language)!.Value;
        double? GpuWait(VoiceCatalogModel model) => WaitSeconds(Speed(model, gpu: true));
        double? CpuWait(VoiceCatalogModel model) => WaitSeconds(Speed(model, gpu: false));

        var beta = Math.Log(1 / (1 - 0.2)) / Math.Log(3);
        double Score(VoiceCatalogModel model)
        {
            var accuracy = Error(model) * (model.Streaming == VoiceStreaming.Native ? 0.95 : 1);
            return Math.Log(accuracy + 3) + beta * Math.Log(Math.Max(GpuWait(model) ?? double.MaxValue / 4, 1.5));
        }
        Add(pool.Where(model => GpuWait(model) <= 5).OrderBy(Score).FirstOrDefault(), RecommendationRole.Best);
        Add(pool.Where(model => CpuWait(model) <= 4).OrderBy(Error).FirstOrDefault(), RecommendationRole.Fast);
        Add(pool.Where(model => GpuWait(model) <= 10).OrderBy(Error).FirstOrDefault(), RecommendationRole.Accurate);
        return picks.Take(MaxRecognition).ToList();
    }

    public static IReadOnlyList<VoiceRecommendation> Synthesis(IEnumerable<VoiceCatalogModel> models) =>
        models.Where(model => model.Kind == VoiceModelKind.Tts && model.Tier == VoiceModelTier.Recommended)
            .OrderBy(model => model.Rank ?? int.MaxValue)
            .Take(MaxSynthesis)
            .Select(model => new VoiceRecommendation(model, [RecommendationRole.Preferred]))
            .ToList();
}
