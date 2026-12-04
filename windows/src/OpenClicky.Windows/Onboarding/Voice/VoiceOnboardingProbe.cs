// La sonde de la CI de l’étape « Parlez au lieu de taper » (0.14, mission D), lancée par --pley-smoke-onboarding :
// aucun profil, aucun réseau, aucun téléchargement, aucun microphone. Les modèles sont simulés (ProbeVoiceModels) et
// l’essai rejoue une dictée par la même entrée que la vraie (DictationPracticeField.Write), pour capturer chaque état
// de l’étape à côté de la capture par défaut de la sonde de l’accueil.
//
// Les captures montrent l’interface ; elles ne prouvent ni le téléchargement réel de Voxtral, ni la dictée réelle,
// vérifiés à la main sur un PC (liste de vérifications de la PR).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Onboarding.Voice;

namespace OpenClicky.Windows.Onboarding.Voice;

internal static class VoiceOnboardingProbe
{
    public static ProbeVoiceModels Models { get; } = new();

    /// <summary>La page enregistrée dans la sonde (OnboardingProbePages, ligne « voice »).</summary>
    public static VoiceOnboardingPage Page { get; } = new(Models, () => Models.Now);

    /// <summary>
    /// Appelée par la sonde de l’accueil après la capture par défaut de l’étape (Voxtral proposé) : fait défiler les
    /// états et capture chacun sous « 03-voice-&lt;nom&gt; ».
    /// </summary>
    public static async Task CaptureStatesAsync(Window window, Func<string, Task> capture)
    {
        async Task Show(string name, Action change)
        {
            change();
            await Settle(window);
            await capture(name);
            AppLog.Write($"onboarding probe: voice state {name} ({Page.LastPlan?.Stage})");
        }

        await Show("telechargement", () => Models.Downloading(0.42, seconds: 0));
        await Show("telechargement-debit", () => Models.Downloading(0.47, seconds: 10));
        await Show("verification", () => Models.Phase(OnboardingModelPhase.Unpacking));
        await Show("echec-reprise", () => Models.Failed("La connexion a été interrompue."));
        await Show("pc-trop-juste", () => Models.Weak());
        await Show("deja-installe-parakeet", () => Models.ParakeetInstalled());
        await Show("pret", () => Models.VoxtralInstalled());

        // L’essai : une dictée rejouée segment par segment, comme la dictée réelle l’écrit.
        var take = Guid.NewGuid();
        await Show("essai-en-cours", () =>
        {
            Page.Field?.Focus();
            Page.Field?.Write(new DictatedSegment(take, "Bonjour, j’essaie la dictée", 4, IsFinal: false));
            Page.Field?.Write(new DictatedSegment(take, " de PleyCompanion.", 2, IsFinal: false));
        });
        await Show("essai-reussi", () =>
        {
            Page.Field?.Write(new DictatedSegment(take, " Mes mots s’écrivent pendant que je parle,", 7, IsFinal: false));
            Page.Field?.Write(new DictatedSegment(take, " sans toucher au clavier.", 4, IsFinal: true));
        });
        await Show("essai-valide", () =>
        {
            var validate = FindButton(window, "Valider l’essai");
            validate?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        });

        // Remise à l’état par défaut pour la suite de la sonde.
        Models.Reset();
        await Settle(window);
    }

    private static async Task Settle(Window window)
    {
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(450);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Render);
    }

    private static Button? FindButton(DependencyObject root, string content)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is Button { Content: string text } button && text == content) return button;
            if (FindButton(child, content) is { } found) return found;
        }
        return null;
    }
}

/// <summary>Des modèles simulés pour la sonde : leur état change à la demande.</summary>
internal sealed class ProbeVoiceModels : IOnboardingVoiceModels
{
    private const string VoxtralId = CatalogOnboardingVoiceModels.RecommendedDictationId;
    private const long VoxtralBytes = 2_830_493_984;
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private OnboardingModelPhase voxtral = OnboardingModelPhase.NotInstalled;
    private double progress;
    private string? error;
    private bool parakeetInstalled;
    private bool voxtralSelected;
    private VoiceHardwareAdvice advice = Comfortable;

    private static readonly VoiceHardwareAdvice Comfortable = new(VoiceHardwareVerdict.Comfortable, true,
        "Votre PC convient : sur le GPU NVIDIA GeForce RTX 4070 : environ 3,9 Go de mémoire vidéo sur 12,0 Go (estimation).");

    public DateTimeOffset Now { get; private set; } = Start;

    public event Action? Changed;

    public string ModelsFolder => @"C:\Users\Exemple\AppData\Local\PleyCompanion\models";

    public IReadOnlyList<OnboardingVoiceModel> Recommended() => [RecommendedDictation()];

    public OnboardingVoiceModel RecommendedDictation() =>
        new(VoxtralId, "Voxtral Mini 4B Realtime · Q4_K_M", OnboardingModelRole.Dictation, "Dictée en temps réel et écoute de l’assistant, en local",
            "2,83 Go", VoxtralBytes, false, voxtral == OnboardingModelPhase.Installed, voxtralSelected, voxtral, progress, error, IsStreaming: true);

    public OnboardingVoiceModel LighterDictation() =>
        new("parakeet-ultra", "Parakeet Ultra", OnboardingModelRole.Dictation, "Dictée locale plus légère, sur le processeur", "487 Mo",
            487_000_000, false, parakeetInstalled, parakeetInstalled && !voxtralSelected,
            parakeetInstalled ? OnboardingModelPhase.Installed : OnboardingModelPhase.NotInstalled, parakeetInstalled ? 1 : 0, null);

    public CurrentDictation CurrentDictation() => voxtralSelected
        ? new(VoxtralId, "Voxtral Mini 4B Realtime · Q4_K_M", true, true, true, true)
        : parakeetInstalled
            ? new("parakeet-ultra", "Parakeet Ultra", true, true, true, false)
            : new(null, "Moonshine (anglais)", true, true, false, false);

    public Task<VoiceHardwareAdvice?> AssessAsync(string id, CancellationToken cancellationToken) => Task.FromResult<VoiceHardwareAdvice?>(advice);

    public long PartialBytes(string id) => id == VoxtralId && voxtral is OnboardingModelPhase.Failed ? (long)(VoxtralBytes * 0.47) : 0;

    // La sonde ne télécharge rien : les boutons n’ont pas d’effet.
    public void Download(string id) { }
    public void Cancel(string id) { }
    public void Select(string id) { }

    public void Downloading(double fraction, int seconds)
    {
        voxtral = OnboardingModelPhase.Downloading;
        progress = fraction;
        Now = Start.AddSeconds(seconds);
        Changed?.Invoke();
    }

    public void Phase(OnboardingModelPhase phase)
    {
        voxtral = phase;
        Changed?.Invoke();
    }

    public void Failed(string message)
    {
        voxtral = OnboardingModelPhase.Failed;
        error = message;
        Changed?.Invoke();
    }

    public void Weak()
    {
        voxtral = OnboardingModelPhase.NotInstalled;
        error = null;
        advice = new(VoiceHardwareVerdict.Insufficient, true,
            "Mémoire insuffisante : environ 3,9 Go nécessaires, 7,9 Go de mémoire vive (estimation, avec 4 Go laissés à Windows).");
        Changed?.Invoke();
    }

    public void ParakeetInstalled()
    {
        advice = Comfortable;
        parakeetInstalled = true;
        Changed?.Invoke();
    }

    public void VoxtralInstalled()
    {
        voxtral = OnboardingModelPhase.Installed;
        voxtralSelected = true;
        progress = 1;
        Changed?.Invoke();
    }

    public void Reset()
    {
        voxtral = OnboardingModelPhase.NotInstalled;
        progress = 0;
        error = null;
        parakeetInstalled = false;
        voxtralSelected = false;
        advice = Comfortable;
        Now = Start;
        Changed?.Invoke();
    }
}
