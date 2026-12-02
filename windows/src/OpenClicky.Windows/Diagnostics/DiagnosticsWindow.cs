// Mission 9 (0.14): « Diagnostic », a local page that says what runs and what went wrong: component versions,
// voice models, shortcuts, processes and the recent errors of app.log. What it shows stays on this PC. « Copier »
// and « Exporter » hand out the anonymized report only (DiagnosticExport: no key, no screen content, no
// transcription, no user name or personal path), and refuse to when something personal is still found.
// Graphite and violet through the Pley.* resources; high contrast follows the system brushes.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Windows.Diagnostics;

internal sealed class DiagnosticsWindow : Window
{
    private readonly DiagnosticsSources sources;
    private readonly StackPanel body = new() { Margin = new Thickness(24, 8, 24, 24) };
    private readonly TextBlock status = new() { Margin = new Thickness(24, 0, 24, 8), TextWrapping = TextWrapping.Wrap };
    private DiagnosticReport? report;
    private bool loading;

    public DiagnosticsWindow(DiagnosticsSources sources)
    {
        this.sources = sources;
        Title = "Diagnostic · PleyCompanion";
        Width = 720;
        Height = 760;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(DiagnosticsWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        FontSize = 13;
        status.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");

        var header = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        header.Children.Add(new TextBlock { Text = "Diagnostic", FontSize = 22, FontWeight = FontWeights.SemiBold });
        var intro = new TextBlock
        {
            Text = "État de PleyCompanion sur ce PC. Rien n’est envoyé. L’export retire les clés, les chemins personnels, les adresses et les textes cités.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        header.Children.Add(intro);

        var buttons = new WrapPanel { Margin = new Thickness(24, 4, 24, 8) };
        buttons.Children.Add(Button("Actualiser", (_, _) => _ = RefreshAsync()));
        buttons.Children.Add(Button("Copier le rapport anonymisé", (_, _) => _ = CopyAnonymizedAsync()));
        buttons.Children.Add(Button("Exporter…", (_, _) => _ = ExportAnonymizedAsync()));
        buttons.Children.Add(Button("Ouvrir le dossier des journaux", (_, _) => OpenLogs()));

        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(status, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(buttons);
        layout.Children.Add(status);
        layout.Children.Add(scroll);
        Content = layout;
        Loaded += (_, _) => _ = RefreshAsync();
    }

    /// <summary>The report on screen, once loaded (the probe reads it).</summary>
    public DiagnosticReport? Report => report;

    public async Task RefreshAsync()
    {
        if (loading) return;
        loading = true;
        status.Text = "Lecture de l’état…";
        try
        {
            report = await DiagnosticsCollector.CollectAsync(sources, Dispatcher);
            Show(report);
            status.Text = $"Mis à jour à {report.CreatedAt:HH:mm:ss}.";
        }
        catch (Exception error)
        {
            AppLog.Write($"diagnostics: report failed: {error.GetType().Name}");
            status.Text = "Le diagnostic n’a pas pu être lu. Réessayez avec Actualiser.";
        }
        finally
        {
            loading = false;
        }
    }

    private void Show(DiagnosticReport shown)
    {
        body.Children.Clear();
        foreach (var section in shown.Sections)
        {
            body.Children.Add(SectionTitle(section.Title));
            foreach (var item in section.Items) body.Children.Add(Row(item.Label, item.Value, item.State));
        }
        body.Children.Add(SectionTitle("Erreurs récentes"));
        if (shown.RecentProblems.Count == 0) body.Children.Add(Row("Journal", "aucune erreur récente", "ok"));
        foreach (var problem in shown.RecentProblems)
        {
            var when = problem.Time is { } time ? time.ToLocalTime().ToString("dd/MM HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";
            var count = problem.Count > 1 ? $" (×{problem.Count})" : "";
            body.Children.Add(Row($"{when} · {problem.Area}{count}", problem.Message, "warning"));
        }
    }

    private async Task CopyAnonymizedAsync()
    {
        if (await AnonymizedAsync() is not { } text) return;
        try
        {
            Clipboard.SetText(text);
            status.Text = "Rapport anonymisé copié.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            status.Text = "Le presse-papiers est occupé. Réessayez.";
        }
    }

    /// <summary>
    /// The file is written off the UI thread (Codex review, PR #47): a slow or unreachable network folder chosen in the
    /// dialog must not freeze the launcher and every other window, which share this thread.
    /// </summary>
    private async Task ExportAnonymizedAsync()
    {
        if (await AnonymizedAsync() is not { } text) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = DiagnosticExport.FileName(DateTimeOffset.Now),
            Filter = "Texte (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        status.Text = "Enregistrement…";
        try
        {
            await Task.Run(() => File.WriteAllTextAsync(path, text));
            status.Text = "Rapport anonymisé enregistré.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            status.Text = "Le fichier n’a pas pu être écrit. Choisissez un autre dossier.";
        }
        catch (Exception error)
        {
            AppLog.Write($"diagnostics: export failed: {error.GetType().Name}");
            status.Text = "Le fichier n’a pas pu être écrit.";
        }
    }

    /// <summary>The anonymized report (built on a worker), or null (and why, on screen) when there is none yet or it is not clean.</summary>
    private async Task<string?> AnonymizedAsync()
    {
        if (report is not { } current)
        {
            status.Text = "Le diagnostic est encore en lecture.";
            return null;
        }
        try
        {
            var context = DiagnosticScrubContext.Current();
            return await Task.Run(() => DiagnosticExport.Build(current, context));
        }
        catch (InvalidOperationException)
        {
            status.Text = "Export refusé : une donnée personnelle n’a pas pu être retirée. Rien n’a été copié.";
            return null;
        }
        catch (Exception error)
        {
            AppLog.Write($"diagnostics: anonymization failed: {error.GetType().Name}");
            status.Text = "Le rapport anonymisé n’a pas pu être préparé.";
            return null;
        }
    }

    private void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(OpenClickyPaths.LogsDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { OpenClickyPaths.LogsDirectory } });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            status.Text = "Le dossier des journaux n’a pas pu être ouvert.";
        }
    }

    private static Button Button(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 6, 12, 6) };
        button.Click += click;
        return button;
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 18, 0, 6),
    };

    private static FrameworkElement Row(string label, string value, string? state)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        switch (state)
        {
            case "ok": dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Pley.Accent"); break;
            case "warning":
            case "error": dot.Fill = SystemParameters.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(Color.FromRgb(0xE0, 0x9A, 0x3E)); break;
            default: dot.Fill = Brushes.Transparent; break;
        }
        var name = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var shown = new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap };
        shown.SetResourceReference(ForegroundProperty, "Pley.Text");
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(shown, 2);
        grid.Children.Add(dot);
        grid.Children.Add(name);
        grid.Children.Add(shown);
        return grid;
    }
}
