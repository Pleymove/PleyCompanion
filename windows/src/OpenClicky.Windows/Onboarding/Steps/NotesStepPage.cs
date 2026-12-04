// Étape 4 — Gardez vos idées à portée de main : une vraie note Pley Notes (fenêtre flottante réelle, NoteWindowManager).
//
// 1. La personne crée sa première note, avec le bouton ou depuis Alt + Espace (« note … ») : toute nouvelle note
//    personnelle apparue pendant l’étape devient la note de démonstration, et l’étape est réussie.
// 2. « Voir les styles » joue quatre apparences sur la vraie note, puis lui rend la sienne.
// 3. Fond, couleur du texte, police et premier plan se règlent ici, sur la vraie note (PleyNotesStore.SetWindow).
// 4. « Garder la note » ou « Supprimer la note de démonstration » (corbeille de Pley Notes, récupérable 30 jours). Sans
//    choix, la question revient sur la page de fin.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding.Steps;

internal sealed class NotesStepPage : IOnboardingStepPage
{
    private static readonly TimeSpan ShowcaseStep = TimeSpan.FromMilliseconds(1400);

    private OnboardingStepHost? host;
    private PleyNotesService? notes;
    private HashSet<string> before = [];
    private DispatcherTimer? showcase;
    private NoteLook? showcaseStart;

    public OnboardingStep Step => OnboardingStep.Notes;

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        this.host = host;
        notes = host.Services.Notes;
        before = notes.Store.Notes.Select(note => note.Id).ToHashSet();
        notes.Store.Changed += OnNoteChanged;
        var panel = new StackPanel();
        var demo = DemoNote();
        if (demo is null)
        {
            panel.Children.Add(Actions(MakeButton("Pley.Button.Primary", "Créer ma première note", Create)));
            panel.Children.Add(Text("Ou bien : Alt + Espace, tapez « note » suivi de votre texte, puis Entrée.", "Pley.Caption", 12));
        }
        else
        {
            panel.Children.Add(Message(PleyMessageKind.Success, OnboardingTexts.NotesSucceeded,
                "Elle flotte à l’écran : déplacez-la par sa barre de titre, redimensionnez-la par ses bords."));
            panel.Children.Add(Actions(
                MakeButton("Pley.Button.Primary", "Voir les styles", () => PlayShowcase(demo.Id)),
                MakeButton("Pley.Button.Secondary", "Afficher la note", () => notes.Open(demo.Id, activate: true))));
            panel.Children.Add(Customizer(demo));
            panel.Children.Add(Section("Et ensuite ?"));
            panel.Children.Add(Actions(
                MakeButton("Pley.Button.Secondary", "Garder la note", () => Keep(demo.Id)),
                MakeButton("Pley.Button.Ghost", "Supprimer la note de démonstration", () => Delete(demo.Id))));
        }
        return panel;
    }

    public void Leave()
    {
        StopShowcase(restore: true);
        if (notes is not null) notes.Store.Changed -= OnNoteChanged;
        notes = null;
        host = null;
    }

    /// <summary>La note de démonstration si elle existe encore.</summary>
    private PleyNote? DemoNote()
    {
        if (host?.Session.DemoNoteId is not { } id || notes is null) return null;
        if (notes.Store.Find(id) is { IsDeleted: false } note) return note;
        host.Session.DemoNoteId = null;
        return null;
    }

    private void Create()
    {
        if (notes is null || host is null) return;
        var note = notes.Create(OnboardingTexts.DemoNoteContent, OnboardingTexts.DemoNoteTitle, open: true);
        Adopt(note.Id);
    }

    /// <summary>Une note créée depuis le launcher pendant l’étape devient la note de démonstration.</summary>
    private void OnNoteChanged(string id)
    {
        if (host is not { IsCurrent: true } || notes is null || host.Session.DemoNoteId is not null) return;
        if (OnboardingDemoNote.NewPersonalNote(before, notes.Store.Notes) is { } created) Adopt(created.Id);
    }

    private void Adopt(string id)
    {
        if (host is null) return;
        var current = host;
        current.Session.DemoNoteId = id;
        AppLog.Write("onboarding: demo note created");
        current.Succeeded(OnboardingTexts.NotesSucceeded);
        // Le redessin se fait après ce gestionnaire (le magasin des notes est en train de le prévenir).
        current.Dispatcher.InvokeAsync(() => { if (current.IsCurrent) current.Refresh(); });
    }

    private void Keep(string id)
    {
        if (host is null || notes is null) return;
        StopShowcase(restore: true);
        notes.Store.Keep(id);
        host.Session.DemoNoteId = null;
        host.Celebrate("Note gardée. Retrouvez-la avec Alt + Espace.");
        var current = host;
        current.Dispatcher.InvokeAsync(() => { if (current.IsCurrent) current.Refresh(); });
    }

    private void Delete(string id)
    {
        if (host is null || notes is null) return;
        StopShowcase(restore: false);
        notes.Store.MoveToBin(id);
        host.Session.DemoNoteId = null;
        AppLog.Write("onboarding: demo note moved to the bin");
        var current = host;
        current.Dispatcher.InvokeAsync(() => { if (current.IsCurrent) current.Refresh(); });
    }

    // MARK: - Personnalisation

    private StackPanel Customizer(PleyNote note)
    {
        var id = note.Id;
        var look = note.Window.Look;
        var panel = new StackPanel();
        panel.Children.Add(Section("Personnalisez votre note"));
        panel.Children.Add(Text("Fond", "Pley.Label", 2));
        panel.Children.Add(Choices("Fond de la note", OnboardingDemoNote.Backgrounds, look.Background, value => Apply(id, current => current with { Background = value })));
        panel.Children.Add(Text("Couleur du texte", "Pley.Label", 2));
        panel.Children.Add(Choices("Couleur du texte", OnboardingDemoNote.TextColors, look.TextColor, value => Apply(id, current => current with { TextColor = value })));
        panel.Children.Add(Text("Police", "Pley.Label", 2));
        panel.Children.Add(Choices("Police", OnboardingDemoNote.Fonts, look.Font, value => Apply(id, current => current with { Font = value })));
        panel.Children.Add(Switch("Au premier plan, au-dessus des autres fenêtres", look.IsPinned, on => Apply(id, current => current with { IsPinned = on })));
        panel.Children.Add(Text("Dans la note : Ctrl + B pour le gras, Ctrl + I pour l’italique, « # » en début de ligne pour un titre, « - » pour une liste.", "Pley.Caption", 10));
        return panel;
    }

    private void Apply(string id, Func<NoteLook, NoteLook> change)
    {
        // Pendant la démonstration, la note reprend d’abord son apparence, puis reçoit le choix de la personne.
        StopShowcase(restore: true);
        if (notes?.Store.Find(id) is not { IsDeleted: false } note) return;
        notes.Store.SetWindow(id, note.Window.WithLook(change(note.Window.Look)));
    }

    // MARK: - Démonstration des styles

    private void PlayShowcase(string id)
    {
        if (host is null || notes?.Store.Find(id) is not { IsDeleted: false } note) return;
        StopShowcase(restore: true);
        notes.Open(id, activate: false);
        showcaseStart = note.Window.Look;
        var looks = OnboardingDemoNote.Showcase(showcaseStart);
        var index = 0;
        void ShowNext()
        {
            if (notes?.Store.Find(id) is not { IsDeleted: false } current || showcaseStart is null)
            {
                StopShowcase(restore: false);
                return;
            }
            if (index >= looks.Count)
            {
                StopShowcase(restore: true);
                return;
            }
            notes.Store.SetWindow(id, current.Window.WithLook(looks[index].Look with { IsPinned = current.Window.IsPinned }));
            index++;
        }
        showcase = new DispatcherTimer(DispatcherPriority.Normal, host.Dispatcher) { Interval = ShowcaseStep };
        showcase.Tick += (_, _) => ShowNext();
        ShowNext();
        showcase.Start();
        AppLog.Write("onboarding: note styles showcase");
    }

    /// <summary>Arrête la démonstration ; <paramref name="restore"/> rend à la note l’apparence qu’elle avait.</summary>
    private void StopShowcase(bool restore)
    {
        showcase?.Stop();
        showcase = null;
        if (restore && showcaseStart is { } start && notes is not null && host?.Session.DemoNoteId is { } id
            && notes.Store.Find(id) is { IsDeleted: false } note)
            notes.Store.SetWindow(id, note.Window.WithLook(start with { IsPinned = note.Window.IsPinned }));
        showcaseStart = null;
    }
}
