//
//  SnippetsModule.cs
//  PleyCompanion (Extraits de texte)
//
//  Everything the snippets need, built in one call for AppComposition:
//
//      snippets = SnippetsModule.Create(platform, preferences, Dispatcher.CurrentDispatcher);
//      launcherProviders.Register(snippets.LauncherProvider);
//      …
//      snippets.Dispose();   // when the app quits
//
//  It owns the store (%LOCALAPPDATA%\PleyCompanion\snippets\snippets.json), the launcher provider
//  ("Extraits", Enter inserts, Ctrl + Entrée copies), the management window, and the optional
//  abbreviation expansion, which follows the preference snippets.expansion.enabled (off by default).
//  It touches no shared file: no launcher, settings, theme or workflow change is needed beyond the
//  two lines above.
//

using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Snippets;
using OpenClicky.Windows.Dictation;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Snippets;

public sealed class SnippetsModule : IDisposable
{
    private readonly Dispatcher dispatcher;
    private readonly Preferences preferences;
    private readonly IDisposable preferenceObservation;
    private readonly SnippetExpansionService? expansion;
    private SnippetManagerWindow? manager;

    private SnippetsModule(SnippetStore store, SnippetDelivery delivery, SnippetExpansionService? expansion, Preferences preferences, Dispatcher dispatcher)
    {
        Store = store;
        this.expansion = expansion;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        LauncherProvider = new SnippetLauncherProvider(store, delivery,
            id => dispatcher.BeginInvoke(() => OpenManager(id)),
            () => dispatcher.BeginInvoke(() => OpenManager(null, createNew: true)));
        LauncherProvider.Delivered += result => AppLog.Write($"snippets: {result.Outcome}");
        preferenceObservation = preferences.Observe(SnippetPreferences.ExpansionEnabledKey, ApplyExpansionPreference);
        ApplyExpansionPreference();
    }

    public SnippetStore Store { get; }

    /// <summary>The clipboard's text, for {presse-papiers} when the manager copies a snippet.</summary>
    internal Func<string?> ReadClipboardText { get; private init; } = () => null;

    /// <summary>To register in the launcher (Id "snippets", Order 40, category « Extraits »).</summary>
    public SnippetLauncherProvider LauncherProvider { get; }

    /// <summary>Raised with a short French sentence after an insert, a copy or an expansion (any thread), for a notification.</summary>
    public event Action<string>? Notice;

    public bool ExpansionEnabled
    {
        get => preferences.GetBool(SnippetPreferences.ExpansionEnabledKey, SnippetPreferences.ExpansionEnabledDefault);
        set => preferences.Set(SnippetPreferences.ExpansionEnabledKey, value);
    }

    public static SnippetsModule Create(PlatformServices platform, Preferences preferences, Dispatcher dispatcher, string? filePath = null)
    {
        var store = new SnippetStore(filePath);
        var host = new SnippetDeliveryHost
        {
            ForegroundWindow = NativeMethods.GetForegroundWindow,
            ProcessIdOfWindow = window =>
            {
                NativeMethods.GetWindowThreadProcessId(window, out var processId);
                return (int)processId;
            },
            ReadFocusedFieldAsync = platform.FocusedElements.SnapshotAsync,
            Paste = text => WindowsDictationHost.Paste(text, platform.TextInserter),
            CopyToClipboard = platform.TextInserter.CopyToClipboard,
            ReadClipboardText = platform.Clipboard.GetText,
            OwnProcessId = Environment.ProcessId,
        };
        var expansion = new SnippetExpansionService(store, platform.KeyboardMonitor, platform.FrontmostApp, platform.FocusedElements, platform.TextInserter)
        {
            ReadClipboardText = platform.Clipboard.GetText,
        };
        var module = new SnippetsModule(store, new SnippetDelivery(store, host), expansion, preferences, dispatcher)
        {
            ReadClipboardText = platform.Clipboard.GetText,
        };
        module.LauncherProvider.Delivered += result =>
        {
            if (result.Outcome != SnippetDeliveryOutcome.Inserted) module.Notice?.Invoke(result.Message);
        };
        expansion.Expanded += message => module.Notice?.Invoke(message);
        return module;
    }

    /// <summary>
    /// The window and the launcher provider without the keyboard expansion, pasting nowhere (copies only): for the
    /// capture probe (SnippetProbe), which must not type into the CI desktop.
    /// </summary>
    internal static SnippetsModule CreateDetached(SnippetStore store, Preferences preferences, Dispatcher dispatcher)
    {
        var host = new SnippetDeliveryHost
        {
            ForegroundWindow = () => 0,
            ProcessIdOfWindow = _ => 0,
            ReadFocusedFieldAsync = _ => Task.FromResult(FocusedFieldSnapshot.Unknown),
            Paste = _ => TextInsertionOutcome.LeftOnClipboard,
            CopyToClipboard = _ => { },
            OwnProcessId = Environment.ProcessId,
        };
        return new SnippetsModule(store, new SnippetDelivery(store, host), null, preferences, dispatcher);
    }

    internal SnippetManagerWindow? ManagerWindow => manager;

    /// <summary>Opens (or brings forward) the management window; on a snippet, or on a new one. UI thread.</summary>
    public void OpenManager(Guid? snippetId = null, bool createNew = false)
    {
        if (manager is null)
        {
            manager = new SnippetManagerWindow(Store, this);
            manager.Closed += (_, _) => manager = null;
            manager.Show();
        }
        if (manager.WindowState == System.Windows.WindowState.Minimized) manager.WindowState = System.Windows.WindowState.Normal;
        manager.Activate();
        if (createNew) manager.StartNew();
        else if (snippetId is { } id) manager.Select(id);
    }

    private void ApplyExpansionPreference() =>
        dispatcher.BeginInvoke(() => expansion?.SetEnabled(ExpansionEnabled));

    public void Dispose()
    {
        preferenceObservation.Dispose();
        expansion?.Dispose();
        dispatcher.Invoke(() => manager?.Close());
    }
}
