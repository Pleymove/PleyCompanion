// Handy's public speech-to-text catalog (@handy-computer/models, MIT, https://models.handy.computer): every model
// transcribe.cpp publishes on Hugging Face (handy-computer/*-gguf), each pinned to a commit with the SHA-256 and size
// of every quantization, plus FLEURS error rates per language and real-time factors measured by Handy. Read as data
// and converted to VoiceCatalogModel; the models need the transcribe.cpp engine (registered by Speech/Transcribe).

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Speech.Catalog;

public static class HandyCatalog
{
    public const string PackageName = "@handy-computer/models";
    public const string CatalogPath = "package/catalog.json";
    public const string EmbeddedResourceName = "PleyCompanion.HandyModels.json";
    /// <summary>The version of the copy compiled into the app (windows/catalog/handy-models.json).</summary>
    public const string EmbeddedVersion = "0.3.0";
    public const string SupportedSchema = "2";
    public const string Homepage = "https://models.handy.computer/";

    /// <summary>The Hugging Face organisation every model of this catalog lives in.</summary>
    public const string Organisation = "handy-computer";

    public sealed record Data
    {
        [JsonPropertyName("schema")] public JsonElement Schema { get; init; }
        [JsonPropertyName("transcribeCpp")] public string TranscribeCpp { get; init; } = "";
        [JsonPropertyName("methodology")] public Methodology? Methodology { get; init; }
        [JsonPropertyName("benchmarks")] public JsonElement Benchmarks { get; init; }
        [JsonPropertyName("models")] public IReadOnlyList<Model> Models { get; init; } = [];
        [JsonPropertyName("results")] public IReadOnlyDictionary<string, Results> Results { get; init; } = new Dictionary<string, Results>();
    }

    public sealed record Model
    {
        [JsonPropertyName("id")] public string Id { get; init; } = "";
        [JsonPropertyName("name")] public string Name { get; init; } = "";
        [JsonPropertyName("description")] public string Description { get; init; } = "";
        [JsonPropertyName("repository")] public string Repository { get; init; } = "";
        [JsonPropertyName("revision")] public string Revision { get; init; } = "";
        [JsonPropertyName("license")] public string License { get; init; } = "";
        [JsonPropertyName("family")] public string Family { get; init; } = "";
        [JsonPropertyName("parameters")] public string? Parameters { get; init; }
        [JsonPropertyName("languages")] public IReadOnlyList<string> Languages { get; init; } = [];
        [JsonPropertyName("capabilities")] public Capabilities Capabilities { get; init; } = new();
        [JsonPropertyName("quant")] public string Quant { get; init; } = "";
        [JsonPropertyName("role")] public string Role { get; init; } = "";
        [JsonPropertyName("curated")] public bool Curated { get; init; }
        [JsonPropertyName("minEngine")] public string? MinEngine { get; init; }
        [JsonPropertyName("files")] public IReadOnlyDictionary<string, ModelFile> Files { get; init; } = new Dictionary<string, ModelFile>();
    }

    public sealed record Capabilities
    {
        [JsonPropertyName("streaming")] public bool Streaming { get; init; }
        [JsonPropertyName("languageDetection")] public bool LanguageDetection { get; init; }
    }

    public sealed record ModelFile
    {
        [JsonPropertyName("filename")] public string Filename { get; init; } = "";
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    }

    public sealed record Results
    {
        [JsonPropertyName("accuracy")] public IReadOnlyDictionary<string, Accuracy> Accuracy { get; init; } = new Dictionary<string, Accuracy>();
        [JsonPropertyName("performance")] public IReadOnlyDictionary<string, double> Performance { get; init; } = new Dictionary<string, double>();
    }

    public sealed record Accuracy
    {
        [JsonPropertyName("error")] public double Error { get; init; }
        [JsonPropertyName("ciLower")] public double? CiLower { get; init; }
    }

    public sealed record Methodology
    {
        [JsonPropertyName("dictationSeconds")] public double DictationSeconds { get; init; } = 30;
        [JsonPropertyName("speedTradeErrorShare")] public double SpeedTradeErrorShare { get; init; } = 0.2;
        [JsonPropertyName("errorOffsetPercent")] public double ErrorOffsetPercent { get; init; } = 3;
        [JsonPropertyName("instantWaitSeconds")] public double InstantWaitSeconds { get; init; } = 1.5;
        [JsonPropertyName("streamingErrorDiscount")] public double StreamingErrorDiscount { get; init; } = 0.05;
        [JsonPropertyName("overallMaxWaitSeconds")] public double OverallMaxWaitSeconds { get; init; } = 5;
        [JsonPropertyName("maxLanguageErrorPercent")] public double MaxLanguageErrorPercent { get; init; } = 20;
        [JsonPropertyName("fastCpuMaxWaitSeconds")] public double FastCpuMaxWaitSeconds { get; init; } = 4;
        [JsonPropertyName("accurateMaxWaitSeconds")] public double AccurateMaxWaitSeconds { get; init; } = 10;
    }

    /// <summary>The benchmark machine Handy names in catalog.json (benchmarks.speed), for the « matériel » of each mesure.</summary>
    public const string BenchmarkMachine = "AMD Ryzen 7 PRO 4750U";

    public static Data? Parse(byte[] json)
    {
        try
        {
            var data = JsonSerializer.Deserialize<Data>(json);
            if (data is null || data.Schema.ValueKind != JsonValueKind.Number || data.Schema.GetRawText() != SupportedSchema) return null;
            return data;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    public static byte[] ReadEmbedded()
    {
        using var stream = typeof(HandyCatalog).Assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException("Catalogue Handy absent de l’application.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // MARK: Ids

    /// <summary>"Voxtral-Mini-4B-Realtime-2602" → "voxtral-mini-4b-realtime-2602-gguf" (never clashes with a built-in sherpa id).</summary>
    public static string ModelId(string handyId) => Slug(handyId) + "-gguf";

    /// <summary>The runnable id of one quantization, written to shell.json: "voxtral-mini-4b-realtime-2602-gguf--q5-k-m".</summary>
    public static string VariantId(string modelId, string quant) => modelId + "--" + Slug(quant);

    /// <summary>Splits a runnable id into the model id and the variant slug (null when it names no variant).</summary>
    public static (string ModelId, string? Variant) SplitVariantId(string id)
    {
        var cut = id.IndexOf("--", StringComparison.Ordinal);
        return cut < 0 ? (id, null) : (id[..cut], id[(cut + 2)..]);
    }

    /// <summary>One folder per variant ("transcribe-voxtral-mini-4b-realtime-2602-gguf--q5-k-m"): removing one never touches another.</summary>
    public static string StorageFolder(string variantId) => "transcribe-" + variantId;

    public static string Slug(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            var keep = char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c);
            if (keep) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
        }
        return builder.ToString().Trim('-');
    }

    // MARK: Conversion

    /// <summary>Every speech-to-text model of the catalog as an entry (language detectors, VAD and diarizers are left out).</summary>
    public static IReadOnlyList<VoiceCatalogModel> ToEntries(Data data, string version)
    {
        var entries = new List<VoiceCatalogModel>();
        foreach (var model in data.Models)
        {
            if (model.Role != "asr") continue;
            if (ToEntry(model, data.Results.GetValueOrDefault(model.Id), data.TranscribeCpp, version) is { } entry) entries.Add(entry);
        }
        return entries;
    }

    public static VoiceCatalogModel? ToEntry(Model model, Results? results, string engineRelease, string version)
    {
        if (string.IsNullOrWhiteSpace(model.Id) || model.Files.Count == 0) return null;
        var id = ModelId(model.Id);
        var repository = model.Repository;
        var sourceOk = repository.StartsWith(Organisation + "/", StringComparison.Ordinal) && repository.Count(c => c == '/') == 1
            && model.Revision.Length == 40 && model.Revision.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
        var variants = model.Files
            .Where(pair => BuiltInEngines.SafeName(pair.Value.Filename) && pair.Value.Filename.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
                && pair.Value.Size is > 0 and <= VoiceCatalogValidator.MaxFileBytes)
            .Select(pair => new VoiceModelVariant
            {
                Name = pair.Key,
                File = new VoiceModelFile
                {
                    Path = pair.Value.Filename,
                    Url = $"https://huggingface.co/{repository}/resolve/{model.Revision}/{pair.Value.Filename}",
                    Sha256 = pair.Value.Sha256.ToLowerInvariant(),
                    Bytes = pair.Value.Size,
                },
            })
            .OrderBy(variant => variant.File.Bytes)
            .ToList();
        var reference = variants.FirstOrDefault(variant => variant.Name == model.Quant) ?? variants.LastOrDefault();
        var chosen = DefaultVariant(variants, reference);
        var license = License(model.License, repository);
        var big = (reference?.File.Bytes ?? 0) > 10_000_000_000;
        var performance = results?.Performance ?? new Dictionary<string, double>();
        var tier = license.CommercialUse != CommercialUse.Allowed ? VoiceModelTier.Restricted
            : big ? VoiceModelTier.Experimental
            : VoiceModelTier.Catalog;
        var languages = model.Languages.Where(code => code.Length is > 0 and <= 8 && code.All(char.IsAsciiLetterLower)).Distinct().ToList();
        var realtime = performance.GetValueOrDefault("cpu") >= 1 ? "cpu" : performance.GetValueOrDefault("accelerated") >= 1 ? "gpu" : null;
        // Voxtral Realtime est le modèle recommandé par PleyCompanion, en Q4_K_M (RecommendedDictation, décision du 4 décembre).
        return RecommendedDictation.Promote(new VoiceCatalogModel
        {
            Id = id,
            Kind = VoiceModelKind.Stt,
            Name = model.Name.Length > 0 ? model.Name : model.Id,
            Detail = string.Join(" · ", new[] { model.Parameters is { Length: > 0 } p ? p + " de paramètres" : null, "GGUF", "transcribe.cpp" }.Where(part => part is not null)),
            Publisher = "Handy (handy-computer)",
            Engine = InferenceEngineRegistry.TranscribeCpp,
            MinEngineVersion = model.MinEngine ?? engineRelease,
            Tier = tier,
            Languages = languages,
            LanguagesLabel = LanguagesLabel(languages, model.Capabilities.LanguageDetection),
            Streaming = model.Capabilities.Streaming ? VoiceStreaming.Native : VoiceStreaming.None,
            Hardware = new VoiceModelHardware
            {
                Cpu = true,
                Gpu = ["vulkan"],
                Realtime = realtime,
            },
            License = license,
            Homepage = $"https://huggingface.co/{repository}",
            Download = chosen is null || !sourceOk ? null : new VoiceModelDownload
            {
                Format = VoiceModelDownload.PlainFiles,
                StorageFolder = StorageFolder(VariantId(id, chosen.Name)),
                Files = [chosen.File],
            },
            Blocked = !sourceOk ? "Source du modèle non vérifiable." : chosen is null ? "Aucun fichier GGUF publié." : null,
            EngineOptions = new Dictionary<string, string> { ["family"] = SafeOption(model.Family), ["quant"] = SafeOption(chosen?.Name ?? model.Quant) },
            Variants = sourceOk ? variants : null,
            Benchmarks = Benchmarks(model, results, engineRelease, version),
            Notice = big ? "Matériel puissant : ce modèle demande beaucoup de mémoire. Les poids seuls ne représentent pas toute la mémoire nécessaire." : null,
            Origin = VoiceCatalogModel.Origins.Handy,
            Curated = model.Curated,
        });
    }

    /// <summary>
    /// The file offered first: Q4_K_M for the very large models (over 10 GB at the benchmarked quant), Q5_K_M above
    /// 2.5 GB, else the quant Handy benchmarks (keeps the measured accuracy).
    /// </summary>
    public static VoiceModelVariant? DefaultVariant(IReadOnlyList<VoiceModelVariant> variants, VoiceModelVariant? reference)
    {
        if (reference is null) return null;
        string? preferred = reference.File.Bytes > 10_000_000_000 ? "Q4_K_M" : reference.File.Bytes > 2_500_000_000 ? "Q5_K_M" : null;
        return preferred is not null && variants.FirstOrDefault(variant => variant.Name == preferred) is { } lighter ? lighter : reference;
    }

    private static IReadOnlyList<VoiceModelBenchmark> Benchmarks(Model model, Results? results, string engineRelease, string version)
    {
        if (results is null) return [];
        var source = $"https://www.npmjs.com/package/{PackageName}/v/{version}";
        var conditions = $"Mesuré par Handy en {model.Quant}, transcribe.cpp {engineRelease}, FLEURS (test)";
        var list = new List<VoiceModelBenchmark>();
        foreach (var language in new[] { "fr", "en" })
        {
            if (results.Accuracy.GetValueOrDefault(language) is not { } accuracy || accuracy.Error <= 0) continue;
            list.Add(new VoiceModelBenchmark
            {
                Metric = VoiceModelBenchmark.Metrics.Wer,
                Value = accuracy.Error,
                Language = language,
                Dataset = $"FLEURS {language} (test)",
                Hardware = "non précisé (la précision ne dépend pas du matériel)",
                Conditions = conditions + (accuracy.CiLower is { } low ? $" ; intervalle de confiance à 95 % à partir de {low.ToString(CultureInfo.InvariantCulture)} %" : ""),
                Source = source,
            });
        }
        foreach (var (tier, label) in new[] { ("cpu", "CPU"), ("accelerated", "GPU Vulkan") })
        {
            var factor = results.Performance.GetValueOrDefault(tier);
            if (factor <= 0) continue;
            list.Add(new VoiceModelBenchmark
            {
                Metric = VoiceModelBenchmark.Metrics.Rtf,
                Value = Math.Round(1 / factor, 4),
                Hardware = $"{BenchmarkMachine}, {label}",
                Conditions = $"Mesuré par Handy en {model.Quant}, transcribe.cpp {engineRelease} ; {factor.ToString("0.##", CultureInfo.InvariantCulture)} fois plus rapide que le temps réel",
                Source = source,
            });
        }
        return list;
    }

    private static VoiceModelLicense License(string spdx, string repository)
    {
        var (name, use) = spdx.ToLowerInvariant() switch
        {
            "apache-2.0" => ("Apache 2.0", CommercialUse.Allowed),
            "mit" => ("MIT", CommercialUse.Allowed),
            "cc-by-4.0" => ("CC BY 4.0", CommercialUse.Allowed),
            "cc-by-sa-4.0" => ("CC BY-SA 4.0", CommercialUse.Allowed),
            "cc0-1.0" => ("CC0", CommercialUse.Allowed),
            "cc-by-nc-4.0" => ("CC BY-NC 4.0", CommercialUse.Forbidden),
            "cc-by-nc-sa-4.0" => ("CC BY-NC-SA 4.0", CommercialUse.Forbidden),
            "" or "other" => ("Licence propre à l’éditeur", CommercialUse.Unclear),
            var other => (other, CommercialUse.Unclear),
        };
        return new VoiceModelLicense
        {
            Name = name,
            CommercialUse = use,
            Note = use == CommercialUse.Unclear ? "lisez la fiche du modèle avant un usage professionnel" : null,
            Url = $"https://huggingface.co/{repository}",
        };
    }

    private static string SafeOption(string value) => BuiltInEngines.SafeName(value) ? value : "inconnu";

    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.Ordinal)
    {
        ["fr"] = "français", ["en"] = "anglais", ["de"] = "allemand", ["es"] = "espagnol", ["it"] = "italien", ["pt"] = "portugais",
        ["nl"] = "néerlandais", ["ru"] = "russe", ["zh"] = "chinois", ["ja"] = "japonais", ["ko"] = "coréen", ["ar"] = "arabe",
        ["hi"] = "hindi", ["uk"] = "ukrainien", ["pl"] = "polonais", ["vi"] = "vietnamien",
    };

    public static string LanguagesLabel(IReadOnlyList<string> languages, bool detects)
    {
        var detection = detects ? " · détection automatique" : "";
        if (languages.Count == 0) return "Langues non précisées";
        if (languages.Count > 6)
            return (languages.Contains("fr") ? $"{languages.Count} langues, dont le français" : $"{languages.Count} langues, sans le français") + detection;
        var names = languages.Select(code => LanguageNames.GetValueOrDefault(code, code)).ToList();
        var text = string.Join(", ", names);
        return char.ToUpper(text[0], CultureInfo.GetCultureInfo("fr-FR")) + text[1..] + detection;
    }
}
