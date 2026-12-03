using OpenClicky.Core.Appearance;
using Xunit;

namespace OpenClicky.Core.Tests.Appearance;

public class ColorContrastTests
{
    [Fact]
    public void BlackOnWhiteIsTwentyOne() => Assert.Equal(21, ColorContrast.Ratio("#000000", "#FFFFFF"), 3);

    [Fact]
    public void SameColourIsOne() => Assert.Equal(1, ColorContrast.Ratio("#C5ACFF", "#C5ACFF"), 6);

    [Fact]
    public void RatioIsSymmetric() =>
        Assert.Equal(ColorContrast.Ratio("#17161E", "#F5F2FC"), ColorContrast.Ratio("#F5F2FC", "#17161E"), 9);

    [Theory]
    [InlineData("#777777", "#FFFFFF", 4.48)] // the classic just-below-AA grey
    [InlineData("#767676", "#FFFFFF", 4.54)] // and the darkest grey that passes
    public void KnownRatios(string foreground, string background, double expected) =>
        Assert.Equal(expected, ColorContrast.Ratio(foreground, background), 2);

    [Theory]
    [InlineData("#FFF", "#FFFFFFFF")]
    [InlineData("#17161E", "#FF17161E")]
    [InlineData("#99000000", "#99000000")]
    [InlineData("c5acff", "#FFC5ACFF")]
    public void ParsesXamlForms(string hex, string expected) => Assert.Equal(expected, Rgba.Parse(hex).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rouge")]
    public void RefusesWhatIsNotAColour(string hex) => Assert.Throws<FormatException>(() => Rgba.Parse(hex));

    [Fact]
    public void TranslucentForegroundIsBlendedOverTheBackground()
    {
        var half = Rgba.Parse("#80FFFFFF").Over(Rgba.Parse("#000000"));
        Assert.Equal("#FF808080", half.ToString());
    }
}

public class PleyDesignTokensTests
{
    public static TheoryData<string, string, double> Pairs()
    {
        var data = new TheoryData<string, string, double>();
        foreach (var pair in PleyDesignTokens.Pairs) data.Add(pair.Foreground, pair.Background, pair.Minimum);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void EveryTextPairIsReadable(string foreground, string background, double minimum)
    {
        var ratio = ColorContrast.Ratio(PleyDesignTokens.Value(foreground), PleyDesignTokens.Value(background));
        Assert.True(ratio >= minimum, $"{foreground} on {background}: {ratio:0.00} < {minimum}");
    }

    [Fact]
    public void ComponentsOnlyAddKeys() =>
        Assert.Empty(PleyDesignTokens.Components.Keys.Intersect(PleyDesignTokens.Base.Keys));

    [Fact]
    public void BaseTokensKeepTheir0126Values()
    {
        // The 0.12.6 identity (AGENTS.md): these values are never changed, only new keys are added.
        Assert.Equal("#17161E", PleyDesignTokens.Base["Pley.Surface"]);
        Assert.Equal("#C5ACFF", PleyDesignTokens.Base["Pley.Accent"]);
        Assert.Equal("#F5F2FC", PleyDesignTokens.Base["Pley.Text"]);
        Assert.Equal("#39304F", PleyDesignTokens.Base["Pley.Selection"]);
    }

    [Fact]
    public void EveryTokenIsAColourAndEveryPairNamesKnownTokens()
    {
        foreach (var value in PleyDesignTokens.Base.Values.Concat(PleyDesignTokens.Components.Values)) Rgba.Parse(value);
        foreach (var pair in PleyDesignTokens.Pairs)
        {
            PleyDesignTokens.Value(pair.Foreground);
            PleyDesignTokens.Value(pair.Background);
        }
    }

    [Fact]
    public void UnknownTokenIsReported() => Assert.Throws<KeyNotFoundException>(() => PleyDesignTokens.Value("Pley.Nope"));
}
