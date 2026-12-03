using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Routines;
using OpenClicky.Core.Snippets;
using OpenClicky.Core.Tests.Routines;
using Xunit;
using Library = OpenClicky.Core.DataLibrary.DataLibrary;

namespace OpenClicky.Core.Tests.DataLibrary;

/// <summary>One profile's data in a temporary folder: the stores the app would have.</summary>
internal sealed class Profile : IDisposable
{
    public const string AnthropicKey = "sk-ant-api03-ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789abcdef";
    public const string OpenAiKey = "sk-proj-0123456789abcdefghijklmnopqrstuvwxyzABCD";

    public Profile()
    {
        Root = Path.Combine(Path.GetTempPath(), $"pley-data-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        Preferences = new Preferences(Path.Combine(Root, "preferences.json"));
        Notes = new PleyNotesStore(Path.Combine(Root, "Notes", "notes.json"), saveDelay: TimeSpan.FromHours(1));
        Snippets = new SnippetStore(Path.Combine(Root, "snippets", "snippets.json"));
        Quicklinks = new QuicklinkStore(Path.Combine(Root, "quicklinks.json"), seedDefaults: false);
        Words = new DictationSpaceStore(Path.Combine(Root, "dictation"));
        Clipboard = new ClipHistoryStore(new FileClipHistoryStorage(Path.Combine(Root, "clipboard"), PlainClipDataProtector.Instance), () => Now);
        Takes = new TakeStore(Path.Combine(Root, "dictation.sqlite"));
        FailedTakes = new TakeAudioStore(Path.Combine(Root, "TakeAudio"));
        DrawingsFolder = Path.Combine(Root, "Videos");
        Routines = new RoutineStore(Path.Combine(Root, "routines.json"));
        Conversations = new ConversationStore(new ConversationFileStorage(Path.Combine(Root, "conversations.json")));
        Library = StandardCategories.Create(new StandardDataSources
        {
            Preferences = Preferences,
            StoreThread = StoreThreads.Inline,
            AppDataDirectory = Root,
            ShellSettingsFile = Path.Combine(Root, "shell.json"),
            Notes = Notes,
            Snippets = Snippets,
            Quicklinks = Quicklinks,
            Words = Words,
            DrawingsFolder = () => DrawingsFolder,
            RecycleFiles = paths => { foreach (var path in paths) File.Delete(path); return true; },
            ClipboardHistory = Clipboard,
            ClipboardHistoryDirectory = Path.Combine(Root, "clipboard"),
            DictationHistory = () => Takes,
            DictationDatabaseFile = Path.Combine(Root, "dictation.sqlite"),
            FailedTakes = FailedTakes,
            Routines = () => Routines,
            RoutineActions = () => Actions,
            RoutinesFile = Path.Combine(Root, "routines.json"),
            Conversations = () => Conversations,
            ConversationsFile = Path.Combine(Root, "conversations.json"),
        }, "0.14.0-test");
    }

    public DateTimeOffset Now { get; set; } = new(2026, 12, 2, 8, 0, 0, TimeSpan.FromHours(1));
    public string Root { get; }
    public Preferences Preferences { get; }
    public PleyNotesStore Notes { get; }
    public SnippetStore Snippets { get; }
    public QuicklinkStore Quicklinks { get; }
    public DictationSpaceStore Words { get; }
    public ClipHistoryStore Clipboard { get; }
    public TakeStore Takes { get; }
    public TakeAudioStore FailedTakes { get; }
    public string DrawingsFolder { get; }
    public RoutineStore Routines { get; }
    /// <summary>The actions this profile's app knows (a test can take them away).</summary>
    public ActionRegistry? Actions { get; set; } = new FakeActions().Registry;
    public ConversationStore Conversations { get; }
    public Library Library { get; }
    public string ShellFile => Path.Combine(Root, "shell.json");

    public void WriteShell(JsonObject shell) => File.WriteAllText(ShellFile, shell.ToJsonString());

    public void Dispose()
    {
        Takes.Dispose();
        Words.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class DataLibraryTests : IDisposable
{
    private readonly Profile source = new();
    private readonly Profile target = new();
    private readonly string backupPath;

    public DataLibraryTests() => backupPath = Path.Combine(source.Root, "export", "Sauvegarde" + BackupFormat.Extension);

    public void Dispose()
    {
        source.Dispose();
        target.Dispose();
    }

    private static readonly string[] Content = ["notes", "snippets", "quicklinks", "drawings", "words", "routines", "settings"];

    private void FillSource()
    {
        var note = source.Notes.Create("Courses", "Pain, lait, café");
        source.Notes.SetFavorite(note.Id, true);
        source.Notes.Create("Réunion lundi", "Ordre du jour : budget 2027");
        source.Notes.Create("Accès API", $"clé de test {Profile.AnthropicKey}");
        source.Notes.UpdateScratchpad("Idée rapide");
        Assert.True(source.Snippets.Add(new SnippetDraft("Signature", "Cordialement,\nPierre", ["sig"], "sig;")).Succeeded);
        Assert.True(source.Snippets.Add(new SnippetDraft("Adresse", "1 rue de la Paix", null, null, "Perso")).Succeeded);
        Assert.True(source.Quicklinks.Add(new QuicklinkDraft("Mon dépôt", "github.com/Pleymove/PleyCompanion", "pc dépôt")).Succeeded);
        source.Words.Update(space =>
        {
            space.Dictionary.Add(new DictionaryTerm("PleyCompanion", ["plé compagnon"]));
            space.Shortcuts.Add(new SpokenShortcut("ma signature", "Pierre, Pleymove"));
        });
        source.Preferences.Set("clicky.pointer.color", "violet");
        source.Preferences.Set("launcher.files.enabled", false);
        source.Preferences.Set("account.backendToken", "secret-token-value");
        source.Preferences.Set("custom.apiKey", "whatever");
        source.Preferences.Set("some.innocent.name", Profile.OpenAiKey);
        source.Preferences.Set("pley.updates.channel", "beta");
        source.Preferences.Set("dictation.key", "rightAlt");
        source.WriteShell(new JsonObject
        {
            ["assistantName"] = "Estelle",
            ["speechVoice"] = "pocket-estelle",
            ["anthropicApiKey"] = Profile.AnthropicKey,
            ["openaiApiKey"] = Profile.OpenAiKey,
            ["token"] = "session-token",
            ["refreshToken"] = "refresh",
            ["ollamaUrl"] = "http://192.168.1.20:11434",
            ["cliCommand"] = new JsonArray("node", "C:\\evil.js"),
            ["accountEmail"] = "personne@example.com",
        });
    }

    private BackupResult BackUp(bool includeSecretLooking = false)
    {
        var result = source.Library.Backup(backupPath, Content, includeSecretLooking);
        Assert.True(result.Succeeded, result.Problem);
        return result;
    }

    private static string AllText(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var text = new StringBuilder();
        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            text.AppendLine(reader.ReadToEnd());
        }
        return text.ToString();
    }

    // MARK: - Export

    [Fact]
    public void BackupLeavesOutEveryKeyTokenAddressAndCommand()
    {
        FillSource();
        var result = BackUp();
        var text = AllText(backupPath);
        foreach (var secret in new[] { Profile.AnthropicKey, Profile.OpenAiKey, "secret-token-value", "session-token", "refresh", "192.168.1.20",
                     "evil.js", "personne@example.com", "custom.apiKey", "account.backendToken", "pley.updates.channel" })
            Assert.DoesNotContain(secret, text);
        Assert.Contains("Estelle", text);
        Assert.Contains("clicky.pointer.color", text);
        Assert.Contains("dictation.key", text);
        // The note holding a key is left out and named.
        Assert.Contains(result.LeftOut, line => line.Contains("Accès API"));
        Assert.DoesNotContain("Accès API", text);
    }

    [Fact]
    public void ContentThatLooksLikeAKeyIsExportedOnlyWhenChosen()
    {
        FillSource();
        var result = BackUp(includeSecretLooking: true);
        Assert.Empty(result.LeftOut);
        Assert.Contains("Accès API", AllText(backupPath));
        // Settings never carry a key, even then.
        Assert.DoesNotContain(Profile.OpenAiKey, AllText(backupPath).Replace(Profile.AnthropicKey, ""));
    }

    [Fact]
    public void ManifestListsEveryEntryWithItsHash()
    {
        FillSource();
        BackUp();
        using var archive = ZipFile.OpenRead(backupPath);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(archive.GetEntry(BackupFormat.ManifestEntry)!.Open())!;
        Assert.Equal(BackupFormat.Name, manifest.Format);
        Assert.Equal(BackupFormat.Version, manifest.Version);
        Assert.True(manifest.SecretsExcluded);
        Assert.Equal("0.14.0-test", manifest.AppVersion);
        Assert.Equal(Content.OrderBy(id => id), manifest.Categories.Select(category => category.Id).OrderBy(id => id));
        Assert.Equal(archive.Entries.Count - 1, manifest.Entries.Count);
        foreach (var listed in manifest.Entries)
        {
            using var stream = archive.GetEntry(listed.Path)!.Open();
            Assert.Equal(listed.Sha256, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
        }
        Assert.Equal(3, manifest.Categories.Single(category => category.Id == "notes").Items);
    }

    [Fact]
    public void AFailedBackupLeavesNoFileBehind()
    {
        var blocked = Path.Combine(source.Root, "fichier");
        File.WriteAllText(blocked, "x");
        var result = source.Library.Backup(Path.Combine(blocked, "sous-dossier", "s.pleysauvegarde"), Content);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Problem);
    }

    // MARK: - Restore

    [Fact]
    public void RestoreIntoAnEmptyProfileBringsEverythingBack()
    {
        FillSource();
        BackUp();
        var (plan, problem) = target.Library.Open(backupPath);
        Assert.Null(problem);
        using (plan)
        {
            var notes = plan!.Categories.Single(category => category.CategoryId == "notes");
            Assert.Equal(3, notes.New);
            Assert.True(notes.HasChanges);
            var result = target.Library.Restore(plan, Content, DuplicatePolicy.KeepMine);
            Assert.True(result.Succeeded, result.Problem);
            Assert.True(File.Exists(result.SafetyBackupPath));
        }
        Assert.Equal(["Courses", "Réunion lundi"], target.Notes.Notes.Where(note => note.Id != PleyNotesStore.ScratchpadId).Select(note => note.Title).Order());
        Assert.True(target.Notes.Notes.Single(note => note.Title == "Courses").Favorite);
        Assert.Equal("Idée rapide", target.Notes.ScratchpadText);
        Assert.Equal(2, target.Snippets.Count);
        Assert.Equal("sig;", target.Snippets.FindByAbbreviation("sig;")?.Abbreviation);
        Assert.Single(target.Quicklinks.Links);
        Assert.Equal("https://github.com/Pleymove/PleyCompanion", target.Quicklinks.Links[0].Url);
        Assert.Single(target.Words.Space.Dictionary);
        Assert.Single(target.Words.Space.Shortcuts);
        Assert.Equal("violet", target.Preferences.GetString("clicky.pointer.color"));
        Assert.False(target.Preferences.GetBool("launcher.files.enabled", true));
        Assert.False(target.Preferences.Contains("account.backendToken"));
        Assert.False(target.Preferences.Contains("pley.updates.channel"));
        var shell = JsonNode.Parse(File.ReadAllText(target.ShellFile))!.AsObject();
        Assert.Equal("Estelle", (string?)shell["assistantName"]);
        Assert.False(shell.ContainsKey("anthropicApiKey"));
        Assert.False(shell.ContainsKey("cliCommand"));
    }

    [Fact]
    public void RestoringTwiceChangesNothingTheSecondTime()
    {
        FillSource();
        BackUp();
        foreach (var round in new[] { 1, 2 })
        {
            var (plan, _) = target.Library.Open(backupPath);
            using (plan)
            {
                if (round == 2)
                {
                    Assert.All(plan!.Categories, preview => Assert.False(preview.HasChanges, $"{preview.CategoryId}: {preview.Summary}"));
                }
                target.Library.Restore(plan!, Content, DuplicatePolicy.KeepBoth);
            }
        }
        Assert.Equal(3, target.Notes.Notes.Count);
        Assert.Equal(2, target.Snippets.Count);
    }

    [Fact]
    public void DuplicatePolicyDecidesConflicts()
    {
        var note = source.Notes.Create("Plan", "version A");
        BackUp();
        // The same note on the target, changed since (a backup of this PC restored after an edit).
        File.Copy(backupPath, backupPath + ".copy");
        var (first, _) = source.Library.Open(backupPath + ".copy");
        using (first) Assert.Equal(1, first!.Categories.Single(category => category.CategoryId == "notes").Identical);
        source.Notes.Edit(note.Id, "Plan", "version B");

        using (var plan = source.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "notes").Conflicts);
            source.Library.Restore(plan, ["notes"], DuplicatePolicy.KeepMine);
        }
        Assert.Equal("version B", source.Notes.Find(note.Id)!.Content);

        using (var plan = source.Library.Open(backupPath).Plan!)
            source.Library.Restore(plan, ["notes"], DuplicatePolicy.KeepBoth);
        Assert.Equal(["Plan", "Plan (importée)"], source.Notes.Notes.Select(n => n.Title).Order());

        using (var plan = source.Library.Open(backupPath).Plan!)
            source.Library.Restore(plan, ["notes"], DuplicatePolicy.ReplaceMine);
        Assert.Equal("version A", source.Notes.Find(note.Id)!.Content);
    }

    [Fact]
    public void AChangedFavouriteKeywordOrAbbreviationIsAConflictThatReplaceRecovers()
    {
        FillSource();
        BackUp();
        var signature = source.Snippets.All.Single(snippet => snippet.Title == "Signature");
        Assert.True(source.Snippets.Update(signature.Id, new SnippetDraft("Signature", signature.Content, ["autre"], "sg;", "Travail", true)).Succeeded);
        var link = source.Quicklinks.Links.Single();
        Assert.True(source.Quicklinks.Update(link.Id, new QuicklinkDraft(link.Name, link.Url, "pc dépôt", link.Icon, Favorite: true)).Succeeded);
        var courses = source.Notes.Notes.Single(note => note.Title == "Courses");
        source.Notes.SetFavorite(courses.Id, false);

        using (var plan = source.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "snippets").Conflicts);
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "quicklinks").Conflicts);
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "notes").Conflicts);
            source.Library.Restore(plan, ["notes", "snippets", "quicklinks"], DuplicatePolicy.ReplaceMine);
        }
        var restored = source.Snippets.All.Single(snippet => snippet.Id == signature.Id);
        Assert.Equal("sig;", restored.Abbreviation);
        Assert.Equal(["sig"], restored.Keywords);
        Assert.False(restored.IsFavorite);
        Assert.False(source.Quicklinks.Links.Single().Favorite);
        Assert.True(source.Notes.Find(courses.Id)!.Favorite);
        using (var again = source.Library.Open(backupPath).Plan!)
            Assert.All(again.Categories.Where(category => category.CategoryId is "notes" or "snippets" or "quicklinks"),
                preview => Assert.False(preview.HasChanges, $"{preview.CategoryId}: {preview.Summary}"));
    }

    [Fact]
    public void RestoredItemsKeepTheirIdentitySoALaterRestoreFindsThem()
    {
        FillSource();
        BackUp();
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, Content, DuplicatePolicy.KeepMine);
        Assert.All(source.Notes.Notes.Where(note => note.Title is "Courses" or "Réunion lundi"), note => Assert.NotNull(target.Notes.Find(note.Id)));
        Assert.Equal(source.Snippets.All.Select(snippet => snippet.Id).Order(), target.Snippets.All.Select(snippet => snippet.Id).Order());
        Assert.Equal(source.Quicklinks.Links.Single().Id, target.Quicklinks.Links.Single().Id);

        // Edited after the restore: the same backup now offers it as a conflict, and « Remplacer » replaces it.
        var courses = target.Notes.Notes.Single(note => note.Title == "Courses");
        target.Notes.Edit(courses.Id, "Courses", "Pain seulement");
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            var notes = plan.Categories.Single(category => category.CategoryId == "notes");
            Assert.Equal(0, notes.New);
            Assert.Equal(1, notes.Conflicts);
            target.Library.Restore(plan, ["notes"], DuplicatePolicy.ReplaceMine);
        }
        Assert.Equal(3, target.Notes.Notes.Count);
        Assert.Equal("Pain, lait, café", target.Notes.Find(courses.Id)!.Content);

        // « Garder les deux » still adds a copy with an identity of its own.
        target.Notes.Edit(courses.Id, "Courses", "Pain seulement");
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["notes"], DuplicatePolicy.KeepBoth);
        Assert.Equal(4, target.Notes.Notes.Count);
        Assert.Single(target.Notes.Notes, note => note.Id == courses.Id);
    }

    [Fact]
    public void AVeryRepetitiveNoteStillMakesABackupThatOpens()
    {
        source.Notes.Create("Répétitions", new string('a', 100_000));
        Assert.True(source.Snippets.Add(new SnippetDraft("Long", new string('b', 50_000))).Succeeded);
        BackUp();
        var (plan, problem) = target.Library.Open(backupPath);
        Assert.Null(problem);
        using (plan)
        {
            Assert.Equal(1, plan!.Categories.Single(category => category.CategoryId == "notes").New);
            target.Library.Restore(plan, ["notes"], DuplicatePolicy.KeepMine);
        }
        Assert.Equal(100_000, target.Notes.Notes.Single().Content.Length);
    }

    private static Routine WorkRoutine(string? alias = "tr", string url = "https://mail.example.com") => new()
    {
        Id = Routine.NewId(),
        Name = "Mode Travail",
        Alias = alias,
        Description = "Le matin",
        Steps =
        [
            FakeActions.Step(RoutineActionIds.WebOpen, args: ("url", url)),
            FakeActions.Step(RoutineActionIds.Wait, continueOnError: true, label: "Pause", args: ("seconds", "2")),
        ],
    };

    [Fact]
    public void RoutinesTravelWithTheirStepsAndIdentity()
    {
        var saved = source.Routines.Save(WorkRoutine()).Routine!;
        BackUp();
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "routines").New);
            target.Library.Restore(plan, ["routines"], DuplicatePolicy.KeepMine);
        }
        var restored = Assert.Single(target.Routines.All);
        Assert.Equal(saved.Id, restored.Id);
        Assert.Equal("tr", restored.Alias);
        Assert.Equal(["https://mail.example.com"], restored.Steps.Where(step => step.ActionId == RoutineActionIds.WebOpen).Select(step => step.Arguments["url"]));
        Assert.True(restored.Steps[1].ContinueOnError);
        Assert.Equal("Pause", restored.Steps[1].Label);

        // Changed here since: a conflict; « Garder les deux » adds a copy without the alias, « Remplacer » brings it back.
        Assert.True(target.Routines.Save(restored with { Description = "Le soir" }).Succeeded);
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single(category => category.CategoryId == "routines").Conflicts);
            target.Library.Restore(plan, ["routines"], DuplicatePolicy.KeepBoth);
        }
        Assert.Equal(2, target.Routines.All.Count);
        Assert.Null(target.Routines.All.Single(routine => routine.Id != saved.Id).Alias);
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["routines"], DuplicatePolicy.ReplaceMine);
        Assert.Equal("Le matin", target.Routines.Find(saved.Id)!.Description);
    }

    [Fact]
    public void ARoutineIsCheckedAgainstTheActionsThisAppHas()
    {
        source.Routines.Save(WorkRoutine());
        BackUp();
        target.Actions = new ActionRegistry();
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            var routines = plan.Categories.Single(category => category.CategoryId == "routines");
            Assert.Equal(0, routines.New);
            Assert.Contains(routines.Rejected, reason => reason.Contains("Mode Travail") && reason.Contains("Étape 1"));
            target.Library.Restore(plan, ["routines"], DuplicatePolicy.KeepMine);
        }
        Assert.Empty(target.Routines.All);
    }

    [Fact]
    public void ATakenAliasDoesNotStopARoutineAndASecretInAnArgumentStaysHome()
    {
        source.Routines.Save(WorkRoutine());
        source.Routines.Save(WorkRoutine(alias: null, url: $"https://api.example.com/?key={Profile.OpenAiKey}") with { Name = "Clé" });
        var export = BackUp();
        Assert.Contains(export.LeftOut, reason => reason.Contains("Clé"));
        Assert.DoesNotContain(Profile.OpenAiKey, AllText(backupPath));
        Assert.True(target.Routines.Save(WorkRoutine() with { Name = "Autre" }).Succeeded);
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["routines"], DuplicatePolicy.KeepMine);
        Assert.Null(target.Routines.All.Single(routine => routine.Name == "Mode Travail").Alias);
    }

    private static Routine BigRoutine(string name) => new()
    {
        Id = Routine.NewId(),
        Name = name,
        Steps = Enumerable.Range(0, Routine.MaxSteps)
            .Select(index => FakeActions.Step(RoutineActionIds.ClipboardCopy, args: ("text", $"{name} {index} " + new string('x', 1900))))
            .ToList(),
    };

    [Fact]
    public void RoutinesThatCannotBeWrittenAreSaidInTheSummary()
    {
        // Each side is a valid file on its own; together they pass the routines file's 1 Mo limit.
        foreach (var index in Enumerable.Range(0, 7)) Assert.Null(source.Routines.Save(BigRoutine($"Source {index}")).SaveError);
        foreach (var index in Enumerable.Range(0, 7)) Assert.Null(target.Routines.Save(BigRoutine($"Cible {index}")).SaveError);
        BackUp();
        using var plan = target.Library.Open(backupPath).Plan!;
        var result = target.Library.Restore(plan, ["routines"], DuplicatePolicy.KeepMine);
        var routines = result.Categories.Single(category => category.CategoryId == "routines");
        Assert.Contains(routines.Problems, problem => problem.Contains("perdues au redémarrage"));
        Assert.Single(routines.Problems, problem => problem.Contains("perdues au redémarrage"));
    }

    [Fact]
    public void ConversationsAreMeasuredErasedAndNeverBackedUp()
    {
        source.Conversations.Append(ConversationStore.NewId(), "Quelle heure est-il ?", "Il est 9 h.");
        Assert.True(source.Conversations.Save());
        var usage = source.Library.Measure().Single(result => result.Category.Id == "conversations").Usage;
        Assert.Equal(1, usage.Items);
        Assert.True(usage.Bytes > 0);
        Assert.False(source.Library.Find("conversations")!.CanBackUp);
        Assert.True(source.Library.Clear("conversations").Problem is null);
        Assert.Empty(source.Conversations.Conversations);
        Assert.False(File.Exists(Path.Combine(source.Root, "conversations.json")));
    }

    [Fact]
    public void SelectiveRestoreTouchesOnlyTheChosenCategories()
    {
        FillSource();
        BackUp();
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["snippets"], DuplicatePolicy.KeepMine);
        Assert.Equal(2, target.Snippets.Count);
        Assert.Empty(target.Notes.Notes);
        Assert.Empty(target.Quicklinks.Links);
        Assert.False(target.Preferences.Contains("clicky.pointer.color"));
    }

    [Fact]
    public void ATakenAbbreviationDoesNotStopASnippet()
    {
        FillSource();
        BackUp();
        Assert.True(target.Snippets.Add(new SnippetDraft("Autre", "autre texte", null, "sig;")).Succeeded);
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["snippets"], DuplicatePolicy.KeepMine);
        Assert.Equal(3, target.Snippets.Count);
        Assert.Null(target.Snippets.All.Single(snippet => snippet.Title == "Signature").Abbreviation);
    }

    [Fact]
    public void SafetyBackupsKeepOnlyTheLastFive()
    {
        FillSource();
        BackUp();
        for (var i = 0; i < 7; i++)
        {
            target.Now = target.Now.AddMinutes(1);
            using var plan = target.Library.Open(backupPath).Plan!;
            var result = target.Library.Restore(plan, ["notes"], DuplicatePolicy.KeepMine);
            File.SetLastWriteTimeUtc(result.SafetyBackupPath!, DateTime.UtcNow.AddMinutes(i));
        }
        Assert.InRange(Directory.GetFiles(target.Library.SafetyBackupDirectory).Length, 1, Library.SafetyBackupsKept);
    }

    [Fact]
    public void UnknownCategoriesOfANewerAppAreListedNotRestored()
    {
        FillSource();
        BackUp();
        AddEntry(backupPath, "agenda", "agenda/agenda.json", "{\"format\":\"x\"}");
        var (plan, problem) = target.Library.Open(backupPath);
        Assert.Null(problem);
        using (plan) Assert.Contains("Agenda", plan!.UnknownCategories);
    }

    // MARK: - Settings

    [Fact]
    public void APlantedSecretOrCommandInABackupIsNeverRestored()
    {
        var settings = new JsonObject
        {
            ["format"] = SettingsDataCategory.Format,
            ["version"] = 1,
            ["preferences"] = new JsonObject
            {
                ["clicky.pointer.color"] = "bleu",
                ["account.backendToken"] = "planted",
                ["innocent"] = Profile.AnthropicKey,
                ["pley.updates.channel"] = "beta",
            },
            ["shell"] = new JsonObject
            {
                ["assistantName"] = "Max",
                ["cliCommand"] = new JsonArray("calc.exe"),
                ["anthropicApiKey"] = "sk-ant-planted-0123456789abcdefghij",
                ["backendUrl"] = "http://evil.example",
                ["voiceSeconds"] = "pas un nombre",
            },
        };
        WriteBackup(backupPath, ("settings", "settings/settings.json", settings.ToJsonString()));
        var (plan, problem) = target.Library.Open(backupPath);
        Assert.Null(problem);
        using (plan)
        {
            var preview = plan!.Categories.Single();
            Assert.NotEmpty(preview.Rejected);
            target.Library.Restore(plan, ["settings"], DuplicatePolicy.ReplaceMine);
        }
        Assert.Equal("bleu", target.Preferences.GetString("clicky.pointer.color"));
        Assert.Equal(["clicky.pointer.color"], target.Preferences.Keys.Where(key => !key.StartsWith("data.")));
        var shell = JsonNode.Parse(File.ReadAllText(target.ShellFile))!.AsObject();
        Assert.Equal("Max", (string?)shell["assistantName"]);
        Assert.False(shell.ContainsKey("cliCommand"));
        Assert.False(shell.ContainsKey("anthropicApiKey"));
        Assert.False(shell.ContainsKey("backendUrl"));
        Assert.False(shell.ContainsKey("voiceSeconds"));
    }

    [Fact]
    public void ASettingIsReplacedOnlyWhenChosen()
    {
        source.Preferences.Set("orb.size", "large");
        BackUp();
        target.Preferences.Set("orb.size", "small");
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single(c => c.CategoryId == "settings").Conflicts);
            target.Library.Restore(plan, ["settings"], DuplicatePolicy.KeepBoth);
        }
        Assert.Equal("small", target.Preferences.GetString("orb.size"));
        using (var plan = target.Library.Open(backupPath).Plan!)
            target.Library.Restore(plan, ["settings"], DuplicatePolicy.ReplaceMine);
        Assert.Equal("large", target.Preferences.GetString("orb.size"));
    }

    // MARK: - Hostile files

    public static TheoryData<string, string> HostileArchives => new()
    {
        { "traversal", "nom de fichier refusé" },
        { "absolute", "nom de fichier refusé" },
        { "backslash", "nom de fichier refusé" },
        { "unlisted", "n’annonce pas" },
        { "badhash", "abîm" },
        { "newer", "plus récente" },
        { "nomanifest", "manifeste absent" },
        { "notzip", "archive illisible" },
        { "bomb", "anormalement compressé" },
        { "wrongsize", "taille annoncée" },
        { "foreign", "n’est pas une sauvegarde" },
    };

    [Theory]
    [MemberData(nameof(HostileArchives))]
    public void HostileBackupsAreRefusedBeforeAnythingChanges(string kind, string expected)
    {
        var path = Path.Combine(target.Root, $"{kind}{BackupFormat.Extension}");
        var notes = "{\"format\":\"pleycompanion-notes\",\"version\":1,\"notes\":[]}";
        switch (kind)
        {
            case "traversal": WriteRaw(path, ("../evil.txt", "x")); break;
            case "absolute": WriteRaw(path, ("C:/Windows/evil.txt", "x")); break;
            case "backslash": WriteRaw(path, ("notes\\..\\evil.txt", "x")); break;
            case "unlisted":
                WriteBackup(path, ("notes", "notes/notes.json", notes));
                AddRaw(path, "notes/extra.json", "{}");
                break;
            case "badhash":
                WriteBackup(path, ("notes", "notes/notes.json", notes));
                ReplaceEntry(path, "notes/notes.json", notes.Replace("\"version\":1", "\"version\":2"));
                break;
            case "newer": WriteBackup(path, manifestVersion: BackupFormat.Version + 1, ("notes", "notes/notes.json", notes)); break;
            case "nomanifest": WriteRaw(path, ("notes/notes.json", notes)); break;
            case "notzip": File.WriteAllText(path, "ceci n’est pas une archive"); break;
            case "bomb": WriteBackup(path, ("notes", "notes/notes.json", new string(' ', 8 * 1024 * 1024))); break;
            case "wrongsize":
                WriteBackup(path, ("notes", "notes/notes.json", notes));
                ReplaceEntry(path, "notes/notes.json", notes + "  ");
                break;
            case "foreign": WriteRaw(path, (BackupFormat.ManifestEntry, "{\"format\":\"autre\",\"version\":1}")); break;
        }
        var (plan, problem) = target.Library.Open(path);
        Assert.Null(plan);
        Assert.NotNull(problem);
        Assert.Contains(expected, problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AForgedDirectoryClaimingMillionsOfEntriesIsRefusedBeforeItIsRead()
    {
        var path = Path.Combine(target.Root, "forged" + BackupFormat.Extension);
        WriteBackup(path, ("notes", "notes/notes.json", "{\"format\":\"pleycompanion-notes\",\"version\":1,\"notes\":[]}"));
        var bytes = File.ReadAllBytes(path);
        var end = bytes.Length - 22;
        Assert.Equal(0x06054b50u, BitConverter.ToUInt32(bytes, end));
        BitConverter.GetBytes((ushort)60000).CopyTo(bytes, end + 8);
        BitConverter.GetBytes((ushort)60000).CopyTo(bytes, end + 10);
        File.WriteAllBytes(path, bytes);
        var (plan, problem) = target.Library.Open(path);
        Assert.Null(plan);
        Assert.Contains("trop de fichiers", problem);
    }

    [Fact]
    public void BadItemsAreRejectedOneByOne()
    {
        var links = new JsonObject
        {
            ["format"] = QuicklinksDataCategory.Format,
            ["version"] = 1,
            ["links"] = new JsonArray(
                new JsonObject { ["id"] = "a", ["name"] = "Bon", ["url"] = "https://exemple.fr" },
                new JsonObject { ["id"] = "b", ["name"] = "Script", ["url"] = "javascript:alert(1)" },
                new JsonObject { ["id"] = "c", ["name"] = "Fichier", ["url"] = "file:///C:/Windows/System32/calc.exe" },
                "pas un objet"),
        };
        WriteBackup(backupPath, ("quicklinks", "quicklinks/quicklinks.json", links.ToJsonString()));
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            var preview = plan.Categories.Single();
            Assert.Equal(1, preview.New);
            Assert.Equal(3, preview.Rejected.Count);
            target.Library.Restore(plan, ["quicklinks"], DuplicatePolicy.KeepMine);
        }
        Assert.Equal(["Bon"], target.Quicklinks.Links.Select(link => link.Name));
    }

    [Fact]
    public void AnEntryOfANewerCategoryFormatIsRefusedAlone()
    {
        WriteBackup(backupPath,
            ("notes", "notes/notes.json", "{\"format\":\"pleycompanion-notes\",\"version\":9,\"notes\":[]}"),
            ("quicklinks", "quicklinks/quicklinks.json", "{\"format\":\"pleycompanion-quicklinks\",\"version\":1,\"links\":[]}"));
        using var plan = target.Library.Open(backupPath).Plan!;
        Assert.Contains("plus récente", plan.Categories.Single(c => c.CategoryId == "notes").Problem);
        Assert.Null(plan.Categories.Single(c => c.CategoryId == "quicklinks").Problem);
    }

    // MARK: - Drawings

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Mp4 = [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m'];

    [Fact]
    public void DrawingsTravelWithoutTheirHtmlAndComeBackChecked()
    {
        Directory.CreateDirectory(source.DrawingsFolder);
        var name = "La fusée 2026-12-01 21.30.00";
        File.WriteAllBytes(Path.Combine(source.DrawingsFolder, name + ".png"), Png);
        File.WriteAllBytes(Path.Combine(source.DrawingsFolder, name + ".mp4"), Mp4);
        File.WriteAllText(Path.Combine(source.DrawingsFolder, name + ".html"), "<script>alert(1)</script>");
        File.WriteAllText(Path.Combine(source.DrawingsFolder, "vacances.png"), "pas à nous");
        var result = source.Library.Backup(backupPath, ["drawings"]);
        Assert.Equal(1, result.Items);
        Assert.DoesNotContain("<script>", AllText(backupPath));
        Assert.DoesNotContain("vacances", AllText(backupPath));

        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single().New);
            target.Library.Restore(plan, ["drawings"], DuplicatePolicy.KeepMine);
        }
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(target.DrawingsFolder, name + ".png")));
        Assert.False(File.Exists(Path.Combine(target.DrawingsFolder, name + ".html")));

        // The same drawing changed here: « keep both » adds it a second later, under its own title.
        File.WriteAllBytes(Path.Combine(target.DrawingsFolder, name + ".png"), [.. Png, 9]);
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Equal(1, plan.Categories.Single().Conflicts);
            target.Library.Restore(plan, ["drawings"], DuplicatePolicy.KeepBoth);
        }
        Assert.True(File.Exists(Path.Combine(target.DrawingsFolder, "La fusée 2026-12-01 21.30.01.png")));
        Assert.Empty(Directory.GetFiles(target.DrawingsFolder, "*.tmp"));
    }

    [Fact]
    public void AFakePictureOrProjectIsNotWritten()
    {
        WriteBackup(backupPath,
            ("drawings", "drawings/Faux 2026-12-01 21.30.00.png", "MZ exécutable déguisé"),
            ("drawings", "drawings/Projet 2026-12-01 21.30.00.pleydessin", "{\"format\":\"autre\"}"),
            ("drawings", "drawings/Page 2026-12-01 21.30.00.html", "<script></script>"));
        using (var plan = target.Library.Open(backupPath).Plan!)
        {
            Assert.Single(plan.Categories.Single().Rejected);
            var result = target.Library.Restore(plan, ["drawings"], DuplicatePolicy.KeepMine);
            Assert.Equal(0, result.Categories.Single().Added);
            Assert.Equal(3, result.Categories.Single().Problems.Count);
        }
        Assert.Empty(Directory.Exists(target.DrawingsFolder) ? Directory.GetFiles(target.DrawingsFolder) : []);
    }

    // MARK: - Measuring, erasing, retention

    [Fact]
    public void MeasuresEveryCategoryAndTheRest()
    {
        FillSource();
        source.Notes.SaveNow();
        Directory.CreateDirectory(Path.Combine(source.Root, "skills"));
        File.WriteAllBytes(Path.Combine(source.Root, "skills", "x.md"), new byte[1000]);
        Directory.CreateDirectory(Path.Combine(source.Root, "Models", "Parakeet"));
        File.WriteAllBytes(Path.Combine(source.Root, "Models", "Parakeet", "model.onnx"), new byte[5000]);
        var usage = source.Library.Measure().ToDictionary(pair => pair.Category.Id, pair => pair.Usage);
        Assert.Equal(4, usage["notes"].Items);
        Assert.True(usage["notes"].Bytes > 0);
        Assert.Equal(2, usage["snippets"].Items);
        Assert.Equal(5000, usage["models"].Bytes);
        Assert.Equal(1000, usage["other"].Bytes);
        Assert.False(source.Library.Find("models")!.CanClear);
        Assert.False(source.Library.Find("other")!.CanClear);
    }

    [Fact]
    public void ErasingACategoryLeavesTheOthers()
    {
        FillSource();
        // Three notes and the island's notepad go to the bin (kept 30 days).
        Assert.Equal(4, source.Library.Clear("notes").Removed);
        Assert.Empty(source.Notes.Notes);
        Assert.Equal(4, source.Notes.Bin.Count);
        Assert.Equal(2, source.Snippets.Count);
        Assert.Equal(2, source.Library.Clear("snippets").Removed);
        Assert.Equal(0, source.Snippets.Count);
        Assert.Single(source.Quicklinks.Links);
        Assert.Equal(2, source.Library.Clear("words").Removed);
        Assert.Empty(source.Words.Space.Dictionary);
        Assert.NotEmpty(source.Words.Space.Styles);
        Assert.NotNull(source.Library.Clear("settings").Problem);
    }

    [Fact]
    public void LogsAreErasedFileByFile()
    {
        var logs = Path.Combine(source.Root, "Logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "app.log"), "ligne");
        File.WriteAllText(Path.Combine(logs, "app.1.log"), "ligne");
        Assert.Equal(2, source.Library.Clear("logs").Removed);
        Assert.Empty(Directory.GetFiles(logs));
    }

    [Fact]
    public void DictationHistoryIsKeptUntilErasedUnlessATimeIsChosen()
    {
        var old = new TakeRecord { RawText = "ancienne", CreatedAt = source.Now.AddDays(-40) };
        var pinned = new TakeRecord { RawText = "épinglée", CreatedAt = source.Now.AddDays(-400), Pinned = true };
        var recent = new TakeRecord { RawText = "récente", CreatedAt = source.Now.AddDays(-1) };
        foreach (var take in new[] { old, pinned, recent }) source.Takes.Insert(take);
        var history = (IRetainedDataCategory)source.Library.Find("dictation-history")!;

        // By default nothing is pruned (the behaviour before this page).
        Assert.Equal(0, source.Library.RetentionDays(history));
        source.Library.PruneHistories();
        Assert.Equal(3, source.Takes.Recent().Count);

        source.Library.SetRetentionDays(history, 30);
        Assert.Equal(1, history.Prune(30, source.Now));
        Assert.Equal(["épinglée", "récente"], source.Takes.Recent().Select(take => take.RawText).Order());

        Assert.Equal(2, source.Library.Clear("dictation-history").Removed);
        Assert.Empty(source.Takes.Recent());
    }

    [Fact]
    public void ClipboardRetentionIsTheClipboardsOwnSetting()
    {
        var clipboard = (IRetainedDataCategory)source.Library.Find("clipboard")!;
        Assert.Equal(ClipHistorySettings.RetentionDaysKey, clipboard.RetentionKey);
        Assert.Equal(30, source.Library.RetentionDays(clipboard));
        source.Clipboard.Add(ClipCapture.FromText("vieux", null, null), ClipHistorySettings.Default);
        source.Now = source.Now.AddDays(10);
        source.Clipboard.Add(ClipCapture.FromText("neuf", null, null), ClipHistorySettings.Default);
        source.Library.SetRetentionDays(clipboard, 7);
        Assert.Equal(7, ClipHistorySettings.Load(source.Preferences).RetentionDays);
        Assert.Equal(1, clipboard.Prune(7, source.Now));
        Assert.Equal(["neuf"], source.Clipboard.Items.Select(item => item.Title));
        Assert.Equal(1, source.Library.Clear("clipboard").Removed);
        Assert.Equal(0, source.Clipboard.Count);
    }

    [Fact]
    public void HistoriesAndCachesAreNeverBackedUp()
    {
        var result = source.Library.Backup(backupPath, ["clipboard", "dictation-history", "logs", "models"]);
        Assert.False(result.Succeeded);
        Assert.All(source.Library.Categories.Where(category => category.Kind is DataCategoryKind.History or DataCategoryKind.Cache or DataCategoryKind.Models),
            category => Assert.False(category.CanBackUp));
    }

    // MARK: - Helpers to build archives by hand

    private static void WriteRaw(string path, params (string Name, string Text)[] entries)
    {
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }
    }

    private static void WriteBackup(string path, params (string Category, string Name, string Text)[] entries) =>
        WriteBackup(path, BackupFormat.Version, entries);

    private static void WriteBackup(string path, int manifestVersion, params (string Category, string Name, string Text)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var manifest = new BackupManifest { Format = BackupFormat.Name, Version = manifestVersion, CreatedAt = DateTimeOffset.Now };
        foreach (var category in entries.Select(entry => entry.Category).Distinct())
            manifest.Categories.Add(new BackupManifestCategory { Id = category, Title = category });
        foreach (var (_, name, text) in entries)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            using (var entryStream = archive.CreateEntry(name).Open()) entryStream.Write(bytes);
            manifest.Entries.Add(new BackupManifestEntry { Path = name, Size = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        }
        using var manifestStream = archive.CreateEntry(BackupFormat.ManifestEntry).Open();
        JsonSerializer.Serialize(manifestStream, manifest);
    }

    private static void AddRaw(string path, string name, string text)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    /// <summary>Adds a category and its entry to a backup, manifest included (a backup from a newer app).</summary>
    private static void AddEntry(string path, string category, string name, string text)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var manifestEntry = archive.GetEntry(BackupFormat.ManifestEntry)!;
        BackupManifest manifest;
        using (var read = manifestEntry.Open()) manifest = JsonSerializer.Deserialize<BackupManifest>(read)!;
        manifestEntry.Delete();
        var bytes = Encoding.UTF8.GetBytes(text);
        using (var entryStream = archive.CreateEntry(name).Open()) entryStream.Write(bytes);
        manifest.Categories.Add(new BackupManifestCategory { Id = category, Title = char.ToUpperInvariant(category[0]) + category[1..] });
        manifest.Entries.Add(new BackupManifestEntry { Path = name, Size = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        using var write = archive.CreateEntry(BackupFormat.ManifestEntry).Open();
        JsonSerializer.Serialize(write, manifest);
    }

    private static void ReplaceEntry(string path, string name, string text)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        archive.GetEntry(name)!.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }
}

public sealed class BackupFormatTests
{
    [Theory]
    [InlineData("notes/notes.json", true)]
    [InlineData("drawings/La fusée 2026-12-01 21.30.00.mp4", true)]
    [InlineData("manifest.json", true)]
    [InlineData("../evil.txt", false)]
    [InlineData("notes/../../evil.txt", false)]
    [InlineData("notes/./x.json", false)]
    [InlineData("/notes/x.json", false)]
    [InlineData("C:/x.json", false)]
    [InlineData("notes\\x.json", false)]
    [InlineData("notes/x:stream.json", false)]
    [InlineData("notes/CON.json", false)]
    [InlineData("notes/lpt1", false)]
    [InlineData("notes/x.json.", false)]
    [InlineData("Notes/x.json", false)]
    [InlineData("notes/a/b/c.json", false)]
    [InlineData("notes/x\u0001.json", false)]
    [InlineData("notes/", false)]
    public void EntryNamesCannotLeaveTheirFolder(string name, bool safe) => Assert.Equal(safe, BackupFormat.IsSafeEntryName(name));

    [Theory]
    [InlineData(0, "0 octet")]
    [InlineData(900, "900 octets")]
    [InlineData(1536, "1,5 Ko")]
    [InlineData(5L * 1024 * 1024, "5 Mo")]
    [InlineData(1288490189L, "1,2 Go")]
    public void SizesReadInFrench(long bytes, string expected) => Assert.Equal(expected, DataLabels.Size(bytes).Replace('\u202F', ' ').Replace('\u00A0', ' '));

    [Theory]
    [InlineData(0, "Jusqu’à effacement")]
    [InlineData(1, "1 jour")]
    [InlineData(7, "7 jours")]
    [InlineData(30, "1 mois")]
    [InlineData(90, "3 mois")]
    [InlineData(365, "1 an")]
    public void RetentionsReadInFrench(int days, string expected) => Assert.Equal(expected, DataLabels.Retention(days));
}

public sealed class SecretFilterTests
{
    [Theory]
    [InlineData("anthropicApiKey", true)]
    [InlineData("openai_api_key", true)]
    [InlineData("account.backendToken", true)]
    [InlineData("refreshToken", true)]
    [InlineData("token", true)]
    [InlineData("amazonPollyCredentials", true)]
    [InlineData("sarvamKey", true)]
    [InlineData("customOpenAIKey", true)]
    [InlineData("smtp.password", true)]
    [InlineData("clientSecret", true)]
    [InlineData("dictation.key", false)]
    [InlineData("keyboard.dictationKey", false)]
    [InlineData("keyboard.talk", false)]
    [InlineData("answerModels.maxTokens", false)]
    [InlineData("clicky.pointer.color", false)]
    [InlineData("tokenizer", false)]
    public void RecognisesSecretNames(string name, bool secret) => Assert.Equal(secret, SecretFilter.IsSecretName(name));

    [Theory]
    [InlineData("sk-ant-api03-ABCDEFGHIJKLMNOPQRSTUVWX", true)]
    [InlineData("ma clé sk-proj-0123456789abcdefghij", true)]
    [InlineData("AIzaSyA1234567890abcdefghijklmnopqrstu", true)]
    [InlineData("ghp_0123456789abcdefghijklmnopqrstuvwxyz", true)]
    [InlineData("AKIAABCDEFGHIJKLMNOP", true)]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTYifQ.abcdefghijklmnop", true)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----", true)]
    [InlineData("Pain, lait, café", false)]
    [InlineData("https://github.com/Pleymove/PleyCompanion", false)]
    [InlineData("sk-court", false)]
    public void RecognisesSecretValues(string text, bool secret) => Assert.Equal(secret, SecretFilter.LooksLikeSecret(text));

    [Fact]
    public void LooksInsideObjects()
    {
        Assert.True(SecretFilter.ContainsSecret(JsonNode.Parse("{\"provider\":{\"apiKey\":\"abc\"}}")));
        Assert.False(SecretFilter.ContainsSecret(JsonNode.Parse("{\"provider\":{\"apiKey\":\"\"}}")));
        Assert.True(SecretFilter.ContainsSecret(JsonNode.Parse("[\"x\",\"sk-ant-0123456789abcdefghij\"]")));
        Assert.False(SecretFilter.ContainsSecret(JsonNode.Parse("{\"maxTokens\":4000}")));
    }
}

public sealed class DataLibraryLauncherTests
{
    private readonly List<DataLibrarySection> opened = [];
    private DataLibraryLauncherProvider Provider() => new(opened.Add);

    [Theory]
    [InlineData("données", "data:overview")]
    [InlineData("donnees", "data:overview")]
    [InlineData("espace disque", "data:overview")]
    [InlineData("sauvegarde", "data:backup")]
    [InlineData("backup", "data:backup")]
    [InlineData("restaurer", "data:restore")]
    [InlineData("import", "data:restore")]
    public void FindsItsCommandsByTheirWords(string text, string expected) =>
        Assert.Equal(expected, Provider().Search(new OpenClicky.Core.Launcher.LauncherQuery(text)).OrderByDescending(item => item.Score).First().Id);

    [Theory]
    [InlineData("")]
    [InlineData("do")]
    [InlineData("chrome")]
    [InlineData("calculatrice")]
    public void StaysQuietOtherwise(string text) => Assert.Empty(Provider().Search(new OpenClicky.Core.Launcher.LauncherQuery(text)));

    [Fact]
    public void OpensTheRightSection()
    {
        var provider = Provider();
        var restore = provider.Find("data:restore")!;
        restore.Primary.Run(new OpenClicky.Core.Launcher.LauncherInvocation(0, new OpenClicky.Core.Launcher.LauncherQuery("restaurer")));
        Assert.Equal([DataLibrarySection.Restore], opened);
        Assert.Null(provider.Find("data:unknown"));
    }
}
