using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Core.Tests.Diagnostics;

public class ResourceTrendTests
{
    private static ResourceSample[] Series(params (double Seconds, double Value)[] points) =>
        points.Select(point => new ResourceSample(point.Seconds, point.Value)).ToArray();

    [Fact]
    public void ALinearSeriesGivesItsSlopePerHour()
    {
        // 2 MB per minute = 120 MB per hour.
        var samples = Enumerable.Range(0, 31).Select(minute => new ResourceSample(minute * 60, 200 + 2 * minute)).ToArray();
        var stats = ResourceTrend.Analyze(samples);

        Assert.Equal(31, stats.Count);
        Assert.Equal(200, stats.Min);
        Assert.Equal(260, stats.Max);
        Assert.Equal(230, stats.Mean, 9);
        Assert.Equal(120, stats.SlopePerHour, 9);
        Assert.Equal(60, stats.Growth, 9);
    }

    [Fact]
    public void WarmupSamplesAreIgnored()
    {
        // A big climb while models load, then flat.
        var samples = Series((0, 100), (10, 300), (20, 500), (30, 500), (40, 500), (50, 500));
        var stats = ResourceTrend.Analyze(samples, warmupSamples: 3);

        Assert.Equal(3, stats.Count);
        Assert.Equal(500, stats.Min);
        Assert.Equal(0, stats.SlopePerHour, 9);
        Assert.Equal(0, stats.Growth, 9);
        Assert.False(ResourceTrend.LooksLikeLeak(stats, 10));
    }

    [Fact]
    public void P95InterpolatesBetweenRanks()
    {
        // Values 1..20 in shuffled order: rank 0.95 * 19 = 18.05, between 19 and 20.
        var values = new double[] { 7, 20, 3, 15, 1, 11, 19, 5, 13, 9, 2, 18, 4, 17, 6, 16, 8, 14, 10, 12 };
        var stats = ResourceTrend.Analyze(values.Select((value, index) => new ResourceSample(index, value)).ToArray());

        Assert.Equal(19.05, stats.P95, 9);
        Assert.Equal(10.5, stats.Mean, 9);
        Assert.Equal(5, stats.Growth, 9);
    }

    [Fact]
    public void AnEmptySeriesIsAllZero()
    {
        Assert.Equal(new ResourceStats(0, 0, 0, 0, 0, 0, 0), ResourceTrend.Analyze([]));
        Assert.Equal(new ResourceStats(0, 0, 0, 0, 0, 0, 0), ResourceTrend.Analyze(Series((0, 5), (1, 6)), warmupSamples: 2));
    }

    [Fact]
    public void ASingleSampleHasNoSlope()
    {
        var stats = ResourceTrend.Analyze(Series((12, 42)));
        Assert.Equal(new ResourceStats(1, 42, 42, 42, 42, 0, 0), stats);
    }

    [Fact]
    public void ALeakGrowsBeyondTheLimitAndKeepsClimbing()
    {
        var leaking = ResourceTrend.Analyze(Series((0, 100), (600, 130), (1200, 160), (1800, 190)));
        Assert.True(ResourceTrend.LooksLikeLeak(leaking, maxGrowth: 50));
        Assert.False(ResourceTrend.LooksLikeLeak(leaking, maxGrowth: 100));

        // Growth between the ends but a falling trend overall: a spike at the end, not a leak.
        var spike = ResourceTrend.Analyze(Series((0, 100), (600, 400), (1200, 50), (1800, 40), (2400, 160)));
        Assert.True(spike.Growth > 50);
        Assert.True(spike.SlopePerHour < 0);
        Assert.False(ResourceTrend.LooksLikeLeak(spike, maxGrowth: 50));
    }

    [Fact]
    public void BudgetsPassAtOrUnderTheLimit()
    {
        var budget = new ResourceBudget("Mémoire au repos", 250, "Mo");

        Assert.True(ResourceBudgets.Check(budget, 249.5).Passed);
        Assert.True(ResourceBudgets.Check(budget, 250).Passed);
        var over = ResourceBudgets.Check(budget, 251);
        Assert.False(over.Passed);
        Assert.Equal(251, over.Measured);
        Assert.Same(budget, over.Budget);
        Assert.False(ResourceBudgets.Check(budget, double.NaN).Passed);
    }
}
