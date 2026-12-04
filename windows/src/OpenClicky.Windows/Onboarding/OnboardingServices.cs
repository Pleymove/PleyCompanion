// Ce dont la fenêtre d’accueil a besoin du reste de l’application, derrière une interface : l’application réelle
// (OnboardingModule) et la sonde de la CI (OnboardingProbe, sans profil ni réseau) en fournissent chacune une.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Windows.Onboarding;

/// <summary>L’essai de dictée : le niveau du microphone pendant la prise, puis le texte reconnu.</summary>
internal interface IOnboardingDictationTest
{
    /// <summary>La personne a commencé à dicter.</summary>
    event Action? Listening;

    /// <summary>Niveau du microphone, 0 à 1, sur le fil de l’interface.</summary>
    event Action<double>? Level;

    /// <summary>La prise est finie : texte reconnu et niveau le plus fort entendu, sur le fil de l’interface.</summary>
    event Action<string, double>? Finished;

    void Begin();

    void End();
}

internal interface IOnboardingServices
{
    DictationHotkey DictationKey { get; }
    IOnboardingProviders Providers { get; }
    IOnboardingVoiceModels VoiceModels { get; }
    OnboardingNarrator Narrator { get; }
    IOnboardingDictationTest DictationTest { get; }

    /// <summary>Lit le matériel, hors du fil de l’interface.</summary>
    Task<HardwareProfile> DetectHardwareAsync();

    string MicrophoneName();
    void ChangeMicrophone(Action chosen);

    void OpenLauncher();

    /// <summary>Pley Notes : créer, ouvrir, styler et supprimer de vraies notes (étape 4).</summary>
    PleyNotesService Notes { get; }

    /// <summary>Ce qui est réellement prêt maintenant, pour le récapitulatif.</summary>
    OnboardingCapabilities Capabilities();

    void OpenQuicklinks();
    void OpenSnippets();
    void ShowPointer();

    bool MemoryEnabled { get; set; }
    void ShowMemory();
    bool HasObsidianVault { get; }
    void ShowObsidianSetup();
    bool SyncConfigured { get; }
    void ShowSync();

    bool IsOpenAtLogin { get; }
    bool SetOpenAtLogin(bool enabled);
    void OpenSettings(DictationSettingsPage page);
    void OpenDataLibrary();
    void OpenModelsFolder();

    /// <summary>L’accueil s’arrête (terminé, ignoré ou mis de côté).</summary>
    void Ended(OnboardingStatus status);
}

/// <summary>Le matériel de ce PC, lu sans droits particuliers.</summary>
internal static class WindowsHardware
{
    public static HardwareProfile Detect(string modelsFolder)
    {
        double? memory = null;
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref status)) memory = Math.Round(status.TotalPhysical / (1024.0 * 1024 * 1024), 1);
        var card = Platform.GraphicsCards.Biggest();
        double? free = null;
        string? drive = null;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(modelsFolder));
            if (!string.IsNullOrEmpty(root))
            {
                var info = new DriveInfo(root);
                free = Math.Round(info.AvailableFreeSpace / 1_000_000_000.0, 1);
                drive = root.TrimEnd('\\');
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Write($"onboarding: free space unreadable ({error.GetType().Name})");
        }
        return new HardwareProfile(memory, card?.Name, card?.MemoryGB, free, drive, Environment.ProcessorCount,
            System.Runtime.Intrinsics.X86.Avx2.IsSupported);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    /// <summary>Ouvre un dossier dans l’Explorateur (créé s’il n’existe pas encore).</summary>
    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write($"onboarding: folder not opened ({error.GetType().Name})");
        }
    }
}

/// <summary>L’essai de dictée sur la vraie dictée du compagnon (TakeFinished, niveau de l’orbe).</summary>
internal sealed class CompanionDictationTest(CompanionManager companion) : IOnboardingDictationTest
{
    private bool listening;
    private bool active;
    private double loudest;

    public event Action? Listening;
    public event Action<double>? Level;
    public event Action<string, double>? Finished;

    public void Begin()
    {
        if (active) return;
        active = true;
        companion.TakeStateChanged += OnTakeState;
        companion.TakeFinished += OnTakeFinished;
        companion.Orb.PropertyChanged += OnOrbChanged;
    }

    public void End()
    {
        if (!active) return;
        active = false;
        companion.TakeStateChanged -= OnTakeState;
        companion.TakeFinished -= OnTakeFinished;
        companion.Orb.PropertyChanged -= OnOrbChanged;
    }

    // Chaque prise a son numéro : un résultat reçu pour la prise en cours (TakeFinished arrive avant le retour à Idle)
    // empêche de la déclarer muette ensuite.
    private int take;
    private int finishedTake;

    private void OnTakeState(DictationTakeController.TakeState state)
    {
        if (state == DictationTakeController.TakeState.Listening)
        {
            take++;
            listening = true;
            loudest = 0;
            Listening?.Invoke();
        }
        else if (state == DictationTakeController.TakeState.Idle && listening)
        {
            listening = false;
            // Une prise sans mots ne devient jamais un TakeFinished : l’essai le dit quand même.
            _ = ReportSilenceLaterAsync(take, loudest);
        }
    }

    private async Task ReportSilenceLaterAsync(int endedTake, double heard)
    {
        if (finishedTake == endedTake) return;
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        if (active && finishedTake != endedTake && take == endedTake) Finished?.Invoke("", heard);
    }

    private void OnTakeFinished(TakeRecord record)
    {
        finishedTake = take;
        Finished?.Invoke(record.DisplayText, Math.Max(loudest, listening ? companion.Orb.AudioLevel : loudest));
    }

    private void OnOrbChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName != nameof(OrbModel.AudioLevel) || !listening) return;
        var level = companion.Orb.AudioLevel;
        loudest = Math.Max(loudest, level);
        Level?.Invoke(level);
    }
}
