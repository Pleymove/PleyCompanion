// Étape 5 de l’accueil : la scène animée d’une démonstration préenregistrée (OnboardingAiDemos).
//
// Chaque scène est dessinée ici, en vectoriel et aux couleurs Pley.*, puis jouée par des animations WPF de durée
// finie : rien n’est généré, rien n’est téléchargé, la scène est la même sur tous les PC. Avec « Réduire les
// animations », le contraste élevé ou les animations coupées dans Windows, la scène s’affiche directement à son état
// final. Changer de démonstration retire l’ancienne scène et ses animations.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OpenClicky.Core.Onboarding.Ai;

namespace OpenClicky.Windows.Onboarding.Ai;

internal sealed class OnboardingAiDemoStage : Border
{
    public const double StageWidth = 400;
    public const double StageHeight = 224;

    private readonly Canvas canvas = new() { Width = StageWidth, Height = StageHeight, ClipToBounds = true };
    private bool animate;

    public OnboardingAiDemoStage()
    {
        Width = StageWidth + 2;
        Height = StageHeight + 2;
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(BorderBrushProperty, "Pley.Border");
        Child = canvas;
        Unloaded += (_, _) => canvas.Children.Clear();
    }

    /// <summary>Joue la scène de <paramref name="demo"/> ; sans mouvement, elle s’affiche à son état final.</summary>
    public void Show(OnboardingAiDemo demo, bool withMotion)
    {
        animate = withMotion;
        canvas.Children.Clear();
        AutomationProperties.SetName(this, $"Démonstration : {demo.Title}. Question : {demo.Question} Réponse : {demo.Answer}");
        switch (demo.Scene)
        {
            case OnboardingAiScene.Conversation: ConversationScene(demo); break;
            case OnboardingAiScene.Voice: VoiceScene(demo); break;
            case OnboardingAiScene.Screen: ScreenScene(demo); break;
            case OnboardingAiScene.Cursor: CursorScene(demo); break;
            case OnboardingAiScene.Steps: StepsScene(demo); break;
            case OnboardingAiScene.Drawing: DrawingScene(demo); break;
            default: RewriteScene(demo); break;
        }
    }

    // MARK: - Scènes

    private void ConversationScene(OnboardingAiDemo demo)
    {
        var question = QuestionBubble(demo.Question, 250);
        Place(question, 130, 22);
        Appear(question, 0.2, rise: 10);
        var thinking = Caption("L’assistant réfléchit…");
        Place(thinking, 24, 92);
        Appear(thinking, 1.0);
        Disappear(thinking, 2.0);
        var (answer, text) = AnswerBubble(300);
        Place(answer, 20, 96);
        Appear(answer, 2.0, rise: 10);
        Type(text, demo.Answer, 2.2);
    }

    private void VoiceScene(OnboardingAiDemo demo)
    {
        var keys = Keycaps("Ctrl", "Windows");
        Place(keys, 24, 20);
        Appear(keys, 0.1);
        // L’onde de la voix : neuf barres qui battent pendant la question.
        for (var index = 0; index < 9; index++)
        {
            var height = 10 + (index % 4) * 9 + (index == 4 ? 14 : 0);
            var bar = new Rectangle { Width = 6, Height = height, RadiusX = 3, RadiusY = 3, RenderTransformOrigin = new Point(0.5, 0.5) };
            bar.SetResourceReference(Shape.FillProperty, "Pley.Accent");
            bar.RenderTransform = new ScaleTransform(1, 1);
            Place(bar, 176 + index * 10, 44 - height / 2.0);
            Appear(bar, 0.3);
            if (animate)
            {
                var pulse = new DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(260 + index * 30))
                {
                    AutoReverse = true, RepeatBehavior = new RepeatBehavior(4), BeginTime = TimeSpan.FromSeconds(0.3),
                };
                ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
            }
        }
        var said = Caption("« " + demo.Question + " »", 352);
        Place(said, 24, 74);
        Appear(said, 0.6);
        var (answer, text) = AnswerBubble(352, glyph: "");
        Place(answer, 24, 112);
        Appear(answer, 2.6, rise: 8);
        Type(text, demo.Answer, 2.8);
    }

    private void ScreenScene(OnboardingAiDemo demo)
    {
        var window = MockWindow(220, 150, "Rapport.xlsx");
        Place(window, 16, 16);
        var dialog = new Border { Width = 170, Height = 62, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(8) };
        dialog.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        dialog.SetResourceReference(BorderBrushProperty, "Pley.Border");
        var dialogContent = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = "", FontSize = 18, Margin = new Thickness(0, 0, 8, 0), Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0x6B, 0x6B)) };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        dialogContent.Children.Add(icon);
        var lines = new StackPanel();
        lines.Children.Add(Line(110));
        lines.Children.Add(Line(90));
        lines.Children.Add(Line(70));
        dialogContent.Children.Add(lines);
        dialog.Child = dialogContent;
        Place(dialog, 41, 74);
        // Le cadre de lecture : il parcourt la fenêtre de haut en bas, comme l’assistant qui regarde l’écran.
        var scan = new Rectangle { Width = 220, Height = 26, RadiusX = 4, RadiusY = 4, StrokeThickness = 1.5, Opacity = 0.9 };
        scan.SetResourceReference(Shape.StrokeProperty, "Pley.Accent");
        scan.Fill = new SolidColorBrush(Color.FromArgb(0x26, 0x9B, 0x7B, 0xFF));
        Place(scan, 16, 16);
        Move(scan, 16, 16, 16, 140, 0.3, 1.4);
        Disappear(scan, 1.9);
        var question = QuestionBubble(demo.Question, 140);
        Place(question, 248, 16);
        Appear(question, 0.1, rise: 8);
        var (answer, text) = AnswerBubble(150);
        Place(answer, 244, 92);
        Appear(answer, 2.0, rise: 8);
        Type(text, demo.Answer, 2.2);
    }

    private void CursorScene(OnboardingAiDemo demo)
    {
        var window = MockWindow(368, 150, "Document partagé");
        Place(window, 16, 58);
        var share = Pill("Partager", accent: true);
        Place(share, 296, 90);
        Place(Pill("Fichier", accent: false), 32, 90);
        Place(Pill("Insertion", accent: false), 98, 90);
        var question = QuestionBubble(demo.Question, 300);
        Place(question, 84, 10);
        Appear(question, 0.1, rise: 8);
        // Le curseur Pley vole jusqu’au bouton, puis un trait l’entoure.
        var pointer = PleyPointer();
        Place(pointer, 60, 190);
        Move(pointer, 60, 190, 330, 104, 0.9, 1.1);
        var ring = new Ellipse { Width = 86, Height = 38, StrokeThickness = 2.5 };
        ring.SetResourceReference(Shape.StrokeProperty, "Pley.Accent");
        Place(ring, 285, 84);
        Draw(ring, 2.1, 0.8, 200);
        var caption = Caption(demo.Answer, 200);
        Place(caption, 172, 168);
        Appear(caption, 2.4);
    }

    private void StepsScene(OnboardingAiDemo demo)
    {
        var question = QuestionBubble(demo.Question, 300);
        Place(question, 84, 12);
        Appear(question, 0.1, rise: 8);
        var parts = demo.Answer.Split(". ", StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < parts.Length; index++)
        {
            var row = new Border { Width = 352, Height = 40, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0) };
            row.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
            row.SetResourceReference(BorderBrushProperty, "Pley.Border");
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var badge = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 10, 0) };
            badge.SetResourceReference(BackgroundProperty, "Pley.Accent");
            badge.Child = new TextBlock
            {
                Text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontWeight = FontWeights.SemiBold, FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White,
            };
            content.Children.Add(badge);
            var label = parts[index].TrimEnd('.');
            var colon = label.IndexOf(" : ", StringComparison.Ordinal);
            content.Children.Add(Text(colon > 0 ? label[(colon + 3)..] : label, 300, 13));
            row.Child = content;
            Place(row, 24, 66 + index * 48);
            Appear(row, 0.8 + index * 1.2, rise: 6);
        }
    }

    private void DrawingScene(OnboardingAiDemo demo)
    {
        var question = QuestionBubble(demo.Question, 260);
        Place(question, 124, 10);
        Appear(question, 0.1, rise: 8);
        // Le cycle de l’eau : la mer, le soleil, un nuage, la pluie et les flèches du cycle, tracés l’un après l’autre.
        var sea = new Path { Data = Geometry.Parse("M 20,196 C 70,184 110,206 160,196 C 210,186 250,206 300,196 C 330,190 360,200 380,196"), StrokeThickness = 3 };
        sea.SetResourceReference(Shape.StrokeProperty, "Pley.Accent");
        canvas.Children.Add(sea);
        Draw(sea, 0.6, 0.9, 380);
        var sun = new Ellipse { Width = 34, Height = 34, StrokeThickness = 2.5, Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x7A)) };
        Place(sun, 34, 62);
        Draw(sun, 1.3, 0.6, 110);
        var cloud = new Path { Data = Geometry.Parse("M 250,104 C 240,104 236,92 246,88 C 246,74 266,70 272,80 C 280,66 304,70 302,86 C 316,86 318,104 304,104 Z"), StrokeThickness = 2.5 };
        cloud.SetResourceReference(Shape.StrokeProperty, "Pley.Text.Secondary");
        canvas.Children.Add(cloud);
        Draw(cloud, 2.0, 0.8, 180);
        var up = new Path { Data = Geometry.Parse("M 110,180 C 130,140 170,104 230,94 M 222,88 L 232,94 L 224,102"), StrokeThickness = 2 };
        up.SetResourceReference(Shape.StrokeProperty, "Pley.Text.Secondary");
        canvas.Children.Add(up);
        Draw(up, 2.8, 0.7, 180);
        var rain = new Path { Data = Geometry.Parse("M 256,114 L 250,134 M 272,114 L 266,134 M 288,114 L 282,134 M 300,140 C 310,160 320,176 330,186 M 322,184 L 331,188 L 332,178"), StrokeThickness = 2 };
        rain.SetResourceReference(Shape.StrokeProperty, "Pley.Accent");
        canvas.Children.Add(rain);
        Draw(rain, 3.5, 0.7, 160);
        var labels = new (string Text, double X, double Y, double At)[]
        {
            ("évaporation", 112, 128, 3.0), ("nuages", 314, 74, 2.4), ("pluie", 236, 146, 3.8), ("mer", 40, 170, 1.2),
        };
        foreach (var (text, x, y, at) in labels)
        {
            var label = Caption(text);
            Place(label, x, y);
            Appear(label, at);
        }
    }

    private void RewriteScene(OnboardingAiDemo demo)
    {
        var question = QuestionBubble(demo.Question, 220);
        Place(question, 164, 12);
        Appear(question, 0.1, rise: 8);
        var draft = Text("envoie moi le doc vite stp", 352, 14);
        draft.TextDecorations = TextDecorations.Strikethrough;
        draft.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        Place(draft, 24, 76);
        Appear(draft, 0.3);
        if (animate)
        {
            draft.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.45, TimeSpan.FromSeconds(0.5)) { BeginTime = TimeSpan.FromSeconds(1.4) });
        }
        else
        {
            draft.Opacity = 0.45;
        }
        var arrow = Text("", 30, 18);
        arrow.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        Place(arrow, 24, 104);
        Appear(arrow, 1.6);
        var (answer, text) = AnswerBubble(352, glyph: "");
        Place(answer, 24, 132);
        Appear(answer, 1.9, rise: 6);
        Type(text, demo.Answer, 2.1);
    }

    // MARK: - Éléments

    private static TextBlock Text(string text, double width, double size)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = width, FontSize = size };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text");
        return block;
    }

    private static TextBlock Caption(string text, double width = 220)
    {
        var block = Text(text, width, 12);
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        return block;
    }

    private static Border QuestionBubble(string text, double width)
    {
        var bubble = new Border { MaxWidth = width, CornerRadius = new CornerRadius(12, 12, 4, 12), Padding = new Thickness(12, 8, 12, 8) };
        bubble.SetResourceReference(BackgroundProperty, "Pley.Accent.Fill");
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent.OnFill");
        bubble.Child = block;
        return bubble;
    }

    private static (Border Bubble, TextBlock Text) AnswerBubble(double width, string glyph = "")
    {
        var bubble = new Border { Width = width, CornerRadius = new CornerRadius(12, 12, 12, 4), Padding = new Thickness(12, 8, 12, 8), BorderThickness = new Thickness(1) };
        bubble.SetResourceReference(BackgroundProperty, "Pley.Bubble.Surface");
        bubble.SetResourceReference(BorderBrushProperty, "Pley.Bubble.Border");
        var row = new DockPanel();
        var icon = new TextBlock { Text = glyph, FontSize = 14, Margin = new Thickness(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var text = Text("", width - 50, 13);
        row.Children.Add(text);
        bubble.Child = row;
        return (bubble, text);
    }

    private static StackPanel Keycaps(params string[] keys)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (var index = 0; index < keys.Length; index++)
        {
            if (index > 0) panel.Children.Add(new TextBlock { Text = "+", Margin = new Thickness(6, 4, 6, 0), Foreground = Brushes.Gray });
            var cap = new Border();
            cap.SetResourceReference(StyleProperty, "Pley.Keycap");
            cap.Child = Text(keys[index], 120, 12);
            panel.Children.Add(cap);
        }
        return panel;
    }

    private static Border MockWindow(double width, double height, string title)
    {
        var window = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        window.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        window.SetResourceReference(BorderBrushProperty, "Pley.Border");
        var stack = new StackPanel { Margin = new Thickness(10, 6, 10, 6) };
        stack.Children.Add(Caption(title));
        for (var index = 0; index < 4; index++) stack.Children.Add(Line(width - 40 - index * 18));
        window.Child = stack;
        return window;
    }

    private static Border Line(double width)
    {
        var line = new Border { Width = Math.Max(20, width), Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        line.SetResourceReference(BackgroundProperty, "Pley.Divider");
        return line;
    }

    private static Border Pill(string text, bool accent)
    {
        var pill = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 4), BorderThickness = new Thickness(1) };
        pill.SetResourceReference(BackgroundProperty, accent ? "Pley.Surface.Hover" : "Pley.Surface");
        pill.SetResourceReference(BorderBrushProperty, "Pley.Border");
        pill.Child = Text(text, 120, 12);
        return pill;
    }

    /// <summary>Le curseur Pley : une flèche violette au contour clair, comme le curseur Éclat.</summary>
    private static Path PleyPointer()
    {
        var pointer = new Path
        {
            Data = Geometry.Parse("M 0,0 L 0,22 L 6,16 L 10,26 L 14,24 L 10,15 L 18,15 Z"),
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
        };
        pointer.SetResourceReference(Shape.FillProperty, "Pley.Cursor.Deep");
        pointer.SetResourceReference(Shape.StrokeProperty, "Pley.Cursor.Outline");
        return pointer;
    }

    // MARK: - Mouvements (aucun quand la scène est sans mouvement)

    private void Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    private void Appear(UIElement element, double atSeconds, double rise = 0)
    {
        if (!animate) return;
        element.Opacity = 0;
        var begin = TimeSpan.FromSeconds(atSeconds);
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = begin });
        if (rise <= 0) return;
        var shift = new TranslateTransform(0, rise);
        element.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void Disappear(UIElement element, double atSeconds)
    {
        if (!animate)
        {
            element.Visibility = Visibility.Collapsed;
            return;
        }
        // HoldEnd par défaut : l’élément reste invisible une fois l’animation finie.
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromSeconds(atSeconds) });
    }

    private void Move(UIElement element, double fromX, double fromY, double toX, double toY, double atSeconds, double seconds)
    {
        if (!animate)
        {
            Canvas.SetLeft(element, toX);
            Canvas.SetTop(element, toY);
            return;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var begin = TimeSpan.FromSeconds(atSeconds);
        var duration = TimeSpan.FromSeconds(seconds);
        element.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(fromX, toX, duration) { BeginTime = begin, EasingFunction = ease });
        element.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(fromY, toY, duration) { BeginTime = begin, EasingFunction = ease });
    }

    /// <summary>Trace un trait : il apparaît de son début à sa fin. <paramref name="length"/> est sa longueur approchée.</summary>
    private void Draw(Shape shape, double atSeconds, double seconds, double length)
    {
        shape.StrokeDashCap = PenLineCap.Round;
        shape.StrokeStartLineCap = PenLineCap.Round;
        shape.StrokeEndLineCap = PenLineCap.Round;
        if (!animate) return;
        var dash = length / Math.Max(1, shape.StrokeThickness);
        shape.StrokeDashArray = [dash, dash];
        shape.StrokeDashOffset = dash;
        shape.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(dash, 0, TimeSpan.FromSeconds(seconds))
        {
            BeginTime = TimeSpan.FromSeconds(atSeconds), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    /// <summary>La réponse s’écrit quelques lettres à la fois ; sans mouvement, elle est là tout de suite.</summary>
    private void Type(TextBlock block, string text, double atSeconds)
    {
        if (!animate)
        {
            block.Text = text;
            return;
        }
        var frames = new StringAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(atSeconds) };
        const double CharactersPerSecond = 45;
        for (var shown = 0; shown <= text.Length; shown += 3)
            frames.KeyFrames.Add(new DiscreteStringKeyFrame(text[..shown], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(shown / CharactersPerSecond))));
        frames.KeyFrames.Add(new DiscreteStringKeyFrame(text, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(text.Length / CharactersPerSecond + 0.05))));
        block.BeginAnimation(TextBlock.TextProperty, frames);
    }
}
