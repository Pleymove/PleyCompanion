// The end-to-end check of progressive insertion (0.14, mission B), run by VoxtralProbe once Voxtral Realtime is loaded:
// the real take controller, the real Windows host (UI Automation, SendInput, the clipboard) and the real Voxtral stream,
// with a recording played at a third of the microphone's pace instead of the microphone (the runner has no microphone,
// and its processor is slower than real time for this model). Each scenario:
//
//   A. Notepad: words land while the recording plays; at release the field holds the take exactly once.
//   B. Notepad, a click elsewhere (the caret goes to the start): typing stops, the person's text is untouched, the rest
//      stays in the bubble.
//   C. Notepad, another window comes in front: typing stops there, nothing lands in the other window.
//   D. A WPF multiline text box (another process, built from source by the probe): words land while it plays.
//   E. A WPF password box: nothing is typed.
//   F. A take cancelled midway: the words already typed stay, nothing more is typed.
//   G. PleyCompanion's own practice box (IInAppDictationTarget, mission D): segments while speaking, the rest at release.
//
// In every scenario the clipboard must still hold what it held before the take. Texts are CI samples (FLEURS), written
// only to the probe's results, never to the app log.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Dictation;

internal static class ProgressiveInsertionProbe
{
    private const int BytesPer100Ms = 16_000 * 2 / 10;
    private const string ClipboardSentinel = "Presse-papiers de la personne : ne pas toucher.";
    private static readonly TimeSpan FinalTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FirstWordsTimeout = TimeSpan.FromSeconds(90);

    private sealed record Scenario(string Name, Func<Context, Task> Run);

    private sealed class Context
    {
        public required Action<bool, string> Check { get; init; }
        public required TextWriter Report { get; init; }
        public required IDictionary<string, object?> Metrics { get; init; }
        public required string Folder { get; init; }
        public required byte[] Speech { get; init; }
        public required Dispatcher Dispatcher { get; init; }
        public required PlatformServices Platform { get; init; }
        public required ReplayCapture Audio { get; init; }
        public required DictationTakeController Controller { get; init; }
        public required DictationOrbState Orb { get; init; }
        public required TakeStore Store { get; init; }
        public string? WpfTarget { get; set; }
        /// <summary>The takes in history before this scenario's take: its own record is the one not among them.</summary>
        public HashSet<Guid> EarlierTakes { get; set; } = [];

        public Task OnMain(Action action) => Dispatcher.InvokeAsync(action).Task;
        public Task<T> OnMain<T>(Func<T> read) => Dispatcher.InvokeAsync(read).Task;
    }

    public static async Task RunAsync(LocalSttModel model, byte[] speech, Action<bool, string> check, TextWriter report,
                                      IDictionary<string, object?> metrics, string folder)
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiThread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "insertion probe UI" };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        var dispatcher = await ready.Task;
        var scratch = Path.Combine(Path.GetTempPath(), $"pley-insertion-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        PlatformServices? platform = null;
        TakeStore? store = null;
        DictationTakeController? controller = null;
        try
        {
            var settings = new DictationSettings(Preferences.InMemory())
            {
                Sounds = false,
                TapKeepsListening = false,
                ReadNearbyText = false,
                PolishWithModel = false,
                PolishOfflineTakes = false,
                ProgressiveInsertion = true,
                LanguageCode = "fr-FR",
            };
            // The model a person would have after the welcome: Voxtral Realtime, selected (shell.json, this CI profile only).
            VoiceModelRuntime.Shared?.SelectRecognizer(model, settings);
            check(settings.Engine == DictationEngineChoice.Parakeet && DictationEngineResolver.EngineCommitsWords(settings.Engine),
                "insertion: Voxtral Realtime selected, the engine declares its final words");
            var audio = new ReplayCapture();
            var orb = new DictationOrbState();
            store = new TakeStore(Path.Combine(scratch, "takes.sqlite"));
            var takes = store;
            controller = await dispatcher.InvokeAsync(() =>
            {
                platform = new PlatformServices(dispatcher);
                var providers = new DictationProviderFactory(platform.OfflineSpeech);
                var capture = new BuddyDictationManager(DictationEngineResolver.MakeProvider(settings.Engine, settings, providers),
                                                        platform.MainThread, () => audio, microphonePermission: null);
                return new DictationTakeController(settings, new DictationSpaceStore(Path.Combine(scratch, "space")), takes, orb, capture,
                                                   WindowsDictationHost.Create(platform), providers, platform.MainThread,
                                                   audioStore: new TakeAudioStore(Path.Combine(scratch, "audio")));
            }).Task;
            // The FLEURS sample is very quiet (its loudest 100 ms reads 0.024 on the orb's meter, under the 0.03 under which
            // a take that typed nothing is dropped as silence): it is played at a microphone's level instead.
            var (loud, gain) = AtMicrophoneLevel(speech);
            report.WriteLine($"      recording played ×{gain:F1}, at a microphone's level");
            var context = new Context
            {
                Check = check, Report = report, Metrics = metrics, Folder = folder, Speech = loud, Dispatcher = dispatcher,
                Platform = platform!, Audio = audio, Controller = controller, Orb = orb, Store = store,
                WpfTarget = BuildWpfTarget(scratch, report),
            };
            Scenario[] scenarios =
            [
                new("A. Bloc-notes", NotepadTakeAsync),
                new("B. Bloc-notes, clic ailleurs", NotepadCaretMovedAsync),
                new("C. Bloc-notes, autre fenêtre devant", NotepadFocusChangedAsync),
                new("D. WPF, zone multiligne", WpfMultilineAsync),
                new("E. WPF, mot de passe", WpfPasswordAsync),
                new("F. Bloc-notes, prise annulée", NotepadCancelledAsync),
                new("G. Zone d’entraînement de PleyCompanion", InAppBoxAsync),
            ];
            foreach (var scenario in scenarios)
            {
                report.WriteLine($"      — {scenario.Name}");
                try
                {
                    await scenario.Run(context);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    check(false, $"insertion {scenario.Name}: {error.GetType().Name}: {error.Message}");
                }
                finally
                {
                    await EndTakeAsync(context);
                    KillAll("notepad");
                    KillAll("PleyInsertionTarget");
                }
            }
        }
        finally
        {
            if (controller is not null) await dispatcher.InvokeAsync(controller.Dispose);
            await dispatcher.InvokeAsync(() => platform?.Dispose());
            store?.Dispose();
            dispatcher.InvokeShutdown();
            try { Directory.Delete(scratch, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------------------------------------ scenarios

    private static async Task NotepadTakeAsync(Context context)
    {
        var notepad = await OpenNotepadAsync(context, "a", "");
        var before = await StartTakeAsync(context);
        var growth = new List<(TimeSpan At, int Length)>();
        var clock = Stopwatch.StartNew();
        var watching = WatchAsync(() => ReadNotepad(notepad), growth, clock, context.Audio.ClipEnded);
        await context.Audio.ClipEnded;
        await Task.Delay(3_000);
        var releasedAt = clock.Elapsed;
        var take = await ReleaseAndWaitAsync(context);
        await watching;
        var typedBeforeRelease = growth.Where(step => step.At < releasedAt).ToList();
        var final = ReadNotepad(notepad) ?? "";
        context.Metrics["insertionNotepad"] = new
        {
            SegmentsBeforeRelease = typedBeforeRelease.Count,
            FirstWordsMs = typedBeforeRelease.FirstOrDefault().At.TotalMilliseconds,
            FinalLatencyMs = take.LatencyMs,
            Characters = final.Length,
            take.Record?.PasteOutcome,
        };
        context.Report.WriteLine($"      {typedBeforeRelease.Count} segment(s) typed before the release, the first after {typedBeforeRelease.FirstOrDefault().At.TotalSeconds:F1} s; final {take.LatencyMs:F0} ms after the release");
        context.Check(typedBeforeRelease.Count >= 1, "insertion A: words typed into Notepad while the recording plays");
        context.Check(take.Record is { Status: TakeStatus.Complete }, $"insertion A: take complete ({take.Record?.PasteOutcome})");
        context.Check(Same(final, take.Record?.FormattedText), $"insertion A: Notepad holds the take once, nothing doubled: « {OneLine(final)} »");
        context.Check(!HasRepeatedRun(final), "insertion A: no word run repeated");
        CheckClipboard(context, before, "A");
    }

    private static async Task NotepadCaretMovedAsync(Context context)
    {
        const string Mine = "Texte de la personne.";
        var notepad = await OpenNotepadAsync(context, "b", Mine + "\r\n");
        var before = await StartTakeAsync(context);
        var firstWords = await WaitForGrowthAsync(() => ReadNotepad(notepad), Normalized(Mine + "\r\n").Length);
        context.Check(firstWords is not null, "insertion B: first words typed");
        // The person clicks at the start of the document (Ctrl+Home, the caret moves away from the inserted words).
        PressCtrlHome();
        await Task.Delay(1_500);
        var take = await ReleaseAndWaitAsync(context);
        var final = Normalized(ReadNotepad(notepad) ?? "");
        context.Report.WriteLine($"      after the move: « {OneLine(final)} »; bubble « {OneLine(take.Bubble ?? "")} »");
        context.Check(final.StartsWith(Normalized(Mine), StringComparison.Ordinal), "insertion B: the person's text is untouched at the start");
        context.Check(take.Record?.PasteOutcome == TakePasteOutcome.LeftInOrb && !string.IsNullOrWhiteSpace(take.Bubble),
            $"insertion B: the rest stays in the bubble ({take.Record?.PasteOutcome}): « {OneLine(take.Bubble ?? "")} »");
        context.Check(!Same(final, Mine + take.Record?.FormattedText), "insertion B: typing stopped (the whole take did not land)");
        CheckClipboard(context, before, "B");
    }

    private static async Task NotepadFocusChangedAsync(Context context)
    {
        if (context.WpfTarget is null)
        {
            context.Check(false, "insertion C: the WPF target could not be built");
            return;
        }
        var notepad = await OpenNotepadAsync(context, "c", "");
        var before = await StartTakeAsync(context);
        var firstWords = await WaitForGrowthAsync(() => ReadNotepad(notepad), 0);
        context.Check(firstWords is not null, "insertion C: first words typed into Notepad");
        var other = await OpenWpfTargetAsync(context, "c", "", focusPassword: false);
        await Task.Delay(2_000);
        var take = await ReleaseAndWaitAsync(context);
        var landedElsewhere = await CloseWpfTargetAsync(other);
        context.Report.WriteLine($"      Notepad « {OneLine(ReadNotepad(notepad) ?? "")} », other window « {OneLine(landedElsewhere.Text)} »");
        context.Check(landedElsewhere.Text.Length == 0, "insertion C: nothing typed into the window that came in front");
        context.Check(take.Record?.PasteOutcome == TakePasteOutcome.LeftInOrb && !string.IsNullOrWhiteSpace(take.Bubble),
            $"insertion C: the rest stays in the bubble ({take.Record?.PasteOutcome})");
        CheckClipboard(context, before, "C");
    }

    private static async Task WpfMultilineAsync(Context context)
    {
        if (context.WpfTarget is null)
        {
            context.Check(false, "insertion D: the WPF target could not be built");
            return;
        }
        const string Mine = "Première ligne.|";
        var target = await OpenWpfTargetAsync(context, "d", Mine, focusPassword: false);
        var before = await StartTakeAsync(context);
        var growth = new List<(TimeSpan At, int Length)>();
        var clock = Stopwatch.StartNew();
        var watching = WatchAsync(() => ReadValue(target.Text), growth, clock, context.Audio.ClipEnded);
        await context.Audio.ClipEnded;
        await Task.Delay(3_000);
        var releasedAt = clock.Elapsed;
        var take = await ReleaseAndWaitAsync(context);
        await watching;
        var result = await CloseWpfTargetAsync(target);
        var typedBeforeRelease = growth.Count(step => step.At < releasedAt);
        context.Report.WriteLine($"      {typedBeforeRelease} segment(s) before the release; box « {OneLine(result.Text)} »");
        context.Check(typedBeforeRelease >= 1, "insertion D: words typed into the WPF box while the recording plays");
        context.Check(Same(result.Text, "Première ligne.\n" + take.Record?.FormattedText), "insertion D: the box holds its first line and the take once");
        CheckClipboard(context, before, "D");
    }

    private static async Task WpfPasswordAsync(Context context)
    {
        if (context.WpfTarget is null)
        {
            context.Check(false, "insertion E: the WPF target could not be built");
            return;
        }
        var target = await OpenWpfTargetAsync(context, "e", "", focusPassword: true);
        var before = await StartTakeAsync(context);
        await context.Audio.ClipEnded;
        await Task.Delay(3_000);
        var take = await ReleaseAndWaitAsync(context);
        var result = await CloseWpfTargetAsync(target);
        context.Report.WriteLine($"      password box {result.Password.Length} character(s), take « {OneLine(take.Record?.FormattedText ?? "")} », outcome {take.Record?.PasteOutcome}");
        context.Check(take.Record is { FormattedText.Length: > 0 }, "insertion E: the take was heard (its words are in history)");
        context.Check(take.Record?.PasteOutcome == TakePasteOutcome.LeftInOrb, $"insertion E: the words stay in the bubble ({take.Record?.PasteOutcome})");
        context.Check(result.Password.Length == 0 && result.Text.Length == 0, "insertion E: nothing typed or pasted into the password box");
        CheckClipboard(context, before, "E");
    }

    private static async Task NotepadCancelledAsync(Context context)
    {
        var notepad = await OpenNotepadAsync(context, "f", "");
        var before = await StartTakeAsync(context);
        var firstWords = await WaitForGrowthAsync(() => ReadNotepad(notepad), 0);
        context.Check(firstWords is not null, "insertion F: first words typed");
        var atCancel = ReadNotepad(notepad) ?? "";
        await context.OnMain(() => context.Controller.CancelTake("Annulée"));
        await WaitUntilAsync(() => context.OnMain(() => context.Controller.State == DictationTakeController.TakeState.Idle).Result, TimeSpan.FromSeconds(30));
        await Task.Delay(3_000);
        var after = ReadNotepad(notepad) ?? "";
        context.Report.WriteLine($"      at the cancel « {OneLine(atCancel)} », 3 s later « {OneLine(after)} »");
        // A segment already on its way when the cancel came may still land; nothing after it.
        context.Check(after.Length - atCancel.Length <= 80 && after.StartsWith(atCancel, StringComparison.Ordinal),
            "insertion F: nothing more typed after the cancel");
        CheckClipboard(context, before, "F");
    }

    private static async Task InAppBoxAsync(Context context)
    {
        var practice = await context.OnMain(() => new PracticeWindow());
        using var registration = InAppDictationTargets.Register(practice);
        await context.OnMain(practice.Show);
        await Task.Delay(500);
        ForceForeground(await context.OnMain(practice.Handle));
        await context.OnMain(practice.FocusBox);
        await Task.Delay(500);
        var before = await StartTakeAsync(context);
        await context.Audio.ClipEnded;
        await Task.Delay(3_000);
        var take = await ReleaseAndWaitAsync(context);
        var segments = await context.OnMain(() => practice.Segments.ToList());
        var text = await context.OnMain(() => practice.Text);
        await context.OnMain(practice.Close);
        context.Report.WriteLine($"      {segments.Count(segment => !segment.IsFinal)} segment(s) while speaking, {segments.Count(segment => segment.IsFinal)} final; box « {OneLine(text)} »");
        context.Check(segments.Count(segment => !segment.IsFinal) >= 1, "insertion G: segments handed to the practice box while speaking");
        context.Check(segments.Count(segment => segment.IsFinal) <= 1 && segments.Select(segment => segment.TakeId).Distinct().Count() == 1,
            "insertion G: one take, at most one final segment");
        context.Check(Same(text, take.Record?.FormattedText), "insertion G: the practice box holds the take once");
        CheckClipboard(context, before, "G");
    }

    // ------------------------------------------------------------------------------------------------ take driving

    private sealed record TakeOutcome(TakeRecord? Record, string? Bubble, double LatencyMs);

    /// <summary>Puts the sentinel on the clipboard, presses the dictation key and waits for the microphone.</summary>
    private static async Task<uint> StartTakeAsync(Context context)
    {
        context.Platform.Clipboard.SetText(ClipboardSentinel);
        context.EarlierTakes = context.Store.Recent().Select(take => take.Id).ToHashSet();
        context.Audio.Clip = context.Speech;
        context.Audio.MillisecondsPer100Ms = 300;
        await context.OnMain(() => context.Controller.Handle(CompanionShortcutEvent.DictationPressed));
        await WaitUntilAsync(() => context.OnMain(() => context.Controller.State == DictationTakeController.TakeState.Listening).Result, TimeSpan.FromSeconds(20));
        return context.Platform.Clipboard.SequenceNumber;
    }

    private static async Task<TakeOutcome> ReleaseAndWaitAsync(Context context)
    {
        var released = Stopwatch.StartNew();
        await context.OnMain(() => context.Controller.Handle(CompanionShortcutEvent.DictationReleased(wasTap: false)));
        await WaitUntilAsync(() => context.OnMain(() => context.Controller.State == DictationTakeController.TakeState.Idle).Result, FinalTimeout);
        var latency = released.Elapsed.TotalMilliseconds;
        // Typing the rest and the paste check finish just after Idle.
        await Task.Delay(1_500);
        var record = context.Store.Recent().FirstOrDefault(take => !context.EarlierTakes.Contains(take.Id));
        var bubble = await context.OnMain(() => context.Orb.IsBoxOpen ? context.Orb.BoxText : null);
        if (record is null)
        {
            // Why no take was recorded: the orb's state and the controller's own log lines (they hold no dictated text).
            var phase = await context.OnMain(() => $"{context.Orb.Phase} · {context.Orb.BoxReason}");
            context.Report.WriteLine($"      no take recorded; orb: {phase}");
            try
            {
                foreach (var line in File.ReadLines(AppLog.FilePath).Where(line => line.Contains("take ") || line.Contains("dictation")).TakeLast(15))
                    context.Report.WriteLine($"      log: {line}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return new TakeOutcome(record, bubble, latency);
    }

    private static async Task EndTakeAsync(Context context)
    {
        try
        {
            if (await context.OnMain(() => context.Controller.State != DictationTakeController.TakeState.Idle))
                await context.OnMain(() => context.Controller.CancelTake("Fin du scénario", quiet: true));
            await WaitUntilAsync(() => context.OnMain(() => context.Controller.State == DictationTakeController.TakeState.Idle).Result, TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException) { }
        await context.OnMain(() => context.Orb.IsBoxOpen = false);
    }

    private static void CheckClipboard(Context context, uint sequenceAtStart, string scenario)
    {
        var now = context.Platform.Clipboard.GetText();
        context.Check(now == ClipboardSentinel, $"insertion {scenario}: the clipboard still holds the person's text"
            + (context.Platform.Clipboard.SequenceNumber == sequenceAtStart ? "" : " (it was written and restored)"));
    }

    // ------------------------------------------------------------------------------------------------ Notepad

    private static async Task<AutomationElement> OpenNotepadAsync(Context context, string name, string content)
    {
        KillAll("notepad");
        var file = Path.Combine(context.Folder, $"insertion-{name}.txt");
        File.WriteAllText(file, content);
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true });
        var window = await FindWindowAsync(title => title.Contains($"insertion-{name}", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(15));
        ForceForeground(window);
        await Task.Delay(1_000);
        var editor = await Task.Run(() => UiaSupport.Safe(() => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))))
            ?? throw new InvalidOperationException("Notepad shows no text area.");
        await Task.Run(() => UiaSupport.Safe(() => { editor.SetFocus(); return true; }));
        PressCtrlEnd();
        await Task.Delay(300);
        context.Report.WriteLine($"      Notepad text area: {UiaSupport.Safe(() => editor.Current.ControlType.ProgrammaticName)}, {UiaSupport.Safe(() => editor.Current.ClassName)}");
        return editor;
    }

    private static string? ReadNotepad(AutomationElement editor) => ReadValue(editor);

    private static string? ReadValue(AutomationElement element) => UiaSupport.Safe<string?>(() =>
    {
        if (UiaSupport.TextPatternOf(element) is { } text) return text.DocumentRange.GetText(-1);
        return UiaSupport.ValuePatternOf(element)?.Current.Value;
    });

    // ------------------------------------------------------------------------------------------------ WPF target

    private sealed record WpfTarget(Process Process, AutomationElement Text, string ResultFile);

    private sealed record WpfResult(string Text, string Password);

    private const string WpfTargetSource = """
        using System;
        using System.IO;
        using System.Windows;
        using System.Windows.Automation;
        using System.Windows.Controls;

        public static class Program
        {
            [STAThread]
            public static void Main(string[] args)
            {
                var output = args[0];
                var app = new Application();
                var window = new Window { Title = "PleyInsertionTarget " + args[1], Width = 640, Height = 420, Left = 140, Top = 140,
                                          WindowStartupLocation = WindowStartupLocation.Manual };
                var panel = new StackPanel { Margin = new Thickness(12) };
                var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220,
                                         Text = args.Length > 2 ? args[2].Replace("|", "\n") : "" };
                AutomationProperties.SetAutomationId(text, "ProbeText");
                var password = new PasswordBox { Margin = new Thickness(0, 12, 0, 0) };
                AutomationProperties.SetAutomationId(password, "ProbePassword");
                panel.Children.Add(text);
                panel.Children.Add(password);
                window.Content = panel;
                window.Loaded += delegate { text.Focus(); text.CaretIndex = text.Text.Length; };
                window.Closing += delegate { File.WriteAllText(output, text.Text.Replace("\r\n", "\n") + "\u0001" + password.Password); };
                app.Run(window);
            }
        }
        """;

    /// <summary>
    /// A tiny WPF app in its own process (PleyCompanion's own windows and PowerShell are never typed into live), compiled
    /// by the .NET Framework's csc that ships with Windows. Null when it cannot be built.
    /// </summary>
    private static string? BuildWpfTarget(string scratch, TextWriter report)
    {
        var framework = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319");
        var compiler = Path.Combine(framework, "csc.exe");
        if (!File.Exists(compiler))
        {
            report.WriteLine("      WPF target: no csc.exe in the .NET Framework folder");
            return null;
        }
        var source = Path.Combine(scratch, "PleyInsertionTarget.cs");
        var output = Path.Combine(scratch, "PleyInsertionTarget.exe");
        File.WriteAllText(source, WpfTargetSource);
        var wpf = Path.Combine(framework, "WPF");
        var references = string.Join(" ", new[]
        {
            Path.Combine(wpf, "PresentationFramework.dll"), Path.Combine(wpf, "PresentationCore.dll"), Path.Combine(wpf, "WindowsBase.dll"),
            Path.Combine(wpf, "UIAutomationProvider.dll"), Path.Combine(wpf, "UIAutomationTypes.dll"), Path.Combine(framework, "System.Xaml.dll"),
        }.Select(path => $"/r:\"{path}\""));
        using var process = Process.Start(new ProcessStartInfo(compiler, $"/nologo /target:winexe /out:\"{output}\" {references} \"{source}\"")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        })!;
        var log = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(60_000);
        if (process.ExitCode == 0 && File.Exists(output)) return output;
        report.WriteLine($"      WPF target not built: {log.Trim()}");
        return null;
    }

    private static async Task<WpfTarget> OpenWpfTargetAsync(Context context, string name, string text, bool focusPassword)
    {
        var resultFile = Path.Combine(Path.GetDirectoryName(context.WpfTarget)!, $"wpf-{name}.txt");
        File.Delete(resultFile);
        var process = Process.Start(new ProcessStartInfo(context.WpfTarget!, $"\"{resultFile}\" {name} \"{text}\"") { UseShellExecute = false })!;
        var window = await FindWindowAsync(title => title == $"PleyInsertionTarget {name}", TimeSpan.FromSeconds(20));
        ForceForeground(window);
        await Task.Delay(800);
        var root = AutomationElement.FromHandle(window);
        AutomationElement Find(string id) => UiaSupport.Safe(() => root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)))
            ?? throw new InvalidOperationException($"The WPF target has no {id}.");
        var box = await Task.Run(() => Find("ProbeText"));
        var focused = focusPassword ? await Task.Run(() => Find("ProbePassword")) : box;
        await Task.Run(() => UiaSupport.Safe(() => { focused.SetFocus(); return true; }));
        if (!focusPassword) PressCtrlEnd();
        await Task.Delay(300);
        return new WpfTarget(process, box, resultFile);
    }

    private static async Task<WpfResult> CloseWpfTargetAsync(WpfTarget target)
    {
        target.Process.CloseMainWindow();
        await target.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var written = File.Exists(target.ResultFile) ? File.ReadAllText(target.ResultFile) : "\u0001";
        var parts = written.Split('\u0001');
        return new WpfResult(parts[0], parts.Length > 1 ? parts[1] : "");
    }

    // ------------------------------------------------------------------------------------------------ the practice box

    /// <summary>PleyCompanion's own text box taking dictations directly, as the welcome's practice will (mission D).</summary>
    private sealed class PracticeWindow : System.Windows.Window, IInAppDictationTarget
    {
        private readonly System.Windows.Controls.TextBox box = new() { AcceptsReturn = true, TextWrapping = System.Windows.TextWrapping.Wrap };

        public PracticeWindow()
        {
            Title = "Pley practice";
            Width = 560;
            Height = 320;
            Left = 160;
            Top = 160;
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            Content = box;
        }

        public List<DictatedSegment> Segments { get; } = [];

        public string Text => box.Text;

        public nint Handle() => new System.Windows.Interop.WindowInteropHelper(this).Handle;

        public void FocusBox()
        {
            Activate();
            box.Focus();
            System.Windows.Input.Keyboard.Focus(box);
        }

        public bool HasKeyboardFocus => IsActive && box.IsKeyboardFocusWithin;

        public void Insert(DictatedSegment segment)
        {
            Segments.Add(segment);
            var caret = box.CaretIndex;
            box.Text = box.Text.Insert(caret, segment.Text);
            box.CaretIndex = caret + segment.Text.Length;
        }
    }

    // ------------------------------------------------------------------------------------------------ the recording

    /// <summary>The microphone replaced by a recording, at a chosen pace, then silence until the take stops.</summary>
    private sealed class ReplayCapture : IAudioCapture
    {
        private CancellationTokenSource? running;
        private TaskCompletionSource clipEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public byte[] Clip { get; set; } = [];
        public int MillisecondsPer100Ms { get; set; } = 100;
        public Task ClipEnded => clipEnded.Task;
        public bool IsCapturing => running is not null;
        public float CurrentLevel { get; private set; }
        public event Action<AudioFrame>? FramesAvailable;
        /// <summary>A recording never stops by itself (the manager reads any raise as a lost microphone).</summary>
        public event Action<Exception?>? CaptureStopped { add { } remove { } }

        public Task<AudioCaptureStartResult> StartAsync(AudioCaptureOptions options, CancellationToken cancellationToken = default)
        {
            Stop();
            var stop = new CancellationTokenSource();
            running = stop;
            clipEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ended = clipEnded;
            var clip = Clip;
            var pace = MillisecondsPer100Ms;
            _ = Task.Run(async () =>
            {
                var clock = Stopwatch.StartNew();
                for (var index = 0; !stop.IsCancellationRequested; index++)
                {
                    var offset = index * BytesPer100Ms;
                    var pcm = offset < clip.Length ? clip[offset..Math.Min(clip.Length, offset + BytesPer100Ms)] : new byte[BytesPer100Ms];
                    if (offset >= clip.Length) ended.TrySetResult();
                    FramesAvailable?.Invoke(Frame(pcm));
                    var due = TimeSpan.FromMilliseconds((index + 1) * pace);
                    if (due > clock.Elapsed)
                    {
                        try { await Task.Delay(due - clock.Elapsed, stop.Token); }
                        catch (OperationCanceledException) { break; }
                    }
                }
                ended.TrySetResult();
            });
            return Task.FromResult(new AudioCaptureStartResult("enregistrement de test", "replay", "Enregistrement de test", false, false));
        }

        public void Stop()
        {
            var stop = Interlocked.Exchange(ref running, null);
            if (stop is null) return;
            stop.Cancel();
            stop.Dispose();
        }

        public void Dispose() => Stop();

        private AudioFrame Frame(byte[] pcm)
        {
            var samples = new float[pcm.Length / 2];
            double sum = 0;
            for (var index = 0; index < samples.Length; index++)
            {
                samples[index] = BitConverter.ToInt16(pcm, index * 2) / 32768f;
                sum += samples[index] * samples[index];
            }
            var level = (float)Math.Clamp(Math.Sqrt(sum / Math.Max(1, samples.Length)) * 10.2, 0, 1);
            CurrentLevel = level;
            return new AudioFrame(samples, pcm, 16_000, level);
        }
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>The recording amplified so its loudest sample reaches about half of full scale (at most ×10).</summary>
    private static (byte[] Pcm, double Gain) AtMicrophoneLevel(byte[] pcm16)
    {
        var peak = 1;
        for (var index = 0; index + 1 < pcm16.Length; index += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(pcm16, index)));
        var gain = Math.Clamp(16_000.0 / peak, 1, 10);
        var louder = new byte[pcm16.Length];
        for (var index = 0; index + 1 < pcm16.Length; index += 2)
        {
            var sample = (short)Math.Clamp(Math.Round(BitConverter.ToInt16(pcm16, index) * gain), short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(louder.AsSpan(index, 2), sample);
        }
        return (louder, gain);
    }

    /// <summary>Records each time the text grows, until <paramref name="until"/> completes and 8 s more pass.</summary>
    private static async Task WatchAsync(Func<string?> read, List<(TimeSpan At, int Length)> growth, Stopwatch clock, Task until)
    {
        var last = (read() ?? "").Length;
        var stopAt = TimeSpan.MaxValue;
        while (clock.Elapsed < stopAt)
        {
            if (until.IsCompleted && stopAt == TimeSpan.MaxValue) stopAt = clock.Elapsed + TimeSpan.FromSeconds(8);
            var now = (await Task.Run(read) ?? "").Length;
            if (now > last)
            {
                lock (growth) growth.Add((clock.Elapsed, now));
                last = now;
            }
            await Task.Delay(150);
        }
    }

    /// <summary>The text once it is longer than <paramref name="startLength"/> (line endings counted as one), or null.</summary>
    private static async Task<string?> WaitForGrowthAsync(Func<string?> read, int startLength)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < FirstWordsTimeout)
        {
            var now = await Task.Run(read) ?? "";
            if (Normalized(now).Length > startLength) return now;
            await Task.Delay(150);
        }
        return null;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!await Task.Run(condition))
        {
            if (clock.Elapsed > timeout) throw new TimeoutException($"waited {timeout.TotalSeconds:F0} s");
            await Task.Delay(100);
        }
    }

    private static async Task<nint> FindWindowAsync(Func<string, bool> title, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            nint found = 0;
            EnumWindows((window, _) =>
            {
                if (!IsWindowVisible(window)) return true;
                var length = GetWindowTextLength(window);
                if (length == 0) return true;
                var buffer = new char[length + 1];
                var read = GetWindowText(window, buffer, buffer.Length);
                if (!title(new string(buffer, 0, read))) return true;
                found = window;
                return false;
            }, 0);
            if (found != 0) return found;
            await Task.Delay(200);
        }
        throw new TimeoutException("window not found");
    }

    /// <summary>Same letters and digits, without case, accents or spacing (French typography, line endings).</summary>
    private static bool Same(string? actual, string? expected) =>
        expected is not null && CaretContinuity.Folded(actual ?? "") == CaretContinuity.Folded(expected) && CaretContinuity.Folded(expected).Length > 0;

    /// <summary>A run of four words or more that comes twice in a row: the sign of a duplicated segment.</summary>
    private static bool HasRepeatedRun(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(CaretContinuity.Folded).Where(word => word.Length > 0).ToArray();
        for (var size = 4; size <= words.Length / 2; size++)
            for (var start = 0; start + 2 * size <= words.Length; start++)
                if (words.AsSpan(start, size).SequenceEqual(words.AsSpan(start + size, size))) return true;
        return false;
    }

    private static string Normalized(string text) => text.Replace("\r\n", "\n").Replace('\u202F', ' ').Replace('\u00A0', ' ');

    private static string OneLine(string text) => Normalized(text).Replace('\n', '⏎');

    private static void KillAll(string processName)
    {
        foreach (var process in Process.GetProcessesByName(processName))
        {
            try { process.Kill(true); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally { process.Dispose(); }
        }
    }

    private static void ForceForeground(nint window)
    {
        var front = GetForegroundWindow();
        var frontThread = front == 0 ? 0 : GetWindowThreadProcessId(front, out _);
        var ownThread = GetCurrentThreadId();
        var attached = frontThread != 0 && frontThread != ownThread && AttachThreadInput(ownThread, frontThread, true);
        try
        {
            ShowWindow(window, SW_RESTORE);
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(ownThread, frontThread, false);
        }
    }

    private static void PressCtrlHome() => PressWithControl(VK_HOME);

    private static void PressCtrlEnd() => PressWithControl(VK_END);

    private static void PressWithControl(byte key)
    {
        keybd_event(VK_CONTROL, 0, 0, 0);
        keybd_event(key, 0, KEYEVENTF_EXTENDEDKEY, 0);
        keybd_event(key, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, 0);
        keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, 0);
        Thread.Sleep(100);
    }

    private const byte VK_CONTROL = 0x11;
    private const byte VK_END = 0x23;
    private const byte VK_HOME = 0x24;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int SW_RESTORE = 9;

    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, [Out] char[] text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, nuint extraInfo);
}
