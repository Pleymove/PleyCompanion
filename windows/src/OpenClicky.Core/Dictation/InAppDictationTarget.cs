// A text box of PleyCompanion itself that takes a dictation directly (0.14, mission B, for the welcome's dictation
// practice of mission D). Typing keystrokes into the app's own window, and reading its own UI Automation tree from its own
// dispatcher, are what LiveTypingExclusions avoids; a box that registers here gets the words handed to it instead: no
// keystroke, no clipboard, no UI Automation. Every Insert comes from a real take, so the box can tell a dictation from
// typed text.
//
// Rules (DictationTakeController): when a take begins and the registered box has the keyboard focus, the whole take goes
// to it. With progressive insertion, each settled segment is inserted while the person speaks (IsFinal false) and the
// rest at release (IsFinal true, never empty); otherwise one Insert at release holds the whole take. The box losing the
// focus stops the insertion: the rest stays in the orb's bubble and in history, never typed elsewhere.

namespace OpenClicky.Core.Dictation;

/// <summary>A segment of a take, exactly as it goes in at the caret.</summary>
/// <param name="TakeId">The take it belongs to (one take: one id).</param>
/// <param name="Text">The text to insert, its leading space included when one is needed: insert it as it is.</param>
/// <param name="WordCount">The engine's words behind it.</param>
/// <param name="IsFinal">The rest of the take at release: no more segment follows for this take.</param>
public sealed record DictatedSegment(Guid TakeId, string Text, int WordCount, bool IsFinal);

/// <summary>A text box of PleyCompanion that takes dictated text directly. Both members are called on the main thread.</summary>
public interface IInAppDictationTarget
{
    /// <summary>The box has the keyboard focus now (WPF's IsKeyboardFocusWithin, and the app is in front).</summary>
    bool HasKeyboardFocus { get; }

    /// <summary>Inserts the segment at the caret. Called only while <see cref="HasKeyboardFocus"/> was true just before.</summary>
    void Insert(DictatedSegment segment);
}

/// <summary>The one in-app box that takes dictations (the welcome's practice field); the last registered wins.</summary>
public static class InAppDictationTargets
{
    private static readonly object Gate = new();
    private static IInAppDictationTarget? active;

    public static IInAppDictationTarget? Active
    {
        get { lock (Gate) return active; }
    }

    /// <summary>Registers <paramref name="target"/>; disposing the result unregisters it (only if it is still the one registered).</summary>
    public static IDisposable Register(IInAppDictationTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (Gate) active = target;
        return new Registration(target);
    }

    private sealed class Registration(IInAppDictationTarget target) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (Gate)
            {
                if (ReferenceEquals(active, target)) active = null;
            }
        }
    }

    /// <summary>The registered box when it has the focus now; null otherwise (a box that throws counts as not focused).</summary>
    public static IInAppDictationTarget? FocusedNow()
    {
        var target = Active;
        if (target is null) return null;
        try
        {
            return target.HasKeyboardFocus ? target : null;
        }
        catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException)
        {
            return null;
        }
    }
}
