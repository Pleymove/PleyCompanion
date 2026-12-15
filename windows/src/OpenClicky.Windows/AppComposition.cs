// The composition root (CompanionAppDelegate.applicationDidFinishLaunching): every OS service, the
// configuration watcher and the sign-in, the local voices, the floating UI, CompanionManager, the
// one window, the tray icon, the updater and the login item, wired together once.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Plugins.Teacher;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Setup;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Updates;
using OpenClicky.Windows.AppWindow;
using OpenClicky.Windows.Companion;
using OpenClicky.Windows.Dictation;
using OpenClicky.Windows.Island;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Platform;
using OpenClicky.Windows.Plugins.DrawStage;
using OpenClicky.Windows.Plugins.Teacher;
using OpenClicky.Windows.Tray;

namespace OpenClicky.Windows;

public sealed class AppComposition : ICompanionHost, IDisposable
{
    private readonly Application application;
    private readonly ISingleInstance singleInstance;
    private readonly Dispatcher dispatcher;
    private readonly PlatformServices platform;
    private readonly Preferences preferences;
    private readonly DictationSettings dictationSettings;
    private readonly DictationSpaceStore spaceStore;
    private readonly TakeStore? takeStore;
    private readonly CompanionUi companionUi;
    private readonly GlobalShortcutMonitor shortcuts;
    private readonly MouseTalkMonitor mouseTalk;
    private readonly Overlay.ScreenMarkerWindow screenMarker;
    private readonly IDisposable mouseTalkObservation;
    private readonly IDisposable[] markerKeyObservations;
    private readonly Action refreshMarkerKeys;
    private readonly IDisposable pointerColorObservation;
    private readonly IDisposable pointerStyleObservation;
    private readonly IDisposable reduceMotionObservation;
    private readonly System.ComponentModel.PropertyChangedEventHandler systemAppearanceChanged;
    private readonly GuidedStepInputSource guidedStepInput;
    private readonly UpdateController updater;
    private readonly TrayIcon trayIcon;
    private readonly Launcher.LauncherWindow launcher;
    private readonly PleyNotesService notes;
    private readonly Extensions.ExtensionsModule extensions;
    private readonly Routines.RoutinesModule routines;
    private readonly Notes.NoteWindowManager noteWindows;
    private readonly Snippets.SnippetsModule snippets;
    private readonly SmartDictationModule smartDictation;
    private readonly ClipHistory.ClipHistoryModule clipHistory;
    private readonly DataLibrary.DataLibraryModule dataLibrary;
    private readonly Sync.SyncModule sync;
    private readonly ScreenRegion.ScreenRegionModule screenRegion;
    /// <summary>Mission 2: local conversation history (off by default), its window and the microphone indicator.</summary>
    private readonly Conversations.ConversationsModule conversations;
    /// <summary>Pley Memory (0.14): local memories and the Obsidian vault, off by default.</summary>
    private readonly PleyMemory.PleyMemoryModule pleyMemory;
    /// <summary>Pley Tasks (0.14): the tasks of an Obsidian base, read and written in the vault's Markdown files; off by default.</summary>
    private readonly OpenClicky.Core.PleyTasks.PleyTaskService pleyTasks;
    /// <summary>Pley Tasks (0.14, lot 4): the task assistant, the launcher rows « taches » and the local reminders.</summary>
    private readonly TaskReminders.TaskRemindersModule taskReminders;
    /// <summary>L’accueil de PleyCompanion (Mission 6) : installation neuve, reprise, « Relancer la visite guidée ».</summary>
    private readonly Onboarding.OnboardingModule onboarding;
    private readonly PersonalSpace.PersonalSpaceModule personalSpace;
    /// <summary>Mission G : les cartes « Personnaliser votre expérience » (paramètres et encoche) et les visites contextuelles.</summary>
    private readonly Setup.SetupComposition setup;
    private readonly DispatcherTimer memoryWatch;
    private readonly nint lowMemoryNotification;
    /// <summary>Opens Settings › Général on the updates panel (the notification's click, and the update test).</summary>
    public const string ShowUpdatesArgument = "--pley-show-updates";
    private readonly bool showUpdatesAtLaunch;
    private DictationWindow? dictationWindow;
    private MainWindowServices? mainWindowServices;
    private bool isDisposed;

    public CompanionManager Companion { get; }

    public AppComposition(Application application, ISingleInstance singleInstance, IReadOnlyList<string> args)
    {
        this.application = application;
        this.singleInstance = singleInstance;
        dispatcher = application.Dispatcher;
        platform = new PlatformServices(dispatcher);
        // PleyCompanion has no account: OpenClicky's hosted service is never called (0.12.9).
        OpenClickyConfiguration.HostedAccountsEnabled = false;
        OpenClickyConfiguration.InitializeNewWindowsProfile();
        preferences = Preferences.Shared;
        dictationSettings = DictationSettings.Shared;

        OpenClickyConfiguration.EnsureSettingsFileExists();
        OpenClickyConfiguration.StartWatchingSettingsFile(SynchronizationContext.Current);
        OpenClickyConfiguration.SettingsFileUnreadable += reason => AppLog.Write($"settings: shell.json unreadable: {reason}");
        OpenClickyAuthSession.Shared.Start(SynchronizationContext.Current);

        RegisterLocalModels(platform.Processes, platform.MainThread);
        SpeechVoiceServices.Current = SpeechVoiceServices.ForThisPC(platform.SystemVoice);

        spaceStore = new DictationSpaceStore();
        try { takeStore = new TakeStore(OpenClickyPaths.DictationDatabaseFile); }
        catch (Exception error) { AppLog.Write($"take store unavailable: {error.Message}"); }

        companionUi = new CompanionUi(platform.Screens, preferences);
        shortcuts = new GlobalShortcutMonitor(platform.KeyboardMonitor, platform.MainThread);
        // Holding a mouse button to talk (Settings → Clicky); the hook is only installed while a button is chosen.
        mouseTalk = new MouseTalkMonitor(shortcuts.PublishMouseTalk);
        void ApplyMouseTalk() => mouseTalk.Button = MouseTalkButtons.FromRawValue(preferences.GetString(MouseTalkButtons.PreferenceKey));
        ApplyMouseTalk();
        mouseTalkObservation = preferences.Observe(MouseTalkButtons.PreferenceKey, () => platform.MainThread.Post(ApplyMouseTalk));
        // 0.13.0: a profile still showing the original red triangle moves to the Éclat, any other chosen look is kept
        // (decided once); new profiles were given the Éclat by InitializeNewWindowsProfile.
        if (PointerLookDefaults.MigrateExistingProfile(preferences))
            AppLog.Write($"pointer: existing profile decided, look {preferences.GetString(PointerLook.ColorPreferenceKey)}/{preferences.GetString(PointerLook.StylePreferenceKey)}");
        // The pointer's colour and shape (Settings → Clicky → Pointer), applied now and whenever they change.
        void ApplyPointerLook() => Overlay.PointerTriangleView.ApplyLook(
            Theme.DS.Hex(PointerLook.HexFor(preferences.GetString(PointerLook.ColorPreferenceKey))),
            PointerLook.StyleFrom(preferences.GetString(PointerLook.StylePreferenceKey)));
        ApplyPointerLook();
        pointerColorObservation = preferences.Observe(PointerLook.ColorPreferenceKey, () => platform.MainThread.Post(ApplyPointerLook));
        pointerStyleObservation = preferences.Observe(PointerLook.StylePreferenceKey, () => platform.MainThread.Post(ApplyPointerLook));
        // Reduce motion (the app's setting or Windows' animations off) and high contrast, followed live by the pointer.
        void ApplyPointerAccessibility()
        {
            companionUi.Overlay.ReduceMotion = preferences.GetBool(DictationSettings.Keys.ReduceAnimation) || !SystemParameters.ClientAreaAnimation;
            companionUi.Overlay.HighContrast = SystemParameters.HighContrast;
        }
        ApplyPointerAccessibility();
        reduceMotionObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => platform.MainThread.Post(ApplyPointerAccessibility));
        systemAppearanceChanged = (_, change) =>
        {
            if (change.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
                platform.MainThread.Post(ApplyPointerAccessibility);
        };
        SystemParameters.StaticPropertyChanged += systemAppearanceChanged;
        guidedStepInput = new GuidedStepInputSource(platform.KeyboardMonitor);
        // Pley Notes: several notes in floating windows, reachable from Alt + Espace, by voice and from long answers.
        notes = new PleyNotesService(PleyNotesStore.Shared);
        noteWindows = new Notes.NoteWindowManager(notes, preferences);
        notes.Windows = noteWindows;
        AnswerNotes.Current = notes;
        var services = new CompanionServices
        {
            MainThread = platform.MainThread,
            Preferences = preferences,
            DictationSettings = dictationSettings,
            Screens = platform.Screens,
            ScreenCapture = platform.ScreenCapture,
            TextRecognizer = platform.TextRecognizer,
            FocusedElements = platform.FocusedElements,
            FrontmostApp = platform.FrontmostApp,
            WindowList = platform.WindowList,
            BrowserTabs = new BrowserTabSource(platform.BrowserTabs, platform.WindowList),
            WriteInPlace = new WriteInPlaceHost(platform.FocusedElements, platform.TextInserter),
            DesktopActions = platform.DesktopActions,
            Processes = platform.Processes,
            MicrophonePermission = platform.MicrophonePermission,
            Microphones = platform.Microphones,
            OfflineSpeech = platform.OfflineSpeech,
            SystemVoice = platform.SystemVoice,
            Earcons = platform.Earcons,
            LoginItem = platform.LoginItem,
            Shortcuts = shortcuts,
            GuidedStepInput = guidedStepInput,
            CreateAudioCapture = platform.CreateAudioCapture,
            CreateAudioPlayer = () => new AudioPlayer(),
            CreateStreamingPlayer = () => platform.CreateStreamingPlayer(),
            CreateDictationTakeController = orb => WindowsDictationHost.CreateTakeController(platform, dictationSettings, spaceStore, takeStore, orb),
            Notes = notes,
        };
        // The Teacher plugin's board windows (its state is Core's TeacherBoard).
        TeacherBoard.Shared.Surface = new TeacherBoardWindows(platform.Screens);
        // The drawing stage's window (its state is Core's DrawStageController); WebView2 starts the first time it is shown.
        // Its drawings are saved to Videos\PleyCompanion as a picture and a video.
        var drawStageWindow = new DrawStageWindow();
        DrawStageController.Shared.Surface = drawStageWindow;
        var drawingRecorder = new DrawingRecorder(drawStageWindow, DrawStageController.Shared) { FramesPerSecond = DrawingVideoRate.Read(preferences) };
        DrawStageController.Shared.Saver = drawingRecorder;
        preferences.Changed += key =>
        {
            if (key == DrawingVideoRate.PreferenceKey) drawingRecorder.FramesPerSecond = DrawingVideoRate.Read(preferences);
        };
        // Marking part of the screen to ask about (the island's marker button, Ctrl+Alt+M); its state is Core's ScreenMarker.
        // Its shortcut is held only while drawn answers are on, and follows the Teacher's switch, the drawing switch and Settings.
        screenMarker = new Overlay.ScreenMarkerWindow(platform.Screens, () => MarkerShortcuts.Wanted(
            OpenClickyConfiguration.Settings.MarkerShortcut, DrawStageLesson.IsEnabled(preferences, TeacherPlugin.IsEnabled)));
        ScreenMarker.Shared.Surface = screenMarker;
        refreshMarkerKeys = () => platform.MainThread.Post(screenMarker.RefreshHotkey);
        markerKeyObservations =
        [
            preferences.Observe(TeacherPlugin.LessonsKey, refreshMarkerKeys),
            preferences.Observe(DrawStageLesson.PreferenceKey, refreshMarkerKeys),
        ];
        OpenClickyConfiguration.SettingsChanged += refreshMarkerKeys;
        Companion = new CompanionManager(services,
            new CompanionModels(companionUi.Overlay, companionUi.Island, companionUi.Orb, companionUi.AgentCard), this);
        // Annotations stay on their element when it scrolls or moves (lot A2): rectangles read through UI Automation, no capture.
        Companion.AnnotationTracker = new OpenClicky.Windows.Annotations.UiaAnchorTracker();

        // Updates come from PleyCompanion's GitHub releases (Velopack); Install and restart quits the app the usual way.
        updater = new UpdateController(new VelopackUpdateEngine(QuitForUpdate), preferences, platform.MainThread.Post);
        trayIcon = new TrayIcon(ReadTrayState);
        var tools = new OpenClicky.Core.Launcher.LocalToolRegistry();
        tools.Register(new("settings", "Ouvrir les paramètres", () => Companion.ShowSettings()));
        tools.Register(new("assistant", "Ouvrir l’assistant IA écrit", () => Companion.Island.OpenTextComposer()));
        tools.Register(new("dictation", "Lancer la dictée", () => Companion.DictationTakeController?.OrbClicked()));
        // Dictée intelligente (0.14, Dictation/SmartDictationModule.cs) : modes, texte sélectionné, raccourcis et réglages.
        smartDictation = new SmartDictationModule(() => Companion.DictationTakeController, preferences, dispatcher);
        smartDictation.RegisterLauncherTools(tools);
        tools.Register(new("diagnostics", "Ouvrir le diagnostic", ShowDiagnostics));
        // The launcher's result providers (LauncherProviders.cs): one line per module.
        var providers = new LauncherProviderRegistry();
        providers.Register(new NotesLauncherProvider(notes, CopyText));
        // Accueil (refonte du 4 décembre 2026) : la commande de démonstration « Découvrir Pley », défi de l’étape 2.
        providers.Register(new OpenClicky.Core.Onboarding.DiscoverPleyLauncherProvider());
        var quicklinks = Quicklinks.QuicklinksModule.Create(platform.DesktopActions, preferences);
        providers.Register(quicklinks.Provider);
        // Snippets: insertion only into the window that was in front, never a password field; expansion off by default.
        snippets = Snippets.SnippetsModule.Create(platform, preferences, dispatcher);
        snippets.Notice += message => dispatcher.BeginInvoke(() => Companion.ShowQuietNotice(message));
        providers.Register(snippets.LauncherProvider);
        // Clipboard history: local and encrypted, never the password managers' copies; listed in the launcher only after « pp ».
        clipHistory = ClipHistory.ClipHistoryModule.Create(platform, preferences, dispatcher);
        clipHistory.LauncherProvider.Delivered += result =>
        {
            if (result.Outcome != OpenClicky.Core.ClipHistory.ClipDeliveryOutcome.Pasted) dispatcher.BeginInvoke(() => Companion.ShowQuietNotice(result.Message));
        };
        providers.Register(clipHistory.LauncherProvider);
        // Calculator: local parser only (no code is ever evaluated); replaces the built-in calculator row.
        providers.Register(new OpenClicky.Core.Calculation.CalculatorLauncherProvider());
        // File search through the Windows index (replaces the launcher's built-in file search).
        providers.Register(FileSearch.FileSearchModule.Create(platform.DesktopActions, preferences));
        // Drawings library: saved drawings and animations, reopened only through the confined stage.
        var drawings = DrawingLibraryModule.Create(Companion, drawingRecorder, preferences);
        providers.Register(drawings.Provider);
        // Screen region selection (Alt + Maj + S): OCR, copy, note and capture on this PC; explain, translate… through the ask lane.
        screenRegion = ScreenRegion.ScreenRegionModule.Create(platform, preferences, Companion, notes, dispatcher);
        providers.Register(screenRegion.LauncherProvider);
        // Saved conversations (Mission 2): only while the local history is on; « conv … » shows only them.
        conversations = Conversations.ConversationsModule.Create(Companion, preferences, dispatcher, CopyText);
        providers.Register(conversations.LauncherProvider);
        // Pley Memory (0.14, PleyMemory/PleyMemoryModule.cs): off by default; memories and the Obsidian vault stay on this PC.
        pleyMemory = PleyMemory.PleyMemoryModule.Create(preferences, dispatcher, CopyText);
        providers.Register(pleyMemory.LauncherProvider);
        tools.Register(new("memory", "Ouvrir Pley Memory", () => pleyMemory.Show()));
        // Pley Tasks (0.14, Core/PleyTasks): off by default; reads the vault chosen in Pley Memory off the interface thread.
        pleyTasks = new OpenClicky.Core.PleyTasks.PleyTaskService(preferences);
        OpenClicky.Core.PleyTasks.PleyTasksHub.Service = pleyTasks;
        pleyTasks.Start();
        // The Pley Tasks manager window (PleyTasks/PleyTasksWindowModule.cs): created on first use only.
        PleyTasks.PleyTasksWindowModule.Install(pleyTasks, preferences, dispatcher);
        // The task opened or selected in the manager is the one « termine cette tâche » acts on (lot 4).
        PleyTasks.PleyTasksWindowModule.TaskFocused = id => OpenClicky.Core.TaskAssistant.TaskAssistantHub.Current?.Focus(id);
        // Mes données: backup, restore with a preview, retention and erasing per category, disk space (Mission 7).
        dataLibrary = DataLibrary.DataLibraryModule.Create(new DataLibrary.DataLibraryInputs
        {
            Preferences = preferences,
            Dispatcher = dispatcher,
            Notes = PleyNotesStore.Shared,
            Snippets = snippets.Store,
            Quicklinks = quicklinks.Store,
            Words = spaceStore,
            DrawingsFolder = () => DrawingRecorder.Folder,
            RecycleFiles = drawings.Recycle,
            ClipboardHistory = clipHistory.Store,
            DictationHistory = takeStore,
            FailedTakes = Companion.DictationTakeController?.AudioStore ?? new TakeAudioStore(),
            // Created further down: read only when « Mes données » measures, backs up or restores.
            Routines = () => routines?.Store,
            RoutineActions = () => extensions?.Host.Actions,
            Conversations = () => conversations?.Store,
            Memory = () => pleyMemory?.Service.Store,
        });
        providers.Register(dataLibrary.Provider);
        tools.Register(new("data", "Mes données", () => dataLibrary.Show()));
        // Pley Sync: the categories of « Mes données » between the person's PCs, through a folder they choose, encrypted (off by default).
        sync = Sync.SyncModule.Create(dataLibrary.Library, preferences, dispatcher);
        providers.Register(sync.Provider);
        tools.Register(new("sync", "Pley Sync", () => sync.Show()));
        // Launcher avancé (Mission 4): system commands, sound outputs and window management, through ISystemControl / IWindowManager.
        var systemControl = new SystemControl();
        providers.Register(new OpenClicky.Core.SystemCommands.SystemCommandsLauncherProvider(systemControl, AppLog.Write));
        providers.Register(new OpenClicky.Core.SystemCommands.AudioOutputsLauncherProvider(systemControl, AppLog.Write));
        providers.Register(new OpenClicky.Core.Windowing.WindowsLauncherProvider(new WindowManager(), log: AppLog.Write));
        // Pley Tasks (0.14, lot 4): assistant, launcher rows and reminders; registered before the extensions so that the
        // « tasks » provider is adopted by the built-in extension pley.taches. The engine and the manager are read from PleyTasksHub.
        taskReminders = TaskReminders.TaskRemindersModule.Create(dispatcher);
        providers.Register(taskReminders.LauncherProvider);
        // Extensions (Core/Extensions, Mission 5): the modules above become built-in extensions (same ids and order, on by
        // default) and local manifest-only extensions are read from %LOCALAPPDATA%\PleyCompanion\Extensions.
        extensions = Extensions.ExtensionsModule.Create(providers, platform.DesktopActions, new FileSearch.ShellFileActions(), notes, dispatcher, preferences,
            Companion.ShowQuietNotice, () => Companion.ShowSettings(), () => Companion.DictationTakeController?.OrbClicked(), CopyText);
        tools.Register(new("extensions", "Gérer les extensions", () => extensions.ShowWindow()));
        // Routines (Core/Routines, Mission 6): chains of registry actions, launched by name or alias from Alt + Espace.
        routines = Routines.RoutinesModule.Create(extensions, preferences, dispatcher);
        tools.Register(new("routines", "Gérer les routines", () => routines.ShowEditor()));
        // Espace personnel (mission F) : la page des paramètres qui rassemble notes, tâches, mémoire et Obsidian.
        tools.Register(new("personal-space", "Espace personnel", () => Companion.ShowSettings(DictationSettingsPage.Memory)));
        launcher = new(platform.Screens, platform.DesktopActions, preferences, tools, extensions.Launcher);
        trayIcon.LauncherRequested += launcher.Toggle;
        trayIcon.LauncherShortcutRetryRequested += () =>
        {
            launcher.RetryShortcut();
            trayIcon.NotifyLauncherShortcut(launcher.HasShortcut ? "Raccourci enregistré." : $"Échec : erreur Windows {launcher.ShortcutError}. Ouvrez le lanceur pour choisir un autre raccourci.");
        };
        WireTray();
        // L’accueil (Mission 6, Onboarding/OnboardingModule.cs) : il ouvre les autres modules sans en posséder aucun.
        onboarding = Onboarding.OnboardingModule.Create(Companion, preferences, platform, new Onboarding.OnboardingLinks(
            OpenLauncher: () => launcher.Toggle(),
            Notes: notes,
            OpenQuicklinks: quicklinks.ShowManager,
            OpenSnippets: () => snippets.OpenManager(),
            ShowMemory: pleyMemory.Show,
            ShowObsidianSetup: pleyMemory.ShowObsidianSetup,
            ShowSync: sync.Show,
            SyncConfigured: () => sync.Engine.IsConfigured,
            OpenDataLibrary: () => dataLibrary.Show()), dispatcher);
        onboarding.Pages.Register(new Onboarding.Voice.VoiceOnboardingPage());
        // Étape 5 « ai » de l’accueil (mission E) : démonstrations, connexion d’un fournisseur testée, essai réel.
        onboarding.Pages.Register(new Onboarding.Ai.OnboardingAiPage(new Onboarding.Ai.CompanionOnboardingAi(Companion, () => Companion.ShowSettings(DictationSettingsPage.Account))));
        // Mission G : les suggestions lisent les capacités hors du fil de l’interface, une fois au démarrage.
        setup = Setup.SetupComposition.Create(preferences, Companion, new Setup.SetupLinks(
            ShowObsidianSetup: pleyMemory.ShowObsidianSetup, ShowMemory: pleyMemory.Show, ShowSync: sync.Show,
            SyncConfigured: () => sync.Engine.IsConfigured));
        _ = setup.Center.Refresh();

        // Espace personnel (mission F, PersonalSpace/**) : notes dans le coffre Obsidian, visite Obsidian (étape 6), page des paramètres.
        personalSpace = PersonalSpace.PersonalSpaceModule.Install(preferences, dispatcher, bridge => new PersonalSpace.PersonalSpaceServices
        {
            Preferences = preferences,
            Notes = bridge,
            Memory = pleyMemory.Service,
            Tasks = pleyTasks,
            Conversations = () => conversations?.Store,
            OpenNoteWindow = id => noteWindows.Open(id, activate: true),
            ShowMemoryWindow = pleyMemory.Show,
            ShowSyncSettings = () => Companion.ShowSettings(DictationSettingsPage.Privacy),
            ShowDataLibrary = () => dataLibrary.Show(),
            OpenLauncher = () => launcher.Toggle(),
            ShowObsidianTour = () => OpenClicky.Core.Onboarding.OnboardingHub.TryReplay(OpenClicky.Core.Onboarding.OnboardingTour.Obsidian),
            ShowPersonalSpace = () => Companion.ShowSettings(DictationSettingsPage.Memory),
        });
        onboarding.Pages.Register(new PersonalSpace.MemoryOnboardingPage(() => PersonalSpace.PersonalSpaceHub.Services));

        singleInstance.ArgumentsReceived += forwarded => dispatcher.BeginInvoke(() =>
        {
            if (forwarded.Contains(ShowUpdatesArgument)) ShowUpdates(checkNow: false);
            else if (forwarded.Contains(ShowDiagnosticsArgument)) ShowDiagnostics();
            else Companion.ShowDictationWindow();
        });
        showUpdatesAtLaunch = args.Contains(ShowUpdatesArgument);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        lowMemoryNotification = CreateMemoryResourceNotification(LowMemoryResourceNotification);
        memoryWatch = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => CheckMemory(), dispatcher);
    }

    /// <summary>KokoroVoice.Shared, ParakeetDictation.Shared and MoonshineDictation.Shared, run by this exe's helper flags.</summary>
    public static void RegisterLocalModels(IProcessRunner processes, IMainThread? mainThread)
    {
        var helperPath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, AppIdentity.ExecutableName);
        // Voice catalog: the models folder chosen in the models page (before any model is created), then the public
        // catalog checked in the background (Speech/Catalog, windows/docs/voice-catalog.md). Three minutes after the
        // start: its one HTTPS request (sockets, TLS, DNS) stays out of the start-up and of the first quiet minute.
        OpenClicky.Core.Speech.Catalog.ModelStorage.ApplyStoredFolder();
        OpenClicky.Core.Speech.Catalog.VoiceCatalogStore.StartBackgroundRefresh(TimeSpan.FromMinutes(3));
        var models = VoiceModelRuntime.Shared ??= new VoiceModelRuntime(processes, helperPath, mainThread);
        KokoroVoice.Shared ??= (KokoroVoice?)models.FindVoice(SpeechVoiceChoice.Kokoro);
        MoonshineDictation.Shared ??= new MoonshineDictation(processes, helperPath);
        ParakeetDictation.Shared ??= models.FindRecognizer(VoiceModelCatalog.ParakeetV3);
        // Voxtral (0.14, Mission 2): the transcribe.cpp engine, run in this same executable started as a helper.
        OpenClicky.Core.Speech.Transcribe.TranscribeCppEngine.Shared ??= new OpenClicky.Core.Speech.Transcribe.TranscribeCppEngine(processes, helperPath);
        // Pley Local (0.14): llama-server started on demand on 127.0.0.1, stopped after the chosen idle time.
        LocalLlm.PleyLocalHost.Start(processes);
    }

    public void Start()
    {
        Companion.Start();
        _ = launcher.Load();
        companionUi.Show();
        noteWindows.RestoreOpenNotes();
        // Pley Tasks: the floating tasks widget (shown only if it was switched on).
        TaskWidget.TaskWidgetManager.Start(preferences, platform.Screens);
        trayIcon.IsVisible = TrayShouldShow();
        // The launcher retries its shortcut on its own (an update restart can find it still held for a moment):
        // the person is told only if it is still missing after half a minute (0.12.9).
        if (!launcher.HasShortcut)
        {
            var notice = new System.Windows.Threading.DispatcherTimer { Interval = Core.Launcher.ShortcutRetrySchedule.NotifyAfter };
            notice.Tick += (_, _) =>
            {
                notice.Stop();
                if (!launcher.HasShortcut) trayIcon.NotifyShortcutConflict();
            };
            notice.Start();
        }
        updater.Start();
        if (showUpdatesAtLaunch) ShowUpdates(checkNow: false);
        memoryWatch.Start();
        dataLibrary.Start();
        sync.Start();
        if (Companion.DictationTakeController is { } controller) controller.HideOwnWindows = () => dictationWindow?.Hide();
        smartDictation.Bind();
        // Launching at sign-in is opt-in (`registerAsLoginItem` in shell.json), as on the Mac.
        if (OpenClickyConfiguration.Settings.RegisterAsLoginItem == true && !platform.LoginItem.IsEnabled) platform.LoginItem.SetEnabled(true);
        AppLog.Write("launch: ready");
    }

    // MARK: - The tray

    private bool TrayShouldShow() => Companion.IsTrayIconVisible || Companion.HudPlacement == HUDPlacement.Hidden;

    private TrayMenuState ReadTrayState() => new(
        TrayMenuState.StatusTextFor(Companion.VoiceState.ToString().ToLowerInvariant(), Companion.AgentActivityText is not null),
        Companion.IsAgentModeEnabled,
        dictationSettings.DictationKey.KeycapLabel())
    {
        UpdatesEnabled = updater.IsConfigured,
        UpdateVersion = updater.Status is { Stage: UpdateStage.Available or UpdateStage.Downloading or UpdateStage.ReadyToInstall, Release: { } release }
            ? release.Version : null,
        IsScreenPaused = preferences.GetBool(OpenClicky.Core.ScreenUnderstanding.ScreenPrivacySettings.PausedKey, false),
        // Mission G : le menu ne propose que ce qui marche maintenant.
        ShortcutHint = SetupSuggestionCenter.Shared is { } setupCenter
            ? CapabilityRequirements.ShortcutHint(setupCenter.LastCapabilities, dictationSettings.DictationKey.KeycapLabel()) : null,
        LauncherShortcutFailed = !launcher.HasShortcut,
    };

    /// <summary>Settings › Général, where the updates panel is; a check starts when asked and none is running.</summary>
    private void ShowUpdates(bool checkNow)
    {
        Companion.ShowSettings(DictationSettingsPage.General);
        if (checkNow && updater.Status.Stage is UpdateStage.Idle or UpdateStage.UpToDate or UpdateStage.Failed or UpdateStage.Available) updater.CheckNow();
    }

    /// <summary>Velopack's updater waits for this process: quit the usual way, and for good after 20 s if something holds on.</summary>
    private void QuitForUpdate()
    {
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ =>
        {
            AppLog.Write("updates: still running 20 s after Install and restart; exiting");
            Environment.Exit(0);
        }, TaskScheduler.Default);
        dispatcher.BeginInvoke(Quit);
    }

    private void WireTray()
    {
        trayIcon.OpenWindowRequested += () => Companion.ShowDictationWindow(DictationSection.Words);
        trayIcon.OpenIslandRequested += companionUi.IslandWindows.OpenPanel;
        trayIcon.SettingsRequested += () => Companion.ShowSettings();
        trayIcon.ReplayWelcomeRequested += Companion.ReplayWelcomeTour;
        trayIcon.QuitRequested += Companion.Quit;
        trayIcon.ScreenPauseRequested += paused => preferences.Set(OpenClicky.Core.ScreenUnderstanding.ScreenPrivacySettings.PausedKey, paused);
        trayIcon.CheckForUpdatesRequested += () => ShowUpdates(checkNow: true);
        trayIcon.UpdateRequested += () => ShowUpdates(checkNow: false);
        trayIcon.DiagnosticsRequested += ShowDiagnostics;
        // A new version found by the automatic check: one discreet notification per version.
        updater.NewVersionFound += release => trayIcon.NotifyUpdateAvailable(release.Version, TrayShouldShow());
        // The app icon's colour (Settings › General): the tray and every window drawn from now on; the
        // Settings window follows it itself.
        void ApplyAppIconColor()
        {
            OpenClickyMarkDrawing.CurrentColor = dictationSettings.AppIconColor;
            trayIcon.SetColor(dictationSettings.AppIconColor);
        }
        ApplyAppIconColor();
        dictationSettings.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(DictationSettings.AppIconColor)) dispatcher.BeginInvoke(ApplyAppIconColor);
        };
        Companion.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName is nameof(CompanionManager.IsTrayIconVisible) or nameof(CompanionManager.HudPlacement))
            {
                trayIcon.IsVisible = TrayShouldShow();
            }
        };
    }

    // MARK: - ICompanionHost

    private DictationWindow Window()
    {
        if (dictationWindow is not null) return dictationWindow;
        var controller = Companion.DictationTakeController;
        mainWindowServices = new MainWindowServices
        {
            Settings = dictationSettings,
            SpaceStore = spaceStore,
            TakeStore = takeStore,
            AudioStore = controller?.AudioStore ?? new TakeAudioStore(),
            Preferences = preferences,
            Companion = Companion,
            History = new DictationHistoryActions(Companion),
            Updater = updater,
            Services = new LiveSettingsServices(
                KokoroVoice.Shared is { } kokoro ? ModelDownloadRow.For(kokoro, platform.MainThread) : new DetachedModelDownload(KokoroVoice.DownloadSizeText),
                ParakeetDictation.Shared is { } parakeet ? ModelDownloadRow.For(parakeet, platform.MainThread) : new DetachedModelDownload(ParakeetDictation.DownloadSizeText),
                new AudioPlayer()),
            VoiceModels = VoiceModelRuntime.Shared,
            AssistantLocalSttId = () => OnDeviceHearingProvider.LocalModelId(Companion.BuddyDictationManager.TranscriptionProvider),
            TourPointer = Companion.SettingsTourPointer,
            TourNarrator = new RecordedVoiceTourNarrator(Companion.RecordedVoice),
            LoginItem = platform.LoginItem,
            Microphones = platform.Microphones,
            MicrophonePermission = platform.MicrophonePermission,
            CreateAudioCapture = platform.CreateAudioCapture,
            OfflineSpeech = platform.OfflineSpeech,
            IsVoiceInputBusy = () => Companion.IsTakeInProgress || Companion.IsAlwaysListening
                || Companion.VoiceState != CompanionVoiceState.Idle,
            FrontmostApp = platform.FrontmostApp,
            SystemVoice = platform.SystemVoice,
            AudioPlayer = platform.AudioPlayer,
            Clipboard = platform.Clipboard,
            TextInserter = platform.TextInserter,
        };
        dictationWindow = new DictationWindow(mainWindowServices);
        return dictationWindow;
    }

    public void ShowDictationWindow(DictationSection? section, DictationSettingsPage? settingsPage) => Window().Open(section, settingsPage);

    public void StartSettingsTour()
    {
        var window = Window();
        window.Open(settingsPage: DictationSettingsPage.General);
        window.StartSettingsTour();
    }

    public void StopSettingsTour() => dictationWindow?.Tour.Stop();

    public (ScreenPoint Location, ScreenRect DisplayFrame)? TourPrimaryButtonLocation() => companionUi.IslandWindows.TourPrimaryButtonLocation();

    public void PresentMicrophoneMenu(Action chosen) =>
        MicrophoneMenu.Present(platform.Microphones, dictationSettings.PreferredMicrophoneUID, microphoneId =>
        {
            dictationSettings.PreferredMicrophoneUID = microphoneId;
            chosen();
        });

    public void RevealSettingsFile()
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{OpenClickyConfiguration.SettingsFilePath}\""); }
        catch (Exception error) { AppLog.Write($"settings: couldn't reveal shell.json ({error.Message})"); }
    }

    public void Quit()
    {
        AppLog.Write("quit");
        // Stopped now, with the windows still open: at Application.Exit they are closed already,
        // and hiding a closed window throws ("Cannot set Visibility … after a Window has closed").
        try
        {
            Dispose();
        }
        catch (Exception error)
        {
            AppLog.Write($"quit: stop failed: {error.Message}");
        }
        application.Shutdown();
    }

    /// <summary>Puts text on the clipboard; another app holding it is logged, not thrown.</summary>
    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException error) { AppLog.Write($"clipboard: copy failed: {error.Message}"); }
    }

    // MARK: - Diagnostics (0.14)

    /// <summary>A second launch with this argument opens the diagnostics page of the running app.</summary>
    public const string ShowDiagnosticsArgument = "--pley-diagnostics";

    private Diagnostics.DiagnosticsWindow? diagnosticsWindow;

    /// <summary>The local diagnostics page (tray, launcher, or a second launch with --pley-diagnostics); one at a time.</summary>
    private void ShowDiagnostics()
    {
        if (diagnosticsWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        diagnosticsWindow = new Diagnostics.DiagnosticsWindow(new Diagnostics.DiagnosticsSources
        {
            Shortcuts = () =>
            [
                new("Lanceur", launcher.HasShortcut ? "enregistré" : $"indisponible (erreur Windows {launcher.ShortcutError})", launcher.HasShortcut ? "ok" : "warning"),
                new("Dictée", dictationSettings.DictationKey.KeycapLabel()),
            ],
            Updates = () =>
            [
                new("Mises à jour", updater.IsConfigured ? "installé par Velopack" : "version non installée (pas de mise à jour)"),
            ],
        });
        diagnosticsWindow.Closed += (_, _) => diagnosticsWindow = null;
        diagnosticsWindow.Show();
    }

    // MARK: - Power and memory

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs eventArgs)
    {
        if (eventArgs.Mode == PowerModes.Resume) dispatcher.BeginInvoke(Companion.NoteSystemResumed);
    }

    private const int LowMemoryResourceNotification = 0;
    private bool wasLowOnMemory;

    /// <summary>Windows' low-memory signal (the Mac's memory-pressure source): the local models give their memory back.</summary>
    private void CheckMemory()
    {
        if (lowMemoryNotification == 0 || !QueryMemoryResourceNotification(lowMemoryNotification, out var isLow)) return;
        if (isLow && !wasLowOnMemory) Companion.UnloadForMemoryPressure();
        wasLowOnMemory = isLow;
    }

    [DllImport("kernel32.dll")]
    private static extern nint CreateMemoryResourceNotification(int notificationType);

    [DllImport("kernel32.dll")]
    private static extern bool QueryMemoryResourceNotification(nint resourceNotificationHandle, out bool resourceState);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        memoryWatch.Stop();
        if (lowMemoryNotification != 0) CloseHandle(lowMemoryNotification);
        // First, while the app still runs: the open notes stay marked open for the next start.
        try { noteWindows.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: notes not closed cleanly: {error.Message}"); }
        AnswerNotes.Current = null;
        try { TaskWidget.TaskWidgetManager.Current?.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: tasks widget not closed cleanly: {error.GetType().Name}"); }
        try { smartDictation.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: smart dictation not stopped cleanly: {error.Message}"); }
        try { snippets.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: snippets not stopped cleanly: {error.Message}"); }
        try { clipHistory.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: clipboard history not stopped cleanly: {error.Message}"); }
        try { sync.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: sync not stopped cleanly: {error.Message}"); }
        try { dataLibrary.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: data library not stopped cleanly: {error.Message}"); }
        try { screenRegion.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: screen region not stopped cleanly: {error.Message}"); }
        try { conversations.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: conversations not saved cleanly: {error.Message}"); }
        try { pleyMemory.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: memory not saved cleanly ({error.GetType().Name})"); }
        try { LocalLlm.PleyLocalHost.Dispose(); }
        catch (Exception error) { AppLog.Write($"pley local: dispose failed ({error.GetType().Name})"); }
        try { taskReminders.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: task reminders not stopped cleanly ({error.GetType().Name})"); }
        try
        {
            OpenClicky.Core.PleyTasks.PleyTasksHub.Service = null;
            pleyTasks.Dispose();
        }
        catch (Exception error) { AppLog.Write($"quit: tasks not stopped cleanly ({error.GetType().Name})"); }
        try { personalSpace.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: personal space not stopped cleanly ({error.GetType().Name})"); }
        try { onboarding.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: onboarding not closed cleanly ({error.GetType().Name})"); }
        try { setup.Dispose(); }
        catch (Exception error) { AppLog.Write($"quit: setup suggestions not closed cleanly ({error.GetType().Name})"); }
        mouseTalkObservation.Dispose();
        foreach (var observation in markerKeyObservations) observation.Dispose();
        OpenClickyConfiguration.SettingsChanged -= refreshMarkerKeys;
        pointerColorObservation.Dispose();
        pointerStyleObservation.Dispose();
        reduceMotionObservation.Dispose();
        SystemParameters.StaticPropertyChanged -= systemAppearanceChanged;
        mouseTalk.Dispose();
        screenMarker.Dispose();
        try
        {
            Companion.Dispose();
        }
        catch (Exception error)
        {
            AppLog.Write($"quit: companion stop failed: {error.Message}");
        }
        launcher.Close();
        trayIcon.Dispose();
        updater.Dispose();
        guidedStepInput.Dispose();
        companionUi.Dispose();
        if (dictationWindow is not null) { dictationWindow.HidesOnClose = false; dictationWindow.Close(); }
        takeStore?.Dispose();
        OpenClickyConfiguration.StopWatchingSettingsFile();
        platform.Dispose();
    }
}
