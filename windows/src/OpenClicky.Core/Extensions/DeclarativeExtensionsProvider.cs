// The launcher rows of local (declarative) extensions. One provider for all of them, registered once under the id
// « extensions », so an extension turned on, off or added after a reload shows at the next keystroke.
//
// A command is found by its title or by one of its keywords. Typed after a keyword (« wiki paris »), the rest of the
// query becomes {query}. Running a command never starts a process: it opens an address that stays on the host the
// manifest names, copies a text, or runs an action of the common registry that the manifest has the permission for.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Extensions;

public sealed class DeclarativeExtensionsProvider(ExtensionHost host) : ILauncherProvider
{
    public const string ProviderId = "extensions";
    public const string CategoryName = "Extensions";

    public string Id => ProviderId;

    /// <summary>After every built-in module.</summary>
    public int Order => 70;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (query.IsEmpty) return [];
        var rows = new List<LauncherItem>();
        foreach (var manifest in host.ActiveLocalManifests())
        {
            foreach (var command in manifest.Commands)
            {
                if (command.Run is null) continue;
                if (command.Keywords.Contains(query.Keyword.ToLowerInvariant()))
                {
                    rows.Add(Row(manifest, command, query.Argument, 100));
                    continue;
                }
                var score = Math.Max(LauncherSearch.Score(command.Title, query.Trimmed),
                    command.Keywords.Select(k => LauncherSearch.Score(k, query.Trimmed)).DefaultIfEmpty(0).Max() - 5);
                if (score > 1) rows.Add(Row(manifest, command, "", score));
            }
        }
        return rows;
    }

    public LauncherItem? Find(string id)
    {
        if (!id.StartsWith(ProviderId + ":", StringComparison.Ordinal)) return null;
        var parts = id[(ProviderId.Length + 1)..].Split('/', 2);
        if (parts.Length != 2) return null;
        var manifest = host.ActiveLocalManifests().FirstOrDefault(m => m.Id == parts[0]);
        var command = manifest?.Commands.FirstOrDefault(c => c.Id == parts[1] && c.Run is not null);
        return manifest is null || command is null ? null : Row(manifest, command, "", 50);
    }

    private LauncherItem Row(ExtensionManifest manifest, ExtensionCommand command, string argument, int score)
    {
        var subtitle = argument.Length > 0 ? $"{command.Title} · {argument}" : command.Subtitle.Length > 0 ? command.Subtitle : manifest.Name;
        var actions = command.Actions.Select(action => new LauncherAction(action.Title, invocation => Run(manifest, command.Id, action.Run, argument, invocation))
        {
            Glyph = action.Run.Kind == ExtensionRunKind.CopyText ? "" : null,
        }).ToList();
        return new LauncherItem(
            $"{ProviderId}:{manifest.Id}/{command.Id}",
            argument.Length > 0 ? $"{command.Title} : {argument}" : command.Title,
            subtitle,
            command.Glyph != ExtensionManifestReader.DefaultGlyph ? command.Glyph : manifest.Glyph,
            CategoryName,
            score,
            new LauncherAction(HintOf(command.Run!), invocation => Run(manifest, command.Id, command.Run!, argument, invocation)))
        {
            Actions = actions,
            // A row built from what was typed cannot be found again: never remembered.
            IsPrivate = argument.Length > 0,
        };
    }

    private static string HintOf(ExtensionRun run) => run.Kind switch
    {
        ExtensionRunKind.OpenUrl => "Ouvrir",
        ExtensionRunKind.CopyText => "Copier",
        _ => "Exécuter",
    };

    private void Run(ExtensionManifest manifest, string commandId, ExtensionRun run, string argument, LauncherInvocation? invocation = null) =>
        RunAsync(manifest, commandId, run, argument, invocation?.CopyText).ContinueWith(task =>
        {
            if (task.Exception is { } error) host.Fail(manifest.Id, commandId, error.GetBaseException());
        }, TaskScheduler.Default);

    /// <summary>Runs one declarative run; the result's message is shown when it failed.</summary>
    internal async Task<ActionResult> RunAsync(ExtensionManifest manifest, string commandId, ExtensionRun run, string argument, Action<string>? copy)
    {
        if (!host.IsActive(manifest.Id)) return ActionResult.Failed("Extension désactivée.");
        string Setting(string key) => host.Setting(manifest.Id, key);
        ActionResult result;
        switch (run.Kind)
        {
            case ExtensionRunKind.OpenUrl:
            {
                var address = ExtensionTemplate.Fill(run.Template, argument, Setting, encode: true);
                var expectedHost = ExtensionTemplate.TemplateHost(run.Template);
                if (!manifest.Allows(ExtensionPermission.WebOpen)) result = ActionResult.Failed("Permission « web.open » manquante.");
                else if (!ExtensionTemplate.IsSafeUrl(address, out var url) || expectedHost is null || !string.Equals(url!.Host, expectedHost, StringComparison.OrdinalIgnoreCase))
                    result = ActionResult.Failed("Adresse refusée.");
                else result = host.OpenUrl(url) ? ActionResult.Ok() : ActionResult.Failed("Le navigateur n’a pas pu être ouvert.");
                break;
            }
            case ExtensionRunKind.CopyText:
                if (!manifest.Allows(ExtensionPermission.ClipboardWrite)) result = ActionResult.Failed("Permission « clipboard.write » manquante.");
                else if (copy is null) result = ActionResult.Failed("Copie impossible ici.");
                else { copy(ExtensionTemplate.Fill(run.Template, argument, Setting, encode: false)); result = ActionResult.Ok(); }
                break;
            default:
            {
                var action = host.Actions.Find(run.ActionId);
                if (action is null) result = ActionResult.Failed($"Action inconnue : « {run.ActionId} ».");
                else if (!manifest.Allows(action.Permission)) result = ActionResult.Failed($"Permission « {action.Permission.Name()} » manquante.");
                else
                {
                    var arguments = run.Arguments.ToDictionary(pair => pair.Key, pair => ExtensionTemplate.Fill(pair.Value, argument, Setting, encode: false), StringComparer.Ordinal);
                    result = await host.Actions.RunAsync(run.ActionId, new ActionArguments(arguments), null, host.Confirm).ConfigureAwait(false);
                }
                break;
            }
        }
        if (!result.Succeeded) host.Notify($"{manifest.Name} : {result.Message}");
        return result;
    }
}
