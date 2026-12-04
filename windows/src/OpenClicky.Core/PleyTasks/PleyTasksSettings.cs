// Pley Tasks' settings, in preferences.json. Off by default; an absent key keeps the default, so an existing profile
// never changes behaviour after an update. The vault is Pley Memory's (« memory.obsidian.vault »): Pley Tasks never asks
// for a second one. These keys stay on this PC (a vault path means nothing on another PC).

using System.Text.Json;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PleyTasks;

public sealed record PleyTasksSettings
{
    public const string EnabledKey = "tasks.enabled";
    /// <summary>The connected « .base », relative to the vault (« Pley Tasks/Pley Tasks.base »).</summary>
    public const string BaseKey = "tasks.base";
    /// <summary>The base view shown by default (« base:…#… »), or empty for the base's first view.</summary>
    public const string ViewKey = "tasks.view";
    /// <summary>The property mapping (JSON of PleyTaskFieldMap), absent for the default one.</summary>
    public const string FieldMapKey = "tasks.fieldMap";
    /// <summary>Checkbox lines (« - [ ] … ») are read as tasks too.</summary>
    public const string CheckboxesKey = "tasks.checkboxes.enabled";
    /// <summary>Folders of the vault where checkbox lines are read (empty: the base's folder only).</summary>
    public const string CheckboxFoldersKey = "tasks.checkboxes.folders";
    /// <summary>Only checkbox lines with this tag are tasks (« #task », as Obsidian Tasks' global filter); empty: all.</summary>
    public const string CheckboxTagKey = "tasks.checkboxes.tag";
    /// <summary>Where new tasks go, relative to the vault (« Pley Tasks/Tâches »); empty: the base's folder.</summary>
    public const string NewTaskFolderKey = "tasks.newTaskFolder";

    public const string DefaultBaseFolder = "Pley Tasks";
    public const string DefaultBaseFileName = "Pley Tasks.base";
    public const string DefaultTaskFolder = "Pley Tasks/Tâches";

    public static IReadOnlyList<string> Keys { get; } = [EnabledKey, BaseKey, ViewKey, FieldMapKey, CheckboxesKey, CheckboxFoldersKey, CheckboxTagKey, NewTaskFolderKey];

    public bool Enabled { get; init; }
    public string? VaultPath { get; init; }
    public string? BasePath { get; init; }
    public string? ViewId { get; init; }
    public PleyTaskFieldMap FieldMap { get; init; } = PleyTaskFieldMap.Default;
    public bool ReadCheckboxes { get; init; } = true;
    public IReadOnlyList<string> CheckboxFolders { get; init; } = [];
    public string? CheckboxTag { get; init; }
    public string? NewTaskFolder { get; init; }

    public static PleyTasksSettings Load(Preferences preferences)
    {
        PleyTaskFieldMap map = PleyTaskFieldMap.Default;
        try
        {
            if (preferences.GetString(FieldMapKey) is { Length: > 0 } json && JsonSerializer.Deserialize<PleyTaskFieldMap>(json) is { } read) map = read;
        }
        catch (JsonException) { }
        return new()
        {
            Enabled = preferences.GetBool(EnabledKey),
            VaultPath = preferences.GetString(PleyMemory.MemorySettings.VaultKey) is { Length: > 0 } vault ? vault : null,
            BasePath = preferences.GetString(BaseKey) is { Length: > 0 } basePath ? basePath : null,
            ViewId = preferences.GetString(ViewKey) is { Length: > 0 } view ? view : null,
            FieldMap = map,
            ReadCheckboxes = preferences.GetBool(CheckboxesKey, true),
            CheckboxFolders = preferences.GetStringArray(CheckboxFoldersKey) ?? [],
            CheckboxTag = preferences.GetString(CheckboxTagKey) is { Length: > 0 } tag ? tag.TrimStart('#') : null,
            NewTaskFolder = preferences.GetString(NewTaskFolderKey) is { Length: > 0 } folder ? folder : null,
        };
    }
}
