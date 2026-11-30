using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Tests.Configuration;

/// <summary>
/// 0.12.9: the settings folder also holds preferences.json and the dictation database, written all the time. Only
/// shell.json may make the app reload its settings and redraw the settings pages.
/// </summary>
public class SettingsFileWatchTests
{
    [Theory]
    [InlineData("shell.json", true)]
    [InlineData("SHELL.JSON", true)]
    [InlineData("preferences.json", false)]
    [InlineData("preferences.json.tmp", false)]
    [InlineData("dictation.sqlite-wal", false)]
    [InlineData("Logs", false)]
    [InlineData(null, false)]
    public void OnlyShellJsonCounts(string? changedName, bool counts) =>
        Assert.Equal(counts, OpenClickyConfiguration.IsSettingsFileEvent("shell.json", changedName));

    [Fact]
    public void TwoReadingsOfTheSameFileHaveTheSameContent()
    {
        var first = new OpenClickyShellSettings { Model = "claude-sonnet", SpeechVoice = "pocket-estelle" };
        var second = new OpenClickyShellSettings { Model = "claude-sonnet", SpeechVoice = "pocket-estelle" };
        Assert.True(OpenClickyConfiguration.HaveSameContent(first, second));
        second.SpeechVoice = "kokoro";
        Assert.False(OpenClickyConfiguration.HaveSameContent(first, second));
    }
}
