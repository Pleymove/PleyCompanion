using OpenClicky.Core.Providers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.Settings;
using Xunit;

namespace OpenClicky.Core.Tests.TaskWidget;

public sealed class TasksSettingsItemsTests
{
    private static SettingsCatalog Catalog() => new(new DictationSettings(Preferences.InMemory()), () => new OpenClickyShellSettings(),
        () => new AccountCapabilities(AccountKind.SignedOut));

    [Fact]
    public void EveryRowHasAUniqueIdAndBelongsToOneOfTheTwoGroups()
    {
        var ids = TasksSettingsItems.Items().Select(item => item.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ids.Order(), TasksSettingsItems.IslandIds.Concat(TasksSettingsItems.WidgetIds).Order());
    }

    [Fact]
    public void TheRowsAndTheModuleSwitchAreOnTheIslandPage()
    {
        var items = Catalog().AllItems;
        foreach (var id in TasksSettingsItems.IslandIds.Concat(TasksSettingsItems.WidgetIds).Append("plugins.tasks"))
        {
            var item = Assert.Single(items, candidate => candidate.Id == id);
            Assert.Equal(DictationSettingsPage.Island, item.Page);
        }
    }

    [Fact]
    public void TheSearchFindsTheWidget()
    {
        var item = Assert.Single(TasksSettingsItems.Items(), candidate => candidate.Id == TasksSettingsItems.WidgetEnabledId);
        Assert.Contains("widget", item.Keywords);
        Assert.Contains("tâches", item.Keywords);
    }

    [Theory]
    [InlineData(0.92, 0.9)]
    [InlineData(0.35, 0.45)]
    [InlineData(1.0, 1.0)]
    [InlineData(0.7, 0.75)]
    public void TheOpacityPickerShowsTheClosestChoice(double stored, double shown) =>
        Assert.Equal(shown, TasksSettingsItems.NearestOpacity(stored));
}
