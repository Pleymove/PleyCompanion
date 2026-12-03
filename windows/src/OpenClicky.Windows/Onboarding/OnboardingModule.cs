// L’accueil de PleyCompanion dans l’application (Mission 6). AppComposition le crée une fois ; il se branche sur
// OnboardingHub pour que « Relancer la visite guidée » (paramètres, menu de la zone de notification) et l’ouverture
// automatique (CompanionManager.Start, installation neuve ou accueil interrompu) ouvrent sa fenêtre.
// Les autres modules (launcher, liens rapides, extraits, Pley Memory, Pley Sync, Mes données) arrivent par
// OnboardingLinks : l’accueil n’en possède aucun.

using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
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
    private readonly OnboardingStore store;
    private readonly AudioPlayer narrationPlayer = new();
    private readonly CatalogOnboardingVoiceModels voiceModels;
    private readonly Action<OnboardingLaunch> present;
    private OnboardingWindow? window;
    private bool isDisposed;

    private OnboardingModule(CompanionManager companion, Preferences preferences, PlatformServices platform, OnboardingLinks links, Dispatcher dispatcher)
    {
        this.companion = companion;
        this.preferences = preferences;
        this.platform = platform;
        this.links = links;
        this.dispatcher = dispatcher;
        store = new OnboardingStore(preferences);
        voiceModels = new CatalogOnboardingVoiceModels(VoiceModelRuntime.Shared, companion.DictationSettings, action => dispatcher.InvokeAsync(action));
        Providers = new RouteOnboardingProviders(() => companion.ShowSettings(DictationSettingsPage.Account), () => companion.SelectedModel);
        Narrator = new OnboardingNarrator(narrationPlayer, new LocalOnboardingVoices(platform.SystemVoice));
        DictationTest = new CompanionDictationTest(companion);
        present = Present;
    }

    public static OnboardingModule Create(CompanionManager companion, Preferences preferences, PlatformServices platform, OnboardingLinks links, Dispatcher dispatcher)
    {
        var module = new OnboardingModule(companion, preferences, platform, links, dispatcher);
        OnboardingHub.Present = module.present;
        return module;
    }

    /// <summary>Ouvre la fenêtre (ou la ramène devant si elle est déjà ouverte).</summary>
    public void Present(OnboardingLaunch launch) => dispatcher.InvokeAsync(() =>
    {
        if (isDisposed) return;
        if (window is not null)
        {
            if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
            window.Activate();
            return;
        }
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
        AppLog.Write($"onboarding: window shown ({launch}, {OnboardingSteps.RawValue(session.Current)}, {session.Steps.Count} steps)");
        window = new OnboardingWindow(session, this, note, ReduceMotion);
        window.Closed += (_, _) => window = null;
        window.Show();
        window.Activate();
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
        window?.Close();
        Narrator.Stop();
        DictationTest.End();
        voiceModels.Dispose();
    }
}
