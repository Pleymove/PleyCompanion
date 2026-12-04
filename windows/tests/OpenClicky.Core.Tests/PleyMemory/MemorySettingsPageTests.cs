// Pley Memory has its own page in the settings' sidebar (0.14), so it is found without searching: the switch, the
// memories, the Obsidian vault and the synchronisation between PCs.

using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class MemorySettingsPageTests
{
    [Fact]
    public void TheMemoryHasItsOwnSidebarPageRightAfterTheAssistant()
    {
        var pages = DictationSettingsPages.SidebarPages.ToList();
        Assert.Equal(pages.IndexOf(DictationSettingsPage.Clicky) + 1, pages.IndexOf(DictationSettingsPage.Memory));
        Assert.Equal("Espace personnel", DictationSettingsPage.Memory.Title());
        Assert.Equal("memory", DictationSettingsPage.Memory.RawValue());
        Assert.Equal(DictationSettingsPage.Memory, DictationSettingsPages.FromRawValue("memory"));
        Assert.NotEqual("", DictationSettingsPage.Memory.Glyph());
        Assert.NotEqual(DictationSettingsPage.Calendars.Subtitle(), DictationSettingsPage.Memory.Subtitle());
    }

    [Fact]
    public void EveryMemoryRowIsOnTheMemoryPage()
    {
        foreach (var id in new[] { "personal.space", "clicky.memory", "memory.memories", "memory.obsidian", "memory.sync" })
            Assert.Equal(DictationDestination.Of(DictationSettingsPage.Memory), SettingsLayout.DestinationOf(id));
        Assert.DoesNotContain(SettingsLayout.Groups, group => group.Page == DictationSettingsPage.Clicky && group.ItemIds.Contains("clicky.memory"));
    }

    [Fact]
    public void TheCatalogPlacesTheMemoryRowsAndSearchFindsObsidian()
    {
        var catalog = new SettingsCatalog(new OpenClicky.Core.Dictation.DictationSettings(OpenClicky.Core.Configuration.Preferences.InMemory()), () => new OpenClicky.Core.Configuration.OpenClickyShellSettings(),
            () => new OpenClicky.Core.Providers.AccountCapabilities(OpenClicky.Core.Providers.AccountKind.SignedOut));
        Assert.Equal(["personal.space", "clicky.memory", "memory.memories", "memory.obsidian", "memory.sync"],
            catalog.PageItems(DictationSettingsPage.Memory).Select(item => item.Id));
        Assert.Contains(catalog.SearchMatches("obsidian"), item => item.Id == "memory.obsidian");
        Assert.Contains(catalog.SearchMatches("espace personnel"), item => item.Id == "personal.space");
    }
}
