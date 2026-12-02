// The window a routine runs in: its steps as the preview shows them (sensitive ones marked), then each step's state
// as it runs, « Annuler » while it runs and « Fermer » after. A routine with a problem does not start: the window
// shows what to fix and offers « Modifier ». Sensitive steps are asked about one by one (ActionRegistry.RunAsync).
// It closes itself a few seconds after a run where everything succeeded.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Routines;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Routines;

internal sealed class RoutineRunWindow : Window
{
    private readonly Routine routine;
    private readonly ActionRegistry registry;
    private readonly RoutineRunner runner;
    private readonly Func<ActionDefinition, string, Task<bool>> confirm;
    private readonly StackPanel lines;
    private readonly TextBlock summary;
    private readonly Button cancelButton;
    private readonly Button closeButton;
    private readonly Button editButton;
    private readonly List<(TextBlock Glyph, TextBlock Message)> rows = [];
    private readonly CancellationTokenSource cancellation = new();
    private readonly DispatcherTimer autoClose;
    private bool running;

    public RoutineRunWindow(Routine routine, ActionRegistry registry, RoutineRunner runner, Preferences preferences,
        Func<ActionDefinition, string, Task<bool>> confirm, Action<Routine>? edit)
    {
        this.routine = routine;
        this.registry = registry;
        this.runner = runner;
        this.confirm = confirm;
        RoutineUi.Prepare(this, $"{routine.Name} · Routine · PleyCompanion", 520, 440);
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = true;

        var plan = RoutinePlan.Build(routine, registry);
        var header = RoutineUi.Header(this, "routine", routine.Name);
        lines = new StackPanel { Margin = new Thickness(22, 14, 22, 0) };
        foreach (var line in plan.Lines)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var glyph = RoutineUi.Glyph(RoutineUi.StateGlyph(RoutineStepState.Pending), 14);
            glyph.Width = 24;
            glyph.VerticalAlignment = VerticalAlignment.Top;
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);
            var texts = new StackPanel();
            var title = line.Label is { Length: > 0 } label ? $"{line.Number}. {label} · {line.Description}" : $"{line.Number}. {line.Description}";
            texts.Children.Add(RoutineUi.Text(title, 13, "Pley.Text"));
            var note = line.IsSensitive ? "Demande une confirmation." : !line.IsAvailable ? "Indisponible : extension désactivée." : "";
            var message = RoutineUi.Caption(this, string.Join(" ", new[] { note }.Concat(line.Errors).Where(t => t.Length > 0)));
            if (line.IsSensitive || !line.IsValid) message.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
            texts.Children.Add(message);
            row.Children.Add(texts);
            lines.Children.Add(row);
            rows.Add((glyph, message));
        }
        var scroller = new ScrollViewer { Content = lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        summary = RoutineUi.Caption(this, plan.CanRun ? "Démarrage…" : "À corriger avant de lancer : " + string.Join(" ", plan.Errors));
        summary.Margin = new Thickness(22, 8, 22, 0);
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        if (!plan.CanRun) summary.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");

        cancelButton = RoutineUi.AccentButton("", "Annuler");
        cancelButton.Click += (_, _) => { cancellation.Cancel(); summary.Text = "Annulation après l’étape en cours…"; cancelButton.IsEnabled = false; };
        closeButton = RoutineUi.AccentButton("", "Fermer", accent: false);
        closeButton.Click += (_, _) => Close();
        editButton = RoutineUi.AccentButton("", "Modifier", accent: false);
        editButton.Margin = new Thickness(0, 0, 8, 0);
        editButton.Visibility = edit is null ? Visibility.Collapsed : Visibility.Visible;
        editButton.Click += (_, _) => { Close(); edit?.Invoke(routine); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(22, 12, 22, 16) };
        buttons.Children.Add(editButton);
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(closeButton);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(summary, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(buttons);
        root.Children.Add(summary);
        root.Children.Add(scroller);
        Content = RoutineUi.Frame(this, root);

        autoClose = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        autoClose.Tick += (_, _) => { autoClose.Stop(); Close(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (running) cancellation.Cancel(); else Close();
            e.Handled = true;
        };
        Closing += (_, _) => cancellation.Cancel();
        Closed += (_, _) => { autoClose.Stop(); cancellation.Dispose(); };
        PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

        cancelButton.Visibility = plan.CanRun ? Visibility.Visible : Visibility.Collapsed;
        if (plan.CanRun) Loaded += async (_, _) => await RunAsync();
    }

    /// <summary>The last run's result, for the probe.</summary>
    internal RoutineRunResult? Result { get; private set; }

    internal Task Finished => finished.Task;
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync()
    {
        running = true;
        try
        {
            // Created here, so each step is shown on the UI thread; the steps themselves run on a worker thread, so a
            // slow action (a network folder that does not answer) never freezes the window nor its « Annuler » button.
            var progress = new Progress<RoutineProgress>(Show);
            var token = cancellation.Token;
            Result = await Task.Run(() => runner.RunAsync(routine, registry, progress, confirm, token));
            summary.Text = Result.Message;
            if (!Result.Succeeded) summary.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
            AppLog.Write($"routine: run ended, {Result.SucceededCount}/{Result.Steps.Count} steps, cancelled {Result.Cancelled}");
            if (Result.Succeeded) autoClose.Start();
        }
        catch (Exception error)
        {
            AppLog.Write($"routine: run failed: {error.GetType().Name}");
            summary.Text = "La routine s’est arrêtée sur une erreur inattendue.";
        }
        finally
        {
            running = false;
            cancelButton.Visibility = Visibility.Collapsed;
            finished.TrySetResult();
        }
    }

    private void Show(RoutineProgress progress)
    {
        if (progress.Index < 0 || progress.Index >= rows.Count) return;
        var (glyph, message) = rows[progress.Index];
        glyph.Text = RoutineUi.StateGlyph(progress.State);
        glyph.SetResourceReference(TextBlock.ForegroundProperty, progress.State switch
        {
            RoutineStepState.Succeeded => "Pley.Text",
            RoutineStepState.Failed or RoutineStepState.Running => "Pley.Accent",
            _ => "Pley.Text.Secondary",
        });
        if (progress.Message.Length > 0) message.Text = progress.Message;
        if (progress.State == RoutineStepState.Running) summary.Text = $"Étape {progress.Number} sur {progress.Total}…";
    }
}
