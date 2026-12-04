// Branche les suggestions de configuration (Mission G) sur l’application : où lire les quatre capacités, ce que font les
// boutons des cartes, les visites de repli, et quand les cartes se redessinent. AppComposition l’appelle une fois.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Setup;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Sync;
using OpenClicky.Windows.TaskWidget;

namespace OpenClicky.Windows.Setup;

/// <summary>Les autres modules, tels que les cartes les ouvrent.</summary>
internal sealed record SetupLinks(Action ShowObsidianSetup, Action ShowMemory, Action ShowSync, Func<bool> SyncConfigured);

internal sealed class SetupComposition : IDisposable
{
    /// <summary>Les préférences qui changent une capacité : le coffre de Pley Memory, Pley Sync.</summary>
    private static readonly string[] WatchedKeys = [MemorySettings.VaultKey, MemorySettings.EnabledKey, SyncSettings.EnabledKey, SyncSettings.FolderKey];

    private readonly List<IDisposable> observations = [];
    private readonly Action notify;

    public SetupSuggestionCenter Center { get; }

    private SetupComposition(SetupSuggestionCenter center, Preferences preferences)
    {
        Center = center;
        notify = center.NotifyCapabilitiesChanged;
        OpenClickyConfiguration.CredentialsChanged += notify;
        OpenClickyConfiguration.SettingsChanged += notify;
        foreach (var key in WatchedKeys) observations.Add(preferences.Observe(key, notify));
        observations.Add(TaskBoardSource.Listen(notify));
    }

    public static SetupComposition Create(Preferences preferences, CompanionManager companion, SetupLinks links)
    {
        var capabilities = new DelegateSetupCapabilities(
            hasAiProvider: () => RouteOnboardingProviders.Answering(ProviderCredentials.Current()) is not null,
            hasSpeechRecognition: HasInstalledRecognitionModel,
            hasObsidian: () => MemorySettings.Load(preferences).HasVault || TaskBoardSource.Snapshot.Connection.IsConnected,
            hasSync: links.SyncConfigured);
        var tours = SetupTourRegistry.Shared;
        // Les visites de repli, tant que la mission qui possède la vraie visite ne l’a pas inscrite.
        tours.SetFallback(SetupFeature.AiProvider, () => companion.ShowSettings(DictationSettingsPage.Clicky));
        tours.SetFallback(SetupFeature.SpeechRecognition, () => companion.ShowDictationWindow(section: DictationSection.Words));
        tours.SetFallback(SetupFeature.Obsidian, links.ShowMemory);
        tours.SetFallback(SetupFeature.Sync, links.ShowSync);
        var actions = new DelegateSetupActions(feature =>
        {
            switch (feature)
            {
                case SetupFeature.AiProvider: companion.ShowSettings(DictationSettingsPage.Account); break;
                case SetupFeature.SpeechRecognition: companion.ShowSettings(DictationSettingsPage.Recognition); break;
                case SetupFeature.Obsidian: links.ShowObsidianSetup(); break;
                default: links.ShowSync(); break;
            }
        }, tours);
        var center = new SetupSuggestionCenter(preferences, capabilities, actions, () => IsOnboardingInProgress(preferences));
        SetupSuggestionCenter.Shared = center;
        return new SetupComposition(center, preferences);
    }

    /// <summary>
    /// L’accueil d’une installation neuve qui va encore se rouvrir tout seul : pendant ce temps, rien n’est noté (l’accueil
    /// présente déjà tout). Une visite relancée par la personne, ou un accueil qui ne se rouvrira plus, ne compte pas.
    /// </summary>
    internal static bool IsOnboardingInProgress(Preferences preferences) =>
        OnboardingLaunchPolicy.Decide(profileIsNew: false, new OnboardingStore(preferences).Load(), isAutomatedRun: false) == OnboardingLaunch.Resume;

    /// <summary>Un modèle de reconnaissance vocale téléchargé : ceux du code, puis ceux que le catalogue a installés.</summary>
    private static bool HasInstalledRecognitionModel()
    {
        if (VoiceModelRuntime.Shared is not { } runtime) return false;
        var ids = VoiceModelCatalog.Recognition.Select(model => model.Info.Id)
            .Concat(CatalogModels.InstalledEntries().Where(entry => entry.Kind == VoiceModelKind.Stt).Select(entry => entry.Id))
            .Distinct(StringComparer.Ordinal);
        return ids.Any(id => runtime.FindRecognizer(id)?.IsModelInstalled == true);
    }

    public void Dispose()
    {
        OpenClickyConfiguration.CredentialsChanged -= notify;
        OpenClickyConfiguration.SettingsChanged -= notify;
        foreach (var observation in observations) observation.Dispose();
        observations.Clear();
        if (ReferenceEquals(SetupSuggestionCenter.Shared, Center)) SetupSuggestionCenter.Shared = null;
    }
}
