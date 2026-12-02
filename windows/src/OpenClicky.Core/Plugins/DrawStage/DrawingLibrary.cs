//
//  DrawingLibrary.cs
//  PleyCompanion (Windows)
//
//  The library of saved drawings: what is in Videos\PleyCompanion, one entry per drawing, with the
//  files it was saved as (its project .pleydessin, its animation .html, its video .mp4, its picture
//  .png, all named "Title 2026-12-01 21.30.00"), its title, when it was saved and a thumbnail.
//
//  Listing reads only the start of each project (its title, date and thumbnail come before its lines,
//  program and recording), never the whole file. A project is read whole only to open it, and then as
//  untrusted data: DrawingProject.Read checks every field and its limits, and it must carry its
//  recording, so it is drawn again from plain data (DrawingRecording) and nothing is asked of the
//  network. Its program runs only in the stage's sandboxed worker, drawing nothing, so a follow-up
//  question finds its names (DrawStageController.PlayRecording).
//

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Plugins.DrawStage;

/// <summary>One saved drawing in the library: its files (null for those it wasn't saved as).</summary>
/// <param name="Name">Its files' shared name, without extension ("Le moteur à réaction 2026-12-01 21.30.00").</param>
/// <param name="Thumbnail">A data URL from its project, else the path of its picture; null when it has neither.</param>
public sealed record DrawingLibraryEntry(
    string Name,
    string Title,
    DateTime Saved,
    string? ProjectPath,
    string? AnimationPath,
    string? VideoPath,
    string? PicturePath,
    string? Thumbnail)
{
    /// <summary>Every file it was saved as.</summary>
    public IReadOnlyList<string> Files => new[] { ProjectPath, AnimationPath, VideoPath, PicturePath }.OfType<string>().ToList();

    /// <summary>It can be put back on the screen (it has its project).</summary>
    public bool CanOpen => ProjectPath is not null;

    /// <summary>"Animation, vidéo, image" (what it can be played or shown as, besides the screen).</summary>
    public string Kinds => string.Join(", ", new[]
    {
        AnimationPath is null ? null : "animation",
        VideoPath is null ? null : "vidéo",
        PicturePath is null ? null : "image",
    }.OfType<string>()) is { Length: > 0 } kinds ? char.ToUpper(kinds[0], CultureInfo.InvariantCulture) + kinds[1..] : "Projet";
}

/// <summary>The start of a project file: enough to list it.</summary>
public sealed record DrawingProjectHeader(string Title, DateTimeOffset? Saved, string? Thumbnail);

public static partial class DrawingLibrary
{
    /// <summary>The kinds of file a saved drawing has, in the order an entry lists them.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [DrawingProject.Extension, DrawingAnimationExport.Extension, ".mp4", ".png"];

    /// <summary>The largest project opened (a long drawing with its voice is a few megabytes).</summary>
    public const long LargestProject = 96L * 1024 * 1024;

    /// <summary>How much of a project is read to list it (its thumbnail comes early and is at most 256 KB).</summary>
    public const int HeaderBytes = 512 * 1024;

    /// <summary>"Le moteur à réaction 2026-12-01 21.30.00": the title without characters a file name can't hold.</summary>
    public static string FileNameFor(string title, DateTime when)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var clean = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (clean.Length > 60) clean = clean[..60].TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "Dessin";
        return $"{clean} {when.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The title and time in a name made by <see cref="FileNameFor"/>; the name itself and null otherwise.</summary>
    public static (string Title, DateTime? When) SplitName(string name)
    {
        var match = SavedName().Match(name);
        if (!match.Success) return (name.Trim(), null);
        return DateTime.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
            ? (match.Groups[1].Value.Trim(), when)
            : (name.Trim(), null);
    }

    /// <summary>Every drawing saved in <paramref name="folder"/>, the latest first. <paramref name="thumbnails"/> reads each
    /// project's thumbnail too (the library window); without it, entries keep only their picture's path.</summary>
    public static IReadOnlyList<DrawingLibraryEntry> List(string folder, bool thumbnails = true)
    {
        if (!Directory.Exists(folder)) return [];
        var byName = new Dictionary<string, string?[]>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        foreach (var file in files)
        {
            var kind = IndexOf(Path.GetExtension(file));
            if (kind < 0) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            if (!byName.TryGetValue(name, out var slots)) byName[name] = slots = new string?[Extensions.Count];
            slots[kind] = file;
        }
        var entries = new List<DrawingLibraryEntry>();
        foreach (var (name, slots) in byName)
        {
            var (title, when) = SplitName(name);
            // Only what PleyCompanion saved: a project, or files named as it names them.
            if (slots[0] is null && when is null) continue;
            DrawingProjectHeader? header = null;
            if (slots[0] is { } project)
            {
                header = ReadHeader(project, thumbnails);
                // Not a drawing project after all (or unreadable): its other files are still listed.
                if (header is null && slots.Skip(1).All(file => file is null)) continue;
            }
            var saved = when ?? header?.Saved?.LocalDateTime ?? LastWritten(slots.OfType<string>().First());
            entries.Add(new DrawingLibraryEntry(name, header?.Title ?? title, saved,
                header is null ? null : slots[0], slots[1], slots[2], slots[3], header?.Thumbnail ?? slots[3]));
        }
        return [.. entries.OrderByDescending(entry => entry.Saved).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The start of the project at <paramref name="path"/>; null when it isn't a drawing project.</summary>
    public static DrawingProjectHeader? ReadHeader(string path, bool thumbnail = true)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
            return ReadHeader(stream, thumbnail);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The start of a project: its format, title, saved time and thumbnail, read from at most
    /// <see cref="HeaderBytes"/> bytes and up to its first large field. Null when it isn't a drawing project.</summary>
    public static DrawingProjectHeader? ReadHeader(Stream stream, bool thumbnail = true)
    {
        var buffer = new byte[HeaderBytes];
        int read = 0, n;
        while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
        var start = read >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF ? 3 : 0;
        var reader = new Utf8JsonReader(buffer.AsSpan(start, read - start), isFinalBlock: read < buffer.Length,
            new JsonReaderState(new JsonReaderOptions { MaxDepth = 256 }));
        string? format = null, title = null, saved = null, picture = null;
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var property = reader.GetString();
                // The rest is the drawing itself: lines, program, recording.
                if (property is "lines" or "program" or "recording") break;
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.String)
                {
                    switch (property)
                    {
                        case "format": format = reader.GetString(); break;
                        case "title": title = reader.GetString(); break;
                        case "saved": saved = reader.GetString(); break;
                        case "thumbnail" when thumbnail: picture = reader.GetString(); break;
                    }
                }
                else if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray && !reader.TrySkip()) break;
            }
        }
        catch (JsonException)
        {
            // A broken file: what was read before the break still says what it is.
        }
        catch (InvalidOperationException)
        {
        }
        if (format != DrawingProject.Format) return null;
        return new DrawingProjectHeader(DrawingProject.CleanTitle(title), DrawingProject.SavedAt(saved), DrawingProject.CleanThumbnail(picture));
    }

    /// <summary>The project at <paramref name="path"/>, read whole and checked as untrusted data; null with
    /// <paramref name="problem"/> (in French) when it can't be opened.</summary>
    public static DrawingProject? ReadProject(string path, out string? problem)
    {
        problem = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                problem = "ce fichier n’existe plus";
                return null;
            }
            if (info.Length > LargestProject)
            {
                problem = "ce fichier est trop volumineux pour un dessin";
                return null;
            }
            return Read(File.ReadAllText(path), out problem);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problem = "ce fichier ne peut pas être lu";
            return null;
        }
    }

    /// <summary>A project's JSON, checked to be opened: as <see cref="DrawingProject.Read"/>, and it must carry its
    /// recording (it is drawn again from it, without running its program to draw).</summary>
    public static DrawingProject? Read(string json, out string? problem)
    {
        var project = DrawingProject.Read(json, out problem);
        if (project is null) return null;
        if (project.Recording is null)
        {
            problem = "ce dessin ne contient pas son enregistrement";
            return null;
        }
        return project;
    }

    /// <summary>Renames <paramref name="entry"/>'s files after <paramref name="title"/> (its saved time kept), and the title
    /// in its project. Null with <paramref name="problem"/> (in French) when it can't; nothing is left half renamed.</summary>
    public static DrawingLibraryEntry? Rename(DrawingLibraryEntry entry, string title, out string? problem)
    {
        problem = null;
        var clean = DrawingProject.CleanTitle(title);
        if (title.Trim().Length == 0)
        {
            problem = "le nom ne peut pas être vide";
            return null;
        }
        var folder = Path.GetDirectoryName(entry.Files.FirstOrDefault() ?? "") ?? "";
        var name = FileNameFor(clean, SplitName(entry.Name).When ?? entry.Saved);
        var moves = entry.Files.Select(file => (From: file, To: Path.Combine(folder, name + Path.GetExtension(file)))).ToList();
        var renaming = !string.Equals(name, entry.Name, StringComparison.Ordinal);
        if (renaming && !string.Equals(name, entry.Name, StringComparison.OrdinalIgnoreCase) && moves.Any(move => File.Exists(move.To)))
        {
            problem = "un dessin porte déjà ce nom";
            return null;
        }
        var done = new List<(string From, string To)>();
        try
        {
            if (renaming)
            {
                foreach (var move in moves)
                {
                    File.Move(move.From, move.To);
                    done.Add(move);
                }
            }
            if (entry.ProjectPath is not null) WriteTitle(Path.Combine(folder, name + DrawingProject.Extension), clean);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            foreach (var move in Enumerable.Reverse(done))
            {
                try { File.Move(move.To, move.From); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            }
            problem = error is JsonException ? "son projet n’a pas pu être modifié" : "ses fichiers sont utilisés ou protégés";
            return null;
        }
        string? Moved(string? path) => path is null ? null : Path.Combine(folder, name + Path.GetExtension(path));
        return entry with
        {
            Name = name,
            Title = clean,
            ProjectPath = Moved(entry.ProjectPath),
            AnimationPath = Moved(entry.AnimationPath),
            VideoPath = Moved(entry.VideoPath),
            PicturePath = Moved(entry.PicturePath),
            Thumbnail = entry.Thumbnail is { } thumbnail && thumbnail.StartsWith("data:", StringComparison.Ordinal) ? thumbnail : Moved(entry.PicturePath),
        };
    }

    /// <summary>Puts <paramref name="title"/> in the project at <paramref name="path"/>, through a file beside it.</summary>
    private static void WriteTitle(string path, string title)
    {
        var info = new FileInfo(path);
        if (info.Length > LargestProject) throw new IOException("too large");
        if (JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { MaxDepth = 256 }) is not JsonObject project
            || project["format"] is not JsonValue format || !format.TryGetValue<string>(out var kind) || kind != DrawingProject.Format)
            throw new JsonException("not a drawing project");
        project["title"] = title;
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, project.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The library file kind (index in <see cref="Extensions"/>) of an extension; -1 for any other.</summary>
    private static int IndexOf(string extension)
    {
        for (var i = 0; i < Extensions.Count; i++)
            if (string.Equals(Extensions[i], extension, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static DateTime LastWritten(string path)
    {
        try
        {
            return File.GetLastWriteTime(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    [GeneratedRegex(@"\A(.*) (\d{4}-\d{2}-\d{2} \d{2}\.\d{2}\.\d{2})\z")]
    private static partial Regex SavedName();
}

/// <summary>The library's entries kept in memory for the launcher, whose search may not touch the disk: refreshed in
/// the background when they are older than asked, and right after a save.</summary>
public sealed class DrawingLibraryIndex(Func<string> folder, Action<string>? log = null)
{
    private IReadOnlyList<DrawingLibraryEntry> entries = [];
    private DateTime refreshedAt = DateTime.MinValue;
    private int refreshing;

    /// <summary>The entries at the last refresh (no thumbnails but pictures' paths).</summary>
    public IReadOnlyList<DrawingLibraryEntry> Entries => Volatile.Read(ref entries);

    /// <summary>The entries changed (raised on a background thread).</summary>
    public event Action? Changed;

    /// <summary>Takes a drawing out of the entries now (its files went to the recycle bin), before the next refresh.</summary>
    public void Forget(string name) =>
        Volatile.Write(ref entries, [.. Entries.Where(entry => !string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))]);

    /// <summary>Starts a refresh in the background when the entries are older than <paramref name="maxAge"/>.</summary>
    public void RefreshIfOlderThan(TimeSpan maxAge)
    {
        if (DateTime.UtcNow - refreshedAt < maxAge) return;
        _ = RefreshAsync();
    }

    /// <summary>Lists the folder again in the background (one refresh at a time; a second ask while one runs is dropped).</summary>
    public Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref refreshing, 1) == 1) return Task.CompletedTask;
        return Task.Run(() =>
        {
            try
            {
                Volatile.Write(ref entries, DrawingLibrary.List(folder(), thumbnails: false));
                refreshedAt = DateTime.UtcNow;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                log?.Invoke($"draw: the drawings library couldn't be listed ({error.GetType().Name})");
            }
            finally
            {
                Volatile.Write(ref refreshing, 0);
            }
            Changed?.Invoke();
        });
    }
}
