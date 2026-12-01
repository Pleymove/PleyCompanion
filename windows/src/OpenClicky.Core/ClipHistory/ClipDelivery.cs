//
//  ClipDelivery.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Putting a kept copy back: on the clipboard (« Copier »), or on the clipboard then Ctrl + V into the
//  window that was in front before Alt + Espace (« Coller »). The copy stays on the clipboard after a
//  paste, as in any clipboard manager. The paste follows the snippets' rule (SnippetInsertionPolicy):
//  only into the window the person started from, still in front, never a password field, never
//  PleyCompanion itself; a text also needs a text box (or an app that says nothing about its focus).
//  Anything else leaves the copy on the clipboard and says so. Nothing is ever sent anywhere else.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.ClipHistory;

public enum ClipDeliveryMode
{
    Paste,
    Copy,
}

public enum ClipDeliveryOutcome
{
    Pasted,
    Copied,
    /// <summary>A paste was asked but was not safe: the copy is on the clipboard instead.</summary>
    CopiedInstead,
    Failed,
}

public sealed record ClipDeliveryResult(ClipDeliveryOutcome Outcome, string Message);

public sealed class ClipDeliveryHost
{
    public required Func<nint> ForegroundWindow { get; init; }
    public required Func<nint, int> ProcessIdOfWindow { get; init; }
    public required Func<CancellationToken, Task<FocusedFieldSnapshot>> ReadFocusedFieldAsync { get; init; }
    /// <summary>Puts the copy on the clipboard (text, files or image). False when the clipboard could not be written.</summary>
    public required Func<ClipItem, bool> PutOnClipboard { get; init; }
    /// <summary>Ctrl + V to the app in front.</summary>
    public required Func<TextInsertionOutcome> SendPaste { get; init; }
    public required int OwnProcessId { get; init; }
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
}

public sealed class ClipDelivery(ClipDeliveryHost host)
{
    public static readonly TimeSpan FocusReturnTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FocusPollInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan FocusReadTimeout = TimeSpan.FromMilliseconds(400);

    public async Task<ClipDeliveryResult> DeliverAsync(ClipItem item, nint targetWindow, ClipDeliveryMode mode, CancellationToken cancellationToken = default)
    {
        try
        {
            if (mode == ClipDeliveryMode.Copy)
            {
                return host.PutOnClipboard(item)
                    ? new(ClipDeliveryOutcome.Copied, "Copié dans le presse-papiers.")
                    : new(ClipDeliveryOutcome.Failed, "Le presse-papiers est occupé par une autre application : rien n’a été copié.");
            }
            // The clipboard is prepared first (an image is read, decrypted and decoded), then the target is checked,
            // then checked once more right before Ctrl + V: a window that came in front meanwhile never gets the paste.
            if (!host.PutOnClipboard(item))
                return new(ClipDeliveryOutcome.Failed, "Le presse-papiers est occupé par une autre application : rien n’a été collé.");
            var refusal = await CheckTargetAsync(item, targetWindow, cancellationToken);
            if (refusal == SnippetInsertionRefusal.None && host.ForegroundWindow() != targetWindow)
                refusal = SnippetInsertionRefusal.TargetNoLongerInFront;
            if (refusal != SnippetInsertionRefusal.None)
            {
                AppLog.Write($"clipboard history: paste refused ({refusal}), copied instead");
                return new(ClipDeliveryOutcome.CopiedInstead, Explain(refusal));
            }
            if (host.SendPaste() == TextInsertionOutcome.LeftOnClipboard)
                return new(ClipDeliveryOutcome.CopiedInstead, "L’application n’a pas accepté le collage (elle s’exécute peut-être en administrateur) : la copie est dans le presse-papiers.");
            return new(ClipDeliveryOutcome.Pasted, "Collé.");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
        {
            AppLog.Write($"clipboard history: delivery failed ({error.GetType().Name})");
            return new(ClipDeliveryOutcome.Failed, "La copie n’a pas pu être collée ni copiée.");
        }
    }

    /// <summary>Waits briefly for the target to be back in front, then applies the rule.</summary>
    public async Task<SnippetInsertionRefusal> CheckTargetAsync(ClipItem item, nint targetWindow, CancellationToken cancellationToken = default)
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
        return Decide(item.Kind, targetWindow, targetProcessId, host.ForegroundWindow(), focus, host.OwnProcessId);
    }

    /// <summary>The snippets' rule; files and images may also go where there is no text box (Explorer, a canvas).</summary>
    public static SnippetInsertionRefusal Decide(ClipKind kind, nint targetWindow, int targetProcessId, nint foregroundWindow, FocusedFieldSnapshot focus, int ownProcessId)
    {
        var refusal = SnippetInsertionPolicy.Decide(targetWindow, targetProcessId, foregroundWindow, focus, ownProcessId);
        return refusal == SnippetInsertionRefusal.NoTextBox && kind is ClipKind.Files or ClipKind.Image ? SnippetInsertionRefusal.None : refusal;
    }

    public static string Explain(SnippetInsertionRefusal refusal) => refusal switch
    {
        SnippetInsertionRefusal.NoTarget or SnippetInsertionRefusal.OwnWindow => "Aucune application cible : la copie est dans le presse-papiers.",
        SnippetInsertionRefusal.TargetNoLongerInFront => "L’application d’origine n’est plus au premier plan : la copie est dans le presse-papiers.",
        SnippetInsertionRefusal.PasswordField => "Champ de mot de passe : rien n’a été collé, la copie est dans le presse-papiers.",
        SnippetInsertionRefusal.NoTextBox => "Aucune zone de texte active : la copie est dans le presse-papiers, collez-la avec Ctrl + V.",
        _ => "",
    };
}
