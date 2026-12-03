//
//  SnippetDelivery.cs
//  PleyCompanion (Extraits de texte)
//
//  Putting a snippet where the person asked: copied to the clipboard, or pasted into the app that
//  was in front before the launcher opened. The paste reuses dictation's own path (clipboard + Ctrl+V,
//  previous clipboard put back, a console gets keystrokes on one line). The rule that matters: text
//  is pasted only into the window the person started from, and only while it is still in front with a
//  text box (or an app that says nothing about its focus, as dictation does). Continuations stay on
//  the caller's thread (the UI thread), as dictation's paste does. Anything else, a
//  password field, PleyCompanion itself, another window that came up meanwhile, falls back to the
//  clipboard and says so. Nothing is ever typed into a window that was not the target.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Snippets;

public enum SnippetDeliveryMode
{
    /// <summary>Paste into the target window (falls back to the clipboard when that is not safe).</summary>
    Insert,
    /// <summary>Clipboard only.</summary>
    Copy,
}

public enum SnippetDeliveryOutcome
{
    Inserted,
    Copied,
    /// <summary>Insertion was asked but was not safe: the text is on the clipboard instead.</summary>
    CopiedInstead,
    Failed,
}

/// <summary>What happened, with a short French sentence for the status line or a notification.</summary>
public sealed record SnippetDeliveryResult(SnippetDeliveryOutcome Outcome, string Message);

/// <summary>Why a paste was refused (the policy's answer); None means it may go ahead.</summary>
public enum SnippetInsertionRefusal
{
    None,
    NoTarget,
    OwnWindow,
    TargetNoLongerInFront,
    PasswordField,
    NoTextBox,
}

/// <summary>The rule, alone, so it can be tested without any window.</summary>
public static class SnippetInsertionPolicy
{
    public static SnippetInsertionRefusal Decide(nint targetWindow, int targetProcessId, nint foregroundWindow, FocusedFieldSnapshot focus, int ownProcessId)
    {
        if (targetWindow == 0) return SnippetInsertionRefusal.NoTarget;
        if (targetProcessId == ownProcessId || focus.ProcessId == ownProcessId) return SnippetInsertionRefusal.OwnWindow;
        if (foregroundWindow != targetWindow) return SnippetInsertionRefusal.TargetNoLongerInFront;
        if (focus.IsSecure) return SnippetInsertionRefusal.PasswordField;
        // Editable, or unknown (the app exposes nothing to UI Automation): dictation pastes there too.
        if (!focus.IsEditable && focus.Role is not null) return SnippetInsertionRefusal.NoTextBox;
        return SnippetInsertionRefusal.None;
    }

    public static string Explain(SnippetInsertionRefusal refusal) => refusal switch
    {
        SnippetInsertionRefusal.NoTarget or SnippetInsertionRefusal.OwnWindow => "Aucune application cible : l’extrait est copié dans le presse-papiers.",
        SnippetInsertionRefusal.TargetNoLongerInFront => "L’application d’origine n’est plus au premier plan : l’extrait est copié dans le presse-papiers.",
        SnippetInsertionRefusal.PasswordField => "Champ de mot de passe : rien n’a été inséré, l’extrait est copié dans le presse-papiers.",
        SnippetInsertionRefusal.NoTextBox => "Aucune zone de texte active : l’extrait est copié, collez-le avec Ctrl + V.",
        _ => "",
    };
}

/// <summary>The platform's part (OpenClicky.Windows/Snippets/WindowsSnippetHost.cs), as functions so the logic is testable.</summary>
public sealed class SnippetDeliveryHost
{
    public required Func<nint> ForegroundWindow { get; init; }
    public required Func<nint, int> ProcessIdOfWindow { get; init; }
    public required Func<CancellationToken, Task<FocusedFieldSnapshot>> ReadFocusedFieldAsync { get; init; }
    /// <summary>Dictation's paste: clipboard + Ctrl+V into the app in front, or keystrokes on one line in a console.</summary>
    public required Func<string, TextInsertionOutcome> Paste { get; init; }
    public required Action<string> CopyToClipboard { get; init; }
    /// <summary>The clipboard's text, for {presse-papiers}; read only when a snippet holds it. Null when unavailable.</summary>
    public Func<string?> ReadClipboardText { get; init; } = () => null;
    public required int OwnProcessId { get; init; }
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;
}

public sealed class SnippetDelivery(SnippetStore store, SnippetDeliveryHost host)
{
    /// <summary>How long to wait for the target to come back in front after the launcher hides.</summary>
    public static readonly TimeSpan FocusReturnTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FocusPollInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan FocusReadTimeout = TimeSpan.FromMilliseconds(400);

    public async Task<SnippetDeliveryResult> DeliverAsync(Snippet snippet, nint targetWindow, SnippetDeliveryMode mode, CancellationToken cancellationToken = default)
    {
        var text = SnippetText.Prepare(snippet.Content, host.Now(), host.ReadClipboardText);
        try
        {
            if (mode == SnippetDeliveryMode.Copy)
            {
                host.CopyToClipboard(text);
                store.RecordUse(snippet.Id);
                return new(SnippetDeliveryOutcome.Copied, $"« {snippet.Title} » est copié dans le presse-papiers.");
            }

            var refusal = await CheckTargetAsync(targetWindow, cancellationToken);
            if (refusal != SnippetInsertionRefusal.None)
            {
                AppLog.Write($"snippets: paste refused ({refusal}), copied instead");
                host.CopyToClipboard(text);
                store.RecordUse(snippet.Id);
                return new(SnippetDeliveryOutcome.CopiedInstead, SnippetInsertionPolicy.Explain(refusal));
            }
            if (host.Paste(text) == TextInsertionOutcome.LeftOnClipboard)
            {
                // Windows drops keystrokes sent to an app that runs as administrator.
                store.RecordUse(snippet.Id);
                return new(SnippetDeliveryOutcome.CopiedInstead, "L’application n’a pas accepté le collage (elle s’exécute peut-être en administrateur) : l’extrait est dans le presse-papiers.");
            }
            store.RecordUse(snippet.Id);
            return new(SnippetDeliveryOutcome.Inserted, $"« {snippet.Title} » est inséré.");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
        {
            AppLog.Write($"snippets: delivery failed ({error.GetType().Name}: {error.Message})");
            return new(SnippetDeliveryOutcome.Failed, "L’extrait n’a pas pu être inséré ni copié.");
        }
    }

    /// <summary>Waits briefly for the target to be back in front, then applies <see cref="SnippetInsertionPolicy"/>.</summary>
    public async Task<SnippetInsertionRefusal> CheckTargetAsync(nint targetWindow, CancellationToken cancellationToken = default)
    {
        if (targetWindow == 0) return SnippetInsertionRefusal.NoTarget;
        var targetProcessId = host.ProcessIdOfWindow(targetWindow);
        if (targetProcessId == host.OwnProcessId) return SnippetInsertionRefusal.OwnWindow;
        var waited = TimeSpan.Zero;
        while (host.ForegroundWindow() != targetWindow && waited < FocusReturnTimeout)
        {
            await host.Delay(FocusPollInterval, cancellationToken);
            waited += FocusPollInterval;
        }
        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readTimeout.CancelAfter(FocusReadTimeout);
        FocusedFieldSnapshot focus;
        try { focus = await host.ReadFocusedFieldAsync(readTimeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { focus = FocusedFieldSnapshot.Unknown; }
        // Read the foreground last: the decision is about the window in front at the moment of the paste.
        return SnippetInsertionPolicy.Decide(targetWindow, targetProcessId, host.ForegroundWindow(), focus, host.OwnProcessId);
    }
}
