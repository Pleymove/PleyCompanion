//
//  CompanionManager.Notes.cs
//  PleyCompanion (Pley Notes): spoken note commands and long answers shown in a floating note.
//
//  A spoken note command is recognised on this PC (NoteVoiceCommands) and never sent to an AI provider. A written
//  answer (show_written_answer, a long or structured reply, or one the person cannot hear) opens in a temporary
//  floating note rendered from Markdown, which the person can keep, edit, move, resize, pin and copy; short spoken
//  answers stay spoken. A personal note is only ever completed, never replaced.
//

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.Teacher;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>The last question and its answer, for « garde ta réponse en note ».</summary>
    private (string Question, string Answer)? lastAnswerForNotes;

    /// <summary>Runs a spoken note command. False when the transcript is not one (it is then a question as usual).</summary>
    private bool TryNoteCommand(string transcript)
    {
        if (services.Notes is not { } notes || NoteVoiceCommands.Parse(transcript) is not { } command) return false;
        AppLog.Write($"notes: spoken command {command.GetType().Name}");
        try
        {
            var outcome = notes.Execute(command, lastAnswerForNotes);
            ShowAskCaption(outcome.Sentence, outcome.Succeeded ? 4 : 6);
        }
        catch (Exception error)
        {
            AppLog.Write($"notes: spoken command failed: {error.GetType().Name}: {error.Message}");
            ShowAskCaption("La note n’a pas pu être modifiée.", 6);
        }
        Overlay.ScheduleTransientHideIfNeeded();
        return true;
    }

    /// <summary>
    /// The answer, written in a floating answer window (a temporary Pley note rendered from Markdown, shown without
    /// taking the focus) when the model asked for it (show_written_answer), when it is long or structured (setting
    /// « notes.longAnswersInNote », on by default) or when the person cannot hear it. The Teacher's handwritten note is
    /// only used when no window can be shown. The pointer's caption is not an answer and stays beside the pointer.
    /// </summary>
    /// <param name="longAnswersToo">False for the fast voice, which never sent long answers to a note.</param>
    private void ShowWrittenAnswer(string question, string spoken, WrittenAnswer? written, CompanionScreenCapture? capture, bool longAnswersToo = true)
    {
        var text = written?.Markdown ?? spoken;
        lastAnswerForNotes = (question, text);
        // Mission 2: the answer mode can always show it (written, mixed) or only when the model asks (spoken).
        var answerMode = Conversations.AnswerModeChoice.Current();
        var route = WrittenAnswerPolicy.Route(
            calledTool: written is not null || answerMode is Conversations.AnswerMode.Written or Conversations.AnswerMode.Mixed,
            isLongOrStructured: answerMode != Conversations.AnswerMode.Spoken && longAnswersToo && AnswerDisplayPolicy.ShouldFloat(spoken),
            longAnswersInWindow: preferences.GetBool(AnswerDisplayPolicy.PreferenceKey, true),
            cannotHear: TeacherPlugin.TheyCannotHear(lastQuestionWasTyped),
            lessonShown: TeacherPlugin.QuestionHasLesson,
            windowsAvailable: services.Notes is not null);
        switch (route)
        {
            case WrittenAnswerRoute.Floating:
                AppLog.Write($"answers: written answer ({(written is null ? "from the spoken reply" : "asked by the model")}, {text.Length} chars)");
                try
                {
                    var title = written is { Title.Length: > 0 } ? written.Title : question;
                    services.Notes!.ShowAnswer(title, text);
                }
                catch (Exception error) { AppLog.Write($"notes: answer note failed: {error.GetType().Name}: {error.Message}"); }
                break;
            case WrittenAnswerRoute.TeacherBoard:
                TeacherPlugin.WriteAnswerIfTheyCannotHear(spoken, lastQuestionWasTyped, capture);
                break;
        }
    }

    /// <summary>The show_written_answer tool, offered when floating answers can be shown.</summary>
    private IReadOnlyList<System.Text.Json.Nodes.JsonObject> WrittenAnswerToolDefinitions() =>
        services.Notes is null ? [] : [WrittenAnswer.AnthropicToolDefinition()];

    private string WrittenAnswerPromptLines() => services.Notes is null ? "" : "\n\n" + WrittenAnswer.PromptInstruction;
}
