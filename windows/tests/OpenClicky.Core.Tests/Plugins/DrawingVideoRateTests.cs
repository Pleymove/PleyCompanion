using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Settings;
using Xunit;

namespace OpenClicky.Core.Tests.Plugins;

public sealed class DrawingVideoRateTests
{
    [Fact]
    public void ThirtyByDefaultAndSixtyWhenChosen()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var preferences = new Preferences(Path.Combine(folder.FullName, "preferences.json"));
            Assert.Equal(30, DrawingVideoRate.Read(preferences));
            preferences.Set(DrawingVideoRate.PreferenceKey, 60);
            Assert.Equal(60, DrawingVideoRate.Read(preferences));
            preferences.Set(DrawingVideoRate.PreferenceKey, 144);
            Assert.Equal(30, DrawingVideoRate.Read(preferences));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void EveryChoiceIsAKnownRate() =>
        Assert.All(DrawingVideoRate.Choices, choice => Assert.Equal(choice.Value, DrawingVideoRate.From(choice.Value)));

    [Fact]
    public void TheSettingIsInTheDrawingsSection() =>
        Assert.Contains(SettingsLayout.Groups.SelectMany(group => group.ItemIds), id => id == DrawingVideoRate.PreferenceKey);
}
