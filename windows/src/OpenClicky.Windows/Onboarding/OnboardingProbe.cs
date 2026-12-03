// La sonde de l’accueil pour la CI (Mission 6) : « PleyCompanion.exe --pley-smoke-onboarding <dossier> ». Elle ouvre la
// vraie fenêtre d’accueil hors de l’écran avec des services simulés (aucun profil lu ni écrit, aucun réseau, aucun
// téléchargement), passe par les 13 étapes, et vérifie : textes en français sans trace d’OpenClicky, aucune voix
// quand le PC n’a pas de voix française, « Plus tard » qui garde l’étape, « Ignorer » et « Terminer » qui ferment.
// Chaque étape est dessinée à 100, 125, 150 et 200 %. Résultats : <dossier>\onboarding-report.json et PNG, ou error.txt.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingProbe
{
    public const string Argument = "--pley-smoke-onboarding";

    private static readonly Regex English = new(@"\b(the|your|you|with|click|settings|welcome|press|hold|next|skip|later|download|cancel)\b", RegexOptions.IgnoreCase);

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
                var preferences = Preferences.InMemory();
                var store = new OnboardingStore(preferences);
                var services = new ProbeServices();

                // Le parcours complet, toutes les étapes.
                var session = OnboardingSession.Start(store, isReplay: false);
                session.ChooseModules(Enum.GetValues<OpenClicky.Core.Onboarding.OnboardingModule>());
                var opening = Stopwatch.StartNew();
                var window = Open(session, services, note: null);
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                var steps = new List<string>();
                foreach (var step in session.Steps)
                {
                    session.GoTo(step);
                    await Settle();
                    if (step == OnboardingStep.Microphone)
                    {
                        services.Dictation.Simulate("Bonjour, ceci est un essai de dictée.", 0.3);
                        await Settle();
                    }
                    if (window.CurrentStep != step) failures.Add($"{step}: la fenêtre montre {window.CurrentStep}");
                    var texts = VisibleTexts(window).ToList();
                    foreach (var text in texts)
                    {
                        if (text.Contains("OpenClicky", StringComparison.OrdinalIgnoreCase) || text.Contains("Clicky", StringComparison.Ordinal)) failures.Add($"{step}: « {text} » nomme OpenClicky");
                        if (English.Match(text) is { Success: true } match) failures.Add($"{step}: mot anglais « {match.Value} » dans « {text} »");
                    }
                    var name = $"{(int)step + 1:00}-{OnboardingSteps.RawValue(step)}";
                    Draw(window, folder, name);
                    steps.Add($"{name}: {texts.Count} textes");
                }
                report["steps"] = steps;
                report["stepCount"] = session.Steps.Count;
                if (session.Steps.Count != 13) failures.Add($"{session.Steps.Count} étapes au lieu de 13");

                // Aucune voix française sur ce PC : rien n’est joué, jamais une autre langue.
                var spoken = await services.Narrator.SayAsync("Bienvenue dans PleyCompanion.", voiceWanted: true);
                report["voiceWithoutFrench"] = spoken.ToString();
                if (spoken != OnboardingVoiceKind.TextOnly || services.Player.Played > 0) failures.Add("une voix a parlé alors que le PC n’a pas de voix française");

                // « Plus tard » ferme et garde l’étape ; la reprise revient au même endroit.
                session.GoTo(OnboardingStep.Launcher);
                await Settle();
                window.Close();
                await Settle();
                var paused = store.Load();
                report["afterClose"] = paused?.Status;
                if (paused?.StatusValue != OnboardingStatus.Paused || paused.Step != "launcher") failures.Add($"fermer la fenêtre n’a pas mis la visite de côté : {paused?.Status} {paused?.Step}");
                if (OnboardingLaunchPolicy.Decide(false, paused, false) != OnboardingLaunch.Resume) failures.Add("la visite mise de côté ne reprend pas au lancement suivant");
                var resumed = OnboardingSession.Resume(store, paused!, automatic: true);
                window = Open(resumed, services, OnboardingTexts.ResumedNote);
                await Settle();
                if (window.CurrentStep != OnboardingStep.Launcher) failures.Add($"la reprise montre {window.CurrentStep}");

                // « Terminer » sur la dernière étape ferme la fenêtre et note la fin.
                resumed.GoTo(OnboardingStep.Privacy);
                await Settle();
                resumed.Next();
                await Settle();
                if (window.IsVisible) failures.Add("la fenêtre est restée ouverte après « Terminer »");
                if (store.Load()?.StatusValue != OnboardingStatus.Completed || services.EndedWith != OnboardingStatus.Completed) failures.Add("la fin de la visite n’est pas notée");

                // Relance volontaire : bienvenue, note de relance, réglages intacts.
                preferences.Set("dictation.key", "rightShift");
                var replay = OnboardingSession.Start(store, isReplay: true);
                window = Open(replay, services, OnboardingTexts.ReplayNote);
                await Settle();
                Draw(window, folder, "00-relance", [96]);
                if (window.CurrentStep != OnboardingStep.Welcome) failures.Add("la relance ne commence pas par la bienvenue");
                if (store.Load() is { } replayed && OnboardingLaunchPolicy.Decide(false, replayed with { Status = "paused" }, false) != OnboardingLaunch.None)
                    failures.Add("une relance interrompue se rouvrirait toute seule");
                replay.Dismiss();
                await Settle();
                if (window.IsVisible) failures.Add("« Ignorer la visite » n’a pas fermé la fenêtre");
                if (preferences.GetString("dictation.key") != "rightShift") failures.Add("la relance a touché un réglage");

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
                File.WriteAllText(Path.Combine(folder, "onboarding-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (failures.Count > 0) File.WriteAllLines(Path.Combine(folder, "failures.txt"), failures);
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static OnboardingWindow Open(OnboardingSession session, ProbeServices services, string? note)
    {
        var window = new OnboardingWindow(session, services, note, reduceMotion: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        return window;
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
            using var output = File.Create(Path.Combine(folder, $"accueil-{name}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }

    // MARK: - Services simulés

    private sealed class ProbePlayer : IAudioPlayer
    {
        public int Played;
        public Task PlayToCompletionAsync(byte[] audio, CancellationToken cancellationToken = default) { Played++; return Task.CompletedTask; }
        public Task PlayPcm16ToCompletionAsync(byte[] pcm16, int sampleRate, CancellationToken cancellationToken = default) { Played++; return Task.CompletedTask; }
        public bool IsPlaying => false;
        public void StopPlayback() { }
    }

    /// <summary>Un PC sans Estelle ni voix française : l’accueil doit rester muet.</summary>
    private sealed class NoFrenchVoices : IOnboardingVoices
    {
        public bool IsEstelleInstalled => false;
        public bool HasFrenchSystemVoice => false;
        public Task<byte[]> EstelleAsync(string text, CancellationToken cancellationToken) => throw new InvalidOperationException("aucune Estelle");
        public Task<byte[]> FrenchSystemVoiceAsync(string text, CancellationToken cancellationToken) => throw new InvalidOperationException("aucune voix");
    }

    private sealed class ProbeProviders : IOnboardingProviders
    {
        public OnboardingProviderSummary Current() => new("Anthropic", "API facturée à l’usage", true, ProviderPage.NotTestedSentence);
        public bool CanTest => false;
        public Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new OnboardingProviderCheck(OnboardingProviderCheckResult.NotTested, "Test non réalisé (sonde)."));
        public void OpenProviderSettings() { }
    }

    private sealed class ProbeModels : IOnboardingVoiceModels
    {
        public event Action? Changed { add { } remove { } }
        public string ModelsFolder => @"C:\Users\exemple\AppData\Local\PleyCompanion\Models";
        public IReadOnlyList<OnboardingVoiceModel> Recommended() =>
        [
            new("parakeet-ultra", "Parakeet Ultra", OnboardingModelRole.Dictation, "Dictée et écoute de l’assistant, en local", "465 Mio", 487_000_000, false, true, true, OnboardingModelPhase.Installed, 1, null),
            new("pocket-estelle", "Pocket TTS · Estelle", OnboardingModelRole.Voice, "Voix naturelle française des réponses, en local", "Environ 250 Mo", 250_000_000, true, false, false, OnboardingModelPhase.Downloading, 0.42, null),
        ];
        public void Download(string id) { }
        public void Cancel(string id) { }
        public void Select(string id) { }
    }

    internal sealed class ProbeDictation : IOnboardingDictationTest
    {
        public event Action? Listening;
        public event Action<double>? Level;
        public event Action<string, double>? Finished;
        public void Begin() { }
        public void End() { }

        public void Simulate(string text, double loudest)
        {
            Listening?.Invoke();
            Level?.Invoke(loudest);
            Finished?.Invoke(text, loudest);
        }
    }

    private sealed class ProbeServices : IOnboardingServices
    {
        public ProbePlayer Player { get; } = new();
        public ProbeDictation Dictation { get; } = new();
        public OnboardingStatus? EndedWith { get; private set; }

        public ProbeServices() => Narrator = new OnboardingNarrator(Player, new NoFrenchVoices());

        public DictationHotkey DictationKey => DictationHotkey.RightControl;
        public IOnboardingProviders Providers { get; } = new ProbeProviders();
        public IOnboardingVoiceModels VoiceModels { get; } = new ProbeModels();
        public OnboardingNarrator Narrator { get; }
        public IOnboardingDictationTest DictationTest => Dictation;
        public Task<HardwareProfile> DetectHardwareAsync() =>
            Task.FromResult(new HardwareProfile(32, "NVIDIA GeForce RTX 4090 Laptop GPU", 16, 412, "C:", 24, true));
        public string MicrophoneName() => "Microphone (Realtek Audio)";
        public void ChangeMicrophone(Action chosen) { }
        public void OpenLauncher() { }
        public void OpenQuicklinks() { }
        public void OpenSnippets() { }
        public void ShowPointer() { }
        public bool MemoryEnabled { get; set; }
        public void ShowMemory() { }
        public bool HasObsidianVault => false;
        public void ShowObsidianSetup() { }
        public bool SyncConfigured => false;
        public void ShowSync() { }
        public bool IsOpenAtLogin => false;
        public bool SetOpenAtLogin(bool enabled) => enabled;
        public void OpenSettings(DictationSettingsPage page) { }
        public void OpenDataLibrary() { }
        public void OpenModelsFolder() { }
        public void Ended(OnboardingStatus status) => EndedWith = status;
    }
}
