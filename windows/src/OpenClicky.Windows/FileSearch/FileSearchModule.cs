// The file search's Windows half: the Windows index, the shell actions, and the provider put together.
// AppComposition registers it with a single line (the launcher then replaces its built-in file search):
//
//     providers.Register(FileSearch.FileSearchModule.Create(platform.DesktopActions, preferences));
//
// Nothing runs at startup: the index thread starts on the first file search, the fallback folder scan only when the
// index doesn't answer.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Platform;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.FileSearch;

public static class FileSearchModule
{
    public static FileSearchProvider Create(IDesktopActionExecutor desktop, Preferences preferences) =>
        Create(desktop, preferences, new WindowsSearchIndex(), roots: null);

    internal static FileSearchProvider Create(IDesktopActionExecutor desktop, Preferences preferences, IFileIndex index,
        Func<IReadOnlyList<string>>? roots)
    {
        string[]? Stored() => preferences.GetStringArray(FileSearchSettings.Excluded);
        var scan = new FolderScan(roots ?? (() => UsualFolders(desktop)), () => FileExclusions.FromPreferences(Stored()));
        return new FileSearchProvider(index, scan, new ShellFileActions(), Stored,
            saved => preferences.Set(FileSearchSettings.Excluded, saved),
            enabled: () => preferences.GetBool(FileSearchSettings.Enabled, true),
            home: desktop.KnownFolderPath("home"),
            log: AppLog.Write);
    }

    /// <summary>Bureau, Documents, Téléchargements, Images, Musique and Vidéos: where the fallback scan looks.</summary>
    public static IReadOnlyList<string> UsualFolders(IDesktopActionExecutor desktop) =>
        new[]
        {
            desktop.KnownFolderPath("desktop"),
            desktop.KnownFolderPath("documents"),
            desktop.KnownFolderPath("downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        }.Where(path => !string.IsNullOrEmpty(path)).Select(path => path!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>Opens files and folders through the shell, as a double click in the Explorer would.</summary>
internal sealed class ShellFileActions : IFileActions
{
    private const int Cancelled = 1223;

    public void Open(string path) => Start(path, verb: null);

    public void OpenWith(string path) => Start(path, verb: "openas");

    public void Reveal(string path)
    {
        Exists(path);
        if (!ExplorerReveal.Select(path))
            throw new InvalidOperationException($"L’Explorateur de fichiers n’a pas pu afficher « {Path.GetFileName(path.TrimEnd('\\'))} ».");
    }

    private static void Start(string path, string? verb)
    {
        Exists(path);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = verb ?? "" });
        }
        catch (Win32Exception error) when (error.NativeErrorCode == Cancelled) { }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Windows n’a pas pu ouvrir « {Path.GetFileName(path.TrimEnd('\\'))} » : {error.Message}");
        }
    }

    private static void Exists(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new InvalidOperationException($"« {Path.GetFileName(path.TrimEnd('\\'))} » n’existe plus à cet emplacement.");
    }
}
