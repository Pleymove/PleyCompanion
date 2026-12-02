// The gallery of the shared Pley components (Mission 8, refonte visuelle, 2 December 2026): every colour, type size,
// icon, button, field, switch, row, card, message and notification of Theme/PleyComponents.xaml on one page, with the
// key to use under each. It is the reference the other windows align on. Open it with
// « PleyCompanion.exe --pley-gallery »; the CI draws it with --pley-smoke-gallery (PleyGalleryProbe).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Appearance;

namespace OpenClicky.Windows.Theme;

internal static class PleyGallery
{
    public const string Argument = "--pley-gallery";
    public const double SheetWidth = 1040;

    /// <summary>The gallery's page, with the components installed on it (a root of its own: it can be drawn without a window).</summary>
    public static Border BuildSheet(bool highContrast = false)
    {
        var root = new Border { Width = SheetWidth, Padding = new Thickness(32, 28, 32, 36), SnapsToDevicePixels = true, UseLayoutRounding = true };
        root.Resources.MergedDictionaries.Add(PleyTheme.LoadComponents());
        PleyAppearance.Apply(root, reduceMotion: false, highContrast);
        root.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        TextElement.SetFontFamily(root, (FontFamily)root.FindResource("Pley.Font.Ui"));
        root.SetResourceReference(TextElement.ForegroundProperty, "Pley.Text");

        var page = new StackPanel();
        root.Child = page;

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        brand.Children.Add(Styled(new TextBlock { Text = "pley", FontSize = 14, FontWeight = FontWeights.Bold }, null, foreground: "Pley.Accent"));
        brand.Children.Add(Styled(new TextBlock { Text = " / ", Margin = new Thickness(6, 0, 6, 0) }, null, foreground: "Pley.Border"));
        brand.Children.Add(Styled(new TextBlock { Text = "galerie de composants", VerticalAlignment = VerticalAlignment.Center }, "Pley.Caption"));
        page.Children.Add(brand);
        page.Children.Add(Styled(new TextBlock { Text = "Composants Pley" }, "Pley.Heading.Display"));
        page.Children.Add(Styled(new TextBlock
        {
            Text = "La référence commune de toutes les fenêtres : launcher, paramètres, notes, extraits, presse-papiers, dessins, menus et notifications. " +
                   "Chaque exemple porte le nom de sa ressource. Graphite et violet, Inter, Segoe Fluent Icons, contraste élevé et « Réduire les animations » respectés.",
            Margin = new Thickness(0, 6, 0, 0), MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left,
        }, "Pley.Body.Secondary"));

        Section(page, "COULEURS");
        page.Children.Add(Swatches(PleyDesignTokens.Base.Keys.Concat(PleyDesignTokens.Components.Keys)));

        Section(page, "TYPOGRAPHIE · INTER");
        page.Children.Add(TypeRamp());

        Section(page, "ICÔNES · SEGOE FLUENT ICONS");
        page.Children.Add(Icons(root));

        Section(page, "BOUTONS");
        page.Children.Add(Row(
            Labelled(PleyTheme.MakeButton("Pley.Button.Primary", "Enregistrer"), "Pley.Button.Primary"),
            Labelled(PleyTheme.MakeButton("Pley.Button.Secondary", "Annuler"), "Pley.Button.Secondary"),
            Labelled(PleyTheme.MakeButton("Pley.Button.Ghost", "Plus tard"), "Pley.Button.Ghost"),
            Labelled(PleyTheme.MakeButton("Pley.Button.Danger", "Supprimer"), "Pley.Button.Danger"),
            Labelled(PleyTheme.MakeButton("Pley.Button.Icon", "", "Paramètres"), "Pley.Button.Icon"),
            Labelled(Disabled(PleyTheme.MakeButton("Pley.Button.Primary", "Indisponible")), "désactivé"),
            Labelled(PleyTheme.MakeButton("Pley.QuietButton", "Ancien style"), "Pley.QuietButton (0.12.6)")));

        Section(page, "PUCES ET FILTRES");
        var chips = new WrapPanel();
        chips.Children.Add(Chip("Tout", true));
        chips.Children.Add(Chip("Notes", false));
        chips.Children.Add(Chip("Extraits", false));
        chips.Children.Add(Chip("Presse-papiers", false));
        chips.Children.Add(Chip("Dessins", false));
        var plain = PleyTheme.MakeButton("Pley.Chip", "+ Étiquette");
        chips.Children.Add(plain);
        page.Children.Add(Labelled(chips, "Pley.ChoiceChip · Pley.Chip"));

        Section(page, "CHAMPS");
        var search = Styled(new TextBox { Tag = "Rechercher un extrait…", Width = 300 }, "Pley.Field.Search");
        var empty = Styled(new TextBox { Tag = "Nom de la routine", Width = 260 }, "Pley.Field");
        var filled = Styled(new TextBox { Text = "Mode Travail", Width = 260 }, "Pley.Field");
        page.Children.Add(Row(Labelled(search, "Pley.Field.Search"), Labelled(empty, "Pley.Field (Tag = indication)"), Labelled(filled, "Pley.Field")));

        Section(page, "INTERRUPTEURS ET CASES");
        page.Children.Add(Row(
            Labelled(Styled(new ToggleButton { Content = "Recevoir les versions bêta", IsChecked = true }, "Pley.Switch"), "Pley.Switch, activé"),
            Labelled(Styled(new ToggleButton { Content = "Écoute continue" }, "Pley.Switch"), "Pley.Switch, désactivé"),
            Labelled(Styled(new CheckBox { Content = "Notes", IsChecked = true }, "Pley.CheckBox"), "Pley.CheckBox"),
            Labelled(Styled(new CheckBox { Content = "Dessins" }, "Pley.CheckBox"), "Pley.CheckBox")));

        Section(page, "LISTE");
        page.Children.Add(Labelled(ListSample(), "Pley.ListRow (survol, sélection, focus clavier)"));

        Section(page, "CARTES, BADGES ET PROGRESSION");
        page.Children.Add(Row(Labelled(CardSample(), "Pley.Card · Pley.Badge · Pley.ProgressBar")));

        Section(page, "MESSAGES");
        var messages = new UniformGrid { Columns = 2 };
        messages.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Info, "Le modèle Parakeet Ultra est prêt",
            "La dictée fonctionne entièrement sur ce PC. Rien n’est envoyé sur Internet.")));
        messages.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Success, "Sauvegarde terminée",
            "142 notes, 38 extraits et 12 dessins enregistrés dans Documents.")));
        messages.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Warning, "Insertion impossible dans cette fenêtre",
            "Cette application refuse le texte dicté. Le texte est copié : collez-le avec Ctrl + V.")));
        messages.Children.Add(Spaced(PleyTheme.Message(PleyMessageKind.Error, "Le téléchargement a échoué",
            "Vérifiez votre connexion, puis réessayez. Vos réglages n’ont pas changé.",
            PleyTheme.MakeButton("Pley.Button.Secondary", "Réessayer"))));
        page.Children.Add(Labelled(messages, "PleyTheme.Message (Pley.Message, .Success, .Warning, .Error)"));

        Section(page, "NOTIFICATIONS ET MENUS");
        var toast = PleyTheme.ToastContent(PleyMessageKind.Info, "PleyCompanion 0.14.0 est disponible",
            "Les nouveautés s’affichent avant l’installation.", PleyTheme.MakeButton("Pley.Button.Secondary", "Voir"),
            PleyTheme.MakeButton("Pley.Button.Icon", "", "Fermer la notification"));
        page.Children.Add(Row(Labelled(toast, "PleyToast.Show (Pley.Toast)"), Labelled(MenuSample(), "Pley.Menu · Pley.MenuItem"), Labelled(TipSample(), "Pley.ToolTip")));

        return root;
    }

    /// <summary>The gallery in a window of its own (graphite, resizable), for a look on a real screen.</summary>
    public static int ShowWindow()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Startup += (_, _) =>
        {
            var sheet = BuildSheet(SystemParameters.HighContrast);
            var scroller = new ScrollViewer { Content = sheet, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            var window = new Window
            {
                Title = "Galerie de composants · PleyCompanion",
                Width = SheetWidth + 40,
                Height = Math.Min(900, SystemParameters.WorkArea.Height - 40),
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = scroller,
            };
            window.Resources.MergedDictionaries.Add(PleyTheme.LoadComponents());
            scroller.Resources.Add(typeof(ScrollBar), window.FindResource("Pley.Scrollbar"));
            window.SetResourceReference(Window.BackgroundProperty, "Pley.Surface");
            window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
            app.MainWindow = window;
            window.Show();
        };
        return app.Run();
    }

    private static T Styled<T>(T element, string? style, string? foreground = null) where T : FrameworkElement
    {
        if (style is not null) element.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (foreground is not null) element.SetResourceReference(TextElement.ForegroundProperty, foreground);
        return element;
    }

    private static ButtonBase Disabled(ButtonBase button)
    {
        button.IsEnabled = false;
        return button;
    }

    private static void Section(Panel page, string title) =>
        page.Children.Add(Styled(new TextBlock { Text = title, Margin = new Thickness(0, 30, 0, 12) }, "Pley.Heading.Section"));

    private static FrameworkElement Labelled(FrameworkElement element, string key)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 18, 12), HorizontalAlignment = HorizontalAlignment.Left };
        if (element is ButtonBase or TextBox or ToggleButton) element.HorizontalAlignment = HorizontalAlignment.Left;
        stack.Children.Add(element);
        var label = Styled(new TextBlock { Text = key, Margin = new Thickness(0, 7, 0, 0), FontFamily = PleyFonts.Code, FontSize = 11 }, null, "Pley.Text.Tertiary");
        stack.Children.Add(label);
        return stack;
    }

    private static WrapPanel Row(params FrameworkElement[] items)
    {
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Top };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    private static FrameworkElement Spaced(FrameworkElement element)
    {
        element.Margin = new Thickness(0, 0, 12, 12);
        return element;
    }

    private static ToggleButton Chip(string text, bool on) => Styled(new ToggleButton { Content = text, IsChecked = on }, "Pley.ChoiceChip");

    private static WrapPanel Swatches(IEnumerable<string> keys)
    {
        var grid = new WrapPanel();
        foreach (var key in keys)
        {
            var swatch = new Border { Width = 116, Height = 40, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            swatch.SetResourceReference(Border.BackgroundProperty, key);
            swatch.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
            var stack = new StackPanel { Width = 116, Margin = new Thickness(0, 0, 10, 12) };
            stack.Children.Add(swatch);
            stack.Children.Add(Styled(new TextBlock { Text = key.Replace("Pley.", ""), FontSize = 11, Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }, null, "Pley.Text.Secondary"));
            stack.Children.Add(Styled(new TextBlock { Text = PleyDesignTokens.Value(key), FontSize = 10, FontFamily = PleyFonts.Code }, null, "Pley.Text.Tertiary"));
            grid.Children.Add(stack);
        }
        return grid;
    }

    private static StackPanel TypeRamp()
    {
        var ramp = new StackPanel();
        (string Style, string Sample)[] lines =
        [
            ("Pley.Heading.Display", "Dicte, cherche, guide · Display 26"),
            ("Pley.Heading.Title", "Historique du presse-papiers · Title 18"),
            ("Pley.Body", "Le texte courant des fenêtres, en Inter 14 : lisible, compact et chaleureux. Àéèêëïôœùç « guillemets » 0123456789."),
            ("Pley.Body.Secondary", "Le texte d’explication, en gris violet, sous un titre ou un réglage."),
            ("Pley.Label", "Étiquette de champ · 12 demi-gras"),
            ("Pley.Caption", "Légende · 12 (0.12.6)"),
            ("Pley.Heading.Section", "TITRE DE SECTION · 11"),
        ];
        foreach (var (style, sample) in lines)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Styled(new TextBlock { Text = style, FontFamily = PleyFonts.Code, FontSize = 11, VerticalAlignment = VerticalAlignment.Center }, null, "Pley.Text.Tertiary"));
            var text = Styled(new TextBlock { Text = sample, Margin = new Thickness(0) }, style);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            ramp.Children.Add(row);
        }
        return ramp;
    }

    private static WrapPanel Icons(FrameworkElement scope)
    {
        var grid = new WrapPanel();
        foreach (var key in scope.Resources.MergedDictionaries[0].Keys.OfType<string>().Where(key => key.StartsWith("Pley.Glyph.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var cell = new StackPanel { Width = 92, Margin = new Thickness(0, 0, 6, 12) };
            var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Center };
            tile.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
            var glyph = Styled(new TextBlock { Text = (string)scope.FindResource(key), HorizontalAlignment = HorizontalAlignment.Center }, "Pley.Icon", "Pley.Accent");
            tile.Child = glyph;
            cell.Children.Add(tile);
            cell.Children.Add(Styled(new TextBlock { Text = key.Replace("Pley.Glyph.", ""), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) }, null, "Pley.Text.Secondary"));
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static Border ListSample()
    {
        var list = new ListBox { Width = 460, BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Pley.ListRow");
        (string Glyph, string Title, string Detail)[] rows =
        [
            ("", "Compte rendu de réunion", "Note · modifiée il y a 5 min"),
            ("", "https://github.com/Pleymove/PleyCompanion", "Presse-papiers · lien"),
            ("", "Tableau de bord", "Lien rapide · alias tb"),
        ];
        foreach (var (glyph, title, detail) in rows)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(Styled(new TextBlock { Text = glyph, FontSize = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }, "Pley.Icon", "Pley.Accent"));
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(Styled(new TextBlock { Text = detail, Margin = new Thickness(0, 2, 0, 0) }, "Pley.Caption"));
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            list.Items.Add(new ListBoxItem { Content = grid });
        }
        list.SelectedIndex = 1;
        var frame = new Border { Child = list };
        return frame;
    }

    private static Border CardSample()
    {
        var card = Styled(new Border { Width = 420 }, "Pley.Card");
        var stack = new StackPanel();
        var head = new DockPanel();
        var badge = Styled(new Border { Child = new TextBlock { Text = "Local" } }, "Pley.Badge");
        DockPanel.SetDock(badge, Dock.Right);
        head.Children.Add(badge);
        head.Children.Add(Styled(new TextBlock { Text = "Parakeet Ultra" }, "Pley.Heading.Title"));
        stack.Children.Add(head);
        stack.Children.Add(Styled(new TextBlock { Text = "Reconnaissance vocale française, sur ce PC. 640 Mo.", Margin = new Thickness(0, 4, 0, 12) }, "Pley.Body.Secondary"));
        stack.Children.Add(Styled(new ProgressBar { Value = 62, Maximum = 100 }, "Pley.ProgressBar"));
        stack.Children.Add(Styled(new TextBlock { Text = "Téléchargement · 62 %", Margin = new Thickness(0, 6, 0, 12) }, "Pley.Caption"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var pause = PleyTheme.MakeButton("Pley.Button.Secondary", "Mettre en pause");
        pause.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(pause);
        actions.Children.Add(PleyTheme.MakeButton("Pley.Button.Ghost", "Annuler"));
        stack.Children.Add(actions);
        card.Child = stack;
        return card;
    }

    /// <summary>The menu style drawn in place (a ContextMenu only shows in its own popup).</summary>
    private static Border MenuSample()
    {
        var frame = new Border { Width = 230, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5) };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        var items = new StackPanel();
        (string Text, string Keys, bool Highlighted)[] entries = [("Ouvrir", "Entrée", false), ("Copier le texte", "Ctrl + C", true), ("Épingler", "Ctrl + P", false)];
        foreach (var (text, keys, highlighted) in entries)
        {
            var row = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(12, 8, 12, 8) };
            if (highlighted) row.SetResourceReference(Border.BackgroundProperty, "Pley.Selection");
            var line = new DockPanel();
            var shortcut = Styled(new TextBlock { Text = keys }, "Pley.Caption");
            DockPanel.SetDock(shortcut, Dock.Right);
            line.Children.Add(shortcut);
            line.Children.Add(Styled(new TextBlock { Text = text }, null, highlighted ? "Pley.SelectedText" : "Pley.Text"));
            row.Child = line;
            items.Children.Add(row);
        }
        items.Children.Add(Styled(new Separator(), "Pley.Separator"));
        var danger = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(12, 8, 12, 8) };
        danger.Child = Styled(new TextBlock { Text = "Supprimer…" }, null, "Pley.Danger");
        items.Children.Add(danger);
        frame.Child = items;
        return frame;
    }

    /// <summary>The tooltip style drawn in place.</summary>
    private static FrameworkElement TipSample()
    {
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 5, 9, 5), HorizontalAlignment = HorizontalAlignment.Left };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        frame.Child = Styled(new TextBlock { Text = "Ctrl + N : nouvel extrait", FontSize = 12 }, null, "Pley.Text");
        return frame;
    }
}
