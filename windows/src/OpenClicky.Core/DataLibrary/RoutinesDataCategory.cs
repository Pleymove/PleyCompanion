//
//  RoutinesDataCategory.cs
//  PleyCompanion (Mes données)
//
//  The person's routines (Core/Routines, routines.json): name, icon, alias, description and steps. A routine holds
//  only action ids and their typed arguments, never a command line; an imported one goes through RoutineValidator
//  against the actions this app knows, as if it were built in the editor, and through RoutineStore.Save (shape,
//  alias). An action this version does not have, or arguments it refuses, leave the routine out with the reason.
//  Extensions themselves (their folders, extensions.json) are never in a backup.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Routines;

namespace OpenClicky.Core.DataLibrary;

/// <param name="store">The app's live store (null while it is not built yet: the category then reads as empty).</param>
/// <param name="actions">The actions registry the routines run through, to check every imported step.</param>
/// <param name="storeThread">RoutineStore is thread-safe: the app passes StoreThreads.Inline so a restore writes the file
/// on the worker, never on the interface's thread.</param>
public sealed class RoutinesDataCategory(Func<RoutineStore?> store, Func<ActionRegistry?> actions, StoreThread storeThread)
    : ItemCategory<Routine>(storeThread)
{
    public const string Format = "pleycompanion-routines";
    public const int Version = 1;
    public const int MaxArguments = 20;
    public const int MaxArgumentLength = 20_000;

    public override string Id => "routines";
    public override string Title => "Routines";
    public override string Description => "Vos enchaînements d’actions lancés depuis le lanceur, revérifiés à l’import.";
    public override string Glyph => Routine.DefaultGlyph;
    public override string ClearWarning => "Supprimer toutes les routines ? Cette action est définitive.";

    protected override IReadOnlyList<string> Files => store() is { } routines ? [routines.FilePath] : [];

    protected override IReadOnlyList<Routine> CurrentItems()
    {
        if (store() is not { } routines) return [];
        // Read on a worker at start: a backup made in the first moments reads the file itself.
        if (!routines.IsLoaded) routines.Load();
        return routines.All;
    }

    protected override byte[] Serialize(IReadOnlyList<Routine> items) => BackupEntryJson.Write(Format, Version, "routines", new JsonArray(items.Select(routine =>
        (JsonNode)new JsonObject
        {
            ["id"] = routine.Id,
            ["name"] = routine.Name,
            ["glyph"] = routine.Glyph,
            ["alias"] = routine.Alias,
            ["description"] = routine.Description,
            ["steps"] = new JsonArray(routine.Steps.Select(step => (JsonNode)new JsonObject
            {
                ["actionId"] = step.ActionId,
                ["arguments"] = new JsonObject(step.Arguments.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value))),
                ["continueOnError"] = step.ContinueOnError,
                ["label"] = step.Label,
            }).ToArray()),
        }).ToArray()));

    protected override ParsedItems<Routine> Parse(byte[] bytes)
    {
        var (items, problem) = BackupEntryJson.ReadList(bytes, Format, Version, "routines", RoutineStore.MaxRoutines);
        if (items is null) return new([], [], problem);
        if (actions() is not { } registry) return new([], [], "Les actions des routines ne sont pas encore prêtes : réessayez dans un instant.");
        var routines = new List<Routine>();
        var rejected = new List<string>();
        foreach (var node in items)
        {
            if (node is not JsonObject obj || BackupEntryJson.Text(obj, "id") is not { } id || !IsRoutineId(id) || obj["steps"] is not JsonArray stepNodes)
            { rejected.Add("Une routine illisible a été ignorée."); continue; }
            var name = (BackupEntryJson.Text(obj, "name") ?? "").Trim();
            if (stepNodes.Count > Routine.MaxSteps) { rejected.Add($"« {Shorten(name)} » a trop d’étapes et a été ignorée."); continue; }
            var steps = new List<RoutineStep>();
            string? stepProblem = null;
            foreach (var stepNode in stepNodes)
            {
                if (ReadStep(stepNode) is { } step) steps.Add(step);
                else { stepProblem = "une étape est illisible"; break; }
            }
            var glyph = BackupEntryJson.Text(obj, "glyph");
            var routine = new Routine
            {
                Id = id,
                Name = name,
                // One icon character from Segoe Fluent Icons (a surrogate pair at most), never a text.
                Glyph = glyph is { Length: > 0 and <= 2 } && !glyph.Any(char.IsControl) ? glyph : Routine.DefaultGlyph,
                Alias = Routine.CleanAlias(BackupEntryJson.Text(obj, "alias")),
                Description = (BackupEntryJson.Text(obj, "description") ?? "").Trim(),
                Steps = steps,
            };
            // Checked as if built in the editor: shape, then every step against the actions this app has.
            var errors = stepProblem is null ? RoutineValidator.Validate(routine, registry) : [stepProblem];
            if (errors.Count > 0) { rejected.Add($"« {Shorten(name.Length > 0 ? name : "Routine")} » : {errors[0]}"); continue; }
            routines.Add(routine);
        }
        return new(routines, rejected);
    }

    private static RoutineStep? ReadStep(JsonNode? node)
    {
        if (node is not JsonObject obj || BackupEntryJson.Text(obj, "actionId") is not { Length: > 0 and <= 100 } actionId) return null;
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        if (obj["arguments"] is JsonObject values)
        {
            if (values.Count > MaxArguments) return null;
            foreach (var (key, value) in values)
            {
                if (key.Length is 0 or > 60 || value is not JsonValue text || !text.TryGetValue<string>(out var argument) || argument.Length > MaxArgumentLength) return null;
                arguments[key] = argument;
            }
        }
        else if (obj["arguments"] is not null) return null;
        var label = BackupEntryJson.Text(obj, "label");
        if (label is { Length: > Routine.MaxNameLength } || label?.Any(char.IsControl) == true) label = null;
        return new RoutineStep(actionId.Trim(), arguments, BackupEntryJson.Flag(obj, "continueOnError"), string.IsNullOrWhiteSpace(label) ? null : label.Trim());
    }

    private static bool IsRoutineId(string id) => id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit);

    private static string StepsOf(Routine routine) => JsonSerializer.Serialize(routine.Steps.Select(step => new object?[]
    {
        step.ActionId, step.Arguments.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new[] { pair.Key, pair.Value }), step.ContinueOnError, step.Label,
    }));

    protected override string KeyOf(Routine item) => item.Id;
    protected override string ContentOf(Routine item) => item.Name.ToLowerInvariant() + "\u0001" + StepsOf(item);
    protected override string VersionOf(Routine item) =>
        string.Join("\u0001", item.Name, StepsOf(item), item.Glyph, item.Alias ?? "", item.Description);
    protected override string TitleOf(Routine item) => item.Name;
    // Arguments may hold an address with a token in it: such a routine stays out unless the person chose otherwise.
    protected override string SensitiveTextOf(Routine item) =>
        string.Join("\n", item.Steps.SelectMany(step => step.Arguments.Values).Append(item.Description));

    protected override bool Add(Routine incoming, bool beside)
    {
        if (store() is not { } routines) return false;
        var routine = incoming;
        if (beside)
        {
            var suffix = " " + BesideMark("(importée)");
            var name = incoming.Name.Length + suffix.Length > Routine.MaxNameLength
                ? incoming.Name[..(Routine.MaxNameLength - suffix.Length)].TrimEnd() + suffix
                : incoming.Name + suffix;
            routine = incoming with { Id = "", Name = name, Alias = null };
        }
        // A normal add keeps the backup's identity (the launcher remembers routines by it). The id is never one of a
        // routine here: Classify matched it otherwise.
        return SaveWithoutAliasIfTaken(routines, routine);
    }

    protected override bool Replace(Routine mine, Routine incoming) =>
        store() is { } routines && SaveWithoutAliasIfTaken(routines, incoming with { Id = mine.Id });

    /// <summary>An alias already taken here: the routine comes without it rather than not at all. A routine kept in
    /// memory but not written (file too large, disk error) is said in the summary: it would be gone after a restart.</summary>
    private bool SaveWithoutAliasIfTaken(RoutineStore routines, Routine routine)
    {
        var saved = routines.Save(routine);
        if (!saved.Succeeded && routine.Alias is not null) saved = routines.Save(routine with { Alias = null });
        if (saved.Succeeded && saved.SaveError is { } error)
            ReportProblem($"Les routines n’ont pas pu être enregistrées sur le disque ({error}) : elles seront perdues au redémarrage.");
        return saved.Succeeded;
    }

    /// <summary>Only routines that can be trusted: a file that could not be read (locked, too large, too new) reads as
    /// fewer or no routines, and the other PCs must not remove theirs because of it. A damaged file set aside is the
    /// exception: the store starts empty and writable, and <see cref="SyncRecoveryMarks"/> has Pley Sync take the
    /// routines back from the other PCs.</summary>
    public override bool CanSync =>
        store() is { IsLoaded: true, IsReadOnly: false } routines && (routines.LoadProblem is null || routines.BrokenFilePath is not null)
        && actions() is not null;

    /// <summary>routines.json.broken-20261202-090000 (RoutineStore.MoveAside), still there after a restart.</summary>
    public override IReadOnlyList<string>? SyncRecoveryMarks =>
        store() is { } routines ? Sync.SetAsideFiles.All(routines.FilePath, Path.GetFileName(routines.FilePath) + ".broken-*") : null;

    protected override bool Remove(Routine mine) => store() is { } routines && routines.Delete(mine.Id);

    protected override int RemoveAll() => store() is { } routines ? routines.All.Count(routine => routines.Delete(routine.Id)) : 0;
}
