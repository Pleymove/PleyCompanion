// « Pley Local a été retiré » in « Fournisseurs IA », only for a 0.14.0-beta.6 profile that used it or still holds its
// files: what changed (nothing is switched for the person), the removal of its files after a confirmation, and a button
// that hides the card. The words are in Core (Providers/PleyLocalRetirement.cs); the files are read and removed off the
// UI thread (Retired/PleyLocalRetirementModule.cs).

using System.Windows;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Retired;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private string? pleyLocalRetiredNote;
    private bool pleyLocalRemoving;

    private UIElement PleyLocalRetiredCard(SettingsItem item, string query)
    {
        var shell = OpenClickyConfiguration.Settings;
        var use = PleyLocalRetirement.UseIn(shell);
        var credentials = ProviderCredentials.FromSettings(shell);
        var standingIn = use.Main && credentials.FallbackAnswerSource is { } backup && credentials.CanAnswer(backup) ? backup.DisplayName() : null;
        if (PleyLocalRetirement.NoticeHidden || PleyLocalRetirement.Notice(use, PleyLocalRetirement.Current, standingIn) is not { } notice)
        {
            return pleyLocalRetiredNote is { } done
                ? Ui.Card(Ui.Text(done, SettingsLook.CaptionSize, SettingsLook.TextSecondary))
                : new System.Windows.Controls.StackPanel();
        }
        var buttons = Ui.HStack(8,
            notice.RemoveLabel is { } removeLabel
                ? Ui.Button(pleyLocalRemoving ? "Suppression…" : removeLabel, () => RemovePleyLocalFiles(removeLabel), WpfUi.ControlAppearance.Primary)
                : null,
            Ui.Button("Masquer ce message", () =>
            {
                Preferences.Shared.Set(PleyLocalRetirement.NoticeHiddenKey, true);
                PleyLocalRetirement.NoticeHidden = true;
                ShellSettingsRevision.NoteChanged();
            }));
        buttons.IsEnabled = !pleyLocalRemoving;
        var content = Ui.VStack(8, Ui.TitleAndDetail(notice.Title, notice.Detail, query), buttons,
            pleyLocalRetiredNote is { } note ? Ui.Text(note, SettingsLook.CaptionSize, SettingsLook.TextSecondary) : null);
        return Ui.Card(content);
    }

    private async void RemovePleyLocalFiles(string removeLabel)
    {
        if (!SheetWindow.Confirm(actions.OwnerWindow, services.Settings, "Supprimer les fichiers de Pley Local ?",
                "Le moteur llama.cpp, les modèles de langage et les réglages que Pley Local a installés sont supprimés. Vos modèles vocaux, la dictée et la voix locales ne sont pas touchés.",
                removeLabel)) return;
        pleyLocalRemoving = true;
        ShellSettingsRevision.NoteChanged();
        try
        {
            var cleanup = await PleyLocalRetirementModule.RemoveAsync();
            pleyLocalRetiredNote = cleanup is null
                ? "Le dossier des modèles est occupé (déplacement ou téléchargement en cours). Réessayez dans un instant."
                : PleyLocalRetirement.CleanupSentence(cleanup);
            // The card goes away once nothing is left: the notification says it worked.
            if (cleanup is { Failures: 0 })
            {
                try { Theme.PleyToast.Show(Theme.PleyMessageKind.Success, pleyLocalRetiredNote, reduceMotion: services.Settings.ReduceAnimation); }
                catch (Exception error) { AppLog.Write($"pley local retired: notification not shown ({error.GetType().Name})"); }
            }
        }
        catch (Exception error)
        {
            AppLog.Write($"pley local retired: removal failed ({error.GetType().Name})");
            pleyLocalRetiredNote = "Les fichiers n’ont pas pu être supprimés. Réessayez après un redémarrage de PleyCompanion.";
        }
        finally
        {
            pleyLocalRemoving = false;
            ShellSettingsRevision.NoteChanged();
        }
    }
}
