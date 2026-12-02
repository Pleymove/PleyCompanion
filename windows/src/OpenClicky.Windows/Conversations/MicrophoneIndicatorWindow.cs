// The permanent microphone indicator of continuous conversation (Mission 2, 2 December 2026): a small graphite pill at
// the top right of the main screen, shown for as long as continuous listening keeps the microphone open, with what the
// assistant is doing, a button for the conversations and one that stops listening. Topmost, never takes the focus,
// left out of screenshots (FloatingWindowSupport). No animation, so nothing moves when animations are reduced.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OpenClicky.Core.Companion;
using OpenClicky.Windows.Overlay;

namespace OpenClicky.Windows.Conversations;

internal sealed class MicrophoneIndicatorWindow : Window
{
    private readonly TextBlock state;
    private readonly Border pill;

    public event Action? StopRequested;
    public event Action? HistoryRequested;

    public MicrophoneIndicatorWindow()
    {
        FloatingWindowSupport.Configure(this, clickThrough: false);
        Title = "Micro actif · PleyCompanion";
        SizeToContent = SizeToContent.WidthAndHeight;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(MicrophoneIndicatorWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });

        var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Shape.FillProperty, "Pley.Accent");
        var microphone = Glyph("", 13);
        microphone.Margin = new Thickness(0, 0, 6, 0);
        state = new TextBlock { Text = "À l’écoute", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        state.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text");
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);

        var history = SmallButton("", "Conversations");
        history.Click += (_, _) => HistoryRequested?.Invoke();
        var stop = SmallButton("", "Arrêter l’écoute");
        stop.Click += (_, _) => StopRequested?.Invoke();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(microphone);
        row.Children.Add(state);
        row.Children.Add(history);
        row.Children.Add(stop);
        pill = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 4, 4), Child = row };
        pill.SetResourceReference(Border.BackgroundProperty, "Pley.Island.Surface");
        pill.SetResourceReference(Border.BorderBrushProperty, "Pley.Island.Edge");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        Content = pill;
        AutomationProperties.SetName(this, "Microphone actif : conversation continue");
        Loaded += (_, _) => PlaceTopRight();
        SizeChanged += (_, _) => PlaceTopRight();
    }

    /// <summary>What the assistant is doing, in a few words.</summary>
    public void ShowState(CompanionVoiceState voiceState, string? latency)
    {
        state.Text = voiceState switch
        {
            CompanionVoiceState.Listening => "Je vous écoute…",
            CompanionVoiceState.Processing => "Réflexion…",
            CompanionVoiceState.Responding => "Réponse…",
            _ => "À l’écoute",
        };
        pill.ToolTip = latency is null
            ? "Conversation continue : le micro est ouvert. Dites « arrête l’écoute » ou cliquez sur ✕ pour l’arrêter."
            : $"Conversation continue : le micro est ouvert.\nDernière mesure : {latency}";
    }

    /// <summary>Top right of the main screen's work area, below the island's strip.</summary>
    private void PlaceTopRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Top + 56;
    }

    private static TextBlock Glyph(string glyph, double size)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        return block;
    }

    private Button SmallButton(string glyph, string name)
    {
        var button = new Button
        {
            Content = Glyph(glyph, 11),
            Style = (Style)FindResource("Pley.QuietButton"),
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(7, 4, 7, 4),
            Cursor = Cursors.Hand,
            ToolTip = name,
            Focusable = false,
        };
        AutomationProperties.SetName(button, name);
        return button;
    }
}
