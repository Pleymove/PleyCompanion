using System.Text;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Routines;
using OpenClicky.Core.Snippets;
using OpenClicky.Core.Sync;
using OpenClicky.Core.Tests.DataLibrary;
using OpenClicky.Core.Tests.Routines;
using Xunit;

namespace OpenClicky.Core.Tests.Sync;

/// <summary>One PC: a profile of stores and its Pley Sync, with its own clock.</summary>
internal sealed class SyncPc : IDisposable
{
    public SyncPc(string name, DateTimeOffset start)
    {
        Clock = start;
        Profile = new Profile();
        Profile.Preferences.Set(SyncSettings.DeviceNameKey, name);
        Engine = new SyncEngine(Profile.Preferences, () => Profile.Library.Categories.OfType<ISyncableCategory>().ToList(),
            PlainSyncKeyProtector.Instance, Path.Combine(Profile.Root, "sync"), "0.14.0-test", () => Clock)
        { Iterations = 1_000 };
    }

    public Profile Profile { get; }
    public SyncEngine Engine { get; }
    public DateTimeOffset Clock { get; set; }

    public SyncReport Sync(bool force = false)
    {
        Clock = Clock.AddMinutes(1);
        var report = Engine.SyncNow(force);
        Assert.True(report.Succeeded, report.Summary);
        return report;
    }

    public IReadOnlyList<string> NoteTitles() => Profile.Notes.Notes.Where(note => note.IsKept && note.Id != "bloc-notes").Select(note => note.Title).Order().ToList();

    public void Dispose() => Profile.Dispose();
}

public sealed class SyncEngineTests : IDisposable
{
    private const string Passphrase = "le chat dort au soleil";
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly string shared = Path.Combine(Path.GetTempPath(), $"pley-sync-{Guid.NewGuid():N}");
    private readonly SyncPc a = new("PC du bureau", Start);
    private readonly SyncPc b = new("PC portable", Start.AddSeconds(7));

    public SyncEngineTests() => Directory.CreateDirectory(shared);

    public void Dispose()
    {
        a.Dispose();
        b.Dispose();
        try { Directory.Delete(shared, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void ConnectBoth()
    {
        var created = a.Engine.Connect(shared, Passphrase);
        Assert.True(created.Succeeded, created.Problem);
        Assert.False(created.Joined);
        a.Sync();
        var joined = b.Engine.Connect(shared, Passphrase);
        Assert.True(joined.Succeeded, joined.Problem);
        Assert.True(joined.Joined);
        b.Sync();
    }

    /// <summary>Both PCs synchronise, one after the other, a few times: enough for any change to settle everywhere.</summary>
    private void Settle()
    {
        for (var round = 0; round < 3; round++)
        {
            a.Sync();
            b.Sync();
        }
    }

    [Fact]
    public void AWrongPassphraseCannotJoin()
    {
        Assert.True(a.Engine.Connect(shared, Passphrase).Succeeded);
        var refused = b.Engine.Connect(shared, "une autre phrase secrète");
        Assert.False(refused.Succeeded);
        Assert.Contains("phrase secrète", refused.Problem);
        Assert.False(b.Engine.IsConfigured);
        Assert.False(b.Engine.Connect(shared, "court").Succeeded);
    }

    [Fact]
    public void ThePcThatJoinsGetsTheNotesAndSendsItsOwn()
    {
        a.Profile.Notes.Create("Courses", "Pain, lait");
        b.Profile.Notes.Create("Idées", "Un jardin sur le toit");
        ConnectBoth();
        a.Sync();
        Assert.Equal(["Courses", "Idées"], a.NoteTitles());
        Assert.Equal(["Courses", "Idées"], b.NoteTitles());
        Assert.Equal(Directory.GetFiles(Path.Combine(shared, SyncEngine.FolderName, SyncEngine.DevicesFolderName)).Length, 2);
    }

    [Fact]
    public void ChangesAndRemovalsTravelBothWays()
    {
        var note = a.Profile.Notes.Create("Réunion", "Lundi 9 h");
        ConnectBoth();
        Assert.True(b.Profile.Notes.Edit(note.Id, "Réunion", "Mardi 10 h"));
        b.Sync();
        var report = a.Sync();
        Assert.Equal(1, report.Updated);
        Assert.Equal("Mardi 10 h", a.Profile.Notes.Find(note.Id)!.Content);

        Assert.True(a.Profile.Notes.MoveToBin(note.Id));
        a.Sync();
        Assert.Equal(1, b.Sync().Removed);
        // Removed on the other PC: in this PC's bin, not erased.
        Assert.True(b.Profile.Notes.Find(note.Id)!.IsDeleted);
        Settle();
        Assert.Empty(a.NoteTitles());
        Assert.Empty(b.NoteTitles());
    }

    [Fact]
    public void TwoChangesAtOnceKeepBothVersions()
    {
        var note = a.Profile.Notes.Create("Liste", "Pommes");
        ConnectBoth();
        a.Profile.Notes.Edit(note.Id, "Liste", "Pommes, poires");
        b.Profile.Notes.Edit(note.Id, "Liste", "Pommes, bananes");
        Settle();
        var onA = a.Profile.Notes.Notes.Where(n => n.IsKept && n.Id != "bloc-notes").Select(n => n.Title + "=" + n.Content).Order().ToList();
        var onB = b.Profile.Notes.Notes.Where(n => n.IsKept && n.Id != "bloc-notes").Select(n => n.Title + "=" + n.Content).Order().ToList();
        Assert.Equal(onA, onB);
        Assert.Equal(2, onA.Count);
        Assert.Contains(onA, line => line.StartsWith("Liste (copie en conflit)="));
        Assert.Contains(onA, line => line.EndsWith("poires"));
        Assert.Contains(onA, line => line.EndsWith("bananes"));
    }

    [Fact]
    public void AChangeWinsOverARemovalMadeAtTheSameTime()
    {
        var note = a.Profile.Notes.Create("Projet", "v1");
        ConnectBoth();
        a.Profile.Notes.MoveToBin(note.Id);
        b.Profile.Notes.Edit(note.Id, "Projet", "v2");
        // The removal is the newest, the change still wins.
        b.Clock = b.Clock.AddMinutes(-30);
        Settle();
        Assert.Equal("v2", a.Profile.Notes.Find(note.Id) is { IsDeleted: false } back ? back.Content : null);
        Assert.Equal("v2", b.Profile.Notes.Find(note.Id)!.Content);
    }

    [Fact]
    public void AChangeMadeWithAClockBehindStillTravels()
    {
        var note = a.Profile.Notes.Create("Horaires", "8 h");
        ConnectBoth();
        b.Clock = Start.AddHours(-3);
        b.Profile.Notes.Edit(note.Id, "Horaires", "9 h");
        Settle();
        Assert.Equal("9 h", a.Profile.Notes.Find(note.Id)!.Content);
    }

    [Fact]
    public void ANoteThatLooksLikeAKeyNeverLeavesThePc()
    {
        a.Profile.Notes.Create("Accès API", $"clé {Profile.AnthropicKey}");
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        Assert.Equal(["Courses"], b.NoteTitles());
        foreach (var file in Directory.GetFiles(shared, "*", SearchOption.AllDirectories))
        {
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Assert.DoesNotContain("sk-ant", text);
            // Encrypted: not even the ordinary note reads in the folder.
            Assert.DoesNotContain("Courses", text);
        }
        // Left out, never removed elsewhere either.
        Settle();
        Assert.Equal(["Accès API", "Courses"], a.NoteTitles());
    }

    [Fact]
    public void ANoteChangedSeveralTimesThenRemovedWhileThePcWasAwayIsRemovedThere()
    {
        // Revue Codex : B never touched the note, it must not come back nor be doubled.
        var note = a.Profile.Notes.Create("Brouillon", "v1");
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        a.Profile.Notes.Edit(note.Id, "Brouillon", "v2");
        a.Sync();
        a.Profile.Notes.Edit(note.Id, "Brouillon", "v3");
        a.Sync();
        a.Profile.Notes.MoveToBin(note.Id);
        a.Sync();
        var report = b.Sync();
        Assert.Equal(1, report.Removed);
        Assert.Equal(0, report.Copies);
        Settle();
        Assert.Equal(["Courses"], a.NoteTitles());
        Assert.Equal(["Courses"], b.NoteTitles());
    }

    [Fact]
    public void ANoteThatNowLooksLikeAKeyIsNeitherReplacedNorRemovedFromElsewhere()
    {
        // Revue Codex : the version kept here (with a key) must survive the other PC's change and removal.
        var note = a.Profile.Notes.Create("Accès", "à remplir");
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        var secret = $"clé {Profile.AnthropicKey}";
        Assert.True(a.Profile.Notes.Edit(note.Id, "Accès", secret));
        a.Sync();
        Assert.True(b.Profile.Notes.Edit(note.Id, "Accès", "autre texte"));
        Settle();
        Assert.Equal(secret, a.Profile.Notes.Find(note.Id)!.Content);
        Assert.Equal("autre texte", b.Profile.Notes.Find(note.Id)!.Content);

        Assert.True(b.Profile.Notes.MoveToBin(note.Id));
        Settle();
        Assert.Equal(secret, a.Profile.Notes.Find(note.Id) is { IsDeleted: false } kept ? kept.Content : null);
        foreach (var file in Directory.GetFiles(shared, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("sk-ant", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void RoutinesThatCouldNotBeReadAreNotSynchronised()
    {
        // Revue Codex : a routines file written by a newer version (or unreadable) reads as no routines.
        var file = Path.Combine(a.Profile.Root, "routines-new.json");
        File.WriteAllText(file, """{ "version": 99, "routines": [] }""");
        var tooNew = new RoutineStore(file);
        Assert.NotNull(tooNew.LoadProblem);
        Assert.False(new RoutinesDataCategory(() => tooNew, () => a.Profile.Actions, StoreThreads.Inline).CanSync);
        Assert.True(new RoutinesDataCategory(() => a.Profile.Routines, () => a.Profile.Actions, StoreThreads.Inline).CanSync);
    }

    private static Routine NewRoutine(string name) => new()
    {
        Id = Routine.NewId(), Name = name, Description = "",
        Steps = [FakeActions.Step(RoutineActionIds.WebOpen, args: ("url", "https://mail.example.com"))],
    };

    [Fact]
    public void ARoutinesFileSetAsideBringsTheRoutinesBackInsteadOfRemovingThem()
    {
        // B restarted after its routines.json was found damaged and moved aside: no routine left, the copy beside it.
        Assert.True(a.Profile.Routines.Save(NewRoutine("Travail")).Succeeded);
        Assert.True(a.Profile.Routines.Save(NewRoutine("Soirée")).Succeeded);
        ConnectBoth();
        Assert.Equal(2, b.Profile.Routines.All.Count);
        foreach (var routine in b.Profile.Routines.All.ToList()) Assert.True(b.Profile.Routines.Delete(routine.Id));
        File.WriteAllText(Path.Combine(b.Profile.Root, "routines.json.broken-20261202-100000"), "{ abîmé");

        var report = b.Sync();
        Assert.Equal(0, report.Removed);
        Assert.Equal(2, report.Added);
        Assert.Contains(report.Problems, problem => problem.Contains("abîmé"));
        Settle();
        Assert.Equal(["Soirée", "Travail"], a.Profile.Routines.All.Select(routine => routine.Name).Order());
        Assert.Equal(["Soirée", "Travail"], b.Profile.Routines.All.Select(routine => routine.Name).Order());

        // Revue Codex : a second damaged file whose copy has an older name (the clock was set back) is seen too.
        foreach (var routine in b.Profile.Routines.All.ToList()) Assert.True(b.Profile.Routines.Delete(routine.Id));
        File.WriteAllText(Path.Combine(b.Profile.Root, "routines.json.broken-20261201-080000"), "{ abîmé");
        var again = b.Sync();
        Assert.Equal(0, again.Removed);
        Assert.Equal(2, again.Added);
        Settle();
        Assert.Equal(2, a.Profile.Routines.All.Count);

        // Recovered once: a removal made afterwards travels as usual.
        Assert.True(b.Profile.Routines.Delete(b.Profile.Routines.All.Single(routine => routine.Name == "Soirée").Id));
        Settle();
        Assert.Equal(["Travail"], a.Profile.Routines.All.Select(routine => routine.Name));
    }

    [Fact]
    public void ARecoveryWaitsForAFileThatCouldNotBeReadYet()
    {
        // Revue Codex : the other PC's file, unchanged, is unreadable for a while (being downloaded) during the recovery.
        Assert.True(a.Profile.Routines.Save(NewRoutine("Travail")).Succeeded);
        Assert.True(a.Profile.Routines.Save(NewRoutine("Soirée")).Succeeded);
        ConnectBoth();
        foreach (var routine in b.Profile.Routines.All.ToList()) Assert.True(b.Profile.Routines.Delete(routine.Id));
        File.WriteAllText(Path.Combine(b.Profile.Root, "routines.json.broken-20261202-100000"), "{ abîmé");

        var bId = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(b.Profile.Root, "sync", "etat.json")))!["deviceId"]!.GetValue<string>();
        var aFile = Directory.GetFiles(Path.Combine(shared, "PleyCompanion Sync", "appareils")).Single(file => Path.GetFileNameWithoutExtension(file) != bId);
        var original = File.ReadAllBytes(aFile);
        var written = File.GetLastWriteTimeUtc(aFile);
        var damaged = original.ToArray();
        damaged[^1] ^= 0xFF;
        File.WriteAllBytes(aFile, damaged);
        File.SetLastWriteTimeUtc(aFile, written);

        var during = b.Sync();
        Assert.Equal(0, during.Removed);
        Assert.Empty(b.Profile.Routines.All);

        File.WriteAllBytes(aFile, original);
        File.SetLastWriteTimeUtc(aFile, written);
        Assert.Equal(2, b.Sync().Added);
        Settle();
        Assert.Equal(2, a.Profile.Routines.All.Count);
        Assert.Equal(2, b.Profile.Routines.All.Count);
    }

    [Fact]
    public void SnippetsAndNotesSetAsideComeBackToo()
    {
        Assert.True(a.Profile.Snippets.Add(new SnippetDraft("Signature", "Cordialement", null, "sig;")).Succeeded);
        var note = a.Profile.Notes.Create("Idées", "Une");
        ConnectBoth();
        Assert.NotNull(b.Profile.Snippets.Delete(b.Profile.Snippets.All.Single().Id));
        Assert.True(b.Profile.Notes.MoveToBin(note.Id));
        File.WriteAllText(Path.Combine(b.Profile.Root, "snippets", "snippets.illisible-20261202-100000.json"), "{");
        Directory.CreateDirectory(Path.Combine(b.Profile.Root, "Notes"));
        File.WriteAllText(Path.Combine(b.Profile.Root, "Notes", "notes.json.illisible-20261202-100000"), "{");

        Assert.Equal(0, b.Sync().Removed);
        Settle();
        Assert.Equal("Cordialement", Assert.Single(a.Profile.Snippets.All).Content);
        Assert.Equal("Cordialement", Assert.Single(b.Profile.Snippets.All).Content);
        Assert.Equal(["Idées"], a.NoteTitles());
        Assert.Equal(["Idées"], b.NoteTitles());
    }

    [Fact]
    public void ADamagedRoutinesFileIsRecognisedAfterARestart()
    {
        var file = Path.Combine(a.Profile.Root, "routines-abime.json");
        File.WriteAllText(file, "{ pas du json");
        var damaged = new RoutineStore(file);
        Assert.NotNull(damaged.BrokenFilePath);
        var category = new RoutinesDataCategory(() => damaged, () => a.Profile.Actions, StoreThreads.Inline);
        // Set aside, empty and writable: synchronised, to take the routines back.
        Assert.True(category.CanSync);
        Assert.Equal([Path.GetFileName(damaged.BrokenFilePath)!], category.SyncRecoveryMarks!);

        var restarted = new RoutineStore(file);
        Assert.Null(restarted.LoadProblem);
        Assert.Equal([Path.GetFileName(damaged.BrokenFilePath)!], new RoutinesDataCategory(() => restarted, () => a.Profile.Actions, StoreThreads.Inline).SyncRecoveryMarks!);
        Assert.Empty(new RoutinesDataCategory(() => a.Profile.Routines, () => a.Profile.Actions, StoreThreads.Inline).SyncRecoveryMarks!);
    }

    [Fact]
    public void ADamagedFileChangesNothing()
    {
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        b.Profile.Notes.Create("Nouveau", "texte");
        b.Sync();
        var file = Directory.GetFiles(Path.Combine(shared, SyncEngine.FolderName, SyncEngine.DevicesFolderName))
            .Single(path => !path.Contains(a.Engine.Devices().Single(device => device.IsThisPc).Id));
        var bytes = File.ReadAllBytes(file);
        bytes[^5] ^= 0xFF;
        File.WriteAllBytes(file, bytes);
        var report = a.Sync();
        Assert.Contains(report.Problems, problem => problem.Contains("illisible"));
        Assert.Equal(["Courses"], a.NoteTitles());
    }

    [Fact]
    public void ManyRemovalsAtOnceWaitForTheGoAhead()
    {
        for (var i = 0; i < 12; i++) a.Profile.Notes.Create($"Note {i:00}", $"texte {i}");
        ConnectBoth();
        foreach (var note in a.Profile.Notes.Notes.Where(n => n.Id != "bloc-notes").ToList()) a.Profile.Notes.MoveToBin(note.Id);
        var held = a.Sync();
        Assert.Single(held.Held);
        Assert.Equal(12, held.Held[0].Count);
        b.Sync();
        Assert.Equal(12, b.NoteTitles().Count);

        // « Récupérer » : the notes come back from the other PC.
        a.Engine.RecoverRemovals("notes");
        a.Sync();
        Assert.Equal(12, a.NoteTitles().Count);
        Assert.Empty(a.Sync().Held);
    }

    [Fact]
    public void ConfirmedRemovalsAreSent()
    {
        for (var i = 0; i < 12; i++) a.Profile.Notes.Create($"Note {i:00}", $"texte {i}");
        ConnectBoth();
        foreach (var note in a.Profile.Notes.Notes.Where(n => n.Id != "bloc-notes").ToList()) a.Profile.Notes.MoveToBin(note.Id);
        Assert.Single(a.Sync().Held);
        a.Engine.ConfirmRemovals("notes");
        a.Sync();
        b.Sync();
        Assert.Empty(b.NoteTitles());
    }

    [Fact]
    public void SnippetsLinksWordsAndRoutinesTravel()
    {
        Assert.True(a.Profile.Snippets.Add(new SnippetDraft("Signature", "Cordialement,\nPierre", ["sig"], "sig;")).Succeeded);
        Assert.True(a.Profile.Quicklinks.Add(new QuicklinkDraft("Mon dépôt", "github.com/Pleymove/PleyCompanion", "pc")).Succeeded);
        a.Profile.Words.Update(space => space.Dictionary.Add(new DictionaryTerm("PleyCompanion", ["plé compagnon"])));
        var routine = a.Profile.Routines.Save(new Routine
        {
            Id = Routine.NewId(), Name = "Mode Travail", Alias = "tr", Description = "Le matin",
            Steps = [FakeActions.Step(RoutineActionIds.WebOpen, args: ("url", "https://mail.example.com"))],
        }).Routine!;
        ConnectBoth();
        Assert.Equal("Cordialement,\nPierre", Assert.Single(b.Profile.Snippets.All).Content);
        Assert.Equal("sig;", b.Profile.Snippets.All[0].Abbreviation);
        Assert.Equal("Mon dépôt", Assert.Single(b.Profile.Quicklinks.Links).Name);
        Assert.Contains(b.Profile.Words.Space.Dictionary, term => term.Written == "PleyCompanion");
        Assert.Equal(routine.Id, Assert.Single(b.Profile.Routines.All).Id);

        // Removed on B: removed on A.
        b.Profile.Snippets.Delete(b.Profile.Snippets.All[0].Id);
        b.Profile.Words.Update(space => space.Dictionary.Clear());
        Settle();
        Assert.Empty(a.Profile.Snippets.All);
        Assert.DoesNotContain(a.Profile.Words.Space.Dictionary, term => term.Written == "PleyCompanion");
    }

    [Fact]
    public void SettingsTravelOnlyWhenChosenAndNeverTheSyncItself()
    {
        a.Profile.Preferences.Set("clicky.pointer.color", "violet");
        ConnectBoth();
        Assert.False(b.Profile.Preferences.Contains("clicky.pointer.color"));

        foreach (var pc in new[] { a, b }) pc.Profile.Preferences.Set(SyncSettings.CategoriesKey, [.. SyncSettings.DefaultCategories, "settings"]);
        Settle();
        Assert.Equal("violet", b.Profile.Preferences.GetString("clicky.pointer.color"));
        // Each PC keeps its own folder, name and choices.
        Assert.Equal("PC portable", b.Profile.Preferences.GetString(SyncSettings.DeviceNameKey));

        b.Profile.Preferences.Set("clicky.pointer.color", "bleu");
        Settle();
        Assert.Equal("bleu", a.Profile.Preferences.GetString("clicky.pointer.color"));
    }

    [Fact]
    public void StoppingRemovesThisPcFromTheFolderAndKeepsItsData()
    {
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        b.Engine.Stop();
        Assert.False(b.Engine.IsConfigured);
        Assert.Equal(["Courses"], b.NoteTitles());
        Assert.Single(Directory.GetFiles(Path.Combine(shared, SyncEngine.FolderName, SyncEngine.DevicesFolderName)));
        Assert.False(b.Engine.SyncNow().Succeeded);
        // A synchronises alone without removing anything.
        a.Sync();
        Assert.Equal(["Courses"], a.NoteTitles());
        Assert.Single(a.Engine.Devices());
    }

    [Fact]
    public void TheDevicesAreListedWithTheirNames()
    {
        ConnectBoth();
        a.Sync();
        var devices = a.Engine.Devices();
        Assert.Equal(2, devices.Count);
        Assert.Equal("PC du bureau", devices.Single(device => device.IsThisPc).Name);
        Assert.Equal("PC portable", devices.Single(device => !device.IsThisPc).Name);
    }

    [Fact]
    public void NothingIsWrittenAgainWhenNothingChanged()
    {
        a.Profile.Notes.Create("Courses", "Pain");
        ConnectBoth();
        Settle();
        var file = Path.Combine(shared, SyncEngine.FolderName, SyncEngine.DevicesFolderName, a.Engine.Devices().Single(device => device.IsThisPc).Id + SyncEngine.DeviceExtension);
        var before = File.GetLastWriteTimeUtc(file);
        var bytes = File.ReadAllBytes(file);
        var report = a.Sync();
        Assert.Equal("Tout est à jour.", report.Summary);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(before, File.GetLastWriteTimeUtc(file));
    }
}
