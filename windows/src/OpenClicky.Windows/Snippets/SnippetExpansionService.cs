//
//  SnippetExpansionService.cs
//  PleyCompanion (Extraits de texte)
//
//  Automatic expansion of abbreviations, off by default (Core/Snippets/SnippetExpansion.cs for the
//  rules). It listens to the keyboard monitor the companion already runs (no new hook), turns each
//  key into the characters it types with ToUnicodeEx in "do not change the keyboard state" mode
//  (flag 4, Windows 10 1607+), so French dead keys (^, ¨) keep working, and feeds the matcher. When an
//  abbreviation is complete and the guard agrees, the abbreviation is erased with Backspace and the
//  snippet goes in through dictation's paste, every keystroke marked so the monitor ignores it.
//  While switched off it only checks one boolean per key.
//

using System.Runtime.InteropServices;
using System.Text;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Snippets;
using OpenClicky.Windows.Dictation;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Snippets;

internal sealed class SnippetExpansionService : IDisposable
{
    /// <summary>The key reaches the app a moment after the hook reported it.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(35);
    private static readonly TimeSpan FocusReadTimeout = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ModifierReleaseTimeout = TimeSpan.FromMilliseconds(400);

    private readonly SnippetStore store;
    private readonly IGlobalKeyboardMonitor keyboard;
    private readonly IFrontmostAppObserver frontmostApp;
    private readonly IFocusedElementReader focusedElements;
    private readonly ITextInserter textInserter;
    private readonly object matcherLock = new();
    private readonly AbbreviationMatcher matcher = new();
    private volatile bool enabled;
    private volatile string? foregroundProcess;
    private int expanding;
    private bool subscribed;

    public SnippetExpansionService(SnippetStore store, IGlobalKeyboardMonitor keyboard, IFrontmostAppObserver frontmostApp,
                                   IFocusedElementReader focusedElements, ITextInserter textInserter)
    {
        this.store = store;
        this.keyboard = keyboard;
        this.frontmostApp = frontmostApp;
        this.focusedElements = focusedElements;
        this.textInserter = textInserter;
        store.Changed += ReloadAbbreviations;
        ReloadAbbreviations();
    }

    /// <summary>Raised after an expansion (or a refusal worth telling), with a French sentence. On a worker thread.</summary>
    public event Action<string>? Expanded;

    /// <summary>The clipboard's text, for {presse-papiers}; read only when the expanded snippet holds it.</summary>
    public Func<string?> ReadClipboardText { get; init; } = () => null;

    public bool IsEnabled => enabled;

    /// <summary>
    /// On: follow the keyboard. The monitor itself is started and stopped by the companion (it runs while the app runs);
    /// Start here is idempotent and only makes sure the hook is there.
    /// </summary>
    public void SetEnabled(bool on)
    {
        if (on == enabled) return;
        enabled = on;
        lock (matcherLock) matcher.Lose();
        if (on && !subscribed)
        {
            keyboard.KeyEvent += OnKey;
            frontmostApp.ForegroundChanged += OnForegroundChanged;
            subscribed = true;
            keyboard.Start();
            foregroundProcess = frontmostApp.CurrentWithoutUrl()?.ProcessName;
        }
        else if (!on && subscribed)
        {
            keyboard.KeyEvent -= OnKey;
            frontmostApp.ForegroundChanged -= OnForegroundChanged;
            subscribed = false;
        }
        AppLog.Write($"snippets: expansion {(on ? "on" : "off")}");
    }

    private void ReloadAbbreviations()
    {
        var snippets = store.All;
        lock (matcherLock) matcher.SetSnippets(snippets);
    }

    private void OnForegroundChanged(FrontAppInfo app)
    {
        foregroundProcess = app.ProcessName;
        lock (matcherLock) matcher.Break();
    }

    // MARK: keys (the monitor's dispatch thread)

    private void OnKey(RawKeyEvent key)
    {
        if (!enabled || !key.IsDown) return;
        SnippetExpansionCandidate? candidate;
        lock (matcherLock)
        {
            if (!matcher.HasAbbreviations) return;
            candidate = Follow(key);
        }
        if (candidate is not null && Interlocked.CompareExchange(ref expanding, 1, 0) == 0)
            _ = ExpandAsync(candidate, foregroundProcess);
    }

    /// <summary>What one key-down means for the matcher (under its lock).</summary>
    private SnippetExpansionCandidate? Follow(RawKeyEvent key)
    {
        var virtualKey = key.VirtualKey;
        if (VirtualKeys.IsModifier(virtualKey) || virtualKey == VirtualKeys.CapsLock) return null;
        if (key.IsInjected)
        {
            // Another program typed: what is before the caret is no longer known.
            matcher.Lose();
            return null;
        }
        var altGr = keyboard.IsKeyDown(VirtualKeys.RightAlt);
        var control = !altGr && (keyboard.IsKeyDown(VirtualKeys.LeftControl) || keyboard.IsKeyDown(VirtualKeys.RightControl));
        var alt = !altGr && keyboard.IsKeyDown(VirtualKeys.LeftAlt);
        var windows = keyboard.IsKeyDown(VirtualKeys.LeftWindows) || keyboard.IsKeyDown(VirtualKeys.RightWindows);
        if (control || alt || windows)
        {
            // A shortcut (Ctrl+V, Ctrl+Z, Alt+Tab…): the text may have changed in any way.
            matcher.Lose();
            return null;
        }
        switch (virtualKey)
        {
            case VirtualKeys.Back:
                matcher.OnBackspace();
                return null;
            case VirtualKeys.Return or VirtualKeys.Tab:
                matcher.Break();
                return null;
            case VirtualKeys.Escape or (>= 0x21 and <= 0x28) or 0x2D or 0x2E or (>= 0x70 and <= 0x87) or 0xE5:
                // Page keys, End, Home, arrows, Insert, Delete, F1–F24, an IME's processing key.
                matcher.Lose();
                return null;
        }
        var characters = Characters(key, altGr);
        if (characters is null)
        {
            matcher.Lose();
            return null;
        }
        return characters.Length == 0 ? null : matcher.OnCharacters(characters);
    }

    /// <summary>The characters the key types in the foreground window's layout; "" for none; null for a dead key.</summary>
    private string? Characters(RawKeyEvent key, bool altGr)
    {
        var state = new byte[256];
        if (keyboard.IsKeyDown(VirtualKeys.LeftShift) || keyboard.IsKeyDown(VirtualKeys.RightShift))
            state[VirtualKeys.Shift] = state[VirtualKeys.LeftShift] = 0x80;
        if (altGr)
            state[VirtualKeys.Control] = state[VirtualKeys.LeftControl] = state[VirtualKeys.Alt] = state[VirtualKeys.RightAlt] = 0x80;
        if ((GetKeyState(VirtualKeys.CapsLock) & 1) != 0) state[VirtualKeys.CapsLock] = 0x01;
        if ((GetKeyState(NumLock) & 1) != 0) state[NumLock] = 0x01;
        var thread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        var layout = GetKeyboardLayout(thread);
        var buffer = new StringBuilder(8);
        var count = ToUnicodeEx((uint)key.VirtualKey, (uint)key.ScanCode, state, buffer, buffer.Capacity, DoNotChangeKeyboardState, layout);
        if (count < 0) return null;
        if (count == 0) return "";
        var text = buffer.ToString(0, Math.Min(count, buffer.Length));
        // Control characters (Ctrl+letter leftovers, Backspace's \b) are not text.
        return text.Any(char.IsControl) ? "" : text;
    }

    // MARK: the expansion (a worker thread)

    private async Task ExpandAsync(SnippetExpansionCandidate candidate, string? processWhenTyped)
    {
        try
        {
            await Task.Delay(SettleDelay);
            var window = NativeMethods.GetForegroundWindow();
            var focus = await ReadFocusAsync();
            var refusal = SnippetExpansionGuard.Decide(enabled, focus, candidate.Abbreviation, Environment.ProcessId, processWhenTyped);
            if (refusal == SnippetExpansionRefusal.TextBeforeCaretDiffers)
            {
                // Some apps update what UI Automation reads a little after the key.
                await Task.Delay(TimeSpan.FromMilliseconds(80));
                focus = await ReadFocusAsync();
                refusal = SnippetExpansionGuard.Decide(enabled, focus, candidate.Abbreviation, Environment.ProcessId, processWhenTyped);
            }
            if (refusal != SnippetExpansionRefusal.None)
            {
                AppLog.Write($"snippets: expansion of a {candidate.CharactersToErase}-character abbreviation refused ({refusal})");
                return;
            }
            if (!await ModifiersReleasedAsync() || NativeMethods.GetForegroundWindow() != window || !FrontAppTextInserter.CanSendInputToForeground())
            {
                AppLog.Write("snippets: expansion skipped (keys held, window changed, or the app runs elevated)");
                return;
            }

            var erase = new List<NativeMethods.INPUT>();
            FrontAppTextInserter.AddModifierRelease(erase, FrontAppTextInserter.ModifiersReleasedBeforePaste);
            for (var i = 0; i < candidate.CharactersToErase; i++)
            {
                erase.Add(NativeMethods.VirtualKeyInput(VirtualKeys.Back, keyUp: false));
                erase.Add(NativeMethods.VirtualKeyInput(VirtualKeys.Back, keyUp: true));
            }
            if (NativeMethods.Send([.. erase]) != erase.Count)
            {
                AppLog.Write("snippets: expansion stopped, Windows refused the Backspace keys");
                return;
            }
            var text = SnippetText.Prepare(candidate.Snippet.Content, DateTimeOffset.Now, ReadClipboardText);
            var outcome = WindowsDictationHost.Paste(text, textInserter);
            store.RecordUse(candidate.Snippet.Id);
            AppLog.Write($"snippets: abbreviation expanded ({outcome})");
            Expanded?.Invoke(outcome == TextInsertionOutcome.Typed
                ? $"« {candidate.Snippet.Title} » inséré."
                : $"« {candidate.Snippet.Title} » est dans le presse-papiers : collez-le avec Ctrl + V.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"snippets: expansion failed ({error.GetType().Name}: {error.Message})");
        }
        finally
        {
            lock (matcherLock) matcher.Break();
            Interlocked.Exchange(ref expanding, 0);
        }
    }

    private async Task<FocusedFieldSnapshot> ReadFocusAsync()
    {
        using var timeout = new CancellationTokenSource(FocusReadTimeout);
        try { return await focusedElements.SnapshotAsync(timeout.Token); }
        catch (OperationCanceledException) { return FocusedFieldSnapshot.Unknown; }
    }

    /// <summary>Waits for Ctrl, Alt (AltGr) and Win to be let go, so Backspace is not Ctrl+Backspace.</summary>
    private async Task<bool> ModifiersReleasedAsync()
    {
        var waited = TimeSpan.Zero;
        var step = TimeSpan.FromMilliseconds(20);
        while (HeldModifier())
        {
            if (waited >= ModifierReleaseTimeout) return false;
            await Task.Delay(step);
            waited += step;
        }
        return true;

        bool HeldModifier() =>
            keyboard.IsKeyDown(VirtualKeys.LeftControl) || keyboard.IsKeyDown(VirtualKeys.RightControl) ||
            keyboard.IsKeyDown(VirtualKeys.LeftAlt) || keyboard.IsKeyDown(VirtualKeys.RightAlt) ||
            keyboard.IsKeyDown(VirtualKeys.LeftWindows) || keyboard.IsKeyDown(VirtualKeys.RightWindows);
    }

    public void Dispose()
    {
        SetEnabled(false);
        store.Changed -= ReloadAbbreviations;
    }

    private const int NumLock = 0x90;
    /// <summary>ToUnicodeEx flag 4: leave the keyboard state (and a pending dead key) as it is.</summary>
    private const uint DoNotChangeKeyboardState = 0x4;

    [DllImport("user32.dll")] private static extern short GetKeyState(int virtualKey);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint virtualKey, uint scanCode, byte[] keyState, StringBuilder buffer, int bufferSize, uint flags, nint layout);
}
