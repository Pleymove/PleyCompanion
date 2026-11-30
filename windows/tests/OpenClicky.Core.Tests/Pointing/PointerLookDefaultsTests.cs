// 0.13.0: the Éclat for new profiles only; a profile from before keeps exactly the pointer it had.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class PointerLookDefaultsTests
{
    [Fact]
    public void ANewProfileGetsTheEclatInPleyViolet()
    {
        var preferences = Preferences.InMemory();
        PointerLookDefaults.ApplyToNewProfile(preferences);
        Assert.Equal("violet", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal(PointerStyle.Eclat, PointerLook.StyleFrom(preferences.GetString(PointerLook.StylePreferenceKey)));
        Assert.Equal("#C5ACFF", PointerLook.HexFor(preferences.GetString(PointerLook.ColorPreferenceKey)));
        Assert.False(PointerLookDefaults.MigrateExistingProfile(preferences));
    }

    [Fact]
    public void AnExistingProfileThatNeverChoseKeepsTheRedTriangle()
    {
        var preferences = Preferences.InMemory();
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("red", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("triangle", preferences.GetString(PointerLook.StylePreferenceKey));
        Assert.Equal("#F0452B", PointerLook.HexFor(preferences.GetString(PointerLook.ColorPreferenceKey)));
    }

    [Fact]
    public void AnExistingChoiceIsNeverChanged()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(PointerLook.ColorPreferenceKey, "blue");
        preferences.Set(PointerLook.StylePreferenceKey, "ring");
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("blue", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("ring", preferences.GetString(PointerLook.StylePreferenceKey));

        // Half a choice: the colour is kept, the shape it showed (the triangle) written down.
        var halfChosen = Preferences.InMemory();
        halfChosen.Set(PointerLook.ColorPreferenceKey, "#12AB9F");
        PointerLookDefaults.MigrateExistingProfile(halfChosen);
        Assert.Equal("#12AB9F", halfChosen.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("triangle", halfChosen.GetString(PointerLook.StylePreferenceKey));
    }

    [Fact]
    public void TheMigrationRunsOnceThenLeavesLaterChoicesAlone()
    {
        var preferences = Preferences.InMemory();
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        preferences.Set(PointerLook.StylePreferenceKey, "eclat");
        preferences.Remove(PointerLook.ColorPreferenceKey);
        Assert.False(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("eclat", preferences.GetString(PointerLook.StylePreferenceKey));
        Assert.Null(preferences.GetString(PointerLook.ColorPreferenceKey));
    }

    [Fact]
    public void ANewProfileKeepsAChoiceAlreadyWritten()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(PointerLook.StylePreferenceKey, "dot");
        PointerLookDefaults.ApplyToNewProfile(preferences);
        Assert.Equal("dot", preferences.GetString(PointerLook.StylePreferenceKey));
        Assert.Equal("violet", preferences.GetString(PointerLook.ColorPreferenceKey));
    }
}
