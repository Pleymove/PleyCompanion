using OpenClicky.Core.Configuration;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Tests.ScreenUnderstanding;

public class ScreenCaptureEngineTests
{
    private static readonly WgcAvailability Full = new(true, true);
    private static readonly WgcAvailability WithBorder = new(true, false);
    private static readonly WgcAvailability None = new(false, false);

    [Theory]
    [InlineData(null)]
    [InlineData("auto")]
    [InlineData(" AUTO ")]
    [InlineData("nimporte quoi")]
    public void AutoTakesWgcOnlyWithoutTheBorder(string? setting)
    {
        Assert.Equal(ScreenCaptureEngine.Wgc, ScreenCaptureEngineChoice.Choose(setting, Full));
        Assert.Equal(ScreenCaptureEngine.Gdi, ScreenCaptureEngineChoice.Choose(setting, WithBorder));
        Assert.Equal(ScreenCaptureEngine.Gdi, ScreenCaptureEngineChoice.Choose(setting, None));
    }

    [Fact]
    public void WgcIsForcedEvenWithTheBorderButNeverWhereItCannotRun()
    {
        Assert.Equal(ScreenCaptureEngine.Wgc, ScreenCaptureEngineChoice.Choose("wgc", WithBorder));
        Assert.Equal(ScreenCaptureEngine.Gdi, ScreenCaptureEngineChoice.Choose("wgc", None));
    }

    [Fact]
    public void GdiIsAlwaysGdi()
    {
        Assert.Equal(ScreenCaptureEngine.Gdi, ScreenCaptureEngineChoice.Choose("gdi", Full));
        Assert.False(ScreenCaptureEngineChoice.MayUseWgc("GDI"));
        Assert.True(ScreenCaptureEngineChoice.MayUseWgc(null));
    }

    [Fact]
    public void TheSettingIsReadFromThePreferences()
    {
        var preferences = Preferences.InMemory();
        Assert.Null(ScreenCaptureEngineChoice.Setting(preferences));
        preferences.Set(ScreenCaptureEngineChoice.PreferenceKey, "gdi");
        Assert.Equal("gdi", ScreenCaptureEngineChoice.Setting(preferences));
    }
}
