// The entry point (OpenClickyApp.swift's OpenClickyMain + CompanionAppDelegate's launch flags).
// In order: Velopack's install/update hooks; the Kokoro, Parakeet and Moonshine helper processes (the same exe
// with a flag, before any UI); the headless smoke and demo flags; one PleyCompanion per session (a
// second launch opens the window of the first); then the WPF app with no main window, built by
// AppComposition. Unhandled exceptions are written to app.log and the app keeps running.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Windows.AppWindow;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Platform;
using OpenClicky.Windows.Speech;
using Velopack;

namespace OpenClicky.Windows;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack first: an install, update or uninstall hook runs here and exits.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        if (SherpaHelperMain.IsHelperInvocation(args)) return SherpaHelperMain.Run(args);
        if (Speech.Transcribe.TranscribeHelperMain.IsHelperInvocation(args)) return Speech.Transcribe.TranscribeHelperMain.Run(args);

        if (args is ["--pley-smoke-launcher", var folder]) return Launcher.LauncherProbe.Run(folder);
        if (args is [Speech.Transcribe.VoxtralProbe.Argument, var voxtralFolder]) return Speech.Transcribe.VoxtralProbe.Run(voxtralFolder);
        if (args is ["--pley-smoke-cursor", var cursorFolder]) return Overlay.CursorProbe.Run(cursorFolder);
        if (args is [Notes.NotesProbe.Argument, var notesFolder]) return Notes.NotesProbe.Run(notesFolder);
        if (args is [TaskWidget.TaskWidgetProbe.Argument, var widgetFolder]) return TaskWidget.TaskWidgetProbe.Run(widgetFolder);
        if (args is ["--pley-smoke-quicklinks", var quicklinksFolder]) return Quicklinks.QuicklinksSmoke.Run(quicklinksFolder);
        if (args is ["--pley-smoke-extensions", var extensionsFolder]) return Extensions.ExtensionsSmoke.Run(extensionsFolder);
        if (args is ["--pley-smoke-routines", var routinesFolder]) return Routines.RoutinesSmoke.Run(routinesFolder);
        if (args is ["--pley-smoke-snippets", var snippetsFolder]) return Snippets.SnippetProbe.Run(snippetsFolder);
        if (args is [Launcher.LauncherActionsProbe.Argument, var actionsFolder]) return Launcher.LauncherActionsProbe.Run(actionsFolder);
        if (args is [Launcher.SystemCommandsProbe.Argument, var systemFolder]) return Launcher.SystemCommandsProbe.Run(systemFolder);
        if (args is [Windowing.WindowsProbe.Argument, var windowsFolder]) return Windowing.WindowsProbe.Run(windowsFolder);
        if (args is [ClipHistory.ClipHistoryProbe.Argument, var clipboardFolder]) return ClipHistory.ClipHistoryProbe.Run(clipboardFolder);
        if (args is [ScreenRegion.ScreenRegionProbe.Argument, var regionFolder]) return ScreenRegion.ScreenRegionProbe.Run(regionFolder);
        if (args is [FileSearch.FileSearchProbe.Argument, var filesFolder]) return FileSearch.FileSearchProbe.Run(filesFolder);
        if (args is [DataLibrary.DataLibraryProbe.Argument, var dataFolder]) return DataLibrary.DataLibraryProbe.Run(dataFolder);
        if (args is [PleyTasks.PleyTasksProbe.Argument, var tasksFolder]) return PleyTasks.PleyTasksProbe.Run(tasksFolder);
        if (args is ["--pley-smoke-island", var islandFolder]) return Island.IslandProbe.Run(islandFolder);
        if (args is [Annotations.AnnotationFollowProbe.Argument, var followFolder]) return Annotations.AnnotationFollowProbe.Run(followFolder);
        if (args is [Theme.PleyGalleryProbe.Argument, var galleryFolder]) return Theme.PleyGalleryProbe.Run(galleryFolder);
        if (args is [Onboarding.OnboardingProbe.Argument, var onboardingFolder]) return Onboarding.OnboardingProbe.Run(onboardingFolder);
        if (args is [PersonalSpace.PersonalSpaceProbe.Argument, var personalSpaceFolder]) return PersonalSpace.PersonalSpaceProbe.Run(personalSpaceFolder);
        if (args is [TaskReminders.TaskRemindersProbe.Argument, var remindersFolder]) return TaskReminders.TaskRemindersProbe.Run(remindersFolder);
        if (args is [Setup.SetupSuggestionsProbe.Argument, var suggestionsFolder]) return Setup.SetupSuggestionsProbe.Run(suggestionsFolder);
        if (args is [Theme.PleyGallery.Argument]) return Theme.PleyGallery.ShowWindow();
        if (args is [Diagnostics.RobustnessProbe.Argument, var robustnessFolder]) return Diagnostics.RobustnessProbe.Run(robustnessFolder);
        if (SmokeCommands.TryRun(args) is { } smokeExitCode) return smokeExitCode;

        // PleyCompanion has no account: the windows and demos below never call OpenClicky's hosted service (0.12.9).
        OpenClickyConfiguration.HostedAccountsEnabled = false;

        if (args.Contains("--openclicky-ui-demo"))
        {
            var folderIndex = Array.IndexOf(args, "--shots");
            UiDemo.Run(folderIndex >= 0 && folderIndex + 1 < args.Length ? args[folderIndex + 1] : null);
            return 0;
        }
        if (args.Contains("--openclicky-window-demo"))
        {
            MainWindowDemo.Run(args);
            // The navigation stress test sets its verdict here.
            return Environment.ExitCode;
        }

        AppLog.Write($"launch: {AppIdentity.Name} {typeof(Program).Assembly.GetName().Version} ({RuntimeInformation.ProcessArchitecture}, {Environment.OSVersion.VersionString})");
        using var singleInstance = new SingleInstance();
        if (!singleInstance.TryBecomePrimary(args))
        {
            // Another PleyCompanion runs: it got our arguments and opens its window.
            return 0;
        }

        // Réseau d'entreprise: the proxy and the AI gateway chosen in Fournisseurs IA, before the first request.
        OpenClicky.Core.Network.NetworkRouting.Start(new Network.DpapiNetworkSecretProtector());

        // Debug: let screenshots (and so the person's own screen captures) see the floating windows,
        // which are otherwise left out of every capture (WDA_EXCLUDEFROMCAPTURE).
        if (args.Contains("--openclicky-capturable-windows") || Environment.GetEnvironmentVariable("OPENCLICKY_CAPTURABLE_WINDOWS") == "1")
        {
            UiDemo.AllowScreenCapture();
        }

        var application = new App();
        application.InitializeComponent();
        InstallExceptionHandlers(application);
        AppComposition? composition = null;
        application.Startup += (_, _) =>
        {
            // Logs any moment the UI thread stops answering, and what held it (0.12.9).
            UiThreadWatchdog.Start(application.Dispatcher);
            try
            {
                composition = new AppComposition(application, singleInstance, args);
                composition.Start();
            }
            catch (Exception error)
            {
                AppLog.Write($"launch: failed: {error}");
                application.Shutdown(1);
            }
        };
        application.Exit += (_, _) =>
        {
            composition?.Dispose();
            UiThreadWatchdog.Current?.Dispose();
        };
        return application.Run();
    }

    private static void InstallExceptionHandlers(Application application)
    {
        application.DispatcherUnhandledException += (_, eventArgs) =>
        {
            AppLog.Write($"error: unhandled on the UI thread: {eventArgs.Exception}");
            eventArgs.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            AppLog.Write($"error: unobserved task exception: {eventArgs.Exception}");
            eventArgs.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            AppLog.Write($"error: unhandled (terminating: {eventArgs.IsTerminating}): {eventArgs.ExceptionObject}");
    }
}

/// <summary>Writes to the console a smoke flag was started from (a WinExe has none of its own).</summary>
internal static class ConsoleAttachment
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    public static void Attach()
    {
        if (!AttachConsole(AttachParentProcess)) AllocConsole();
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        Console.SetOut(output);
        Console.SetError(output);
        Console.WriteLine();
    }
}
