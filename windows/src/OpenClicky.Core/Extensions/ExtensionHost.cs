// The extension host: every extension, built-in or local, goes through it before it reaches the launcher or the
// action registry.
//
// - Built-in extensions bring the launcher providers and actions PleyCompanion already had (same provider ids, same
//   order, same keywords), so remembered favourites, aliases and shortcuts keep working. They are on by default.
// - Local extensions are manifests only (no code). They are off until the person turns them on in the management
//   window, which shows their permissions first; a new version asking for more permissions is turned off again
//   until approved. Nothing is ever downloaded.
// - Isolation: a provider or an action that throws is caught and logged; after MaxFailures failures in a row its
//   extension is suspended for the session (the launcher keeps working without it) until it is turned on again.
//   Clipboard copies go through the host and are refused to an extension without « clipboard.write ».
// - Turning an extension off takes effect at the next keystroke: its rows and its actions disappear.

using System.Diagnostics;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Extensions;

public enum ExtensionStatus
{
    Enabled,
    Disabled,

    /// <summary>Needs a newer PleyCompanion (manifest minAppVersion).</summary>
    Incompatible,

    /// <summary>Its manifest did not pass the checks; never loaded.</summary>
    Invalid,

    /// <summary>Failed too often this session; turned off until the person turns it on again.</summary>
    Suspended,

    /// <summary>A local extension whose new version asks for permissions not yet approved.</summary>
    NeedsApproval,
}

/// <summary>One extension as the management window shows it.</summary>
public sealed record ExtensionInfo(string Id, ExtensionManifest? Manifest, bool IsBuiltIn, ExtensionStatus Status)
{
    public string Name => Manifest?.Name ?? Id;
    public string? Folder { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public string? LastError { get; init; }
    public int SlowCalls { get; init; }
    public IReadOnlyList<ExtensionPermission> PendingPermissions { get; init; } = [];

    public string StatusText => Status switch
    {
        ExtensionStatus.Enabled => "Activée",
        ExtensionStatus.Disabled => "Désactivée",
        ExtensionStatus.Incompatible => $"Nécessite PleyCompanion {Manifest?.MinAppVersion} ou plus récent",
        ExtensionStatus.Invalid => "Manifeste invalide",
        ExtensionStatus.Suspended => "Suspendue après des erreurs",
        ExtensionStatus.NeedsApproval => "Nouvelles permissions à approuver",
        _ => "",
    };
}

public sealed class ExtensionHost
{
    /// <summary>Failures in a row before an extension is suspended for the session.</summary>
    public const int MaxFailures = 3;

    /// <summary>A quick provider slower than this is counted as slow (shown in the management window).</summary>
    public static readonly TimeSpan SlowSearch = TimeSpan.FromMilliseconds(40);

    private sealed class Entry
    {
        public required string Id;
        public ExtensionManifest? Manifest;
        public bool IsBuiltIn;
        public string? Folder;
        public IReadOnlyList<string> Errors = [];
        public readonly List<ILauncherProvider> Providers = [];
        public readonly List<IAsyncLauncherProvider> AsyncProviders = [];
        public int FailuresInARow;
        public bool Suspended;
        public string? LastError;
        public int SlowCalls;
    }

    private readonly object gate = new();
    private readonly List<Entry> entries = [];
    private readonly ExtensionStateStore state;
    private readonly string appVersion;
    private readonly Action<string> log;
    private DeclarativeExtensionsProvider? declarative;

    /// <summary>Opens an http(s) address in the default browser; set by the app (IDesktopActionExecutor.OpenUrl).</summary>
    public Func<Uri, bool> OpenUrl { get; set; } = _ => false;

    /// <summary>Asks the person before a sensitive action run from a local extension; refused when not set.</summary>
    public Func<ActionDefinition, string, Task<bool>>? Confirm { get; set; }

    public ExtensionHost(ExtensionStateStore state, ActionRegistry actions, string appVersion, Action<string>? log = null)
    {
        this.state = state;
        Actions = actions;
        this.appVersion = appVersion;
        this.log = log ?? (_ => { });
        actions.SetAvailability(IsActive);
    }

    public ActionRegistry Actions { get; }

    /// <summary>Raised after an extension was turned on or off, suspended, or the local ones reloaded; on the caller's thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when an extension failed while the person used it (a short French sentence for a notice).</summary>
    public event Action<string>? Failed;

    // MARK: - Adding extensions

    /// <summary>
    /// A built-in extension: its manifest (built in code) and what it brings. Providers keep their own id and order.
    /// Returns the manifest's errors (empty when it was added).
    /// </summary>
    public IReadOnlyList<string> AddBuiltIn(ExtensionManifest manifest, IEnumerable<ILauncherProvider>? providers = null,
        IEnumerable<IAsyncLauncherProvider>? asyncProviders = null, IEnumerable<ActionDefinition>? actions = null)
    {
        var entry = new Entry { Id = manifest.Id, Manifest = manifest, IsBuiltIn = true };
        lock (gate)
        {
            if (entries.Any(e => e.Id == manifest.Id)) throw new InvalidOperationException($"An extension named {manifest.Id} is already added.");
            entry.Providers.AddRange(providers ?? []);
            entry.AsyncProviders.AddRange(asyncProviders ?? []);
            entries.Add(entry);
        }
        foreach (var action in actions ?? []) Actions.Register(manifest.Id, action);
        return [];
    }

    /// <summary>
    /// Reads the local extensions: one folder per extension under <paramref name="directory"/>, holding an
    /// extension.json whose id is the folder's name. Replaces the local extensions read before. Never throws.
    /// </summary>
    public void LoadLocal(string directory)
    {
        var found = new List<Entry>();
        try
        {
            if (Directory.Exists(directory))
            {
                foreach (var folder in Directory.EnumerateDirectories(directory).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(100))
                {
                    var file = Path.Combine(folder, ExtensionManifestReader.FileName);
                    var name = Path.GetFileName(folder);
                    if (!File.Exists(file)) continue;
                    var entry = new Entry { Id = name, Folder = folder };
                    try
                    {
                        var info = new FileInfo(file);
                        var result = info.Length > ExtensionManifestReader.MaxBytes
                            ? new ExtensionManifestResult(null, [$"Le fichier extension.json dépasse {ExtensionManifestReader.MaxBytes / 1024} Ko."])
                            : ExtensionManifestReader.Read(File.ReadAllText(file));
                        if (result.Manifest is { } manifest && manifest.Id != name)
                            result = new ExtensionManifestResult(null, [$"Le dossier doit porter le nom de l’identifiant « {manifest.Id} »."]);
                        entry.Manifest = result.Manifest;
                        entry.Errors = result.Errors;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        entry.Errors = ["Le fichier extension.json ne peut pas être lu."];
                    }
                    catch (Exception error)
                    {
                        // One odd manifest never stops the others from loading.
                        entry.Manifest = null;
                        entry.Errors = ["Le fichier extension.json n’a pas pu être analysé."];
                        log($"extensions: {name} failed to parse: {error.GetType().Name}");
                    }
                    found.Add(entry);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"extensions: cannot list {directory}: {error.GetType().Name}");
        }
        lock (gate)
        {
            entries.RemoveAll(e => !e.IsBuiltIn);
            foreach (var entry in found)
            {
                if (entries.Any(e => e.Id == entry.Id)) { entry.Manifest = null; entry.Errors = ["Cet identifiant est déjà utilisé par une autre extension."]; }
                entries.Add(entry);
            }
        }
        log($"extensions: {found.Count} local extension(s) read, {found.Count(e => e.Manifest is null)} invalid");
        Changed?.Invoke();
    }

    /// <summary>
    /// Registers every built-in provider (wrapped, same id and order) and the local extensions' provider in the
    /// launcher's registry. Called once, after the built-in extensions were added.
    /// </summary>
    public void RegisterInto(LauncherProviderRegistry registry)
    {
        List<Entry> builtIn;
        lock (gate) builtIn = entries.Where(e => e.IsBuiltIn).ToList();
        foreach (var entry in builtIn)
        {
            foreach (var provider in entry.Providers) registry.Register(new GuardedLauncherProvider(this, entry.Id, provider));
            foreach (var provider in entry.AsyncProviders) registry.Register(new GuardedAsyncLauncherProvider(this, entry.Id, provider));
        }
        declarative ??= new DeclarativeExtensionsProvider(this);
        registry.Register(declarative);
    }

    /// <summary>
    /// Moves the providers the app registered for its modules into the launcher's registry: a provider whose id
    /// belongs to a built-in extension (<paramref name="extensionOfProvider"/>, by default
    /// <see cref="BuiltInExtensions.ProviderOwners"/>) is wrapped under it, same id and order; any other provider is
    /// registered unchanged, so a module added later keeps working before it gets a manifest. Then the local
    /// extensions' provider. Called once at startup.
    /// </summary>
    public void Adopt(LauncherProviderRegistry modules, LauncherProviderRegistry target, IReadOnlyDictionary<string, string>? extensionOfProvider = null)
    {
        extensionOfProvider ??= BuiltInExtensions.ProviderOwners;
        bool Owned(string providerId, out string extensionId)
        {
            lock (gate)
            {
                extensionId = extensionOfProvider.TryGetValue(providerId, out var owner) && entries.Any(e => e.IsBuiltIn && e.Id == owner) ? owner : "";
                return extensionId.Length > 0;
            }
        }
        foreach (var provider in modules.Providers)
            target.Register(Owned(provider.Id, out var owner) ? new GuardedLauncherProvider(this, owner, provider) : provider);
        foreach (var provider in modules.AsyncProviders)
            target.Register(Owned(provider.Id, out var owner) ? new GuardedAsyncLauncherProvider(this, owner, provider) : provider);
        declarative ??= new DeclarativeExtensionsProvider(this);
        if (!target.Has(declarative.Id)) target.Register(declarative);
    }

    /// <summary>A provider added after <see cref="Adopt"/> (a module built later), guarded under a built-in extension.</summary>
    public ILauncherProvider Wrap(string extensionId, ILauncherProvider provider) => new GuardedLauncherProvider(this, extensionId, provider);

    // MARK: - State

    public IReadOnlyList<ExtensionInfo> Extensions
    {
        get
        {
            lock (gate)
            {
                return entries
                    .OrderBy(e => e.IsBuiltIn ? 0 : 1).ThenBy(e => e.Manifest?.Name ?? e.Id, StringComparer.CurrentCulture)
                    .Select(e => new ExtensionInfo(e.Id, e.Manifest, e.IsBuiltIn, StatusOf(e))
                    {
                        Folder = e.Folder,
                        Errors = e.Errors,
                        LastError = e.LastError,
                        SlowCalls = e.SlowCalls,
                        PendingPermissions = Pending(e),
                    })
                    .ToList();
            }
        }
    }

    public ExtensionInfo? Find(string id) => Extensions.FirstOrDefault(e => e.Id == id);

    /// <summary>True when the extension's rows and actions can be used now.</summary>
    public bool IsActive(string id)
    {
        lock (gate) return entries.FirstOrDefault(e => e.Id == id) is { } entry && StatusOf(entry) == ExtensionStatus.Enabled;
    }

    /// <summary>
    /// Turns an extension on. For a local one this approves every permission its manifest asks for (the management
    /// window showed them first). Clears a suspension. False when it cannot be turned on (invalid, incompatible).
    /// </summary>
    public bool Enable(string id)
    {
        lock (gate)
        {
            if (entries.FirstOrDefault(e => e.Id == id) is not { Manifest: { } manifest } entry) return false;
            if (!ExtensionVersion.IsCompatible(manifest.MinAppVersion, appVersion)) return false;
            entry.Suspended = false;
            entry.FailuresInARow = 0;
            entry.LastError = null;
            state.Update(id, decision =>
            {
                decision.Enabled = true;
                if (!entry.IsBuiltIn) decision.GrantedPermissions = manifest.Permissions.Select(p => p.Name()).ToList();
            });
        }
        log($"extensions: {id} turned on");
        Changed?.Invoke();
        return true;
    }

    public void Disable(string id)
    {
        lock (gate)
        {
            if (!entries.Any(e => e.Id == id)) return;
            state.Update(id, decision => decision.Enabled = false);
        }
        log($"extensions: {id} turned off");
        Changed?.Invoke();
    }

    /// <summary>The extension's setting, or its default.</summary>
    public string Setting(string id, string key)
    {
        ExtensionSetting? definition;
        lock (gate) definition = entries.FirstOrDefault(e => e.Id == id)?.Manifest?.Settings.FirstOrDefault(s => s.Key == key);
        if (definition is null) return "";
        return state.Get(id)?.Settings.TryGetValue(key, out var value) == true && IsAllowed(definition, value) ? value : definition.Default;
    }

    /// <summary>Stores a setting; refused (false) when the value is not one the setting accepts.</summary>
    public bool SetSetting(string id, string key, string value)
    {
        ExtensionSetting? definition;
        lock (gate) definition = entries.FirstOrDefault(e => e.Id == id)?.Manifest?.Settings.FirstOrDefault(s => s.Key == key);
        if (definition is null || !IsAllowed(definition, value)) return false;
        state.Update(id, decision => decision.Settings[key] = value);
        Changed?.Invoke();
        return true;
    }

    private static bool IsAllowed(ExtensionSetting setting, string? value) => value is not null && setting.Kind switch
    {
        ExtensionSettingKind.Toggle => value is "true" or "false",
        ExtensionSettingKind.Choice => setting.Choices.Contains(value),
        _ => value.Length <= 500 && !value.Any(c => char.IsControl(c)),
    };

    private ExtensionStatus StatusOf(Entry entry)
    {
        if (entry.Manifest is not { } manifest) return ExtensionStatus.Invalid;
        if (!ExtensionVersion.IsCompatible(manifest.MinAppVersion, appVersion)) return ExtensionStatus.Incompatible;
        if (entry.Suspended) return ExtensionStatus.Suspended;
        var decision = state.Get(entry.Id);
        if (entry.IsBuiltIn) return decision?.Enabled == false ? ExtensionStatus.Disabled : ExtensionStatus.Enabled;
        if (decision?.Enabled != true) return ExtensionStatus.Disabled;
        return Pending(entry).Count > 0 ? ExtensionStatus.NeedsApproval : ExtensionStatus.Enabled;
    }

    private List<ExtensionPermission> Pending(Entry entry)
    {
        if (entry.IsBuiltIn || entry.Manifest is not { } manifest) return [];
        var granted = state.Get(entry.Id)?.GrantedPermissions ?? [];
        return manifest.Permissions.Where(p => !granted.Contains(p.Name())).ToList();
    }

    // MARK: - Isolation

    internal ExtensionManifest? ManifestOf(string id)
    {
        lock (gate) return entries.FirstOrDefault(e => e.Id == id)?.Manifest;
    }

    internal IReadOnlyList<ExtensionManifest> ActiveLocalManifests()
    {
        lock (gate) return entries.Where(e => !e.IsBuiltIn && e.Manifest is not null && StatusOf(e) == ExtensionStatus.Enabled).Select(e => e.Manifest!).ToList();
    }

    internal void Succeeded(string id, TimeSpan elapsed)
    {
        lock (gate)
        {
            if (entries.FirstOrDefault(e => e.Id == id) is not { } entry) return;
            entry.FailuresInARow = 0;
            if (elapsed > SlowSearch) entry.SlowCalls++;
        }
    }

    internal void Notify(string message) => Failed?.Invoke(message);

    internal void Fail(string id, string where, Exception error)
    {
        var suspended = false;
        string name;
        lock (gate)
        {
            if (entries.FirstOrDefault(e => e.Id == id) is not { } entry) return;
            name = entry.Manifest?.Name ?? id;
            entry.FailuresInARow++;
            entry.LastError = $"{where} : {error.GetType().Name}";
            if (entry.FailuresInARow >= MaxFailures && !entry.Suspended) suspended = entry.Suspended = true;
        }
        log($"extensions: {id} failed in {where}: {error.GetType().Name}: {error.Message}");
        if (suspended)
        {
            log($"extensions: {id} suspended after {MaxFailures} failures in a row");
            Failed?.Invoke($"L’extension « {name} » a été suspendue après plusieurs erreurs. Réactivez-la dans la gestion des extensions.");
            Changed?.Invoke();
        }
    }

    /// <summary>The item with every action guarded and its clipboard copies checked against the manifest.</summary>
    internal LauncherItem Guard(string extensionId, LauncherItem item)
    {
        var mayCopy = ManifestOf(extensionId)?.Allows(ExtensionPermission.ClipboardWrite) == true;
        LauncherAction Wrap(LauncherAction action) => action with
        {
            Run = invocation =>
            {
                var copy = invocation.CopyText;
                var guarded = invocation with
                {
                    CopyText = text =>
                    {
                        if (mayCopy) copy(text);
                        else Fail(extensionId, "copie", new ExtensionPermissionException(extensionId, ExtensionPermission.ClipboardWrite));
                    },
                };
                try
                {
                    action.Run(guarded);
                    Succeeded(extensionId, TimeSpan.Zero);
                }
                catch (Exception error)
                {
                    Fail(extensionId, action.Hint, error);
                    Failed?.Invoke($"« {action.Hint} » n’a pas fonctionné.");
                }
            },
        };
        return item with
        {
            Primary = Wrap(item.Primary),
            Secondary = item.Secondary is { } secondary ? Wrap(secondary) : null,
            Actions = item.Actions.Count == 0 ? item.Actions : item.Actions.Select(Wrap).ToList(),
        };
    }

    // MARK: - Wrappers

    private sealed class GuardedLauncherProvider(ExtensionHost host, string extensionId, ILauncherProvider inner) : ILauncherProvider
    {
        public string Id => inner.Id;
        public int Order => inner.Order;

        public IEnumerable<LauncherItem> Search(LauncherQuery query)
        {
            if (!host.IsActive(extensionId)) return [];
            var watch = Stopwatch.StartNew();
            try
            {
                var rows = inner.Search(query).Select(item => host.Guard(extensionId, item)).ToList();
                host.Succeeded(extensionId, watch.Elapsed);
                return rows;
            }
            catch (Exception error)
            {
                host.Fail(extensionId, "recherche", error);
                return [];
            }
        }

        public bool ClaimsQuery(LauncherQuery query)
        {
            if (!host.IsActive(extensionId)) return false;
            try { return inner.ClaimsQuery(query); }
            catch (Exception error) { host.Fail(extensionId, "mot-clé", error); return false; }
        }

        public LauncherItem? Find(string id)
        {
            if (!host.IsActive(extensionId)) return null;
            try { return inner.Find(id) is { } item ? host.Guard(extensionId, item) : null; }
            catch (Exception error) { host.Fail(extensionId, "rappel", error); return null; }
        }

        /// <summary>The launcher is opening: the module may start its own refresh (the open windows).</summary>
        public void Prepare()
        {
            if (!host.IsActive(extensionId)) return;
            try { inner.Prepare(); }
            catch (Exception error) { host.Fail(extensionId, "préparation", error); }
        }
    }

    private sealed class GuardedAsyncLauncherProvider(ExtensionHost host, string extensionId, IAsyncLauncherProvider inner) : IAsyncLauncherProvider
    {
        public string Id => inner.Id;
        public int Order => inner.Order;
        public int MinimumQueryLength => inner.MinimumQueryLength;
        public TimeSpan Debounce => inner.Debounce;

        public async Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken cancellation)
        {
            if (!host.IsActive(extensionId)) return [];
            try
            {
                var rows = await inner.SearchAsync(query, cancellation).ConfigureAwait(false) ?? [];
                host.Succeeded(extensionId, TimeSpan.Zero);
                return rows.Where(item => item is not null).Select(item => host.Guard(extensionId, item)).ToList();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                host.Fail(extensionId, "recherche", error);
                return [];
            }
        }

        public async Task<LauncherItem?> FindAsync(string id, CancellationToken cancellation)
        {
            if (!host.IsActive(extensionId)) return null;
            try { return await inner.FindAsync(id, cancellation).ConfigureAwait(false) is { } item ? host.Guard(extensionId, item) : null; }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
            catch (Exception error) { host.Fail(extensionId, "rappel", error); return null; }
        }
    }
}
