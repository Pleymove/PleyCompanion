// L’accueil de PleyCompanion dans l’application (refonte du 4 décembre 2026). AppComposition le crée une fois ; il se
// branche sur OnboardingHub pour que « Relancer la visite guidée » (paramètres, menu de la zone de notification), les
// visites IA, Obsidian et dictée (OnboardingHub.TryReplay(tour)) et l’ouverture automatique (CompanionManager.Start,
// installation neuve ou accueil interrompu, jamais après une mise à jour) ouvrent sa fenêtre.
// Les autres modules (launcher, notes, liens rapides, extraits, Pley Memory, Pley Sync, Mes données) arrivent par
// OnboardingLinks : l’accueil n’en possède aucun. Les pages des étapes 3, 5 et 6 sont enregistrées par leurs missions
// dans Pages (OnboardingStepPage.cs).

using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Onboarding;

/// <summary>Les autres modules, tels que l’accueil les ouvre.</summary>
internal sealed record OnboardingLinks(
    Action OpenLauncher,
    PleyNotesService Notes,
    Action OpenQuicklinks,
    Action OpenSnippets,
    Action ShowMemory,
    Action ShowObsidianSetup,
    Action ShowSync,
    Func<bool> SyncConfigured,
    Action OpenDataLibrary);

internal sealed class OnboardingModule : IOnboardingServices, IDisposable
{
    private readonly CompanionManager companion;
    private readonly Preferences preferences;
    private readonly PlatformServices platform;
    private readonly OnboardingLinks links;
    private readonly Dispatcher dispatcher;
    private readonly AudioPlayer narrationPlayer = new();
    private readonly CatalogOnboardingVoiceModels voiceModels;
    private readonly Action<OnboardingLaunch> present;
    private readonly Action<OnboardingTour> presentTour;
    private readonly Action discovered;
    private OnboardingWindow? window;
    private bool isDisposed;

    private OnboardingModule(CompanionManager companion, Preferences preferences, PlatformServices platform, OnboardingLinks links, Dispatcher dispatcher)
    {
        this.companion = companion;
        this.preferences = preferences;
        this.platform = platform;
        this.links = links;
        this.dispatcher = dispatcher;
        voiceModels = new CatalogOnboardingVoiceModels(VoiceModelRuntime.Shared, companion.DictationSettings, action => dispatcher.InvokeAsync(action));
        Providers = new RouteOnboardingProviders(() => companion.ShowSettings(DictationSettingsPage.Account), () => companion.SelectedModel);
        Narrator = new OnboardingNarrator(narrationPlayer, new LocalOnboardingVoices(platform.SystemVoice));
        DictationTest = new CompanionDictationTest(companion);
        present = Present;
        presentTour = PresentTour;
        discovered = OnDiscovered;
        Steps.OnboardingCorePages.Register(Pages, this);
    }

    /// <summary>Les pages d’étape ; les missions D (voix), E (IA) et F (mémoire) y enregistrent la leur depuis AppComposition.</summary>
    public OnboardingStepPages Pages { get; } = new();

    public static OnboardingModule Create(CompanionManager companion, Preferences preferences, PlatformServices platform, OnboardingLinks links, Dispatcher dispatcher)
    {
        var module = new OnboardingModule(companion, preferences, platform, links, dispatcher);
        OnboardingHub.Present = module.present;
        OnboardingHub.PresentTour = module.presentTour;
        OnboardingHub.Discovered = module.discovered;
        return module;
    }

    /// <summary>Ouvre la fenêtre (ou la ramène devant si elle est déjà ouverte) : lancement automatique ou relance générale.</summary>
    public void Present(OnboardingLaunch launch) => dispatcher.InvokeAsync(() =>
    {
        if (isDisposed || BringToFront()) return;
        var store = OnboardingStore.For(preferences, OnboardingTour.General);
        var saved = store.Load();
        OnboardingSession session;
        string? note = null;
        switch (launch)
        {
            case OnboardingLaunch.Resume when saved is { IsUnfinished: true }:
                session = OnboardingSession.Resume(store, saved!, automatic: true);
                note = OnboardingTexts.ResumedNote;
                break;
            case OnboardingLaunch.Replay:
                session = OnboardingSession.Start(store, isReplay: true);
                note = OnboardingTexts.ReplayNote;
                break;
            default:
                session = OnboardingSession.Start(store, isReplay: false);
                break;
        }
        Show(session, launch.ToString(), note);
    });

    /// <summary>Une visite relancée par la personne : présentation générale, IA, Obsidian ou dictée.</summary>
    public void PresentTour(OnboardingTour tour)
    {
        if (tour == OnboardingTour.General)
        {
            Present(OnboardingLaunch.Replay);
            return;
        }
        dispatcher.InvokeAsync(() =>
        {
            if (isDisposed || BringToFront()) return;
            var session = OnboardingSession.Start(OnboardingStore.For(preferences, tour), isReplay: true, tour);
            Show(session, $"Tour {OnboardingSteps.RawValue(tour)}", note: null);
        });
    }

    private bool BringToFront()
    {
        if (window is null) return false;
        if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
        return true;
    }

    private void Show(OnboardingSession session, string launch, string? note)
    {
        AppLog.Write($"onboarding: window shown ({launch}, {OnboardingSteps.RawValue(session.Current)}, {session.Steps.Count} steps)");
        window = new OnboardingWindow(session, this, Pages, note, ReduceMotion);
        window.Closed += (_, _) => window = null;
        window.Show();
        window.Activate();
    }

    /// <summary>
    /// La commande « Découvrir Pley » a été lancée depuis Alt + Espace : l’accueil ouvert note la réussite et célèbre ;
    /// sans accueil ouvert, seule la célébration se joue (démonstration de l’aide), et la réussite est notée pour une
    /// présentation interrompue qui reprendra.
    /// </summary>
    private void OnDiscovered() => dispatcher.InvokeAsync(() =>
    {
        if (isDisposed) return;
        AppLog.Write("onboarding: discover command run");
        if (window is not null && window.Session.Steps.Contains(OnboardingStep.Launcher))
        {
            window.CelebrateFromOutside(OnboardingStep.Launcher, OnboardingTexts.LauncherSucceeded);
            return;
        }
        var store = OnboardingStore.For(preferences, OnboardingTour.General);
        if (store.Load() is { IsUnfinished: true } saved && !saved.Achieved.Contains(OnboardingSteps.RawValue(OnboardingStep.Launcher)))
            store.Save(saved with { Achieved = [.. saved.Achieved, OnboardingSteps.RawValue(OnboardingStep.Launcher)] });
        OnboardingCelebration.ShowFloating(OnboardingTexts.LauncherSucceeded, ReduceMotion);
    });

    private bool ReduceMotion => preferences.GetBool(DictationSettings.Keys.ReduceAnimation) || !System.Windows.SystemParameters.ClientAreaAnimation;

    // MARK: - IOnboardingServices

    public DictationHotkey DictationKey => companion.DictationSettings.DictationKey;
    public IOnboardingProviders Providers { get; }
    public IOnboardingVoiceModels VoiceModels => voiceModels;
    public OnboardingNarrator Narrator { get; }
    public IOnboardingDictationTest DictationTest { get; }

    public Task<HardwareProfile> DetectHardwareAsync() => Task.Run(() => WindowsHardware.Detect(voiceModels.ModelsFolder));

    public string MicrophoneName() => companion.MicrophoneName();

    public void ChangeMicrophone(Action chosen) => companion.PresentMicrophoneMenu(() =>
    {
        // Une prise en cours garde le micro qu’elle a ouvert : elle s’arrête pour que la suivante prenne le nouveau.
        companion.CancelTakeInProgress();
        chosen();
    });

    public void OpenLauncher() => links.OpenLauncher();
    public PleyNotesService Notes => links.Notes;

    public OnboardingCapabilities Capabilities() => new(
        HasVoiceModel: HasDictationModel(),
        HasProvider: Providers.Current().IsConfigured,
        HasObsidianVault: HasObsidianVault,
        HasSync: SyncConfigured,
        HasNotes: links.Notes.Store.Notes.Any(note => note.Id != PleyNotesStore.ScratchpadId));

    /// <summary>Un modèle de dictée local est installé (Voxtral, Parakeet ou un autre du catalogue).</summary>
    private bool HasDictationModel() =>
        voiceModels.Recommended().Any(model => model.Role == OnboardingModelRole.Dictation && model.IsInstalled)
        || VoiceModelRuntime.Shared?.Models.OfType<ParakeetDictation>().Any(model => model.IsModelInstalled) == true;
    public void OpenQuicklinks() => links.OpenQuicklinks();
    public void OpenSnippets() => links.OpenSnippets();
    public void ShowPointer() => companion.IntroducePointerForTour();

    public bool MemoryEnabled
    {
        get => MemorySettings.Load(preferences).Enabled;
        set
        {
            preferences.Set(MemorySettings.EnabledKey, value);
            AppLog.Write($"onboarding: Pley Memory {(value ? "on" : "off")}");
        }
    }

    public void ShowMemory() => links.ShowMemory();
    public bool HasObsidianVault => MemorySettings.Load(preferences).HasVault;
    public void ShowObsidianSetup() => links.ShowObsidianSetup();
    public bool SyncConfigured => links.SyncConfigured();
    public void ShowSync() => links.ShowSync();

    public bool IsOpenAtLogin => companion.IsOpenAtLogin;
    public bool SetOpenAtLogin(bool enabled) => companion.SetOpenAtLogin(enabled);
    public void OpenSettings(DictationSettingsPage page) => companion.ShowSettings(page);
    public void OpenDataLibrary() => links.OpenDataLibrary();
    public void OpenModelsFolder() => WindowsHardware.OpenFolder(voiceModels.ModelsFolder);

    public void Ended(OnboardingStatus status)
    {
        AppLog.Write($"onboarding: {OnboardingState.RawValue(status)}");
        if (status is not (OnboardingStatus.Completed or OnboardingStatus.Dismissed)) return;
        // Ce que la visite historique notait à sa fin : les offres et la visite des paramètres qui l’attendent suivent.
        preferences.Set(FirstRunTourController.DoneKey, true);
        companion.HasCompletedOnboarding = true;
        companion.DictationSettings.HasCompletedDictationOnboarding = true;
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        if (ReferenceEquals(OnboardingHub.Present, present)) OnboardingHub.Present = null;
        if (ReferenceEquals(OnboardingHub.PresentTour, presentTour)) OnboardingHub.PresentTour = null;
        if (ReferenceEquals(OnboardingHub.Discovered, discovered)) OnboardingHub.Discovered = null;
        window?.Close();
        Narrator.Stop();
        DictationTest.End();
        voiceModels.Dispose();
    }
}
