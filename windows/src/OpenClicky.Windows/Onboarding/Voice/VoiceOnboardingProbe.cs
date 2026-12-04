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
        var failures = new List<string>();
        async Task Show(string name, Action change, VoiceStepStage expected)
        {
            change();
            await Settle(window);
            await capture(name);
            AppLog.Write($"onboarding probe: voice state {name} ({Page.LastPlan?.Stage})");
            if (Page.LastPlan?.Stage != expected) failures.Add($"{name} : état {Page.LastPlan?.Stage} au lieu de {expected}");
        }
        void Expect(bool condition, string failure)
        {
            if (!condition) failures.Add(failure);
        }

        // Par défaut (capture de la sonde de l’accueil) : Voxtral proposé, pas d’essai sans modèle.
        Expect(Page.LastPlan is { Stage: VoiceStepStage.Offer, CanPractice: false }, "installation neuve : Voxtral n’est pas proposé seul");
        Expect(Page.Field is null, "installation neuve : un essai est proposé sans modèle");
        Expect(FindButton(window, "Télécharger (2,83 Go)") is not null, "le bouton « Télécharger (2,83 Go) » manque");

        await Show("telechargement", () => Models.Downloading(0.42, seconds: 0), VoiceStepStage.Downloading);
        Expect(FindButton(window, "Mettre en pause") is not null, "le téléchargement de Voxtral ne se met pas en pause");
        await Show("telechargement-debit", () => Models.Downloading(0.47, seconds: 10), VoiceStepStage.Downloading);
        Expect(VisibleTexts(window).Any(text => text.Contains("Mo/s") && text.Contains("restante")), "le débit et le temps restant ne s’affichent pas");
        await Show("verification", () => Models.Phase(OnboardingModelPhase.Unpacking), VoiceStepStage.Installing);
        await Show("echec-reprise", () => Models.Failed("La connexion a été interrompue."), VoiceStepStage.Failed);
        Expect(VisibleTexts(window).Any(text => text.Contains("déjà reçus")), "la reprise n’indique pas ce qui est déjà reçu");
        Models.Weak();
        await Page.ReassessHardwareAsync();
        await Show("pc-trop-juste", () => { }, VoiceStepStage.TooWeak);
        Expect(FindButton(window, "Télécharger Parakeet Ultra (487 Mo)") is not null, "un PC trop juste ne se voit pas proposer Parakeet Ultra");
        // Revue Codex (PR 86) : Parakeet déjà installé mais pas choisi, sur ce même PC : « Utiliser », jamais « Télécharger ».
        await Show("parakeet-installe-non-choisi", () => Models.ParakeetInstalledNotSelected(), VoiceStepStage.Ready);
        Expect(FindButton(window, "Télécharger Parakeet Ultra (487 Mo)") is null, "un modèle déjà installé est proposé au téléchargement");
        Expect(Page.Field is null, "l’essai est proposé alors que la dictée choisie ne comprend pas le français");
        var use = FindButton(window, "Utiliser Parakeet Ultra pour la dictée");
        Expect(use is not null, "un modèle déjà installé n’est pas proposé à l’usage");
        await Show("parakeet-choisi", () => use?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)), VoiceStepStage.Ready);
        Expect(Page.Field is not null, "choisir le modèle installé n’ouvre pas l’essai");
        Models.ParakeetInstalled();
        await Page.ReassessHardwareAsync();
        await Show("deja-installe-parakeet", () => { }, VoiceStepStage.Ready);
        Expect(Page.Field is not null, "un modèle déjà installé ne propose pas l’essai");
        await Show("pret", () => Models.VoxtralInstalled(), VoiceStepStage.Ready);

        // L’essai : une dictée rejouée segment par segment, comme la dictée réelle l’écrit.
        var take = Guid.NewGuid();
        await Show("essai-en-cours", () =>
        {
            Page.Field?.Focus();
            Page.Field?.Write(new DictatedSegment(take, "Bonjour,", 1, IsFinal: false));
            Page.Field?.Write(new DictatedSegment(take, " j’essaie", 1, IsFinal: false));
        }, VoiceStepStage.Ready);
        Expect(FindButton(window, "Valider l’essai") is not { IsVisible: true }, "l’essai se valide avant cinq mots dictés");
        await Show("essai-reussi", () =>
        {
            Page.Field?.Write(new DictatedSegment(take, " la dictée de PleyCompanion.", 4, IsFinal: false));
            Page.Field?.Write(new DictatedSegment(take, " Mes mots s’écrivent pendant que je parle,", 7, IsFinal: false));
            Page.Field?.Write(new DictatedSegment(take, " sans toucher au clavier.", 4, IsFinal: true));
        }, VoiceStepStage.Ready);
        Expect(Page.Field?.Text == VoiceStepTexts.ExampleSentence, $"le champ contient « {Page.Field?.Text} » au lieu de la phrase dictée");
        Expect(FindButton(window, "Valider l’essai") is { IsVisible: true }, "le bouton « Valider l’essai » n’apparaît pas après une vraie dictée");
        await Show("essai-valide", () =>
        {
            var validate = FindButton(window, "Valider l’essai");
            validate?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }, VoiceStepStage.Ready);
        Expect(FindButton(window, "✓ " + VoiceStepTexts.Validated) is not null, "l’essai validé ne l’indique pas");

        // Un texte tapé au clavier n’est jamais une dictée.
        FindButton(window, "Effacer")?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Page.Field!.Text = "Ce texte est tapé au clavier et ne doit jamais valider l’essai de dictée.";
        await Settle(window);
        Expect(VisibleTexts(window).Any(text => text.StartsWith("Mots dictés : 0", StringComparison.Ordinal)), "un texte tapé compte comme dicté");

        // Remise à l’état par défaut pour la suite de la sonde.
        Models.Reset();
        await Page.ReassessHardwareAsync();
        await Settle(window);
        if (failures.Count > 0) throw new InvalidOperationException("Étape vocale : " + string.Join(" ; ", failures));
    }

    private static IEnumerable<string> VisibleTexts(DependencyObject root)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is TextBlock { Text.Length: > 0, IsVisible: true } block) yield return block.Text;
            foreach (var text in VisibleTexts(child)) yield return text;
        }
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
    private bool parakeetSelected;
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
            487_000_000, false, parakeetInstalled, parakeetInstalled && parakeetSelected && !voxtralSelected,
            parakeetInstalled ? OnboardingModelPhase.Installed : OnboardingModelPhase.NotInstalled, parakeetInstalled ? 1 : 0, null);

    public CurrentDictation CurrentDictation() => voxtralSelected
        ? new(VoxtralId, "Voxtral Mini 4B Realtime · Q4_K_M", true, true, true, true)
        : parakeetInstalled && parakeetSelected
            ? new("parakeet-ultra", "Parakeet Ultra", true, true, true, false)
            : new(null, "Moonshine (anglais)", true, true, false, false);

    public Task<VoiceHardwareAdvice?> AssessAsync(string id, CancellationToken cancellationToken) => Task.FromResult<VoiceHardwareAdvice?>(advice);

    public long PartialBytes(string id) => id == VoxtralId && voxtral is OnboardingModelPhase.Failed ? (long)(VoxtralBytes * 0.47) : 0;

    // La sonde ne télécharge rien : seul « Utiliser » (Select) change l’état simulé.
    public void Download(string id) { }
    public void Cancel(string id) { }
    public void Select(string id)
    {
        if (id != "parakeet-ultra" || !parakeetInstalled) return;
        parakeetSelected = true;
        Changed?.Invoke();
    }

    /// <summary>Parakeet est sur le PC, mais la dictée utilise encore Moonshine (le matériel reste tel quel).</summary>
    public void ParakeetInstalledNotSelected()
    {
        parakeetInstalled = true;
        parakeetSelected = false;
        Changed?.Invoke();
    }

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
        parakeetSelected = true;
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
        parakeetSelected = false;
        voxtralSelected = false;
        advice = Comfortable;
        Now = Start;
        Changed?.Invoke();
    }
}
