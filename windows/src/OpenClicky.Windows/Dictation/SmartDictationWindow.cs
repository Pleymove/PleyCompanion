// La fenêtre « Dictée intelligente » : le mode de dictée, l'aperçu avant insertion, les applications
// en copie seule, la langue de traduction, la conservation de l'historique, les consignes
// personnalisées et les raccourcis. Construite en code sur les ressources Pley.* (graphite et
// violet, couleurs système en contraste élevé, aucune animation quand elles sont réduites), comme
// la fenêtre des liens rapides. Les choix par puces s'appliquent tout de suite ; les champs de
// texte au bouton « Enregistrer ». Effacer l'historique demande un second clic.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Dictation.Smart;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Dictation;

internal sealed class SmartDictationWindow : Window
{
    private readonly SmartDictationModule module;
    private readonly Func<DictationTakeController?> controller;
    private readonly Preferences preferences;
    private readonly IDisposable appearanceObservation;
    private readonly WrapPanel modeChips = new();
    private readonly TextBlock modeDescription;
    private readonly TextBlock privacyLine;
    private readonly WrapPanel previewChips = new();
    private readonly WrapPanel languageChips = new();
    private readonly WrapPanel retentionChips = new();
    private readonly WrapPanel promptChips = new();
    private readonly TextBox copyOnlyBox;
    private readonly TextBox promptBox;
    private readonly TextBlock promptState;
    private readonly StackPanel hotkeyRows = new();
    private readonly Dictionary<string, (TextBox Box, TextBlock Problem)> hotkeyBoxes = new(StringComparer.Ordinal);
    private readonly Button clearHistoryButton;
    private readonly TextBlock status;
    private readonly DispatcherTimer clearConfirmation = new() { Interval = TimeSpan.FromSeconds(4) };
    private string selectedPromptKey = DictationModes.CustomizablePromptKeys[0];
    /// <summary>Les consignes modifiées dans la fenêtre et pas encore enregistrées.</summary>
    private readonly Dictionary<string, string> promptDrafts = new(StringComparer.Ordinal);
    private bool confirmingClear;
    private bool loadingPrompt;
    /// <summary>Le fournisseur des retouches, lu une fois à l'ouverture (il dépend des clés enregistrées).</summary>
    private readonly Lazy<string?> providerName = new(() => DictationEngineResolver.MakePolisher()?.DisplayName);

    public SmartDictationWindow(SmartDictationModule module, Func<DictationTakeController?> controller, Preferences preferences)
    {
        this.module = module;
        this.controller = controller;
        this.preferences = preferences;

        Title = "Dictée intelligente · PleyCompanion";
        Width = 760;
        Height = 720;
        MinWidth = 600;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(SmartDictationWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        FontSize = (double)FindResource("Pley.Type.Body");

        // En-tête.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("dictée intelligente", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("La reconnaissance reste sur votre PC. Seules les retouches par l’IA passent par le fournisseur que vous avez choisi."));
        header.Children.Add(titles);
        var close = new Button { Content = Glyph("", 12), Style = (Style)FindResource("Pley.QuietButton"), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(close, "Fermer");
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        var content = new StackPanel { Margin = new Thickness(22, 6, 22, 22) };

        // Mode.
        modeDescription = Caption("");
        modeDescription.TextWrapping = TextWrapping.Wrap;
        modeDescription.Margin = new Thickness(0, 8, 0, 0);
        privacyLine = Caption("");
        privacyLine.TextWrapping = TextWrapping.Wrap;
        privacyLine.Margin = new Thickness(0, 4, 0, 0);
        content.Children.Add(Section("Mode de dictée", "Aussi depuis le menu (Ctrl + Alt + Maj + D), le raccourci « mode suivant » ou Alt + Espace.", modeChips, modeDescription, privacyLine));

        // Insertion.
        copyOnlyBox = Input("Applications en copie seule");
        content.Children.Add(Section("Insertion", null,
            Labeled("Aperçu avant insertion", previewChips, "Le texte attend dans la bulle de dictée ; « Coller » l’insère. Sans aperçu, il est inséré tout de suite, et le presse-papiers d’avant est remis."),
            Labeled("Applications en copie seule", copyOnlyBox, "Noms de processus séparés par des virgules (par exemple Teams.exe). Le texte y est copié au lieu d’être collé ; collez-le avec Ctrl + V.")));

        // Traduction.
        content.Children.Add(Section("Traduction", "La langue de « Traduire la sélection ».", languageChips));

        // Historique.
        clearHistoryButton = new Button { Content = new TextBlock { Text = "Effacer tout l’historique" }, Style = (Style)FindResource("Pley.QuietButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        clearHistoryButton.SetResourceReference(ForegroundProperty, "Pley.Text.Secondary");
        clearHistoryButton.Click += (_, _) => ClearHistory();
        clearConfirmation.Tick += (_, _) => { clearConfirmation.Stop(); confirmingClear = false; PaintClear(); };
        content.Children.Add(Section("Historique des dictées", "Combien de temps garder les dictées sur ce PC. Les dictées épinglées restent. Le mode incognito (Confidentialité) n’écrit rien.", retentionChips, clearHistoryButton));

        // Consignes.
        promptBox = Input("Consigne");
        promptBox.AcceptsReturn = true;
        promptBox.TextWrapping = TextWrapping.Wrap;
        promptBox.MinHeight = 90;
        promptBox.MaxLength = SmartDictationPreferences.MaximumPromptLength;
        promptBox.TextChanged += (_, _) =>
        {
            if (loadingPrompt) return;
            promptDrafts[selectedPromptKey] = promptBox.Text;
            PaintPromptState();
        };
        promptState = Caption("");
        promptState.Margin = new Thickness(0, 6, 0, 0);
        var resetPrompt = new Button { Content = new TextBlock { Text = "Rétablir la consigne par défaut" }, Style = (Style)FindResource("Pley.QuietButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        resetPrompt.Click += (_, _) =>
        {
            promptDrafts[selectedPromptKey] = "";
            LoadPrompt();
        };
        content.Children.Add(Section("Consignes personnalisées", "Ce que l’IA doit faire pour chaque mode et chaque transformation. Dans « Traduire », {langue} est remplacé par la langue choisie.", promptChips, promptBox, promptState, resetPrompt));

        // Raccourcis.
        content.Children.Add(Section("Raccourcis", "Par exemple Ctrl+Alt+Maj+R. Laisse vide pour désactiver. Évite Ctrl+Alt seul : c’est AltGr sur un clavier français.", hotkeyRows));

        var scroller = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        // Pied : état et Enregistrer.
        status = Caption("");
        status.TextWrapping = TextWrapping.Wrap;
        status.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var save = new Button { Content = new TextBlock { Text = "Enregistrer", Margin = new Thickness(6, 0, 6, 0) }, Style = (Style)FindResource("Pley.QuietButton"), IsDefault = true };
        save.SetResourceReference(BackgroundProperty, "Pley.Selection");
        save.SetResourceReference(ForegroundProperty, "Pley.SelectedText");
        save.Click += (_, _) => SaveTexts();
        var footer = new Grid { Margin = new Thickness(22, 10, 22, 16) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(status);
        Grid.SetColumn(save, 1);
        footer.Children.Add(save);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(scroller);
        Content = root;

        LoadTexts();
        PaintAll();
        if (module.Store.LoadProblem is { } problem) status.Text = problem;
        module.Store.Changed += OnStoreChanged;
        module.HotkeysChanged += OnHotkeysChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        Closed += (_, _) =>
        {
            module.Store.Changed -= OnStoreChanged;
            module.HotkeysChanged -= OnHotkeysChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            clearConfirmation.Stop();
        };
        ApplyAppearance();
    }

    private SmartDictationPreferences Current => module.Store.Current;

    private void OnStoreChanged(SmartDictationPreferences _) => Dispatcher.InvokeAsync(PaintAll);

    private void OnHotkeysChanged() => Dispatcher.InvokeAsync(PaintHotkeyProblems);

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
        PaintAll();
    }

    // MARK: painting

    private void PaintAll()
    {
        var preferences = Current;
        var mode = preferences.Mode;
        Chips(modeChips, DictationModes.All.Select(choice => (choice.Id(), choice.Label())), mode.Id(),
            id => Update(current => current with { ModeId = id }, $"Mode « {DictationModes.ModeFromId(id).Label()} » choisi."));
        modeDescription.Text = mode.Description();
        privacyLine.Text = PrivacySentence(mode);
        Chips(previewChips, [("off", "Désactivé"), ("on", "Activé")], preferences.PreviewBeforeInsert ? "on" : "off",
            id => Update(current => current with { PreviewBeforeInsert = id == "on" }, id == "on" ? "Aperçu activé." : "Aperçu désactivé."));
        Chips(languageChips, DictationModes.TranslationLanguages.Select(language => (language.Code, language.Name)), preferences.TranslateTo,
            code => Update(current => current with { TranslateTo = code }, $"Traduction en {DictationModes.Language(code).Name}."));
        var retention = DictationSettings.Shared.HistoryRetentionDays;
        Chips(retentionChips, WithCurrent(retention).Select(days => (days.ToString(System.Globalization.CultureInfo.InvariantCulture), HistoryRetention.Label(days))),
            retention.ToString(System.Globalization.CultureInfo.InvariantCulture),
            id =>
            {
                var days = int.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
                DictationSettings.Shared.HistoryRetentionDays = days;
                status.Text = days == 0 ? "Historique conservé sans limite." : $"Historique conservé {HistoryRetention.Label(days)} : les dictées plus anciennes sont effacées.";
                PaintAll();
            });
        Chips(promptChips, DictationModes.CustomizablePromptKeys.Select(key => (key, DictationModes.PromptLabel(key) + (IsCustomized(key) ? " •" : ""))), selectedPromptKey,
            key =>
            {
                selectedPromptKey = key;
                LoadPrompt();
                PaintAll();
            });
        PaintPromptState();
        PaintClear();
        PaintHotkeyProblems();
    }

    /// <summary>Les durées proposées, plus une valeur posée ailleurs (bibliothèque de données, fichier) pour qu'elle reste visible.</summary>
    private static IEnumerable<int> WithCurrent(int current) =>
        HistoryRetention.Choices.Contains(current) ? HistoryRetention.Choices : HistoryRetention.Choices.Append(current).Order();

    private string PrivacySentence(DictationModeKind mode)
    {
        if (!mode.NeedsModel())
        {
            return mode == DictationModeKind.Raw
                ? "Rien ne quitte le PC."
                : "Comme avant : l’IA n’intervient que si « Nettoyer mes mots avec l’IA » est activé et que le style de l’application le demande.";
        }
        var settings = DictationSettings.Shared;
        if (!DictationEngineResolver.WantsModelPolish(settings))
        {
            return "« Nettoyer mes mots avec l’IA » est désactivé : rien n’est envoyé, la dictée reçoit seulement une correction locale (hésitations et majuscules).";
        }
        var provider = providerName.Value;
        return provider is null
            ? "Aucun fournisseur IA n’est configuré : la dictée reçoit seulement une correction locale."
            : $"Service distant : le texte dicté est envoyé à {provider} pour être réécrit. L’audio reste sur le PC.";
    }

    private bool IsCustomized(string key) =>
        promptDrafts.TryGetValue(key, out var draft) ? draft.Trim().Length > 0 && draft.Trim() != DictationModes.DefaultPrompt(key) : Current.IsCustomized(key);

    private void PaintPromptState() =>
        promptState.Text = IsCustomized(selectedPromptKey) ? "Consigne personnalisée." : "Consigne par défaut.";

    private void PaintClear()
    {
        ((TextBlock)clearHistoryButton.Content).Text = confirmingClear ? "Confirmer : effacer toutes les dictées" : "Effacer tout l’historique";
        clearHistoryButton.SetResourceReference(ForegroundProperty, confirmingClear ? "Pley.Accent" : "Pley.Text.Secondary");
    }

    private void PaintHotkeyProblems()
    {
        foreach (var (action, (_, problem)) in hotkeyBoxes)
        {
            var text = module.HotkeyProblems.TryGetValue(action, out var message) ? message : "";
            problem.Text = text;
            problem.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // MARK: loading and saving

    private void LoadTexts()
    {
        copyOnlyBox.Text = string.Join(", ", Current.CopyOnlyApps);
        LoadPrompt();
        hotkeyRows.Children.Clear();
        hotkeyBoxes.Clear();
        var resolved = SmartHotkeys.Resolve(Current.Hotkeys);
        foreach (var action in SmartHotkeys.Actions)
        {
            var box = Input(SmartHotkeys.Label(action));
            box.Width = 220;
            box.Text = Current.Hotkeys.TryGetValue(action, out var custom) ? custom : SmartHotkeys.Defaults[action];
            if (resolved[action] is null && box.Text.Length > 0) box.Text = "";
            var problem = Caption("");
            problem.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
            problem.Visibility = Visibility.Collapsed;
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(Text(SmartHotkeys.Label(action), 13, "Pley.Text"));
            label.Children.Add(problem);
            row.Children.Add(label);
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            hotkeyRows.Children.Add(row);
            hotkeyBoxes[action] = (box, problem);
        }
    }

    private void LoadPrompt()
    {
        loadingPrompt = true;
        promptBox.Text = promptDrafts.TryGetValue(selectedPromptKey, out var draft) && draft.Trim().Length > 0
            ? draft
            : Current.Prompt(selectedPromptKey);
        loadingPrompt = false;
        AutomationProperties.SetName(promptBox, $"Consigne : {DictationModes.PromptLabel(selectedPromptKey)}");
        PaintPromptState();
    }

    private void SaveTexts()
    {
        var hotkeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var refused = new List<string>();
        foreach (var (action, (box, _)) in hotkeyBoxes)
        {
            var text = box.Text.Trim();
            if (text.Length == 0) hotkeys[action] = "";
            else if (HotkeyGesture.TryParse(text, out var gesture)) hotkeys[action] = gesture.Stored;
            else refused.Add(SmartHotkeys.Label(action));
        }
        if (refused.Count > 0)
        {
            status.Text = $"Raccourci illisible pour : {string.Join(", ", refused)}. Exemple : Ctrl+Alt+Maj+R (au moins Ctrl, Alt ou Win, puis une lettre, un chiffre, Espace ou F1 à F12).";
            return;
        }
        var apps = copyOnlyBox.Text.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var prompts = new Dictionary<string, string>(Current.PromptOverrides, StringComparer.Ordinal);
        foreach (var (key, draft) in promptDrafts)
        {
            var trimmed = draft.Trim();
            // Une consigne identique à celle par défaut n'est pas « personnalisée » : elle suivra les améliorations futures.
            if (trimmed.Length == 0 || trimmed == DictationModes.DefaultPrompt(key)) prompts.Remove(key);
            else prompts[key] = trimmed;
        }
        var saved = module.Store.Update(current => current with { Hotkeys = hotkeys, CopyOnlyApps = apps, PromptOverrides = prompts });
        promptDrafts.Clear();
        LoadTexts();
        PaintAll();
        status.Text = saved ? "Enregistré." : "Les réglages s’appliquent, mais le fichier n’a pas pu être écrit (disque plein ou dossier protégé).";
    }

    private void Update(Func<SmartDictationPreferences, SmartDictationPreferences> change, string confirmation)
    {
        var saved = module.Store.Update(change);
        status.Text = saved ? confirmation : "Le réglage s’applique, mais le fichier n’a pas pu être écrit.";
    }

    private void ClearHistory()
    {
        if (!confirmingClear)
        {
            confirmingClear = true;
            clearConfirmation.Start();
            PaintClear();
            status.Text = "Cliquez encore pour effacer toutes les dictées, épinglées comprises. C’est définitif.";
            return;
        }
        confirmingClear = false;
        clearConfirmation.Stop();
        PaintClear();
        if (controller() is not { TakeStore: { } store } dictation)
        {
            status.Text = "L’historique n’est pas disponible (fichier inaccessible).";
            return;
        }
        try
        {
            store.DeleteAll();
            dictation.HistoryDidChange();
            status.Text = "Historique effacé.";
        }
        catch (TakeStoreException)
        {
            status.Text = "L’historique n’a pas pu être effacé (fichier verrouillé ou abîmé).";
        }
    }

    // MARK: building blocks

    private void Chips(WrapPanel panel, IEnumerable<(string Id, string Label)> choices, string selected, Action<string> choose)
    {
        panel.Children.Clear();
        foreach (var (id, label) in choices)
        {
            var chip = new Button
            {
                Content = new TextBlock { Text = label },
                Style = (Style)FindResource("Pley.QuietButton"),
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(12, 6, 12, 6),
                BorderThickness = new Thickness(1),
                Tag = id,
            };
            var isSelected = id == selected;
            chip.SetResourceReference(BackgroundProperty, isSelected ? "Pley.Selection" : "Pley.Surface");
            chip.SetResourceReference(BorderBrushProperty, isSelected ? "Pley.Border.Selected" : "Pley.Border");
            chip.SetResourceReference(ForegroundProperty, isSelected ? "Pley.SelectedText" : "Pley.Text.Secondary");
            AutomationProperties.SetName(chip, label.TrimEnd(' ', '•'));
            AutomationProperties.SetItemStatus(chip, isSelected ? "sélectionné" : "");
            chip.Click += (_, _) => choose(id);
            panel.Children.Add(chip);
        }
    }

    private Border Section(string title, string? help, params UIElement[] children)
    {
        var stack = new StackPanel();
        var heading = Text(title, 15, "Pley.Text", FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 0, 0, help is null ? 10 : 4);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        stack.Children.Add(heading);
        if (help is not null)
        {
            var helpText = Caption(help);
            helpText.TextWrapping = TextWrapping.Wrap;
            helpText.Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(helpText);
        }
        foreach (var child in children) stack.Children.Add(child);
        var card = new Border { Child = stack, Padding = new Thickness(16, 14, 16, 12), Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(1) };
        card.CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control");
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        card.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        return card;
    }

    private StackPanel Labeled(string label, FrameworkElement input, string help)
    {
        var field = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        var title = Text(label, 13, "Pley.Text", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 6);
        field.Children.Add(title);
        field.Children.Add(input);
        if (input is TextBox box) AutomationProperties.SetLabeledBy(box, title);
        var helpText = Caption(help);
        helpText.TextWrapping = TextWrapping.Wrap;
        helpText.Margin = new Thickness(0, 5, 0, 0);
        field.Children.Add(helpText);
        return field;
    }

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption") };

    private TextBlock Glyph(string glyph, double size)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        return block;
    }

    private TextBox Input(string automationName)
    {
        var template = new ControlTemplate(typeof(TextBox));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        chrome.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        chrome.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(FocusableProperty, false);
        chrome.AppendChild(host);
        template.VisualTree = chrome;
        var focused = new Trigger { Property = IsKeyboardFocusWithinProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var box = new TextBox { Template = template, Padding = new Thickness(9, 7, 9, 7), Background = Brushes.Transparent, FontSize = 14 };
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Selection");
        AutomationProperties.SetName(box, automationName);
        return box;
    }
}
