// The library of saved drawings, put together: the launcher's rows (DrawingsLauncherProvider over a DrawingLibraryIndex
// kept in memory), the library window, the companion that puts a drawing back on the screen, and the recorder's settings.
// AppComposition registers it with two lines, after the recorder and the companion exist:
//
//     var drawings = DrawingLibraryModule.Create(Companion, drawingRecorder, preferences);
//     providers.Register(drawings.Provider);
//
// Files are only opened from Videos\PleyCompanion and only as the kinds the library lists (.html, .mp4, .png); deleting
// sends them to the Windows recycle bin, after the person confirmed it.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Windows.Plugins.DrawStage;

public sealed class DrawingLibraryModule : IDrawingLibraryHost
{
    private static readonly string[] OpenableExtensions = [DrawingAnimationExport.Extension, ".mp4", ".png"];

    private readonly CompanionManager companion;
    private readonly Preferences preferences;
    private readonly List<IDisposable> observations = [];
    private DrawingLibraryWindow? window;

    private DrawingLibraryModule(CompanionManager companion, Preferences preferences)
    {
        this.companion = companion;
        this.preferences = preferences;
        Index = new DrawingLibraryIndex(() => DrawingRecorder.Folder, AppLog.Write);
        Provider = new DrawingsLauncherProvider(Index, this);
    }

    /// <summary>The module, its index listed once in the background; the recorder follows the video settings (resolution,
    /// voice in the video and in the animation) and each save lists the library again.</summary>
    internal static DrawingLibraryModule Create(CompanionManager companion, DrawingRecorder recorder, Preferences preferences)
    {
        var module = new DrawingLibraryModule(companion, preferences);
        void ApplySettings()
        {
            recorder.Resolution = DrawingVideoQuality.Resolution(preferences);
            recorder.VideoWithVoice = DrawingVideoQuality.VideoVoice(preferences);
            recorder.AnimationWithVoice = DrawingVideoQuality.AnimationVoice(preferences);
        }
        ApplySettings();
        foreach (var key in new[] { DrawingVideoQuality.ResolutionKey, DrawingVideoQuality.VideoVoiceKey, DrawingVideoQuality.AnimationVoiceKey })
            module.observations.Add(preferences.Observe(key, ApplySettings));
        recorder.Saved += () => _ = module.Index.RefreshAsync();
        companion.ShowDrawingLibrary = () => module.ShowLibrary();
        _ = module.Index.RefreshAsync();
        return module;
    }

    /// <summary>The library's entries kept for the launcher.</summary>
    public DrawingLibraryIndex Index { get; }

    /// <summary>The launcher's rows (id "drawings", order 60, category « Dessins »).</summary>
    public DrawingsLauncherProvider Provider { get; }

    public void ShowLibrary(string? name = null, bool rename = false) => OnUiThread(library => library.Present(name, rename));

    public void Open(string projectPath, DrawingSaveKind? thenSave = null) => companion.OpenDrawingProject(projectPath, thenSave);

    public bool OpenFile(string path)
    {
        if (!IsLibraryFile(path, OpenableExtensions)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"draw: a saved drawing's file couldn't be opened ({error.GetType().Name})");
            return false;
        }
    }

    public void Reveal(string path)
    {
        if (!Platform.ExplorerReveal.Select(path)) AppLog.Write("draw: could not show the saved drawing");
    }

    public bool Recycle(IReadOnlyList<string> paths)
    {
        var all = true;
        foreach (var path in paths)
        {
            if (!IsLibraryFile(path, DrawingLibrary.Extensions) || !File.Exists(path)) continue;
            if (!RecycleBin.Send(path)) all = false;
        }
        AppLog.Write($"draw: a saved drawing went to the recycle bin ({paths.Count} files{(all ? "" : ", some couldn't")})");
        return all;
    }

    /// <summary>A file of the library folder (not below it, nor elsewhere) of one of <paramref name="extensions"/>.</summary>
    internal static bool IsLibraryFile(string path, IReadOnlyList<string> extensions)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var folder = Path.GetFullPath(DrawingRecorder.Folder).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(Path.GetDirectoryName(full), folder, StringComparison.OrdinalIgnoreCase)
                && extensions.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private void OnUiThread(Action<DrawingLibraryWindow> show)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.InvokeAsync(() =>
        {
            if (window is null)
            {
                window = new DrawingLibraryWindow(this, Index, preferences);
                window.Closed += (_, _) => window = null;
            }
            show(window);
        });
    }
}

/// <summary>The Windows recycle bin (SHFileOperation with FOF_ALLOWUNDO): a deleted drawing can be restored from it.</summary>
internal static class RecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040, FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);

    /// <summary>Sends one file to the recycle bin, silently; false when it is still there.</summary>
    public static bool Send(string path)
    {
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            // The list of paths ends with an empty one: two NULs.
            pFrom = Path.GetFullPath(path) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        var result = SHFileOperation(ref operation);
        return result == 0 && !operation.fAnyOperationsAborted && !File.Exists(path);
    }
}
