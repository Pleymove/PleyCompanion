//
//  CompanionManager.Notes.cs
//  PleyCompanion (Pley Notes): spoken note commands and long answers shown in a floating note.
//
//  A spoken note command is recognised on this PC (NoteVoiceCommands) and never sent to an AI provider. A long
//  written answer opens in a temporary floating note the person can keep, edit, move and pin; short answers stay
//  in the caption beside the pointer, as before. A personal note is only ever completed, never replaced.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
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

    /// <summary>A long answer also opens in a temporary floating note (setting « notes.longAnswersInNote », on by default).</summary>
    private void ShowLongAnswerInNote(string question, string answer)
    {
        lastAnswerForNotes = (question, answer);
        if (services.Notes is not { } notes || !AnswerDisplayPolicy.IsLong(answer)) return;
        if (!preferences.GetBool(AnswerDisplayPolicy.PreferenceKey, true)) return;
        // The Teacher's board already shows this answer written out.
        if (TeacherBoard.Shared.QuestionHasLesson) return;
        try { notes.ShowAnswer(question, answer); }
        catch (Exception error) { AppLog.Write($"notes: answer note failed: {error.GetType().Name}: {error.Message}"); }
    }
}
