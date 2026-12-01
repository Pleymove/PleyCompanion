// The screen capture engine (0.13.2, lot L4): Windows.Graphics.Capture when it can work without the yellow border,
// GDI otherwise. « screen.captureEngine » in preferences.json (not shown in the settings, for diagnosis): auto | wgc | gdi.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.ScreenUnderstanding;

public enum ScreenCaptureEngine
{
    Gdi,
    Wgc,
}

/// <summary>What Windows.Graphics.Capture can do on this PC, learnt once.</summary>
/// <param name="Supported">GraphicsCaptureSession.IsSupported and a Direct3D device.</param>
/// <param name="Borderless">The yellow border can be turned off (IsBorderRequired = false accepted).</param>
public readonly record struct WgcAvailability(bool Supported, bool Borderless);

public static class ScreenCaptureEngineChoice
{
    public const string PreferenceKey = "screen.captureEngine";

    /// <summary>
    /// The engine for the next capture. « auto » takes Windows.Graphics.Capture only when it runs without a border: a
    /// yellow frame around the screen at every question is not acceptable. « wgc » forces it (border or not), « gdi »
    /// never uses it. Anything else reads as « auto ».
    /// </summary>
    public static ScreenCaptureEngine Choose(string? setting, WgcAvailability availability) =>
        Normalized(setting) switch
        {
            "gdi" => ScreenCaptureEngine.Gdi,
            "wgc" => availability.Supported ? ScreenCaptureEngine.Wgc : ScreenCaptureEngine.Gdi,
            _ => availability is { Supported: true, Borderless: true } ? ScreenCaptureEngine.Wgc : ScreenCaptureEngine.Gdi,
        };

    public static string? Setting(Preferences preferences) => preferences.GetString(PreferenceKey);

    /// <summary>Whether the setting asks for anything other than GDI (so WGC's availability is worth learning).</summary>
    public static bool MayUseWgc(string? setting) => Normalized(setting) != "gdi";

    private static string Normalized(string? setting) => (setting ?? "auto").Trim().ToLowerInvariant();
}
