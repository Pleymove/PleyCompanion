using OpenClicky.Core.Extensions;
using OpenClicky.Core.Routines;

namespace OpenClicky.Core.Tests.Routines;

/// <summary>A registry of fake actions that record what ran, and a temporary folder removed afterwards.</summary>
internal sealed class FakeActions
{
    public const string Extension = "test.builtin";

    public List<string> Ran { get; } = [];

    public ActionRegistry Registry { get; } = new();

    /// <summary>When set, « test.slow » waits for it before finishing.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public FakeActions()
    {
        Add("test.ok", "Action réussie", run: args => ActionResult.Ok("Fait."));
        Add("test.fail", "Action en échec", run: _ => ActionResult.Failed("Impossible de faire ça."));
        Add("test.throw", "Action qui plante", run: _ => throw new InvalidOperationException("boom"));
        Add("test.sensitive", "Action sensible", sensitive: true, run: _ => ActionResult.Ok());
        Registry.Register(Extension, new ActionDefinition("test.slow", "Action lente", "", "", ExtensionPermission.PleyApp,
            async (args, context, cancellation) =>
            {
                lock (Ran) Ran.Add("test.slow");
                if (Gate is { } gate) await gate.Task.WaitAsync(cancellation);
                return ActionResult.Ok();
            }));
        Add(RoutineActionIds.AppsOpen, "Ouvrir une application", parameters: [new ActionParameter("app", "Application", ActionParameterKind.Application)]);
        Add(RoutineActionIds.WebOpen, "Ouvrir une page web", parameters: [new ActionParameter("url", "Adresse", ActionParameterKind.Url)],
            describe: args => $"Ouvrir {args["url"]}");
        Add(RoutineActionIds.FoldersOpen, "Ouvrir un dossier", parameters: [new ActionParameter("path", "Dossier", ActionParameterKind.Folder)]);
        Add(RoutineActionIds.FilesOpen, "Ouvrir un fichier", sensitive: true, parameters: [new ActionParameter("path", "Fichier", ActionParameterKind.File)]);
        Add(RoutineActionIds.NotesCreate, "Créer une note", parameters:
            [new ActionParameter("title", "Titre", ActionParameterKind.Text), new ActionParameter("text", "Texte", ActionParameterKind.Text, Required: false)]);
        Add(RoutineActionIds.ClipboardCopy, "Copier du texte", parameters: [new ActionParameter("text", "Texte", ActionParameterKind.Text)]);
        Add(RoutineActionIds.Wait, "Attendre", parameters: [new ActionParameter("seconds", "Secondes", ActionParameterKind.Number) { Minimum = 1, Maximum = 60 }]);
        Add(RoutineActionIds.Notice, "Afficher un message", parameters: [new ActionParameter("text", "Message", ActionParameterKind.Text)]);
    }

    private void Add(string id, string title, bool sensitive = false, IReadOnlyList<ActionParameter>? parameters = null,
        Func<ActionArguments, ActionResult>? run = null, Func<ActionArguments, string>? describe = null)
    {
        Registry.Register(Extension, new ActionDefinition(id, title, "", "", ExtensionPermission.PleyApp,
            (args, context, cancellation) =>
            {
                lock (Ran) Ran.Add(id);
                return Task.FromResult((run ?? (_ => ActionResult.Ok()))(args));
            })
        {
            IsSensitive = sensitive,
            Parameters = parameters ?? [],
            Describe = describe,
        });
    }

    public static RoutineStep Step(string actionId, bool continueOnError = false, string? label = null, params (string Key, string Value)[] args) =>
        new(actionId, args.ToDictionary(a => a.Key, a => a.Value), continueOnError, label);

    public static Routine Routine(string name, params RoutineStep[] steps) => new()
    {
        Id = Core.Routines.Routine.NewId(),
        Name = name,
        Steps = steps,
    };

    public static Func<ActionDefinition, string, Task<bool>> Accept { get; } = (_, _) => Task.FromResult(true);

    public static Func<ActionDefinition, string, Task<bool>> Refuse { get; } = (_, _) => Task.FromResult(false);
}

internal sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pley-routines-" + Guid.NewGuid().ToString("N"));

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Reports synchronously (Progress&lt;T&gt; would post to the thread pool).</summary>
internal sealed class ListProgress<T> : IProgress<T>
{
    public List<T> Values { get; } = [];

    public void Report(T value)
    {
        lock (Values) Values.Add(value);
    }
}
