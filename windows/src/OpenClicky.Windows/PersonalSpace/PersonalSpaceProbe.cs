// The Espace personnel's probe for the CI: « PleyCompanion.exe --pley-smoke-personal-space <dossier> ». It runs on a
// temporary profile and a temporary vault inside the folder (no real profile read or written, no network, no Obsidian
// install), with the real NoteVaultBridge, the real Pley Memory and Pley Tasks services, and checks:
//   - the preview writes nothing; the migration backs the notes up, writes one file per note, adopts the Markdown
//     note already in the folder, is verified, and only then makes the vault the notes' source of truth;
//   - an edit in Obsidian comes back into the note, an edit in PleyCompanion goes to the file (Obsidian's properties
//     kept), no duplicate after several passes, a file deleted in Obsidian sends its note to the bin;
//   - a vault that is no longer reachable is shown as such, nothing is recreated, the notes stay; it comes back;
//   - « Garder mes notes sur ce PC » leaves the files in the vault and gives the notes back to PleyCompanion;
//   - the Espace personnel page and the nine pages of the Obsidian tour are drawn at 100, 125, 150 and 200 %, in
//     French and without OpenClicky.
// The welcome's probe (--pley-smoke-onboarding) also uses OnboardingServices and CaptureStatesAsync for step 6.
// Results: <dossier>\personal-space-report.json and PNG, or error.txt.

using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Windows.Onboarding;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.PersonalSpace;

internal static class PersonalSpaceProbe
{
    public const string Argument = "--pley-smoke-personal-space";

    // « Pley Memory » and « Pley Vault » (the vault created by default) are names, not English sentences.
    private static readonly Regex English = new(@"\b(the|your|you|with|click|settings|welcome|press|next|skip|later|download|cancel|notes folder)\b", RegexOptions.IgnoreCase);

    // MARK: - Step 6 of the welcome's probe

    private static ProbeSpace? onboardingSpace;

    /// <summary>For the welcome's probe: services over a temporary profile and vault, created once.</summary>
    internal static PersonalSpaceServices? OnboardingServices()
    {
        try
        {
            onboardingSpace ??= ProbeSpace.Create(Path.Combine(Path.GetTempPath(), $"pley-accueil-espace-{Environment.ProcessId}"), Dispatcher.CurrentDispatcher);
            return onboardingSpace.Services;
        }
        catch (Exception error)
        {
            AppLog.Write($"personal space probe: services not created ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>For the welcome's probe, after step 6 is drawn: the Obsidian tour's nine pages, then back to the step.</summary>
    internal static async Task CaptureStatesAsync(OnboardingWindow window, Func<string, Task> capture)
    {
        if (FindButton(window, MemoryStepTexts.SetupButton) is not { } setup) return;
        setup.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Settle();
        if (Find<ObsidianTourView>(window) is not { } view) return;
        foreach (var step in ObsidianTour.AllSteps)
        {
            view.GoTo(step);
            await Settle();
            await capture($"obsidian-{(int)step + 1:00}-{ObsidianTour.RawValue(step)}");
        }
        view.GoTo(ObsidianTourStep.Principle);
        if (FindButton(window, "Revenir à l’accueil") is { } leave) leave.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Settle();
    }

    // MARK: - The probe

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            ProbeSpace? space = null;
            try
            {
                space = ProbeSpace.Create(folder, Dispatcher.CurrentDispatcher);
                var store = space.Store;
                var bridge = space.Bridge;
                var vault = space.Vault;
                var notesFolder = Path.Combine(vault, "PleyCompanion", "Notes");

                // Three notes in PleyCompanion, and one note already written in Obsidian.
                var holidays = store.Create("Idées de vacances", "Idées de vacances\nLa Bretagne en juin.");
                var shopping = store.Create("Courses", "Courses\n- lait\n- œufs");
                store.SetFavorite(shopping.Id, true);
                var meeting = store.Create("Réunion du lundi", "Réunion du lundi\nPoints à préparer.");
                Directory.CreateDirectory(notesFolder);
                File.WriteAllText(Path.Combine(notesFolder, "Écrite dans Obsidian.md"), "---\ntags: [perso]\n---\nUne note écrite dans Obsidian avant la migration.\n");
                store.SaveNow();
                await Settle();

                // The preview writes nothing.
                var preview = await bridge.PreviewAsync(vault, NoteVaultSettings.DefaultFolder);
                report["preview"] = preview.Sentence;
                if (preview.ToWrite != 3 || preview.FromVault != 1) failures.Add($"aperçu : {preview.ToWrite} à écrire, {preview.FromVault} venues du coffre (attendu 3 et 1)");
                if (Directory.GetFiles(notesFolder, "*.md").Length != 1) failures.Add("l’aperçu a écrit dans le coffre");
                if (store.VaultIsSource) failures.Add("le coffre est la référence avant la migration");

                // The migration: backup, files, verification, then the vault becomes the source of truth.
                var (verification, backup, problem) = await bridge.MigrateAsync(vault, NoteVaultSettings.DefaultFolder);
                await WaitAsync(bridge);
                report["migration"] = new { verified = verification.Succeeded, verification.Checked, problems = verification.Problems, backup = backup is null ? null : Path.GetFileName(backup), problem };
                if (problem is not null) failures.Add($"migration refusée : {problem}");
                if (!verification.Succeeded) failures.Add($"migration non vérifiée : {verification.Sentence}");
                if (backup is null || !File.Exists(backup)) failures.Add("aucune sauvegarde avant la migration");
                if (!store.VaultIsSource || !NoteVaultSettings.Load(space.Preferences).IsActive) failures.Add("le coffre n’est pas devenu la référence des notes");
                var files = Directory.GetFiles(notesFolder, "*.md", SearchOption.AllDirectories);
                if (files.Length != 4) failures.Add($"{files.Length} fichiers dans le coffre au lieu de 4");
                if (store.Notes.Count != 4) failures.Add($"{store.Notes.Count} notes au lieu de 4 (la note d’Obsidian n’est pas adoptée, ou un doublon)");
                if (store.Notes.Any(note => note.Vault is null)) failures.Add("une note n’est pas reliée à son fichier");
                var shoppingFile = Path.Combine(notesFolder, "Courses.md");
                if (!File.Exists(shoppingFile)) failures.Add("« Courses.md » absent du coffre");
                else if (!File.ReadAllText(shoppingFile).Contains("favorite: true")) failures.Add("le favori n’est pas écrit dans le fichier");
                var adopted = Path.Combine(notesFolder, "Écrite dans Obsidian.md");
                if (!File.ReadAllText(adopted).Contains("perso")) failures.Add("les propriétés d’Obsidian de la note adoptée sont perdues");

                // An edit in Obsidian comes back into the note.
                File.WriteAllText(shoppingFile, File.ReadAllText(shoppingFile).Replace("- œufs", "- œufs\n- pain"));
                await PassAsync(bridge);
                if (store.Find(shopping.Id)?.Content.Contains("- pain") != true) failures.Add("une modification faite dans Obsidian n’est pas revenue dans la note");

                // An edit in PleyCompanion goes to the file, Obsidian's properties kept.
                var holidaysFile = files.FirstOrDefault(file => Path.GetFileName(file) == "Idées de vacances.md");
                if (holidaysFile is not null)
                {
                    // A property added in Obsidian, then an edit in PleyCompanion.
                    var withAlias = InsertProperty(File.ReadAllText(holidaysFile), "aliases: [vacances]");
                    File.WriteAllText(holidaysFile, withAlias);
                    await PassAsync(bridge);
                }
                store.Edit(holidays.Id, "Idées de vacances", "Idées de vacances\nLa Bretagne en juin, puis la plage.");
                await PassAsync(bridge);
                if (holidaysFile is null || !File.Exists(holidaysFile)) failures.Add("« Idées de vacances.md » absent du coffre");
                else
                {
                    var text = File.ReadAllText(holidaysFile);
                    if (!text.Contains("la plage")) failures.Add("une modification faite dans PleyCompanion n’est pas écrite dans le fichier");
                    if (!text.Contains("aliases: [vacances]")) failures.Add("une propriété ajoutée dans Obsidian a été perdue");
                    if (!text.Contains($"pley-id: {holidays.Id}")) failures.Add("l’identifiant de la note a disparu du fichier");
                }

                // No duplicate after several passes.
                await PassAsync(bridge);
                await PassAsync(bridge);
                if (Directory.GetFiles(notesFolder, "*.md", SearchOption.AllDirectories).Length != 4 || store.Notes.Count != 4) failures.Add("des doublons sont apparus après plusieurs passages");

                // A file deleted in Obsidian sends its note to the bin.
                var meetingFile = Path.Combine(notesFolder, "Réunion du lundi.md");
                if (File.Exists(meetingFile)) File.Delete(meetingFile);
                await PassAsync(bridge);
                if (store.Find(meeting.Id) is not { IsDeleted: true }) failures.Add("une note supprimée dans Obsidian n’est pas partie à la corbeille");

                // Draw the page while everything works.
                var page = Host(PersonalSpacePanel.Create(space.Services), 760);
                await Settle();
                await Task.Delay(600);
                await Settle();
                CheckTexts(page, "page", failures);
                Draw(page, folder, "espace-personnel");
                page.Close();

                // A vault that is no longer reachable: shown, nothing recreated, the notes stay.
                // (Windows refuses to move a folder that is watched: the vault is « unplugged » by pointing at a missing drive
                // folder, as when a USB key or a network share is gone.)
                var unplugged = vault + "-debranche";
                space.Preferences.Set(MemorySettings.VaultKey, unplugged);
                await Settle();
                await PassAsync(bridge);
                report["vaultMissing"] = bridge.Status.Sentence;
                if (bridge.Status.State != NoteVaultState.VaultMissing) failures.Add($"coffre inaccessible : état {bridge.Status.State}");
                if (Directory.Exists(unplugged)) failures.Add("le coffre inaccessible a été recréé");
                if (store.Notes.Count != 3) failures.Add($"{store.Notes.Count} notes pendant que le coffre est inaccessible (attendu 3)");
                page = Host(PersonalSpacePanel.Create(space.Services), 760);
                await Settle();
                await Task.Delay(400);
                await Settle();
                Draw(page, folder, "espace-personnel-coffre-inaccessible", [96]);
                page.Close();
                space.Preferences.Set(MemorySettings.VaultKey, vault);
                await Settle();
                await PassAsync(bridge);
                if (bridge.Status.State != NoteVaultState.Ready) failures.Add($"le coffre revenu n’est pas repris : {bridge.Status.State}");

                // The Obsidian tour, each page, in its own window.
                var tourWindow = Host(new ObsidianTourView(space.Services, new ObsidianTourHost(new Window(), true, _ => { }, _ => { }, _ => { }, () => { }), restart: true), 760);
                var tourView = (ObsidianTourView)((ScrollViewer)tourWindow.Content).Content;
                var drawn = new List<string>();
                foreach (var step in ObsidianTour.AllSteps)
                {
                    tourView.GoTo(step);
                    await Settle();
                    await Task.Delay(300);
                    await Settle();
                    CheckTexts(tourWindow, $"visite {step}", failures);
                    var name = $"visite-obsidian-{(int)step + 1:00}-{ObsidianTour.RawValue(step)}";
                    Draw(tourWindow, folder, name, step is ObsidianTourStep.Principle or ObsidianTourStep.Verify ? null : [96, 144]);
                    drawn.Add(name);
                }
                tourWindow.Close();
                report["tourPages"] = drawn;

                // « Garder mes notes sur ce PC »: the files stay, the notes are PleyCompanion's again.
                bridge.Leave();
                await Settle();
                if (store.VaultIsSource) failures.Add("après « Garder mes notes sur ce PC », le coffre est encore la référence");
                if (store.Notes.Any(note => note.Vault is not null)) failures.Add("des notes restent reliées au coffre après l’avoir quitté");
                if (Directory.GetFiles(notesFolder, "*.md", SearchOption.AllDirectories).Length != 3) failures.Add("quitter le coffre a touché à ses fichiers");

                report["status"] = bridge.Status.Sentence;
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
                space?.Dispose();
                File.WriteAllText(Path.Combine(folder, "personal-space-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (failures.Count > 0) File.WriteAllLines(Path.Combine(folder, "failures.txt"), failures);
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static string InsertProperty(string text, string property)
    {
        if (!text.StartsWith("---\n", StringComparison.Ordinal)) return $"---\n{property}\n---\n{text}";
        return "---\n" + property + "\n" + text[4..];
    }

    /// <summary>One pass, and any pass a file event started meanwhile.</summary>
    private static async Task PassAsync(NoteVaultBridge bridge)
    {
        await Settle();
        await bridge.RunAsync();
        await WaitAsync(bridge);
    }

    private static async Task WaitAsync(NoteVaultBridge bridge)
    {
        for (var i = 0; i < 100 && bridge.IsBusy; i++) await Task.Delay(50);
        await Settle();
    }

    /// <summary>A window off the screen, with the Pley theme, around an element.</summary>
    private static Window Host(FrameworkElement content, double width)
    {
        var window = new Window
        {
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
            Content = new ScrollViewer { Content = content, Padding = new Thickness(24), VerticalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        PleyTheme.Install(window, reduceMotion: true);
        window.SetResourceReference(Control.BackgroundProperty, "Pley.Surface");
        window.Show();
        return window;
    }

    private static void CheckTexts(DependencyObject root, string where, List<string> failures)
    {
        foreach (var text in VisibleTexts(root))
        {
            if (text.Contains("OpenClicky", StringComparison.OrdinalIgnoreCase) || text.Contains("Clicky", StringComparison.Ordinal)) failures.Add($"{where} : « {text} » nomme OpenClicky");
            if (English.Match(text) is { Success: true } match) failures.Add($"{where} : mot anglais « {match.Value} » dans « {text} »");
        }
    }

    private static IEnumerable<string> VisibleTexts(DependencyObject root)
    {
        if (root is TextBlock { Text: { Length: > 0 } text } && (root as UIElement)?.IsVisible != false) yield return text;
        if (root is ContentControl { Content: string content } && (root as UIElement)?.IsVisible != false) yield return content;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            foreach (var child in VisibleTexts(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    private static ButtonBase? FindButton(DependencyObject root, string content)
    {
        if (root is ButtonBase { Content: string text } button && text == content && button.IsVisible) return button;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            if (FindButton(VisualTreeHelper.GetChild(root, i), content) is { } found) return found;
        return null;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T found) return found;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(120);
    }

    private static void Draw(Window window, string folder, string name, int[]? scales = null)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        foreach (var dpi in scales ?? [96, 120, 144, 192])
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96), (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var context = background.RenderOpen())
                context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            image.Render(background);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(folder, $"{name}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }

    /// <summary>A temporary profile and vault: preferences in memory, notes, memory and tasks in the folder, no Obsidian.</summary>
    private sealed class ProbeSpace : IDisposable
    {
        private ProbeSpace(Preferences preferences, PleyNotesStore store, NoteVaultBridge bridge, PleyMemoryService memory, PleyTaskService tasks, PersonalSpaceServices services, string vault)
        {
            Preferences = preferences;
            Store = store;
            Bridge = bridge;
            Memory = memory;
            Tasks = tasks;
            Services = services;
            Vault = vault;
        }

        public Preferences Preferences { get; }
        public PleyNotesStore Store { get; }
        public NoteVaultBridge Bridge { get; }
        public PleyMemoryService Memory { get; }
        public PleyTaskService Tasks { get; }
        public PersonalSpaceServices Services { get; }
        public string Vault { get; }

        public static ProbeSpace Create(string folder, Dispatcher dispatcher)
        {
            var profile = Path.Combine(folder, "profil-sonde");
            var vault = Path.Combine(folder, "coffre-sonde");
            Directory.CreateDirectory(profile);
            Directory.CreateDirectory(Path.Combine(vault, ".obsidian"));
            var preferences = Preferences.InMemory();
            preferences.Set(MemorySettings.VaultKey, vault);
            var store = new PleyNotesStore(Path.Combine(profile, "notes.json"), saveDelay: TimeSpan.Zero);
            var bridge = new NoteVaultBridge(store, preferences, dispatcher);
            var memory = new PleyMemoryService(new MemoryStore(new MemoryFileStorage(Path.Combine(profile, "memory.json"))), preferences);
            var tasks = new PleyTaskService(preferences);
            var empty = Path.Combine(profile, "sans-obsidian");
            Directory.CreateDirectory(empty);
            var services = new PersonalSpaceServices
            {
                Preferences = preferences,
                Notes = bridge,
                Memory = memory,
                Tasks = tasks,
                Environment = () => new ObsidianEnvironment(empty, empty, empty, [folder], ProtocolRegistered: false),
                HasWinget = () => false,
                InstallObsidian = _ => Task.FromResult(false),
                OpenDownloadPage = () => false,
                OpenVault = _ => "Obsidian n’est pas installé sur ce PC.",
                OpenNote = (_, _) => { },
                ProtocolRegistered = () => false,
                ShowMemoryWindow = () => { },
                ShowTasksWindow = () => { },
                ShowTaskQuickAdd = () => { },
                ShowConversations = () => { },
            };
            tasks.Start();
            bridge.Start();
            return new ProbeSpace(preferences, store, bridge, memory, tasks, services, vault);
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Tasks.Dispose();
            Memory.Dispose();
        }
    }
}
