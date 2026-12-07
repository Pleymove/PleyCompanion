using OpenClicky.Core.Dictation;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Tests.Settings;

/// <summary>0.12.9: PleyCompanion has no account, and rows that do nothing on Windows are gone.</summary>
public class NoAccountLayoutTests
{
    private static IEnumerable<string> LaidOutIds => SettingsLayout.Groups.SelectMany(group => group.ItemIds);

    [Theory]
    [InlineData("account.profile")]
    [InlineData("account.plan")]
    [InlineData("account.usage.backend")]
    [InlineData("account.backendHost")]
    [InlineData("account.backendToken")]
    [InlineData("privacy.memoryOnThisMac")]
    [InlineData("clicky.agentMode")]
    [InlineData("clicky.workspace")]
    [InlineData("clicky.drawingScriptFont")]
    public void RowsWithoutAUseAreNotLaidOut(string id) => Assert.DoesNotContain(id, LaidOutIds);

    [Fact]
    public void OtherProvidersFoldIntoTheAdvancedGroup()
    {
        var advanced = Assert.Single(SettingsLayout.Groups, group => group.Page == DictationSettingsPage.Account && group.IsAdvanced);
        // Ollama, LM Studio and the person's own server join the voice keys in one fold (Pierre, 4 December 2026), then the
        // network: the AI gateway and the proxy (Réseau d'entreprise, 7 December 2026).
        Assert.Equal("Fournisseurs avancés", advanced.Title);
        Assert.Equal(["models.ollama", "models.lmStudio", "models.custom", "account.keys", "account.keysNote", "account.usage.sarvam",
                      "network.gateway", "network.proxy"], advanced.ItemIds);
        Assert.Equal("Fournisseurs IA", DictationSettingsPage.Account.Title());
    }

    [Fact]
    public void TheIslandOffersRestToOpen()
    {
        var first = SettingsLayout.Groups.First(group => group.Page == DictationSettingsPage.Island);
        Assert.Contains("island.openOnRest", first.ItemIds);
        Assert.Contains("island.restDelay", first.ItemIds);
    }

    [Fact]
    public void WithoutAnAccountOpenAIHearsOnlyOnYourKeyAndAssemblyAINever()
    {
        Assert.Null(DictationEngineResolver.WithoutAccountReason(DictationEngineChoice.OpenClicky, hasOpenAIKey: true));
        Assert.Equal("Ajoutez votre clé OpenAI", DictationEngineResolver.WithoutAccountReason(DictationEngineChoice.OpenClicky, hasOpenAIKey: false));
        Assert.NotNull(DictationEngineResolver.WithoutAccountReason(DictationEngineChoice.AssemblyAI, hasOpenAIKey: true));
        Assert.DoesNotContain("OpenClicky", DictationEngineChoice.OpenClicky.SettingsTitle());
    }

    [Fact]
    public void TheKeysNoteMentionsNoFreeCredits()
    {
        Assert.DoesNotContain("free credits", SettingsCatalog.KeysNoteText);
        Assert.DoesNotContain("OpenClicky", SettingsCatalog.KeysNoteText);
    }
}

public class AboutCreditsTests
{
    [Fact]
    public void AboutCreditsOpenClickyAndTheMitLicence()
    {
        Assert.Contains("OpenClicky", AppVersion.Credits);
        Assert.Contains("MIT", AppVersion.Credits);
        Assert.Contains("Prasanth Sasikumar", AppVersion.Credits);
        Assert.StartsWith("https://github.com/prasanthsasikumar/openclicky", AppVersion.UpstreamUrl);
    }

    [Fact]
    public void AboutCreditsTheBundledSpeechEnginesAndTheirLicences()
    {
        Assert.Contains("sherpa-onnx (Apache 2.0", AppVersion.ThirdPartyCredits);
        Assert.Contains("transcribe.cpp (MIT", AppVersion.ThirdPartyCredits);
        Assert.Contains("Voxtral : Apache 2.0, Mistral AI", AppVersion.ThirdPartyCredits);
    }
}
