// The cursor's own words (0.13.0): French, one stable key each.

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Tests.Companion;

public class OverlayTextsTests
{
    [Fact]
    public void TheWelcomeIsPleyUnlessTheAssistantWasRenamed()
    {
        Assert.Equal("Bonjour, je suis Pley.", OverlayTexts.Welcome(null));
        Assert.Equal("Bonjour, je suis Pley.", OverlayTexts.Welcome("OpenClicky"));
        Assert.Equal("Bonjour, je suis Pley.", OverlayTexts.Welcome("   "));
        Assert.Equal("Bonjour, je suis Dyna.", OverlayTexts.Welcome("Dyna"));
    }

    [Fact]
    public void ThePhrasesAreFrenchAndWrapAround()
    {
        Assert.Equal("C’est ici", OverlayTexts.PointPhrase(0));
        Assert.Equal("Trouvé", OverlayTexts.PointPhrase(4));
        Assert.Equal("C’est ici", OverlayTexts.PointPhrase(5));
        Assert.Equal("Trouvé", OverlayTexts.PointPhrase(-1));
        Assert.Equal("Je pense que c’est ici", OverlayTexts.Searching);
        Assert.Equal("Je ne le trouve pas", OverlayTexts.NotFound);
        Assert.Equal("Pointeur PleyCompanion", OverlayTexts.WindowTitle);
        Assert.DoesNotContain(OverlayTexts.Keys.Select(OverlayTexts.Text), text => text.Contains("OpenClicky", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EveryKeyIsUniqueStableAndTranslated()
    {
        Assert.Equal(OverlayTexts.Keys.Count, OverlayTexts.Keys.Distinct().Count());
        Assert.All(OverlayTexts.Keys, key => Assert.StartsWith("overlay.", key));
        Assert.All(OverlayTexts.Keys, key => Assert.NotEqual(key, OverlayTexts.Text(key)));
        Assert.All(OverlayTexts.PointPhraseKeys, key => Assert.Contains(key, OverlayTexts.Keys));
        Assert.Equal("overlay.unknown", OverlayTexts.Text("overlay.unknown"));
    }
}
