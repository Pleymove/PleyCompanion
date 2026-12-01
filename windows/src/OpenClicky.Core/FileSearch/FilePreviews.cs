// The light preview of a file search row, read only when the row is selected (LauncherItem.LoadPreview, on a worker
// thread, cancelled when the selection moves): the facts, plus the first lines of a text file, a picture for the
// launcher to decode, or the first entries of a folder. Nothing is ever run or interpreted.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.FileSearch;

public static class FilePreviews
{
    /// <summary>Pictures larger than this get only their facts: the launcher decodes at most 32 Mo.</summary>
    public const long MaxImageBytes = 32L * 1024 * 1024;

    public const int MaxFolderEntries = 30;

    public static LauncherPreview Load(FileHit hit, string? home, DateTimeOffset now, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var facts = FileFacts.Details(hit, home, now).Select(fact => new LauncherFact(fact.Label, fact.Value)).ToList();
        facts.Add(new LauncherFact("Chemin", hit.Path));
        string? text = null;
        string? image = null;
        try
        {
            switch (FileFacts.PreviewKind(hit))
            {
                case FilePreviewKind.Text:
                    using (var stream = new FileStream(hit.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                        bufferSize: 4096, FileOptions.SequentialScan))
                        text = FileTextPreview.Read(stream) ?? "Aperçu indisponible : ce fichier n’est pas du texte.";
                    break;
                case FilePreviewKind.Image:
                    if (new FileInfo(hit.Path) is { Exists: true, Length: <= MaxImageBytes }) image = hit.Path;
                    break;
                case FilePreviewKind.Folder:
                    text = Listing(hit.Path, token);
                    break;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            text = error is FileNotFoundException or DirectoryNotFoundException
                ? "Ce fichier n’existe plus à cet emplacement."
                : "Aperçu indisponible : le fichier est protégé ou utilisé par une autre application.";
        }
        token.ThrowIfCancellationRequested();
        return new LauncherPreview(text, image) { Facts = facts, Title = hit.Name };
    }

    /// <summary>The first entries of a folder, folders first, then a count of the rest.</summary>
    public static string Listing(string folder, CancellationToken token, int max = MaxFolderEntries)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            RecurseSubdirectories = false,
        };
        var folders = new List<string>();
        var files = new List<string>();
        var total = 0;
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
        {
            token.ThrowIfCancellationRequested();
            total++;
            // Stop reading a huge folder: the count becomes « plus de … ».
            if (total > 2000) break;
            if (folders.Count + files.Count >= max * 4) continue;
            (entry is DirectoryInfo ? folders : files).Add(entry.Name);
        }
        if (total == 0) return "Ce dossier est vide.";
        var shown = folders.Order(StringComparer.CurrentCultureIgnoreCase).Select(name => "▸ " + name)
            .Concat(files.Order(StringComparer.CurrentCultureIgnoreCase).Select(name => "   " + name))
            .Take(max).ToList();
        var rest = total - shown.Count;
        if (total > 2000) shown.Add("… et plus de 2 000 autres éléments");
        else if (rest > 0) shown.Add($"… et {rest} autre{(rest > 1 ? "s" : "")} élément{(rest > 1 ? "s" : "")}");
        return string.Join("\n", shown);
    }
}
