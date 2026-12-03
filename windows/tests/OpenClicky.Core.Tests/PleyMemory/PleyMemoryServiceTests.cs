using OpenClicky.Core.Configuration;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class PleyMemoryServiceTests : IDisposable
{
    private readonly TempVault vault = new();
    private readonly Preferences preferences = Preferences.InMemory();
    private readonly MemoryStore store;
    private readonly PleyMemoryService service;
    private DateTimeOffset now = new(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));

    public PleyMemoryServiceTests()
    {
        store = new MemoryStore(new InMemoryMemoryStorage(), () => now);
        service = new PleyMemoryService(store, preferences, () => now, runsInBackground: false);
    }

    public void Dispose()
    {
        service.Dispose();
        vault.Dispose();
    }

    private void TurnOn(bool readVault = false, bool writeVault = false)
    {
        preferences.Set(MemorySettings.EnabledKey, true);
        preferences.Set(MemorySettings.VaultKey, vault.Root);
        preferences.Set(MemorySettings.ReadVaultKey, readVault);
        preferences.Set(MemorySettings.WriteVaultKey, writeVault);
    }

    [Fact]
    public void EverythingIsOffByDefault()
    {
        var settings = service.Settings;
        Assert.False(settings.Enabled);
        Assert.True(settings.UseInAnswers);
        Assert.False(settings.ReadVault);
        Assert.False(settings.WriteVault);
        Assert.Equal(MemorySettings.DefaultVaultFolder, settings.VaultFolder);
        store.Add("Mon chat s’appelle Pixel.");
        Assert.Equal("", service.PromptLines("Comment s’appelle mon chat ?"));
    }

    [Fact]
    public void RememberingByVoiceNeedsTheMemoryOn()
    {
        var outcome = service.Execute(new MemoryVoiceCommand.Remember("Je préfère le thé."));
        Assert.False(outcome.Succeeded);
        Assert.Contains("désactivée", outcome.Sentence);
        Assert.Equal(0, store.Count);

        TurnOn();
        outcome = service.Execute(new MemoryVoiceCommand.Remember("Je préfère le thé."));
        Assert.True(outcome.Succeeded);
        Assert.Equal("C’est noté : « Je préfère le thé. ».", outcome.Sentence);
        var fact = Assert.Single(store.Facts);
        Assert.Equal(MemorySources.Voice, fact.Source);
        Assert.Equal(MemoryKind.Preference, fact.Kind);
        Assert.StartsWith("Je le savais déjà", service.Execute(new MemoryVoiceCommand.Remember("je préfère le thé")).Sentence);
    }

    [Fact]
    public void ASecretSaidAloudIsRefused()
    {
        TurnOn();
        var outcome = service.Execute(new MemoryVoiceCommand.Remember("Mon mot de passe est Soleil2026."));
        Assert.False(outcome.Succeeded);
        Assert.Contains("mot de passe", outcome.Sentence);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void ForgetsByWordsOrTheLastOne()
    {
        TurnOn();
        store.Add("J’habite à Lyon.");
        store.Add("Mon chat s’appelle Pixel.");
        var outcome = service.Execute(new MemoryVoiceCommand.Forget("j’habite à Lyon"));
        Assert.True(outcome.Succeeded);
        Assert.Equal(["Mon chat s’appelle Pixel."], store.Facts.Select(fact => fact.Text));
        Assert.False(service.Execute(new MemoryVoiceCommand.Forget("la météo de demain")).Succeeded);

        service.Execute(new MemoryVoiceCommand.Remember("Je bois du café."));
        Assert.True(service.Execute(new MemoryVoiceCommand.ForgetLast()).Succeeded);
        Assert.Equal(1, store.Count);
        var again = service.Execute(new MemoryVoiceCommand.ForgetLast());
        Assert.False(again.Succeeded);
        Assert.True(again.ShowWindow);
    }

    [Fact]
    public void EverythingIsNeverForgottenByVoice()
    {
        TurnOn();
        store.Add("Un souvenir.");
        var outcome = service.Execute(new MemoryVoiceCommand.ForgetEverything());
        Assert.False(outcome.Succeeded);
        Assert.True(outcome.ShowWindow);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void TheMemoriesGoWithAQuestionOnlyWhenAllowed()
    {
        TurnOn();
        store.Add("Mon chat s’appelle Pixel.");
        var lines = service.PromptLines("Comment s’appelle mon chat ?");
        Assert.StartsWith("\n\n" + MemoryPrompt.MemoryIntroduction, lines);
        Assert.Contains("Pixel", lines);
        preferences.Set(MemorySettings.UseInAnswersKey, false);
        Assert.Equal("", service.PromptLines("Comment s’appelle mon chat ?"));
    }

    [Fact]
    public void VaultExcerptsGoWithAQuestionOnlyWhenReadingIsOn()
    {
        vault.Write("Recettes/Gâteau au chocolat.md", "Cuisson 25 minutes à 180 degrés.");
        TurnOn(readVault: false);
        service.RebuildVaultIndexNow();
        Assert.DoesNotContain("Gâteau", service.PromptLines("Quelle cuisson pour le gâteau au chocolat ?"));
        preferences.Set(MemorySettings.ReadVaultKey, true);
        service.RebuildVaultIndexNow();
        var lines = service.PromptLines("Quelle cuisson pour le gâteau au chocolat ?");
        Assert.Contains(MemoryPrompt.VaultIntroduction, lines);
        Assert.Contains("Cuisson 25 minutes", lines);
        Assert.Single(service.VaultIndex!.Notes);
    }

    [Fact]
    public void WritesTheMemoryIntoTheVaultAndTakesBackChangesMadeThere()
    {
        TurnOn(writeVault: true);
        var tea = store.Add("Je préfère le thé.").Fact!;
        Assert.Null(service.ExportToVaultNow());
        var file = Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName);
        var written = File.ReadAllText(file);
        Assert.Contains($"- Je préfère le thé. <!-- pley:{tea.Id} -->", written);

        // Edited in Obsidian: a line changed, a line added.
        File.WriteAllText(file, written.Replace("Je préfère le thé.", "Je préfère le thé vert.") + "- J’ai deux enfants.\n");
        store.Add("Je travaille sur Atlas.");
        Assert.Null(service.ExportToVaultNow());
        Assert.Equal("Je préfère le thé vert.", store.Get(tea.Id)!.Text);
        Assert.Contains(store.Facts, fact => fact.Text == "J’ai deux enfants." && fact.Source == MemorySources.Obsidian);
        var rewritten = File.ReadAllText(file);
        Assert.Contains("Je travaille sur Atlas.", rewritten);
        Assert.Contains("J’ai deux enfants.", rewritten);
        Assert.Equal(3, store.Count);
    }

    [Fact]
    public void ALineRefusedFromTheVaultStaysInTheFile()
    {
        TurnOn(writeVault: true);
        for (var i = 0; i < MemoryStore.MaximumFacts; i++) Assert.True(store.Add($"Souvenir {i} de la liste.").Succeeded);
        Assert.Null(service.ExportToVaultNow());
        var file = Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName);

        // Added in Obsidian while the memory is full (Revue Codex de la stable 0.14.0): refused, but never erased.
        File.AppendAllText(file, "- J’ai deux enfants.\n");
        var problem = service.ExportToVaultNow();
        Assert.NotNull(problem);
        Assert.Contains("pas réécrit", problem);
        Assert.Equal(problem, service.LastVaultProblem);
        Assert.Contains("J’ai deux enfants.", File.ReadAllText(file));
        Assert.Equal(MemoryStore.MaximumFacts, store.Count);

        // Once there is room, the line comes in and the file is written again.
        store.Delete(store.Facts[0].Id);
        Assert.Null(service.ExportToVaultNow());
        Assert.Contains(store.Facts, fact => fact.Text == "J’ai deux enfants.");
        Assert.Contains("J’ai deux enfants.", File.ReadAllText(file));
        Assert.Equal(MemoryStore.MaximumFacts, store.Count);
    }

    [Fact]
    public void ANoteTaggedPrivateInAYamlListNeverReachesThePrompt()
    {
        vault.Write("Journal.md", "---\ntags:\n  - perso\n  - prive\n---\nCuisson du gâteau au chocolat chez ma sœur.");
        TurnOn(readVault: true);
        service.RebuildVaultIndexNow();
        Assert.Empty(service.VaultIndex!.Notes);
        Assert.DoesNotContain("sœur", service.PromptLines("Quelle cuisson pour le gâteau au chocolat ?"));
    }

    [Fact]
    public void AFileWeWroteIsNotReadBackAsChanges()
    {
        TurnOn(writeVault: true);
        var tea = store.Add("Je préfère le thé.").Fact!;
        service.ExportToVaultNow();
        // Deleted here after the write: the next write must not bring it back from the file.
        store.Delete(tea.Id);
        service.ExportToVaultNow();
        Assert.Equal(0, store.Count);
        Assert.DoesNotContain("thé", File.ReadAllText(Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName)));
    }

    [Fact]
    public void AnEditOrDeleteMadeHereIsNotUndoneWhenObsidianChangesAnotherLine()
    {
        TurnOn(writeVault: true);
        var tea = store.Add("Je préfère le thé.").Fact!;
        var city = store.Add("J’habite à Lyon.").Fact!;
        Assert.Null(service.ExportToVaultNow());
        var file = Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName);

        // Changed here after the write, while Obsidian adds a line to the file.
        store.Update(tea.Id, "Je préfère le café.", tea.Kind);
        store.Delete(city.Id);
        File.AppendAllText(file, "- J’ai deux enfants.\n");

        Assert.Null(service.ExportToVaultNow());
        Assert.Equal("Je préfère le café.", store.Get(tea.Id)!.Text);
        Assert.Null(store.Get(city.Id));
        Assert.Contains(store.Facts, fact => fact.Text == "J’ai deux enfants.");
        var rewritten = File.ReadAllText(file);
        Assert.Contains("Je préfère le café.", rewritten);
        Assert.DoesNotContain("Lyon", rewritten);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void ALineChangedInObsidianStillWinsOverAnOldExport()
    {
        TurnOn(writeVault: true);
        var tea = store.Add("Je préfère le thé.").Fact!;
        service.ExportToVaultNow();
        var file = Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName);
        File.WriteAllText(file, File.ReadAllText(file).Replace("Je préfère le thé.", "Je préfère le thé vert."));
        Assert.Equal(1, service.ImportFromVaultNow().Updated);
        Assert.Equal("Je préfère le thé vert.", store.Get(tea.Id)!.Text);
    }

    [Fact]
    public void ImportsAnExistingFileFromAnotherPC()
    {
        vault.Write("PleyCompanion/Pley Memory.md", "## Préférences\n- Réponses courtes <!-- pley:ailleurs1 -->\n- Mon mot de passe est X\n");
        TurnOn();
        var result = service.ImportFromVaultNow();
        Assert.Equal(1, result.Added);
        Assert.NotNull(result.Problem);
        var fact = Assert.Single(store.Facts);
        Assert.Equal("ailleurs1", fact.Id);
        Assert.Equal(MemoryKind.Preference, fact.Kind);
        Assert.Equal(0, service.ImportFromVaultNow().Added);
    }

    [Fact]
    public void WritingNeedsTheSwitchAndAVault()
    {
        TurnOn(writeVault: false);
        Assert.NotNull(service.ExportToVaultNow());
        Assert.False(Directory.Exists(Path.Combine(vault.Root, "PleyCompanion")));
        preferences.Set(MemorySettings.EnabledKey, false);
        Assert.NotNull(service.ImportFromVaultNow().Problem);
    }

    [Fact]
    public void TheMemoryIsBackedUpAndRestoredByMesDonnees()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pley-memory-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "memory.json");
            var source = new MemoryStore(new MemoryFileStorage(file), () => now);
            source.Add("Je préfère le thé.");
            source.Add("Mon chat s’appelle Pixel.");
            source.Save();
            var library = new OpenClicky.Core.DataLibrary.DataLibrary(Preferences.InMemory(), Path.Combine(root, "safety"), "test");
            library.Register(new MemoryDataCategory(() => source, file, StoreThreads.Inline));
            var backup = Path.Combine(root, "sauvegarde" + BackupFormat.Extension);
            var result = library.Backup(backup, ["memory"]);
            Assert.Null(result.Problem);
            Assert.Equal(2, result.Items);

            var targetFile = Path.Combine(root, "target.json");
            var target = new MemoryStore(new MemoryFileStorage(targetFile), () => now);
            target.Add("Mon chat s'appelle pixel");
            var targetLibrary = new OpenClicky.Core.DataLibrary.DataLibrary(Preferences.InMemory(), Path.Combine(root, "safety2"), "test");
            targetLibrary.Register(new MemoryDataCategory(() => target, targetFile, StoreThreads.Inline));
            var (plan, problem) = targetLibrary.Open(backup);
            Assert.Null(problem);
            using (plan)
            {
                var preview = plan!.Categories.Single(category => category.CategoryId == "memory");
                Assert.Equal(2, preview.Incoming);
                var restored = targetLibrary.Restore(plan, ["memory"], DuplicatePolicy.KeepMine);
                Assert.True(restored.Succeeded, restored.Problem);
            }
            Assert.Equal(2, target.Count);
            Assert.True(File.Exists(targetFile));
            Assert.Equal(2, targetLibrary.Clear("memory").Removed);
            Assert.Equal(0, target.Count);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TheLauncherShowsNoMemoryWhileTheMemoryIsOffButOffersToSwitchItOn()
    {
        var opened = 0;
        var provider = new MemoryLauncherProvider(service, () => opened++, _ => { });
        store.Add("Mon chat s’appelle Pixel.");
        Assert.False(provider.ClaimsQuery(new OpenClicky.Core.Launcher.LauncherQuery("chat")));
        Assert.Empty(provider.Search(new OpenClicky.Core.Launcher.LauncherQuery("chat")));
        foreach (var typed in new[] { "mem chat", "mémoire", "souvenirs", "retiens Je bois du café" })
        {
            var offRows = provider.Search(new OpenClicky.Core.Launcher.LauncherQuery(typed)).ToList();
            Assert.Equal(["memory:open", "memory:obsidian"], offRows.Select(row => row.Id));
            Assert.DoesNotContain(offRows, row => row.Title.Contains("Pixel", StringComparison.Ordinal));
            Assert.All(offRows, row => Assert.True(row.IsPrivate));
        }
        provider.Search(new OpenClicky.Core.Launcher.LauncherQuery("mem")).First().Primary.Run(null!);
        Assert.Equal(1, opened);
        Assert.Empty(store.Facts.Where(fact => fact.Text == "Je bois du café"));
        TurnOn();
        var rows = provider.Search(new OpenClicky.Core.Launcher.LauncherQuery("mem chat")).ToList();
        Assert.Contains(rows, row => row.Title == "Mon chat s’appelle Pixel." && row.IsPrivate);
        Assert.Contains(rows, row => row.Id == "memory:remember");
        Assert.Contains(rows, row => row.Id == "memory:obsidian");
        Assert.All(rows, row => Assert.True(row.IsPrivate));
        var remember = provider.Search(new OpenClicky.Core.Launcher.LauncherQuery("retiens Je bois du café")).Single();
        remember.Primary.Run(null!);
        Assert.Contains(store.Facts, fact => fact.Text == "Je bois du café" && fact.Source == MemorySources.Launcher);
    }
}
