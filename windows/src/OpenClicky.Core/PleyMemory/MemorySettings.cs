// Pley Memory's settings, in preferences.json. Everything is off by default: the memory, its use in answers once it is
// on, and the Obsidian vault (read for answers, and written with the memory). An absent key keeps the default, so an
// existing profile never changes behaviour after an update.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PleyMemory;

public sealed record MemorySettings
{
    public const string EnabledKey = "memory.enabled";
    public const string UseInAnswersKey = "memory.useInAnswers";
    public const string VaultKey = "memory.obsidian.vault";
    public const string ReadVaultKey = "memory.obsidian.read";
    public const string WriteVaultKey = "memory.obsidian.write";
    public const string VaultFolderKey = "memory.obsidian.folder";

    /// <summary>The vault folder Pley Memory writes into when the person names none.</summary>
    public const string DefaultVaultFolder = "PleyCompanion";

    public static IReadOnlyList<string> Keys { get; } = [EnabledKey, UseInAnswersKey, VaultKey, ReadVaultKey, WriteVaultKey, VaultFolderKey];

    /// <summary>Pley Memory is on: spoken « retiens que… » are kept, and the memory window and launcher rows work.</summary>
    public bool Enabled { get; init; }

    /// <summary>The memories go with each question to the answering provider (on by default once the memory is on).</summary>
    public bool UseInAnswers { get; init; } = true;

    /// <summary>The Obsidian vault's folder, chosen by the person; null for none.</summary>
    public string? VaultPath { get; init; }

    /// <summary>Notes of the vault that match a question go with it (excerpts only).</summary>
    public bool ReadVault { get; init; }

    /// <summary>The memory is written to « &lt;vault&gt;/&lt;folder&gt;/Pley Memory.md » after each change.</summary>
    public bool WriteVault { get; init; }

    /// <summary>The folder of the vault Pley Memory writes into.</summary>
    public string VaultFolder { get; init; } = DefaultVaultFolder;

    public bool HasVault => !string.IsNullOrWhiteSpace(VaultPath);

    /// <summary>The memories go into questions.</summary>
    public bool SendsMemories => Enabled && UseInAnswers;

    /// <summary>Vault excerpts go into questions.</summary>
    public bool SendsVaultExcerpts => Enabled && ReadVault && HasVault;

    /// <summary>The memory is written into the vault.</summary>
    public bool WritesVault => Enabled && WriteVault && HasVault;

    public static MemorySettings Load(Preferences preferences) => new()
    {
        Enabled = preferences.GetBool(EnabledKey),
        UseInAnswers = preferences.GetBool(UseInAnswersKey, true),
        VaultPath = preferences.GetString(VaultKey) is { Length: > 0 } vault ? vault : null,
        ReadVault = preferences.GetBool(ReadVaultKey),
        WriteVault = preferences.GetBool(WriteVaultKey),
        VaultFolder = ObsidianVault.CleanFolderName(preferences.GetString(VaultFolderKey)) ?? DefaultVaultFolder,
    };
}
