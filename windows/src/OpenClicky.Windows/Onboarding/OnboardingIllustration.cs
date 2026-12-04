// Les illustrations de l’accueil : une scène vectorielle par étape, en tête de page, dans l’identité graphite et violet.
// Tout est dessiné en WPF (formes et pictogrammes Segoe Fluent Icons), sans image ni fichier externe, net à toutes les
// échelles (100 à 200 %). Les mouvements (flottement, ondes, curseur qui clignote) sont doux et lents ; avec
// « Réduire les animations » ou le contraste élevé, la scène est immobile. Stop() arrête chaque animation quand
// l’étape change ou que la fenêtre se ferme, pour qu’aucune horloge ne reste vivante.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding;

internal sealed class OnboardingIllustration : Grid
{
    public const double SceneHeight = 156;

    private static readonly Color Violet = Color.FromRgb(0xC5, 0xAC, 0xFF);
    private static readonly Color DeepViolet = Color.FromRgb(0x7A, 0x5C, 0xE6);
    private static readonly Color Lavender = Color.FromRgb(0xF5, 0xF2, 0xFC);
    private static readonly Color Graphite = Color.FromRgb(0x21, 0x1F, 0x2B);
    private static readonly Color GraphiteLine = Color.FromRgb(0x3A, 0x36, 0x4A);
    private static readonly Color Mint = Color.FromRgb(0x7F, 0xD8, 0xA6);

    private readonly List<(IAnimatable Target, DependencyProperty Property)> running = [];
    private readonly bool motion;
    private readonly Canvas scene = new() { Width = 520, Height = SceneHeight, ClipToBounds = false };

    public OnboardingIllustration(OnboardingStep step, bool reduceMotion)
    {
        motion = !reduceMotion && !SystemParameters.HighContrast;
        Height = SceneHeight;
        ClipToBounds = true;
        Focusable = false;
        // Décor : un dégradé graphite vers violet très sombre, sous une lueur centrale.
        var backdrop = new Border { CornerRadius = new CornerRadius(16) };
        if (SystemParameters.HighContrast)
            backdrop.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        else
            backdrop.Background = new LinearGradientBrush(Color.FromRgb(0x1E, 0x1B, 0x28), Color.FromRgb(0x2B, 0x22, 0x44), new Point(0, 0), new Point(1, 1));
        Children.Add(backdrop);
        if (!SystemParameters.HighContrast)
        {
            var glow = new Ellipse
            {
                Width = 360,
                Height = 220,
                Fill = new RadialGradientBrush(Color.FromArgb(0x55, 0x9B, 0x7B, 0xFF), Color.FromArgb(0, 0x9B, 0x7B, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            Children.Add(glow);
        }
        var viewbox = new Viewbox { Child = scene, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12, 0, 12, 0) };
        Children.Add(viewbox);
        AutomationProperties.SetName(this, "Illustration de l’étape");

        switch (step)
        {
            case OnboardingStep.Welcome: DrawWelcome(); break;
            case OnboardingStep.Launcher: DrawLauncher(); break;
            case OnboardingStep.Voice: DrawVoice(); break;
            case OnboardingStep.Notes: DrawNotes(); break;
            case OnboardingStep.Ai: DrawAi(); break;
            case OnboardingStep.Memory: DrawMemory(); break;
            default: DrawFinish(); break;
        }
    }

    /// <summary>Arrête toutes les animations de la scène.</summary>
    public void Stop()
    {
        foreach (var (target, property) in running) target.BeginAnimation(property, null);
        running.Clear();
    }

    // MARK: - Scènes

    private void DrawWelcome()
    {
        var orb = Orb(260, 78, 46);
        Float(orb, 4, 3.2, 0);
        var glyphs = new[] { ("", 120.0, 46.0), ("", 398.0, 40.0), ("", 150.0, 112.0), ("", 372.0, 110.0) };
        var phase = 0.4;
        foreach (var (glyph, x, y) in glyphs)
        {
            var tile = Tile(glyph, x, y, 44);
            Float(tile, 5, 3.6 + phase, phase);
            phase += 0.5;
        }
        var mark = Glyph("", 260, 78, 30, Graphite);
        Float(mark, 4, 3.2, 0);
    }

    private void DrawLauncher()
    {
        // Les touches Alt + Espace, puis la barre de recherche du launcher.
        Keycap("Alt", 64, 78, 54);
        Text("+", 108, 78, 18, Violet);
        Keycap("Espace", 172, 78, 96);
        var bar = new Border
        {
            Width = 236,
            Height = 46,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Graphite),
            BorderBrush = new SolidColorBrush(Violet),
            BorderThickness = new Thickness(1.2),
        };
        Place(bar, 380, 62);
        Glyph("", 284, 62, 16, Violet);
        var typed = Text("Découvrir Pley", 342, 62, 15, Lavender, FontWeights.SemiBold);
        var caret = new Rectangle { Width = 1.6, Height = 18, Fill = new SolidColorBrush(Violet) };
        Place(caret, 400, 62);
        Blink(caret);
        // Le résultat, sous la barre.
        var result = new Border
        {
            Width = 236,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x55, 0x7A, 0x5C, 0xE6)),
        };
        Place(result, 380, 108);
        Glyph("", 284, 108, 14, Lavender);
        Text("Découvrir Pley", 334, 108, 12.5, Lavender);
        Text("Entrée", 448, 108, 11, Violet);
        Float(result, 2, 2.6, 0.3);
        _ = typed;
    }

    private void DrawVoice()
    {
        var orb = Orb(170, 78, 40);
        Glyph("", 170, 78, 26, Graphite);
        Float(orb, 3, 3, 0);
        // Les ondes de la voix, puis les mots qui s’écrivent.
        for (var index = 0; index < 9; index++)
        {
            var height = 10 + (index % 4) * 9 + (index == 4 ? 14 : 0);
            var bar = new Rectangle { Width = 5, Height = height, RadiusX = 2.5, RadiusY = 2.5, Fill = new SolidColorBrush(index % 2 == 0 ? Violet : DeepViolet) };
            Place(bar, 238 + index * 10, 78);
            bar.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(1, 1);
            bar.RenderTransform = scale;
            Pulse(scale, 0.45 + 0.1 * index, index * 0.12);
        }
        var line = new Border { Width = 150, Height = 34, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Graphite), BorderBrush = new SolidColorBrush(GraphiteLine), BorderThickness = new Thickness(1) };
        Place(line, 420, 78);
        Text("Bonjour Claire, …", 412, 78, 12.5, Lavender);
        var caret = new Rectangle { Width = 1.5, Height = 16, Fill = new SolidColorBrush(Violet) };
        Place(caret, 466, 78);
        Blink(caret);
    }

    private void DrawNotes()
    {
        // Trois notes : opaque, semi-transparente, transparente, chacune avec sa couleur de texte.
        var looks = new (double X, double Y, double Angle, Color Fill, byte Alpha, Color Ink)[]
        {
            (170, 82, -6, Graphite, 0xFF, Lavender),
            (262, 74, 2, Color.FromRgb(0x3A, 0x2E, 0x5C), 0xB0, Color.FromRgb(0xFF, 0xD9, 0x66)),
            (354, 84, 7, Color.FromRgb(0x2B, 0x22, 0x44), 0x40, Color.FromRgb(0x86, 0xE3, 0xA8)),
        };
        var phase = 0.0;
        foreach (var (x, y, angle, fill, alpha, ink) in looks)
        {
            var note = NoteCard(Color.FromArgb(alpha, fill.R, fill.G, fill.B), ink);
            Place(note, x, y);
            note.RenderTransformOrigin = new Point(0.5, 0.5);
            note.RenderTransform = new RotateTransform(angle);
            Float(note, 3, 3.4 + phase, phase);
            phase += 0.6;
        }
        Glyph("", 404, 34, 16, Violet);
    }

    private void DrawAi()
    {
        var orb = Orb(200, 78, 42);
        Glyph("", 200, 78, 26, Graphite);
        Float(orb, 4, 3.2, 0);
        var bubble = new Border
        {
            Width = 176,
            Height = 58,
            CornerRadius = new CornerRadius(14, 14, 14, 4),
            Background = new SolidColorBrush(Graphite),
            BorderBrush = new SolidColorBrush(GraphiteLine),
            BorderThickness = new Thickness(1),
        };
        Place(bubble, 354, 62);
        Float(bubble, 3, 3.8, 0.5);
        var lines = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        foreach (var width in new[] { 120.0, 140.0, 82.0 })
            lines.Children.Add(new Rectangle { Width = width, Height = 6, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(width == 82 ? Violet : GraphiteLine), Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left });
        bubble.Child = lines;
        // Le curseur qui montre où cliquer.
        var pointer = Glyph("", 446, 118, 20, Violet);
        Float(pointer, 4, 2.4, 0.2);
        Sparkle(122, 40);
        Sparkle(276, 124);
    }

    private void DrawMemory()
    {
        // Un petit graphe de notes reliées, comme un coffre de connaissances.
        var nodes = new (double X, double Y, double Size)[] { (260, 78, 26), (176, 44, 14), (178, 118, 16), (346, 40, 16), (352, 116, 14), (110, 82, 10), (424, 78, 12) };
        var links = new (int A, int B)[] { (0, 1), (0, 2), (0, 3), (0, 4), (1, 5), (2, 5), (3, 6), (4, 6) };
        foreach (var (a, b) in links)
        {
            var line = new Line
            {
                X1 = nodes[a].X, Y1 = nodes[a].Y, X2 = nodes[b].X, Y2 = nodes[b].Y,
                Stroke = new SolidColorBrush(Color.FromArgb(0x99, Violet.R, Violet.G, Violet.B)),
                StrokeThickness = 1.4,
            };
            scene.Children.Add(line);
        }
        var phase = 0.0;
        foreach (var (x, y, size) in nodes)
        {
            var dot = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(size > 20 ? Violet : size > 13 ? DeepViolet : Lavender) };
            Place(dot, x, y);
            dot.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(1, 1);
            dot.RenderTransform = scale;
            Breathe(scale, 2.8 + phase, phase);
            phase += 0.35;
        }
        Glyph("", 260, 78, 13, Graphite);
    }

    private void DrawFinish()
    {
        var badge = new Ellipse { Width = 78, Height = 78, Fill = new RadialGradientBrush(Mint, Color.FromRgb(0x3F, 0x9E, 0x70)) };
        Place(badge, 260, 78);
        Glyph("", 260, 78, 32, Graphite);
        badge.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, 1);
        badge.RenderTransform = scale;
        Breathe(scale, 3, 0);
        for (var index = 0; index < 10; index++)
        {
            var angle = index * Math.PI * 2 / 10;
            Sparkle(260 + Math.Cos(angle) * 92, 78 + Math.Sin(angle) * 56, index * 0.2);
        }
    }

    // MARK: - Éléments

    private Ellipse Orb(double x, double y, double radius)
    {
        var orb = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Fill = new RadialGradientBrush(Violet, DeepViolet) { GradientOrigin = new Point(0.35, 0.3) },
            Effect = SystemParameters.HighContrast ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Color = Violet, Opacity = 0.55 },
        };
        Place(orb, x, y);
        return orb;
    }

    private Border Tile(string glyph, double x, double y, double size)
    {
        var tile = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Graphite),
            BorderBrush = new SolidColorBrush(GraphiteLine),
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = glyph, FontFamily = DS.Fonts.Icons, FontSize = 18, Foreground = new SolidColorBrush(Violet), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Place(tile, x, y);
        return tile;
    }

    private void Keycap(string label, double x, double y, double width)
    {
        var cap = new Border
        {
            Width = width,
            Height = 42,
            CornerRadius = new CornerRadius(9),
            Background = new LinearGradientBrush(Color.FromRgb(0x2E, 0x2A, 0x3C), Graphite, 90),
            BorderBrush = new SolidColorBrush(GraphiteLine),
            BorderThickness = new Thickness(1, 1, 1, 3),
            Child = new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Lavender), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Place(cap, x, y);
    }

    private Border NoteCard(Color fill, Color ink)
    {
        var lines = new StackPanel { Margin = new Thickness(12, 12, 12, 0) };
        lines.Children.Add(new Rectangle { Width = 54, Height = 7, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(ink), Margin = new Thickness(0, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left });
        foreach (var width in new[] { 72.0, 64.0, 48.0 })
            lines.Children.Add(new Rectangle { Width = width, Height = 5, RadiusX = 2.5, RadiusY = 2.5, Fill = new SolidColorBrush(Color.FromArgb(0xB0, ink.R, ink.G, ink.B)), Margin = new Thickness(0, 0, 0, 7), HorizontalAlignment = HorizontalAlignment.Left });
        return new Border
        {
            Width = 96,
            Height = 104,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(fill),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, Violet.R, Violet.G, Violet.B)),
            BorderThickness = new Thickness(1),
            Child = lines,
        };
    }

    private TextBlock Glyph(string glyph, double x, double y, double size, Color color)
    {
        var text = new TextBlock { Text = glyph, FontFamily = DS.Fonts.Icons, FontSize = size, Foreground = new SolidColorBrush(color), IsHitTestVisible = false };
        Place(text, x, y);
        return text;
    }

    private TextBlock Text(string value, double x, double y, double size, Color color, FontWeight? weight = null)
    {
        var text = new TextBlock { Text = value, FontSize = size, Foreground = new SolidColorBrush(color), FontWeight = weight ?? FontWeights.Normal, IsHitTestVisible = false };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Font.Ui");
        Place(text, x, y);
        return text;
    }

    private void Sparkle(double x, double y, double phase = 0)
    {
        var star = Glyph("", x, y, 9, Lavender);
        star.Opacity = 0.75;
        if (!motion) return;
        var twinkle = new DoubleAnimation(0.2, 0.9, TimeSpan.FromSeconds(1.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(phase) };
        Run(star, OpacityProperty, twinkle);
    }

    /// <summary>Pose un élément centré sur (x, y) dans la scène.</summary>
    private void Place(FrameworkElement element, double x, double y)
    {
        element.Loaded += (_, _) => Center(element, x, y);
        element.SizeChanged += (_, _) => Center(element, x, y);
        Canvas.SetLeft(element, x - (double.IsNaN(element.Width) ? 0 : element.Width / 2));
        Canvas.SetTop(element, y - (double.IsNaN(element.Height) ? 0 : element.Height / 2));
        scene.Children.Add(element);
    }

    private static void Center(FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x - element.ActualWidth / 2);
        Canvas.SetTop(element, y - element.ActualHeight / 2);
    }

    // MARK: - Mouvements

    private void Float(UIElement element, double amplitude, double seconds, double phase)
    {
        if (!motion) return;
        var move = new TranslateTransform();
        element.RenderTransform = element.RenderTransform is { } existing && existing != Transform.Identity
            ? new TransformGroup { Children = { existing, move } }
            : move;
        var animation = new DoubleAnimation(-amplitude, amplitude, TimeSpan.FromSeconds(seconds / 2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            BeginTime = TimeSpan.FromSeconds(-phase),
        };
        Run(move, TranslateTransform.YProperty, animation);
    }

    private void Pulse(ScaleTransform scale, double seconds, double phase)
    {
        if (!motion) return;
        var animation = new DoubleAnimation(0.45, 1.15, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            BeginTime = TimeSpan.FromSeconds(-phase),
        };
        Run(scale, ScaleTransform.ScaleYProperty, animation);
    }

    private void Breathe(ScaleTransform scale, double seconds, double phase)
    {
        if (!motion) return;
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            var animation = new DoubleAnimation(0.94, 1.06, TimeSpan.FromSeconds(seconds / 2))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                BeginTime = TimeSpan.FromSeconds(-phase),
            };
            Run(scale, property, animation);
        }
    }

    private void Blink(UIElement caret)
    {
        if (!motion) return;
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(1.1), RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0.5)));
        Run(caret, OpacityProperty, animation);
    }

    private void Run(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
    {
        target.BeginAnimation(property, animation);
        running.Add((target, property));
    }
}
