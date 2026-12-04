// La fenêtre d’accueil de PleyCompanion (refonte du 4 décembre 2026).
//
// En haut, l’indicateur de progression (une pastille par étape, cliquable) et « Lire à voix haute ». Puis l’illustration
// de l’étape, son sur-titre (« ÉTAPE 2 SUR 7 · LAUNCHER »), son titre, son texte, et le contenu interactif fourni par la
// page de l’étape (IOnboardingStepPage, OnboardingStepPage.cs). En bas : « Plus tard » et « Ignorer la visite » à gauche ;
// « Précédent », « Passer » (étapes facultatives) et « Suivant » à droite, « Commencer » sur la bienvenue, et sur la
// dernière étape « Précédent », « Revoir la présentation » et « Terminer la présentation ».
//
// Par-dessus, un calque sans clic joue les célébrations (OnboardingCelebration). Tout est en français ; la voix
// (Estelle, sinon une voix française de Windows) lit une phrase courte par étape, jamais en anglais, et peut être coupée.
// La croix, Échap et « Plus tard » gardent la progression : l’accueil reprendra à la même étape.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding;

internal sealed class OnboardingWindow : Window
{
    private readonly OnboardingSession session;
    private readonly IOnboardingServices services;
    private readonly OnboardingStepPages pages;
    private readonly bool reduceMotion;
    private readonly string? note;
    private readonly StackPanel stepper = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ContentControl illustrationHost = new() { Focusable = false, Margin = new Thickness(0, 0, 0, 18) };
    private readonly TextBlock eyebrow = new();
    private readonly TextBlock title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock lead = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel body = new();
    private readonly ScrollViewer scroller;
    private readonly Grid celebrationLayer = new() { IsHitTestVisible = false };
    private readonly Button back;
    private readonly Button skip;
    private readonly Button next;
    private readonly Button review;
    private readonly Button later;
    private readonly Button dismiss;
    private readonly ToggleButton voiceSwitch;
    private readonly TextBlock voiceLabel = new();
    private OnboardingStep? renderedStep;
    private IOnboardingStepPage? activePage;
    private OnboardingIllustration? illustration;
    private bool nextEnabled = true;
    private bool ended;
    private bool closing;

    public OnboardingWindow(OnboardingSession session, IOnboardingServices services, OnboardingStepPages pages, string? note, bool reduceMotion)
    {
        this.session = session;
        this.services = services;
        this.pages = pages;
        this.note = note;
        this.reduceMotion = reduceMotion;

        Title = session.Tour switch
        {
            OnboardingTour.Ai => "Visite de l’assistant IA",
            OnboardingTour.Obsidian => "Visite Obsidian",
            OnboardingTour.Voice => "Visite de la dictée",
            _ => OnboardingTexts.WindowTitle,
        };
        Width = 980;
        Height = 720;
        MinWidth = 760;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        PleyTheme.Install(this, reduceMotion);
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font.Ui");
        FontSize = 14;

        var root = new Grid();
        var page = new DockPanel { Margin = new Thickness(36, 18, 36, 20) };

        // En-tête : la marque, la progression, la voix.
        var header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(Glyph("", 16));
        brand.Children.Add(Styled(new TextBlock { Text = "PleyCompanion", Margin = new Thickness(8, 0, 0, 0), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, "Pley.Body"));
        header.Children.Add(brand);
        AutomationProperties.SetName(stepper, "Progression de la présentation");
        Grid.SetColumn(stepper, 1);
        header.Children.Add(stepper);
        voiceSwitch = new ToggleButton { Content = OnboardingTexts.VoiceOnLabel, IsChecked = session.Voice, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        voiceSwitch.SetResourceReference(StyleProperty, "Pley.Switch");
        AutomationProperties.SetName(voiceSwitch, OnboardingTexts.VoiceOnLabel);
        voiceSwitch.Checked += (_, _) => SetVoice(true);
        voiceSwitch.Unchecked += (_, _) => SetVoice(false);
        Styled(voiceLabel, "Pley.Caption");
        voiceLabel.HorizontalAlignment = HorizontalAlignment.Right;
        voiceLabel.Margin = new Thickness(0, 2, 0, 0);
        var voicePanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        voicePanel.Children.Add(voiceSwitch);
        voicePanel.Children.Add(voiceLabel);
        Grid.SetColumn(voicePanel, 2);
        header.Children.Add(voicePanel);
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);

        // Pied : les boutons.
        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal };
        later = MakeButton("Pley.Button.Ghost", OnboardingTexts.LaterLabel, session.Later);
        later.ToolTip = "Fermer la présentation et la reprendre au même endroit au prochain démarrage.";
        dismiss = MakeButton("Pley.Button.Ghost", OnboardingTexts.DismissLabel, session.Dismiss);
        dismiss.ToolTip = "Ne plus proposer la présentation. Vous pourrez la relancer dans Paramètres › Général.";
        leftButtons.Children.Add(later);
        leftButtons.Children.Add(dismiss);
        footer.Children.Add(leftButtons);
        var rightButtons = new StackPanel { Orientation = Orientation.Horizontal };
        back = MakeButton("Pley.Button.Secondary", OnboardingTexts.BackLabel, session.Back);
        skip = MakeButton("Pley.Button.Secondary", OnboardingTexts.SkipStepLabel, session.Skip);
        skip.ToolTip = "Passer cette étape facultative. Vous pourrez y revenir.";
        review = MakeButton("Pley.Button.Secondary", OnboardingTexts.ReviewLabel, () => session.GoTo(session.Steps[0]));
        next = MakeButton("Pley.Button.Primary", OnboardingTexts.NextLabel, NextOrFinish);
        next.IsDefault = true;
        rightButtons.Children.Add(back);
        rightButtons.Children.Add(skip);
        rightButtons.Children.Add(review);
        rightButtons.Children.Add(next);
        Grid.SetColumn(rightButtons, 2);
        footer.Children.Add(rightButtons);
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(footer);

        // L’étape : illustration, textes, contenu.
        var content = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.Children.Add(illustrationHost);
        Styled(eyebrow, "Pley.Heading.Section");
        eyebrow.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        content.Children.Add(eyebrow);
        Styled(title, "Pley.Heading.Display");
        title.Margin = new Thickness(0, 6, 0, 8);
        content.Children.Add(title);
        Styled(lead, "Pley.Body.Secondary");
        lead.Margin = new Thickness(0, 0, 0, 16);
        lead.FontSize = 15;
        content.Children.Add(lead);
        content.Children.Add(body);
        scroller = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(0, 0, 8, 0) };
        page.Children.Add(scroller);

        root.Children.Add(page);
        root.Children.Add(celebrationLayer);
        Content = root;

        session.Changed += OnSessionChanged;
        Activated += (_, _) =>
        {
            // De retour d’une autre fenêtre (paramètres, notes…) : la fin reflète ce qui est maintenant configuré.
            if (session.Current == OnboardingStep.Finish && !session.IsOver) Render(force: true);
        };
        PreviewKeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Escape)
            {
                eventArgs.Handled = true;
                session.Later();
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
            LeavePage();
            illustration?.Stop();
            services.Narrator.Stop();
            NoteEnd();
        };
        Render(force: true);
    }

    /// <summary>L’étape affichée, pour la sonde.</summary>
    internal OnboardingStep CurrentStep => session.Current;

    internal OnboardingSession Session => session;

    /// <summary>Une réussite venue d’ailleurs (commande « Découvrir Pley » lancée depuis Alt + Espace) : célébrée ici.</summary>
    internal void CelebrateFromOutside(OnboardingStep step, string message)
    {
        if (!session.Achieve(step)) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Celebrate(message);
        if (session.Current == step) Render(force: true);
    }

    private void NextOrFinish()
    {
        if (session.IsLast) session.Finish();
        else session.Next();
    }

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

    private void Celebrate(string message) => OnboardingCelebration.Play(celebrationLayer, message, reduceMotion);

    // MARK: - Affichage

    /// <summary>Redessine la progression et les boutons ; le contenu de l’étape seulement quand l’étape change (ou forcé).</summary>
    internal void Render(bool force)
    {
        var step = session.Current;
        RenderStepper();
        UpdateButtons();
        ShowVoiceLabel();
        if (!force && renderedStep == step) return;

        LeavePage();
        nextEnabled = true;
        UpdateButtons();
        var page = PageFor(step);
        var host = new OnboardingStepHost(step, session, services, this, reduceMotion, Celebrate, SetNextEnabled,
            NextOrFinish, () => Render(force: true), () => !session.IsOver && session.Current == step && ReferenceEquals(activePage, page));
        var texts = SafeTexts(page, host) ?? OnboardingTexts.For(step, services.DictationKey);

        illustration?.Stop();
        illustration = new OnboardingIllustration(step, reduceMotion);
        illustrationHost.Content = illustration;
        eyebrow.Text = OnboardingTexts.Eyebrow(session.Index, session.Steps.Count, step);
        title.Text = texts.Title;
        lead.Text = texts.Lead;
        body.Children.Clear();
        if (step == session.Steps[0] && note is not null) body.Children.Add(Message(PleyMessageKind.Info, note));
        activePage = page;
        try
        {
            body.Children.Add(page.Enter(host));
        }
        catch (Exception error)
        {
            // Une page qui échoue n’empêche jamais de continuer : on l’explique et « Suivant » reste là.
            AppLog.Write($"onboarding: step {OnboardingSteps.RawValue(step)} failed to open ({error.GetType().Name})");
            activePage = null;
            body.Children.Add(Message(PleyMessageKind.Warning, "Cette étape n’a pas pu s’afficher.", "Vous pouvez passer à la suite et la reprendre plus tard depuis les paramètres."));
        }
        if (texts.Points.Count > 0) body.Children.Add(Points(texts.Points));
        if (texts.Shortcuts.Count > 0) body.Children.Add(Shortcuts(texts.Shortcuts));
        scroller.ScrollToTop();
        AnimateIn();
        var stepChanged = renderedStep != step;
        renderedStep = step;
        if (stepChanged) Narrate(texts.Spoken);
    }

    private static OnboardingPage? SafeTexts(IOnboardingStepPage page, OnboardingStepHost host)
    {
        try
        {
            return page.Texts(host);
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: step texts failed ({error.GetType().Name})");
            return null;
        }
    }

    private IOnboardingStepPage PageFor(OnboardingStep step) =>
        pages.TryGet(step, out var page) ? page : OnboardingFallbackPages.For(step);

    private void LeavePage()
    {
        if (activePage is not { } page) return;
        activePage = null;
        try
        {
            page.Leave();
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: step leave failed ({error.GetType().Name})");
        }
    }

    private void SetNextEnabled(bool enabled)
    {
        nextEnabled = enabled;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var isFinish = session.Current == OnboardingStep.Finish;
        var single = session.Steps.Count == 1;
        back.Visibility = session.IsFirst ? Visibility.Collapsed : Visibility.Visible;
        skip.Visibility = session.CanSkip ? Visibility.Visible : Visibility.Collapsed;
        review.Visibility = isFinish && session.Steps.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        next.Content = session.Current == OnboardingStep.Welcome ? OnboardingTexts.StartLabel
            : isFinish ? OnboardingTexts.FinishLabel
            : single ? OnboardingTexts.CloseTourLabel
            : session.IsLast ? OnboardingTexts.FinishLabel
            : OnboardingTexts.NextLabel;
        next.IsEnabled = nextEnabled;
        skip.IsEnabled = nextEnabled;
        dismiss.Visibility = session.Origin == OnboardingLaunchPolicy.ReplayOrigin || isFinish ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderStepper()
    {
        stepper.Children.Clear();
        if (session.Steps.Count <= 1)
        {
            stepper.Visibility = Visibility.Collapsed;
            return;
        }
        stepper.Visibility = Visibility.Visible;
        for (var index = 0; index < session.Steps.Count; index++)
        {
            var step = session.Steps[index];
            var isCurrent = index == session.Index;
            var achieved = session.WasAchieved(step);
            var done = session.WasDone(step) || achieved;
            var skipped = session.WasSkipped(step) && !done;

            if (index > 0)
            {
                var line = new Border { Width = 22, Height = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(1) };
                line.SetResourceReference(Border.BackgroundProperty, index <= session.Index ? "Pley.Accent" : "Pley.Border");
                stepper.Children.Add(line);
            }

            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5) };
            var mark = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (isCurrent)
            {
                dot.SetResourceReference(Border.BackgroundProperty, "Pley.Accent.Fill");
                dot.SetResourceReference(Border.BorderBrushProperty, "Pley.Accent");
                mark.Text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                mark.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent.OnFill");
            }
            else if (done)
            {
                dot.SetResourceReference(Border.BackgroundProperty, "Pley.Success.Surface");
                dot.SetResourceReference(Border.BorderBrushProperty, "Pley.Success");
                mark.Text = "";
                mark.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
                mark.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Success");
            }
            else
            {
                dot.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
                dot.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
                mark.Text = skipped ? "–" : (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                mark.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            }
            dot.Child = mark;
            var name = Styled(new TextBlock { Text = OnboardingSteps.ShortName(step), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), FontSize = 11 }, "Pley.Caption");
            if (isCurrent) name.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text");
            var cell = new StackPanel { Width = 58 };
            cell.Children.Add(dot);
            cell.Children.Add(name);
            var button = new Button { Content = cell, Padding = new Thickness(0), Cursor = Cursors.Hand };
            button.SetResourceReference(StyleProperty, "Pley.QuietButton");
            var state = isCurrent ? "étape en cours" : achieved ? "réussie" : done ? "vue" : skipped ? "passée" : "à venir";
            AutomationProperties.SetName(button, $"Étape {index + 1} sur {session.Steps.Count}, {OnboardingSteps.ShortName(step)}, {state}");
            var target = step;
            button.Click += (_, _) => session.GoTo(target);
            stepper.Children.Add(button);
        }
    }

    private void AnimateIn()
    {
        if (reduceMotion || !PleyAppearance.GetMotionEnabled(this)) return;
        var move = new TranslateTransform(0, 10);
        body.RenderTransform = move;
        var duration = new Duration(TimeSpan.FromMilliseconds(240));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var element in new UIElement[] { title, lead, body })
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, duration) { EasingFunction = ease });
    }

    private void Narrate(string? spoken = null)
    {
        if (!session.Voice) return;
        spoken ??= (activePage is { } page && renderedStep is { } step
            ? SafeTexts(page, new OnboardingStepHost(step, session, services, this, reduceMotion, _ => { }, _ => { }, () => { }, () => { }, () => false))
            : null)?.Spoken ?? OnboardingTexts.For(session.Current, services.DictationKey).Spoken;
        _ = services.Narrator.SayAsync(spoken, session.Voice);
    }
}
