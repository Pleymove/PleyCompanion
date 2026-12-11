// La sonde de l’accueil pour la CI : « PleyCompanion.exe --pley-smoke-onboarding <dossier> ». Elle ouvre la vraie
// fenêtre d’accueil hors de l’écran avec des services simulés (aucun profil lu ni écrit, aucun réseau, aucun
// téléchargement), mais avec un vrai Pley Notes (magasin dans le dossier de la sonde, vraies fenêtres de notes), et
// vérifie le parcours en 7 étapes :
//   - textes en français sans trace d’OpenClicky, aucune voix quand le PC n’a pas de voix française ;
//   - défi du launcher : la vraie commande « Découvrir Pley » trouvée par une recherche et lancée, réussite notée et
//     célébrée ; rien sans recherche ;
//   - première note : créée par le bouton, personnalisée (fond), démonstration des styles, puis rendue à son apparence,
//     supprimée depuis la fin ; une note créée depuis le launcher pendant l’étape est reconnue ;
//   - « Plus tard » qui garde l’étape et les réussites, reprise au même endroit, « Terminer la présentation » ;
//   - relance : bienvenue, réglages intacts, pas de réouverture automatique ; visites IA et dictée d’une seule étape ;
//   - aucun accueil après une mise à jour (profil existant), états de l’accueil précédent ramenés aux nouvelles étapes.
// Chaque étape est dessinée à 100, 125, 150 et 200 %, plus la célébration en mouvement et la note flottante.
// Résultats : <dossier>\onboarding-report.json et PNG, ou error.txt.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Windows.Notes;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingProbe
{
    public const string Argument = "--pley-smoke-onboarding";

    private static readonly Regex English = new(@"\b(the|your|you|with|click|settings|welcome|press|hold|next|skip|later|download|cancel|note taking)\b", RegexOptions.IgnoreCase);

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            NoteWindowManager? noteWindows = null;
            try
            {
                var preferences = Preferences.InMemory();
                var store = OnboardingStore.For(preferences, OnboardingTour.General);
                var notesStore = new PleyNotesStore(Path.Combine(folder, "notes-sonde", "notes.json"), saveDelay: TimeSpan.Zero);
                var notes = new PleyNotesService(notesStore);
                noteWindows = new NoteWindowManager(notes, preferences);
                notes.Windows = noteWindows;
                var services = new ProbeServices(notes);
                var pages = new OnboardingStepPages();
                OnboardingProbePages.Register(pages, services);

                // Le parcours complet.
                var session = OnboardingSession.Start(store, isReplay: false);
                var opening = Stopwatch.StartNew();
                var window = Open(session, services, pages, note: null);
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                if (session.Steps.Count != 7) failures.Add($"{session.Steps.Count} étapes au lieu de 7");
                var steps = new List<string>();
                foreach (var step in session.Steps)
                {
                    session.GoTo(step);
                    await Settle();
                    if (window.CurrentStep != step) failures.Add($"{step}: la fenêtre montre {window.CurrentStep}");
                    var name = $"{(int)step + 1:00}-{OnboardingSteps.RawValue(step)}";
                    CheckTexts(window, step.ToString(), failures);
                    Draw(window, folder, name);
                    steps.Add(name);
                    switch (step)
                    {
                        case OnboardingStep.Launcher:
                            await LauncherChallengeAsync(window, session, folder, name, failures, report);
                            break;
                        case OnboardingStep.Voice when !pages.Has(OnboardingStep.Voice):
                            // Le repli : une vraie dictée reconnue (simulée par le service d’essai) réussit l’étape.
                            services.Dictation.Simulate("Bonjour, ceci est un essai de dictée.", 0.3);
                            await Settle();
                            if (!session.WasAchieved(OnboardingStep.Voice)) failures.Add("la dictée reconnue n’a pas réussi l’étape de repli");
                            Draw(window, folder, name + "-reussi", [96]);
                            break;
                        case OnboardingStep.Notes:
                            await NotesAsync(window, session, notes, folder, name, failures, report);
                            break;
                        case OnboardingStep.Finish:
                            if (FindButton(window, OnboardingTexts.ReviewLabel) is null) failures.Add("la fin ne propose pas « Revoir la présentation »");
                            if (FindButton(window, OnboardingTexts.FinishLabel) is null) failures.Add("la fin ne propose pas « Terminer la présentation »");
                            if (FindButton(window, OnboardingTexts.BackLabel) is null) failures.Add("la fin ne propose pas « Précédent »");
                            if (!VisibleTexts(window).Any(text => text == "À configurer")) failures.Add("le récapitulatif ne montre rien à configurer sans IA ni Obsidian");
                            break;
                    }
                    await OnboardingProbePages.AfterCaptureAsync(step, window, async suffix =>
                    {
                        await Settle();
                        Draw(window, folder, $"{name}-{suffix}", [96, 144]);
                    });
                }
                report["steps"] = steps;

                // La note de démonstration se supprime depuis la fin.
                session.GoTo(OnboardingStep.Finish);
                await Settle();
                var demoId = session.DemoNoteId;
                if (demoId is null) failures.Add("la note de démonstration n’est plus proposée à la fin");
                else
                {
                    Click(window, "Supprimer la note de démonstration", failures);
                    await Settle();
                    if (notesStore.Find(demoId) is not { IsDeleted: true }) failures.Add("la note de démonstration n’est pas partie à la corbeille");
                    if (session.DemoNoteId is not null) failures.Add("la note de démonstration est encore proposée après sa suppression");
                }

                // Aucune voix française sur ce PC : rien n’est joué, jamais une autre langue.
                var spoken = await services.Narrator.SayAsync("Bienvenue dans PleyCompanion.", voiceWanted: true);
                report["voiceWithoutFrench"] = spoken.ToString();
                if (spoken != OnboardingVoiceKind.TextOnly || services.Player.Played > 0) failures.Add("une voix a parlé alors que le PC n’a pas de voix française");

                // « Plus tard » (la croix) garde l’étape et les réussites ; la reprise revient au même endroit.
                session.GoTo(OnboardingStep.Notes);
                await Settle();
                window.Close();
                await Settle();
                var paused = store.Load();
                report["afterClose"] = paused?.Status;
                if (paused?.StatusValue != OnboardingStatus.Paused || paused.Step != "notes") failures.Add($"fermer la fenêtre n’a pas mis la présentation de côté : {paused?.Status} {paused?.Step}");
                if (paused is not null && !paused.Achieved.Contains("launcher")) failures.Add("la réussite du défi est perdue après la fermeture");
                if (OnboardingLaunchPolicy.Decide(false, paused, false) != OnboardingLaunch.Resume) failures.Add("la présentation mise de côté ne reprend pas au lancement suivant");
                var resumed = OnboardingSession.Resume(store, paused!, automatic: true);
                window = Open(resumed, services, pages, OnboardingTexts.ResumedNote);
                await Settle();
                if (window.CurrentStep != OnboardingStep.Notes) failures.Add($"la reprise montre {window.CurrentStep}");
                if (!resumed.WasAchieved(OnboardingStep.Launcher)) failures.Add("la reprise a oublié le défi réussi");

                // « Terminer la présentation » ferme la fenêtre et note la fin.
                resumed.GoTo(OnboardingStep.Finish);
                await Settle();
                Click(window, OnboardingTexts.FinishLabel, failures);
                await Settle();
                if (window.IsVisible) failures.Add("la fenêtre est restée ouverte après « Terminer la présentation »");
                if (store.Load()?.StatusValue != OnboardingStatus.Completed || services.EndedWith != OnboardingStatus.Completed) failures.Add("la fin de la présentation n’est pas notée");

                // Relance volontaire : bienvenue, note de relance, réglages intacts, jamais de réouverture seule.
                preferences.Set("dictation.key", "rightShift");
                var replay = OnboardingSession.Start(store, isReplay: true);
                window = Open(replay, services, pages, OnboardingTexts.ReplayNote);
                await Settle();
                Draw(window, folder, "00-relance", [96]);
                if (window.CurrentStep != OnboardingStep.Welcome) failures.Add("la relance ne commence pas par la bienvenue");
                if (!replay.WasAchieved(OnboardingStep.Launcher)) failures.Add("la relance a effacé les réussites précédentes");
                if (store.Load() is { } replayed && OnboardingLaunchPolicy.Decide(false, replayed with { Status = "paused" }, false) != OnboardingLaunch.None)
                    failures.Add("une relance interrompue se rouvrirait toute seule");
                replay.Dismiss();
                await Settle();
                if (window.IsVisible) failures.Add("« Ignorer la visite » n’a pas fermé la fenêtre");
                if (preferences.GetString("dictation.key") != "rightShift") failures.Add("la relance a touché un réglage");

                // Visites d’une seule étape : IA et dictée, sans toucher à la présentation générale.
                foreach (var tour in new[] { OnboardingTour.Ai, OnboardingTour.Voice, OnboardingTour.Obsidian })
                {
                    var tourStore = OnboardingStore.For(preferences, tour);
                    var single = OnboardingSession.Start(tourStore, isReplay: true, tour);
                    window = Open(single, services, pages, note: null);
                    await Settle();
                    if (single.Steps.Count != 1) failures.Add($"la visite {tour} a {single.Steps.Count} étapes");
                    if (FindButton(window, OnboardingTexts.CloseTourLabel) is null) failures.Add($"la visite {tour} n’a pas « Terminer la visite »");
                    Draw(window, folder, $"visite-{OnboardingSteps.RawValue(tour)}", [96]);
                    single.Finish();
                    await Settle();
                    if (window.IsVisible) failures.Add($"la visite {tour} ne se ferme pas");
                }
                if (store.Load()?.Tour is not ("general" or null)) failures.Add("une visite d’une étape a écrasé la présentation générale");

                // La célébration en mouvement (animations permises), dessinée en pleine gerbe.
                var festive = OnboardingSession.Start(OnboardingStore.For(Preferences.InMemory(), OnboardingTour.General), isReplay: false);
                festive.GoTo(OnboardingStep.Launcher);
                window = Open(festive, services, pages, note: null, reduceMotion: false);
                await Settle();
                window.CelebrateFromOutside(OnboardingStep.Launcher, OnboardingTexts.LauncherSucceeded);
                await Task.Delay(420);
                await Dispatcher.Yield(DispatcherPriority.Render);
                Draw(window, folder, "celebration", [96, 144]);
                window.Close();
                await Settle();

                // Une note créée depuis le launcher pendant l’étape 4 devient la note de démonstration.
                var launcherNote = OnboardingSession.Start(OnboardingStore.For(Preferences.InMemory(), OnboardingTour.General), isReplay: false);
                launcherNote.GoTo(OnboardingStep.Notes);
                window = Open(launcherNote, services, pages, note: null);
                await Settle();
                var typed = notes.Create("Idée notée depuis Alt + Espace", open: false);
                await Settle();
                if (launcherNote.DemoNoteId != typed.Id || !launcherNote.WasAchieved(OnboardingStep.Notes)) failures.Add("une note créée depuis le launcher n’est pas reconnue");
                launcherNote.Later();
                await Settle();

                // Pas d’accueil après une mise à jour ; l’accueil précédent reprend sur les nouvelles étapes.
                if (OnboardingLaunchPolicy.Decide(profileIsNew: false, state: null, isAutomatedRun: false) != OnboardingLaunch.None) failures.Add("un profil existant ouvrirait l’accueil");
                var legacy = new OnboardingState { Version = 1, Status = "paused", Origin = "newProfile", Step = "microphone", Modules = ["provider", "voice"], Done = ["welcome", "provider"] };
                if (OnboardingLaunchPolicy.Decide(false, legacy with { Status = "completed" }, false) != OnboardingLaunch.None) failures.Add("un accueil précédent terminé se rouvrirait");
                var legacyStore = OnboardingStore.For(Preferences.InMemory(), OnboardingTour.General);
                var migrated = OnboardingSession.Resume(legacyStore, legacy, automatic: true);
                if (migrated.Current != OnboardingStep.Voice || !migrated.WasDone(OnboardingStep.Ai)) failures.Add($"l’accueil précédent reprend sur {migrated.Current}");

                report["celebrations"] = OnboardingCelebration.Played;
                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                report["failures"] = failures;
                exitCode = failures.Count == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                noteWindows?.Dispose();
                File.WriteAllText(Path.Combine(folder, "onboarding-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (failures.Count > 0) File.WriteAllLines(Path.Combine(folder, "failures.txt"), failures);
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    /// <summary>Le défi : rien sans recherche, puis la vraie commande trouvée et lancée comme depuis le launcher.</summary>
    private static async Task LauncherChallengeAsync(OnboardingWindow window, OnboardingSession session, string folder, string name, List<string> failures, Dictionary<string, object?> report)
    {
        var provider = new DiscoverPleyLauncherProvider(() => window.CelebrateFromOutside(OnboardingStep.Launcher, OnboardingTexts.LauncherSucceeded));
        if (provider.Search(new LauncherQuery("")).Any() || provider.Search(new LauncherQuery("x")).Any()) failures.Add("« Découvrir Pley » apparaît sans vraie recherche");
        if (session.WasAchieved(OnboardingStep.Launcher)) failures.Add("le défi est réussi avant toute recherche");
        var query = new LauncherQuery("Découvrir Pley");
        var row = provider.Search(query).FirstOrDefault();
        if (row is null)
        {
            failures.Add("la recherche « Découvrir Pley » ne trouve pas la commande");
            return;
        }
        var before = OnboardingCelebration.Played;
        row.Primary.Run(new LauncherInvocation(0, query));
        await Settle();
        report["launcherChallenge"] = session.WasAchieved(OnboardingStep.Launcher);
        if (!session.WasAchieved(OnboardingStep.Launcher)) failures.Add("lancer « Découvrir Pley » ne réussit pas le défi");
        if (OnboardingCelebration.Played != before + 1) failures.Add("le défi réussi n’est pas célébré");
        row.Primary.Run(new LauncherInvocation(0, query));
        await Settle();
        if (OnboardingCelebration.Played != before + 1) failures.Add("la célébration se rejoue à chaque lancement");
        CheckTexts(window, "Launcher réussi", failures);
        Draw(window, folder, name + "-reussi", [96, 144]);
    }

    /// <summary>La première note : bouton, note flottante réelle, fond personnalisé, démonstration des styles.</summary>
    private static async Task NotesAsync(OnboardingWindow window, OnboardingSession session, PleyNotesService notes, string folder, string name, List<string> failures, Dictionary<string, object?> report)
    {
        Click(window, "Créer ma première note", failures);
        await Settle();
        if (session.DemoNoteId is not { } id || notes.Store.Find(id) is not { } note)
        {
            failures.Add("le bouton n’a pas créé de note");
            return;
        }
        if (note.Content != OnboardingTexts.DemoNoteContent) failures.Add("la note de démonstration n’a pas le texte prévu");
        if (!session.WasAchieved(OnboardingStep.Notes)) failures.Add("la note créée ne réussit pas l’étape");
        var noteWindow = Application.Current.Windows.OfType<NoteWindow>().FirstOrDefault(candidate => candidate.NoteId == id);
        if (noteWindow is not { IsVisible: true }) failures.Add("la note de démonstration ne s’affiche pas dans une vraie fenêtre");
        CheckTexts(window, "Notes créée", failures);
        Draw(window, folder, name + "-creee", [96, 144]);

        Click(window, "Semi-transparent", failures);
        await Settle();
        if (notes.Store.Find(id)?.Window.Background != NoteBackground.Translucent) failures.Add("le choix du fond ne change pas la vraie note");
        var chosen = notes.Store.Find(id)!.Window.Look;

        Click(window, "Voir les styles", failures);
        await Task.Delay(300);
        await Settle();
        var during = notes.Store.Find(id)!.Window.Look;
        if (during == chosen) failures.Add("la démonstration des styles ne change pas la note");
        if (noteWindow is not null) Draw(noteWindow, folder, name + "-note-style", [96, 144]);
        await Task.Delay(TimeSpan.FromMilliseconds(1400 * 4 + 400));
        await Settle();
        if (notes.Store.Find(id)!.Window.Look != chosen) failures.Add("la note n’a pas retrouvé son apparence après la démonstration");
        if (noteWindow is not null) Draw(noteWindow, folder, name + "-note", [96, 144]);
        report["demoNote"] = new { background = chosen.Background.ToString(), pinned = chosen.IsPinned };
    }

    private static void CheckTexts(OnboardingWindow window, string where, List<string> failures)
    {
        foreach (var text in VisibleTexts(window))
        {
            if (text.Contains("OpenClicky", StringComparison.OrdinalIgnoreCase) || text.Contains("Clicky", StringComparison.Ordinal)) failures.Add($"{where}: « {text} » nomme OpenClicky");
            if (English.Match(text) is { Success: true } match) failures.Add($"{where}: mot anglais « {match.Value} » dans « {text} »");
        }
    }

    private static ButtonBase? FindButton(DependencyObject root, string content)
    {
        if (root is ButtonBase { Content: string text } button && text == content && button.IsVisible) return button;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            if (FindButton(VisualTreeHelper.GetChild(root, i), content) is { } found) return found;
        return null;
    }

    private static void Click(DependencyObject root, string content, List<string> failures)
    {
        if (FindButton(root, content) is not { } button)
        {
            failures.Add($"bouton « {content} » introuvable");
            return;
        }
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static OnboardingWindow Open(OnboardingSession session, ProbeServices services, OnboardingStepPages pages, string? note, bool reduceMotion = true)
    {
        var window = new OnboardingWindow(session, services, pages, note, reduceMotion)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        return window;
    }

    private static IEnumerable<string> VisibleTexts(DependencyObject root)
    {
        if (root is TextBlock { Text: { Length: > 0 } text } && (root as UIElement)?.IsVisible != false) yield return text;
        if (root is ContentControl { Content: string content } && (root as UIElement)?.IsVisible != false) yield return content;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            foreach (var child in VisibleTexts(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(120);
    }

    private static void Draw(Window window, string folder, string name, int[]? scales = null)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        foreach (var dpi in scales ?? [96, 120, 144, 192])
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96), (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var context = background.RenderOpen())
                context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            image.Render(background);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(folder, $"accueil-{name}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }

    // MARK: - Services simulés

    private sealed class ProbePlayer : IAudioPlayer
    {
        public int Played;
        public Task PlayToCompletionAsync(byte[] audio, CancellationToken cancellationToken = default) { Played++; return Task.CompletedTask; }
        public Task PlayPcm16ToCompletionAsync(byte[] pcm16, int sampleRate, CancellationToken cancellationToken = default) { Played++; return Task.CompletedTask; }
        public bool IsPlaying => false;
        public void StopPlayback() { }
    }

    /// <summary>Un PC sans Estelle ni voix française : l’accueil doit rester muet.</summary>
    private sealed class NoFrenchVoices : IOnboardingVoices
    {
        public bool IsEstelleInstalled => false;
        public bool HasFrenchSystemVoice => false;
        public Task<byte[]> EstelleAsync(string text, CancellationToken cancellationToken) => throw new InvalidOperationException("aucune Estelle");
        public Task<byte[]> FrenchSystemVoiceAsync(string text, CancellationToken cancellationToken) => throw new InvalidOperationException("aucune voix");
    }

    private sealed class ProbeProviders : IOnboardingProviders
    {
        public OnboardingProviderSummary Current() => new("Anthropic", "API facturée à l’usage", true, ProviderPage.NotTestedSentence);
        public bool CanTest => false;
        public Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new OnboardingProviderCheck(OnboardingProviderCheckResult.NotTested, "Test non réalisé (sonde)."));
        public void OpenProviderSettings() { }
    }

    private sealed class ProbeModels : IOnboardingVoiceModels
    {
        public event Action? Changed { add { } remove { } }
        public string ModelsFolder => @"C:\Users\exemple\AppData\Local\PleyCompanion\Models";
        public IReadOnlyList<OnboardingVoiceModel> Recommended() =>
        [
            new("parakeet-ultra", "Parakeet Ultra", OnboardingModelRole.Dictation, "Dictée et écoute de l’assistant, en local", "465 Mio", 487_000_000, false, true, true, OnboardingModelPhase.Installed, 1, null),
            new("pocket-estelle", "Pocket TTS · Estelle", OnboardingModelRole.Voice, "Voix naturelle française des réponses, en local", "Environ 250 Mo", 250_000_000, true, false, false, OnboardingModelPhase.Downloading, 0.42, null),
        ];
        public void Download(string id) { }
        public void Cancel(string id) { }
        public void Select(string id) { }
    }

    internal sealed class ProbeDictation : IOnboardingDictationTest
    {
        public event Action? Listening;
        public event Action<double>? Level;
        public event Action<string, double>? Finished;
        public void Begin() { }
        public void End() { }

        public void Simulate(string text, double loudest)
        {
            Listening?.Invoke();
            Level?.Invoke(loudest);
            Finished?.Invoke(text, loudest);
        }
    }

    private sealed class ProbeServices(PleyNotesService notes) : IOnboardingServices
    {
        public ProbePlayer Player { get; } = new();
        public ProbeDictation Dictation { get; } = new();
        public OnboardingStatus? EndedWith { get; private set; }

        private OnboardingNarrator? narrator;
        public OnboardingNarrator Narrator => narrator ??= new(Player, new NoFrenchVoices());

        public DictationHotkey DictationKey => DictationHotkey.RightControl;
        public IOnboardingProviders Providers { get; } = new ProbeProviders();
        public IOnboardingVoiceModels VoiceModels { get; } = new ProbeModels();
        public IOnboardingDictationTest DictationTest => Dictation;
        public Task<HardwareProfile> DetectHardwareAsync() =>
            Task.FromResult(new HardwareProfile(32, "NVIDIA GeForce RTX 4090 Laptop GPU", 16, 412, "C:", 24, true));
        public string MicrophoneName() => "Microphone (Realtek Audio)";
        public void ChangeMicrophone(Action chosen) { }
        public void OpenLauncher() { }
        public PleyNotesService Notes => notes;
        public OnboardingCapabilities Capabilities() => new(HasVoiceModel: true, HasProvider: false, HasObsidianVault: false, HasSync: false,
            HasNotes: notes.Store.Notes.Any(note => note.Id != PleyNotesStore.ScratchpadId));
        public void OpenQuicklinks() { }
        public void OpenSnippets() { }
        public void ShowPointer() { }
        public bool MemoryEnabled { get; set; }
        public void ShowMemory() { }
        public bool HasObsidianVault => false;
        public void ShowObsidianSetup() { }
        public bool SyncConfigured => false;
        public void ShowSync() { }
        public bool IsOpenAtLogin => false;
        public bool SetOpenAtLogin(bool enabled) => enabled;
        public void OpenSettings(DictationSettingsPage page) { }
        public void OpenDataLibrary() { }
        public void OpenModelsFolder() { }
        public void Ended(OnboardingStatus status) => EndedWith = status;
    }
}
