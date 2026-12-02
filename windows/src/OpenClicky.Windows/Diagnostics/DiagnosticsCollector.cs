// Mission 9 (0.14): everything the diagnostics page shows, gathered in one report (Core's DiagnosticReport). The
// page shows it as is, on this PC only; the export goes through DiagnosticExport, which anonymizes it and refuses to
// write anything that still looks personal. The app's own state (shortcuts, update channel) comes from the
// composition root through DiagnosticsSources and is read on the UI thread; files and processes are read on a worker.

using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Diagnostics;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Diagnostics;

/// <summary>What only the running app knows. Every member is optional; the probe passes none.</summary>
internal sealed class DiagnosticsSources
{
    /// <summary>The app's shortcuts and whether Windows accepted them (read on the UI thread).</summary>
    public Func<IReadOnlyList<DiagnosticItem>>? Shortcuts { get; init; }

    /// <summary>Update channel and state (read on the UI thread).</summary>
    public Func<IReadOnlyList<DiagnosticItem>>? Updates { get; init; }
}

internal static class DiagnosticsCollector
{
    /// <summary>Builds the report: app state on <paramref name="dispatcher"/>, the rest on a worker thread.</summary>
    public static async Task<DiagnosticReport> CollectAsync(DiagnosticsSources sources, Dispatcher? dispatcher)
    {
        IReadOnlyList<DiagnosticItem> shortcuts = [];
        IReadOnlyList<DiagnosticItem> updates = [];
        void ReadAppState()
        {
            shortcuts = Safe(sources.Shortcuts);
            updates = Safe(sources.Updates);
        }
        if (dispatcher is null || dispatcher.CheckAccess()) ReadAppState();
        else await dispatcher.InvokeAsync(ReadAppState);
        var watchdog = UiThreadWatchdog.Current is { } current ? (current.StallCount, current.WorstLatency) : ((int, TimeSpan)?)null;
        return await Task.Run(() => Build(shortcuts, updates, watchdog)).ConfigureAwait(false);
    }

    private static IReadOnlyList<DiagnosticItem> Safe(Func<IReadOnlyList<DiagnosticItem>>? read)
    {
        if (read is null) return [];
        try { return read(); }
        catch (Exception error) { return [new DiagnosticItem("Lecture impossible", error.GetType().Name, "warning")]; }
    }

    private static DiagnosticReport Build(IReadOnlyList<DiagnosticItem> shortcuts, IReadOnlyList<DiagnosticItem> updates,
        (int Stalls, TimeSpan Worst)? watchdog)
    {
        var sections = new List<DiagnosticSection>
        {
            new("versions", "Versions des composants", Versions().Concat(updates).ToList()),
            new("models", "Modèles vocaux locaux", Models()),
        };
        if (shortcuts.Count > 0) sections.Add(new("shortcuts", "Raccourcis", shortcuts));
        sections.Add(new("processes", "Processus actifs", Processes(watchdog)));
        sections.Add(new("data", "Données locales", Data()));
        var problems = DiagnosticLogDigest.RecentProblems(DiagnosticLogDigest.ReadTail(AppLog.FilePath), DiagnosticScrubContext.Current());
        return new DiagnosticReport(DateTimeOffset.Now, sections, problems);
    }

    private static IReadOnlyList<DiagnosticItem> Versions()
    {
        var assembly = typeof(DiagnosticsCollector).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString() ?? "inconnue";
        // The build metadata after « + » is a commit hash: useful, but long; keep its first 9 characters.
        if (version.IndexOf('+') is var plus and > 0 && version.Length > plus + 10) version = version[..(plus + 10)];
        var items = new List<DiagnosticItem>
        {
            new("PleyCompanion", version, "ok"),
            new(".NET", RuntimeInformation.FrameworkDescription),
            new("Windows", $"{Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})"),
            new("Processus", RuntimeInformation.ProcessArchitecture.ToString()),
            new("WebView2", WebViewVersion()),
            new("Processeurs logiques", Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        return items;
    }

    private static string WebViewVersion()
    {
        try { return Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "absent"; }
        catch (Exception error) { return $"absent ({error.GetType().Name})"; }
    }

    private static IReadOnlyList<DiagnosticItem> Models()
    {
        var items = new List<DiagnosticItem>();
        foreach (var model in VoiceModelCatalog.Recognition) items.Add(Model($"Reconnaissance · {model.Info.Name}", model.Package));
        foreach (var model in VoiceModelCatalog.Synthesis) items.Add(Model($"Voix · {model.Info.Name}", model.Package));
        return items;
    }

    private static DiagnosticItem Model(string label, VoiceModelPackage package)
    {
        if (package.IsInstalled) return new(label, $"installé · {ProcessMetrics.Megabytes(FolderSize(package.Folder))}", "ok");
        return Directory.Exists(package.Folder)
            ? new(label, "incomplet (fichiers manquants)", "warning")
            : new(label, "non installé");
    }

    private static IReadOnlyList<DiagnosticItem> Processes((int Stalls, TimeSpan Worst)? watchdog)
    {
        var items = new List<DiagnosticItem>();
        var self = ProcessMetrics.Current();
        var uptime = self.StartedAt is { } started ? DateTime.Now - started : TimeSpan.Zero;
        items.Add(new("PleyCompanion", $"PID {self.ProcessId} · actif depuis {Duration(uptime)}", "ok"));
        items.Add(new("Mémoire", $"{ProcessMetrics.Megabytes(self.WorkingSetBytes)} utilisés · {ProcessMetrics.Megabytes(self.PrivateBytes)} privés"));
        items.Add(new("Processeur", $"{self.CpuTime.TotalSeconds:0.0} s au total · {(uptime.TotalSeconds > 0 ? self.CpuTime.TotalSeconds / uptime.TotalSeconds / Environment.ProcessorCount * 100 : 0):0.00} % en moyenne"));
        items.Add(new("Ressources Windows", $"{self.Threads} fils · {self.Handles} handles · {self.GdiObjects} objets GDI · {self.UserObjects} objets USER",
            self.GdiObjects > 5000 || self.UserObjects > 5000 ? "warning" : null));
        if (watchdog is { } ui)
        {
            items.Add(new("Fil d’interface", ui.Stalls == 0
                ? $"aucun blocage · pire réponse {ui.Worst.TotalMilliseconds:0} ms"
                : $"{ui.Stalls} blocage(s) · pire réponse {ui.Worst.TotalMilliseconds:0} ms", ui.Stalls == 0 ? "ok" : "warning"));
        }
        var children = ProcessMetrics.Children();
        if (children.Count == 0) items.Add(new("Processus auxiliaires", "aucun (les voix locales démarrent à la demande)"));
        foreach (var child in children)
        {
            items.Add(new($"Auxiliaire · {HelperName(child.Name)}", $"PID {child.ProcessId} · {ProcessMetrics.Megabytes(child.WorkingSetBytes)}"));
        }
        return items;
    }

    /// <summary>The helpers are this same executable started with a flag, Pocket TTS, or WebView2.</summary>
    private static string HelperName(string processName) => processName switch
    {
        _ when processName.Equals(AppIdentity.Name, StringComparison.OrdinalIgnoreCase) => "voix ou dictée locale (Sherpa)",
        _ when processName.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) => "WebView2 (dessins)",
        _ when processName.Contains("pocket", StringComparison.OrdinalIgnoreCase) => "Pocket TTS (Estelle)",
        _ => processName,
    };

    private static IReadOnlyList<DiagnosticItem> Data()
    {
        var root = OpenClickyPaths.AppDataDirectory;
        if (!Directory.Exists(root)) return [new("Dossier de données", "pas encore créé")];
        var items = new List<DiagnosticItem> { new("Dossier de données", root) };
        long models = FolderSize(OpenClickyPaths.ModelsDirectory);
        long logs = FolderSize(OpenClickyPaths.LogsDirectory);
        long total = FolderSize(root);
        items.Add(new("Modèles", ProcessMetrics.Megabytes(models)));
        items.Add(new("Journaux", ProcessMetrics.Megabytes(logs), logs > 50L * 1024 * 1024 ? "warning" : null));
        items.Add(new("Autres données", ProcessMetrics.Megabytes(Math.Max(0, total - models - logs))));
        return items;
    }

    private static long FolderSize(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                total += file.Length;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return total;
    }

    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours} h {span.Minutes:00} min"
        : $"{span.Minutes} min {span.Seconds:00} s";
}
