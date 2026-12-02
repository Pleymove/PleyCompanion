using OpenClicky.Core.Diagnostics;
using Xunit;

namespace OpenClicky.Core.Tests.Diagnostics;

public sealed class PerformanceBenchTests
{
    [Fact]
    public void LauncherSearchRunsEveryQueryAndFindsRows()
    {
        var result = PerformanceBench.LauncherSearch(rowCount: 500, repetitions: 2);

        Assert.Equal("launcher-search", result.Name);
        Assert.Equal(16, result.Runs);
        Assert.True(result.MedianMs <= result.P95Ms && result.P95Ms <= result.MaxMs);
        Assert.Contains("500 lignes", result.Detail);
        Assert.DoesNotContain(" 0 résultats", result.Detail);
    }

    [Fact]
    public void ClipboardHistoryKeepsAtMostTheLimitAndFindsCopies()
    {
        var (add, search, kept) = PerformanceBench.ClipboardHistory(itemCount: 1_200, searchRepetitions: 2);

        Assert.Equal(1_200, add.Runs);
        Assert.Equal(OpenClicky.Core.ClipHistory.ClipHistorySettings.MaxItemsLimit, kept);
        Assert.Equal(8, search.Runs);
        Assert.DoesNotContain(" 0 lignes", search.Detail);
    }

    [Theory]
    [InlineData(0.5, 5)]
    [InlineData(0.95, 10)]
    [InlineData(1.0, 10)]
    [InlineData(0.0, 1)]
    public void PercentileUsesTheNearestRank(double fraction, double expected)
    {
        double[] sorted = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.Equal(expected, BenchResult.Percentile(sorted, fraction));
    }

    [Fact]
    public void AnEmptyMeasurementIsAllZero()
    {
        var result = BenchResult.From("vide", [], "rien");
        Assert.Equal(0, result.Runs);
        Assert.Equal(0, result.P95Ms);
    }
}
