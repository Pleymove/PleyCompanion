// « Informations système » as the launcher shows and copies it: French labels and units, nothing personal beyond the
// PC's name (which the person sees in Windows' own « À propos »). Pure, so it is tested without Windows.

using System.Globalization;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.SystemCommands;

public static class SystemInfoText
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>The facts in display order; missing values are left out.</summary>
    public static IReadOnlyList<LauncherFact> Facts(SystemInfoSnapshot info)
    {
        var facts = new List<LauncherFact>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add(new LauncherFact(label, value.Trim()));
        }
        var windows = string.Join(' ', new[] { info.WindowsName, info.WindowsVersion }.Where(part => !string.IsNullOrWhiteSpace(part)));
        Add("Windows", windows.Length == 0 ? null : info.Build is { Length: > 0 } build ? $"{windows} (build {build})" : windows);
        Add("Nom du PC", info.ComputerName);
        Add("Processeur", info.Processor is { } cpu && info.LogicalProcessors is { } threads ? $"{cpu} · {threads} processeurs logiques" : info.Processor);
        if (info.MemoryTotalBytes is { } total)
            Add("Mémoire", info.MemoryAvailableBytes is { } free ? $"{Size(total)} · {Size(free)} disponibles" : Size(total));
        if (info.SystemDriveTotalBytes is { } diskTotal)
            Add($"Disque {info.SystemDrive ?? "système"}", info.SystemDriveFreeBytes is { } diskFree
                ? $"{Size(diskFree)} libres sur {Size(diskTotal)}" : Size(diskTotal));
        if (info.Uptime is { } uptime) Add("Allumé depuis", Duration(uptime));
        if (info.Screens is { } screens) Add("Écrans", screens.ToString(French));
        Add("PleyCompanion", info.AppVersion);
        return facts;
    }

    /// <summary>The text copied by « Copier les informations »: one « Label : valeur » line per fact.</summary>
    public static string Text(SystemInfoSnapshot info) =>
        string.Join(Environment.NewLine, Facts(info).Select(fact => $"{fact.Label} : {fact.Value}"));

    public static LauncherPreview Preview(SystemInfoSnapshot info) => new() { Title = "Informations système", Facts = Facts(info) };

    /// <summary>« 15,8 Go », « 512 Mo », « 980 o ».</summary>
    public static string Size(long bytes)
    {
        if (bytes < 1024) return $"{Math.Max(0, bytes)} o";
        string[] units = ["Ko", "Mo", "Go", "To"];
        double value = bytes;
        var unit = -1;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return value.ToString(value >= 100 ? "0" : "0.#", French) + " " + units[unit];
    }

    /// <summary>« 3 j 4 h », « 5 h 12 min », « 7 min ».</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays} j {span.Hours} h";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours} h {span.Minutes} min";
        return $"{(int)span.TotalMinutes} min";
    }
}
