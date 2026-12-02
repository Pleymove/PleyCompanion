// Statistics for resource measurements (0.13.0): memory, handles or CPU sampled over a run. A leak shows as a steady
// climb once the app has warmed up, so the trend is a least-squares slope over the samples after the warm-up, and a
// budget check says whether one measurement stays under its limit.

namespace OpenClicky.Core.Diagnostics;

/// <summary>One measurement, <see cref="Seconds"/> after the start of the run.</summary>
public readonly record struct ResourceSample(double Seconds, double Value);

/// <summary>
/// Summary of a series. <see cref="SlopePerHour"/> is the least-squares slope in units per hour; <see cref="Growth"/>
/// is the last value minus the first.
/// </summary>
public sealed record ResourceStats(int Count, double Min, double Max, double Mean, double P95, double SlopePerHour, double Growth);

public static class ResourceTrend
{
    private static readonly ResourceStats Empty = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>Statistics of <paramref name="samples"/> without the first <paramref name="warmupSamples"/>; all zero when none are left.</summary>
    public static ResourceStats Analyze(IReadOnlyList<ResourceSample> samples, int warmupSamples = 0)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var skip = Math.Max(0, warmupSamples);
        if (samples.Count <= skip) return Empty;

        var measured = samples.Skip(skip).ToArray();
        var count = measured.Length;
        var values = measured.Select(sample => sample.Value).ToArray();
        var sorted = values.OrderBy(value => value).ToArray();
        var mean = values.Average();
        var meanSeconds = measured.Average(sample => sample.Seconds);

        double covariance = 0;
        double variance = 0;
        foreach (var sample in measured)
        {
            var dx = sample.Seconds - meanSeconds;
            covariance += dx * (sample.Value - mean);
            variance += dx * dx;
        }

        var slopePerSecond = variance > 0 ? covariance / variance : 0;
        return new ResourceStats(
            count,
            sorted[0],
            sorted[^1],
            mean,
            Percentile(sorted, 0.95),
            slopePerSecond * 3600,
            values[^1] - values[0]);
    }

    /// <summary>True when the series grew by more than <paramref name="maxGrowth"/> and is still trending up.</summary>
    public static bool LooksLikeLeak(ResourceStats stats, double maxGrowth)
    {
        ArgumentNullException.ThrowIfNull(stats);
        return stats.Growth > maxGrowth && stats.SlopePerHour > 0;
    }

    /// <summary>Linear interpolation between the closest ranks of an ascending array.</summary>
    private static double Percentile(double[] sorted, double fraction)
    {
        if (sorted.Length == 1) return sorted[0];
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sorted.Length - 1);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }
}

/// <summary>A limit for one measurement, for example ("Mémoire au repos", 250, "Mo").</summary>
public sealed record ResourceBudget(string Name, double Limit, string Unit);

public sealed record BudgetResult(ResourceBudget Budget, double Measured, bool Passed);

public static class ResourceBudgets
{
    /// <summary>Passed when <paramref name="measured"/> is a number at or under the limit.</summary>
    public static BudgetResult Check(ResourceBudget budget, double measured)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return new BudgetResult(budget, measured, !double.IsNaN(measured) && measured <= budget.Limit);
    }
}
