//
//  WgcScreenCapture.cs
//  PleyCompanion (compréhension de l'écran, 0.13.2, lot L4)
//
//  One monitor captured with Windows.Graphics.Capture: one session per capture, cursor left out, the first frame copied
//  to the CPU, then the same masks, scaling and encoding as the GDI path (ScreenCapture). Windows hidden with
//  WDA_EXCLUDEFROMCAPTURE (the overlay, the island, the orb) stay out, as with GDI.
//
//  The yellow border Windows draws around a captured screen is turned off (IsBorderRequired = false, Windows 11 and
//  Server 2022 or later) only when GraphicsCaptureAccess.RequestAccessAsync(Borderless) answers « Allowed » (Windows
//  settings, Confidentialité et sécurité). Otherwise « auto » stays on GDI (ScreenCaptureEngineChoice): a yellow frame at
//  every question is not acceptable.
//
//  The 19041 projection this app compiles against has neither IsBorderRequired nor GraphicsCaptureAccess, so both are
//  reached through their COM interfaces. Every failure answers null with a reason: the caller falls back to GDI.
//

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Security.Authorization.AppCapabilityAccess;
using WinRT;

namespace OpenClicky.Windows.Platform;

internal static unsafe class WgcScreenCapture
{
    /// <summary>No first frame by then: this capture goes through GDI.</summary>
    public static readonly TimeSpan FrameTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan AccessRequestTimeout = TimeSpan.FromSeconds(2);

    private static readonly Guid GraphicsCaptureItemInteropId = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid GraphicsCaptureItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid GraphicsCaptureSession3Id = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    private static readonly Guid GraphicsCaptureAccessStaticsId = new("743ED370-06EC-5040-A58A-901F0F757095");
    private static readonly Guid DxgiDeviceId = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    private static readonly Guid MemoryBufferByteAccessId = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");

    private static readonly object Gate = new();
    private static IDirect3DDevice? device;
    private static WgcAvailability? availability;

    /// <summary>Why WGC is unavailable or bordered, for the log and the probe (null when all is well).</summary>
    public static string? AvailabilityNote { get; private set; }

    /// <summary>The answer of GraphicsCaptureAccess.RequestAccessAsync(Borderless), for the log and the probe.</summary>
    public static string? BorderlessAccess { get; private set; }

    /// <summary>The Direct3D driver in use: "matériel" or "WARP" (software, as on the CI runner).</summary>
    public static string? DeviceKind { get; private set; }

    /// <summary>What WGC can do here, learnt on first use (the access request runs once).</summary>
    public static WgcAvailability Availability
    {
        get
        {
            lock (Gate) return availability ??= Learn();
        }
    }

    private static WgcAvailability Learn()
    {
        try
        {
            if (!GraphicsCaptureSession.IsSupported())
            {
                AvailabilityNote = "GraphicsCaptureSession.IsSupported() = false";
                return new WgcAvailability(false, false);
            }
            if (Device() is null)
            {
                AvailabilityNote = "no Direct3D 11 device";
                return new WgcAvailability(false, false);
            }
            // Measured on the CI runner (0.13.2): with the access « DeniedByUser », IsBorderRequired = false is accepted
            // and reads back false, yet the yellow border is still drawn. Only an « Allowed » answer counts.
            var access = BorderlessAccess = RequestBorderlessAccess();
            var borderless = access == nameof(AppCapabilityAccessStatus.Allowed) && CanTurnTheBorderOff();
            AvailabilityNote = borderless ? $"borderless access: {access}" : $"the border cannot be turned off (access: {access})";
            return new WgcAvailability(true, borderless);
        }
        catch (Exception error)
        {
            AvailabilityNote = Describe(error);
            return new WgcAvailability(false, false);
        }
    }

    /// <summary>
    /// The native capture of <paramref name="screen"/> (32-bit, its physical size), or null with the reason. The frame
    /// must have exactly the screen's size: the masks and the pointing rely on that geometry.
    /// </summary>
    public static Bitmap? TryCapture(ScreenInfo screen, bool borderless, out string? failure)
    {
        failure = null;
        try
        {
            var d3d = Device() ?? throw new InvalidOperationException("no Direct3D 11 device");
            var item = ItemForMonitor(screen.MonitorHandle);
            using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
            using var session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            if (borderless && !SetBorderRequired(session, false))
            {
                failure = "the border could not be turned off";
                return null;
            }
            session.StartCapture();
            var frame = WaitForFrame(pool);
            if (frame is null)
            {
                failure = $"no frame in {FrameTimeout.TotalMilliseconds:0} ms";
                return null;
            }
            using (frame)
            {
                using var software = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
                if (software.PixelWidth != screen.Bounds.Width || software.PixelHeight != screen.Bounds.Height)
                {
                    failure = $"frame {software.PixelWidth}×{software.PixelHeight} for a {screen.Bounds.Width}×{screen.Bounds.Height} screen";
                    return null;
                }
                return ToBitmap(software);
            }
        }
        catch (Exception error)
        {
            failure = Describe(error);
            // A lost device (driver reset, GPU removed) is rebuilt on the next capture.
            lock (Gate)
            {
                (device as IDisposable)?.Dispose();
                device = null;
            }
            return null;
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> while a capture session is active on <paramref name="screen"/>, with or without the
    /// border: the probe takes a GDI capture meanwhile to see whether the yellow frame is drawn.
    /// </summary>
    internal static T? WhileCapturing<T>(ScreenInfo screen, bool borderRequired, Func<T> work, out string? failure)
    {
        failure = null;
        try
        {
            var d3d = Device() ?? throw new InvalidOperationException("no Direct3D 11 device");
            var item = ItemForMonitor(screen.MonitorHandle);
            using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            using var session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            if (!SetBorderRequired(session, borderRequired) && !borderRequired)
            {
                failure = "the border could not be turned off";
                return default;
            }
            session.StartCapture();
            using var first = WaitForFrame(pool);
            // DWM draws the border with the session; give it a few frames.
            Thread.Sleep(250);
            return work();
        }
        catch (Exception error)
        {
            failure = Describe(error);
            return default;
        }
    }

    private static Direct3D11CaptureFrame? WaitForFrame(Direct3D11CaptureFramePool pool)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < FrameTimeout)
        {
            var frame = pool.TryGetNextFrame();
            if (frame is not null) return frame;
            Thread.Sleep(4);
        }
        return null;
    }

    // MARK: - Direct3D device

    private static IDirect3DDevice? Device()
    {
        lock (Gate) return device ??= CreateDevice();
    }

    private static IDirect3DDevice? CreateDevice()
    {
        // Hardware first, then WARP (the software rasterizer: a PC without a usable GPU, or the CI runner).
        foreach (var (driverType, kind) in new[] { (D3D_DRIVER_TYPE_HARDWARE, "matériel"), (D3D_DRIVER_TYPE_WARP, "WARP") })
        {
            if (D3D11CreateDevice(0, driverType, 0, D3D11_CREATE_DEVICE_BGRA_SUPPORT, 0, 0, D3D11_SDK_VERSION, out var d3dDevice, out _, out var context) < 0) continue;
            try
            {
                if (Marshal.QueryInterface(d3dDevice, in DxgiDeviceId, out var dxgiDevice) < 0) continue;
                try
                {
                    if (CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var inspectable) < 0) continue;
                    try
                    {
                        var created = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                        DeviceKind = kind;
                        return created;
                    }
                    finally { Marshal.Release(inspectable); }
                }
                finally { Marshal.Release(dxgiDevice); }
            }
            finally
            {
                Marshal.Release(d3dDevice);
                if (context != 0) Marshal.Release(context);
            }
        }
        return null;
    }

    // MARK: - COM interfaces outside the 19041 projection

    private static GraphicsCaptureItem ItemForMonitor(nint monitor)
    {
        var interop = ActivationFactory("Windows.Graphics.Capture.GraphicsCaptureItem", GraphicsCaptureItemInteropId);
        try
        {
            // IGraphicsCaptureItemInterop: IUnknown (3), CreateForWindow (3), CreateForMonitor (4).
            var createForMonitor = (delegate* unmanaged<nint, nint, Guid*, nint*, int>)(*(void***)interop)[4];
            var itemId = GraphicsCaptureItemId;
            nint itemPointer;
            Marshal.ThrowExceptionForHR(createForMonitor(interop, monitor, &itemId, &itemPointer));
            try { return GraphicsCaptureItem.FromAbi(itemPointer); }
            finally { Marshal.Release(itemPointer); }
        }
        finally { Marshal.Release(interop); }
    }

    /// <summary>IGraphicsCaptureSession3.IsBorderRequired (IInspectable (6), get (6), put (7)). False when Windows refused.</summary>
    private static bool SetBorderRequired(GraphicsCaptureSession session, bool required)
    {
        var inspectable = MarshalInspectable<object>.FromManaged(session);
        try
        {
            if (Marshal.QueryInterface(inspectable, in GraphicsCaptureSession3Id, out var session3) < 0) return false;
            try
            {
                var put = (delegate* unmanaged<nint, byte, int>)(*(void***)session3)[7];
                if (put(session3, required ? (byte)1 : (byte)0) < 0) return false;
                var get = (delegate* unmanaged<nint, byte*, int>)(*(void***)session3)[6];
                byte value;
                return get(session3, &value) >= 0 && (value != 0) == required;
            }
            finally { Marshal.Release(session3); }
        }
        finally { Marshal.Release(inspectable); }
    }

    /// <summary>Whether a session on the primary monitor accepts IsBorderRequired = false (nothing is captured).</summary>
    private static bool CanTurnTheBorderOff()
    {
        var monitor = MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
        if (monitor == 0) return false;
        var item = ItemForMonitor(monitor);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(Device()!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        return SetBorderRequired(session, false);
    }

    /// <summary>GraphicsCaptureAccess.RequestAccessAsync(Borderless) (IGraphicsCaptureAccessStatics, slot 6). Best effort:
    /// the answer is logged, and whether the border really goes is checked on a session.</summary>
    private static string RequestBorderlessAccess()
    {
        nint statics;
        try { statics = ActivationFactory("Windows.Graphics.Capture.GraphicsCaptureAccess", GraphicsCaptureAccessStaticsId); }
        catch (Exception error) { return $"no GraphicsCaptureAccess ({Describe(error)})"; }
        try
        {
            var requestAccessAsync = (delegate* unmanaged<nint, int, nint*, int>)(*(void***)statics)[6];
            nint operationPointer;
            var result = requestAccessAsync(statics, GraphicsCaptureAccessKindBorderless, &operationPointer);
            if (result < 0) return $"request refused (0x{result:X8})";
            try
            {
                var operation = MarshalInterface<IAsyncOperation<AppCapabilityAccessStatus>>.FromAbi(operationPointer);
                var task = operation.AsTask();
                return task.Wait(AccessRequestTimeout) ? task.Result.ToString() : "no answer";
            }
            finally { Marshal.Release(operationPointer); }
        }
        catch (Exception error) { return Describe(error); }
        finally { Marshal.Release(statics); }
    }

    private static nint ActivationFactory(string className, Guid interfaceId)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out var classId));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(classId, in interfaceId, out var factory));
            return factory;
        }
        finally { WindowsDeleteString(classId); }
    }

    // MARK: - Pixels

    /// <summary>The frame's BGRA rows copied into a GDI+ bitmap (alpha ignored: the desktop is opaque).</summary>
    private static Bitmap ToBitmap(SoftwareBitmap software)
    {
        using var buffer = software.LockBuffer(BitmapBufferAccessMode.Read);
        var plane = buffer.GetPlaneDescription(0);
        using var reference = buffer.CreateReference();
        var referencePointer = MarshalInspectable<object>.FromManaged(reference);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(referencePointer, in MemoryBufferByteAccessId, out var byteAccess));
            try
            {
                // IMemoryBufferByteAccess: IUnknown (3), GetBuffer (3).
                var getBuffer = (delegate* unmanaged<nint, byte**, uint*, int>)(*(void***)byteAccess)[3];
                byte* source;
                uint capacity;
                Marshal.ThrowExceptionForHR(getBuffer(byteAccess, &source, &capacity));
                var width = plane.Width;
                var height = plane.Height;
                if ((long)plane.StartIndex + (long)plane.Stride * (height - 1) + width * 4L > capacity)
                    throw new InvalidOperationException("frame buffer smaller than its description");
                var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
                var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    for (var row = 0; row < height; row++)
                    {
                        var from = source + plane.StartIndex + (long)row * plane.Stride;
                        var to = (byte*)bits.Scan0 + (long)row * bits.Stride;
                        Buffer.MemoryCopy(from, to, bits.Stride, width * 4L);
                    }
                }
                finally { bitmap.UnlockBits(bits); }
                return bitmap;
            }
            finally { Marshal.Release(byteAccess); }
        }
        finally { Marshal.Release(referencePointer); }
    }

    private static string Describe(Exception error) =>
        error.HResult != 0 ? $"{error.GetType().Name} 0x{error.HResult:X8}" : error.GetType().Name;

    // MARK: - Native

    private const int D3D_DRIVER_TYPE_HARDWARE = 1;
    private const int D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const int GraphicsCaptureAccessKindBorderless = 0;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount,
                                                uint sdkVersion, out nint device, out int featureLevel, out nint immediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out nint hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(nint hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(nint activatableClassId, in Guid interfaceId, out nint factory);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(System.Drawing.Point point, uint flags);
}
