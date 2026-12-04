using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.Tests.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyTasks;

public sealed class PleyTaskServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 4)));
    private const string BasePath = "Pley Tasks/Pley Tasks.base";
    private readonly TempVault vault = new();
    private readonly Preferences preferences = Preferences.InMemory();
    private readonly PleyTaskService service;

    public PleyTaskServiceTests()
    {
        preferences.Set(MemorySettings.VaultKey, vault.Root);
        service = new PleyTaskService(preferences, () => Now, runsInBackground: false);
    }

    public void Dispose()
    {
        service.Dispose();
        vault.Dispose();
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(vault.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private async Task<PleyTaskConnection> ConnectDefault()
    {
        var connection = await service.CreateDefaultBaseAsync();
        Assert.Equal(PleyTaskConnectionState.Connected, connection.State);
        return connection;
    }

    [Fact]
    public async Task StaysOffUntilABaseIsConnected()
    {
        await service.RefreshAsync();
        Assert.Equal(PleyTaskConnectionState.Disabled, service.Snapshot.Connection.State);
        preferences.Set(PleyTasksSettings.EnabledKey, true);
        await service.RefreshAsync();
        Assert.Equal(PleyTaskConnectionState.NoBase, service.Snapshot.Connection.State);
        var created = await service.CreateAsync(new PleyTaskDraft { Title = "Rien" });
        Assert.Equal(PleyTaskOutcome.Refused, created.Outcome);
    }

    [Fact]
    public async Task CreatesItsBaseWithoutReplacingAnExistingOne()
    {
        vault.Write(BasePath, "filters:\n  and:\n    - file.inFolder(\"Mes tâches\")\n");
        await ConnectDefault();
        Assert.StartsWith("filters:\n  and:\n    - file.inFolder(\"Mes tâches\")", Read(BasePath));
    }

    [Fact]
    public async Task CreatesItsBaseAndAWelcomeTask()
    {
        var connection = await ConnectDefault();
        Assert.Equal("Pley Tasks", connection.BaseName);
        Assert.Empty(connection.Incompatibilities);
        var welcome = Assert.Single(service.Snapshot.Tasks);
        Assert.Equal("Découvrir Pley Tasks", welcome.Title);
        Assert.Equal(new DateOnly(2026, 12, 4), welcome.Due);
        Assert.Contains(service.Snapshot.Views, view => view.Id == PleyTaskViews.BaseViewId(BasePath, "Aujourd’hui"));
        Assert.Contains(welcome.Id, service.Snapshot.ViewMembers[PleyTaskViews.BaseViewId(BasePath, "Aujourd’hui")]);
        Assert.Single(PleyTaskQueries.Run(service.Snapshot, PleyTaskQuery.ForView(PleyTaskViews.Today), Now.LocalDateTime));
    }

    [Fact]
    public async Task CreatesATaskNoteWithItsProperties()
    {
        await ConnectDefault();
        var result = await service.CreateAsync(new PleyTaskDraft
        {
            Title = "Appeler Marc : devis",
            Due = new DateOnly(2026, 12, 5),
            DueTime = new TimeOnly(14, 0),
            Priority = PleyTaskPriority.High,
            Project = "Maison",
            Tags = ["perso"],
            Recurrence = PleyTaskRecurrence.Parse("chaque semaine"),
            Description = "Demander le prix.",
        });
        Assert.True(result.Succeeded, result.Problem);
        var task = result.Task!;
        Assert.Equal("Appeler Marc devis", task.Title);
        Assert.Equal(new TimeOnly(14, 0), task.DueTime);
        var text = Read(task.Source.RelativePath);
        Assert.Contains("statut: à faire", text);
        Assert.Contains("échéance: 2026-12-05", text);
        Assert.Contains("heure: \"14:00\"", text);
        Assert.Contains("priorité: haute", text);
        Assert.Contains("récurrence: chaque semaine", text);
        Assert.EndsWith("---\nDemander le prix.\n", text);
        Assert.NotNull(result.Undo);
    }

    [Fact]
    public async Task KeepsUnknownPropertiesAndTheBodyWhenItWrites()
    {
        await ConnectDefault();
        vault.Write("Pley Tasks/Tâches/Course.md", "---\nstatut: à faire\nmon champ: [1, 2]\nnote: garde-moi # commentaire\n---\n# Liste\n\nDu texte libre.\n");
        await service.RefreshAsync();
        var task = service.Snapshot.Tasks.Single(task => task.Title == "Course");
        var result = await service.UpdateAsync(task with { Due = new DateOnly(2026, 12, 6) });
        Assert.True(result.Succeeded, result.Problem);
        var text = Read("Pley Tasks/Tâches/Course.md");
        Assert.Equal($"---\nstatut: à faire\nmon champ: [1, 2]\nnote: garde-moi # commentaire\npley-id: {task.Id}\néchéance: 2026-12-06\n---\n# Liste\n\nDu texte libre.\n", text);
        Assert.Equal(task.Id, result.Task!.Id);
    }

    [Fact]
    public async Task MergesAChangeMadeInObsidianOnAnotherField()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Fusion", Priority = PleyTaskPriority.Low })).Task!;
        // Obsidian changes the priority while PleyCompanion shows the old version.
        var path = task.Source.RelativePath;
        File.WriteAllText(Path.Combine(vault.Root, path), Read(path).Replace("priorité: basse", "priorité: urgente"));
        var result = await service.UpdateAsync(task with { Due = new DateOnly(2026, 12, 9) });
        Assert.True(result.Succeeded, result.Problem);
        Assert.Equal(PleyTaskPriority.Highest, result.Task!.Priority);
        Assert.Equal(new DateOnly(2026, 12, 9), result.Task.Due);
    }

    [Fact]
    public async Task RefusesToOverwriteTheSameFieldChangedInObsidian()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Conflit", Due = new DateOnly(2026, 12, 5) })).Task!;
        var path = task.Source.RelativePath;
        File.WriteAllText(Path.Combine(vault.Root, path), Read(path).Replace("échéance: 2026-12-05", "échéance: 2026-12-20"));
        var before = Read(path);
        var result = await service.UpdateAsync(task with { Due = new DateOnly(2026, 12, 6) });
        Assert.Equal(PleyTaskOutcome.Conflict, result.Outcome);
        Assert.Equal(["Échéance"], result.ConflictingFields);
        Assert.Equal(new DateOnly(2026, 12, 20), result.Task!.Due);
        Assert.Equal(before, Read(path));
    }

    [Fact]
    public async Task RenamesTheNoteWhenTheTitleChangesButNeverOverAnotherNote()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Ancien titre" })).Task!;
        vault.Write("Pley Tasks/Tâches/Pris.md", "autre note");
        var refused = await service.UpdateAsync(task with { Title = "Pris" });
        Assert.Equal(PleyTaskOutcome.Refused, refused.Outcome);
        var renamed = await service.UpdateAsync(task with { Title = "Nouveau titre" });
        Assert.True(renamed.Succeeded, renamed.Problem);
        Assert.Equal("Pley Tasks/Tâches/Nouveau titre.md", renamed.Task!.Source.RelativePath);
        Assert.Equal(task.Id, renamed.Task.Id);
        Assert.False(File.Exists(Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Ancien titre.md")));
    }

    [Fact]
    public async Task FindsAMovedNoteByItsIdentity()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Déplacée" })).Task!;
        Directory.CreateDirectory(Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Archive"));
        File.Move(Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Déplacée.md"), Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Archive", "Déplacée.md"));
        var result = await service.CompleteAsync(task.Id);
        Assert.True(result.Succeeded, result.Problem);
        Assert.Equal("Pley Tasks/Tâches/Archive/Déplacée.md", result.Task!.Source.RelativePath);
        Assert.Contains("statut: terminée", Read("Pley Tasks/Tâches/Archive/Déplacée.md"));
    }

    [Fact]
    public async Task GivesACopiedNoteItsOwnIdentity()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Original" })).Task!;
        File.Copy(Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Original.md"), Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Original copie.md"));
        await service.RefreshAsync();
        var ids = service.Snapshot.Tasks.Where(item => item.Title.StartsWith("Original")).Select(item => item.Id).ToList();
        Assert.Equal(2, ids.Distinct().Count());
        Assert.Contains(task.Id, ids);
        var copy = service.Snapshot.Tasks.Single(item => item.Title == "Original copie");
        var result = await service.CompleteAsync(copy.Id);
        Assert.True(result.Succeeded, result.Problem);
        Assert.Contains("statut: terminée", Read("Pley Tasks/Tâches/Original copie.md"));
        Assert.Contains("statut: à faire", Read("Pley Tasks/Tâches/Original.md"));
    }

    [Fact]
    public async Task MovesARepeatingNoteTaskToItsNextOccurrence()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Arroser", Due = new DateOnly(2026, 12, 4), Recurrence = PleyTaskRecurrence.Parse("every week") })).Task!;
        var result = await service.CompleteAsync(task.Id);
        Assert.True(result.Succeeded, result.Problem);
        Assert.Equal(PleyTaskStatus.Todo, result.Task!.Status);
        Assert.Equal(new DateOnly(2026, 12, 11), result.Task.Due);
        Assert.Equal(new DateOnly(2026, 12, 4), result.Task.Completed);
        Assert.Equal(task.Id, result.NextOccurrence!.Id);
        var undone = await service.UndoAsync(result.Undo!);
        Assert.True(undone.Succeeded, undone.Problem);
        Assert.Equal(new DateOnly(2026, 12, 4), service.Snapshot.Find(task.Id)!.Due);
        Assert.Null(service.Snapshot.Find(task.Id)!.Completed);
    }

    [Fact]
    public async Task DeletesToTheVaultsTrashAndRestores()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Jetable" })).Task!;
        var deleted = await service.DeleteAsync(task.Id, task.Version);
        Assert.True(deleted.Succeeded, deleted.Problem);
        Assert.Null(service.Snapshot.Find(task.Id));
        Assert.True(File.Exists(Path.Combine(vault.Root, ".trash", "Jetable.md")));
        var restored = await service.UndoAsync(deleted.Undo!);
        Assert.True(restored.Succeeded, restored.Problem);
        Assert.NotNull(service.Snapshot.Find(task.Id));
        Assert.True(File.Exists(Path.Combine(vault.Root, "Pley Tasks", "Tâches", "Jetable.md")));
    }

    [Fact]
    public async Task DoesNotDeleteATaskChangedInObsidianSinceItWasShown()
    {
        await ConnectDefault();
        var task = (await service.CreateAsync(new PleyTaskDraft { Title = "Changée" })).Task!;
        var path = task.Source.RelativePath;
        File.WriteAllText(Path.Combine(vault.Root, path), Read(path).Replace("statut: à faire", "statut: en cours"));
        var result = await service.DeleteAsync(task.Id, task.Version);
        Assert.Equal(PleyTaskOutcome.Conflict, result.Outcome);
        Assert.Equal(["Statut"], result.ConflictingFields);
        Assert.True(File.Exists(Path.Combine(vault.Root, path)));
        Assert.Equal(PleyTaskOutcome.Conflict, (await service.DeleteAsync(task.Id, "version-inconnue")).Outcome);
    }

    [Fact]
    public async Task UndoesACreationAndAnEdit()
    {
        await ConnectDefault();
        var created = await service.CreateAsync(new PleyTaskDraft { Title = "Annulable" });
        var edited = await service.UpdateAsync(created.Task! with { Priority = PleyTaskPriority.High });
        var back = await service.UndoAsync(edited.Undo!);
        Assert.True(back.Succeeded, back.Problem);
        Assert.Equal(PleyTaskPriority.Normal, service.Snapshot.Find(created.Task!.Id)!.Priority);
        var gone = await service.UndoAsync(created.Undo!);
        Assert.True(gone.Succeeded, gone.Problem);
        Assert.Null(service.Snapshot.Find(created.Task.Id));
    }

    [Fact]
    public async Task NeverReadsPrivateNotesOrHiddenFolders()
    {
        await ConnectDefault();
        vault.Write("Pley Tasks/Tâches/Secret.md", "---\nstatut: à faire\nprivate: true\n---\n");
        vault.Write("Pley Tasks/Tâches/Tag.md", "---\nstatut: à faire\n---\nNote #prive\n- [ ] case cachée\n");
        vault.Write("Pley Tasks/.cache/Cachée.md", "- [ ] cachée\n");
        await service.RefreshAsync();
        Assert.DoesNotContain(service.Snapshot.Tasks, task => task.Title is "Secret" or "Tag" or "case cachée" or "cachée");
    }

    [Fact]
    public async Task ReadsCheckboxesAsSubtasksAndKeepsTheirLines()
    {
        await ConnectDefault();
        vault.Write("Pley Tasks/Tâches/Projet.md", "---\nstatut: en cours\nprojet: Maison\n---\nPlan.\n\n- [ ] Acheter la peinture #brico 📅 2026-12-06\n    - [ ] Choisir la couleur\n- [x] Mesurer ✅ 2026-12-01\n\n```\n- [ ] dans du code\n```\n");
        await service.RefreshAsync();
        var parent = service.Snapshot.Tasks.Single(task => task.Title == "Projet");
        Assert.Equal("Plan.", parent.Description);
        var paint = service.Snapshot.Tasks.Single(task => task.Title == "Acheter la peinture");
        Assert.Equal(parent.Id, paint.ParentId);
        Assert.Equal("Maison", paint.Project);
        Assert.Equal(["brico"], paint.Tags);
        var color = service.Snapshot.Tasks.Single(task => task.Title == "Choisir la couleur");
        Assert.Equal(paint.Id, color.ParentId);
        Assert.DoesNotContain(service.Snapshot.Tasks, task => task.Title == "dans du code");

        var result = await service.UpdateAsync(paint with { Due = new DateOnly(2026, 12, 7), Priority = PleyTaskPriority.High });
        Assert.True(result.Succeeded, result.Problem);
        Assert.Equal(paint.Id, result.Task!.Id);
        var text = Read("Pley Tasks/Tâches/Projet.md");
        Assert.Contains($"- [ ] Acheter la peinture #brico ⏫ 📅 2026-12-07 ^pley-{paint.Id[1..]}\n    - [ ] Choisir la couleur\n- [x] Mesurer ✅ 2026-12-01", text);

        var sub = await service.CreateAsync(new PleyTaskDraft { Title = "Acheter les rouleaux", ParentId = paint.Id });
        Assert.True(sub.Succeeded, sub.Problem);
        Assert.Equal(paint.Id, sub.Task!.ParentId);
        Assert.Contains("    - [ ] Choisir la couleur\n    - [ ] Acheter les rouleaux ➕ 2026-12-04 ^pley-", Read("Pley Tasks/Tâches/Projet.md"));
    }

    [Fact]
    public async Task CompletesARepeatingCheckboxAsObsidianTasksDoes()
    {
        await ConnectDefault();
        vault.Write("Pley Tasks/Courses.md", "- [ ] Sortir les poubelles 🔁 every week 📅 2026-12-04\n");
        await service.RefreshAsync();
        var task = service.Snapshot.Tasks.Single(item => item.Title == "Sortir les poubelles");
        var result = await service.CompleteAsync(task.Id);
        Assert.True(result.Succeeded, result.Problem);
        var lines = Read("Pley Tasks/Courses.md").Split('\n');
        Assert.StartsWith("- [ ] Sortir les poubelles 🔁 every week 📅 2026-12-11 ^pley-", lines[0]);
        Assert.Equal($"- [x] Sortir les poubelles 🔁 every week 📅 2026-12-04 ✅ 2026-12-04 ^pley-{task.Id[1..]}", lines[1]);
        Assert.Equal(new DateOnly(2026, 12, 11), result.NextOccurrence!.Due);

        var undone = await service.UndoAsync(result.Undo!);
        Assert.True(undone.Succeeded, undone.Problem);
        Assert.Equal($"- [ ] Sortir les poubelles 🔁 every week 📅 2026-12-04 ^pley-{task.Id[1..]}\n", Read("Pley Tasks/Courses.md"));
    }

    [Fact]
    public async Task KeepsANextOccurrenceChangedInObsidianWhenTheCompletionIsUndone()
    {
        await ConnectDefault();
        vault.Write("Pley Tasks/Courses.md", "- [ ] Sortir les poubelles 🔁 every week 📅 2026-12-04\n");
        await service.RefreshAsync();
        var task = service.Snapshot.Tasks.Single(item => item.Title == "Sortir les poubelles");
        var result = await service.CompleteAsync(task.Id);
        Assert.True(result.Succeeded, result.Problem);

        // In Obsidian, the next occurrence gets a new date and a sub-task.
        var path = "Pley Tasks/Courses.md";
        var edited = Read(path).Replace("📅 2026-12-11", "📅 2026-12-12");
        var lines = edited.Split('\n').ToList();
        lines.Insert(1, "    - [ ] Sortir aussi le verre");
        File.WriteAllText(Path.Combine(vault.Root, path), string.Join('\n', lines));
        var before = Read(path);

        var undone = await service.UndoAsync(result.Undo!);
        Assert.Equal(PleyTaskOutcome.Conflict, undone.Outcome);
        Assert.Equal(before, Read(path));
    }

    [Fact]
    public async Task ChangesOnlyTheCopyOfACopiedLine()
    {
        await ConnectDefault();
        var path = "Pley Tasks/Liste.md";
        vault.Write(path, "---\ntype: liste\n---\n- [ ] Appeler le garage ^pley-a1b2c3d4e5\n- [ ] Appeler le garage (copie) ^pley-a1b2c3d4e5\n- [ ] Autre\n");
        await service.RefreshAsync();
        var original = service.Snapshot.Tasks.Single(item => item.Title == "Appeler le garage");
        var copy = service.Snapshot.Tasks.Single(item => item.Title == "Appeler le garage (copie)");
        Assert.Equal("ca1b2c3d4e5", original.Id);
        Assert.StartsWith("ca1b2c3d4e5~", copy.Id);

        var done = await service.CompleteAsync(copy.Id);
        Assert.True(done.Succeeded, done.Problem);
        Assert.Contains("\n- [ ] Appeler le garage ^pley-a1b2c3d4e5\n- [x] Appeler le garage (copie) ✅ 2026-12-04 ^pley-a1b2c3d4e5\n", Read(path));

        var copyNow = service.Snapshot.Tasks.Single(item => item.Title == "Appeler le garage (copie)");
        var deleted = await service.DeleteAsync(copyNow.Id, copyNow.Version);
        Assert.True(deleted.Succeeded, deleted.Problem);
        Assert.Equal("---\ntype: liste\n---\n- [ ] Appeler le garage ^pley-a1b2c3d4e5\n- [ ] Autre\n", Read(path));
    }

    [Fact]
    public async Task SeesAParentChangedInObsidianAsAConflict()
    {
        await ConnectDefault();
        foreach (var name in new[] { "Projet A", "Projet B", "Projet C" }) vault.Write($"Pley Tasks/Tâches/{name}.md", "---\nstatut: à faire\n---\n");
        vault.Write("Pley Tasks/Tâches/Étape.md", "---\nstatut: à faire\nparent: \"[[Projet A]]\"\n---\n");
        await service.RefreshAsync();
        var a = service.Snapshot.Tasks.Single(item => item.Title == "Projet A");
        var b = service.Snapshot.Tasks.Single(item => item.Title == "Projet B");
        var c = service.Snapshot.Tasks.Single(item => item.Title == "Projet C");
        var child = service.Snapshot.Tasks.Single(item => item.Title == "Étape");
        Assert.Equal(a.Id, child.ParentId);

        // Obsidian moves the task under B while PleyCompanion still shows it under A.
        var path = child.Source.RelativePath;
        Assert.Contains("[[Projet A]]", Read(path));
        File.WriteAllText(Path.Combine(vault.Root, path), Read(path).Replace("[[Projet A]]", "[[Projet B]]"));
        var before = Read(path);

        var result = await service.UpdateAsync(child with { ParentId = c.Id });
        Assert.Equal(PleyTaskOutcome.Conflict, result.Outcome);
        Assert.Equal(["Tâche parente"], result.ConflictingFields);
        Assert.Equal(b.Id, result.Task!.ParentId);
        Assert.Equal(before, Read(path));
    }

    [Fact]
    public async Task FindsAgainANoteKeptByAFilterOnItsFileDates()
    {
        preferences.Set(PleyTasksSettings.EnabledKey, true);
        vault.Write("Anciennes.base", "filters:\n  and:\n    - file.inFolder(\"Anciennes\")\n    - file.mtime < today()\n");
        vault.Write("Anciennes/Vieille.md", "---\nstatut: à faire\n---\n");
        var path = Path.Combine(vault.Root, "Anciennes", "Vieille.md");
        File.SetLastWriteTime(path, new DateTime(2026, 12, 1, 8, 0, 0));
        var connection = await service.ConnectBaseAsync("Anciennes.base", null);
        Assert.Equal(PleyTaskConnectionState.Connected, connection.State);
        var task = Assert.Single(service.Snapshot.Tasks);

        var result = await service.UpdateAsync(task with { Due = new DateOnly(2026, 12, 8) });
        Assert.True(result.Succeeded, result.Problem);
        Assert.Contains("échéance: 2026-12-08", Read("Anciennes/Vieille.md"));
    }

    [Fact]
    public async Task OnlyReadsCheckboxesWithTheChosenTag()
    {
        preferences.Set(PleyTasksSettings.CheckboxTagKey, "#task");
        await ConnectDefault();
        vault.Write("Pley Tasks/Journal.md", "- [ ] simple liste\n- [ ] vraie tâche #task\n");
        await service.RefreshAsync();
        var task = Assert.Single(service.Snapshot.Tasks, item => item.Source.Kind == PleyTaskKind.Checkbox);
        Assert.Equal("vraie tâche", task.Title);
        Assert.Empty(task.Tags);
    }

    [Fact]
    public async Task DeletesACheckboxWithItsSubtasksAndRestoresIt()
    {
        await ConnectDefault();
        const string original = "# Liste\n- [ ] Un\n  - [ ] Un bis\n- [ ] Deux\n";
        vault.Write("Pley Tasks/Liste.md", original);
        await service.RefreshAsync();
        var one = service.Snapshot.Tasks.Single(task => task.Title == "Un");
        var deleted = await service.DeleteAsync(one.Id, one.Version);
        Assert.True(deleted.Succeeded, deleted.Problem);
        Assert.Equal("# Liste\n- [ ] Deux\n", Read("Pley Tasks/Liste.md"));
        var restored = await service.UndoAsync(deleted.Undo!);
        Assert.True(restored.Succeeded, restored.Problem);
        Assert.Equal(original, Read("Pley Tasks/Liste.md"));
    }

    [Fact]
    public async Task ReadsAnExistingEnglishBaseWithItsOwnProperties()
    {
        preferences.Set(PleyTasksSettings.EnabledKey, true);
        vault.Write("Work/Tasks.base", "filters:\n  and:\n    - file.hasTag(\"task\")\nviews:\n  - type: table\n    name: Open\n    filters:\n      and:\n        - 'status != \"done\"'\n  - type: table\n    name: Linked\n    filters:\n      and:\n        - file.hasLink(this.file)\n");
        vault.Write("Work/Report.md", "---\ntags: [task]\nstatus: todo\ndue: 2026-12-03T09:30\npriority: high\n---\n");
        vault.Write("Work/Other.md", "---\nstatus: todo\n---\n");
        var bases = await service.FindBasesAsync();
        var info = Assert.Single(bases);
        Assert.True(info.IsCompatible);
        Assert.Contains(info.Views, view => view.Name == "Linked" && !view.IsInterpretable);
        var connection = await service.ConnectBaseAsync(info.RelativePath, null);
        Assert.Equal(PleyTaskConnectionState.Connected, connection.State);
        Assert.Contains(connection.Incompatibilities, line => line.Contains("Linked"));
        var task = Assert.Single(service.Snapshot.Tasks);
        Assert.Equal("Report", task.Title);
        Assert.Equal(new DateOnly(2026, 12, 3), task.Due);
        Assert.Equal(new TimeOnly(9, 30), task.DueTime);
        Assert.True(task.IsOverdue(Now.LocalDateTime));
        Assert.Single(PleyTaskQueries.Run(service.Snapshot, PleyTaskQuery.ForView(PleyTaskViews.BaseViewId("Work/Tasks.base", "Open")), Now.LocalDateTime));
        Assert.Empty(PleyTaskQueries.Run(service.Snapshot, PleyTaskQuery.ForView(PleyTaskViews.BaseViewId("Work/Tasks.base", "Linked")), Now.LocalDateTime));

        var done = await service.CompleteAsync(task.Id);
        Assert.True(done.Succeeded, done.Problem);
        var text = Read("Work/Report.md");
        Assert.Contains("status: done", text);
        Assert.Contains("due: 2026-12-03T09:30", text);
        Assert.Contains("completed: 2026-12-04", text);
    }

    [Fact]
    public async Task RaisesChangedWithTheIdentitiesThatChanged()
    {
        await ConnectDefault();
        var events = new List<PleyTasksChangedEventArgs>();
        service.Changed += (_, change) => events.Add(change);
        var created = await service.CreateAsync(new PleyTaskDraft { Title = "Événement" });
        var change = Assert.Single(events);
        Assert.Equal(PleyTaskChangeOrigin.Local, change.Origin);
        Assert.Contains(created.Task!.Id, change.ChangedIds);
        await service.RefreshAsync();
        Assert.Single(events);
    }
}

public sealed class PleyTaskQueryTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 15, 0, 0);

    private static PleyTask Task(string title, DateOnly? due = null, PleyTaskStatus status = PleyTaskStatus.Todo, TimeOnly? time = null, PleyTaskPriority priority = PleyTaskPriority.Normal, string? parent = null) => new()
    {
        Id = title,
        Title = title,
        Due = due,
        DueTime = time,
        Status = status,
        Priority = priority,
        ParentId = parent,
        Tags = title == "Hier" ? ["perso"] : [],
        Source = new PleyTaskSource(PleyTaskKind.Note, title + ".md"),
        Version = "v",
    };

    private static readonly PleyTaskSnapshot Snapshot = new(new PleyTaskConnection(PleyTaskConnectionState.Connected), [
        Task("Hier", new DateOnly(2026, 12, 3)),
        Task("Ce matin", new DateOnly(2026, 12, 4), time: new TimeOnly(9, 0)),
        Task("Ce soir", new DateOnly(2026, 12, 4), time: new TimeOnly(20, 0), priority: PleyTaskPriority.High),
        Task("Demain", new DateOnly(2026, 12, 5)),
        Task("Sans date"),
        Task("Faite", new DateOnly(2026, 12, 1), PleyTaskStatus.Done),
        Task("Sous-tâche", new DateOnly(2026, 12, 4), parent: "Ce soir"),
    ], PleyTaskViews.BuiltIn, DateTimeOffset.Now);

    private static IEnumerable<string> Titles(PleyTaskQuery query) => PleyTaskQueries.Run(Snapshot, query, Now).Select(task => task.Title);

    [Fact]
    public void SortsTodayWithOverdueFirst() =>
        // A task without a time is due at the end of its day.
        Assert.Equal(["Hier", "Ce matin", "Ce soir", "Sous-tâche"], Titles(PleyTaskQuery.ForView(PleyTaskViews.Today)));

    [Fact]
    public void ListsOverdueUpcomingAllAndDone()
    {
        Assert.Equal(["Hier", "Ce matin"], Titles(PleyTaskQuery.ForView(PleyTaskViews.Overdue)));
        Assert.Equal(["Demain"], Titles(PleyTaskQuery.ForView(PleyTaskViews.Upcoming)));
        Assert.Equal(6, Titles(PleyTaskQuery.ForView(PleyTaskViews.All)).Count());
        Assert.Equal(["Faite"], Titles(PleyTaskQuery.ForView(PleyTaskViews.Done)));
    }

    [Fact]
    public void FiltersSortsAndLimits()
    {
        Assert.Equal(["Hier"], Titles(new PleyTaskQuery { ViewId = PleyTaskViews.All, Tags = ["#perso"] }));
        Assert.Equal(["Ce soir"], Titles(new PleyTaskQuery { ViewId = PleyTaskViews.All, MinimumPriority = PleyTaskPriority.High }));
        Assert.Equal(["Ce matin", "Ce soir"], Titles(new PleyTaskQuery { ViewId = PleyTaskViews.All, Text = "ce", IncludeSubtasks = false }));
        Assert.Equal(["Sans date", "Demain"], Titles(new PleyTaskQuery { ViewId = PleyTaskViews.All, Sorts = [new(PleyTaskSortField.Due, Descending: true)], Limit = 2 }));
        Assert.Equal(4, PleyTaskQueries.CountRemaining(Snapshot, PleyTaskViews.Today, Now));
        Assert.Empty(Titles(PleyTaskQuery.ForView("base:inconnue#vue")));
    }
}

public sealed class InMemoryPleyTaskServiceTests
{
    [Fact]
    public async Task FollowsTheSameRules()
    {
        var now = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
        var service = new InMemoryPleyTaskService([new PleyTaskDraft { Title = "Répéter", Due = new DateOnly(2026, 12, 4), Recurrence = PleyTaskRecurrence.Parse("every day") }], () => now);
        var task = Assert.Single(service.Snapshot.Tasks);
        var stale = task;
        var done = await service.CompleteAsync(task.Id);
        Assert.Equal(new DateOnly(2026, 12, 5), done.NextOccurrence!.Due);
        Assert.Equal(PleyTaskOutcome.Conflict, (await service.UpdateAsync(stale with { Title = "Vieux" })).Outcome);
        await service.UndoAsync(done.Undo!);
        Assert.Equal(PleyTaskStatus.Todo, Assert.Single(service.Snapshot.Tasks).Status);
    }
}
