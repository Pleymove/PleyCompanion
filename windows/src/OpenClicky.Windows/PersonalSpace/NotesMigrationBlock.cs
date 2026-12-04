// « Ranger mes notes dans le coffre », used by the Obsidian tour and the Espace personnel page: a preview of what
// will happen (written, already there, coming from the vault, conflicts), a confirmation the person ticks, then the
// migration (backup, first pass, verification file by file). Only a verification that succeeded makes the vault the
// notes' source of truth; otherwise the notes stay on this PC, as before, and the reason is shown.

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.PersonalSpace.PersonalSpaceUi;

namespace OpenClicky.Windows.PersonalSpace;

internal sealed class NotesMigrationBlock : StackPanel
{
    private readonly PersonalSpaceServices services;
    private readonly Action started;
    private readonly Action ended;
    private readonly Action<string> succeeded;
    private readonly TextBlock sentence = Status();
    private readonly StackPanel items = new();
    private readonly StackPanel result = new();
    private readonly ProgressBar busyBar = Busy();
    private readonly Button move;
    private bool alive = true;

    public NotesMigrationBlock(PersonalSpaceServices services, Action started, Action ended, Action<string> succeeded)
    {
        this.services = services;
        this.started = started;
        this.ended = ended;
        this.succeeded = succeeded;
        Unloaded += (_, _) => alive = false;
        Loaded += (_, _) => alive = true;
        var settings = NoteVaultSettings.Load(services.Preferences);
        move = Button("Pley.Button.Primary", "Ranger mes notes dans le coffre", () => _ = MigrateAsync());
        if (settings.IsActive)
        {
            Children.Add(PleyTheme.Message(PleyMessageKind.Success, "Vos notes sont dans le coffre.", $"Dossier « {settings.Folder} ». {services.Notes.Status.Sentence}"));
            return;
        }
        if (services.VaultPath is null)
        {
            Children.Add(Caption("Choisissez d’abord un coffre Obsidian."));
            return;
        }
        sentence.Text = "Préparation de l’aperçu…";
        Children.Add(sentence);
        Children.Add(items);
        var confirm = new CheckBox
        {
            Content = new TextBlock { Text = "J’ai compris : une sauvegarde de mes notes est faite d’abord, puis le coffre devient la référence de mes notes.", TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 12, 0, 0),
        };
        confirm.SetResourceReference(StyleProperty, "Pley.CheckBox");
        System.Windows.Automation.AutomationProperties.SetName(confirm, "J’ai compris : une sauvegarde est faite d’abord, puis le coffre devient la référence de mes notes.");
        move.IsEnabled = false;
        confirm.Checked += (_, _) => move.IsEnabled = !services.Notes.IsBusy;
        confirm.Unchecked += (_, _) => move.IsEnabled = false;
        Children.Add(confirm);
        Children.Add(Actions(move));
        Children.Add(busyBar);
        Children.Add(result);
        Children.Add(Caption("Ce qui reste sur ce PC : la place, la taille et l’apparence de vos notes flottantes. Pley Sync ne transporte plus vos notes : la synchronisation de votre coffre s’en charge.", 10));
        _ = PreviewAsync();
    }

    private async Task PreviewAsync()
    {
        var preview = await services.Notes.PreviewAsync(services.VaultPath, NoteVaultSettings.Load(services.Preferences).Folder);
        if (!alive) return;
        sentence.Text = preview.Sentence;
        items.Children.Clear();
        foreach (var item in preview.Items.Take(8))
            items.Children.Add(Caption($"•  {item.Title} → {item.RelativePath}", 2));
        if (preview.Items.Count > 8) items.Children.Add(Caption($"… et {preview.Items.Count - 8} autre{(preview.Items.Count - 8 > 1 ? "s" : "")}.", 2));
        if (preview.Problem is not null) move.IsEnabled = false;
    }

    private async Task MigrateAsync()
    {
        if (services.Notes.IsBusy || services.VaultPath is not { } vault) return;
        started();
        move.IsEnabled = false;
        busyBar.Visibility = Visibility.Visible;
        result.Children.Clear();
        (NoteVaultVerification Verification, string? Backup, string? Problem) outcome;
        try { outcome = await services.Notes.MigrateAsync(vault, NoteVaultSettings.Load(services.Preferences).Folder); }
        finally
        {
            busyBar.Visibility = Visibility.Collapsed;
            ended();
        }
        var (verification, backup, problem) = outcome;
        if (problem is not null)
        {
            result.Children.Add(PleyTheme.Message(PleyMessageKind.Error, "Vos notes n’ont pas été déplacées.", problem));
            move.IsEnabled = true;
            return;
        }
        if (backup is not null) result.Children.Add(CheckLine(true, "Sauvegarde", backup));
        result.Children.Add(CheckLine(verification.Succeeded, "Vérification", verification.Sentence));
        foreach (var line in verification.Problems.Take(5)) result.Children.Add(Caption("•  " + line, 2));
        if (verification.Succeeded) succeeded("Vos notes sont dans votre coffre.");
        else move.IsEnabled = true;
    }
}
