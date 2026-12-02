// Le menu Dictée intelligente (Ctrl + Alt + Maj + D) : à l'endroit de la souris, aux couleurs
// Pley (styles Pley.Menu et Pley.MenuItem, comme le menu d'actions du lanceur). Une liste à plat :
// les modes de dictée (le mode actif coché), les transformations du texte sélectionné, la
// récupération de la dernière dictée et les réglages.
//
// Le menu prend le clavier pour qu'on puisse le parcourir aux flèches ; avant d'agir sur une
// sélection, il rend la main à la fenêtre qui était au premier plan, sinon la sélection lue et le
// collage viseraient PleyCompanion.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Dictation.Smart;

namespace OpenClicky.Windows.Dictation;

internal static class SmartDictationMenu
{
    private static ResourceDictionary? theme;
    private static ContextMenu? openMenu;

    private static ResourceDictionary Theme => theme ??= new ResourceDictionary
    {
        Source = new Uri($"pack://application:,,,/{typeof(SmartDictationMenu).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
    };

    public static void Show(SmartDictationModule module, DictationTakeController controller)
    {
        if (openMenu is { IsOpen: true } previous) previous.IsOpen = false;
        var returnTo = GetForegroundWindow();
        var hotkeys = SmartHotkeys.Resolve(module.Store.Current.Hotkeys);
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, StaysOpen = false };
        menu.Resources.MergedDictionaries.Add(Theme);
        menu.Style = (Style)menu.FindResource("Pley.Menu");
        System.Windows.Automation.AutomationProperties.SetName(menu, "Dictée intelligente");

        menu.Items.Add(Heading("Mode de dictée"));
        var current = controller.SmartMode;
        foreach (var mode in DictationModes.All)
        {
            var mark = mode == current ? "✓  " : "     ";
            menu.Items.Add(Item(menu, mark + mode.Label(), mode == DictationModeKind.AppStyle ? null : mode.NeedsModel() ? "IA" : "local",
                () => controller.SetSmartMode(mode), returnTo, restoreFirst: false));
        }
        menu.Items.Add(Divider(menu));
        menu.Items.Add(Heading("Texte sélectionné"));
        foreach (var kind in DictationModes.Transforms)
        {
            var label = kind == SelectionTransformKind.Translate
                ? $"Traduire en {DictationModes.Language(module.Store.Current.TranslateTo).Name}"
                : kind.Label();
            menu.Items.Add(Item(menu, label, hotkeys[SmartHotkeys.Transform(kind)]?.Display, () => module.Transform(kind), returnTo, restoreFirst: true));
        }
        menu.Items.Add(Divider(menu));
        menu.Items.Add(Item(menu, "Coller la dernière dictée", hotkeys[SmartHotkeys.PasteLast]?.Display, controller.PasteLast, returnTo, restoreFirst: true));
        menu.Items.Add(Item(menu, "Copier la dernière dictée", hotkeys[SmartHotkeys.CopyLast]?.Display, () => controller.CopyLastTake(), returnTo, restoreFirst: false));
        menu.Items.Add(Item(menu, "Réglages de la Dictée intelligente…", null, module.OpenWindow, returnTo, restoreFirst: false));

        menu.Opened += (_, _) =>
        {
            // Le clavier va au menu (flèches, Entrée, Échap).
            if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
            if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled) is { } first) first.Focus();
        };
        menu.Closed += (_, _) => { if (ReferenceEquals(openMenu, menu)) openMenu = null; };
        openMenu = menu;
        menu.IsOpen = true;
    }

    private static MenuItem Item(ContextMenu menu, string label, string? hint, Action action, nint returnTo, bool restoreFirst)
    {
        var row = new Grid { MinWidth = 300 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(text);
        if (hint is { Length: > 0 })
        {
            var hintText = new TextBlock { Text = hint, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            hintText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            Grid.SetColumn(hintText, 1);
            row.Children.Add(hintText);
        }
        var item = new MenuItem { Header = row, Style = (Style)menu.FindResource("Pley.MenuItem") };
        item.SetResourceReference(Control.ForegroundProperty, "Pley.Text");
        System.Windows.Automation.AutomationProperties.SetName(item, label.Trim('✓', ' '));
        item.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            // La fenêtre d'avant reprend le premier plan avant toute lecture de sélection ou tout collage.
            if (returnTo != 0) SetForegroundWindow(returnTo);
            if (restoreFirst) await Task.Delay(150);
            try { action(); }
            catch (Exception error) { Core.Configuration.AppLog.Write($"smart dictation menu: {label.Trim()} failed: {error.GetType().Name}"); }
        };
        return item;
    }

    private static MenuItem Heading(string text)
    {
        var heading = new MenuItem
        {
            Header = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) },
            IsEnabled = false,
            Focusable = false,
            Padding = new Thickness(12, 6, 12, 2),
            Template = HeadingTemplate(),
        };
        heading.SetResourceReference(Control.ForegroundProperty, "Pley.Text.Secondary");
        return heading;
    }

    private static ControlTemplate HeadingTemplate()
    {
        var template = new ControlTemplate(typeof(MenuItem));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        presenter.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 6, 12, 2));
        template.VisualTree = presenter;
        return template;
    }

    private static Separator Divider(ContextMenu menu)
    {
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(FrameworkElement.HeightProperty, 1.0);
        line.SetResourceReference(Border.BackgroundProperty, "Pley.Divider");
        return new Separator { Margin = new Thickness(8, 4, 8, 4), Focusable = false, Template = new ControlTemplate(typeof(Separator)) { VisualTree = line } };
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}
