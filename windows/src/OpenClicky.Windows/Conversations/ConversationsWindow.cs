// The conversation history (Mission 2, 2 December 2026): search on the left, the chosen conversation on the right, with
// Reprendre, Garder dans Pley Notes, Copier and Supprimer; Nouvelle conversation, the history switch (off by default)
// and the last latency measure at the top. Built in code on the Pley.* resources like the quicklinks manager. Deleting
// asks for a second click on the same button; nothing here sends anything anywhere.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Dictation;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Conversations;

internal sealed class ConversationsWindow : Window
{
    private readonly CompanionManager companion;
    private readonly ConversationStore store;
    private readonly Preferences preferences;
    private readonly Action<string> copy;
    private readonly IDisposable appearanceObservation;
    private readonly TextBox search;
    private readonly ListBox list;
    private readonly TextBlock empty;
    private readonly TextBlock detailTitle;
    private readonly TextBlock detailFacts;
    private readonly TextBox detail;
    private readonly Button resumeButton;
    private readonly Button keepButton;
    private readonly Button copyButton;
    private readonly Button deleteButton;
    private readonly Button clearAllButton;
    private readonly CheckBox historySwitch;
    private readonly TextBlock status;
    private readonly DispatcherTimer confirmTimer;
    private string? selectedId;
    private bool confirmingDelete;
    private bool confirmingClearAll;
    private bool refreshing;

    public ConversationsWindow(CompanionManager companion, ConversationStore store, Preferences preferences, Action<string> copy)
    {
        this.companion = companion;
        this.store = store;
        this.preferences = preferences;
        this.copy = copy;

        Title = "Conversations · PleyCompanion";
        Width = 900;
        Height = 600;
        MinWidth = 700;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(ConversationsWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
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

        // Header.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("conversations", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("Vos échanges avec l’assistant, gardés uniquement sur ce PC quand l’historique est activé."));
        header.Children.Add(titles);
        var close = Quiet("", "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        // Toolbar.
        var newButton = Quiet("", "Nouvelle conversation", showLabel: true);
        newButton.Click += (_, _) =>
        {
            companion.StartNewConversation();
            status.Text = "Nouvelle conversation : l’assistant repart de zéro.";
        };
        historySwitch = new CheckBox
        {
            Content = "Garder l’historique sur ce PC",
            IsChecked = ConversationHistoryChoice.CurrentIsOn(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0),
        };
        historySwitch.SetResourceReference(ForegroundProperty, "Pley.Text");
        historySwitch.Click += (_, _) =>
        {
            var on = historySwitch.IsChecked == true;
            OpenClickyConfiguration.Update(shell => shell.ConversationHistory = on ? "on" : null);
            status.Text = on ? "Les prochains échanges seront gardés sur ce PC." : "Les prochains échanges ne seront plus gardés. Les conversations déjà gardées restent jusqu’à leur suppression.";
        };
        clearAllButton = Quiet("", "Tout effacer", showLabel: true);
        clearAllButton.Click += (_, _) => AskClearAll();
        var toolbar = new DockPanel { Margin = new Thickness(22, 12, 22, 0), LastChildFill = false };
        toolbar.Children.Add(newButton);
        toolbar.Children.Add(historySwitch);
        DockPanel.SetDock(clearAllButton, Dock.Right);
        toolbar.Children.Add(clearAllButton);

        // Left: search and list.
        search = Input("Rechercher dans les conversations");
        var hint = Hint("Rechercher…", search);
        search.TextChanged += (_, _) => Refresh();
        list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 10),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Conversations gardées");
        list.SelectionChanged += (_, _) => { if (!refreshing && list.SelectedItem is ListBoxItem { Tag: string id }) Show(id); };
        list.MouseDoubleClick += (_, _) => Resume();
        empty = Caption("");
        empty.TextWrapping = TextWrapping.Wrap;
        empty.Margin = new Thickness(4, 14, 4, 0);
        var searchBox = new Grid();
        searchBox.Children.Add(search);
        searchBox.Children.Add(hint);
        var left = new DockPanel { Margin = new Thickness(22, 14, 12, 0) };
        DockPanel.SetDock(searchBox, Dock.Top);
        DockPanel.SetDock(empty, Dock.Top);
        left.Children.Add(searchBox);
        left.Children.Add(empty);
        left.Children.Add(list);

        // Right: the conversation.
        detailTitle = Text("", 15, "Pley.Text", FontWeights.SemiBold);
        detailTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        detailFacts = Caption("");
        detail = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 10, 0, 10),
            Background = Brushes.Transparent,
        };
        detail.SetResourceReference(ForegroundProperty, "Pley.Text");
        detail.SetResourceReference(BorderBrushProperty, "Pley.Border");
        AutomationProperties.SetName(detail, "Contenu de la conversation");
        resumeButton = Quiet("", "Reprendre", showLabel: true);
        resumeButton.Click += (_, _) => Resume();
        keepButton = Quiet("", "Garder dans Pley Notes", showLabel: true);
        keepButton.Click += (_, _) =>
        {
            if (selectedId is { } id && companion.KeepConversationInNotes(id)) status.Text = "Conversation gardée dans Pley Notes.";
        };
        copyButton = Quiet("", "Copier", showLabel: true);
        copyButton.Click += (_, _) =>
        {
            if (selectedId is { } id && store.Get(id) is { } conversation)
            {
                copy(ConversationExport.Markdown(conversation));
                status.Text = "Conversation copiée en Markdown.";
            }
        };
        deleteButton = Quiet("", "Supprimer", showLabel: true);
        deleteButton.Click += (_, _) => AskDelete();
        var actions = new WrapPanel();
        foreach (var button in new[] { resumeButton, keepButton, copyButton, deleteButton })
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            actions.Children.Add(button);
        }
        var right = new DockPanel { Margin = new Thickness(12, 14, 22, 0) };
        DockPanel.SetDock(detailTitle, Dock.Top);
        DockPanel.SetDock(detailFacts, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        right.Children.Add(detailTitle);
        right.Children.Add(detailFacts);
        right.Children.Add(actions);
        right.Children.Add(detail);

        status = Caption("");
        status.Margin = new Thickness(22, 4, 22, 14);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(toolbar);
        root.Children.Add(status);
        root.Children.Add(body);
        Content = root;

        confirmTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        confirmTimer.Tick += (_, _) =>
        {
            confirmTimer.Stop();
            confirmingDelete = false;
            confirmingClearAll = false;
            PaintConfirmations();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); e.Handled = true; }
        };
        store.Changed += OnStoreChanged;
        companion.ConversationChanged += OnStoreChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            companion.ConversationChanged -= OnStoreChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            confirmTimer.Stop();
        };
        ApplyAppearance();
        Refresh();
        ShowLatency();
        Loaded += (_, _) => search.Focus();
    }

    private void OnStoreChanged() => Dispatcher.InvokeAsync(() =>
    {
        Refresh();
        ShowLatency();
    });

    private void ShowLatency()
    {
        var problem = store.Problem switch
        {
            ConversationStoreProblem.Unreadable => "L’ancien historique était illisible : il a été mis de côté. ",
            ConversationStoreProblem.UnreadableNotSetAside => "L’historique est illisible et n’est pas modifié. ",
            ConversationStoreProblem.NewerFormat => "L’historique vient d’une version plus récente : il est en lecture seule. ",
            _ => "",
        };
        var latency = companion.TurnLatency.Last is { } last ? $"Dernier tour : {last.FrenchSummary()}." : "";
        if (problem.Length + latency.Length > 0 && status.Text.Length == 0) status.Text = problem + latency;
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            list.Items.Clear();
            var matches = ConversationSearch.Find(store.Conversations, search.Text);
            foreach (var match in matches) list.Items.Add(Row(match));
            empty.Text = matches.Count > 0 ? ""
                : store.Conversations.Count > 0 ? "Aucune conversation ne contient ces mots."
                : ConversationHistoryChoice.CurrentIsOn() ? "Aucune conversation gardée pour l’instant. Posez une question à l’assistant."
                : "L’historique est désactivé. Cochez « Garder l’historique sur ce PC » pour garder les prochains échanges.";
            empty.Visibility = empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var keep = selectedId is { } id && matches.Any(match => match.Conversation.Id == id) ? id : matches.FirstOrDefault()?.Conversation.Id;
            foreach (ListBoxItem item in list.Items)
                if (item.Tag is string tag && tag == keep) list.SelectedItem = item;
        }
        finally { refreshing = false; }
        Show(list.SelectedItem is ListBoxItem { Tag: string selected } ? selected : null);
    }

    private ListBoxItem Row(ConversationMatch match)
    {
        var conversation = match.Conversation;
        var stack = new StackPanel();
        var title = Text(conversation.Title, 13, "Pley.Text", FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(title);
        var when = Caption($"{ConversationExport.When(conversation.UpdatedAt, DateTimeOffset.Now)} · {match.Snippet}");
        when.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(when);
        var marker = conversation.Id == companion.CurrentConversationId ? Text(" · en cours", 11, "Pley.Accent") : null;
        if (marker is not null) stack.Children.Add(marker);
        var item = new ListBoxItem { Content = stack, Tag = conversation.Id, Padding = new Thickness(8, 6, 8, 6) };
        AutomationProperties.SetName(item, conversation.Title);
        return item;
    }

    private void Show(string? id)
    {
        selectedId = id;
        confirmingDelete = false;
        var conversation = id is null ? null : store.Get(id);
        detailTitle.Text = conversation?.Title ?? "";
        detailFacts.Text = conversation is null ? ""
            : $"{ConversationExport.Title(conversation)} · {conversation.Exchanges.Count} échange{(conversation.Exchanges.Count > 1 ? "s" : "")}";
        detail.Text = conversation is null ? "" : ConversationExport.Markdown(conversation);
        foreach (var button in new[] { resumeButton, keepButton, copyButton, deleteButton }) button.IsEnabled = conversation is not null;
        clearAllButton.IsEnabled = store.Conversations.Count > 0 && store.CanWrite;
        PaintConfirmations();
    }

    private void Resume()
    {
        if (selectedId is not { } id) return;
        if (companion.ResumeConversation(id)) status.Text = "Conversation reprise : la prochaine question la poursuit.";
    }

    private void AskDelete()
    {
        if (selectedId is not { } id) return;
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            confirmTimer.Stop();
            confirmTimer.Start();
            PaintConfirmations();
            status.Text = "Cliquez encore sur « Confirmer » pour supprimer cette conversation de ce PC.";
            return;
        }
        confirmingDelete = false;
        store.Delete(id);
        status.Text = "Conversation supprimée.";
    }

    private void AskClearAll()
    {
        if (!confirmingClearAll)
        {
            confirmingClearAll = true;
            confirmTimer.Stop();
            confirmTimer.Start();
            PaintConfirmations();
            status.Text = "Cliquez encore pour effacer toutes les conversations gardées sur ce PC.";
            return;
        }
        confirmingClearAll = false;
        store.DeleteAll();
        status.Text = "Toutes les conversations ont été effacées.";
    }

    private void PaintConfirmations()
    {
        SetLabel(deleteButton, confirmingDelete ? "Confirmer" : "Supprimer");
        SetLabel(clearAllButton, confirmingClearAll ? "Confirmer l’effacement" : "Tout effacer");
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    // MARK: Building blocks

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption") };

    private static void SetLabel(Button button, string label)
    {
        if (button.Content is StackPanel { Children.Count: 2 } content && content.Children[1] is TextBlock text) text.Text = label;
        AutomationProperties.SetName(button, label);
    }

    private Button Quiet(string glyph, string label, bool showLabel = false)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        object content = icon;
        if (showLabel)
        {
            icon.Margin = new Thickness(0, 0, 7, 0);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            content = panel;
        }
        var button = new Button { Content = content, Style = (Style)FindResource("Pley.QuietButton"), ToolTip = label, Cursor = Cursors.Hand };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private TextBox Input(string automationName)
    {
        var box = new TextBox { Padding = new Thickness(9, 7, 9, 7), FontSize = 14, BorderThickness = new Thickness(1) };
        box.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        box.SetResourceReference(BorderBrushProperty, "Pley.Border");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Selection");
        AutomationProperties.SetName(box, automationName);
        return box;
    }

    private TextBlock Hint(string text, TextBox box)
    {
        var hint = Caption(text);
        hint.FontSize = 14;
        hint.Margin = new Thickness(11, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return hint;
    }
}
