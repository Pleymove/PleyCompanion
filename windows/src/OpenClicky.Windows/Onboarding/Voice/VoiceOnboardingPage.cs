// L’étape 3 de l’accueil, « Parlez au lieu de taper » (0.14, mission D).
//
// En haut, la carte du modèle : Voxtral Mini 4B Realtime Q4_K_M, recommandé, avec sa taille, la place nécessaire,
// l’avis sur le matériel, puis le téléchargement (progression, débit, temps restant, pause et reprise, vérification et
// installation automatiques). Un modèle compatible déjà installé est détecté : rien n’est téléchargé pour rien. Un PC
// trop juste est prévenu et un modèle plus léger lui est proposé, sans rien changer en silence.
//
// En dessous, dès qu’un modèle est prêt, l’essai : un vrai champ de texte qui reçoit la dictée par segments, au fur et à
// mesure (DictationPracticeField). L’essai réussit sur des mots vraiment dictés et présents dans le champ, jamais sur un
// texte tapé ; le bouton « Valider l’essai » apparaît alors et joue la célébration de l’accueil.
//
// L’étape reste facultative : « Suivant » et « Passer » ne sont jamais grisés, et un téléchargement lancé continue si
// la personne quitte l’étape (le modèle devient celui de la dictée à la fin).

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Onboarding.Voice;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding.Voice;

internal sealed class VoiceOnboardingPage : IOnboardingStepPage
{
    private readonly IOnboardingVoiceModels? modelsOverride;
    private readonly Func<DateTimeOffset> clock;
    private readonly DownloadMeter meter = new();
    private readonly DictationPractice practice = new();
    private VoiceHardwareAdvice? advice;
    private HardwareProfile? hardware;
    private bool hardwareRead;

    // Ce qui vit pendant que l’étape est affichée ; libéré par Leave.
    private OnboardingStepHost? host;
    private IOnboardingVoiceModels? models;
    private CancellationTokenSource? leaving;
    private IDisposable? targetRegistration;
    private IOnboardingDictationTest? test;
    private StackPanel? modelArea;
    private StackPanel? practiceArea;
    private DictationPracticeField? field;
    private ProgressBar? level;
    private ContentControl? status;
    private TextBlock? goal;
    private Border? progressiveBadge;
    private Button? validate;
    private bool refreshQueued;
    private DateTime lastRender;
    private static readonly TimeSpan MinimumRenderInterval = TimeSpan.FromMilliseconds(250);
    private bool wasPracticeReady;
    private bool takeInserted;
    private string? downloadingId;

    /// <param name="models">Les modèles à montrer ; par défaut ceux des services de l’accueil (la sonde de la CI passe les siens).</param>
    public VoiceOnboardingPage(IOnboardingVoiceModels? models = null, Func<DateTimeOffset>? clock = null)
    {
        modelsOverride = models;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public OnboardingStep Step => OnboardingStep.Voice;

    /// <summary>Le dernier état affiché (sonde de la CI et journal).</summary>
    internal VoiceStepPlan? LastPlan { get; private set; }

    /// <summary>Le champ d’essai affiché, s’il y en a un (sonde de la CI).</summary>
    internal DictationPracticeField? Field => field;

    public OnboardingPage? Texts(OnboardingStepHost host) => VoiceStepTexts.Page(host.Services.DictationKey);

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        this.host = host;
        models = modelsOverride ?? host.Services.VoiceModels;
        leaving = new CancellationTokenSource();
        wasPracticeReady = false;
        // La place libre a pu changer depuis le dernier passage : un disque trop plein est relu.
        if (advice is { DiskIsEnough: false }) hardwareRead = false;

        var root = new StackPanel();
        modelArea = new StackPanel();
        practiceArea = new StackPanel();
        root.Children.Add(modelArea);
        root.Children.Add(practiceArea);
        var optional = Styled(new TextBlock { Text = VoiceStepTexts.Optional, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }, "Pley.Caption");
        root.Children.Add(optional);

        models.Changed += OnModelsChanged;
        Render();
        _ = ReadHardwareAsync(leaving.Token);
        return root;
    }

    public void Leave()
    {
        if (models is not null) models.Changed -= OnModelsChanged;
        StopPractice();
        leaving?.Cancel();
        leaving?.Dispose();
        leaving = null;
        modelArea = null;
        practiceArea = null;
        host = null;
        models = null;
    }

    // MARK: Modèle

    /// <summary>Relit le matériel (sonde de la CI, qui simule un autre PC).</summary>
    internal Task ReassessHardwareAsync()
    {
        hardwareRead = false;
        return leaving is { } token ? ReadHardwareAsync(token.Token) : Task.CompletedTask;
    }

    private async Task ReadHardwareAsync(CancellationToken cancellationToken)
    {
        if (hardwareRead || host is not { } current || models is not { } source) return;
        try
        {
            var target = source.RecommendedDictation()?.Id;
            var profileTask = current.Services.DetectHardwareAsync();
            var adviceTask = target is null ? Task.FromResult<VoiceHardwareAdvice?>(null) : source.AssessAsync(target, cancellationToken);
            hardware = await profileTask;
            advice = await adviceTask;
            hardwareRead = true;
            AppLog.Write($"onboarding: voice hardware {advice?.Verdict.ToString() ?? "unknown"}, disk {(advice?.DiskIsEnough == false ? "short" : "ok")}");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: voice hardware unreadable ({error.GetType().Name})");
            hardwareRead = true;
        }
        if (!cancellationToken.IsCancellationRequested) Render();
    }

    private void OnModelsChanged()
    {
        // Les changements arrivent par rafales pendant un téléchargement, depuis n’importe quel fil : un seul rendu à la fois.
        if (host is not { } current) return;
        lock (meter)
        {
            if (refreshQueued) return;
            refreshQueued = true;
        }
        current.Dispatcher.InvokeAsync(async () =>
        {
            // Au plus quatre rendus par seconde pendant un téléchargement.
            var wait = lastRender + MinimumRenderInterval - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            lock (meter) refreshQueued = false;
            if (this.host is null) return;
            try { Render(); }
            catch (Exception error) { AppLog.Write($"onboarding: voice step render failed ({error.GetType().Name})"); }
        }, DispatcherPriority.Background);
    }

    private void Render()
    {
        if (host is null || models is null || modelArea is null || practiceArea is null) return;
        lastRender = DateTime.UtcNow;
        var recommended = models.RecommendedDictation();
        var lighter = models.LighterDictation();
        var current = models.CurrentDictation();
        var plan = VoiceStepPlanner.Decide(recommended, lighter, current, hardwareRead ? advice : null);
        LastPlan = plan;
        TrackDownload(plan);

        modelArea.Children.Clear();
        modelArea.Children.Add(ModelCard(plan, recommended, current));

        if (plan.CanPractice && !wasPracticeReady)
        {
            wasPracticeReady = true;
            BuildPractice(current);
            // Un modèle qui vient de finir de s’installer : on le dit clairement, avec une petite célébration.
            if (downloadingId is not null && models.CurrentDictation().CanPractice)
            {
                host.Celebrate(VoiceStepTexts.ModelReady(models.CurrentDictation().Name));
                downloadingId = null;
            }
        }
        else if (!plan.CanPractice && wasPracticeReady)
        {
            wasPracticeReady = false;
            StopPractice();
            practiceArea.Children.Clear();
        }
    }

    private void TrackDownload(VoiceStepPlan plan)
    {
        if (plan.Stage == VoiceStepStage.Downloading && plan.Model is { DownloadBytes: { } total } model)
        {
            if (downloadingId != model.Id) meter.Reset();
            downloadingId = model.Id;
            meter.Sample(clock(), (long)(model.Progress * total));
        }
        else if (plan.Stage is not VoiceStepStage.Installing && downloadingId is not null && plan.Stage != VoiceStepStage.Ready)
        {
            meter.Reset();
        }
    }

    private Border ModelCard(VoiceStepPlan plan, OnboardingVoiceModel? recommended, CurrentDictation current)
    {
        var card = new Border { Margin = new Thickness(0, 0, 0, 12) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Card");
        var panel = new StackPanel();

        // L’en-tête : le modèle présenté (celui du plan, sinon le recommandé), avec le badge « Recommandé ».
        var shown = plan.Model ?? recommended;
        var header = new DockPanel { LastChildFill = true };
        var icon = new TextBlock { FontSize = 22, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.TextProperty, "Pley.Glyph.Microphone");
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(icon);
        var titles = new StackPanel();
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
        nameRow.Children.Add(Styled(new TextBlock { Text = shown?.Name ?? current.Name, VerticalAlignment = VerticalAlignment.Center }, "Pley.Heading.Title"));
        if (shown is not null && shown.Id == recommended?.Id) nameRow.Children.Add(Badge("Recommandé"));
        titles.Children.Add(nameRow);
        if (shown is not null)
        {
            var facts = new List<string> { shown.IsStreaming ? "Dictée en temps réel" : "Dictée au relâchement", shown.SizeLabel, "fonctionne sans Internet" };
            titles.Children.Add(Styled(new TextBlock { Text = string.Join(" · ", facts), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }, "Pley.Body.Secondary"));
        }
        header.Children.Add(titles);
        panel.Children.Add(header);

        // L’état : ce que le plan dit, en clair.
        var kind = plan.Stage switch
        {
            VoiceStepStage.Ready => PleyMessageKind.Success,
            VoiceStepStage.Failed => PleyMessageKind.Error,
            VoiceStepStage.TooWeak => PleyMessageKind.Warning,
            VoiceStepStage.Offer when !plan.CanDownload => PleyMessageKind.Warning,
            _ => PleyMessageKind.Info,
        };
        var message = PleyTheme.Message(kind, plan.Headline, plan.Detail);
        message.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(message);

        // Le matériel détecté, puis la place nécessaire.
        if (plan.Stage is (VoiceStepStage.Offer or VoiceStepStage.TooWeak or VoiceStepStage.Failed) && plan.Model is { } offered)
        {
            var lines = new List<string>();
            if (!hardwareRead) lines.Add("Vérification du matériel…");
            else if (hardware is not null) lines.Add("Votre PC : " + string.Join(" · ", HardwareAdvice.Detected(hardware)));
            lines.Add(VoiceStepTexts.SpaceNeeded(offered, models?.PartialBytes(offered.Id) ?? 0));
            foreach (var line in lines)
                panel.Children.Add(Styled(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }, "Pley.Caption"));
        }

        // La progression.
        if (plan.Stage is (VoiceStepStage.Downloading or VoiceStepStage.Installing) && plan.Model is { } downloading)
        {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = downloading.Progress, Height = 6, Margin = new Thickness(0, 12, 0, 4),
                IsIndeterminate = plan.Stage == VoiceStepStage.Installing };
            bar.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ProgressBar");
            AutomationProperties.SetName(bar, $"Progression du téléchargement de {downloading.Name}");
            panel.Children.Add(bar);
            var line = plan.Stage == VoiceStepStage.Installing
                ? "Vérification de l’empreinte SHA-256, puis installation…"
                : $"{(int)(downloading.Progress * 100)} % · {meter.Describe(downloading.DownloadBytes ?? 0)}";
            panel.Children.Add(Styled(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap }, "Pley.Caption"));
        }

        var actions = Actions(plan, recommended);
        if (actions.Children.Count > 0) panel.Children.Add(actions);
        card.Child = panel;
        return card;
    }

    private WrapPanel Actions(VoiceStepPlan plan, OnboardingVoiceModel? recommended)
    {
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var source = models!;
        void Add(string style, string text, Action click, bool enabled = true, string? spoken = null)
        {
            var button = PleyTheme.MakeButton(style, text, spoken ?? text);
            button.Margin = new Thickness(0, 0, 8, 6);
            button.IsEnabled = enabled;
            button.Click += (_, _) => click();
            actions.Children.Add(button);
        }
        void Download(OnboardingVoiceModel model)
        {
            // Un modèle déjà installé ne se retélécharge pas : le choisir suffit.
            if (model.IsInstalled)
            {
                source.Select(model.Id);
                return;
            }
            AppLog.Write($"onboarding: voice download {model.Id}");
            meter.Reset();
            downloadingId = model.Id;
            source.Download(model.Id);
        }
        string DownloadLabel(OnboardingVoiceModel model) =>
            source.PartialBytes(model.Id) > 0 ? $"Reprendre le téléchargement" : $"Télécharger ({DownloadMeter.Size(model.DownloadBytes ?? 0)})";

        switch (plan.Stage)
        {
            case VoiceStepStage.Offer when plan.Model is { } model:
                Add("Pley.Button.Primary", DownloadLabel(model), () => Download(model), plan.CanDownload, $"{DownloadLabel(model)} {model.Name}");
                if (plan.Alternative is { } option)
                    Add("Pley.Button.Ghost", $"Plutôt {option.Name} ({option.SizeLabel})", () => Download(option));
                break;
            case VoiceStepStage.TooWeak when plan.Model is { } model && plan.Alternative is { } lighter:
                Add("Pley.Button.Primary", $"Télécharger {lighter.Name} ({lighter.SizeLabel})", () => Download(lighter), plan.CanDownload);
                Add("Pley.Button.Ghost", $"Essayer {model.Name} quand même", () => Download(model), plan.CanDownload);
                break;
            case VoiceStepStage.TooWeak when plan.Model is { } model:
                Add("Pley.Button.Ghost", $"Essayer {model.Name} quand même", () => Download(model), plan.CanDownload);
                break;
            case VoiceStepStage.Downloading when plan.Model is { } model:
                // Le fichier de Voxtral reprend là où il s’est arrêté : « Pause ». Les autres modèles recommencent : « Annuler ».
                var resumable = model.Id == recommended?.Id;
                Add("Pley.Button.Ghost", resumable ? "Mettre en pause" : "Annuler", () => source.Cancel(model.Id), spoken: $"{(resumable ? "Mettre en pause" : "Annuler")} le téléchargement de {model.Name}");
                break;
            case VoiceStepStage.Failed when plan.Model is { } model:
                Add("Pley.Button.Primary", "Réessayer", () => Download(model), plan.CanDownload, $"Réessayer le téléchargement de {model.Name}");
                break;
            case VoiceStepStage.Ready when plan.Model is { IsInstalled: true } model:
                Add(plan.CanPractice ? "Pley.Button.Secondary" : "Pley.Button.Primary", $"Utiliser {model.Name} pour la dictée", () => source.Select(model.Id));
                if (plan.SuggestRecommended && recommended is { } other && other.Id != model.Id)
                    Add("Pley.Button.Ghost", $"Ajouter {other.Name} ({other.SizeLabel})", () => Download(other));
                break;
            case VoiceStepStage.Ready when plan.SuggestRecommended && recommended is { } suggested:
                Add("Pley.Button.Ghost", $"Ajouter {suggested.Name} ({suggested.SizeLabel})", () => Download(suggested));
                break;
        }
        if (plan.Stage is (VoiceStepStage.Offer or VoiceStepStage.TooWeak or VoiceStepStage.Failed) && host is { } current)
            Add("Pley.Button.Ghost", "Tous les modèles…", () => current.Services.OpenSettings(DictationSettingsPage.Recognition));
        return actions;
    }

    // MARK: Essai

    private void BuildPractice(CurrentDictation current)
    {
        if (host is not { } owner || practiceArea is null) return;
        practiceArea.Children.Clear();
        practice.Reset();
        var key = owner.Services.DictationKey;

        var card = new Border { Margin = new Thickness(0, 0, 0, 8) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Card");
        var panel = new StackPanel();
        panel.Children.Add(Styled(new TextBlock { Text = "Essayez maintenant" }, "Pley.Heading.Title"));

        var steps = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        var number = 1;
        foreach (var instruction in VoiceStepTexts.Instructions(key))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var badge = Styled(new TextBlock { Text = $"{number++}.", Width = 22, FontWeight = FontWeights.SemiBold }, "Pley.Body");
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(Styled(new TextBlock { Text = instruction, TextWrapping = TextWrapping.Wrap }, "Pley.Body"));
            steps.Children.Add(row);
        }
        panel.Children.Add(steps);

        // Le microphone et son niveau.
        var microphone = Styled(new TextBlock { Text = "Microphone : " + owner.Services.MicrophoneName(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, "Pley.Caption");
        var change = PleyTheme.MakeButton("Pley.Button.Ghost", "Changer de microphone…");
        var micRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(change, Dock.Right);
        micRow.Children.Add(change);
        micRow.Children.Add(microphone);
        panel.Children.Add(micRow);
        level = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, Margin = new Thickness(0, 4, 0, 8) };
        level.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ProgressBar");
        AutomationProperties.SetName(level, "Niveau du microphone");
        panel.Children.Add(level);

        field = new DictationPracticeField();
        field.Dictated += OnDictated;
        field.TextChanged += (_, _) => UpdateProgress();
        panel.Children.Add(field);

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        validate = PleyTheme.MakeButton("Pley.Button.Primary", "Valider l’essai");
        validate.Visibility = Visibility.Collapsed;
        if (owner.WasAchieved) MarkValidated(validate);
        validate.Click += (_, _) => Validate();
        var clear = PleyTheme.MakeButton("Pley.Button.Ghost", "Effacer");
        clear.Click += (_, _) =>
        {
            field.Clear();
            practice.Reset();
            UpdateProgress();
            field.Focus();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(validate);
        buttons.Children.Add(clear);
        clear.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        var counters = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        goal = Styled(new TextBlock { TextWrapping = TextWrapping.Wrap }, "Pley.Caption");
        counters.Children.Add(goal);
        progressiveBadge = Badge(VoiceStepTexts.Progressive);
        progressiveBadge.Visibility = Visibility.Collapsed;
        progressiveBadge.HorizontalAlignment = HorizontalAlignment.Left;
        progressiveBadge.Margin = new Thickness(0, 4, 0, 0);
        counters.Children.Add(progressiveBadge);
        footer.Children.Add(counters);
        panel.Children.Add(footer);

        status = new ContentControl { Focusable = false, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(status);
        card.Child = panel;
        practiceArea.Children.Add(card);
        UpdateProgress();

        change.Click += (_, _) => owner.Services.ChangeMicrophone(() => owner.Dispatcher.InvokeAsync(() =>
        {
            if (!owner.IsCurrent || status is null) return;
            microphone.Text = "Microphone : " + owner.Services.MicrophoneName();
            status.Content = PleyTheme.Message(PleyMessageKind.Info, $"J’écoute maintenant avec {owner.Services.MicrophoneName()}. Réessayez.");
        }));

        // La dictée écrit dans le champ seulement quand il a le focus au début de la prise.
        targetRegistration = InAppDictationTargets.Register(field);
        test = owner.Services.DictationTest;
        test.Listening += OnListening;
        test.Level += OnLevel;
        test.Finished += OnFinished;
        test.Begin();
        AppLog.Write($"onboarding: voice practice ready ({(current.IsStreaming ? "streaming" : "on release")})");
        field.Dispatcher.InvokeAsync(() => field?.Focus(), DispatcherPriority.Input);
    }

    private void StopPractice()
    {
        targetRegistration?.Dispose();
        targetRegistration = null;
        if (test is not null)
        {
            test.End();
            test.Listening -= OnListening;
            test.Level -= OnLevel;
            test.Finished -= OnFinished;
            test = null;
        }
        if (field is not null) field.Dictated -= OnDictated;
        field = null;
        level = null;
        status = null;
        goal = null;
        progressiveBadge = null;
        validate = null;
    }

    private void OnListening() => host?.Dispatcher.InvokeAsync(() =>
    {
        if (host is not { IsCurrent: true } owner || status is null) return;
        // La narration se tait : le microphone ne doit pas l’entendre.
        owner.Services.Narrator.Stop();
        takeInserted = false;
        var streaming = models?.CurrentDictation().IsStreaming == true;
        status.Content = PleyTheme.Message(PleyMessageKind.Info, streaming ? VoiceStepTexts.Listening : VoiceStepTexts.ListeningFinalOnly);
    });

    private void OnLevel(double value) => host?.Dispatcher.InvokeAsync(() =>
    {
        if (level is not null) level.Value = Math.Clamp(value * 4, 0, 1);
    });

    private void OnDictated(DictatedSegment segment)
    {
        if (field is null) return;
        takeInserted = true;
        practice.Inserted(segment.TakeId, segment.Text, segment.IsFinal);
        UpdateProgress();
    }

    private void OnFinished(string text, double loudest) => host?.Dispatcher.InvokeAsync(() =>
    {
        if (host is not { IsCurrent: true } owner || status is null || field is null) return;
        if (level is not null) level.Value = 0;
        var progress = practice.Evaluate(field.Text);
        if (takeInserted)
        {
            AppLog.Write($"onboarding: voice practice take, {progress.DictatedWords} dictated words, progressive {progress.SawProgressiveInsertion}");
            UpdateProgress();
            return;
        }
        // Rien n’est arrivé dans le champ : micro muet, ou le focus était ailleurs au début de la prise.
        var heard = DictationCheck.Evaluate(text, loudest);
        AppLog.Write($"onboarding: voice practice take with nothing in the field ({heard})");
        status.Content = PleyTheme.Message(PleyMessageKind.Warning, VoiceStepTexts.NothingArrived(heard, owner.Services.MicrophoneName()));
    });

    private void UpdateProgress()
    {
        if (field is null || goal is null || status is null || validate is null || progressiveBadge is null || host is not { } owner) return;
        var progress = practice.Evaluate(field.Text);
        goal.Text = VoiceStepTexts.Goal(progress.DictatedWords);
        progressiveBadge.Visibility = progress.SawProgressiveInsertion && progress.DictatedWords > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (progress.Message.Length > 0)
            status.Content = PleyTheme.Message(progress.IsSuccess ? PleyMessageKind.Success : PleyMessageKind.Info, progress.Message);
        else if (progress.Takes == 0) status.Content = null;
        validate.Visibility = progress.IsSuccess || validate.Tag is true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Validate()
    {
        if (host is not { } owner || field is null || validate is null) return;
        var progress = practice.Evaluate(field.Text);
        if (!progress.IsSuccess) return;
        AppLog.Write($"onboarding: voice practice validated ({progress.DictatedWords} words, progressive {progress.SawProgressiveInsertion})");
        owner.Succeeded(VoiceStepTexts.Celebration);
        MarkValidated(validate);
    }

    private static void MarkValidated(Button button)
    {
        button.Tag = true;
        button.Content = "✓ " + VoiceStepTexts.Validated;
        button.IsEnabled = false;
        button.Visibility = Visibility.Visible;
    }

    // MARK: Petits composants

    private static Border Badge(string text)
    {
        var badge = new Border { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Badge");
        badge.Child = Styled(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, "Pley.Caption");
        return badge;
    }

    private static T Styled<T>(T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, key);
        return element;
    }
}
