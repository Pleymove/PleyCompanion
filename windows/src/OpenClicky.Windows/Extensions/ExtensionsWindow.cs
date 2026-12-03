// « Extensions » : the management window. The list on the left (built-in first, then local ones), the selected
// extension on the right: what it does, its version, its permissions (sensitive ones in the accent colour), its
// commands, its settings, its errors, and the switch. Turning a local extension on shows its permissions and asks a
// second click (« Autoriser et activer »), like deleting a quicklink: no modal dialog.
// Built in code on the Pley.* resources, like the quicklinks manager; high contrast and reduced motion respected.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Extensions;

internal sealed class ExtensionsWindow : Window
{
    private readonly ExtensionHost host;
    private readonly Preferences preferences;
    private readonly Action openFolder;
    private readonly IDisposable appearanceObservation;
    private readonly ListBox list;
    private readonly StackPanel details;
    private readonly TextBlock status;
    private readonly DispatcherTimer confirmTimer;

    private string? selectedId;
    private bool confirmingEnable;
    private bool refreshing;

    public ExtensionsWindow(ExtensionHost host, Preferences preferences, Action openFolder)
    {
        this.host = host;
        this.preferences = preferences;
        this.openFolder = openFolder;

        Title = "Extensions · PleyCompanion";
        Width = 860;
        Height = 600;
        MinWidth = 680;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(ExtensionsWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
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

        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("extensions", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("Ce que PleyCompanion ajoute à Alt + Espace et aux routines. Rien n’est téléchargé : une extension locale est un simple fichier que vous ajoutez vous-même."));
        ((TextBlock)titles.Children[1]).TextWrapping = TextWrapping.Wrap;
        header.Children.Add(titles);
        var close = QuietButton(Glyph("", 12), "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            ItemContainerStyle = RowStyle(),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 10),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Extensions");
        list.SelectionChanged += (_, _) =>
        {
            if (refreshing || list.SelectedItem is not ListBoxItem { Tag: string id }) return;
            selectedId = id;
            confirmingEnable = false;
            ShowDetails();
        };
        var folderButton = QuietButton(new TextBlock { Text = "Ouvrir le dossier des extensions" }, "Ouvrir le dossier des extensions locales");
        folderButton.HorizontalAlignment = HorizontalAlignment.Left;
        folderButton.Click += (_, _) => openFolder();
        var reloadButton = QuietButton(new TextBlock { Text = "Recharger" }, "Relire les extensions locales");
        reloadButton.HorizontalAlignment = HorizontalAlignment.Left;
        reloadButton.Click += async (_, _) =>
        {
            status.Text = "Lecture des extensions locales…";
            try
            {
                await Task.Run(() => host.LoadLocal(ExtensionsModule.LocalDirectory));
                status.Text = "Extensions locales relues.";
            }
            catch (Exception error)
            {
                AppLog.Write($"extensions: reload failed: {error.GetType().Name}");
                status.Text = "Les extensions locales n’ont pas pu être relues.";
            }
        };
        var leftButtons = new StackPanel();
        leftButtons.Children.Add(folderButton);
        leftButtons.Children.Add(reloadButton);
        var left = new DockPanel { Margin = new Thickness(22, 16, 12, 0) };
        DockPanel.SetDock(leftButtons, Dock.Bottom);
        left.Children.Add(leftButtons);
        left.Children.Add(list);

        details = new StackPanel();
        var scroller = new ScrollViewer
        {
            Content = details,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(22, 16, 22, 16),
            Focusable = false,
        };
        var card = new Border
        {
            Child = scroller,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
            Margin = new Thickness(0, 16, 22, 0),
        };
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        card.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(left);
        Grid.SetColumn(card, 1);
        body.Children.Add(card);

        status = Caption("");
        status.Margin = new Thickness(22, 10, 22, 14);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(status);
        root.Children.Add(body);
        var frame = new Border
        {
            Child = root,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        Content = frame;

        confirmTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(6) };
        confirmTimer.Tick += (_, _) => { confirmTimer.Stop(); confirmingEnable = false; ShowDetails(); };

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        host.Changed += OnHostChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            host.Changed -= OnHostChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            confirmTimer.Stop();
        };

        ApplyAppearance();
        RefreshList();
    }

    internal void Present()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // MARK: For the probe (ExtensionsSmoke)

    internal FrameworkElement Frame => (FrameworkElement)Content;

    internal int ListedCount => list.Items.OfType<ListBoxItem>().Count(item => item.Tag is string);

    internal void SelectExtension(string id)
    {
        selectedId = id;
        confirmingEnable = false;
        RefreshList();
    }

    /// <summary>Clicks the on/off button as a person would; returns its label before the click.</summary>
    internal string PressSwitch()
    {
        var button = details.Children.OfType<Button>().LastOrDefault();
        if (button is null) return "";
        var label = AutomationProperties.GetName(button);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return label;
    }

    internal string StatusText => status.Text;

    /// <summary>The question before a sensitive action asked by a local extension (on the UI thread).</summary>
    internal static bool AskSensitive(ActionDefinition action, string description, Window? owner = null)
    {
        var text = $"{description}\n\nCette action est sensible. L’autoriser cette fois-ci ?";
        var caption = $"{action.Title} · PleyCompanion";
        // Owned by the routine's window (topmost), so the question is never hidden behind it.
        return (owner is { IsLoaded: true }
            ? MessageBox.Show(owner, text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)) == MessageBoxResult.Yes;
    }

    private void OnHostChanged() => Dispatcher.InvokeAsync(RefreshList);

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    private void RefreshList()
    {
        refreshing = true;
        try
        {
            list.Items.Clear();
            string? lastGroup = null;
            foreach (var info in host.Extensions)
            {
                var group = info.IsBuiltIn ? "Intégrées" : "Locales";
                if (group != lastGroup)
                {
                    var heading = Caption(group.ToUpperInvariant());
                    heading.Margin = new Thickness(10, lastGroup is null ? 0 : 12, 0, 4);
                    list.Items.Add(new ListBoxItem { Content = heading, IsEnabled = false, Focusable = false });
                    lastGroup = group;
                }
                var row = new DockPanel();
                var glyph = Glyph(info.Manifest?.Glyph ?? ExtensionManifestReader.DefaultGlyph, 15);
                glyph.Width = 26;
                glyph.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(glyph, Dock.Left);
                row.Children.Add(glyph);
                var texts = new StackPanel();
                texts.Children.Add(Text(info.Name, 14, "Pley.Text", FontWeights.SemiBold));
                var state = Caption(info.StatusText);
                if (info.Status is not (ExtensionStatus.Enabled or ExtensionStatus.Disabled)) state.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
                texts.Children.Add(state);
                row.Children.Add(texts);
                var item = new ListBoxItem { Content = row, Tag = info.Id };
                AutomationProperties.SetName(item, $"{info.Name}, {info.StatusText}");
                list.Items.Add(item);
            }
            if (host.Extensions.All(e => e.IsBuiltIn))
            {
                var empty = Caption("Aucune extension locale. Ajoutez un dossier contenant un fichier extension.json (voir le guide des extensions).");
                empty.TextWrapping = TextWrapping.Wrap;
                empty.Margin = new Thickness(10, 12, 4, 0);
                list.Items.Add(new ListBoxItem { Content = empty, IsEnabled = false, Focusable = false });
            }
            selectedId ??= host.Extensions.FirstOrDefault()?.Id;
            list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == selectedId);
        }
        finally { refreshing = false; }
        ShowDetails();
    }

    private void ShowDetails()
    {
        details.Children.Clear();
        if (selectedId is null || host.Find(selectedId) is not { } info) return;
        var manifest = info.Manifest;

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        var glyph = Glyph(manifest?.Glyph ?? ExtensionManifestReader.DefaultGlyph, 22);
        glyph.Margin = new Thickness(0, 0, 12, 0);
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        title.Children.Add(glyph);
        title.Children.Add(Text(info.Name, 20, "Pley.Text", FontWeights.SemiBold));
        details.Children.Add(title);
        var facts = new List<string> { info.IsBuiltIn ? "Intégrée à PleyCompanion" : "Extension locale" };
        if (manifest is not null)
        {
            facts.Add($"version {manifest.Version}");
            if (manifest.Author.Length > 0) facts.Add($"par {manifest.Author}");
        }
        var factLine = Caption(string.Join(" · ", facts));
        factLine.Margin = new Thickness(0, 6, 0, 0);
        details.Children.Add(factLine);
        if (manifest is { Description.Length: > 0 }) details.Children.Add(Paragraph(manifest.Description, 12));

        details.Children.Add(Section("État"));
        var stateLine = Paragraph(info.StatusText, 0);
        details.Children.Add(stateLine);
        if (info.LastError is { } lastError) details.Children.Add(Paragraph($"Dernière erreur : {lastError}", 4, accent: true));
        if (info.SlowCalls > 0) details.Children.Add(Paragraph($"Recherches lentes cette session : {info.SlowCalls}", 4));
        foreach (var error in info.Errors) details.Children.Add(Paragraph("• " + error, 4, accent: true));
        if (manifest is not null) details.Children.Add(SwitchButton(info));

        if (manifest is not null)
        {
            details.Children.Add(Section("Permissions"));
            if (manifest.Permissions.Count == 0) details.Children.Add(Paragraph("Aucune.", 0));
            foreach (var permission in manifest.Permissions)
            {
                var pending = info.PendingPermissions.Contains(permission) ? " (à approuver)" : "";
                details.Children.Add(Paragraph($"{(permission.IsSensitive() ? "⚠ " : "• ")}{permission.Label()}{pending}", 2, accent: permission.IsSensitive()));
            }

            if (manifest.Commands.Count > 0)
            {
                details.Children.Add(Section("Commandes"));
                foreach (var command in manifest.Commands)
                {
                    var keywords = command.Keywords.Count > 0 ? $"  ·  mot-clé : {string.Join(", ", command.Keywords)}" : "";
                    details.Children.Add(Paragraph($"• {command.Title}{keywords}", 2));
                }
            }

            if (manifest.Settings.Count > 0)
            {
                details.Children.Add(Section("Réglages"));
                foreach (var setting in manifest.Settings) details.Children.Add(SettingRow(info.Id, setting));
            }
        }
        if (info.Folder is { } folder) details.Children.Add(Paragraph($"Dossier : {folder}", 16));
    }

    private Button SwitchButton(ExtensionInfo info)
    {
        var active = info.Status == ExtensionStatus.Enabled;
        var canEnable = info.Status is ExtensionStatus.Disabled or ExtensionStatus.Suspended or ExtensionStatus.NeedsApproval;
        var label = active ? "Désactiver" : confirmingEnable && !info.IsBuiltIn ? "Autoriser ces permissions et activer" : "Activer";
        var button = AccentButton(active ? "" : "", label);
        button.Margin = new Thickness(0, 12, 0, 0);
        button.IsEnabled = active || canEnable;
        button.Click += (_, _) =>
        {
            if (active)
            {
                host.Disable(info.Id);
                status.Text = $"« {info.Name} » est désactivée.";
                return;
            }
            if (!info.IsBuiltIn && !confirmingEnable && info.Manifest!.Permissions.Count > 0)
            {
                confirmingEnable = true;
                confirmTimer.Start();
                status.Text = "Relis les permissions ci-dessous, puis confirme.";
                ShowDetails();
                return;
            }
            confirmingEnable = false;
            confirmTimer.Stop();
            status.Text = host.Enable(info.Id) ? $"« {info.Name} » est activée." : $"« {info.Name} » ne peut pas être activée.";
        };
        return button;
    }

    private FrameworkElement SettingRow(string id, ExtensionSetting setting)
    {
        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(Text(setting.Label, 13, "Pley.Text"));
        var value = host.Setting(id, setting.Key);
        switch (setting.Kind)
        {
            case ExtensionSettingKind.Toggle:
            {
                var box = new CheckBox { Content = "Activé", IsChecked = value == "true", Margin = new Thickness(0, 4, 0, 0) };
                box.SetResourceReference(ForegroundProperty, "Pley.Text");
                box.Click += (_, _) => host.SetSetting(id, setting.Key, box.IsChecked == true ? "true" : "false");
                AutomationProperties.SetName(box, setting.Label);
                row.Children.Add(box);
                break;
            }
            case ExtensionSettingKind.Choice:
            {
                var combo = new ComboBox { ItemsSource = setting.Choices, SelectedItem = value, Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
                combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string chosen) host.SetSetting(id, setting.Key, chosen); };
                AutomationProperties.SetName(combo, setting.Label);
                row.Children.Add(combo);
                break;
            }
            default:
            {
                var box = new TextBox { Text = value, MaxLength = 500, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
                box.SetResourceReference(BackgroundProperty, "Pley.Surface");
                box.SetResourceReference(ForegroundProperty, "Pley.Text");
                box.SetResourceReference(BorderBrushProperty, "Pley.Border");
                box.LostKeyboardFocus += (_, _) => { if (!host.SetSetting(id, setting.Key, box.Text)) status.Text = $"Valeur refusée pour « {setting.Label} »."; };
                AutomationProperties.SetName(box, setting.Label);
                row.Children.Add(box);
                break;
            }
        }
        return row;
    }

    // MARK: Building blocks (same look as the quicklinks manager)

    private TextBlock Section(string text)
    {
        var block = Text(text, 13, "Pley.Text", FontWeights.SemiBold);
        block.Margin = new Thickness(0, 18, 0, 4);
        return block;
    }

    private TextBlock Paragraph(string text, double top, bool accent = false)
    {
        var block = Caption(text);
        block.TextWrapping = TextWrapping.Wrap;
        block.Margin = new Thickness(0, top, 0, 0);
        if (accent) block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        return block;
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

    private Button QuietButton(object content, string automationName)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("Pley.QuietButton") };
        AutomationProperties.SetName(button, automationName);
        return button;
    }

    private Button AccentButton(string glyph, string label)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 8, 0);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "Chrome"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Chrome"));
        template.Triggers.Add(disabled);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var button = new Button { Content = content, Template = template, Cursor = Cursors.Hand, Padding = new Thickness(14, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(BackgroundProperty, "Pley.Accent");
        button.SetResourceReference(BorderBrushProperty, "Pley.Accent");
        button.SetResourceReference(ForegroundProperty, "Pley.Surface");
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static Style RowStyle()
    {
        var template = new ControlTemplate(typeof(ListBoxItem));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        chrome.SetValue(Border.PaddingProperty, new Thickness(10, 8, 10, 8));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 2));
        chrome.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = chrome;
        var hover = new MultiTrigger();
        hover.Conditions.Add(new System.Windows.Condition(IsMouseOverProperty, true));
        hover.Conditions.Add(new System.Windows.Condition(IsEnabledProperty, true));
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Hover"), "Chrome"));
        template.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Selection"), "Chrome"));
        template.Triggers.Add(selected);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }
}
