using OpenClicky.Core.Launcher;
using Xunit;

namespace OpenClicky.Core.Tests.Launcher;

public sealed class LauncherFiltersAndScoreTests
{
    [Theory]
    [InlineData("notes: budget", "notes", "budget")]
    [InlineData("  Notes:budget 2026", "notes", "budget 2026")]
    [InlineData("fen: code", "windows", "code")]
    [InlineData("fenêtres:", "windows", "")]
    [InlineData("pp: facture", "clipboard", "facture")]
    [InlineData("dessins: fusée", "drawings", "fusée")]
    [InlineData("fichiers: rapport", "files", "rapport")]
    [InlineData("conv: vacances", "conversations", "vacances")]
    public void ATypedFilterWordAndColonFilterOneSearch(string text, string id, string rest)
    {
        var (filter, remaining) = LauncherFilters.Parse(text);
        Assert.Equal(id, filter!.Id);
        Assert.Equal(rest, remaining);
    }

    [Theory]
    [InlineData("12:30")]
    [InlineData("https://exemple.fr")]
    [InlineData("rappel: demain")]
    [InlineData("mes notes: budget")]
    [InlineData("notes budget")]
    [InlineData("tout: x")]
    public void OtherColonsAreLeftAlone(string text)
    {
        var (filter, remaining) = LauncherFilters.Parse(text);
        Assert.Null(filter);
        Assert.Equal(text, remaining);
    }

    [Fact]
    public void TabMovesThroughTheFiltersAndSkipsMissingSources()
    {
        Func<LauncherFilter, bool> available = filter => LauncherFilters.IsAvailable(filter, id => id != "conversations");
        var seen = new List<string>();
        var current = LauncherFilters.All;
        for (var i = 0; i < LauncherFilters.Ordered.Count; i++)
        {
            current = LauncherFilters.Next(current, available: available);
            seen.Add(current.Id);
        }
        Assert.DoesNotContain("conversations", seen);
        Assert.Equal("apps", seen[0]);
        Assert.Contains("all", seen);
        Assert.Equal("files", LauncherFilters.Next(LauncherFilters.All, backwards: true).Id);
        Assert.Equal(LauncherFilters.All, LauncherFilters.Get("inconnu"));
    }

    [Fact]
    public void SourcesGetTheirOwnKeywordOrListingWord()
    {
        var clipboard = LauncherFilters.Get("clipboard").Sources.Single();
        Assert.Equal("pp facture", clipboard.QueryFor("facture").Trimmed);
        Assert.Equal("pp", clipboard.QueryFor("").Trimmed);
        var drawings = LauncherFilters.Get("drawings").Sources.Single();
        Assert.Equal("dessins", drawings.QueryFor(" ").Trimmed);
        Assert.Equal("fusée", drawings.QueryFor("fusée").Trimmed);
        Assert.Equal("Rechercher : presse-papiers…", LauncherFilters.Get("clipboard").Hint);
        // The conversations provider (voice assistant) lists its rows after « conv ».
        Assert.Equal("conv vacances", LauncherFilters.Get("conversations").Sources.Single().QueryFor("vacances").Trimmed);
    }

    [Fact]
    public void FilterIdsAndWordsAreUnique()
    {
        Assert.Equal(LauncherFilters.Ordered.Count, LauncherFilters.Ordered.Select(filter => filter.Id).Distinct().Count());
        var words = LauncherFilters.Ordered.SelectMany(filter => filter.Words).ToList();
        Assert.Equal(words.Count, words.Distinct().Count());
    }

    [Theory]
    [InlineData("Paramètres", "parametres", 100)]
    [InlineData("Paramètres du son", "parametres", 85)]
    [InlineData("Visual Studio Code", "code", 78)]
    [InlineData("Visual Studio Code", "vsc", 75)]
    [InlineData("Téléchargements", "chargements", 70)]
    [InlineData("Microsoft Edge", "edg", 78)]
    public void ScoreIgnoresAccentsAndPrefersWordStarts(string name, string query, int expected) =>
        Assert.Equal(expected, LauncherSearch.Score(name, query));

    [Fact]
    public void ScoreOrderIsExactThenStartThenWordThenInitialsThenAnywhere()
    {
        Assert.True(LauncherSearch.Score("Code", "code") > LauncherSearch.Score("Codex", "code"));
        Assert.True(LauncherSearch.Score("Codex", "code") > LauncherSearch.Score("Visual Studio Code", "code"));
        Assert.True(LauncherSearch.Score("Visual Studio Code", "code") > LauncherSearch.Score("Barcode", "code"));
        Assert.Equal(0, LauncherSearch.Score("Bloc-notes", "xyz"));
        Assert.Equal(90, LauncherSearch.ScoreAny("Verrouiller la session", ["lock"], "lock"));
        Assert.Equal(80, LauncherSearch.ScoreAny("Verrouiller la session", ["lock"], "loc"));
    }
}
