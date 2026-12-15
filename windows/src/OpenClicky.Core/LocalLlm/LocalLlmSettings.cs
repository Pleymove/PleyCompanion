// Pley Local : les réglages de l’assistant local, dans leur propre fichier (%LOCALAPPDATA%\PleyCompanion\pley-local.json)
// pour ne rien changer à shell.json. Un fichier absent ou illisible veut dire « pas installé » ; une valeur inconnue garde
// la valeur par défaut. Les champs sont figés : package, model, idleMinutes, contextTokens, threads, offload.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.LocalLlm;

public sealed record LocalLlmSettings
{
    /// <summary>L’identifiant du paquet llama.cpp installé (« cpu-x64 », « vulkan-x64 »…).</summary>
    [JsonPropertyName("package")] public string? Package { get; init; }

    /// <summary>L’identifiant du modèle choisi dans le catalogue.</summary>
    [JsonPropertyName("model")] public string? Model { get; init; }

    /// <summary>Minutes sans question avant de libérer la mémoire (1 à 120).</summary>
    [JsonPropertyName("idleMinutes")] public int IdleMinutes { get; init; } = 5;

    [JsonPropertyName("contextTokens")] public int? ContextTokens { get; init; }

    /// <summary>Threads du processeur ; null : choisi d’après le PC.</summary>
    [JsonPropertyName("threads")] public int? Threads { get; init; }

    /// <summary>« auto » (la carte graphique quand le paquet le permet) ou « none » (processeur seul).</summary>
    [JsonPropertyName("offload")] public string? Offload { get; init; }

    /// <summary>
    /// Pour un modèle à experts (Qwen4) sur une carte graphique : la taille du cache d’experts en Mo, les experts restant
    /// en mémoire vive. Null ou 0 : llama.cpp place lui-même ce qui tient (« --fit on »). Choisi à l’installation d’après
    /// la mémoire vidéo, modifiable dans la page.
    /// </summary>
    [JsonPropertyName("moeCacheMib")] public int? MoeCacheMib { get; init; }

    public static string DefaultPath => Path.Combine(OpenClickyPaths.AppDataDirectory, "pley-local.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object CacheLock = new();
    private static LocalLlmSettings? cached;

    /// <summary>Les réglages enregistrés (lus une fois, puis gardés jusqu’au prochain enregistrement).</summary>
    public static LocalLlmSettings Current
    {
        get
        {
            lock (CacheLock) return cached ??= Load(DefaultPath);
        }
    }

    public static LocalLlmSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            var loaded = JsonSerializer.Deserialize<LocalLlmSettings>(File.ReadAllText(path)) ?? new();
            return loaded with { IdleMinutes = Math.Clamp(loaded.IdleMinutes, 1, 120) };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Write($"pley local: settings unreadable ({error.GetType().Name}), using defaults");
            return new();
        }
    }

    /// <summary>Enregistre atomiquement (fichier temporaire puis remplacement) et met à jour <see cref="Current"/>.</summary>
    public static bool Save(LocalLlmSettings settings, string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            File.Move(temporary, path, overwrite: true);
            if (path == DefaultPath)
            {
                lock (CacheLock) cached = settings;
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"pley local: settings not saved ({error.GetType().Name})");
            return false;
        }
    }

    public GpuOffload OffloadMode => string.Equals(Offload, "none", StringComparison.OrdinalIgnoreCase) ? GpuOffload.None : GpuOffload.Auto;

    /// <summary>
    /// Le plan de démarrage quand le moteur et le modèle choisis sont installés dans <paramref name="modelsFolder"/>,
    /// sinon null. <paramref name="suggestedThreads"/> sert quand aucun nombre n’a été choisi.
    /// </summary>
    public LlamaServerPlan? Plan(string modelsFolder, int suggestedThreads)
    {
        if (LlamaCppRelease.Find(Package) is not { } package || LocalLlmCatalog.Find(Model) is not { } model) return null;
        if (LlamaCppInstaller.ServerPath(package, modelsFolder) is not { } server || !model.IsInstalledIn(modelsFolder)) return null;
        var offload = package.Backend == LlamaBackend.Cpu ? GpuOffload.None : OffloadMode;
        return new LlamaServerPlan(server, model.WeightsPath(modelsFolder), model.ProjectorPath(modelsFolder), model.Id,
            Math.Clamp(ContextTokens ?? model.DefaultContextTokens ?? LocalLlmAdvisor.DefaultContextTokens, 4096, 65536),
            Math.Clamp(Threads ?? suggestedThreads, 1, 64), offload, model.SeesImages ? ImageMaxTokens : null,
            model.ServerArguments, model.MixtureOfExperts,
            model.MixtureOfExperts && offload != GpuOffload.None && MoeCacheMib is > 0 and var cache ? Math.Min(cache, 262_144) : null);
    }

    /// <summary>
    /// Les jetons d’une capture, plafonnés comme au banc (campagne 2) : la lecture d’une capture passe de 50 à 100 s à
    /// 10 à 35 s sur un processeur, et les éléments sont mieux montrés avec la liste lue par l’accessibilité et l’OCR.
    /// </summary>
    public const int ImageMaxTokens = 384;
}

/// <summary>
/// Si l’assistant local peut répondre : moteur et modèle installés. Mis à jour par l’application à chaque installation,
/// suppression ou changement de dossier des modèles, et lu par le routeur sans toucher au disque.
/// </summary>
public static class PleyLocalReadiness
{
    private static volatile bool ready;

    public static bool IsReady => ready;

    public static void Refresh(string modelsFolder, int suggestedThreads) =>
        ready = LocalLlmSettings.Current.Plan(modelsFolder, suggestedThreads) is not null;

    /// <summary>Pour les tests.</summary>
    public static void Set(bool value) => ready = value;
}
