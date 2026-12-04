// Une vérification CI des cartes « Personnaliser votre expérience » (Mission G) : « --pley-smoke-suggestions <dossier> ».
// Un profil en mémoire, des capacités simulées : rien n’est lu ni écrit dans le profil du runner, aucune fenêtre ne prend
// le focus. La sonde vérifie que la croix masque une carte durablement (un nouveau centre sur les mêmes préférences ne la
// remontre pas), que « Réafficher » la ramène, qu’une fonction configurée après l’accueil ne propose que sa visite, que
// chaque bouton a un nom pour le Narrateur, et dessine les cartes en sombre et en clair à 100, 125, 150 et 200 %, l’avis
// « Un fournisseur IA est nécessaire » et le bouton de l’encoche. Résultats : <dossier>\suggestions-report.json et PNG,
// ou error.txt avec l’exception.

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Setup;
using OpenClicky.Windows.AppWindow;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Setup;

internal static class SetupSuggestionsProbe
{
    public const string Argument = "--pley-smoke-suggestions";
    private const double SheetWidth = 720;

    private sealed class Capabilities : ISetupCapabilitiesSource
    {
        public SetupCapabilities Now { get; set; } = SetupCapabilities.None;
        public SetupCapabilities Read() => Now;
    }

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                // Le comportement, sur les vrais boutons du panneau.
                var preferences = Preferences.InMemory();
                var capabilities = new Capabilities();
                var tours = new SetupTourRegistry();
                var opened = new List<string>();
                foreach (var feature in SetupFeatures.All) tours.SetFallback(feature, () => opened.Add($"tour:{SetupFeatures.RawValue(feature)}"));
                SetupSuggestionCenter Center() => new(preferences, capabilities, new DelegateSetupActions(feature => opened.Add($"configure:{SetupFeatures.RawValue(feature)}"), tours), () => false);
                var center = Center();
                var panel = Panel(center);
                var buttons = Descendants<ButtonBase>(panel).ToList();
                var unnamed = buttons.Count(button => string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(button)));
                report["buttons"] = buttons.Count;
                if (unnamed > 0) failures.Add($"{unnamed} buttons have no name for Narrator");
                var closeButtons = buttons.Where(button => System.Windows.Automation.AutomationProperties.GetName(button).StartsWith("Masquer la suggestion", StringComparison.Ordinal)).ToList();
                if (closeButtons.Count != 4) failures.Add($"{closeButtons.Count} close buttons, not 4");
                // La croix de « Connecter Obsidian ».
                closeButtons.FirstOrDefault(button => System.Windows.Automation.AutomationProperties.GetName(button).Contains("Obsidian", StringComparison.Ordinal))
                    ?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var restarted = Center();
                var afterRestart = restarted.Current();
                report["afterDismissAndRestart"] = afterRestart.Select(card => card.Title).ToArray();
                if (afterRestart.Any(card => card.Feature == SetupFeature.Obsidian)) failures.Add("a dismissed card came back after a restart");
                if (restarted.DismissedCount != 1) failures.Add($"{restarted.DismissedCount} dismissed cards, not 1");

                // « Choisir un fournisseur » ouvre la configuration sans masquer la carte.
                var choose = Descendants<ButtonBase>(Panel(restarted)).FirstOrDefault(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Choisir un fournisseur");
                choose?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (!opened.Contains("configure:aiProvider")) failures.Add("the provider card did not open the provider settings");

                // Le fournisseur est configuré après l’accueil : seule sa visite est proposée, une fois.
                capabilities.Now = SetupCapabilities.None with { HasAiProvider = true };
                var discover = restarted.Current().FirstOrDefault(card => card.Feature == SetupFeature.AiProvider);
                if (discover?.Kind != SetupSuggestionKind.Discover) failures.Add("configuring the provider did not offer its tour");
                var withTour = Panel(restarted);
                DrawThemes(withTour, restarted, folder, "suggestions-visite");
                var launch = Descendants<ButtonBase>(withTour).FirstOrDefault(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Lancer la visite");
                launch?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (!opened.Contains("tour:aiProvider")) failures.Add("the tour button did not start the tour");
                if (restarted.Current().Any(card => card.Feature == SetupFeature.AiProvider)) failures.Add("the tour was offered again after it started");

                // « Réafficher » ramène la carte masquée.
                restarted.ShowDismissedAgain();
                if (!restarted.Current().Any(card => card.Feature == SetupFeature.Obsidian)) failures.Add("show again did not bring the dismissed card back");
                report["calls"] = opened;

                // Les captures : une installation neuve (quatre cartes), en sombre et en clair, à quatre échelles.
                var fresh = new SetupSuggestionCenter(Preferences.InMemory(), new Capabilities(), new DelegateSetupActions(_ => { }, tours), () => false);
                DrawThemes(Panel(fresh), fresh, folder, "suggestions-installation-neuve", scales: [96, 120, 144, 192]);
                var notice = SetupSuggestionsPanel.RequirementNotice(CapabilityRequirements.Missing(AppFunction.Drawings, SetupCapabilities.None)!, "", () => { });
                DrawThemes(notice, null, folder, "avis-fournisseur-ia");
                DrawIslandButton(folder);

                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                report["failures"] = failures;
                exitCode = failures.Count == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "suggestions-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (failures.Count > 0) File.WriteAllLines(Path.Combine(folder, "failures.txt"), failures);
                app.Shutdown(exitCode);
            }
            await Task.CompletedTask;
        };
        app.Run();
        return exitCode;
    }

    private static StackPanel Panel(SetupSuggestionCenter center) =>
        SetupSuggestionsPanel.Build(center.Current(), center.DismissedCount, "", center.Act, center.Dismiss, center.ShowDismissedAgain);

    /// <summary>Dessine <paramref name="content"/> dans une fenêtre de paramètres hors écran, en sombre puis en clair.</summary>
    private static void DrawThemes(FrameworkElement content, SetupSuggestionCenter? center, string folder, string name, int[]? scales = null)
    {
        foreach (var (appearance, suffix) in new[] { (DictationAppearance.Dark, "sombre"), (DictationAppearance.Light, "clair") })
        {
            // Le même contenu ne peut pas avoir deux parents : il est reconstruit pour le second thème.
            var element = suffix == "sombre" ? content : center is not null ? Panel(center) : content;
            Detach(element);
            var settings = new DictationSettings(Preferences.InMemory()) { Appearance = appearance };
            var host = new Border { Padding = new Thickness(24), Width = SheetWidth, Child = element };
            host.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");
            var window = new Window
            {
                Content = host, SizeToContent = SizeToContent.Height, Width = SheetWidth, WindowStyle = WindowStyle.None,
                ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Title = "Sonde des suggestions",
            };
            MainWindowTheme.Install(window, settings);
            window.Show();
            Settle();
            host.UpdateLayout();
            foreach (var dpi in scales ?? [96, 192])
                Save(host, host.ActualWidth, host.ActualHeight, dpi, Path.Combine(folder, $"{name}-{suffix}-{dpi * 100 / 96}.png"));
            window.Content = null;
            window.Close();
        }
    }

    private static void DrawIslandButton(string folder)
    {
        var button = SetupIslandButton.Make(3, () => { });
        if (button is null) return;
        var host = new Border { Background = DS.HUD.IslandBrush, Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(14), Child = button };
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        foreach (var dpi in new[] { 96, 192 }) Save(host, host.ActualWidth, host.ActualHeight, dpi, Path.Combine(folder, $"encoche-bouton-{dpi * 100 / 96}.png"));
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Border border) border.Child = null;
    }

    private static void Settle()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Save(Visual visual, double width, double height, int dpi, string path)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(width * dpi / 96), (int)Math.Ceiling(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(path);
        png.Save(output);
    }
}
