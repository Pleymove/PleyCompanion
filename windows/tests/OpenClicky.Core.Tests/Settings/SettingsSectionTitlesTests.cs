// The French titles drawn for the settings' sections and groups (SettingsSectionTitles): every English key that
// SettingsLayout or the catalog uses has one, and keys never change.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using Xunit;

namespace OpenClicky.Core.Tests.Settings;

public class SettingsSectionTitlesTests
{
    /// <summary>Titles already written in French (or the same in both languages): shown as they are.</summary>
    private static readonly HashSet<string> AlreadyFrench = new(StringComparer.Ordinal)
    {
        "", "Dessins", "Écran", "Mises à jour", "Fournisseurs avancés", "Recherche de fichiers", "Microphone", "Permissions",
        "Coffre Obsidian", "Entre vos PC", "Vos fournisseurs", "Abonnement ChatGPT", "Assistant gratuit sur ce PC",
    };

    private static bool IsShownInFrench(string title) =>
        AlreadyFrench.Contains(title) || SettingsSectionTitles.Keys.Contains(title) || title.Any(c => "éèêàâçôîûœ’".Contains(c));

    [Fact]
    public void EveryLayoutGroupHasAFrenchTitle()
    {
        var missing = SettingsLayout.Groups.Select(group => group.Title).OfType<string>().Distinct().Where(title => !IsShownInFrench(title)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryCatalogSectionHasAFrenchTitle()
    {
        var catalog = new SettingsCatalog(new DictationSettings(Preferences.InMemory()), () => new OpenClickyShellSettings(),
            () => new AccountCapabilities(AccountKind.SignedOut));
        var missing = catalog.AllItems.Select(item => item.Section).OfType<string>().Distinct().Where(title => !IsShownInFrench(title)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void ThePagesOpenedFromARowHaveFrenchTitles()
    {
        foreach (var section in DictationSections.AllCases)
            Assert.NotEqual(section.SidebarTitle(), SettingsSectionTitles.Display(section.SidebarTitle()));
    }

    [Theory]
    [InlineData("Hands-free", "Mains libres")]
    [InlineData("Your keys", "Vos clés")]
    [InlineData("When it appears", "Quand elle apparaît")]
    [InlineData("More", "Plus de réglages")]
    [InlineData("Dessins", "Dessins")]
    [InlineData("Titre inconnu", "Titre inconnu")]
    [InlineData("", "")]
    public void DisplayTranslatesKnownKeysAndKeepsTheRest(string key, string shown) =>
        Assert.Equal(shown, SettingsSectionTitles.Display(key));

    [Fact]
    public void NullIsShownAsNothing() => Assert.Equal("", SettingsSectionTitles.Display(null));

    [Fact]
    public void SearchFindsASectionByItsEnglishKeyOrItsFrenchTitle()
    {
        var row = new SettingsItem { Id = "clicky.alwaysListening", Page = DictationSettingsPage.Clicky, Section = "Hands-free", Title = "Écoute permanente" };
        Assert.True(row.Matches("mains libres"));
        Assert.True(row.Matches("hands-free"));
        Assert.False(row.Matches("vos clés"));
    }

    [Fact]
    public void TheKeysThemselvesStayEnglish()
    {
        // The layout still groups rows by the English names: translating is only for drawing.
        Assert.Contains(SettingsLayout.Groups, group => group.Title == "Hands-free");
        Assert.Contains(SettingsLayout.Groups, group => group.Title == "What it keeps");
    }
}
