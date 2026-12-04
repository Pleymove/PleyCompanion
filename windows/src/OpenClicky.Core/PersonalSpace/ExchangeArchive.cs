// Exchanges with the assistant that the person chose to keep, written into the Obsidian vault (Espace personnel, 0.14).
//
// Off by default (« memory.obsidian.keepExchanges »). Nothing is kept on its own: the person picks a conversation of
// the local history and keeps it; it becomes « <vault>/PleyCompanion/Échanges/2026-12-04 Titre.md ». Keeping it again
// rewrites the same file (its « pley-conversation » property), so the vault never holds two copies of one conversation.
// The file is theirs afterwards: PleyCompanion never deletes it. Once in the vault, it is one of their notes, read for
// answers only if they let PleyCompanion read their notes (and never if it is marked #prive).

using System.Globalization;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.PersonalSpace;

public sealed record KeptExchange(string RelativePath, string Title, DateTimeOffset? Date, string? ConversationId);

public sealed record ExchangeKeepResult(string? RelativePath, string? Problem, bool Replaced = false)
{
    public string Sentence => Problem ?? (Replaced ? "Échange mis à jour dans le coffre." : "Échange conservé dans le coffre.");
}

public static class ExchangeArchive
{
    /// <summary>The person allows keeping chosen exchanges in the vault.</summary>
    public const string EnabledKey = "memory.obsidian.keepExchanges";
    public const string DefaultFolder = "PleyCompanion/Échanges";
    public const string ConversationKey = "pley-conversation";
    public const string DateKey = "date";
    public const int MaximumListed = 500;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static bool IsEnabled(Preferences preferences) => preferences.GetBool(EnabledKey);

    /// <summary>The conversation as a note: its date and identity as properties, then the exchanges.</summary>
    public static string Render(Conversation conversation, string? existingText)
    {
        var note = existingText is null ? MarkdownNote.Create() : MarkdownNote.Parse(existingText);
        note.Set(ConversationKey, conversation.Id);
        note.Set(DateKey, conversation.StartedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        note.SetList("tags", ["pley/echange"]);
        note.Body = $"# {ConversationExport.Title(conversation)}\n\n{ConversationExport.Markdown(conversation)}\n";
        return note.ToText();
    }

    /// <summary>« 2026-12-04 Comment préparer un risotto ».</summary>
    public static string FileStem(Conversation conversation) =>
        NoteVaultFormat.FileStem($"{conversation.StartedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {conversation.Title}");

    /// <summary>Writes the conversation into the vault (or rewrites its earlier copy). Off the interface thread.</summary>
    public static ExchangeKeepResult Keep(Conversation conversation, string? vaultPath, string folder = DefaultFolder)
    {
        if (conversation.Exchanges.Count == 0) return new(null, "Cette conversation est vide.");
        if (!ObsidianVault.Check(vaultPath).IsUsable || vaultPath is null) return new(null, "Le coffre Obsidian est introuvable.");
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var clean = ObsidianVault.CleanFolderName(folder) ?? DefaultFolder;
        var root = Path.GetFullPath(Path.Combine([vault, .. clean.Split('/')]));
        if (!ObsidianVault.IsInside(root, vault)) return new(null, "Le dossier des échanges n’est pas dans le coffre.");
        try
        {
            if (Directory.Exists(root) && ObsidianVault.IsLink(new DirectoryInfo(root))) return new(null, "Le dossier des échanges est un lien : rien n’est écrit.");
            Directory.CreateDirectory(root);
            var existing = List(vaultPath, clean).FirstOrDefault(kept => kept.ConversationId == conversation.Id);
            string full;
            string? text = null;
            if (existing is not null)
            {
                full = Path.GetFullPath(Path.Combine([vault, .. existing.RelativePath.Split('/')]));
                text = File.ReadAllText(full);
            }
            else
            {
                var stem = FileStem(conversation);
                full = Path.Combine(root, stem + ".md");
                for (var index = 2; File.Exists(full) && index < 1000; index++) full = Path.Combine(root, $"{stem} ({index}).md");
            }
            if (!ObsidianVault.IsInside(full, root)) return new(null, "Le fichier serait hors du dossier des échanges.");
            AtomicFile.WriteAllText(full, Render(conversation, text));
            return new(Path.GetRelativePath(vault, full).Replace(Path.DirectorySeparatorChar, '/'), null, existing is not null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"exchanges: not kept ({error.GetType().Name})");
            return new(null, "L’échange n’a pas pu être écrit dans le coffre (accès refusé ou disque plein).");
        }
    }

    /// <summary>The exchanges kept in the vault, most recent first. Off the interface thread.</summary>
    public static IReadOnlyList<KeptExchange> List(string? vaultPath, string folder = DefaultFolder)
    {
        if (!ObsidianVault.Check(vaultPath).IsUsable || vaultPath is null) return [];
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var clean = ObsidianVault.CleanFolderName(folder) ?? DefaultFolder;
        var root = Path.GetFullPath(Path.Combine([vault, .. clean.Split('/')]));
        var kept = new List<KeptExchange>();
        try
        {
            if (!Directory.Exists(root) || ObsidianVault.IsLink(new DirectoryInfo(root))) return [];
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*.md", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
            {
                if (kept.Count >= MaximumListed) break;
                if (ObsidianVault.IsLink(file) || ObsidianVault.IsCloudOnly(file.Attributes) || file.Length > NoteVaultReconciler.MaximumFileBytes) continue;
                string text;
                try { text = File.ReadAllText(file.FullName); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
                var note = MarkdownNote.Parse(text);
                DateTimeOffset? date = DateTimeOffset.TryParse(note.Text(DateKey), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ? parsed : null;
                kept.Add(new KeptExchange(Path.GetRelativePath(vault, file.FullName).Replace(Path.DirectorySeparatorChar, '/'),
                    Path.GetFileNameWithoutExtension(file.Name), date ?? new DateTimeOffset(file.LastWriteTime), note.Text(ConversationKey)));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return kept.OrderByDescending(item => item.Date).ToList();
    }

    /// <summary>« 4 décembre 2026 ».</summary>
    public static string Day(DateTimeOffset? date) => date is { } value ? value.ToLocalTime().ToString("d MMMM yyyy", French) : "";
}
