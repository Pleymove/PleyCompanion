// Obsidian on this PC for Pley Memory: where Windows keeps the folders the setup assistant looks through, whether
// « obsidian:// » links open an app, and opening a vault or a note. A note opens in Obsidian when it is installed, else
// in the app Windows uses for .md files; only a Markdown note inside the chosen vault is ever opened.

using System.Diagnostics;
using Microsoft.Win32;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Windows.PleyMemory;

internal static class ObsidianLauncher
{
    /// <summary>This PC's folders and Obsidian's registration, read now.</summary>
    public static ObsidianEnvironment CurrentEnvironment()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>();
        foreach (var root in new[]
        {
            documents,
            Environment.GetEnvironmentVariable("OneDrive"),
            Environment.GetEnvironmentVariable("OneDriveConsumer"),
            Environment.GetEnvironmentVariable("OneDriveCommercial"),
            string.IsNullOrEmpty(profile) ? null : System.IO.Path.Combine(profile, "Dropbox"),
            profile,
        })
        {
            if (!string.IsNullOrWhiteSpace(root) && !roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
        }
        return new ObsidianEnvironment(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            roots,
            IsProtocolRegistered());
    }

    /// <summary>Whether « obsidian:// » links have an app (Obsidian registers it for the account when installed).</summary>
    public static bool IsProtocolRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\obsidian") ?? Registry.ClassesRoot.OpenSubKey("obsidian");
            return key is not null;
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>Opens the vault in Obsidian; the sentence to show (French).</summary>
    public static string OpenVault(string vaultPath)
    {
        if (!System.IO.Directory.Exists(vaultPath)) return "Le coffre choisi n’existe plus.";
        if (!IsProtocolRegistered()) return "Obsidian n’est pas installé. Utilisez l’assistant Obsidian pour l’installer, ou ouvrez le dossier vous-même.";
        return Start(ObsidianSetup.OpenLink(vaultPath)) ? "Ouverture du coffre dans Obsidian…" : "Obsidian n’a pas pu être ouvert.";
    }

    /// <summary>Opens a note of the vault: in Obsidian when it is installed, else with the app for .md files.</summary>
    public static void OpenNote(string vaultPath, string relativePath)
    {
        _ = Task.Run(() =>
        {
            if (ObsidianSetup.NotePath(vaultPath, relativePath) is not { } note)
            {
                AppLog.Write("memory: note to open is not in the vault");
                return;
            }
            if (!(IsProtocolRegistered() && Start(ObsidianSetup.OpenLink(vaultPath, relativePath)))) Start(note);
        });
    }

    /// <summary>Opens the official download page in the browser.</summary>
    public static bool OpenDownloadPage() => Start(ObsidianSetup.DownloadPage);

    /// <summary>Whether winget (App Installer) is on this PC.</summary>
    public static bool HasWinget()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return !string.IsNullOrEmpty(local) && System.IO.File.Exists(System.IO.Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe"));
    }

    /// <summary>
    /// Installs Obsidian's official package with winget, in a console the person sees (they accept its terms there), for
    /// this account only, never elevated. Returns when the console closes; true when winget said it worked.
    /// </summary>
    public static async Task<bool> InstallWithWingetAsync(CancellationToken cancellationToken)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var winget = System.IO.Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe");
        var start = new ProcessStartInfo(winget) { UseShellExecute = false, CreateNoWindow = false };
        foreach (var argument in new[] { "install", "--id", ObsidianSetup.WingetPackage, "--exact", "--source", "winget" })
            start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return false;
            await process.WaitForExitAsync(cancellationToken);
            AppLog.Write($"memory: winget install ended ({process.ExitCode})");
            return process.ExitCode == 0;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"memory: winget failed to start ({error.GetType().Name})");
            return false;
        }
    }

    private static bool Start(string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            AppLog.Write($"memory: open failed ({error.GetType().Name})");
            return false;
        }
    }
}
