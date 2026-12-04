// La fenêtre d’accueil de PleyCompanion (Mission 6) : un sommaire des étapes à gauche, l’étape à droite, et en bas
// « Retour », « Passer cette étape » et « Continuer ». La fenêtre se ferme sur « Plus tard » (l’accueil reprendra),
// « Ignorer la visite » ou à la fin. Tout est en français ; la voix (Estelle, sinon une voix française de Windows)
// lit une phrase courte par étape, jamais en anglais, et peut être coupée. Les composants sont ceux de PleyTheme.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding;

internal sealed class OnboardingWindow : Window
{
    private readonly OnboardingSession session;
    private readonly IOnboardingServices services;
    private readonly string? note;
    private readonly StackPanel stepList = new();
    private readonly TextBlock progress = new();
    private readonly TextBlock title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock lead = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel body = new();
    private readonly ScrollViewer scroller;
    private readonly Button back;
    private readonly Button skip;
    private readonly Button next;
    private readonly Button later;
    private readonly Button dismiss;
    private readonly ToggleButton voiceSwitch;
    private readonly TextBlock voiceLabel = new();
    private OnboardingStep? renderedStep;
    private Action? leaveStep;
    private HardwareProfile? hardware;
    private bool ended;
    private bool closing;

    public OnboardingWindow(OnboardingSession session, IOnboardingServices services, string? note, bool reduceMotion)
    {
        this.session = session;
        this.services = services;
        this.note = note;

        Title = OnboardingTexts.WindowTitle;
        Width = 900;
        Height = 640;
        MinWidth = 720;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        PleyTheme.Install(this, reduceMotion);
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font.Ui");
        FontSize = 14;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        // Le sommaire.
        var sidebar = new Border { Padding = new Thickness(18, 22, 14, 18), BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebar.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        sidebar.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        var side = new DockPanel();
        var brand = Styled(new TextBlock { Text = "PleyCompanion", Margin = new Thickness(4, 0, 0, 4) }, "Pley.Heading.Title");
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        var tagline = Styled(new TextBlock { Text = "Visite guidée", Margin = new Thickness(4, 0, 0, 18) }, "Pley.Body.Secondary");
        DockPanel.SetDock(tagline, Dock.Top);
        side.Children.Add(tagline);
        voiceSwitch = new ToggleButton { Content = OnboardingTexts.VoiceOnLabel, IsChecked = session.Voice, Margin = new Thickness(4, 12, 0, 2) };
        voiceSwitch.SetResourceReference(StyleProperty, "Pley.Switch");
        AutomationProperties.SetName(voiceSwitch, OnboardingTexts.VoiceOnLabel);
        voiceSwitch.Checked += (_, _) => SetVoice(true);
        voiceSwitch.Unchecked += (_, _) => SetVoice(false);
        Styled(voiceLabel, "Pley.Caption");
        voiceLabel.Margin = new Thickness(52, 0, 0, 0);
        var voicePanel = new StackPanel();
        voicePanel.Children.Add(voiceSwitch);
        voicePanel.Children.Add(voiceLabel);
        DockPanel.SetDock(voicePanel, Dock.Bottom);
        side.Children.Add(voicePanel);
        side.Children.Add(new ScrollViewer { Content = stepList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        AutomationProperties.SetName(stepList, "Étapes de la visite");
        sidebar.Child = side;
        root.Children.Add(sidebar);

        // L’étape.
        var main = new DockPanel { Margin = new Thickness(32, 24, 32, 20) };
        Grid.SetColumn(main, 1);
        Styled(progress, "Pley.Heading.Section");
        DockPanel.SetDock(progress, Dock.Top);
        main.Children.Add(progress);
        Styled(title, "Pley.Heading.Display");
        title.Margin = new Thickness(0, 6, 0, 8);
        DockPanel.SetDock(title, Dock.Top);
        main.Children.Add(title);
        Styled(lead, "Pley.Body.Secondary");
        lead.Margin = new Thickness(0, 0, 0, 14);
        DockPanel.SetDock(lead, Dock.Top);
        main.Children.Add(lead);

        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal };
        later = MakeButton("Pley.Button.Ghost", OnboardingTexts.LaterLabel, () => End(session.Later));
        later.ToolTip = "Fermer la visite et la reprendre au prochain démarrage.";
        dismiss = MakeButton("Pley.Button.Ghost", OnboardingTexts.DismissLabel, () => End(session.Dismiss));
        dismiss.ToolTip = "Ne plus proposer la visite. Vous pourrez la relancer dans Paramètres › Général.";
        leftButtons.Children.Add(later);
        leftButtons.Children.Add(dismiss);
        footer.Children.Add(leftButtons);
        var rightButtons = new StackPanel { Orientation = Orientation.Horizontal };
        back = MakeButton("Pley.Button.Secondary", OnboardingTexts.BackLabel, session.Back);
        skip = MakeButton("Pley.Button.Secondary", OnboardingTexts.SkipStepLabel, session.Skip);
        next = MakeButton("Pley.Button.Primary", OnboardingTexts.ContinueLabel, session.Next);
        rightButtons.Children.Add(back);
        rightButtons.Children.Add(skip);
        rightButtons.Children.Add(next);
        Grid.SetColumn(rightButtons, 2);
        footer.Children.Add(rightButtons);
        DockPanel.SetDock(footer, Dock.Bottom);
        main.Children.Add(footer);

        scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        main.Children.Add(scroller);
        root.Children.Add(main);
        Content = root;

        session.Changed += OnSessionChanged;
        Activated += (_, _) =>
        {
            // De retour d’une autre fenêtre (paramètres, Pley Memory…) : l’état affiché suit.
            if (session.Current is OnboardingStep.Provider or OnboardingStep.Memory or OnboardingStep.Obsidian or OnboardingStep.Sync or OnboardingStep.Privacy)
                Render(force: true);
        };
        PreviewKeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Escape)
            {
                eventArgs.Handled = true;
                End(session.Later);
            }
        };
        Closing += (_, _) =>
        {
            // La croix vaut « Plus tard » : l’accueil reprendra là.
            closing = true;
            if (!session.IsOver) session.Later();
        };
        Closed += (_, _) =>
        {
            session.Changed -= OnSessionChanged;
            leaveStep?.Invoke();
            leaveStep = null;
            services.Narrator.Stop();
            NoteEnd();
        };
        Render(force: true);
    }

    /// <summary>L’étape affichée, pour la sonde.</summary>
    internal OnboardingStep CurrentStep => session.Current;

    private void OnSessionChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(OnSessionChanged);
            return;
        }
        if (session.IsOver)
        {
            NoteEnd();
            if (!closing) Close();
            return;
        }
        Render(force: false);
    }

    /// <summary>« Plus tard » ou « Ignorer la visite » : la session s’arrête, et OnSessionChanged ferme la fenêtre.</summary>
    private static void End(Action ending) => ending();

    private void NoteEnd()
    {
        if (ended || !session.IsOver) return;
        ended = true;
        services.Ended(session.Status);
    }

    private void SetVoice(bool on)
    {
        session.Voice = on;
        if (!on) services.Narrator.Stop();
        ShowVoiceLabel();
        if (on) Narrate();
    }

    private void ShowVoiceLabel()
    {
        var kind = services.Narrator.CurrentVoice(true);
        voiceLabel.Text = !session.Voice ? "Texte seul"
            : kind == OnboardingVoiceKind.TextOnly ? "Aucune voix française sur ce PC : texte seul"
            : OnboardingNarrator.Describe(kind);
    }

    // MARK: - Affichage

    /// <summary>Redessine le sommaire et les boutons ; le contenu de l’étape seulement quand l’étape change (ou forcé).</summary>
    internal void Render(bool force)
    {
        var step = session.Current;
        RenderSidebar();
        progress.Text = session.Progress.ToUpperInvariant();
        back.Visibility = session.IsFirst ? Visibility.Collapsed : Visibility.Visible;
        skip.Visibility = session.IsFirst || session.IsLast ? Visibility.Collapsed : Visibility.Visible;
        next.Content = session.IsLast ? OnboardingTexts.FinishLabel : OnboardingTexts.ContinueLabel;
        ShowVoiceLabel();
        if (!force && renderedStep == step) return;

        var page = OnboardingTexts.For(step, services.DictationKey);
        leaveStep?.Invoke();
        leaveStep = null;
        title.Text = page.Title;
        lead.Text = page.Lead;
        body.Children.Clear();
        if (step == OnboardingStep.Welcome && note is not null) body.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Info, note)));
        BuildStep(step);
        if (page.Points.Count > 0)
        {
            var list = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            foreach (var point in page.Points)
                list.Children.Add(Styled(new TextBlock { Text = "•  " + point, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) }, "Pley.Body"));
            body.Children.Add(list);
        }
        if (page.Shortcuts.Count > 0) body.Children.Add(Shortcuts(page.Shortcuts));
        scroller.ScrollToTop();
        var stepChanged = renderedStep != step;
        renderedStep = step;
        if (stepChanged) Narrate();
    }

    private void Narrate()
    {
        if (!session.Voice) return;
        var spoken = OnboardingTexts.For(session.Current, services.DictationKey).Spoken;
        _ = services.Narrator.SayAsync(spoken, session.Voice);
    }

    private void RenderSidebar()
    {
        stepList.Children.Clear();
        foreach (var step in session.Steps)
        {
            var isCurrent = step == session.Current;
            var mark = session.WasDone(step) ? "✓" : session.WasSkipped(step) ? "–" : isCurrent ? "›" : "";
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var markText = Styled(new TextBlock { Text = mark }, "Pley.Body.Secondary");
            if (session.WasDone(step)) markText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Success");
            row.Children.Add(markText);
            var name = Styled(new TextBlock { Text = SidebarName(step), TextTrimming = TextTrimming.CharacterEllipsis }, isCurrent ? "Pley.Body" : "Pley.Body.Secondary");
            if (isCurrent) name.FontWeight = FontWeights.SemiBold;
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1, 0, 1) };
            button.SetResourceReference(StyleProperty, "Pley.Button.Ghost");
            AutomationProperties.SetName(button, $"{SidebarName(step)}{(isCurrent ? ", étape en cours" : session.WasDone(step) ? ", faite" : session.WasSkipped(step) ? ", passée" : "")}");
            var target = step;
            button.Click += (_, _) => session.GoTo(target);
            stepList.Children.Add(button);
        }
    }

    internal static string SidebarName(OnboardingStep step) => step switch
    {
        OnboardingStep.Welcome => "Bienvenue",
        OnboardingStep.Provider => "Fournisseur IA",
        OnboardingStep.Hardware => "Votre PC",
        OnboardingStep.VoiceModels => "Modèles vocaux",
        OnboardingStep.Microphone => "Microphone et dictée",
        OnboardingStep.Assistant => "Assistant vocal",
        OnboardingStep.Cursor => "Curseur et annotations",
        OnboardingStep.Launcher => "Launcher et raccourcis",
        OnboardingStep.RaycastImport => "Import depuis Raycast",
        OnboardingStep.Memory => "Pley Memory",
        OnboardingStep.Obsidian => "Obsidian",
        OnboardingStep.Sync => "Pley Sync",
        _ => "Confidentialité",
    };

    private void BuildStep(OnboardingStep step)
    {
        switch (step)
        {
            case OnboardingStep.Welcome: BuildWelcome(); break;
            case OnboardingStep.Provider: BuildProvider(); break;
            case OnboardingStep.Hardware: BuildHardware(); break;
            case OnboardingStep.VoiceModels: BuildVoiceModels(); break;
            case OnboardingStep.Microphone: BuildMicrophone(); break;
            case OnboardingStep.Cursor:
                body.Children.Add(Actions(MakeButton("Pley.Button.Secondary", "Me montrer le curseur", services.ShowPointer)));
                break;
            case OnboardingStep.Launcher:
                body.Children.Add(Actions(
                    MakeButton("Pley.Button.Secondary", "Ouvrir le launcher", services.OpenLauncher),
                    MakeButton("Pley.Button.Secondary", "Liens rapides…", services.OpenQuicklinks),
                    MakeButton("Pley.Button.Secondary", "Extraits…", services.OpenSnippets)));
                break;
            case OnboardingStep.RaycastImport:
                body.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Info, "Dans chaque fenêtre, cliquez sur « Importer » et choisissez le fichier exporté par Raycast.")));
                body.Children.Add(Actions(
                    MakeButton("Pley.Button.Secondary", "Importer des extraits…", services.OpenSnippets),
                    MakeButton("Pley.Button.Secondary", "Importer des liens rapides…", services.OpenQuicklinks)));
                break;
            case OnboardingStep.Memory: BuildMemory(); break;
            case OnboardingStep.Obsidian: BuildObsidian(); break;
            case OnboardingStep.Sync:
                body.Children.Add(Spaced(services.SyncConfigured
                    ? PleyTheme.Message(PleyMessageKind.Success, "Pley Sync est déjà configuré sur ce PC.")
                    : PleyTheme.Message(PleyMessageKind.Info, "Pley Sync n’est pas configuré.", "Il vous faut un dossier déjà synchronisé entre vos PC et une phrase secrète.")));
                body.Children.Add(Actions(MakeButton("Pley.Button.Secondary", services.SyncConfigured ? "Ouvrir Pley Sync" : "Configurer Pley Sync…", services.ShowSync)));
                break;
            case OnboardingStep.Privacy: BuildPrivacy(); break;
        }
    }

    // MARK: - Étapes

    private void BuildWelcome()
    {
        body.Children.Add(Styled(new TextBlock { Text = "CE QUE VOUS VOULEZ DÉCOUVRIR", Margin = new Thickness(0, 4, 0, 8) }, "Pley.Heading.Section"));
        foreach (var optional in new[] { false, true })
        {
            if (optional) body.Children.Add(Styled(new TextBlock { Text = "FACULTATIF", Margin = new Thickness(0, 12, 0, 8) }, "Pley.Heading.Section"));
            foreach (var module in OnboardingSteps.Modules.Where(module => module.IsOptional == optional))
            {
                var box = new CheckBox { IsChecked = session.Modules.Contains(module.Module), Margin = new Thickness(0, 4, 0, 4) };
                box.SetResourceReference(StyleProperty, "Pley.CheckBox");
                var text = new StackPanel();
                text.Children.Add(Styled(new TextBlock { Text = module.Title }, "Pley.Body"));
                text.Children.Add(Styled(new TextBlock { Text = module.Summary, TextWrapping = TextWrapping.Wrap }, "Pley.Caption"));
                box.Content = text;
                AutomationProperties.SetName(box, $"{module.Title} : {module.Summary}");
                var chosen = module.Module;
                box.Checked += (_, _) => session.ChooseModules(session.Modules.Append(chosen));
                box.Unchecked += (_, _) => session.ChooseModules(session.Modules.Where(existing => existing != chosen));
                body.Children.Add(box);
            }
        }
    }

    private void BuildProvider()
    {
        var current = services.Providers.Current();
        var status = Styled(new TextBlock { TextWrapping = TextWrapping.Wrap }, "Pley.Body.Secondary");
        var card = Card();
        var content = new StackPanel();
        content.Children.Add(Styled(new TextBlock { Text = current.IsConfigured ? current.Name : "Aucun fournisseur choisi" }, "Pley.Heading.Title"));
        content.Children.Add(Styled(new TextBlock { Text = current.IsConfigured ? current.KindLabel : "L’assistant ne peut pas répondre tant qu’aucun fournisseur n’est choisi. Installez l’assistant gratuit, qui fonctionne sur ce PC sans compte ni clé, ou choisissez un fournisseur en ligne. La dictée locale fonctionne sans.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }, "Pley.Body.Secondary"));
        // L’état du dernier test valable (même clé, même modèle) : « Non testé » tant qu’aucun test n’a réussi.
        if (current.IsConfigured && current.Status.Length > 0)
            content.Children.Add(Styled(new TextBlock { Text = current.Status, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }, "Pley.Caption"));
        card.Child = content;
        body.Children.Add(card);
        var test = MakeButton("Pley.Button.Secondary", "Tester la connexion", () => { });
        test.IsEnabled = current.IsConfigured && services.Providers.CanTest;
        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            status.Text = "Test en cours…";
            try
            {
                var check = await services.Providers.TestAsync(CancellationToken.None);
                status.Text = check.Result switch
                {
                    OnboardingProviderCheckResult.Working => "✓ " + check.Message,
                    _ => check.Message,
                };
            }
            catch (Exception error)
            {
                AppLog.Write($"onboarding: provider test failed ({error.GetType().Name})");
                status.Text = "Le test n’a pas pu se faire. Vérifiez le fournisseur dans les paramètres.";
            }
            finally { test.IsEnabled = services.Providers.CanTest; }
        };
        // Pley Local : sans fournisseur, l’assistant gratuit sur ce PC (moteur, modèle et voix locales, après accord) se
        // pose depuis sa carte dans Fournisseurs IA, qui conseille la configuration selon le matériel.
        body.Children.Add(current.IsConfigured
            ? Actions(MakeButton("Pley.Button.Primary", "Changer de fournisseur…", services.Providers.OpenProviderSettings), test)
            : Actions(
                MakeButton("Pley.Button.Primary", "Installer mon assistant gratuit", services.Providers.OpenProviderSettings),
                MakeButton("Pley.Button.Secondary", "Choisir un fournisseur…", services.Providers.OpenProviderSettings),
                test));
        status.Margin = new Thickness(0, 0, 0, 8);
        body.Children.Add(status);
    }

    private void BuildHardware()
    {
        var detected = new StackPanel();
        detected.Children.Add(Styled(new TextBlock { Text = "Détection en cours…" }, "Pley.Body.Secondary"));
        body.Children.Add(detected);
        _ = FillHardwareAsync(detected);
    }

    private async Task FillHardwareAsync(StackPanel target)
    {
        var step = session.Current;
        try
        {
            hardware ??= await services.DetectHardwareAsync();
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: hardware detection failed ({error.GetType().Name})");
            hardware = new HardwareProfile(null, null, null, null, null, Environment.ProcessorCount, System.Runtime.Intrinsics.X86.Avx2.IsSupported);
        }
        if (session.Current != step) return;
        target.Children.Clear();
        var card = Card();
        var lines = new StackPanel();
        foreach (var line in HardwareAdvice.Detected(hardware)) lines.Children.Add(Styled(new TextBlock { Text = line, Margin = new Thickness(0, 2, 0, 2) }, "Pley.Body"));
        card.Child = lines;
        target.Children.Add(card);
        var models = HardwareAdvice.Proposed(hardware, services.VoiceModels.Recommended());
        foreach (var advice in HardwareAdvice.Advise(hardware, services.VoiceModels.Recommended()))
        {
            var kind = advice.Level switch { AdviceLevel.Blocking => PleyMessageKind.Error, AdviceLevel.Warning => PleyMessageKind.Warning, _ => PleyMessageKind.Success };
            target.Children.Add(Spaced(PleyTheme.Message(kind, advice.Text)));
        }
        target.Children.Add(Styled(new TextBlock { Text = "Recommandés pour vous : " + string.Join(" et ", models.Select(model => model.Name)) + ".", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) }, "Pley.Body"));
    }

    private void BuildVoiceModels()
    {
        var list = new StackPanel();
        body.Children.Add(list);
        void Refill()
        {
            list.Children.Clear();
            var recommended = services.VoiceModels.Recommended();
            var proposed = hardware is null ? recommended : HardwareAdvice.Proposed(hardware, recommended);
            // Un modèle téléchargé ici devient celui utilisé à la fin du téléchargement (IOnboardingVoiceModels.Download),
            // même si la personne a quitté l’étape ou fermé la visite entre-temps.
            foreach (var model in proposed) list.Children.Add(ModelCard(model));
            var missing = proposed.Where(model => !model.IsInstalled && model.Phase is OnboardingModelPhase.NotInstalled or OnboardingModelPhase.Failed).ToArray();
            if (missing.Length > 1)
            {
                list.Children.Add(Actions(MakeButton("Pley.Button.Primary", "Tout télécharger", () =>
                {
                    foreach (var model in missing) services.VoiceModels.Download(model.Id);
                })));
            }
            var folder = Styled(new TextBlock { Text = "Dossier des modèles : " + services.VoiceModels.ModelsFolder, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) }, "Pley.Caption");
            list.Children.Add(folder);
            list.Children.Add(Actions(MakeButton("Pley.Button.Ghost", "Ouvrir le dossier", services.OpenModelsFolder),
                MakeButton("Pley.Button.Ghost", "Tous les modèles…", () => services.OpenSettings(DictationSettingsPage.Recognition))));
        }
        void OnChanged() => Dispatcher.InvokeAsync(() => { if (session.Current == OnboardingStep.VoiceModels) Refill(); });
        services.VoiceModels.Changed += OnChanged;
        leaveStep = () => services.VoiceModels.Changed -= OnChanged;
        Refill();
    }

    private Border ModelCard(OnboardingVoiceModel model)
    {
        var card = Card();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(Styled(new TextBlock { Text = model.Name }, "Pley.Heading.Title"));
        text.Children.Add(Styled(new TextBlock { Text = $"{model.Detail} · {model.SizeLabel}{(model.NeedsAvx2 ? " · processeur AVX2" : " · processeur, sans carte graphique")}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }, "Pley.Body.Secondary"));
        var state = model.Phase switch
        {
            OnboardingModelPhase.Installed => model.IsSelected ? "✓ Installé et utilisé" : "✓ Installé",
            OnboardingModelPhase.Downloading => $"Téléchargement… {(int)(model.Progress * 100)} %",
            OnboardingModelPhase.Unpacking => "Installation…",
            OnboardingModelPhase.Failed => "Le téléchargement a échoué. Vérifiez votre connexion, puis réessayez.",
            _ => "Pas encore installé",
        };
        var stateText = Styled(new TextBlock { Text = state, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }, "Pley.Caption");
        if (model.Phase == OnboardingModelPhase.Installed) stateText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Success");
        if (model.Phase == OnboardingModelPhase.Failed) stateText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Danger");
        text.Children.Add(stateText);
        if (model.Phase is OnboardingModelPhase.Downloading or OnboardingModelPhase.Unpacking)
        {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = model.Progress, Height = 6, Margin = new Thickness(0, 6, 0, 0), IsIndeterminate = model.Phase == OnboardingModelPhase.Unpacking };
            bar.SetResourceReference(StyleProperty, "Pley.ProgressBar");
            AutomationProperties.SetName(bar, $"Progression de {model.Name}");
            text.Children.Add(bar);
        }
        grid.Children.Add(text);
        Button? action = model.Phase switch
        {
            OnboardingModelPhase.NotInstalled or OnboardingModelPhase.Failed => MakeButton("Pley.Button.Secondary", "Télécharger", () => services.VoiceModels.Download(model.Id)),
            OnboardingModelPhase.Downloading => MakeButton("Pley.Button.Ghost", "Annuler", () => services.VoiceModels.Cancel(model.Id)),
            OnboardingModelPhase.Installed when !model.IsSelected => MakeButton("Pley.Button.Secondary", "Utiliser", () => services.VoiceModels.Select(model.Id)),
            _ => null,
        };
        if (action is not null)
        {
            AutomationProperties.SetName(action, $"{action.Content} {model.Name}");
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
        }
        card.Child = grid;
        return card;
    }

    private void BuildMicrophone()
    {
        var microphone = Styled(new TextBlock { Text = "Microphone : " + services.MicrophoneName(), TextWrapping = TextWrapping.Wrap }, "Pley.Body");
        var level = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 8, 0, 8) };
        level.SetResourceReference(StyleProperty, "Pley.ProgressBar");
        AutomationProperties.SetName(level, "Niveau du microphone");
        var field = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, Tag = "Cliquez ici, maintenez la touche de dictée et parlez…" };
        field.SetResourceReference(StyleProperty, "Pley.Field");
        AutomationProperties.SetName(field, "Zone d’essai de la dictée");
        var result = new ContentControl { Focusable = false, Margin = new Thickness(0, 8, 0, 0) };
        var change = MakeButton("Pley.Button.Ghost", "Changer de microphone…", () => { });
        change.Click += (_, _) => services.ChangeMicrophone(() => Dispatcher.InvokeAsync(() =>
        {
            microphone.Text = "Microphone : " + services.MicrophoneName();
            result.Content = PleyTheme.Message(PleyMessageKind.Info, $"J’écoute maintenant avec {services.MicrophoneName()}. Réessayez.");
        }));
        var header = new DockPanel();
        DockPanel.SetDock(change, Dock.Right);
        header.Children.Add(change);
        header.Children.Add(microphone);
        body.Children.Add(header);
        body.Children.Add(level);
        body.Children.Add(field);
        body.Children.Add(result);

        var test = services.DictationTest;
        void OnListening() => Dispatcher.InvokeAsync(() =>
        {
            services.Narrator.Stop();
            result.Content = PleyTheme.Message(PleyMessageKind.Info, "J’écoute… relâchez la touche quand vous avez fini.");
        });
        void OnLevel(double value) => Dispatcher.InvokeAsync(() => level.Value = Math.Clamp(value * 4, 0, 1));
        void OnFinished(string text, double loudest) => Dispatcher.InvokeAsync(() =>
        {
            level.Value = 0;
            var outcome = DictationCheck.Evaluate(text, loudest);
            var message = DictationCheck.Message(outcome, text, services.MicrophoneName());
            result.Content = PleyTheme.Message(outcome == DictationCheckResult.Heard ? PleyMessageKind.Success : PleyMessageKind.Warning, message);
            AppLog.Write($"onboarding: dictation test {outcome}");
        });
        test.Listening += OnListening;
        test.Level += OnLevel;
        test.Finished += OnFinished;
        test.Begin();
        leaveStep = () =>
        {
            test.End();
            test.Listening -= OnListening;
            test.Level -= OnLevel;
            test.Finished -= OnFinished;
        };
        Dispatcher.InvokeAsync(() => field.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void BuildMemory()
    {
        var toggle = Switch("Activer Pley Memory", services.MemoryEnabled, on => services.MemoryEnabled = on);
        body.Children.Add(toggle);
        body.Children.Add(Actions(MakeButton("Pley.Button.Secondary", "Ouvrir Pley Memory", services.ShowMemory)));
    }

    private void BuildObsidian()
    {
        if (!services.MemoryEnabled)
        {
            body.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Info, "Pley Memory est désactivée.", "Obsidian sert à Pley Memory : activez-la pour y écrire vos souvenirs.")));
            body.Children.Add(Switch("Activer Pley Memory", false, on =>
            {
                services.MemoryEnabled = on;
                Render(force: true);
            }));
        }
        else if (services.HasObsidianVault)
        {
            body.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Success, "Un coffre Obsidian est déjà choisi.")));
        }
        body.Children.Add(Actions(MakeButton("Pley.Button.Secondary", "Configurer Obsidian…", services.ShowObsidianSetup)));
    }

    private void BuildPrivacy()
    {
        var startup = Switch("Ouvrir PleyCompanion au démarrage de Windows", services.IsOpenAtLogin, on =>
        {
            if (services.SetOpenAtLogin(on) != on) Render(force: true);
        });
        body.Children.Add(startup);
        body.Children.Add(Actions(
            MakeButton("Pley.Button.Secondary", "Voir mes données", services.OpenDataLibrary),
            MakeButton("Pley.Button.Ghost", "Paramètres de confidentialité", () => services.OpenSettings(DictationSettingsPage.Privacy))));
        body.Children.Add(Styled(new TextBlock { Text = "Vous pourrez relancer cette visite à tout moment : Paramètres › Général › Relancer la visite guidée.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) }, "Pley.Caption"));
    }

    // MARK: - Composants

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(StyleProperty, style);
        return element;
    }

    private static Button MakeButton(string style, string text, Action action)
    {
        var button = PleyTheme.MakeButton(style, text);
        button.Margin = new Thickness(0, 0, 8, 0);
        button.Click += (_, _) => action();
        return button;
    }

    private static WrapPanel Actions(params Button[] buttons)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            panel.Children.Add(button);
        }
        return panel;
    }

    private static Border Card()
    {
        var card = new Border { Margin = new Thickness(0, 0, 0, 10) };
        card.SetResourceReference(StyleProperty, "Pley.Card");
        return card;
    }

    private static FrameworkElement Spaced(FrameworkElement element)
    {
        element.Margin = new Thickness(0, 0, 0, 10);
        return element;
    }

    private static ToggleButton Switch(string text, bool isOn, Action<bool> changed)
    {
        var toggle = new ToggleButton { Content = text, IsChecked = isOn, Margin = new Thickness(0, 4, 0, 12), HorizontalAlignment = HorizontalAlignment.Left };
        toggle.SetResourceReference(StyleProperty, "Pley.Switch");
        AutomationProperties.SetName(toggle, text);
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    private static WrapPanel Shortcuts(IReadOnlyList<OnboardingShortcut> shortcuts)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
        foreach (var shortcut in shortcuts)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 8) };
            var keycap = new Border();
            keycap.SetResourceReference(StyleProperty, "Pley.Keycap");
            keycap.Child = Styled(new TextBlock { Text = shortcut.Keys, FontWeight = FontWeights.SemiBold }, "Pley.Body");
            item.Children.Add(keycap);
            item.Children.Add(Styled(new TextBlock { Text = shortcut.Action, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }, "Pley.Body.Secondary"));
            AutomationProperties.SetName(item, $"{shortcut.Keys} : {shortcut.Action}");
            panel.Children.Add(item);
        }
        return panel;
    }
}
