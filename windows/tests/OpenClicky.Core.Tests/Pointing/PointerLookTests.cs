// The pointer's look: stored colour names and hexes, and the shapes.

using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class PointerLookTests
{
    [Theory]
    [InlineData(null, "#F0452B")]
    [InlineData("red", "#F0452B")]
    [InlineData("Blue", "#2F6BFF")]
    [InlineData("violet", "#C5ACFF")]
    [InlineData("#12ab9f", "#12AB9F")]
    [InlineData("chartreuse", "#F0452B")]
    [InlineData("#12ab9", "#F0452B")]
    public void AStoredColourIsItsHexElseTheRedItAlwaysWas(string? stored, string hex) => Assert.Equal(hex, PointerLook.HexFor(stored));

    [Fact]
    public void ShapesAreStoredByName()
    {
        Assert.Equal(PointerStyle.Ring, PointerLook.StyleFrom("ring"));
        Assert.Equal(PointerStyle.Triangle, PointerLook.StyleFrom(null));
        Assert.Equal(PointerStyle.Triangle, PointerLook.StyleFrom("star"));
        Assert.Equal("arrow", PointerStyle.Arrow.RawValue());
        Assert.Equal(PointerStyle.Eclat, PointerLook.StyleFrom("eclat"));
        Assert.Equal("eclat", PointerStyle.Eclat.RawValue());
        Assert.Equal(5, PointerLook.Styles.Count);
        Assert.Equal(PointerStyle.Eclat, PointerLook.Styles[0]);
    }

    [Fact]
    public void NoColourOrShapeWasDroppedAndTheTitlesAreFrench()
    {
        foreach (var name in new[] { "red", "blue", "green", "purple", "orange", "pink", "teal", "yellow", "black", "white", "violet" })
            Assert.Contains(PointerLook.Colors, color => color.Name == name);
        Assert.Equal(11, PointerLook.Colors.Count);
        Assert.Equal(PointerLook.Colors.Count, PointerLook.Colors.Select(color => color.Title).Distinct().Count());
        Assert.Equal("Rouge", PointerLook.Colors.Single(color => color.Name == "red").Title);
        Assert.Equal("Éclat", PointerStyle.Eclat.Title());
        Assert.Equal("Flèche", PointerStyle.Arrow.Title());
        Assert.Equal("Anneau", PointerStyle.Ring.Title());
    }
}
