// Dictée intelligente (0.14), côté Windows : les réglages (smart-dictation.json) branchés sur le
// contrôleur de dictée, les raccourcis globaux (RegisterHotKey sur une fenêtre message-only), le
// menu Ctrl + Alt + Maj + D, les commandes du lanceur et la fenêtre de réglages.
//
// La logique (modes, transformations, aperçu, copie seule, conservation) est dans
// Core/Dictation/Smart ; ce fichier ne fait que la relier à Windows. Un raccourci déjà pris par
// une autre application n'est pas enregistré : la fenêtre de réglages le signale, rien ne casse.

using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Dictation.Smart;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Windows.Dictation;

internal sealed class SmartDictationModule : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;
    /// <summary>Les identifiants de raccourci de ce module (ceux du marqueur et du lanceur sont ailleurs).</summary>
    private const int FirstHotkeyId = 0x5D10;

    private readonly Func<DictationTakeController?> controller;
    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private readonly Dictionary<int, string> registeredActions = [];
    private readonly Dictionary<string, string> hotkeyProblems = new(StringComparer.Ordinal);
    private HwndSource? hotkeyWindow;
    private SmartDictationWindow? window;
    private bool isDisposed;

    public SmartDictationStore Store { get; }

    /// <summary>Les raccourcis qui n'ont pas pu être enregistrés, par action.</summary>
    public IReadOnlyDictionary<string, string> HotkeyProblems => hotkeyProblems;

    public event Action? HotkeysChanged;

    public SmartDictationModule(Func<DictationTakeController?> controller, Preferences preferences, Dispatcher dispatcher, SmartDictationStore? store = null)
    {
        this.controller = controller;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        Store = store ?? new SmartDictationStore();
        Store.Changed += OnPreferencesChanged;
    }

    /// <summary>Après le démarrage du compagnon : le contrôleur reçoit les réglages, les raccourcis sont posés, l'historique trop ancien est effacé.</summary>
    public void Bind()
    {
        if (controller() is { } dictation)
        {
            dictation.SmartDictation = Store;
            Observe(dictation.PruneHistoryInBackgroundAsync(), "history pruning");
        }
        RegisterHotkeys();
        if (Store.LoadProblem is { } problem) AppLog.Write($"smart dictation: {problem}");
    }

    /// <summary>Les commandes du lanceur (Alt + Espace) : choisir un mode, récupérer la dernière dictée, ouvrir les réglages.</summary>
    public void RegisterLauncherTools(LocalToolRegistry tools)
    {
        tools.Register(new("smart-dictation", "Dictée intelligente : réglages, modes et consignes", OpenWindow));
        foreach (var mode in DictationModes.All)
        {
            tools.Register(new($"smart-dictation.mode.{mode.Id()}", $"Mode de dictée : {mode.Label()}", () => controller()?.SetSmartMode(mode)));
        }
        tools.Register(new("smart-dictation.copy-last", "Copier la dernière dictée", () => controller()?.CopyLastTake()));
    }

    // MARK: actions

    public void Run(string action)
    {
        if (isDisposed || controller() is not { } dictation) return;
        try
        {
            switch (action)
            {
                case SmartHotkeys.Menu:
                    SmartDictationMenu.Show(this, dictation);
                    break;
                case SmartHotkeys.NextMode:
                    dictation.CycleSmartMode();
                    break;
                case SmartHotkeys.PasteLast:
                    dictation.PasteLast();
                    break;
                case SmartHotkeys.CopyLast:
                    dictation.CopyLastTake();
                    break;
                default:
                    if (DictationModes.Transforms.FirstOrDefault(kind => SmartHotkeys.Transform(kind) == action) is var kind && SmartHotkeys.Transform(kind) == action)
                    {
                        Transform(kind);
                    }
                    break;
            }
        }
        catch (Exception error)
        {
            // Une erreur dans une action ne laisse jamais l'interface à moitié changée.
            AppLog.Write($"smart dictation: {action} failed: {error.GetType().Name}");
        }
    }

    public void Transform(SelectionTransformKind kind)
    {
        if (controller() is { } dictation) Observe(dictation.TransformSelectionAsync(kind), $"transform {kind.Id()}");
    }

    public void OpenWindow()
    {
        if (isDisposed) return;
        if (window is null)
        {
            window = new SmartDictationWindow(this, controller, preferences);
            window.Closed += (_, _) => window = null;
        }
        window.Show();
        if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
    }

    // MARK: hotkeys

    private void OnPreferencesChanged(SmartDictationPreferences preferences) => dispatcher.BeginInvoke(RegisterHotkeys);

    private void RegisterHotkeys()
    {
        if (isDisposed) return;
        if (hotkeyWindow is null)
        {
            hotkeyWindow = new HwndSource(new HwndSourceParameters("PleyCompanion smart dictation hotkeys") { ParentWindow = new nint(-3), WindowStyle = 0 });
            hotkeyWindow.AddHook(WindowProcedure);
        }
        foreach (var id in registeredActions.Keys) UnregisterHotKey(hotkeyWindow.Handle, id);
        registeredActions.Clear();
        hotkeyProblems.Clear();
        var resolved = SmartHotkeys.Resolve(Store.Current.Hotkeys);
        var nextId = FirstHotkeyId;
        foreach (var action in SmartHotkeys.Actions)
        {
            var id = nextId++;
            if (resolved[action] is not { } gesture) continue;
            var modifiers = (gesture.Control ? MOD_CONTROL : 0) | (gesture.Alt ? MOD_ALT : 0) | (gesture.Shift ? MOD_SHIFT : 0) | (gesture.Windows ? MOD_WIN : 0);
            if (RegisterHotKey(hotkeyWindow.Handle, id, modifiers | MOD_NOREPEAT, gesture.VirtualKey))
            {
                registeredActions[id] = action;
            }
            else
            {
                var error = Marshal.GetLastWin32Error();
                hotkeyProblems[action] = $"{gesture.Display} est déjà utilisé par une autre application.";
                AppLog.Write($"smart dictation: {gesture.Display} for {action} is taken (error {error})");
            }
        }
        AppLog.Write($"smart dictation: {registeredActions.Count} shortcut(s) registered, mode {Store.Current.ModeId}");
        HotkeysChanged?.Invoke();
    }

    private nint WindowProcedure(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WM_HOTKEY && registeredActions.TryGetValue((int)wParam, out var action))
        {
            handled = true;
            Run(action);
        }
        return 0;
    }

    private static async void Observe(Task task, string what)
    {
        try { await task; }
        catch (Exception error) { AppLog.Write($"smart dictation: {what} failed: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        Store.Changed -= OnPreferencesChanged;
        if (controller() is { } dictation && ReferenceEquals(dictation.SmartDictation, Store)) dictation.SmartDictation = null;
        window?.Close();
        if (hotkeyWindow is not null)
        {
            foreach (var id in registeredActions.Keys) UnregisterHotKey(hotkeyWindow.Handle, id);
            registeredActions.Clear();
            hotkeyWindow.RemoveHook(WindowProcedure);
            hotkeyWindow.Dispose();
            hotkeyWindow = null;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
