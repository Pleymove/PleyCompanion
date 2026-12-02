//
//  DrawingsDataCategory.cs
//  PleyCompanion (Mes données)
//
//  Saved drawings (Videos\PleyCompanion): each drawing's project (.pleydessin), video (.mp4) and picture (.png),
//  under the names PleyCompanion gives them (« Le moteur à réaction 2026-12-01 21.30.00 »).
//
//  The HTML animation is neither backed up nor restored: it is a page with a script, and a backup must never put
//  a script on this PC. It is made again from the project (Bibliothèque des dessins › Exporter l’animation).
//
//  On restore every file is checked before it is written: a project must read as one (DrawingProject.Read, the
//  same check as opening it), a picture must start as a PNG, a video as an MP4; names must be PleyCompanion's own.
//  Files are written beside their final name first and renamed once complete and verified.
//

using System.Security.Cryptography;
using System.Text;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.DataLibrary;

public sealed class DrawingsDataCategory : IDataCategory
{
    private readonly Func<string> folder;
    private readonly Func<IReadOnlyList<string>, bool>? recycle;

    /// <param name="folder">The drawings' folder (Videos\PleyCompanion).</param>
    /// <param name="recycle">Sends files to the Recycle Bin (Windows); without it the drawings can't be erased here.</param>
    public DrawingsDataCategory(Func<string> folder, Func<IReadOnlyList<string>, bool>? recycle = null)
    {
        this.folder = folder;
        this.recycle = recycle;
    }

    /// <summary>The kinds backed up and restored (no HTML: see the file's head).</summary>
    public static IReadOnlyList<string> BackedUpExtensions { get; } = [DrawingProject.Extension, ".mp4", ".png"];

    public string Id => "drawings";
    public string Title => "Dessins";
    public string Description => "Les dessins enregistrés : projets, vidéos et images (les animations HTML se refont depuis le projet).";
    public string Glyph => "";
    public DataCategoryKind Kind => DataCategoryKind.Content;
    public bool CanBackUp => true;
    public bool CanClear => recycle is not null;
    public string ClearWarning => "Envoyer tous les dessins enregistrés à la corbeille de Windows ?";

    private IReadOnlyList<DrawingLibraryEntry> Entries() => DrawingLibrary.List(folder(), thumbnails: false);

    public DataUsage Measure(CancellationToken cancellationToken)
    {
        var entries = Entries();
        var (bytes, _, complete) = DiskUsage.Measure(entries.SelectMany(entry => entry.Files), cancellationToken);
        return new DataUsage(bytes, entries.Count, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken)
    {
        var count = 0;
        var leftOut = new List<string>();
        foreach (var entry in Entries())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wrote = false;
            foreach (var file in entry.Files.Where(file => BackedUpExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)))
            {
                var name = $"{Id}/{Path.GetFileName(file)}";
                if (!BackupFormat.IsSafeEntryName(name))
                {
                    leftOut.Add($"Dessins : « {entry.Title} » a un nom de fichier qui ne peut pas être sauvegardé.");
                    continue;
                }
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (stream.Length > BackupFormat.MaxEntryBytes) { leftOut.Add($"Dessins : « {entry.Title} » est trop volumineux."); continue; }
                    writer.Add(name, stream);
                    wrote = true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    leftOut.Add($"Dessins : un fichier de « {entry.Title} » n’a pas pu être lu.");
                }
            }
            if (wrote) count++;
        }
        return new CategoryExportResult(count, leftOut);
    }

    /// <summary>One drawing in a backup: its name and its files' entries by extension.</summary>
    private sealed record Incoming(string Name, IReadOnlyDictionary<string, string> Files);

    private (List<Incoming> Drawings, List<string> Rejected) Read(BackupContents backup)
    {
        var rejected = new List<string>();
        var byName = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in backup.EntriesOf(Id))
        {
            var fileName = entry[(Id.Length + 1)..];
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (fileName.Contains('/') || !BackedUpExtensions.Contains(extension) || DrawingLibrary.SplitName(name).When is null)
            {
                rejected.Add($"« {fileName} » n’est pas un fichier de dessin PleyCompanion : ignoré.");
                continue;
            }
            if (!byName.TryGetValue(name, out var files)) byName[name] = files = new(StringComparer.OrdinalIgnoreCase);
            files[extension] = entry;
        }
        return (byName.Select(pair => new Incoming(pair.Key, pair.Value)).ToList(), rejected);
    }

    /// <summary>Whether this PC has the drawing's files with the same bytes (by size, then SHA-256).</summary>
    private bool IsIdentical(Incoming drawing, BackupContents backup)
    {
        foreach (var (extension, entry) in drawing.Files)
        {
            var path = Path.Combine(folder(), drawing.Name + extension);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != backup.SizeOf(entry)) return false;
                var listed = backup.Manifest.Entries.First(candidate => candidate.Path == entry);
                using var stream = info.OpenRead();
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), listed.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        return true;
    }

    private bool Exists(string name) => BackedUpExtensions.Concat([".html"]).Any(extension => File.Exists(Path.Combine(folder(), name + extension)));

    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken)
    {
        var (drawings, rejected) = Read(backup);
        int added = 0, identical = 0, conflicts = 0;
        var examples = new List<string>();
        foreach (var drawing in drawings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Exists(drawing.Name)) added++;
            else if (IsIdentical(drawing, backup)) { identical++; continue; }
            else conflicts++;
            if (examples.Count < 5) examples.Add(DrawingLibrary.SplitName(drawing.Name).Title);
        }
        return new CategoryPreview(Id, Title, drawings.Count, added, identical, conflicts, rejected, examples);
    }

    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken)
    {
        var (drawings, problems) = Read(backup);
        int added = 0, replaced = 0, skipped = 0;
        Directory.CreateDirectory(folder());
        foreach (var drawing in drawings)
        {
            if (cancellationToken.IsCancellationRequested) break;
            var name = drawing.Name;
            var replacing = false;
            if (Exists(name))
            {
                if (IsIdentical(drawing, backup) || policy == DuplicatePolicy.KeepMine) { skipped++; continue; }
                if (policy == DuplicatePolicy.KeepBoth) name = FreeName(name);
                else replacing = true;
            }
            var problem = WriteDrawing(drawing, name, backup);
            if (problem is not null) { problems.Add($"« {DrawingLibrary.SplitName(drawing.Name).Title} » : {problem}"); continue; }
            if (replacing) replaced++; else added++;
        }
        return new CategoryRestoreResult(Id, Title, added, replaced, skipped, problems);
    }

    /// <summary>The same title a second later (then two…), so the library still reads its title and date.</summary>
    private string FreeName(string name)
    {
        var (title, when) = DrawingLibrary.SplitName(name);
        var time = when ?? DateTime.Now;
        for (var second = 1; second < 3600; second++)
        {
            var candidate = DrawingLibrary.FileNameFor(title, time.AddSeconds(second));
            if (!Exists(candidate)) return candidate;
        }
        return DrawingLibrary.FileNameFor(title + " importé", DateTime.Now);
    }

    /// <summary>Checks then writes every file of a drawing; null when done, else why not (French). Nothing is left half written.</summary>
    private string? WriteDrawing(Incoming drawing, string name, BackupContents backup)
    {
        var written = new List<(string Temporary, string Final)>();
        try
        {
            foreach (var (extension, entry) in drawing.Files)
            {
                var final = Path.Combine(folder(), name + extension);
                var temporary = Path.Combine(folder(), $".{name}{extension}.{Guid.NewGuid():N}.tmp");
                if (extension == DrawingProject.Extension)
                {
                    var bytes = backup.Read(entry, DrawingLibrary.LargestProject);
                    if (bytes is null) return "le projet est trop volumineux ou abîmé";
                    if (DrawingProject.Read(Encoding.UTF8.GetString(bytes), out var problem) is null) return problem ?? "le projet est illisible";
                    File.WriteAllBytes(temporary, bytes);
                }
                else
                {
                    using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
                    {
                        if (!backup.CopyTo(entry, target)) { written.Add((temporary, final)); return "un fichier est abîmé"; }
                        target.Position = 0;
                        if (!HasSignature(target, extension)) { written.Add((temporary, final)); return extension == ".png" ? "l’image n’est pas un PNG" : "la vidéo n’est pas un MP4"; }
                    }
                }
                written.Add((temporary, final));
            }
            foreach (var (temporary, final) in written) File.Move(temporary, final, overwrite: true);
            written.Clear();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "l’écriture a échoué (disque plein ou accès refusé)";
        }
        finally
        {
            foreach (var (temporary, _) in written)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>PNG: its 8-byte signature. MP4: an « ftyp » box first.</summary>
    internal static bool HasSignature(Stream stream, string extension)
    {
        var head = new byte[12];
        var read = 0;
        int n;
        while (read < head.Length && (n = stream.Read(head, read, head.Length - read)) > 0) read += n;
        if (extension == ".png") return read >= 8 && head.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        if (extension == ".mp4") return read >= 8 && head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p';
        return false;
    }

    public DataClearResult Clear()
    {
        if (recycle is null) return DataClearResult.Nothing;
        var entries = Entries();
        if (entries.Count == 0) return DataClearResult.Nothing;
        return recycle(entries.SelectMany(entry => entry.Files).ToList())
            ? new DataClearResult(entries.Count)
            : new DataClearResult(0, "Les dessins n’ont pas pu être envoyés à la corbeille.");
    }
}
