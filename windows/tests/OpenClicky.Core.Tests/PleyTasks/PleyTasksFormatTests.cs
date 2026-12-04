using OpenClicky.Core.PleyTasks;
using Xunit;

namespace OpenClicky.Core.Tests.PleyTasks;

public sealed class MiniYamlTests
{
    [Fact]
    public void ReadsTheShapeOfABaseFile()
    {
        var yaml = """
            filters:
              and:
                - file.inFolder("Tâches")
                - 'statut != "terminée"'
            formulas:
              jours: "today() - date(échéance)"
            views:
              - type: table
                name: À faire
                order: [file.name, statut, "note.échéance"]
                sort:
                  - property: note.échéance
                    direction: DESC
              - type: cards
                name: Cartes
                limit: 10
            """;
        var root = Assert.IsType<Dictionary<string, object?>>(MiniYaml.Parse(yaml));
        var filters = Assert.IsType<Dictionary<string, object?>>(root["filters"]);
        var and = Assert.IsType<List<object?>>(filters["and"]);
        Assert.Equal("file.inFolder(\"Tâches\")", and[0]);
        Assert.Equal("statut != \"terminée\"", and[1]);
        var views = Assert.IsType<List<object?>>(root["views"]);
        var first = Assert.IsType<Dictionary<string, object?>>(views[0]);
        Assert.Equal("À faire", first["name"]);
        Assert.Equal(new object?[] { "file.name", "statut", "note.échéance" }, Assert.IsType<List<object?>>(first["order"]));
        var sort = Assert.IsType<Dictionary<string, object?>>(Assert.IsType<List<object?>>(first["sort"])[0]);
        Assert.Equal("DESC", sort["direction"]);
        Assert.Equal("10", Assert.IsType<Dictionary<string, object?>>(views[1])["limit"]);
    }

    [Fact]
    public void ReadsListsAtTheKeysIndentAndQuotedText()
    {
        var root = Assert.IsType<Dictionary<string, object?>>(MiniYaml.Parse("tags:\n- a\n- \"b: c\"\nvide:\ntitre: 'l''été' # commentaire\n"));
        Assert.Equal(new object?[] { "a", "b: c" }, Assert.IsType<List<object?>>(root["tags"]));
        Assert.Null(root["vide"]);
        Assert.Equal("l'été", root["titre"]);
    }

    [Theory]
    [InlineData("14:00")]
    [InlineData("true")]
    [InlineData("a: b")]
    [InlineData("#tag")]
    [InlineData("- tiret")]
    [InlineData("guillemet \" dedans")]
    public void QuotesWhatYamlWouldReadOtherwise(string value)
    {
        var quoted = MiniYaml.Quote(value);
        Assert.StartsWith("\"", quoted);
        var root = Assert.IsType<Dictionary<string, object?>>(MiniYaml.Parse($"cle: {quoted}"));
        Assert.Equal(value, root["cle"]);
    }

    [Fact]
    public void RefusesTabIndentation() => Assert.Throws<MiniYamlException>(() => MiniYaml.Parse("a:\n\t- b"));

    [Theory]
    [InlineData("tags: [perso}")]
    [InlineData("a: {b: 1]")]
    [InlineData("a: [x, {y: 2]]")]
    [InlineData("a: {b: [1}}")]
    public void RefusesAMismatchedCloserInsteadOfLoopingForever(string yaml) =>
        Assert.Throws<MiniYamlException>(() => MiniYaml.Parse(yaml));
}

public sealed class MarkdownNoteTests
{
    [Fact]
    public void ChangesOnlyThePropertiesItSets()
    {
        var text = "---\r\nstatut: à faire\r\nauteur: Marie # gardé\r\ntags:\r\n  - maison\r\nchamp inconnu: { a: 1 }\r\n---\r\nCorps de la note.\r\n";
        var note = MarkdownNote.Parse(text);
        note.Set("statut", "terminée");
        note.Set("échéance", "2026-12-05");
        var written = note.ToText();
        Assert.Contains("statut: terminée\r\n", written);
        Assert.Contains("auteur: Marie # gardé\r\n", written);
        Assert.Contains("champ inconnu: { a: 1 }\r\n", written);
        Assert.Contains("tags:\r\n  - maison\r\n", written);
        Assert.Contains("échéance: 2026-12-05\r\n---\r\nCorps de la note.\r\n", written);
        Assert.DoesNotContain("\n\n", written.Replace("\r\n", "\n"));
    }

    [Fact]
    public void KeepsTheKeyAsWrittenAndTheByteOrderMark()
    {
        var note = MarkdownNote.Parse("\uFEFF---\nStatut: todo\n---\nx");
        note.Set("statut", "done");
        Assert.Equal("\uFEFF---\nStatut: done\n---\nx", note.ToText());
    }

    [Fact]
    public void ReplacesAListAndRemovesAProperty()
    {
        var note = MarkdownNote.Parse("---\ntags:\n- a\n- b\nheure: \"14:00\"\nautre: 1\n---\n");
        note.SetList("tags", ["c"]);
        note.Remove("heure");
        Assert.Equal("---\ntags:\n  - c\nautre: 1\n---\n", note.ToText());
        Assert.Equal(["c"], MarkdownNote.AsList(note.Property("tags")!.Value));
    }

    [Fact]
    public void CreatesAFrontMatterWhenTheNoteHasNone()
    {
        var note = MarkdownNote.Parse("Juste du texte.\n");
        note.Set("statut", "à faire");
        Assert.Equal("---\nstatut: à faire\n---\nJuste du texte.\n", note.ToText());
    }

    [Fact]
    public void ListsAnUnreadablePropertyWithoutLosingIt()
    {
        var note = MarkdownNote.Parse("---\nbon: 1\nmauvais: [non fermé\n---\n");
        var properties = note.Properties();
        Assert.True(properties[0].IsReadable);
        Assert.False(properties[1].IsReadable);
        note.Set("bon", "2");
        Assert.Contains("mauvais: [non fermé", note.ToText());
    }
}

public sealed class CheckboxCodecTests
{
    [Fact]
    public void ReadsTheObsidianTasksFields()
    {
        var line = CheckboxCodec.Parse("  - [/] Rédiger le devis #client ⏫ 🔁 every week on Monday ➕ 2026-12-01 📅 2026-12-05 ⏰ 2026-12-05 08:30 ^abc")!;
        Assert.Equal("  ", line.Indent);
        Assert.Equal('/', line.StatusMark);
        Assert.Equal("Rédiger le devis #client", line.Description);
        Assert.Equal("abc", line.BlockId);
        Assert.Equal("2026-12-05", line.Field(CheckboxCodec.Due));
        Assert.Equal("every week on Monday", line.Field(CheckboxCodec.Recurrence));
        Assert.Equal("2026-12-05 08:30", line.Field(CheckboxCodec.Reminder));
        var task = CheckboxCodec.Read(line, "c1", "Notes/Travail.md", 3, null, "Travail", "", "v", null);
        Assert.Equal("Rédiger le devis", task.Title);
        Assert.Equal(["client"], task.Tags);
        Assert.Equal(PleyTaskStatus.InProgress, task.Status);
        Assert.Equal(PleyTaskPriority.High, task.Priority);
        Assert.Equal(new DateOnly(2026, 12, 5), task.Due);
        Assert.Equal([DayOfWeek.Monday], task.Recurrence!.Days);
        Assert.Equal(new DateTime(2026, 12, 5, 8, 30, 0), task.Reminder!.Value.DateTime);
    }

    [Fact]
    public void WritesBackAnUnchangedLineAsIs()
    {
        const string text = "- [ ] Appeler Marc 🔼 📅 2026-12-05 ^pley-1234567890";
        Assert.Equal(text, CheckboxCodec.Parse(text)!.ToText());
    }

    [Fact]
    public void KeepsTextBetweenFieldsInTheDescription()
    {
        var line = CheckboxCodec.Parse("- [ ] Tâche 📅 2026-01-01 suite ⏳ 2026-01-02")!;
        Assert.Equal("Tâche 📅 2026-01-01 suite", line.Description);
        Assert.Equal("2026-01-02", line.Field(CheckboxCodec.Scheduled));
        Assert.Null(line.Field(CheckboxCodec.Due));
    }

    [Fact]
    public void ChangesOnlyTheChangedFields()
    {
        var line = CheckboxCodec.Parse("- [ ] Payer #maison 🆔 abc ⛔ def 📅 2026-12-05")!;
        var before = CheckboxCodec.Read(line, "c", "a.md", 1, null, null, "", "v", null);
        var after = before with { Due = new DateOnly(2026, 12, 6), Priority = PleyTaskPriority.Highest, Status = PleyTaskStatus.Done, Completed = new DateOnly(2026, 12, 4) };
        CheckboxCodec.Apply(line, after, PleyTaskFields.Changed(before, after), null);
        Assert.Equal("- [x] Payer #maison 🆔 abc ⛔ def 🔺 📅 2026-12-06 ✅ 2026-12-04", line.ToText());
    }

    [Fact]
    public void IgnoresTheVariationSelectorAndNonBreakingSpaces()
    {
        var line = CheckboxCodec.Parse("- [ ] Urgent\u00A0⏫\uFE0F 📅 2026-12-05")!;
        Assert.True(line.HasField(CheckboxCodec.High));
    }

    [Theory]
    [InlineData("Texte simple")]
    [InlineData("- liste sans case")]
    [InlineData("-[ ] collé")]
    public void IsNotACheckbox(string text) => Assert.Null(CheckboxCodec.Parse(text));
}

public sealed class PleyTaskRecurrenceTests
{
    [Theory]
    [InlineData("every day", PleyTaskFrequency.Daily, 1)]
    [InlineData("every 3 days", PleyTaskFrequency.Daily, 3)]
    [InlineData("chaque semaine", PleyTaskFrequency.Weekly, 1)]
    [InlineData("toutes les 2 semaines", PleyTaskFrequency.Weekly, 2)]
    [InlineData("tous les mois", PleyTaskFrequency.Monthly, 1)]
    [InlineData("Chaque année", PleyTaskFrequency.Yearly, 1)]
    [InlineData("every 2 years", PleyTaskFrequency.Yearly, 2)]
    public void ReadsFrenchAndEnglish(string text, PleyTaskFrequency frequency, int interval)
    {
        var rule = PleyTaskRecurrence.Parse(text)!;
        Assert.True(rule.IsUnderstood);
        Assert.Equal(frequency, rule.Frequency);
        Assert.Equal(interval, rule.Interval);
        Assert.Equal(text, rule.Text);
    }

    [Fact]
    public void ReadsDaysAndWhenDone()
    {
        var rule = PleyTaskRecurrence.Parse("chaque lundi et jeudi quand terminée")!;
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Thursday], rule.Days);
        Assert.True(rule.WhenDone);
        Assert.Equal("every week on Monday, Thursday when done", rule.ToTasksText());
        Assert.Equal("Chaque semaine, lundi et jeudi, à partir de la fin", rule.ToFrench());
        Assert.Equal(rule.Days, PleyTaskRecurrence.Parse(rule.ToFrench())!.Days);
    }

    [Fact]
    public void KeepsARuleItCannotRead()
    {
        var rule = PleyTaskRecurrence.Parse("every 2nd Tuesday of the month")!;
        Assert.False(rule.IsUnderstood);
        Assert.Equal("every 2nd Tuesday of the month", rule.ToTasksText());
        Assert.Null(rule.Next(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void FindsTheNextOccurrence()
    {
        var thursday = new DateOnly(2026, 12, 3);
        Assert.Equal(new DateOnly(2026, 12, 7), PleyTaskRecurrence.Parse("every week on Monday, Thursday")!.Next(thursday, thursday));
        Assert.Equal(new DateOnly(2026, 12, 10), PleyTaskRecurrence.Parse("every week")!.Next(thursday, new DateOnly(2026, 12, 5)));
        Assert.Equal(new DateOnly(2026, 12, 12), PleyTaskRecurrence.Parse("every week when done")!.Next(thursday, new DateOnly(2026, 12, 5)));
        Assert.Equal(new DateOnly(2027, 2, 28), PleyTaskRecurrence.Parse("every month")!.Next(new DateOnly(2027, 1, 31), new DateOnly(2027, 1, 31)));
        Assert.Equal(new DateOnly(2026, 12, 17), PleyTaskRecurrence.Parse("toutes les 2 semaines le jeudi")!.Next(thursday, thursday));
    }
}

public sealed class PleyTaskFieldMapTests
{
    [Theory]
    [InlineData("done", PleyTaskStatus.Done)]
    [InlineData("Terminée", PleyTaskStatus.Done)]
    [InlineData("in-progress", PleyTaskStatus.InProgress)]
    [InlineData("en cours", PleyTaskStatus.InProgress)]
    [InlineData("", PleyTaskStatus.Todo)]
    [InlineData("annulée", PleyTaskStatus.Cancelled)]
    public void ReadsStatusWords(string word, PleyTaskStatus status) => Assert.Equal(status, PleyTaskValues.ReadStatus(word));

    [Fact]
    public void LeavesAnUnknownStatusWordUnknown() => Assert.Null(PleyTaskValues.ReadStatus("en attente du client"));

    [Fact]
    public void WritesInTheFilesLanguage()
    {
        Assert.Equal("done", PleyTaskValues.WriteStatus(PleyTaskStatus.Done, "todo"));
        Assert.Equal("terminée", PleyTaskValues.WriteStatus(PleyTaskStatus.Done, "à faire"));
        Assert.Equal("Completed", PleyTaskValues.WriteStatus(PleyTaskStatus.Done, "Completed"));
        Assert.Equal("high", PleyTaskValues.WritePriority(PleyTaskPriority.High, "low"));
        Assert.Equal("haute", PleyTaskValues.WritePriority(PleyTaskPriority.High, null));
    }

    [Fact]
    public void GuessesTheMappingOfAnEnglishBase()
    {
        var map = PleyTaskFieldMap.Guess(["status", "due", "priority", "project", "done"]);
        Assert.Equal("status", map.Status);
        Assert.Equal("due", map.Due);
        Assert.Equal("done", map.DoneCheckbox);
        Assert.Null(map.DueTime);
    }
}
