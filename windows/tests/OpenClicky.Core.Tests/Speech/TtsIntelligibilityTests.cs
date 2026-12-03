using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class TtsIntelligibilityTests
{
    [Fact]
    public void PunctuationCaseAndApostrophesDoNotCount()
    {
        Assert.Equal(0, TtsIntelligibility.WordErrorRate("D’accord, je regarde ça tout de suite.", "d'accord je regarde ça tout de suite"));
        Assert.Equal(["préfères", "tu"], TtsIntelligibility.Words("Préfères-tu ?"));
    }

    [Fact]
    public void SubstitutionsDeletionsAndInsertionsAreCountedAgainstTheReference()
    {
        // 7 words; "voise" for "voix" is one substitution.
        Assert.Equal(1 / 7.0, TtsIntelligibility.WordErrorRate("Ensuite, choisis l’onglet Voix, puis active l’option.", "Ensuite choisis l'onglet voise puis active l'option"), 6);
        Assert.Equal(1 / 3.0, TtsIntelligibility.WordErrorRate("un deux trois", "un trois"), 6);
        Assert.Equal(1 / 3.0, TtsIntelligibility.WordErrorRate("un deux trois", "un deux trois quatre"), 6);
        Assert.Equal(1, TtsIntelligibility.WordErrorRate("un deux", ""));
        Assert.Equal(0, TtsIntelligibility.WordErrorRate("", ""));
    }

    [Fact]
    public void TheMeasuredSentencesAreTheStudysFive()
    {
        Assert.Equal(["courte", "moyenne", "chiffres", "question", "longue"], TtsIntelligibility.FrenchSentences.Select(sentence => sentence.Name));
        Assert.Equal(38, TtsIntelligibility.FrenchSentences[0].Text.Length);
        Assert.Equal(["chiffres"], TtsIntelligibility.FrenchSentences.Where(sentence => !sentence.CountsForWer).Select(sentence => sentence.Name));
    }
}
