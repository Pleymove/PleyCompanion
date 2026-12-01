// 0.13.0-beta.2: the Éclat for new profiles and for existing ones that still show the original red triangle; any other
// chosen look is kept. Decided once.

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
    public void AnExistingProfileThatNeverChoseGetsTheEclat()
    {
        var preferences = Preferences.InMemory();
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("violet", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("eclat", preferences.GetString(PointerLook.StylePreferenceKey));
        Assert.True(preferences.GetBool(PointerLookDefaults.DecidedPreferenceKey));
    }

    [Fact]
    public void ABeta1ProfileWrittenAsTheRedTriangleGetsTheEclat()
    {
        // What beta.1 wrote for a profile without a choice.
        var preferences = Preferences.InMemory();
        preferences.Set(PointerLook.ColorPreferenceKey, "red");
        preferences.Set(PointerLook.StylePreferenceKey, "triangle");
        preferences.Set(PointerLookDefaults.Beta1MigratedPreferenceKey, true);
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("violet", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("eclat", preferences.GetString(PointerLook.StylePreferenceKey));

        // The red written as its colour code counts too.
        var hex = Preferences.InMemory();
        hex.Set(PointerLook.ColorPreferenceKey, "#f0452b");
        Assert.True(PointerLookDefaults.MigrateExistingProfile(hex));
        Assert.Equal("eclat", hex.GetString(PointerLook.StylePreferenceKey));
    }

    [Fact]
    public void AnyOtherChosenLookIsKept()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(PointerLook.ColorPreferenceKey, "blue");
        preferences.Set(PointerLook.StylePreferenceKey, "ring");
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("blue", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("ring", preferences.GetString(PointerLook.StylePreferenceKey));

        // A colour alone is a choice: kept, with the shape it showed (the triangle) written down.
        var colourOnly = Preferences.InMemory();
        colourOnly.Set(PointerLook.ColorPreferenceKey, "#12AB9F");
        PointerLookDefaults.MigrateExistingProfile(colourOnly);
        Assert.Equal("#12AB9F", colourOnly.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("triangle", colourOnly.GetString(PointerLook.StylePreferenceKey));

        // A shape alone too: kept, in the red it showed.
        var shapeOnly = Preferences.InMemory();
        shapeOnly.Set(PointerLook.StylePreferenceKey, "dot");
        PointerLookDefaults.MigrateExistingProfile(shapeOnly);
        Assert.Equal("red", shapeOnly.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("dot", shapeOnly.GetString(PointerLook.StylePreferenceKey));
    }

    [Fact]
    public void TheDecisionRunsOnceThenLeavesLaterChoicesAlone()
    {
        var preferences = Preferences.InMemory();
        Assert.True(PointerLookDefaults.MigrateExistingProfile(preferences));
        // Picking the red triangle afterwards is a choice: never undone.
        preferences.Set(PointerLook.ColorPreferenceKey, "red");
        preferences.Set(PointerLook.StylePreferenceKey, "triangle");
        Assert.False(PointerLookDefaults.MigrateExistingProfile(preferences));
        Assert.Equal("red", preferences.GetString(PointerLook.ColorPreferenceKey));
        Assert.Equal("triangle", preferences.GetString(PointerLook.StylePreferenceKey));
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
