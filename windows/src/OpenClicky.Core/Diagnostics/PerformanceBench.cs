// Mission 9 (0.14): the launcher and the clipboard history under load, measured the same way on every run.
// The Windows probe (--pley-smoke-robustness) runs these with thousands of rows on the CI runner and checks each
// result against a budget; the Core tests run them small, to keep the code paths honest. Everything here is in
// memory and synthetic: no file, no clipboard, no personal data.

using System.Diagnostics;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Diagnostics;

/// <summary>One measured operation: how many times it ran and how long each took.</summary>
public sealed record BenchResult(string Name, int Runs, double MedianMs, double P95Ms, double MaxMs, string Detail)
{
    public static BenchResult From(string name, IReadOnlyList<double> milliseconds, string detail)
    {
        if (milliseconds.Count == 0) return new(name, 0, 0, 0, 0, detail);
        var sorted = milliseconds.OrderBy(value => value).ToArray();
        return new(name, sorted.Length, Percentile(sorted, 0.5), Percentile(sorted, 0.95), sorted[^1], detail);
    }

    /// <summary>Nearest-rank percentile of an already sorted array.</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double fraction)
    {
        if (sorted.Count == 0) return 0;
        var rank = (int)Math.Ceiling(fraction * sorted.Count) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Count - 1)];
    }
}

public static class PerformanceBench
{
    /// <summary>Words the synthetic rows and queries are made of (French, with accents, like real titles).</summary>
    private static readonly string[] Words =
    [
        "rapport", "réunion", "facture", "été", "projet", "budget", "écran", "dessin", "note", "voix", "lanceur",
        "presse", "papiers", "fenêtre", "paramètres", "Pley", "client", "agenda", "export", "vidéo", "modèle",
        "dictée", "image", "tableau", "graphique", "contrat", "planning", "idée", "liste", "courses",
    ];

    /// <summary>
    /// <paramref name="rowCount"/> launcher rows spread over a few providers, searched with a set of typical
    /// queries (one letter, a word, two words, accents, nothing found), then ranked by use as the window does.
    /// </summary>
    public static BenchResult LauncherSearch(int rowCount, int repetitions = 5)
    {
        var registry = new LauncherProviderRegistry();
        const int providerCount = 5;
        for (var provider = 0; provider < providerCount; provider++)
        {
            registry.Register(new SyntheticProvider($"bench{provider}", provider, Rows(rowCount / providerCount, provider)));
        }
        var memory = new LauncherPersonalization(filePath: null);
        string[] queries = ["r", "ré", "rapport", "rapport réu", "ecran", "Pley no", "zzzz introuvable", "facture 12"];
        // Warm the JIT and the folding caches once, like the window does on its first keystroke.
        _ = registry.Search(new LauncherQuery("warm"));
        var timings = new List<double>();
        var found = 0;
        for (var repetition = 0; repetition < repetitions; repetition++)
        {
            foreach (var text in queries)
            {
                var watch = Stopwatch.StartNew();
                var rows = registry.Search(new LauncherQuery(text));
                var arranged = LauncherRanking.Arrange(rows, row => row.Id, row => row.Category, row => row.Title, text, memory);
                watch.Stop();
                found += arranged.Count;
                timings.Add(watch.Elapsed.TotalMilliseconds);
            }
        }
        return BenchResult.From("launcher-search", timings, $"{rowCount} lignes, {queries.Length} requêtes × {repetitions}, {found} résultats affichés");
    }

    /// <summary>
    /// A clipboard history filled to <paramref name="itemCount"/> copies (pruned to the settings' maximum as the
    /// app does), then searched through its launcher row provider with « pp » and a word.
    /// </summary>
    public static (BenchResult Add, BenchResult Search, int Kept) ClipboardHistory(int itemCount, int searchRepetitions = 20)
    {
        var start = new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
        var clock = start;
        var store = new ClipHistoryStore(new MemoryClipHistoryStorage(), () => clock);
        store.Load();
        var settings = ClipHistorySettings.Default with { MaxItems = ClipHistorySettings.MaxItemsLimit };
        var addTimings = new List<double>(itemCount);
        for (var index = 0; index < itemCount; index++)
        {
            clock = start.AddSeconds(index);
            var capture = ClipCapture.FromText($"{Sentence(index, 12)} n°{index}", "notepad.exe", "Bloc-notes");
            var watch = Stopwatch.StartNew();
            store.Add(capture, settings);
            watch.Stop();
            addTimings.Add(watch.Elapsed.TotalMilliseconds);
        }
        var provider = new ClipLauncherProvider(store, new ClipDelivery(new ClipDeliveryHost
        {
            ForegroundWindow = () => 0,
            ProcessIdOfWindow = _ => 0,
            ReadFocusedFieldAsync = _ => throw new InvalidOperationException("never delivered by the bench"),
            PutOnClipboard = _ => false,
            SendPaste = () => throw new InvalidOperationException("never delivered by the bench"),
            OwnProcessId = Environment.ProcessId,
        }), _ => { }, () => clock);
        string[] queries = ["pp", "pp rapport", "pp réunion budget", "pp zzzz"];
        var searchTimings = new List<double>();
        var shown = 0;
        _ = provider.Search(new LauncherQuery("pp")).ToList();
        for (var repetition = 0; repetition < searchRepetitions; repetition++)
        {
            foreach (var text in queries)
            {
                var watch = Stopwatch.StartNew();
                shown += provider.Search(new LauncherQuery(text)).Count();
                watch.Stop();
                searchTimings.Add(watch.Elapsed.TotalMilliseconds);
            }
        }
        return (BenchResult.From("clipboard-add", addTimings, $"{itemCount} copies ajoutées, {store.Count} gardées (maximum {settings.MaxItems})"),
            BenchResult.From("clipboard-search", searchTimings, $"{store.Count} copies, {queries.Length} requêtes × {searchRepetitions}, {shown} lignes"),
            store.Count);
    }

    private static IEnumerable<LauncherItem> Rows(int count, int provider)
    {
        var noop = new LauncherAction("Ouvrir", _ => { });
        for (var index = 0; index < count; index++)
        {
            yield return new LauncherItem($"bench{provider}:{index}", $"{Sentence(index + provider * 7, 3)} {index}",
                Sentence(index * 3 + provider, 5), "", $"Catégorie {provider}", 0, noop);
        }
    }

    private static string Sentence(int seed, int words)
    {
        var parts = new string[words];
        for (var index = 0; index < words; index++) parts[index] = Words[(seed * 31 + index * 17 + index * seed) % Words.Length];
        return string.Join(' ', parts);
    }

    /// <summary>
    /// A provider like the real ones: keeps its rows in memory and scores each one against the folded query
    /// (every word of the query must start a word of the title or subtitle).
    /// </summary>
    private sealed class SyntheticProvider(string id, int order, IEnumerable<LauncherItem> rows) : ILauncherProvider
    {
        private readonly (LauncherItem Item, string[] Words)[] index = rows
            .Select(item => (item, LauncherActions.Fold($"{item.Title} {item.Subtitle}").ToLowerInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .ToArray();

        public string Id => id;

        public int Order => order;

        public IEnumerable<LauncherItem> Search(LauncherQuery query)
        {
            var terms = LauncherActions.Fold(query.Trimmed).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0) yield break;
            foreach (var (item, words) in index)
            {
                var score = 0;
                foreach (var term in terms)
                {
                    var hit = Array.FindIndex(words, word => word.StartsWith(term, StringComparison.Ordinal));
                    if (hit < 0) { score = 0; break; }
                    score += hit == 0 ? 3 : 1;
                }
                if (score > 0) yield return item with { Score = score };
            }
        }
    }
}
