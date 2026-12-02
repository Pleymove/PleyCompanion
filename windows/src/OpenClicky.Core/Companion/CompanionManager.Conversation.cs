//
//  CompanionManager.Conversation.cs
//  PleyCompanion (Mission 2, 2 December 2026: advanced voice assistant)
//
//  The conversation around the ask lane: the local history (off by default), « nouvelle conversation », resuming a
//  saved one, keeping one in Pley Notes, the answer mode (spoken, written, both), the spoken conversation commands
//  (recognised on this PC, never sent), the self-echo guard of continuous listening, its idle timeout, and the
//  latency of each spoken turn. Nothing here listens: the microphone stays where it was (push-to-talk, or continuous
//  listening switched on by the person).
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Companion;

/// <summary>The conversation history window, implemented by OpenClicky.Windows/Conversations. Null in tests and tools.</summary>
public interface IConversationWindows
{
    void ShowHistory();
}

public static class ConversationWindows
{
    public static IConversationWindows? Current { get; set; }
}

public sealed partial class CompanionManager
{
    private string currentConversationId = ConversationStore.NewId();
    private ConversationStore? conversationStore;
    private int conversationSaveScheduled;
    private HandsFreeIdleWatch? handsFreeIdleWatch;
    private Timer? handsFreeIdleTimer;
    /// <summary>The last answer that was spoken and when its voice ended, for the self-echo guard.</summary>
    private (string Text, DateTimeOffset EndedAt)? lastSpokenAnswer;

    /// <summary>The latency of each spoken turn (log line per turn, last 20 kept in memory).</summary>
    public VoiceTurnLatency TurnLatency { get; } = new();

    /// <summary>The saved conversations, when the app gave a store (AppComposition); null in tests.</summary>
    public ConversationStore? ConversationHistoryStore => conversationStore;

    /// <summary>The conversation new exchanges are added to.</summary>
    public string CurrentConversationId => currentConversationId;

    /// <summary>A new conversation started, or a saved one was resumed.</summary>
    public event Action? ConversationChanged;

    /// <summary>Gives the companion its history. Loads and prunes off the UI thread.</summary>
    public void AttachConversationStore(ConversationStore store)
    {
        conversationStore = store;
        store.Changed += ScheduleConversationSave;
        _ = Task.Run(() =>
        {
            try
            {
                store.Load();
                store.Prune(ConversationHistoryChoice.CurrentRetentionDays());
                if (store.HasUnsavedChanges) store.Save();
                AppLog.Write($"conversations: {store.Conversations.Count} saved ({store.Problem})");
            }
            catch (Exception error) { AppLog.Write($"conversations: load failed ({error.GetType().Name})"); }
        });
    }

    /// <summary>Saves a moment after a change, off the UI thread, once for a burst of changes.</summary>
    private void ScheduleConversationSave()
    {
        if (Interlocked.Exchange(ref conversationSaveScheduled, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            Interlocked.Exchange(ref conversationSaveScheduled, 0);
            try { conversationStore?.Save(); }
            catch (Exception error) { AppLog.Write($"conversations: save failed ({error.GetType().Name})"); }
        });
    }

    /// <summary>Called by RememberExchange: the exchange goes into the saved conversation when the history is on.</summary>
    private void RecordConversationExchange(string question, string answer)
    {
        if (conversationStore is not { } store || !ConversationHistoryChoice.CurrentIsOn()) return;
        if (question.Trim().Length == 0 && answer.Trim().Length == 0) return;
        try { store.Append(currentConversationId, question, answer); }
        catch (Exception error) { AppLog.Write($"conversations: could not keep the exchange ({error.GetType().Name})"); }
    }

    /// <summary>« Nouvelle conversation »: the assistant forgets the exchanges so far; a saved conversation stays saved.</summary>
    public void StartNewConversation(bool announce = true)
    {
        StopAnswerForConversationSwitch();
        conversationHistory.Clear();
        lastAskQuestion = null;
        currentConversationId = ConversationStore.NewId();
        AppLog.Write("conversations: new conversation");
        if (announce) ShowAskCaption("Nouvelle conversation.", 3);
        ConversationChanged?.Invoke();
    }

    /// <summary>
    /// Revue Codex: an answer still being written or spoken belongs to the conversation it was asked in. It is
    /// abandoned before switching, so it never lands in the new one, and the state goes back to idle (a cancelled
    /// answer skips its own reset, as for the island's stop button), or hands-free would wait for it forever.
    /// </summary>
    private void StopAnswerForConversationSwitch()
    {
        InterruptCurrentAnswer(includingAgentWork: false);
        if (VoiceState is CompanionVoiceState.Processing or CompanionVoiceState.Responding)
        {
            VoiceState = CompanionVoiceState.Idle;
            Overlay.ScheduleTransientHideIfNeeded();
        }
    }

    /// <summary>Resumes a saved conversation: its last exchanges become what the assistant remembers.</summary>
    public bool ResumeConversation(string id)
    {
        if (conversationStore?.Get(id) is not { } conversation) return false;
        StopAnswerForConversationSwitch();
        conversationHistory.Clear();
        foreach (var exchange in conversation.Exchanges.TakeLast(Answers.AskLanePrompts.MaximumRememberedExchanges))
            conversationHistory.Add((exchange.Question, exchange.Answer));
        lastAskQuestion = null;
        currentConversationId = conversation.Id;
        AppLog.Write($"conversations: resumed one of {conversation.Exchanges.Count} exchanges");
        ShowAskCaption($"Conversation reprise : « {conversation.Title} ».", 4);
        ConversationChanged?.Invoke();
        return true;
    }

    /// <summary>Saves a conversation (the current one when <paramref name="id"/> is null) as a kept Pley note.</summary>
    public bool KeepConversationInNotes(string? id = null)
    {
        var conversation = id is null ? CurrentConversationForNotes() : conversationStore?.Get(id);
        if (conversation is null || conversation.Exchanges.Count == 0)
        {
            ShowAskCaption("Il n’y a pas encore d’échange à garder.", 4);
            return false;
        }
        if (AnswerNotes.Current is not { } notes)
        {
            ShowAskCaption("Pley Notes n’est pas disponible.", 4);
            return false;
        }
        try
        {
            notes.Keep(ConversationExport.Title(conversation), ConversationExport.Markdown(conversation));
            AppLog.Write($"conversations: kept in Pley Notes ({conversation.Exchanges.Count} exchanges)");
            ShowAskCaption("Conversation gardée dans Pley Notes.", 4);
            return true;
        }
        catch (Exception error)
        {
            AppLog.Write($"conversations: keeping in notes failed ({error.GetType().Name})");
            ShowAskCaption("La conversation n’a pas pu être gardée dans Pley Notes.", 6);
            return false;
        }
    }

    /// <summary>The current conversation: the saved one when the history is on, else what the assistant remembers now.</summary>
    private Conversation? CurrentConversationForNotes()
    {
        if (conversationStore?.Get(currentConversationId) is { } saved) return saved;
        if (conversationHistory.Count == 0) return null;
        var now = DateTimeOffset.Now;
        return new Conversation(currentConversationId, now, now,
            conversationHistory.Select(entry => new ConversationExchange(now, entry.UserTranscript, entry.AssistantResponse)).ToList());
    }

    /// <summary>Spoken, written or both; kept in shell.json.</summary>
    public void SetAnswerMode(AnswerMode mode, bool announce = true)
    {
        OpenClickyConfiguration.Update(shell => shell.AnswerMode = AnswerModeChoice.ToStored(mode));
        AppLog.Write($"answers: mode {AnswerModeChoice.Id(mode)}");
        if (announce) ShowAskCaption(AnswerModeChoice.Sentence(mode), 4);
    }

    /// <summary>Runs a spoken conversation command. False when the transcript is a question as usual.</summary>
    private bool TryConversationCommand(string transcript)
    {
        if (ConversationVoiceCommands.Parse(transcript) is not { } command) return false;
        AppLog.Write($"conversations: spoken command {command.GetType().Name}");
        TurnLatency.Cancel();
        switch (command)
        {
            case ConversationVoiceCommand.NewConversation:
                StartNewConversation();
                break;
            case ConversationVoiceCommand.SetAnswerMode setMode:
                SetAnswerMode(setMode.Mode);
                break;
            case ConversationVoiceCommand.KeepInNotes:
                KeepConversationInNotes();
                break;
            case ConversationVoiceCommand.ResumePrevious:
                ResumePreviousConversation();
                break;
            case ConversationVoiceCommand.ShowHistory:
                ShowConversationHistory();
                break;
            case ConversationVoiceCommand.StopListening:
                if (IsAlwaysListening)
                {
                    SetAlwaysListening(false);
                    AnnounceHandsFreeChange("by voice command");
                }
                else
                {
                    ShowAskCaption("La conversation continue n’est pas active.", 3);
                }
                break;
        }
        Overlay.ScheduleTransientHideIfNeeded();
        return true;
    }

    /// <summary>The most recent saved conversation other than the current one.</summary>
    private void ResumePreviousConversation()
    {
        if (conversationStore is null || !ConversationHistoryChoice.CurrentIsOn())
        {
            ShowAskCaption("L’historique des conversations est désactivé. Activez-le dans Paramètres, Assistant.", 6);
            return;
        }
        var previous = conversationStore.Conversations.FirstOrDefault(conversation => conversation.Id != currentConversationId);
        if (previous is null || !ResumeConversation(previous.Id)) ShowAskCaption("Aucune conversation précédente.", 4);
    }

    public void ShowConversationHistory()
    {
        if (ConversationWindows.Current is { } windows)
        {
            try { windows.ShowHistory(); }
            catch (Exception error) { AppLog.Write($"conversations: history window failed ({error.GetType().Name})"); }
        }
        else
        {
            ShowAskCaption("L’historique des conversations n’est pas disponible ici.", 4);
        }
    }

    // MARK: - Continuous listening: idle timeout and self-echo

    /// <summary>Called whenever continuous listening goes on or off.</summary>
    private void UpdateHandsFreeIdleWatch(bool isOn)
    {
        handsFreeIdleTimer?.Dispose();
        handsFreeIdleTimer = null;
        handsFreeIdleWatch = null;
        if (!isOn) return;
        handsFreeIdleWatch = new HandsFreeIdleWatch(DateTimeOffset.Now);
        handsFreeIdleTimer = new Timer(_ => services.MainThread.Post(CheckHandsFreeIdle), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>Someone started speaking in continuous listening.</summary>
    private void NoteHandsFreeActivity() => handsFreeIdleWatch?.NoteActivity(DateTimeOffset.Now);

    private void CheckHandsFreeIdle()
    {
        if (!IsAlwaysListening || handsFreeIdleWatch is not { } watch) return;
        bool inTurn;
        lock (standardHandsFreeLock) inTurn = standardHandsFreeDetector.IsInTurn;
        var isBusy = VoiceState != CompanionVoiceState.Idle || currentResponseCancellation is not null || isStandardHandsFreeTranscribing
            || inTurn || answerVoicePlayer.IsPlaying || noticePlayer.IsPlaying || RecordedVoice.IsPlaying;
        var timeout = HandsFreeIdleTimeout.Current();
        if (!watch.ShouldStop(DateTimeOffset.Now, isBusy, timeout) || timeout is not { } limit) return;
        AppLog.Write($"hands-free: off after {limit.TotalMinutes:0} quiet minutes");
        SetAlwaysListening(false);
        Overlay.ShowCaption(HandsFreeIdleWatch.StoppedSentence(limit), 8);
    }

    /// <summary>The spoken answer is over: remembered for the self-echo guard.</summary>
    private void NoteAnswerSpoken(string spokenText)
    {
        if (spokenText.Trim().Length > 0) lastSpokenAnswer = (spokenText, DateTimeOffset.Now);
    }

    /// <summary>True when a continuous-listening turn is only the assistant's own answer heard back.</summary>
    private bool IsEchoOfLastAnswer(string heard)
    {
        if (lastSpokenAnswer is not { } last) return false;
        return SelfEchoFilter.IsEchoOfAnswer(heard, last.Text, DateTimeOffset.Now - last.EndedAt);
    }

    // MARK: - Latency

    /// <summary>Closes the turn's measure and writes its line to the log (durations only).</summary>
    private void FinishTurnLatency()
    {
        if (TurnLatency.Finish() is { } report) AppLog.Write(report.LogLine());
    }
}
