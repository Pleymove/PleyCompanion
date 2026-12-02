// Small building blocks shared by the routine windows, on the Pley.* resources (same look as the quicklinks manager
// and the extensions window): a themed window frame, texts, glyphs, buttons, inputs.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace OpenClicky.Windows.Routines;

internal static class RoutineUi
{
    /// <summary>Theme, chrome and fonts of a Pley window.</summary>
    public static void Prepare(Window window, string title, double width, double height)
    {
        window.Title = title;
        window.Width = width;
        window.Height = height;
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(RoutineUi).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)window.FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        window.SetResourceReference(Control.BackgroundProperty, "Pley.Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Pley.Text");
        window.SetResourceReference(Control.FontFamilyProperty, "Pley.Font");
        window.FontSize = (double)window.FindResource("Pley.Type.Body");
    }

    /// <summary>The rounded, hairline-bordered frame around a window's content.</summary>
    public static Border Frame(Window window, UIElement content)
    {
        var frame = new Border
        {
            Child = content,
            CornerRadius = (CornerRadius)window.FindResource("Pley.Radius.Window"),
            BorderThickness = (Thickness)window.FindResource("Pley.Border.Hairline"),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        return frame;
    }

    /// <summary>« pley / routines » with a caption and a close button.</summary>
    public static Grid Header(Window window, string section, string caption)
    {
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text(section, 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        var line = Caption(window, caption);
        line.TextWrapping = TextWrapping.Wrap;
        titles.Children.Add(line);
        header.Children.Add(titles);
        var close = QuietButton(window, Glyph("", 12), "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => window.Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        return header;
    }

    public static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    public static TextBlock Caption(FrameworkElement owner, string text) => new() { Text = text, Style = (Style)owner.FindResource("Pley.Caption"), TextWrapping = TextWrapping.Wrap };

    public static TextBlock Glyph(string glyph, double size)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        return block;
    }

    public static Button QuietButton(FrameworkElement owner, object content, string automationName)
    {
        var button = new Button { Content = content, Style = (Style)owner.FindResource("Pley.QuietButton"), ToolTip = automationName };
        AutomationProperties.SetName(button, automationName);
        return button;
    }

    /// <summary>A filled violet button (glyph + label), dimmed when disabled.</summary>
    public static Button AccentButton(string glyph, string label, bool accent = true)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph.Length > 0)
        {
            var icon = Glyph(glyph, 13);
            icon.Margin = new Thickness(0, 0, 8, 0);
            content.Children.Add(icon);
        }
        content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "Chrome"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Chrome"));
        template.Triggers.Add(disabled);
        var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var button = new Button { Content = content, Template = template, Cursor = Cursors.Hand, Padding = new Thickness(14, 7, 16, 7), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(Control.BackgroundProperty, accent ? "Pley.Accent" : "Pley.Surface");
        button.SetResourceReference(Control.BorderBrushProperty, accent ? "Pley.Accent" : "Pley.Border");
        button.SetResourceReference(Control.ForegroundProperty, accent ? "Pley.Surface" : "Pley.Text");
        AutomationProperties.SetName(button, label);
        return button;
    }

    public static TextBox Input(string automationName, string text = "", int maxLength = 200)
    {
        var box = new TextBox { Text = text, MaxLength = maxLength, Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(1), FontSize = 13 };
        box.SetResourceReference(Control.BackgroundProperty, "Pley.Surface");
        box.SetResourceReference(Control.ForegroundProperty, "Pley.Text");
        box.SetResourceReference(Control.BorderBrushProperty, "Pley.Border");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Selection");
        AutomationProperties.SetName(box, automationName);
        return box;
    }

    public static Style RowStyle()
    {
        var template = new ControlTemplate(typeof(ListBoxItem));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        chrome.SetValue(Border.PaddingProperty, new Thickness(10, 8, 10, 8));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 2));
        chrome.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = chrome;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Hover"), "Chrome"));
        template.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Selection"), "Chrome"));
        template.Triggers.Add(selected);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }

    /// <summary>A Segoe glyph for a step's state.</summary>
    public static string StateGlyph(Core.Routines.RoutineStepState state) => state switch
    {
        Core.Routines.RoutineStepState.Running => "",
        Core.Routines.RoutineStepState.Succeeded => "",
        Core.Routines.RoutineStepState.Failed => "",
        Core.Routines.RoutineStepState.Skipped => "",
        Core.Routines.RoutineStepState.Cancelled => "",
        _ => "",
    };
}
