// Étape 5 de l’accueil : ce dont la page IA a besoin du reste de l’application, derrière une interface. L’application
// réelle (CompanionOnboardingAi) branche l’assistant, les modèles vocaux et le test réel des fournisseurs ; la sonde
// de la CI (OnboardingAiProbe) répond sans réseau, sans clé et sans profil.

using System.Windows;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding.Ai;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Windows.AppWindow;

namespace OpenClicky.Windows.Onboarding.Ai;

internal interface IOnboardingAi
{
    /// <summary>La connexion des fournisseurs, avec le test réel de la page Fournisseurs IA.</summary>
    OnboardingAiSetup Setup { get; }

    /// <summary>Ce que le PC sait faire pour l’essai : reconnaissance vocale et voix installées.</summary>
    OnboardingAiSpeech Speech();

    /// <summary>
    /// Suit l’assistant pendant l’essai : chaque vraie réponse, et son état (réfléchit, répond, au repos). Les rappels
    /// peuvent arriver sur n’importe quel fil. Dispose arrête le suivi.
    /// </summary>
    IDisposable WatchAssistant(Action<OnboardingAiAnswer> answered, Action<CompanionVoiceState> state);

    /// <summary>Ouvre une adresse dans le navigateur (site d’un fournisseur, connexion OpenAI).</summary>
    void OpenUrl(string url);

    /// <summary>Ouvre Paramètres › Fournisseurs IA, pour tout ce que l’accueil ne règle pas.</summary>
    void OpenProviderSettings();
}

/// <summary>L’application réelle : l’assistant du compagnon, les modèles installés, shell.json et le test réel.</summary>
internal sealed class CompanionOnboardingAi : IOnboardingAi
{
    private readonly CompanionManager companion;
    private readonly Action openProviderSettings;

    public CompanionOnboardingAi(CompanionManager companion, Action openProviderSettings)
    {
        this.companion = companion;
        this.openProviderSettings = openProviderSettings;
        // shell.json change hors du fil de l’interface (après le test) : les paramètres ouverts se redessinent sur leur fil.
        Setup = new OnboardingAiSetup(new LiveOnboardingAiBackend(() => companion.SelectedModel, () =>
        {
            if (Application.Current?.Dispatcher is { } dispatcher) dispatcher.BeginInvoke(ShellSettingsRevision.NoteChanged);
        }));
    }

    public OnboardingAiSetup Setup { get; }

    public OnboardingAiSpeech Speech()
    {
        var runtime = VoiceModelRuntime.Shared;
        if (runtime is null) return new(false, false);
        var canListen = CatalogModels.AllStt().Any(model => runtime.FindRecognizer(model)?.IsModelInstalled == true);
        var canSpeak = SpeechVoiceChoices.AllCases.Any(choice => runtime.FindVoice(choice)?.IsModelInstalled == true);
        return new(canListen, canSpeak);
    }

    public IDisposable WatchAssistant(Action<OnboardingAiAnswer> answered, Action<CompanionVoiceState> state)
    {
        companion.AssistantAnswered += answered;
        companion.VoiceStateChanged += state;
        return new Unsubscriber(() =>
        {
            companion.AssistantAnswered -= answered;
            companion.VoiceStateChanged -= state;
        });
    }

    public void OpenUrl(string url) => Ui.OpenExternal(url);

    public void OpenProviderSettings() => openProviderSettings();

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        private Action? pending = dispose;

        public void Dispose() => Interlocked.Exchange(ref pending, null)?.Invoke();
    }
}
