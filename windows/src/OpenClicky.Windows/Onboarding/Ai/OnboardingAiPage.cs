// Étape 5 de l’accueil, « Une IA qui vous accompagne » (mission E, 4 décembre 2026), aussi jouée seule comme
// « visite IA » (OnboardingTour.Ai) depuis les paramètres ou une suggestion.
//
// Trois parties, dans l’ordre :
//   1. Ce que l’IA permet : sept démonstrations préenregistrées (OnboardingAiDemos), jouées sans aucun modèle ;
//   2. Connecter un fournisseur : l’abonnement ChatGPT, une clé d’API, ou (repliés) Ollama, LM Studio et votre
//      serveur. Tout est testé par une vraie question avant d’être enregistré (OnboardingAiSetup) ;
//   3. Essayez votre assistant : seulement avec un fournisseur vérifié. Voix (Ctrl + Windows) si une reconnaissance
//      vocale est installée, sinon écrit (Ctrl deux fois). La réussite (host.Succeeded) n’est notée qu’à la réception
//      d’une vraie réponse de l’assistant (CompanionManager.AssistantAnswered).
// L’étape se passe sans rien configurer : les fonctions IA arriveront dès qu’un fournisseur sera connecté.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Onboarding.Ai;
using OpenClicky.Core.Providers;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding.Ai;

/// <summary>La page de l’étape « ai », enregistrée dans le cadre de l’accueil (OnboardingStepPages).</summary>
internal sealed class OnboardingAiPage(IOnboardingAi ai) : IOnboardingStepPage
{
    private OnboardingAiView? view;

    public OnboardingStep Step => OnboardingStep.Ai;

    public OnboardingPage? Texts(OnboardingStepHost host) => OnboardingAiTexts.Page(ai.Setup.Current().Verified, host.Services.DictationKey);

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        view?.Dispose();
        view = new OnboardingAiView(ai, host);
        return view;
    }

    public void Leave()
    {
        view?.Dispose();
        view = null;
    }

    /// <summary>La vue affichée, pour la sonde.</summary>
    internal OnboardingAiView? View => view;
}

internal sealed class OnboardingAiView : StackPanel, IDisposable
{
    private readonly IOnboardingAi ai;
    private readonly OnboardingStepHost host;
    private readonly bool motion;
    private readonly CancellationTokenSource lifetime = new();

    // Démonstrations.
    private readonly OnboardingAiDemoStage stage = new();
    private readonly TextBlock demoTitle = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock demoText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock demoReadiness = new() { TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel demoChips = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly DispatcherTimer autoplay;
    private int demoIndex;

    // Connexion.
    private readonly StackPanel connectSection = new();
    private OnboardingAiCurrent current;
    private bool chooserOpen;
    private bool advancedOpen;
    private bool busy;
    private string? status;
    private bool statusIsSuccess;
    private OnboardingAiOption keyOption = OnboardingAiProviders.KeyOptions[0];
    private OnboardingAiOption advancedOption = OnboardingAiProviders.AdvancedOptions[0];
    private CodexPlanState? chatGpt;
    private bool readingChatGpt;
    private CancellationTokenSource? signIn;

    // Saisies en cours : la section est redessinée à chaque état (ChatGPT détecté, statut, test), sans jamais effacer
    // ce que la personne tape. Les clés restent en mémoire seulement jusqu’à leur envoi au test ou la fermeture.
    private readonly Dictionary<AnswerSource, string> keyDrafts = [];
    private readonly Dictionary<AnswerSource, string> addressDrafts = [];
    private readonly Dictionary<AnswerSource, string> endpointKeyDrafts = [];
    private Control? keyField;
    private Control? addressField;
    private Control? endpointKeyField;

    // Essai.
    private readonly StackPanel trySection = new();
    private readonly OnboardingAiTrialWatcher watcher = new();
    private IDisposable? watching;
    private OnboardingAiTrialPlan? plan;
    private TextBlock? phaseText;
    private OnboardingModelPhase? shownVoicePhase;
    private bool disposed;

    public OnboardingAiView(IOnboardingAi ai, OnboardingStepHost host)
    {
        this.ai = ai;
        this.host = host;
        motion = !host.ReduceMotion && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        current = ai.Setup.Current();
        chooserOpen = current.Source is null;
        AutomationProperties.SetName(this, OnboardingAiTexts.Title);

        Children.Add(Heading(OnboardingAiTexts.DiscoverHeading));
        Children.Add(DemoCard());
        Children.Add(Heading(OnboardingAiTexts.ConnectHeading));
        Children.Add(connectSection);
        Children.Add(trySection);

        autoplay = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(OnboardingAiDemos.SceneSeconds) };
        autoplay.Tick += (_, _) => ShowDemo((demoIndex + 1) % OnboardingAiDemos.All.Count, fromPerson: false);
        ShowDemo(0, fromPerson: false);
        if (motion) autoplay.Start();

        watcher.Changed += OnTrialChanged;
        host.Services.VoiceModels.Changed += OnVoiceModelsChanged;
        RenderConnect();
        RenderTrial();
    }

    // MARK: - Démonstrations

    private Border DemoCard()
    {
        var card = Card();
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        layout.Children.Add(stage);
        var details = new StackPanel { Margin = new Thickness(18, 2, 0, 0) };
        Grid.SetColumn(details, 1);
        Styled(demoTitle, "Pley.Heading.Title");
        Styled(demoText, "Pley.Body.Secondary");
        demoText.Margin = new Thickness(0, 6, 0, 8);
        Styled(demoReadiness, "Pley.Caption");
        details.Children.Add(demoTitle);
        details.Children.Add(demoText);
        details.Children.Add(demoReadiness);
        var replay = MakeButton("Pley.Button.Ghost", "Rejouer", () => ShowDemo(demoIndex, fromPerson: true));
        replay.Margin = new Thickness(0, 10, 0, 0);
        replay.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(replay, "Rejouer la démonstration");
        details.Children.Add(replay);
        layout.Children.Add(details);

        for (var index = 0; index < OnboardingAiDemos.All.Count; index++)
        {
            var demo = OnboardingAiDemos.All[index];
            var chosen = index;
            var chip = new ToggleButton { Content = demo.Title, Margin = new Thickness(0, 0, 6, 6) };
            chip.SetResourceReference(StyleProperty, "Pley.ChoiceChip");
            AutomationProperties.SetName(chip, $"Démonstration : {demo.Title}");
            chip.Click += (_, _) => ShowDemo(chosen, fromPerson: true);
            demoChips.Children.Add(chip);
        }
        var stack = new StackPanel();
        stack.Children.Add(layout);
        stack.Children.Add(demoChips);
        var hint = Styled(new TextBlock
        {
            Text = "Démonstrations préparées à l’avance : aucune question n’est envoyée et rien ne quitte votre PC.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
        }, "Pley.Caption");
        stack.Children.Add(hint);
        card.Child = stack;
        return card;
    }

    private void ShowDemo(int index, bool fromPerson)
    {
        if (disposed) return;
        // La personne a choisi : la lecture automatique s’arrête, pour ne pas changer la scène sous ses yeux.
        if (fromPerson) autoplay.Stop();
        demoIndex = index;
        var demo = OnboardingAiDemos.All[index];
        stage.Show(demo, motion);
        demoTitle.Text = demo.Title;
        demoText.Text = demo.Explanation;
        ShowReadiness();
        for (var chip = 0; chip < demoChips.Children.Count; chip++)
            ((ToggleButton)demoChips.Children[chip]).IsChecked = chip == index;
    }

    private void ShowReadiness()
    {
        var readiness = OnboardingAiDemos.Readiness(OnboardingAiDemos.All[demoIndex], current.Check);
        demoReadiness.Text = (readiness == OnboardingAiDemoReadiness.Ready ? "✓ " : "") + OnboardingAiDemos.ReadinessLabel(readiness);
    }

    // MARK: - Connexion

    private void RenderConnect()
    {
        if (disposed) return;
        var focused = System.Windows.Input.Keyboard.FocusedElement;
        var refocus = focused is null ? null
            : ReferenceEquals(focused, keyField) ? "key"
            : ReferenceEquals(focused, addressField) ? "address"
            : ReferenceEquals(focused, endpointKeyField) ? "endpointKey"
            : null;
        keyField = addressField = endpointKeyField = null;
        connectSection.Children.Clear();
        if (current.Source is not null)
        {
            var card = Card();
            var lines = new StackPanel();
            var title = new WrapPanel();
            title.Children.Add(Styled(new TextBlock { Text = current.Name, VerticalAlignment = VerticalAlignment.Center }, "Pley.Heading.Title"));
            title.Children.Add(Badge(current.Verified ? "Vérifié" : "Non vérifié", current.Verified));
            if (current.Billing.Length > 0) title.Children.Add(Badge(current.Billing, positive: false));
            lines.Children.Add(title);
            lines.Children.Add(Styled(new TextBlock { Text = current.Sentence, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }, "Pley.Body.Secondary"));
            if (current.Check?.CapabilitiesLine is { } capabilities)
                lines.Children.Add(Styled(new TextBlock { Text = capabilities, Margin = new Thickness(0, 4, 0, 0) }, "Pley.Caption"));
            var test = MakeButton(current.Verified ? "Pley.Button.Secondary" : "Pley.Button.Primary",
                busy ? "Test en cours…" : current.Verified ? "Tester à nouveau" : "Tester la connexion", Retest);
            test.IsEnabled = !busy;
            test.ToolTip = "Deux vraies questions au fournisseur : une image à décrire, puis une action rapide.";
            var change = MakeButton("Pley.Button.Ghost", chooserOpen ? "Masquer les fournisseurs" : "Changer de fournisseur", () =>
            {
                chooserOpen = !chooserOpen;
                RenderConnect();
            });
            change.IsEnabled = !busy;
            lines.Children.Add(Actions(test, change));
            card.Child = lines;
            connectSection.Children.Add(card);
            AutomationProperties.SetName(card, $"Fournisseur actuel : {current.Name}, {(current.Verified ? "vérifié" : "non vérifié")}");
        }
        else
        {
            connectSection.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.WhyProvider, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }, "Pley.Body.Secondary"));
        }

        if (status is not null)
        {
            connectSection.Children.Add(Spaced(PleyTheme.Message(statusIsSuccess ? PleyMessageKind.Success : busy ? PleyMessageKind.Info : PleyMessageKind.Warning, status)));
        }

        if (chooserOpen)
        {
            connectSection.Children.Add(ChatGptCard());
            connectSection.Children.Add(KeyCard());
            connectSection.Children.Add(AdvancedCard());
        }
        connectSection.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.PrivacyNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) }, "Pley.Caption"));
        if (!current.Verified)
            connectSection.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.SkipNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }, "Pley.Caption"));
        if (chooserOpen && chatGpt is null && !readingChatGpt) _ = ReadChatGptAsync();
        var again = refocus switch { "key" => keyField, "address" => addressField, "endpointKey" => endpointKeyField, _ => null };
        if (again is not null) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (!disposed && again.IsEnabled) again.Focus(); });
    }

    private Border ChatGptCard()
    {
        var option = OnboardingAiProviders.Options[0];
        var card = Card();
        var lines = new StackPanel();
        lines.Children.Add(OptionTitle(option));
        lines.Children.Add(Styled(new TextBlock { Text = option.Pitch, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }, "Pley.Body.Secondary"));
        var state = readingChatGpt || chatGpt is null ? "Recherche de Codex sur ce PC…" : CodexPlan.StateSentence(chatGpt);
        lines.Children.Add(Styled(new TextBlock { Text = state, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }, "Pley.Caption"));
        var buttons = new List<Button>();
        if (chatGpt is { Installed: false })
        {
            buttons.Add(MakeButton("Pley.Button.Primary", "Installer Codex ↗", () => ai.OpenUrl(ProviderCatalog.CodexInstallUrl)));
            buttons.Add(MakeButton("Pley.Button.Secondary", "Vérifier à nouveau", () => _ = ReadChatGptAsync()));
        }
        else if (chatGpt is { Installed: true, SignedInWithChatGpt: false })
        {
            buttons.Add(signIn is null
                ? MakeButton("Pley.Button.Primary", "Se connecter avec ChatGPT", SignInChatGpt)
                : MakeButton("Pley.Button.Secondary", "Annuler la connexion", () => signIn?.Cancel()));
            if (signIn is null) buttons.Add(MakeButton("Pley.Button.Secondary", "Vérifier à nouveau", () => _ = ReadChatGptAsync()));
        }
        else if (chatGpt?.SignedInWithChatGpt == true)
        {
            buttons.Add(MakeButton("Pley.Button.Primary", busy ? "Test en cours…" : "Utiliser et tester", () => Connect(ct => ai.Setup.ConnectChatGptAsync(ct), "Test de votre abonnement ChatGPT : deux petites questions…")));
        }
        foreach (var button in buttons) button.IsEnabled = !busy && !readingChatGpt || button.Content as string == "Annuler la connexion";
        if (buttons.Count > 0) lines.Children.Add(Actions([.. buttons]));
        lines.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.ChatGptPrivacy + " " + option.Cost, TextWrapping = TextWrapping.Wrap }, "Pley.Caption"));
        card.Child = lines;
        return card;
    }

    private Border KeyCard()
    {
        var card = Card();
        var lines = new StackPanel();
        lines.Children.Add(Styled(new TextBlock { Text = "Une clé d’API" }, "Pley.Heading.Title"));
        lines.Children.Add(Styled(new TextBlock { Text = "Claude, OpenRouter, OpenAI, Gemini, Mistral, Groq ou xAI : créez une clé sur le site du fournisseur, puis collez-la ici.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) }, "Pley.Body.Secondary"));
        lines.Children.Add(Chips(OnboardingAiProviders.KeyOptions, keyOption, chosen =>
        {
            keyOption = chosen;
            RenderConnect();
        }));
        lines.Children.Add(Styled(new TextBlock { Text = $"{keyOption.Pitch} {keyOption.Cost}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }, "Pley.Body.Secondary"));
        var field = Password($"Clé {keyOption.Title}");
        var save = MakeButton("Pley.Button.Primary", busy ? "Test en cours…" : "Tester et enregistrer", () => { });
        var draftSource = keyOption.Source;
        if (keyDrafts.TryGetValue(draftSource, out var draft)) field.Password = draft;
        save.IsEnabled = !busy && field.Password.Trim().Length > 0;
        field.PasswordChanged += (_, _) =>
        {
            if (field.Password.Length > 0) keyDrafts[draftSource] = field.Password;
            else keyDrafts.Remove(draftSource);
            save.IsEnabled = !busy && field.Password.Trim().Length > 0;
        };
        keyField = field;
        void Submit()
        {
            var typed = field.Password;
            var option = keyOption;
            field.Clear();
            Connect(ct => ai.Setup.ConnectKeyAsync(option, typed, ct), $"Test de votre clé {option.Title} : deux petites questions…");
        }
        save.Click += (_, _) => Submit();
        field.KeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == System.Windows.Input.Key.Enter && save.IsEnabled) Submit();
        };
        field.IsEnabled = !busy;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        save.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(save, Dock.Right);
        row.Children.Add(save);
        row.Children.Add(field);
        lines.Children.Add(row);
        var links = new List<Button>();
        if (keyOption.SetupUrl is { } url)
        {
            var target = url;
            links.Add(MakeButton("Pley.Button.Ghost", "Obtenir une clé ↗", () => ai.OpenUrl(target)));
        }
        if (links.Count > 0) lines.Children.Add(Actions([.. links]));
        lines.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.KeyHelp, TextWrapping = TextWrapping.Wrap }, "Pley.Caption"));
        card.Child = lines;
        return card;
    }

    private Border AdvancedCard()
    {
        var card = Card();
        var lines = new StackPanel();
        // Un bouton, pas un ToggleButton : le style Pley.QuietButton vise Button (WPF refuse l’autre type).
        var toggle = new Button { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        toggle.SetResourceReference(StyleProperty, "Pley.QuietButton");
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var chevron = new TextBlock { Text = advancedOpen ? "" : "", FontSize = 12, Margin = new Thickness(0, 4, 8, 0) };
        chevron.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        header.Children.Add(chevron);
        header.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.AdvancedHeading }, "Pley.Heading.Title"));
        toggle.Content = header;
        AutomationProperties.SetName(toggle, OnboardingAiTexts.AdvancedHeading);
        AutomationProperties.SetItemStatus(toggle, advancedOpen ? "Déplié" : "Replié");
        toggle.Click += (_, _) =>
        {
            advancedOpen = !advancedOpen;
            RenderConnect();
        };
        lines.Children.Add(toggle);
        lines.Children.Add(Styled(new TextBlock { Text = OnboardingAiTexts.AdvancedDetail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }, "Pley.Caption"));
        if (advancedOpen)
        {
            lines.Children.Add(Chips(OnboardingAiProviders.AdvancedOptions, advancedOption, chosen =>
            {
                advancedOption = chosen;
                RenderConnect();
            }, top: 10));
            lines.Children.Add(Styled(new TextBlock { Text = $"{advancedOption.Pitch} {advancedOption.Cost}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }, "Pley.Body.Secondary"));
            var address = new TextBox { Tag = advancedOption.Source.DefaultBaseUrl() ?? "https://votre-serveur/v1", Margin = new Thickness(0, 0, 0, 6) };
            address.SetResourceReference(StyleProperty, "Pley.Field");
            AutomationProperties.SetName(address, $"Adresse de {advancedOption.Title}");
            var endpointSource = advancedOption.Source;
            if (addressDrafts.TryGetValue(endpointSource, out var typedAddress)) address.Text = typedAddress;
            address.TextChanged += (_, _) => addressDrafts[endpointSource] = address.Text;
            address.IsEnabled = !busy;
            addressField = address;
            lines.Children.Add(address);
            PasswordBox? key = null;
            if (advancedOption.Source == AnswerSource.CustomOpenAI)
            {
                key = Password("Clé du serveur (facultative)");
                key.Margin = new Thickness(0, 0, 0, 6);
                if (endpointKeyDrafts.TryGetValue(endpointSource, out var typedEndpointKey)) key.Password = typedEndpointKey;
                var box = key;
                box.PasswordChanged += (_, _) =>
                {
                    if (box.Password.Length > 0) endpointKeyDrafts[endpointSource] = box.Password;
                    else endpointKeyDrafts.Remove(endpointSource);
                };
                box.IsEnabled = !busy;
                endpointKeyField = box;
                lines.Children.Add(key);
            }
            var option = advancedOption;
            var connect = MakeButton("Pley.Button.Primary", busy ? "Test en cours…" : "Se connecter et tester", () =>
            {
                var typedKey = key?.Password;
                key?.Clear();
                Connect(ct => ai.Setup.ConnectEndpointAsync(option, address.Text, typedKey, ct), $"Connexion à {option.Title} et test d’une vraie question…");
            });
            connect.IsEnabled = !busy;
            var buttons = new List<Button> { connect };
            if (option.SetupUrl is { } url) buttons.Add(MakeButton("Pley.Button.Ghost", $"Télécharger {option.Title} ↗", () => ai.OpenUrl(url)));
            lines.Children.Add(Actions([.. buttons]));
        }
        card.Child = lines;
        return card;
    }

    private async Task ReadChatGptAsync()
    {
        if (readingChatGpt || disposed) return;
        readingChatGpt = true;
        try { chatGpt = await ai.Setup.ReadChatGptAsync(lifetime.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            AppLog.Write($"onboarding ai: Codex state unreadable ({error.GetType().Name})");
            chatGpt = new CodexPlanState(true, null, [], null, "L’état de Codex n’a pas pu être lu.");
        }
        finally { readingChatGpt = false; }
        if (!disposed && host.IsCurrent) RenderConnect();
    }

    private async void SignInChatGpt()
    {
        signIn?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        signIn = cancellation;
        Status("Connexion en cours : terminez-la dans la page d’OpenAI ouverte dans votre navigateur.", success: false);
        CodexSignInOutcome outcome;
        try
        {
            outcome = await ai.Setup.SignInChatGptAsync(url => Dispatcher.BeginInvoke(() => ai.OpenUrl(url)), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            outcome = new CodexSignInOutcome(false, "Connexion annulée.");
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding ai: ChatGPT sign-in failed ({error.GetType().Name})");
            outcome = new CodexSignInOutcome(false, "La connexion n’a pas pu démarrer.");
        }
        if (ReferenceEquals(signIn, cancellation)) signIn = null;
        if (disposed || !host.IsCurrent) return;
        chatGpt = null;
        Status(outcome.SignedIn ? $"{outcome.Sentence} Appuyez sur « Utiliser et tester » pour vérifier qu’il répond." : outcome.Sentence, success: false);
        await ReadChatGptAsync();
    }

    private void Retest() => Connect(ct => ai.Setup.RetestAsync(ct), "Test en cours : deux petites questions au fournisseur…");

    /// <summary>Lance une connexion ou un test ; l’affichage suit, et la réussite n’est jamais supposée.</summary>
    private async void Connect(Func<CancellationToken, Task<OnboardingAiConnectResult>> run, string waiting)
    {
        if (busy || disposed) return;
        busy = true;
        Status(waiting, success: false);
        OnboardingAiConnectResult result;
        try { result = await run(lifetime.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            AppLog.Write($"onboarding ai: connection failed ({error.GetType().Name})");
            result = OnboardingAiConnectResult.Refused("Le test n’a pas pu se faire. Vérifiez votre connexion à Internet, puis réessayez.");
        }
        finally { busy = false; }
        if (disposed || !host.IsCurrent) return;
        current = ai.Setup.Current();
        if (result.Connected)
        {
            chooserOpen = false;
            host.Celebrate("Fournisseur IA connecté !");
            host.Say("Votre fournisseur IA est connecté. Essayez maintenant votre assistant.");
        }
        Status(result.Sentence, success: result.Connected);
        ShowReadiness();
        RenderTrial();
    }

    private void Status(string text, bool success)
    {
        status = text;
        statusIsSuccess = success;
        RenderConnect();
    }

    // MARK: - Essai

    private void RenderTrial()
    {
        if (disposed) return;
        trySection.Children.Clear();
        plan = OnboardingAiTrialPlanner.Plan(current.Check, ai.Speech(), IslandTexts.TalkKeysName(host.Services.DictationKey),
            OnboardingAiTexts.WriteKeysName(host.Services.DictationKey));
        if (plan.Mode == OnboardingAiTrialMode.Unavailable)
        {
            watcher.Stop();
            watching?.Dispose();
            watching = null;
            phaseText = null;
            return;
        }
        trySection.Children.Add(Heading(OnboardingAiTexts.TryHeading));
        var card = Card();
        var lines = new StackPanel();
        var keys = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (plan.Mode == OnboardingAiTrialMode.Voice) keys.Children.Add(Keycap(plan.TalkKeys, "maintenir et parler"));
        keys.Children.Add(Keycap(plan.WriteKeys, "écrire"));
        lines.Children.Add(keys);
        lines.Children.Add(Styled(new TextBlock
        {
            Text = plan.Mode == OnboardingAiTrialMode.Voice
                ? $"Maintenez {plan.TalkKeys}, posez une question à voix haute, puis relâchez. Ou appuyez sur {plan.WriteKeys.Replace(" deux fois", "", StringComparison.Ordinal)} deux fois pour l’écrire. Par exemple :"
                : $"Appuyez sur {plan.WriteKeys.Replace(" deux fois", "", StringComparison.Ordinal)} deux fois, écrivez votre question, puis appuyez sur Entrée. Par exemple :",
            TextWrapping = TextWrapping.Wrap,
        }, "Pley.Body"));
        var example = new Border { Margin = new Thickness(0, 8, 0, 8), Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(3, 0, 0, 0) };
        example.SetResourceReference(Border.BorderBrushProperty, "Pley.Accent");
        example.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        example.Child = Styled(new TextBlock { Text = $"« {plan.SuggestedQuestion} »", TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic }, "Pley.Body");
        lines.Children.Add(example);
        foreach (var note in plan.Notes)
            lines.Children.Add(Styled(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) }, "Pley.Caption"));
        shownVoicePhase = null;
        if (plan.OffersEstelle && host.Services.VoiceModels.Recommended().FirstOrDefault(model => model.Role == OnboardingModelRole.Voice) is { } voice)
        {
            shownVoicePhase = voice.Phase;
            var install = MakeButton("Pley.Button.Secondary",
                voice.Phase is OnboardingModelPhase.Downloading or OnboardingModelPhase.Unpacking ? $"Installation de {voice.Name}…" : $"Installer {voice.Name} ({voice.SizeLabel}, facultatif)",
                () =>
                {
                    host.Services.VoiceModels.Download(voice.Id);
                    RenderTrial();
                });
            install.IsEnabled = voice.Phase is OnboardingModelPhase.NotInstalled or OnboardingModelPhase.Failed;
            lines.Children.Add(Actions(install));
        }
        phaseText = Styled(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontWeight = FontWeights.SemiBold }, "Pley.Body");
        AutomationProperties.SetLiveSetting(phaseText, AutomationLiveSetting.Polite);
        lines.Children.Add(phaseText);
        if (watcher.Success is { } success)
        {
            var reply = success.Answer.Length > 280 ? success.Answer[..280] + "…" : success.Answer;
            lines.Children.Add(Styled(new TextBlock { Text = $"Réponse reçue : « {reply} »", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }, "Pley.Caption"));
        }
        else if (host.WasAchieved)
        {
            lines.Children.Add(Styled(new TextBlock { Text = "Vous avez déjà réussi cet essai. Vous pouvez recommencer autant que vous voulez.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }, "Pley.Caption"));
        }
        card.Child = lines;
        trySection.Children.Add(card);

        watching ??= ai.WatchAssistant(OnAnswered, OnAssistantState);
        if (watcher.Phase == OnboardingAiTrialPhase.Idle) watcher.Start(DateTimeOffset.Now);
        ShowPhase();
    }

    private void OnAnswered(OnboardingAiAnswer answer)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnAnswered(answer));
            return;
        }
        if (disposed || !host.IsCurrent) return;
        if (!watcher.Answered(answer)) return;
        AppLog.Write($"onboarding ai: trial succeeded ({(answer.Typed ? "written" : "voice")})");
        host.Succeeded(answer.Typed ? "Votre assistant vous a répondu !" : "Votre assistant vous a répondu de vive voix !");
        RenderTrial();
    }

    private void OnAssistantState(CompanionVoiceState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnAssistantState(state));
            return;
        }
        if (disposed) return;
        // La narration de l’accueil a son propre lecteur : la couper dès l’écoute, sinon le micro transcrit les consignes.
        if (state == CompanionVoiceState.Listening) host.Services.Narrator.Stop();
        if (state == CompanionVoiceState.Processing) watcher.QuestionStarted();
        // Une réponse arrive juste avant le retour au repos (RememberExchange) : le repos est lu un instant après,
        // pour ne jamais annoncer « aucune réponse » à une question qui vient d’en recevoir une.
        else if (state == CompanionVoiceState.Idle)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (!disposed) watcher.AssistantIdle(); });
    }

    private void OnTrialChanged() => ShowPhase();

    /// <summary>La voix proposée change d’état (téléchargement, installation) : l’essai se redessine, pas à chaque pourcent.</summary>
    private void OnVoiceModelsChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (disposed || plan is not { OffersEstelle: true }) return;
            var phase = host.Services.VoiceModels.Recommended().FirstOrDefault(model => model.Role == OnboardingModelRole.Voice)?.Phase;
            if (phase == shownVoicePhase) return;
            RenderTrial();
        });
    }

    private void ShowPhase()
    {
        if (disposed || plan is null || phaseText is null) return;
        phaseText.Text = OnboardingAiTrialWatcher.Sentence(watcher.Phase, plan.Mode, watcher.Success);
    }

    // MARK: - Fin

    /// <summary>Pour la sonde de la CI : ouvre la liste des fournisseurs et déplie « Fournisseurs avancés ».</summary>
    internal void ShowAdvancedForProbe()
    {
        chooserOpen = true;
        advancedOpen = true;
        RenderConnect();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        autoplay.Stop();
        watcher.Changed -= OnTrialChanged;
        host.Services.VoiceModels.Changed -= OnVoiceModelsChanged;
        watcher.Stop();
        watching?.Dispose();
        watching = null;
        signIn?.Cancel();
        lifetime.Cancel();
        lifetime.Dispose();
        keyDrafts.Clear();
        endpointKeyDrafts.Clear();
        addressDrafts.Clear();
    }

    // MARK: - Composants

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(StyleProperty, style);
        return element;
    }

    private static TextBlock Heading(string text) =>
        Styled(new TextBlock { Text = text.ToUpperInvariant(), Margin = new Thickness(0, 8, 0, 8) }, "Pley.Heading.Section");

    private static Button MakeButton(string style, string text, Action action)
    {
        var button = PleyTheme.MakeButton(style, text);
        button.Margin = new Thickness(0, 0, 8, 0);
        button.Click += (_, _) => action();
        return button;
    }

    private static WrapPanel Actions(params Button[] buttons)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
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

    private static Border Badge(string text, bool positive)
    {
        var badge = new Border { Margin = new Thickness(8, 2, 0, 0) };
        badge.SetResourceReference(StyleProperty, "Pley.Badge");
        var label = new TextBlock { Text = (positive ? "✓ " : "") + text };
        if (positive) label.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Success");
        badge.Child = label;
        return badge;
    }

    private static WrapPanel OptionTitle(OnboardingAiOption option)
    {
        var title = new WrapPanel();
        title.Children.Add(Styled(new TextBlock { Text = option.Title, VerticalAlignment = VerticalAlignment.Center }, "Pley.Heading.Title"));
        title.Children.Add(Badge(option.Source.BillingLabel(), positive: false));
        return title;
    }

    private static WrapPanel Chips(IReadOnlyList<OnboardingAiOption> options, OnboardingAiOption selected, Action<OnboardingAiOption> chosen, double top = 0)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, top, 0, 0) };
        foreach (var option in options)
        {
            var chip = new ToggleButton { Content = option.Title, IsChecked = option == selected, Margin = new Thickness(0, 0, 6, 6) };
            chip.SetResourceReference(StyleProperty, "Pley.ChoiceChip");
            AutomationProperties.SetName(chip, option.Title);
            chip.Click += (_, _) => chosen(option);
            panel.Children.Add(chip);
        }
        return panel;
    }

    private static PasswordBox Password(string name)
    {
        var box = new PasswordBox { Padding = new Thickness(10, 7, 10, 7), BorderThickness = new Thickness(1), MinWidth = 200, VerticalContentAlignment = VerticalAlignment.Center };
        box.SetResourceReference(Control.BackgroundProperty, "Pley.Surface.Raised");
        box.SetResourceReference(Control.ForegroundProperty, "Pley.Text");
        box.SetResourceReference(Control.BorderBrushProperty, "Pley.Border");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(Control.FontFamilyProperty, "Pley.Font.Ui");
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static StackPanel Keycap(string keys, string action)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 6) };
        var keycap = new Border();
        keycap.SetResourceReference(StyleProperty, "Pley.Keycap");
        keycap.Child = Styled(new TextBlock { Text = keys, FontWeight = FontWeights.SemiBold }, "Pley.Body");
        item.Children.Add(keycap);
        item.Children.Add(Styled(new TextBlock { Text = action, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }, "Pley.Body.Secondary"));
        AutomationProperties.SetName(item, $"{keys} : {action}");
        return item;
    }
}
