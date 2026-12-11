// Pley Local retired (4 December 2026): what a 0.14.0-beta.6 profile is told, once, and the removal of the files it left
// when the person agrees. The words and the paths are in Core (Providers/PleyLocalRetirement.cs); this side reads the
// folders in the background, shows one notification and stops a llama-server still running from those folders before
// they are removed. The voice models and their engines are never touched.

using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Retired;

internal static class PleyLocalRetirementModule
{
    /// <summary>After the start's busy minute: the folders are read once, then the page reads <see cref="Core.Providers.PleyLocalRetirement.Current"/>.</summary>
    private static readonly TimeSpan ReadDelay = TimeSpan.FromSeconds(20);

    private static int removing;

    /// <summary>Reads what Pley Local left, in the background, then says it once if there is something to say.</summary>
    public static void Start(Preferences preferences, Dispatcher dispatcher, Action openProviders)
    {
        Core.Providers.PleyLocalRetirement.NoticeHidden = preferences.GetBool(Core.Providers.PleyLocalRetirement.NoticeHiddenKey);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ReadDelay).ConfigureAwait(false);
                var leftovers = Read();
                var use = Core.Providers.PleyLocalRetirement.UseIn(OpenClickyConfiguration.Settings);
                if (!use.Any && !leftovers.Any) return;
                AppLog.Write($"pley local retired: main={use.Main} backup={use.Backup} leftovers={leftovers.Folders.Count + leftovers.Files.Count}");
                await dispatcher.InvokeAsync(() =>
                {
                    AppWindow.ShellSettingsRevision.NoteChanged();
                    if (preferences.GetBool(Core.Providers.PleyLocalRetirement.NotifiedKey) || Core.Providers.PleyLocalRetirement.NoticeHidden) return;
                    preferences.Set(Core.Providers.PleyLocalRetirement.NotifiedKey, true);
                    var detail = use.Main
                        ? "C’était votre fournisseur principal : choisissez-en un autre dans Fournisseurs IA. Rien n’a été changé à votre place."
                        : "Vous pouvez supprimer ses fichiers dans Fournisseurs IA pour libérer de l’espace.";
                    try
                    {
                        PleyToast.Show(PleyMessageKind.Info, Core.Providers.PleyLocalRetirement.Title, detail, "Ouvrir Fournisseurs IA", openProviders,
                            reduceMotion: preferences.GetBool(Core.Dictation.DictationSettings.Keys.ReduceAnimation));
                    }
                    catch (Exception error)
                    {
                        AppLog.Write($"pley local retired: notification not shown ({error.GetType().Name})");
                    }
                });
            }
            catch (Exception error)
            {
                AppLog.Write($"pley local retired: not read ({error.GetType().Name})");
            }
        });
    }

    /// <summary>Reads the folders now (not on the UI thread) and keeps the result for the page.</summary>
    public static PleyLocalLeftovers Read()
    {
        var leftovers = Core.Providers.PleyLocalRetirement.Find(ModelStorage.CurrentFolder, OpenClickyPaths.AppDataDirectory);
        Core.Providers.PleyLocalRetirement.Current = leftovers;
        return leftovers;
    }

    /// <summary>
    /// Stops a llama-server started from Pley Local's engines (a leftover of a crash), then removes the files. Null when the
    /// models folder is busy (a move or a download) or a removal is already running.
    /// </summary>
    public static async Task<PleyLocalCleanup?> RemoveAsync()
    {
        if (Interlocked.Exchange(ref removing, 1) == 1) return null;
        try
        {
            return await Task.Run(() =>
            {
                if (!ModelStorage.TryBeginModelWork()) return null;
                try
                {
                    StopLeftoverServers(Path.Combine(ModelStorage.CurrentFolder, Core.Providers.PleyLocalRetirement.EngineFolder));
                    var cleanup = Core.Providers.PleyLocalRetirement.Remove(ModelStorage.CurrentFolder, OpenClickyPaths.AppDataDirectory);
                    AppLog.Write($"pley local retired: removed, {cleanup.FreedBytes} bytes freed, {cleanup.Failures} failures");
                    return cleanup;
                }
                finally
                {
                    ModelStorage.EndModelWork();
                    Read();
                }
            }).ConfigureAwait(true);
        }
        finally
        {
            Interlocked.Exchange(ref removing, 0);
        }
    }

    /// <summary>Only a llama-server whose executable lies in Pley Local's engines folder; any other process is left alone.</summary>
    private static void StopLeftoverServers(string enginesFolder)
    {
        var root = Path.GetFullPath(enginesFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("llama-server"))
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (path is null || !Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    process.Kill();
                    process.WaitForExit(5000);
                    AppLog.Write("pley local retired: leftover llama-server stopped");
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    AppLog.Write($"pley local retired: process skipped ({error.GetType().Name})");
                }
            }
        }
    }
}
