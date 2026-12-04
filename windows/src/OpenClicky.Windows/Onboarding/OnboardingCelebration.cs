// La petite célébration de l’accueil : une gerbe de particules violettes et un bandeau de félicitations, quand un
// exercice a vraiment réussi (défi « Découvrir Pley », dictée, note, réponse de l’IA, coffre Obsidian…).
//
// Elle se joue sur un calque posé au-dessus du contenu (Panel, sans clic), dure moins de deux secondes et ne prend
// jamais le focus. Avec « Réduire les animations » (réglage de PleyCompanion ou préférence de Windows), il n’y a
// aucune particule ni mouvement : seul le bandeau s’affiche, puis disparaît. Les lecteurs d’écran lisent le message
// (région « live »).
//
// Utilisation :
//   - dans une étape de l’accueil : host.Succeeded("…") ou host.Celebrate("…") (OnboardingStepPage.cs) ;
//   - dans une autre fenêtre (mini-accueil Obsidian, visite IA) : OnboardingCelebration.Play(calque, "…", reduceMotion) ;
//   - sans fenêtre (commande « Découvrir Pley » hors de l’accueil) : OnboardingCelebration.ShowFloating("…", reduceMotion).

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingCelebration
{
    /// <summary>Couleurs des particules : violets de l’identité, blanc lavande, vert de réussite et un or discret.</summary>
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0xC5, 0xAC, 0xFF),
        Color.FromRgb(0x9B, 0x7B, 0xFF),
        Color.FromRgb(0x7A, 0x5C, 0xE6),
        Color.FromRgb(0xF5, 0xF2, 0xFC),
        Color.FromRgb(0x7F, 0xD8, 0xA6),
        Color.FromRgb(0xFF, 0xD2, 0x7A),
    ];

    public const int ParticleCount = 42;
    private static readonly TimeSpan BurstDuration = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan BannerDuration = TimeSpan.FromMilliseconds(2800);

    /// <summary>Nombre de célébrations jouées depuis le lancement (pour la sonde).</summary>
    internal static int Played { get; private set; }

    /// <summary>Le dernier message célébré (pour la sonde).</summary>
    internal static string? LastMessage { get; private set; }

    /// <summary>
    /// Joue la célébration sur <paramref name="layer"/> (un Grid ou Canvas au-dessus du contenu, IsHitTestVisible=false).
    /// Les particules partent du haut du bandeau ; tout est retiré du calque à la fin.
    /// </summary>
    public static void Play(Panel layer, string message, bool reduceMotion)
    {
        Played++;
        LastMessage = message;
        var motion = !reduceMotion && PleyAppearance.GetMotionEnabled(layer) && !SystemParameters.HighContrast;
        var banner = Banner(message);
        banner.HorizontalAlignment = HorizontalAlignment.Center;
        banner.VerticalAlignment = VerticalAlignment.Top;
        banner.Margin = new Thickness(0, 28, 0, 0);
        var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        layer.Children.Add(canvas);
        layer.Children.Add(banner);
        Announce(banner, message);

        if (motion)
        {
            var width = layer.ActualWidth > 0 ? layer.ActualWidth : 600;
            Burst(canvas, new Point(width / 2, 64));
            banner.Opacity = 0;
            banner.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(0.92, 0.92);
            banner.RenderTransform = scale;
            var appear = new Duration(TimeSpan.FromMilliseconds(220));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            banner.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, appear) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, appear) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, appear) { EasingFunction = ease });
        }

        var timer = new DispatcherTimer(DispatcherPriority.Normal, layer.Dispatcher) { Interval = BannerDuration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!motion)
            {
                layer.Children.Remove(banner);
                layer.Children.Remove(canvas);
                return;
            }
            var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(260)));
            fade.Completed += (_, _) =>
            {
                layer.Children.Remove(banner);
                layer.Children.Remove(canvas);
            };
            banner.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }

    /// <summary>
    /// Hors de l’accueil : une petite fenêtre transparente, au premier plan, sans focus, au centre haut de l’écran
    /// principal, qui joue la célébration puis se ferme seule.
    /// </summary>
    public static void ShowFloating(string message, bool reduceMotion)
    {
        var area = SystemParameters.WorkArea;
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            Width = 560,
            Height = 320,
            Left = area.Left + (area.Width - 560) / 2,
            Top = area.Top + area.Height * 0.12,
            Title = "PleyCompanion",
        };
        PleyTheme.Install(window, reduceMotion);
        var layer = new Grid { IsHitTestVisible = false };
        window.Content = layer;
        window.Show();
        layer.UpdateLayout();
        Play(layer, message, reduceMotion);
        var closer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = BannerDuration + TimeSpan.FromMilliseconds(400) };
        closer.Tick += (_, _) =>
        {
            closer.Stop();
            window.Close();
        };
        closer.Start();
    }

    private static Border Banner(string message)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var badge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        badge.SetResourceReference(Border.BackgroundProperty, "Pley.Success.Surface");
        var check = new TextBlock
        {
            Text = "",
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        check.FontFamily = DS.Fonts.Icons;
        check.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Success");
        badge.Child = check;
        row.Children.Add(badge);
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 15 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text");
        row.Children.Add(text);
        var banner = new Border
        {
            Child = row,
            Padding = new Thickness(18, 12, 22, 12),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.35, Color = Colors.Black },
        };
        banner.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        banner.SetResourceReference(Border.BorderBrushProperty, "Pley.Accent");
        AutomationProperties.SetName(banner, message);
        AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
        return banner;
    }

    private static void Announce(FrameworkElement banner, string message)
    {
        banner.Loaded += (_, _) =>
        {
            try
            {
                (UIElementAutomationPeer.FromElement(banner) ?? UIElementAutomationPeer.CreatePeerForElement(banner))
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
            catch (InvalidOperationException)
            {
                // Pas de client d’accessibilité : rien à annoncer.
            }
        };
    }

    /// <summary>La gerbe : chaque particule monte, ralentit, retombe en tournant et s’efface.</summary>
    private static void Burst(Canvas canvas, Point origin)
    {
        var random = new Random();
        var remaining = ParticleCount;
        for (var index = 0; index < ParticleCount; index++)
        {
            var color = Palette[index % Palette.Length];
            Shape particle = (index % 3) switch
            {
                0 => new Ellipse { Width = 7, Height = 7 },
                1 => new Rectangle { Width = 9, Height = 4, RadiusX = 1.5, RadiusY = 1.5 },
                _ => new Rectangle { Width = 6, Height = 6, RadiusX = 1, RadiusY = 1 },
            };
            particle.Fill = new SolidColorBrush(color);
            Canvas.SetLeft(particle, origin.X);
            Canvas.SetTop(particle, origin.Y);
            var move = new TranslateTransform();
            var spin = new RotateTransform(random.Next(0, 360));
            particle.RenderTransformOrigin = new Point(0.5, 0.5);
            particle.RenderTransform = new TransformGroup { Children = { spin, move } };
            canvas.Children.Add(particle);

            // Un éventail vers le haut, de -160° à -20°, puis la gravité.
            var angle = (-160 + random.NextDouble() * 140) * Math.PI / 180;
            var speed = 120 + random.NextDouble() * 160;
            var dx = Math.Cos(angle) * speed * 1.6;
            var rise = Math.Sin(angle) * speed;
            var fall = 140 + random.NextDouble() * 120;
            var total = BurstDuration + TimeSpan.FromMilliseconds(random.Next(0, 300));
            var peak = KeyTime.FromPercent(0.35);

            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, total) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            var y = new DoubleAnimationUsingKeyFrames { Duration = total };
            y.KeyFrames.Add(new EasingDoubleKeyFrame(rise, peak, new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            y.KeyFrames.Add(new EasingDoubleKeyFrame(rise + fall, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            move.BeginAnimation(TranslateTransform.YProperty, y);
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(spin.Angle, spin.Angle + random.Next(-540, 540), total));
            var opacity = new DoubleAnimationUsingKeyFrames { Duration = total };
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.6)));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            opacity.Completed += (_, _) =>
            {
                if (--remaining == 0) canvas.Children.Clear();
            };
            particle.BeginAnimation(UIElement.OpacityProperty, opacity);
        }
    }
}
