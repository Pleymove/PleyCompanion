using OpenClicky.Core.Companion;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Companion;

public class TourVoiceLinesTests
{
    private static readonly string[] EnglishWords =
    [
        "hold", "press", "windows key", "right control", "left control", "right alt", "caps lock", "your ", " the ", "you ",
        "clicky", "openclicky", "let go", "settings", "island", "here's",
    ];

    public static TheoryData<DictationHotkey> Keys => new()
    {
        DictationHotkey.RightControl, DictationHotkey.LeftControl, DictationHotkey.RightAlt, DictationHotkey.RightShift, DictationHotkey.CapsLock,
    };

    [Theory]
    [MemberData(nameof(Keys))]
    public void EveryTourLineHasAFrenchSentence(DictationHotkey key)
    {
        foreach (var line in TourVoiceLines.TourLines)
        {
            var sentence = TourVoiceLines.French(line, key);
            Assert.False(string.IsNullOrWhiteSpace(sentence), $"{line} has no French sentence");
            foreach (var word in EnglishWords)
            {
                Assert.DoesNotContain(word, sentence!, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void EveryTourLineOfTheEnumIsCovered()
    {
        var tourLines = Enum.GetValues<RecordedVoice.Line>()
            .Where(line => line.ToString().StartsWith("Tour", StringComparison.Ordinal) || line.ToString().StartsWith("SettingsTour", StringComparison.Ordinal));
        Assert.Equal(tourLines.OrderBy(line => line), TourVoiceLines.TourLines.OrderBy(line => line));
    }

    [Fact]
    public void TheSentencesNameThePersonsKeys()
    {
        Assert.Contains("Contrôle droit ou Alt droit", TourVoiceLines.French(RecordedVoice.Line.TourDictate, DictationHotkey.RightControl)!);
        Assert.Contains("Verrouillage majuscule", TourVoiceLines.French(RecordedVoice.Line.TourDictate, DictationHotkey.CapsLock)!);
        Assert.Contains("Contrôle gauche et la touche Windows", TourVoiceLines.French(RecordedVoice.Line.TourTalk, DictationHotkey.LeftControl)!);
        Assert.Contains("Contrôle et la touche Windows", TourVoiceLines.French(RecordedVoice.Line.SettingsTourShortcuts, DictationHotkey.RightAlt)!);
    }

    [Fact]
    public void TheNoticesKeepTheirOwnWay()
    {
        foreach (var notice in Enum.GetValues<RecordedVoice.Line>().Where(line => line.ToString().StartsWith("Notice", StringComparison.Ordinal)))
        {
            Assert.Null(TourVoiceLines.French(notice, DictationHotkey.RightControl));
        }
    }
}
