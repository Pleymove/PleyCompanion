// Pley Local (the assistant PleyCompanion ran itself with llama.cpp) was shipped in 0.14.0-beta.6 only and retired on
// 4 December 2026. A profile that used it is never switched silently: shell.json keeps « pleyLocal » (a retired source, so
// the assistant says to choose another, and only the backup the person chose may stand in), and the « Fournisseurs IA »
// page plus one notification say what changed. The files it downloaded stay until the person agrees to remove them:
// the models `llm-<id>` and the engine packages under `llama.cpp` of the models folder, and `pley-local.json`. Only those
// exact names are touched: the voice models (STT and TTS), their engines and every other file are never read nor removed.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Providers;

/// <summary>Whether shell.json still names Pley Local as the main provider or the backup.</summary>
public sealed record PleyLocalUse(bool Main, bool Backup)
{
    public bool Any => Main || Backup;
}

/// <summary>What Pley Local left on this PC: folders and files PleyCompanion itself wrote, and their size.</summary>
public sealed record PleyLocalLeftovers(IReadOnlyList<string> Folders, IReadOnlyList<string> Files, long Bytes)
{
    public static PleyLocalLeftovers None { get; } = new([], [], 0);

    public bool Any => Folders.Count > 0 || Files.Count > 0;
}

/// <summary>What the removal did: the bytes freed, and how many folders or files could not be removed (in use, denied).</summary>
public sealed record PleyLocalCleanup(long FreedBytes, int Failures);

/// <summary>What the page and the notification say: a title, the sentences, and whether the remove button is offered.</summary>
public sealed record PleyLocalNotice(string Title, string Detail, string? RemoveLabel);

public static class PleyLocalRetirement
{
    /// <summary>The models Pley Local's catalogue offered in 0.14.0-beta.6: each one was installed in `llm-<id>`.</summary>
    public static IReadOnlyList<string> ModelIds { get; } =
        ["gemma-4-e2b", "qwen3.5-4b", "qwen3.5-9b", "qwen3.5-2b", "ministral-3-3b", "ministral-3-8b", "granite-4.2-3b"];

    /// <summary>The engines' folder in the models folder: one package per sub-folder, each with <see cref="EngineMarker"/>.</summary>
    public const string EngineFolder = "llama.cpp";
    /// <summary>Written by Pley Local in each engine package it installed: a sub-folder without it is not removed.</summary>
    public const string EngineMarker = "pley-engine.json";
    /// <summary>Where Pley Local kept the engine archives while downloading them.</summary>
    public const string EngineDownloads = "_downloads";
    /// <summary>Pley Local's own settings, next to shell.json.</summary>
    public const string SettingsFile = "pley-local.json";

    /// <summary>preferences.json: the « Pley Local a été retiré » card was hidden by the person.</summary>
    public const string NoticeHiddenKey = "pleyLocal.retired.noticeHidden";
    /// <summary>preferences.json: the one notification at start was shown.</summary>
    public const string NotifiedKey = "pleyLocal.retired.notified";

    public const string Title = "Pley Local a été retiré";

    public static PleyLocalUse UseIn(OpenClickyShellSettings shell) => new(
        AnswerSources.FromRawValue(shell.AnswerSource) == AnswerSource.PleyLocal,
        AnswerSources.FromRawValue(shell.AnswerFallbackSource) == AnswerSource.PleyLocal);

    /// <summary>
    /// The folders and files Pley Local left (none when it was never installed). Reads only the names it used; a folder
    /// that cannot be read counts as nothing. Not on the UI thread: it walks the models it finds to add up their size.
    /// </summary>
    public static PleyLocalLeftovers Find(string modelsFolder, string appDataFolder)
    {
        var folders = new List<string>();
        foreach (var id in ModelIds)
        {
            var folder = Path.Combine(modelsFolder, "llm-" + id);
            if (Directory.Exists(folder)) folders.Add(folder);
        }
        var engines = Path.Combine(modelsFolder, EngineFolder);
        try
        {
            if (Directory.Exists(engines))
            {
                foreach (var package in Directory.EnumerateDirectories(engines).OrderBy(path => path, StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(package);
                    if (name == EngineDownloads || File.Exists(Path.Combine(package, EngineMarker))) folders.Add(package);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"pley local retired: engines not listed ({error.GetType().Name})");
        }
        var files = new List<string>();
        var settings = Path.Combine(appDataFolder, SettingsFile);
        if (File.Exists(settings)) files.Add(settings);
        var bytes = folders.Sum(FolderBytes) + files.Sum(FileBytes);
        return new(folders, files, bytes);
    }

    /// <summary>
    /// Removes what <see cref="Find"/> lists now (never a path given from outside), then the engines' folder if it is left
    /// empty. Stop any llama-server still running from those folders first: a file in use is counted as a failure.
    /// </summary>
    public static PleyLocalCleanup Remove(string modelsFolder, string appDataFolder)
    {
        var leftovers = Find(modelsFolder, appDataFolder);
        long freed = 0;
        var failures = 0;
        foreach (var folder in leftovers.Folders)
        {
            var size = FolderBytes(folder);
            try
            {
                Directory.Delete(folder, recursive: true);
                freed += size;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"pley local retired: folder not removed ({error.GetType().Name})");
                failures++;
                freed += size - FolderBytes(folder);
            }
        }
        foreach (var file in leftovers.Files)
        {
            var size = FileBytes(file);
            try
            {
                File.Delete(file);
                freed += size;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"pley local retired: file not removed ({error.GetType().Name})");
                failures++;
            }
        }
        var engines = Path.Combine(modelsFolder, EngineFolder);
        try
        {
            if (Directory.Exists(engines) && !Directory.EnumerateFileSystemEntries(engines).Any()) Directory.Delete(engines);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"pley local retired: engines folder kept ({error.GetType().Name})");
        }
        return new(Math.Max(0, freed), failures);
    }

    /// <summary>
    /// What to tell the person, or null when Pley Local left nothing to say (never used, or files removed and another
    /// provider chosen). <paramref name="backupName"/> is the backup that stands in when Pley Local was the main provider.
    /// </summary>
    public static PleyLocalNotice? Notice(PleyLocalUse use, PleyLocalLeftovers leftovers, string? backupName = null)
    {
        if (!use.Any && !leftovers.Any) return null;
        var sentences = new List<string> { "L’assistant qui fonctionnait sur ce PC avec llama.cpp n’existe plus dans PleyCompanion." };
        if (use.Main)
        {
            sentences.Add(backupName is null
                ? "C’était votre fournisseur principal : choisissez-en un autre ci-dessus pour que l’assistant réponde. Rien n’a été changé à votre place."
                : $"C’était votre fournisseur principal : votre secours, {backupName}, répond à sa place. Choisissez un autre fournisseur principal ci-dessus.");
        }
        else if (use.Backup)
        {
            sentences.Add("C’était votre fournisseur de secours : il n’en a plus. Vous pouvez en choisir un autre ci-dessus.");
        }
        if (leftovers.Bytes > 0)
            sentences.Add($"Ses fichiers occupent encore {SizeText.Format(leftovers.Bytes)} sur ce PC. Vous pouvez les supprimer.");
        else if (leftovers.Any)
            sentences.Add("Il reste ses réglages sur ce PC. Vous pouvez les supprimer.");
        sentences.Add("Vos modèles vocaux, la dictée et la voix locales ne changent pas.");
        var remove = !leftovers.Any ? null
            : leftovers.Bytes > 0 ? $"Supprimer ses fichiers ({SizeText.Format(leftovers.Bytes)})" : "Supprimer ses réglages";
        return new(Title, string.Join(" ", sentences), remove);
    }

    /// <summary>The sentence after a removal.</summary>
    public static string CleanupSentence(PleyLocalCleanup cleanup) => cleanup.Failures == 0
        ? cleanup.FreedBytes > 0 ? $"Fichiers de Pley Local supprimés : {SizeText.Format(cleanup.FreedBytes)} libérés." : "Réglages de Pley Local supprimés."
        : $"{SizeText.Format(cleanup.FreedBytes)} libérés, mais certains fichiers sont encore utilisés. Redémarrez PleyCompanion puis réessayez.";

    /// <summary>The last state read in the background (Windows' PleyLocalRetirementModule), for the page's « is relevant ».</summary>
    public static PleyLocalLeftovers Current { get; set; } = PleyLocalLeftovers.None;

    /// <summary>The person hid the page's card (preferences.json <see cref="NoticeHiddenKey"/>, read at start).</summary>
    public static bool NoticeHidden { get; set; }

    /// <summary>Whether the « Fournisseurs IA » page shows the card now.</summary>
    public static bool ShowsNotice(OpenClickyShellSettings shell) => !NoticeHidden && Notice(UseIn(shell), Current) is not null;

    private static long FolderBytes(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(FileBytes)
                : 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static long FileBytes(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
