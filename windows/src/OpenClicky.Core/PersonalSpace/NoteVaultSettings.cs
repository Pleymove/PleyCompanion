// Where Pley Notes keeps its notes (Espace personnel, 0.14): on this PC (notes.json, as before), or in the Obsidian
// vault once the person moved them there with the guided migration. The vault is Pley Memory's (« memory.obsidian.vault »),
// the one Pley Tasks uses too: PleyCompanion never asks for a second one. Off by default; an absent key keeps the notes
// on this PC, so an update never moves anything. These keys stay on this PC (a path means nothing on another PC).

using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Core.PersonalSpace;

public sealed record NoteVaultSettings
{
    /// <summary>The notes live in the vault (set only by a migration that was checked file by file).</summary>
    public const string EnabledKey = "notes.vault.enabled";
    /// <summary>The notes' folder inside the vault (« PleyCompanion/Notes »).</summary>
    public const string FolderKey = "notes.vault.folder";
    /// <summary>When the migration was done (ISO 8601), for the Espace personnel page.</summary>
    public const string MigratedAtKey = "notes.vault.migratedAt";

    public const string DefaultFolder = "PleyCompanion/Notes";

    public static IReadOnlyList<string> Keys { get; } = [EnabledKey, FolderKey, MigratedAtKey];

    public bool Enabled { get; init; }
    public string? VaultPath { get; init; }
    public string Folder { get; init; } = DefaultFolder;
    public DateTimeOffset? MigratedAt { get; init; }

    /// <summary>The notes are kept in the vault: there is a vault and the migration was done.</summary>
    public bool IsActive => Enabled && !string.IsNullOrWhiteSpace(VaultPath);

    public static NoteVaultSettings Load(Preferences preferences) => new()
    {
        Enabled = preferences.GetBool(EnabledKey),
        VaultPath = preferences.GetString(MemorySettings.VaultKey) is { Length: > 0 } vault ? vault : null,
        Folder = ObsidianVault.CleanFolderName(preferences.GetString(FolderKey)) ?? DefaultFolder,
        MigratedAt = DateTimeOffset.TryParse(preferences.GetString(MigratedAtKey), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at) ? at : null,
    };
}
