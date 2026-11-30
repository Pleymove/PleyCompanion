using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class PocketVoiceTests
{
    [Fact]
    public void PocketChoicePersistsAndResolvesOnlyWhenInstalled()
    {
        var settings = new OpenClickyShellSettings { SpeechVoice = SpeechVoiceChoice.Pocket.StoredValue() };
        Assert.Equal("pocket-estelle", settings.SpeechVoice);
        Assert.Equal(SpeechVoiceChoice.Pocket, SpeechVoiceChoices.FromStored(settings.SpeechVoice));
        Assert.Equal(SpeechVoiceChoice.Pocket, SpeechVoiceChoices.Resolve(settings, false, true, "fr", localModelInstalled: _ => true));
        Assert.Equal(SpeechVoiceChoice.Kokoro, SpeechVoiceChoices.Resolve(settings, false, true, "fr", localModelInstalled: _ => false));
        Assert.Equal(SpeechVoiceChoice.Mac, SpeechVoiceChoices.Resolve(settings, false, false, "fr", localModelInstalled: _ => false));
        Assert.False(SpeechVoiceChoices.CanSpeak(SpeechVoiceChoice.Pocket, settings, false, true, "en", _ => true));
    }

    [Fact]
    public void EmbeddedConfigUsesOnlyLocalFilesWithoutCloning()
    {
        using var stream = typeof(PocketModelFiles).Assembly.GetManifestResourceStream("OpenClicky.Core.Speech.PocketFrench.yaml");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        var config = reader.ReadToEnd();
        Assert.Contains("weights_path: model.safetensors", config);
        Assert.Contains("tokenizer_path: tokenizer.json", config);
        Assert.DoesNotContain("hf://", config);
        Assert.DoesNotContain("weights_path_without_voice_cloning", config);
        Assert.All(PocketModelFiles.Files, file => Assert.Matches("^[0-9a-f]{64}$", file.Hash));
    }
}
