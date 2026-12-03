// Who really answered the last question, for the « Fournisseurs IA » page: the source, when, and whether it was the
// backup the person chose standing in for their main source (and why). Kept in memory only: it describes this run.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Providers;

public sealed class ProviderUsage
{
    /// <summary>The app's own record, which the page reads. A connection test or a unit test uses its own instance.</summary>
    public static ProviderUsage Shared { get; } = new();

    /// <param name="StandsInFor">The main source the backup replaced; null when the main source answered.</param>
    /// <param name="MainFailure">What the main source said when it failed; null when it was simply not set up.</param>
    public sealed record Answered(AnswerSource Source, DateTimeOffset At, AnswerSource? StandsInFor, string? MainFailure);

    private readonly object gate = new();
    private Answered? last;

    /// <summary>Raised (on the answering thread) each time a question is answered; the page refreshes its line.</summary>
    public event Action<Answered>? Changed;

    public Answered? Last
    {
        get { lock (gate) return last; }
    }

    /// <summary>Notes that `route` answered. `failure` is the main source's error when the backup answered after it failed.</summary>
    public void Record(ProviderRoute route, string? failure, DateTimeOffset? at = null)
    {
        if (route.AnsweringSource is not { } source) return;
        var answered = new Answered(source, at ?? DateTimeOffset.Now, route.StandsInFor, failure);
        lock (gate) last = answered;
        if (route.StandsInFor is { } main)
        {
            AppLog.Write(failure is null
                ? $"answer: backup {source.Id()} answered because {main.Id()} is not set up"
                : $"answer: backup {source.Id()} answered because {main.Id()} failed");
        }
        Changed?.Invoke(answered);
    }

    /// <summary>The page's line: « Dernière réponse : Ollama, à 10:42 (secours : Claude a échoué). »</summary>
    public static string Sentence(Answered? answered)
    {
        if (answered is null) return "Aucune question posée depuis le démarrage de PleyCompanion.";
        var time = answered.At.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var line = $"Dernière réponse : {answered.Source.DisplayName()}, à {time}";
        if (answered.StandsInFor is { } main)
        {
            line += answered.MainFailure is null
                ? $" (secours : {main.DisplayName()} n’est pas configuré)"
                : $" (secours : {main.DisplayName()} a échoué)";
        }
        return line + ".";
    }

    /// <summary>Forgets the last answer (tests).</summary>
    public void Reset()
    {
        lock (gate) last = null;
    }
}
