using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.Tests.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PersonalSpace;

public sealed class PersonalSpaceTests : IDisposable
{
    private readonly TempVault vault = new();

    public void Dispose() => vault.Dispose();

    private static Conversation Conversation(string id, string question) =>
        new(id, DateTimeOffset.Now, DateTimeOffset.Now, [new ConversationExchange(DateTimeOffset.Now, question, "Une réponse utile.")]);

    [Fact]
    public void AnExchangeKeptTwiceIsOneFile()
    {
        var conversation = Conversation("c1", "Comment préparer un risotto ?");
        var first = ExchangeArchive.Keep(conversation, vault.Root);
        Assert.Null(first.Problem);
        Assert.StartsWith("PleyCompanion/Échanges/", first.RelativePath);
        var again = ExchangeArchive.Keep(conversation with { Exchanges = [.. conversation.Exchanges, new ConversationExchange(DateTimeOffset.Now, "Et le vin ?", "Un blanc sec.")] }, vault.Root);
        Assert.True(again.Replaced);
        Assert.Equal(first.RelativePath, again.RelativePath);
        var kept = Assert.Single(ExchangeArchive.List(vault.Root));
        Assert.Equal("c1", kept.ConversationId);
        Assert.Contains("Un blanc sec.", File.ReadAllText(Path.Combine(vault.Root, kept.RelativePath.Replace('/', Path.DirectorySeparatorChar))));
        Assert.NotNull(ExchangeArchive.Keep(Conversation("c2", "x"), Path.Combine(vault.Root, "absent")).Problem);
    }

    [Fact]
    public void TheCheckupReallyWritesReadsAndDeletes()
    {
        var result = VaultCheckup.Run(new VaultCheckupInput(vault.Root, "PleyCompanion", false, NoteVaultSettings.DefaultFolder, 0, false, "PleyCompanion", false, null));
        Assert.True(result.Succeeded);
        Assert.Empty(Directory.GetFiles(Path.Combine(vault.Root, "PleyCompanion")));
        var notesMissing = VaultCheckup.Run(new VaultCheckupInput(vault.Root, "PleyCompanion", true, NoteVaultSettings.DefaultFolder, 3, false, "PleyCompanion", true, "Pley Tasks/Pley Tasks.base"));
        Assert.False(notesMissing.Succeeded);
        Assert.Contains(notesMissing.Lines, line => line.Label == "Notes" && !line.Succeeded);
        Assert.Contains(notesMissing.Lines, line => line.Label == "Tâches" && !line.Succeeded);
        Assert.False(VaultCheckup.Run(new VaultCheckupInput(Path.Combine(vault.Root, "absent"), "PleyCompanion", false, "", 0, false, "", false, null)).Succeeded);
    }

    [Fact]
    public void TheTourRemembersWhereThePersonStopped()
    {
        var preferences = Preferences.InMemory();
        var tour = new ObsidianTour(preferences);
        Assert.Equal(ObsidianTourStep.Principle, tour.Current);
        tour.Next();
        tour.Next();
        Assert.Equal("Obsidian · 3 sur 9", tour.Progress);
        var resumed = new ObsidianTour(preferences);
        Assert.Equal(ObsidianTourStep.Vault, resumed.Current);
        Assert.True(resumed.WasDone(ObsidianTourStep.Principle));
        Assert.Equal(ObsidianTourStep.Principle, new ObsidianTour(preferences, restart: true).Current);
        Assert.True(ObsidianTour.NeedsVault(ObsidianTourStep.Prepare));
        Assert.False(ObsidianTour.NeedsVault(ObsidianTourStep.Vault));
        foreach (var step in ObsidianTour.AllSteps)
        {
            Assert.Equal(step, ObsidianTour.StepFromRaw(ObsidianTour.RawValue(step)));
            Assert.False(string.IsNullOrWhiteSpace(ObsidianTour.Page(step).Lead));
        }
    }

    [Fact]
    public void TheOverviewSaysWhatToDoWithoutAVault()
    {
        var cards = PersonalSpaceOverview.Build(new PersonalSpaceFacts { Notes = 2 });
        Assert.Equal(7, cards.Count);
        Assert.Equal("Configurer mon espace Obsidian", cards.Single(card => card.Section == PersonalSpaceSection.Obsidian).Action);
        Assert.Equal("2 notes sur ce PC", cards.Single(card => card.Section == PersonalSpaceSection.Notes).Status);
        Assert.DoesNotContain(cards, card => card.Tone == PersonalSpaceTone.Attention);
    }

    [Fact]
    public void TheOverviewWarnsWhenTheVaultIsGone()
    {
        var cards = PersonalSpaceOverview.Build(new PersonalSpaceFacts
        {
            VaultPath = vault.Root, VaultReachable = false, NotesInVault = true, Notes = 1,
            NotesVault = new NoteVaultStatus(NoteVaultState.VaultMissing, "Le coffre Obsidian est introuvable."),
        });
        Assert.Equal(PersonalSpaceTone.Attention, cards.Single(card => card.Section == PersonalSpaceSection.Obsidian).Tone);
        Assert.Equal(PersonalSpaceTone.Attention, cards.Single(card => card.Section == PersonalSpaceSection.Notes).Tone);
        Assert.Equal("1 note dans le coffre", cards.Single(card => card.Section == PersonalSpaceSection.Notes).Status);
    }

    [Fact]
    public void NotesSettingsAreOffByDefaultAndShareTheMemoryVault()
    {
        var preferences = Preferences.InMemory();
        Assert.False(NoteVaultSettings.Load(preferences).IsActive);
        preferences.Set(MemorySettings.VaultKey, vault.Root);
        preferences.Set(NoteVaultSettings.EnabledKey, true);
        preferences.Set(NoteVaultSettings.FolderKey, "../dehors");
        var settings = NoteVaultSettings.Load(preferences);
        Assert.True(settings.IsActive);
        Assert.Equal(NoteVaultSettings.DefaultFolder, settings.Folder);
        Assert.False(ExchangeArchive.IsEnabled(preferences));
    }
}
