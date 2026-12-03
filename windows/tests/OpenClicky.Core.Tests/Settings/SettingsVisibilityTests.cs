// Mission 5 (0.14, French only, 3 December 2026): which settings rows show must never depend on the old language
// settings. Pierre saw extra options appear when he switched the assistant from French to English; the choice is gone,
// French is fixed, and these tests hold the rows to it whatever an old shell.json says. They also hold the clean-up:
// rows with no use stay gone, and every row the layout names exists.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Tests.Settings;

public sealed class SettingsVisibilityTests
{
    private static readonly string?[] OldLanguages = [null, "", "fr", "fr-FR", "en", "en-US", "hi", "ur", "es", "klingon"];

    private static SettingsCatalog Catalog(OpenClickyShellSettings shell, AccountKind kind = AccountKind.SignedOut, bool ownRealtimeKey = false,
        DictationSettings? settings = null) =>
        new(settings ?? new DictationSettings(Preferences.InMemory()), () => shell, () => new AccountCapabilities(kind, ownRealtimeKey));

    /// <summary>What a person sees: each page's rows, in order, and what search finds.</summary>
    private static List<string> Visible(SettingsCatalog catalog) =>
    [
        .. DictationSettingsPages.AllCases.SelectMany(page => catalog.PageItems(page).Select(item => $"{page}:{item.Section}:{item.Id}")),
        .. catalog.RelevantItems.Select(item => $"search:{item.Id}"),
    ];

    public static TheoryData<string, string?, string?> Profiles => new()
    {
        // label, OpenAI key, Gemini key
        { "sans clé", null, null },
        { "clé OpenAI", "sk-test", null },
        { "clés OpenAI et Gemini", "sk-test", "gm-test" },
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public void NoOldLanguageChangesWhichRowsShow(string label, string? openAIKey, string? geminiKey)
    {
        _ = label;
        List<string>? reference = null;
        foreach (var language in OldLanguages)
        {
            var shell = new OpenClickyShellSettings { Language = language, OpenaiApiKey = openAIKey, GeminiApiKey = geminiKey };
            var kind = openAIKey is null ? AccountKind.SignedOut : AccountKind.OwnKeys;
            var visible = Visible(Catalog(shell, kind, ownRealtimeKey: openAIKey is not null || geminiKey is not null));
            if (reference is null) reference = visible;
            else Assert.Equal(reference, visible);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("en-US")]
    [InlineData("hi-IN")]
    public void TheDictationLanguageNeverAddsAppLanguageRows(string? dictationLanguage)
    {
        // Dictation still hears other languages (Pierre: keep transcription and translation); only its own Indian
        // script row may follow it, nothing about the app's language.
        var preferences = Preferences.InMemory();
        var settings = new DictationSettings(preferences);
        if (dictationLanguage is not null) settings.LanguageCode = dictationLanguage;
        var ids = Catalog(new OpenClickyShellSettings(), settings: settings).RelevantItems.Select(item => item.Id).ToList();
        Assert.Contains("dictation.language", ids);
        Assert.DoesNotContain(ids, id => id is "clicky.language" or "general.language" or "general.region");
    }

    [Fact]
    public void ThereIsNoLanguageChoiceForTheAppOrTheAssistant()
    {
        var all = Catalog(new OpenClickyShellSettings()).AllItems.Select(item => item.Id).ToList();
        Assert.DoesNotContain("clicky.language", all);
        Assert.DoesNotContain(SettingsLayout.Groups.SelectMany(group => group.ItemIds), id => id == "clicky.language");
        Assert.Equal("fr", ReplyLanguage.CurrentCode);
    }

    [Theory]
    [InlineData("privacy.memoryOnThisMac")]      // read by nothing on Windows
    [InlineData("privacy.clipboardHistory")]     // nothing records clipboard takes; the real history has its own switch
    [InlineData("clicky.drawingScriptFont")]     // Urdu drawings: the assistant speaks French only
    [InlineData("clicky.language")]              // the assistant's language is fixed
    [InlineData("calendar.quickAdd")]            // no row ever had this id
    public void RowsWithNoUseAreGone(string id)
    {
        Assert.DoesNotContain(Catalog(new OpenClickyShellSettings()).AllItems, item => item.Id == id);
        Assert.DoesNotContain(SettingsLayout.Groups.SelectMany(group => group.ItemIds), pattern => pattern == id);
    }

    [Fact]
    public void AnOldOpenClickyTokenDoesNotBringBackFastVoice()
    {
        // Hosted accounts are off in PleyCompanion: a token left in shell.json must not make fast voice look available.
        var hosted = OpenClickyConfiguration.HostedAccountsEnabled;
        try
        {
            OpenClickyConfiguration.HostedAccountsEnabled = false;
            var capabilities = AccountCapabilities.Current(new OpenClickyShellSettings { Token = "old-token" }, Preferences.InMemory());
            Assert.Equal(AccountKind.SignedOut, capabilities.Kind);
            Assert.False(capabilities.UsesRealtime);
        }
        finally
        {
            OpenClickyConfiguration.HostedAccountsEnabled = hosted;
        }
    }

    [Fact]
    public void TheFastVoiceProviderChoiceNeedsBothOwnKeys()
    {
        var withToken = new OpenClickyShellSettings { GeminiApiKey = "gm-test", Token = "old-token" };
        Assert.DoesNotContain(Catalog(withToken, AccountKind.OwnKeys, ownRealtimeKey: true).VoiceItems(), item => item.Id == "clicky.realtimeProvider");
        var withBoth = new OpenClickyShellSettings { GeminiApiKey = "gm-test", OpenaiApiKey = "sk-test" };
        Assert.Contains(Catalog(withBoth, AccountKind.OwnKeys, ownRealtimeKey: true).VoiceItems(), item => item.Id == "clicky.realtimeProvider");
    }

    [Fact]
    public void EveryRowTheLayoutNamesExists()
    {
        // A pattern with no row behind it is a dead place (calendar.quickAdd was one). The account rows are another
        // mission's (AI providers) and stay out of this check.
        // Rows that depend on keys are gathered from a profile without keys and one with every key.
        var ids = Catalog(new OpenClickyShellSettings()).AllItems
            .Concat(Catalog(new OpenClickyShellSettings { SarvamKey = "sv-test", OpenaiApiKey = "sk-test", GeminiApiKey = "gm-test" },
                AccountKind.OwnKeys, ownRealtimeKey: true).AllItems)
            .Select(item => item.Id).Distinct().ToList();
        var dead = SettingsLayout.Groups.SelectMany(group => group.ItemIds)
            .Where(pattern => !pattern.EndsWith('*') && !ids.Contains(pattern))
            .ToList();
        Assert.Empty(dead);
    }

    [Fact]
    public void EveryGeminiVoiceTraitIsShownInFrench()
    {
        foreach (var (_, trait) in OpenClicky.Core.Speech.CloudVoiceRequests.GeminiVoices)
            Assert.Contains(trait, VoiceSentences.KnownGeminiTraits);
        Assert.Equal("ferme", VoiceSentences.GeminiTrait("firm"));
    }
}
