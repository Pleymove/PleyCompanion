// Le débit et le temps restant d’un téléchargement de modèle, pour l’étape vocale de l’accueil (0.14, mission D).
//
// Le gestionnaire de modèles ne rend que la part reçue (0 à 1) : l’étape la convertit en octets avec la taille du
// fichier et note chaque mesure. Le débit est calculé sur les dernières secondes seulement, pour suivre un changement
// de connexion ; une reprise (la part redescend ou repart d’un fichier partiel) recommence la mesure.

using System.Globalization;

namespace OpenClicky.Core.Onboarding.Voice;

public sealed class DownloadMeter
{
    /// <summary>La fenêtre de calcul du débit.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(6);
    /// <summary>Avant ce délai, le débit n’est pas affiché (trop instable).</summary>
    public static readonly TimeSpan Warmup = TimeSpan.FromSeconds(1.5);
    private const int MaxSamples = 256;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private readonly Queue<(DateTimeOffset At, long Bytes)> samples = new();

    /// <summary>Note une mesure. Une valeur plus petite que la précédente (reprise, nouvel essai) recommence le calcul.</summary>
    public void Sample(DateTimeOffset at, long bytes)
    {
        if (samples.Count > 0 && (bytes < samples.Last().Bytes || at < samples.Last().At)) samples.Clear();
        samples.Enqueue((at, bytes));
        while (samples.Count > 2 && (at - samples.Peek().At > Window || samples.Count > MaxSamples)) samples.Dequeue();
    }

    public void Reset() => samples.Clear();

    /// <summary>Octets par seconde sur la fenêtre ; null tant que la mesure est trop courte.</summary>
    public double? BytesPerSecond
    {
        get
        {
            if (samples.Count < 2) return null;
            var first = samples.Peek();
            var last = samples.Last();
            var seconds = (last.At - first.At).TotalSeconds;
            if (seconds < Warmup.TotalSeconds) return null;
            return Math.Max(0, (last.Bytes - first.Bytes) / seconds);
        }
    }

    /// <summary>Le temps restant pour <paramref name="totalBytes"/> ; null sans débit mesuré.</summary>
    public TimeSpan? Remaining(long totalBytes)
    {
        if (BytesPerSecond is not { } rate || rate < 1 || samples.Count == 0) return null;
        var left = Math.Max(0, totalBytes - samples.Last().Bytes);
        return TimeSpan.FromSeconds(left / rate);
    }

    /// <summary>« 1,2 Go sur 2,8 Go · 11,3 Mo/s · environ 3 min restantes ».</summary>
    public string Describe(long totalBytes)
    {
        var received = samples.Count > 0 ? samples.Last().Bytes : 0;
        var parts = new List<string> { $"{Size(received)} sur {Size(totalBytes)}" };
        if (BytesPerSecond is { } rate) parts.Add(Rate(rate));
        if (Remaining(totalBytes) is { } left) parts.Add(Duration(left));
        return string.Join(" · ", parts);
    }

    /// <summary>Taille décimale, comme les tailles affichées par le catalogue (« 2,83 Go », « 450 Mo »).</summary>
    public static string Size(long bytes) => bytes >= 1_000_000_000
        ? (bytes / 1e9).ToString(bytes >= 10_000_000_000 ? "0.0" : "0.00", French) + " Go"
        : Math.Round(bytes / 1e6).ToString("0", French) + " Mo";

    public static string Rate(double bytesPerSecond) => bytesPerSecond >= 1e6
        ? (bytesPerSecond / 1e6).ToString(bytesPerSecond >= 1e8 ? "0" : "0.0", French) + " Mo/s"
        : Math.Round(bytesPerSecond / 1e3).ToString("0", French) + " ko/s";

    public static string Duration(TimeSpan left) => left.TotalSeconds switch
    {
        < 60 => "moins d’une minute restante",
        < 3600 => $"environ {Math.Ceiling(left.TotalMinutes).ToString("0", French)} min restantes",
        _ => $"environ {Math.Floor(left.TotalHours).ToString("0", French)} h {left.Minutes:00} restantes",
    };
}
