// Mission 2 (advanced voice assistant), on Windows: the local conversation history (conversations.json, off by
// default), its window, its launcher rows, and the microphone indicator shown while continuous listening is on.
// AppComposition creates it once after the companion and disposes it on quit.

using System.ComponentModel;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;

namespace OpenClicky.Windows.Conversations;

internal sealed class ConversationsModule : IConversationWindows, IDisposable
{
    private readonly CompanionManager companion;
    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private readonly Action<string> copy;
    private ConversationsWindow? window;
    private MicrophoneIndicatorWindow? indicator;
    private bool isDisposed;

    public ConversationStore Store { get; }
    public ConversationsLauncherProvider LauncherProvider { get; }

    private ConversationsModule(CompanionManager companion, Preferences preferences, Dispatcher dispatcher, Action<string> copy)
    {
        this.companion = companion;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        this.copy = copy;
        Store = new ConversationStore(new ConversationFileStorage(ConversationFileStorage.DefaultPath));
        LauncherProvider = new ConversationsLauncherProvider(Store, ConversationHistoryChoice.CurrentIsOn,
            id => dispatcher.InvokeAsync(() => companion.ResumeConversation(id)),
            id => dispatcher.InvokeAsync(() => companion.KeepConversationInNotes(id)),
            copy);
    }

    public static ConversationsModule Create(CompanionManager companion, Preferences preferences, Dispatcher dispatcher, Action<string> copy)
    {
        var module = new ConversationsModule(companion, preferences, dispatcher, copy);
        companion.AttachConversationStore(module.Store);
        ConversationWindows.Current = module;
        companion.PropertyChanged += module.OnCompanionChanged;
        companion.TurnLatency.Reported += module.OnLatencyReported;
        module.UpdateIndicator();
        return module;
    }

    public void ShowHistory() => dispatcher.InvokeAsync(() =>
    {
        if (isDisposed) return;
        if (window is null)
        {
            window = new ConversationsWindow(companion, Store, preferences, copy);
            window.Closed += (_, _) => window = null;
            window.Show();
        }
        if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
    });

    private void OnCompanionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CompanionManager.IsAlwaysListening) or nameof(CompanionManager.VoiceState))
            dispatcher.InvokeAsync(UpdateIndicator);
    }

    private void OnLatencyReported(VoiceTurnLatencyReport report) => dispatcher.InvokeAsync(UpdateIndicator);

    /// <summary>The indicator is shown exactly while continuous listening keeps the microphone open.</summary>
    private void UpdateIndicator()
    {
        if (isDisposed) return;
        if (!companion.IsAlwaysListening)
        {
            indicator?.Hide();
            return;
        }
        if (indicator is null)
        {
            indicator = new MicrophoneIndicatorWindow();
            indicator.StopRequested += () =>
            {
                companion.SetAlwaysListening(false);
                AppLog.Write("hands-free: off from the microphone indicator");
            };
            indicator.HistoryRequested += ShowHistory;
        }
        indicator.ShowState(companion.VoiceState, companion.TurnLatency.Last?.FrenchSummary());
        if (!indicator.IsVisible) indicator.Show();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        companion.PropertyChanged -= OnCompanionChanged;
        companion.TurnLatency.Reported -= OnLatencyReported;
        if (ConversationWindows.Current == this) ConversationWindows.Current = null;
        window?.Close();
        indicator?.Close();
        try { Store.Save(); }
        catch (Exception error) { AppLog.Write($"conversations: save on quit failed ({error.GetType().Name})"); }
    }
}
