// From catalog entries to the models the runtime runs. The models the code has always known (VoiceModelCatalog:
// Parakeet, Whisper, Canary, Moonshine, Piper, Kokoro, Pocket) keep their objects; a new entry for a known engine gets
// a LocalSttModel built from its data. A downloaded new model is remembered in catalog\installed-models.json, so it
// stays usable (and listed under « Installés ») even after it leaves the published catalog.

using System.Text.Json;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech.Catalog;

public static class CatalogBindings
{
    /// <summary>A sherpa-onnx recognition entry as a runnable model (null when its data does not fit the engine).</summary>
    public static LocalSttModel? Stt(VoiceCatalogModel entry, LocalSttEngine engine)
    {
        if (entry.Kind != VoiceModelKind.Stt || entry.Download is not { Format: VoiceModelDownload.TarBz2, Archive: { } archive } download) return null;
        if (InferenceEngineRegistry.Find(entry.Engine) is not { } registered) return null;
        var files = registered.RequiredFiles(entry);
        if (files.Count == 0 || files.Any(file => !BuiltInEngines.SafeName(file))) return null;
        var modelDownload = new ModelDownload(new Uri(archive.Url), archive.Sha256.ToLowerInvariant(), archive.Bytes)
        {
            Members = download.Members,
        };
        return new LocalSttModel(Info(entry), new VoiceModelPackage(download.StorageFolder, download.ArchiveFolder, modelDownload,
            folder => LocalSttFiles.AreIn(folder, files)))
        {
            Engine = engine,
            Files = files,
            LanguageCodes = entry.Languages is { Count: > 0 } languages ? new HashSet<string>(languages, StringComparer.Ordinal) : null,
        };
    }

    /// <summary>The model manager's facts for an entry (the older cards still read VoiceModelInfo).</summary>
    public static VoiceModelInfo Info(VoiceCatalogModel entry) =>
        new(entry.Id, entry.Name, entry.Detail, entry.LanguagesLabel, SizeText.Format(entry.Download?.InstalledBytes ?? DownloadBytes(entry)))
        {
            IsRecommended = entry.Tier == VoiceModelTier.Recommended,
            License = new ModelLicense(entry.License.Name, entry.License.CommercialUse switch
            {
                CommercialUse.Allowed => ModelCommercialUse.Allowed,
                CommercialUse.Forbidden => ModelCommercialUse.NonCommercial,
                _ => ModelCommercialUse.Unclear,
            }, entry.License.Note),
        };

    public static long DownloadBytes(VoiceCatalogModel entry) =>
        entry.Download?.Archive?.Bytes ?? entry.Download?.Files?.Sum(file => file.Bytes) ?? 0;

    /// <summary>The engine the helper runs for a request about a model it does not know (null: refused).</summary>
    public static LocalSttModel? FromHelperRequest(ParakeetEngineRequest request)
    {
        if (string.IsNullOrEmpty(request.ModelId) || request.Engine is null || request.Files is not { Count: > 0 and <= 8 } files) return null;
        if (!Enum.TryParse<LocalSttEngine>(request.Engine, ignoreCase: false, out var engine) || !Enum.IsDefined(engine)) return null;
        if (files.Any(file => !BuiltInEngines.SafeName(file))) return null;
        var expected = engine switch
        {
            LocalSttEngine.Whisper => 3,
            LocalSttEngine.Canary => 3,
            LocalSttEngine.Moonshine => 5,
            LocalSttEngine.NemoTransducer => 4,
            _ => -1,
        };
        if (files.Count != expected) return null;
        var placeholder = new ModelDownload(new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/none/none.tar.bz2"), new string('0', 64), 1);
        return new LocalSttModel(new VoiceModelInfo(request.ModelId, request.ModelId, "", "", ""),
            new VoiceModelPackage("", "", placeholder, folder => LocalSttFiles.AreIn(folder, files)))
        {
            Engine = engine,
            Files = files,
            LanguageCodes = null,
        };
    }
}

/// <summary>Every model the app can run: the built-in ones, then those the catalog adds, then those installed earlier.</summary>
public static class CatalogModels
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, LocalSttModel> BoundStt = new(StringComparer.Ordinal);
    private static List<VoiceCatalogModel>? installed;

    /// <summary>catalog\installed-models.json: the entries of the new models downloaded on this PC.</summary>
    public static string InstalledRecordFile => Path.Combine(OpenClickyPaths.AppDataDirectory, "catalog", "installed-models.json");

    /// <summary>A recognition model by id: built-in first, then the current catalog, then the installed record.</summary>
    public static LocalSttModel? FindStt(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (VoiceModelCatalog.Recognition.FirstOrDefault(model => model.Info.Id == id) is { } builtIn) return builtIn;
        lock (Gate)
        {
            if (BoundStt.TryGetValue(id, out var bound)) return bound;
        }
        var entry = FindEntry(id) ?? InstalledEntries().FirstOrDefault(model => model.Id == id);
        return entry is null ? null : Bind(entry);
    }

    /// <summary>
    /// A catalog entry by id, or one quantization of it ("model-gguf--q5-k-m"): that entry with the variant's id and its
    /// one file, which is what is downloaded, installed and written to shell.json.
    /// </summary>
    public static VoiceCatalogModel? FindEntry(string? id, VoiceCatalogSnapshot? snapshot = null)
    {
        if (string.IsNullOrEmpty(id)) return null;
        snapshot ??= VoiceCatalogStore.Shared?.Current;
        if (snapshot?.Find(id) is { } direct) return direct;
        var (modelId, variant) = HandyCatalog.SplitVariantId(id);
        return variant is not null && snapshot?.Find(modelId) is { } parent ? WithVariant(parent, variant) : null;
    }

    /// <summary>The entry narrowed to one of its variants (by slug, "q5-k-m"); null when it has no such variant.</summary>
    public static VoiceCatalogModel? WithVariant(VoiceCatalogModel entry, string variantSlug)
    {
        if (entry.Download is not { } download || entry.Variants?.FirstOrDefault(v => HandyCatalog.Slug(v.Name) == variantSlug) is not { } variant) return null;
        var options = new Dictionary<string, string>(entry.EngineOptions ?? new Dictionary<string, string>(), StringComparer.Ordinal) { ["quant"] = variant.Name };
        return entry with
        {
            Id = HandyCatalog.VariantId(entry.Id, variant.Name),
            Name = $"{entry.Name} · {variant.Name}",
            Download = download with { Files = [variant.File], StorageFolder = HandyCatalog.StorageFolder(HandyCatalog.VariantId(entry.Id, variant.Name)) },
            EngineOptions = options,
        };
    }

    /// <summary>The runnable id of an entry's default file: its variant id when it has variants, else its own id.</summary>
    public static string DefaultRunnableId(VoiceCatalogModel entry) =>
        entry.Variants is { Count: > 0 } && entry.EngineOptions?.GetValueOrDefault("quant") is { } quant
            ? HandyCatalog.VariantId(entry.Id, quant) : entry.Id;

    /// <summary>The runnable model for a catalog entry of recognition (built-in object when the code knows the id).</summary>
    public static LocalSttModel? Bind(VoiceCatalogModel entry)
    {
        if (VoiceModelCatalog.Recognition.FirstOrDefault(model => model.Info.Id == entry.Id) is { } builtIn) return builtIn;
        if (InferenceEngineRegistry.Check(entry, VoiceCatalogStore.AppVersionText).Support is not (EngineSupport.Supported or EngineSupport.Unavailable)) return null;
        if (InferenceEngineRegistry.Find(entry.Engine)?.BindStt is not { } bind || bind(entry) is not { } model) return null;
        lock (Gate)
        {
            if (BoundStt.TryGetValue(entry.Id, out var existing)) return existing;
            BoundStt[entry.Id] = model;
            return model;
        }
    }

    /// <summary>The built-in recognition models, then every runnable one from the catalog and the installed record.</summary>
    public static IReadOnlyList<LocalSttModel> AllStt()
    {
        var models = new List<LocalSttModel>(VoiceModelCatalog.Recognition);
        var entries = (VoiceCatalogStore.Shared?.Current.Models ?? []).Concat(InstalledEntries());
        foreach (var entry in entries.Where(entry => entry.Kind == VoiceModelKind.Stt))
        {
            var runnable = entry.Variants is { Count: > 0 } ? FindEntry(DefaultRunnableId(entry)) ?? entry : entry;
            if (models.Any(model => model.Info.Id == runnable.Id)) continue;
            if (Bind(runnable) is { } model) models.Add(model);
        }
        return models;
    }

    // MARK: Installed record (models that must stay usable after leaving the catalog)

    public static IReadOnlyList<VoiceCatalogModel> InstalledEntries()
    {
        lock (Gate)
        {
            installed ??= ReadInstalled();
            return installed.ToList();
        }
    }

    /// <summary>Remembers a model downloaded from the catalog that the code does not know (no-op for built-in ids).</summary>
    public static void RememberInstalled(VoiceCatalogModel entry)
    {
        if (VoiceModelCatalog.Recognition.Any(model => model.Info.Id == entry.Id) || VoiceModelCatalog.Synthesis.Any(model => model.Info.Id == entry.Id)) return;
        lock (Gate)
        {
            installed ??= ReadInstalled();
            installed.RemoveAll(model => model.Id == entry.Id);
            installed.Add(entry);
            WriteInstalled(installed);
        }
    }

    /// <summary>A download finished: a new model's entry is kept so it outlives the published catalog.</summary>
    public static void OnInstalled(string id)
    {
        if (FindEntry(id) is { } entry) RememberInstalled(entry);
    }

    public static void ForgetInstalled(string id)
    {
        lock (Gate)
        {
            installed ??= ReadInstalled();
            if (installed.RemoveAll(model => model.Id == id) > 0) WriteInstalled(installed);
        }
    }

    /// <summary>Forgets what was read (tests, and after the models folder moves).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            installed = null;
            BoundStt.Clear();
        }
    }

    private static List<VoiceCatalogModel> ReadInstalled()
    {
        try
        {
            if (!File.Exists(InstalledRecordFile)) return [];
            var models = JsonSerializer.Deserialize<List<VoiceCatalogModel>>(File.ReadAllBytes(InstalledRecordFile), VoiceCatalogJson.Options) ?? [];
            // Checked again: an entry edited on disk that breaks a rule is dropped.
            return VoiceCatalogValidator.Validate(models).Accepted.ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write($"voice catalog: installed record unreadable ({error.GetType().Name})");
            return [];
        }
    }

    private static void WriteInstalled(List<VoiceCatalogModel> models)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InstalledRecordFile)!);
            var temporary = InstalledRecordFile + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(models, VoiceCatalogJson.Options));
            File.Move(temporary, InstalledRecordFile, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice catalog: installed record not written ({error.GetType().Name})");
        }
    }
}
