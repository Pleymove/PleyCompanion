//
//  ClipboardWatcher.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Records what is copied. Windows tells a message-only window of every clipboard change
//  (AddClipboardFormatListener, Platform/Win32Clipboard.cs's ClipboardChangeListener); this class
//  then reads the clipboard on its own STA thread, never on the UI thread, a moment later so a
//  copy's several formats are all there. Before any content is read, ClipCapturePolicy.DecideSource
//  looks only at who copied and how (the "do not record" markers, the clipboard owner, the window in
//  front): a password manager's or a private window's copy is never read. Then the content is read
//  (files, then text, then an image), checked again (size, images setting, secrets) and kept.
//  Nothing is logged but the decision; the content never goes to the log, the network or an AI.
//

using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ClipHistory;

internal sealed class ClipboardWatcher : IDisposable
{
    /// <summary>Copies bigger than this many pixels are not read (an 8K capture holds 33 million).</summary>
    private const long MaximumImagePixels = 40_000_000;

    /// <summary>The thumbnail's longest side, for the launcher's preview and the window's list.</summary>
    public const int ThumbnailSize = 320;

    /// <summary>A copy is read this long after Windows announced it, so every format is on the clipboard.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(120);

    [DllImport("user32.dll")]
    private static extern nint GetClipboardOwner();

    [DllImport("ole32.dll")]
    private static extern int OleInitialize(nint reserved);

    [DllImport("ole32.dll")]
    private static extern void OleUninitialize();

    private readonly ClipHistoryStore store;
    private readonly Func<ClipHistorySettings> settings;
    private readonly Func<IReadOnlyList<string>> screenExcludedApps;
    private readonly IClipboard clipboard;
    private readonly ITextInserter inserter;
    private readonly AutoResetEvent changed = new(false);
    private readonly object gate = new();
    private ClipboardChangeListener? listener;
    private Thread? worker;
    private volatile bool disposed;
    private uint lastSequence;

    public ClipboardWatcher(ClipHistoryStore store, Func<ClipHistorySettings> settings, Func<IReadOnlyList<string>> screenExcludedApps,
                            IClipboard clipboard, ITextInserter inserter)
    {
        this.store = store;
        this.settings = settings;
        this.screenExcludedApps = screenExcludedApps;
        this.clipboard = clipboard;
        this.inserter = inserter;
    }

    /// <summary>A copy was kept or skipped (the reason only, never the content), for the probe and the log.</summary>
    public event Action<ClipSkipReason, ClipItem?>? Captured;

    public bool IsRunning
    {
        get { lock (gate) return listener is not null; }
    }

    /// <summary>On: listen from now on (what is on the clipboard already is not news). Off: stop listening.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (gate)
        {
            if (disposed || enabled == (listener is not null)) return;
            if (!enabled)
            {
                listener!.ClipboardChanged -= OnChanged;
                listener.Dispose();
                listener = null;
                AppLog.Write("clipboard history: stopped listening");
                return;
            }
            lastSequence = clipboard.SequenceNumber;
            if (worker is null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "PleyCompanion clipboard history" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }
            var started = new ClipboardChangeListener();
            started.ClipboardChanged += OnChanged;
            try { started.Start(); }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                AppLog.Write($"clipboard history: could not listen to the clipboard ({error.GetType().Name})");
                started.ClipboardChanged -= OnChanged;
                started.Dispose();
                return;
            }
            listener = started;
            AppLog.Write("clipboard history: listening");
        }
    }

    /// <summary>Reads the clipboard now, on the calling thread (STA). For the probe; the app goes through the worker.</summary>
    internal (ClipSkipReason Reason, ClipItem? Item) CaptureNow() => Capture(force: true);

    private void OnChanged()
    {
        try { if (!disposed) changed.Set(); }
        catch (ObjectDisposedException) { }
    }

    private void Run()
    {
        // The OLE clipboard (WPF's Clipboard) needs OLE on this thread, as a WPF dispatcher thread has it.
        var ole = OleInitialize(0) >= 0;
        try { Loop(); }
        finally { if (ole) OleUninitialize(); }
    }

    private void Loop()
    {
        while (!disposed)
        {
            changed.WaitOne();
            if (disposed) return;
            Thread.Sleep(SettleDelay);
            changed.Reset();
            try
            {
                var (reason, item) = Capture(force: false);
                if (reason != ClipSkipReason.None) AppLog.Write($"clipboard history: copy skipped ({ClipCapturePolicy.Explain(reason)})");
                Captured?.Invoke(reason, item);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"clipboard history: capture failed ({error.GetType().Name})");
            }
        }
    }

    private (ClipSkipReason, ClipItem?) Capture(bool force)
    {
        var sequence = clipboard.SequenceNumber;
        if (!force && sequence == lastSequence) return (ClipSkipReason.None, null);
        lastSequence = sequence;

        var current = settings();
        if (store.IsReadOnly) return (ClipSkipReason.Disabled, null);
        var (context, sourceName) = Context();
        var screen = screenExcludedApps();
        var source = ClipCapturePolicy.DecideSource(context, current, screen);
        if (source != ClipSkipReason.None) return (source, null);

        var capture = Read(current.KeepImages, context, sourceName);
        // The checks above belong to the copy that was there when they ran: if another copy arrived meanwhile
        // (during a retry, say), this content may be that copy, with other markers and another source. Drop it
        // and read again from the start.
        if (clipboard.SequenceNumber != sequence)
        {
            try { changed.Set(); }
            catch (ObjectDisposedException) { }
            return (ClipSkipReason.ChangedWhileReading, null);
        }
        if (capture is null) return (ClipSkipReason.Empty, null);
        var decision = ClipCapturePolicy.Decide(capture, context, current, screen);
        if (decision != ClipSkipReason.None) return (decision, null);
        var thumbnail = capture.Kind == ClipKind.Image && capture.Png is { } png ? Thumbnail(png) : null;
        return (ClipSkipReason.None, store.Add(capture, current, thumbnail));
    }

    private (ClipCaptureContext Context, string? SourceName) Context()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var front = foreground == 0 ? null : ProcessDescriber.Describe(NativeMethods.ProcessIdOf(foreground));
        var owner = GetClipboardOwner();
        var ownerProcess = owner == 0 ? 0 : NativeMethods.ProcessIdOf(owner);
        // Some apps copy with no owner window (delayed rendering, console): the app in front copied then.
        var source = ownerProcess == 0 ? front : ProcessDescriber.Describe(ownerProcess);
        var context = new ClipCaptureContext(
            IsMarkedPrivate: clipboard.ContainsTransientContent(),
            SourceApp: source?.ImageName,
            ForegroundApp: front?.ImageName,
            ForegroundTitle: foreground == 0 ? null : NativeMethods.WindowTitle(foreground),
            SinceOwnPaste: DateTimeOffset.UtcNow - inserter.LastInsertedAt);
        return (context, source?.DisplayName);
    }

    /// <summary>Files first (Explorer also puts their names as text), then text (Word and Excel also put a picture), then an image.</summary>
    private static ClipCapture? Read(bool keepImages, ClipCaptureContext context, string? sourceName)
    {
        var data = WithRetry<IDataObject>(() => Clipboard.GetDataObject());
        if (data is null) return null;
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            return new ClipCapture { Kind = ClipKind.Files, Paths = paths, SourceApp = context.SourceApp, SourceName = sourceName };
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string { Length: > 0 } text && !string.IsNullOrWhiteSpace(text))
            return ClipCapture.FromText(text, context.SourceApp, sourceName);
        if (!keepImages) return null;
        var png = ReadPng(data);
        if (png is null) return null;
        return new ClipCapture
        {
            Kind = ClipKind.Image, Png = png.Value.Bytes, ImageWidth = png.Value.Width, ImageHeight = png.Value.Height,
            SourceApp = context.SourceApp, SourceName = sourceName,
        };
    }

    /// <summary>The "PNG" format when an app gives it (browsers, Office: keeps transparency), else the bitmap, as PNG.</summary>
    private static (byte[] Bytes, int Width, int Height)? ReadPng(IDataObject data)
    {
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream stream && stream.Length is > 0 and <= ClipCapturePolicy.MaxImageBytes)
        {
            var bytes = stream.ToArray();
            try
            {
                var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if ((long)frame.PixelWidth * frame.PixelHeight <= MaximumImagePixels) return (bytes, frame.PixelWidth, frame.PixelHeight);
                return null;
            }
            catch (Exception error) when (error is NotSupportedException or FileFormatException or ArgumentException)
            {
                // Not a PNG after all: try the bitmap.
            }
        }
        if (!data.GetDataPresent(DataFormats.Bitmap)) return null;
        var image = WithRetry<BitmapSource>(() => Clipboard.GetImage());
        if (image is null || (long)image.PixelWidth * image.PixelHeight > MaximumImagePixels) return null;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return (output.ToArray(), image.PixelWidth, image.PixelHeight);
    }

    /// <summary>At most <see cref="ThumbnailSize"/> pixels on the longest side, as PNG; null when the image cannot be decoded.</summary>
    internal static byte[]? Thumbnail(byte[] png)
    {
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
            BitmapSource small = frame;
            if (longest > ThumbnailSize)
            {
                var scale = (double)ThumbnailSize / longest;
                small = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(small));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Another app may hold the clipboard open for a moment (often another clipboard manager).</summary>
    private static T? WithRetry<T>(Func<T?> read) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return read(); }
            catch (ExternalException) when (attempt < 5)
            {
                Thread.Sleep(30);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (listener is not null)
            {
                listener.ClipboardChanged -= OnChanged;
                listener.Dispose();
                listener = null;
            }
        }
        changed.Set();
        // The event is left to the finalizer when the worker is still busy (a slow clipboard read), never disposed under it.
        if (worker is null || worker.Join(TimeSpan.FromSeconds(2))) changed.Dispose();
    }
}
