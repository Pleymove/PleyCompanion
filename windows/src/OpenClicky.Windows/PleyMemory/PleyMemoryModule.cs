// Pley Memory (0.14) on Windows: the service (Core/PleyMemory), its window, its launcher rows and the spoken commands'
// hub. Off by default: nothing is kept or sent until the person switches it on in the window or in Paramètres ›
// Mémoire. AppComposition creates it once and disposes it on quit (the memories not yet written are saved then).

using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Windows.PleyMemory;

internal sealed class PleyMemoryModule : IPleyMemoryWindow, IDisposable
{
    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private readonly Action<string> copy;
    private PleyMemoryWindow? window;
    private bool isDisposed;

    public PleyMemoryService Service { get; }
    public MemoryLauncherProvider LauncherProvider { get; }

    private PleyMemoryModule(Preferences preferences, Dispatcher dispatcher, Action<string> copy)
    {
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        this.copy = copy;
        Service = new PleyMemoryService(new MemoryStore(new MemoryFileStorage(MemoryFileStorage.DefaultPath)), preferences);
        LauncherProvider = new MemoryLauncherProvider(Service, Show, copy);
    }

    public static PleyMemoryModule Create(Preferences preferences, Dispatcher dispatcher, Action<string> copy)
    {
        var module = new PleyMemoryModule(preferences, dispatcher, copy);
        module.Service.Start();
        PleyMemoryHub.Current = module.Service;
        PleyMemoryHub.Window = module;
        return module;
    }

    public void Show() => dispatcher.InvokeAsync(() => ShowWindow());

    public void ShowObsidianSetup() => dispatcher.InvokeAsync(() =>
    {
        // Espace personnel (mission F) : la visite Obsidian, sans ouvrir la fenêtre de la mémoire derrière elle, sauf quand
        // l’accueil est déjà ouvert sur une autre visite.
        if (PersonalSpace.PersonalSpaceHub.Services is { } personalSpace
            && !System.Windows.Application.Current.Windows.OfType<Onboarding.OnboardingWindow>().Any())
        {
            personalSpace.ShowObsidianTour();
            return;
        }
        ShowWindow()?.ShowObsidianSetup();
    });

    private PleyMemoryWindow? ShowWindow()
    {
        if (isDisposed) return null;
        if (window is null)
        {
            window = new PleyMemoryWindow(Service, preferences, copy);
            window.Closed += (_, _) => window = null;
            window.Show();
        }
        if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
        return window;
    }

    public void OpenVaultNote(string vaultPath, string relativePath) => ObsidianLauncher.OpenNote(vaultPath, relativePath);

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        if (PleyMemoryHub.Current == Service) PleyMemoryHub.Current = null;
        if (PleyMemoryHub.Window == this) PleyMemoryHub.Window = null;
        window?.Close();
        Service.Dispose();
    }
}
