using OpenClicky.Core.PleyTasks;
using Xunit;

namespace OpenClicky.Core.Tests.PleyTasks;

public sealed class BaseExpressionTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 10, 0, 0);

    private static BaseNoteContext Note(string path = "Tâches/Appeler.md", params (string Key, object? Value)[] properties) => new()
    {
        Properties = properties.ToDictionary(pair => pair.Key, pair => pair.Value),
        RelativePath = path,
        Tags = ["perso", "projet/maison"],
        Now = Now,
    };

    [Theory]
    [InlineData("file.inFolder(\"Tâches\")", true)]
    [InlineData("file.inFolder(\"Autre\")", false)]
    [InlineData("file.hasTag(\"projet\")", true)]
    [InlineData("file.hasTag(\"travail\", \"perso\")", true)]
    [InlineData("file.ext == \"md\"", true)]
    [InlineData("file.name == \"Appeler.md\" && file.basename == \"Appeler\"", true)]
    [InlineData("statut != \"terminée\"", true)]
    [InlineData("note.statut == \"À FAIRE\"", true)]
    [InlineData("note[\"échéance\"] <= today()", true)]
    [InlineData("note[\"échéance\"] < today()", false)]
    [InlineData("échéance > today() - \"1 week\"", true)]
    [InlineData("date(échéance) == date(\"2026-12-04\")", true)]
    [InlineData("priorite > 2", true)]
    [InlineData("!(priorite > 4) || absent", true)]
    [InlineData("absent.isEmpty() && !file.hasProperty(\"absent\")", true)]
    [InlineData("tags.contains(\"maison\")", true)]
    [InlineData("titre.lower().startsWith(\"appel\")", true)]
    [InlineData("if(statut == \"à faire\", 1, 0) == 1", true)]
    [InlineData("tags.length == 2", true)]
    public void EvaluatesWhatPleyCompanionUnderstands(string source, bool expected)
    {
        var note = Note(properties: [("statut", "à faire"), ("échéance", "2026-12-04"), ("priorite", "3"), ("tags", new List<object?> { "maison", "urgent" }), ("titre", "Appeler Marc")]);
        Assert.Equal(expected, BaseExpression.Parse(source).IsTrue(note));
    }

    [Theory]
    [InlineData("file.hasLink(this.file)")]
    [InlineData("this.file.name == \"x\"")]
    [InlineData("tags.filter(value.contains(\"a\"))")]
    [InlineData("statut = \"x\"")]
    [InlineData("random() > 0.5")]
    [InlineData("file.backlinks.length > 0")]
    public void RefusesWhatItCannotEvaluate(string source)
    {
        var error = Assert.Throws<BaseNotInterpretableException>(() => BaseExpression.Parse(source));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public void EvaluatesFormulas()
    {
        var formula = BaseExpression.Parse("priorite * 2");
        var note = new BaseNoteContext
        {
            Properties = new Dictionary<string, object?> { ["priorite"] = "3" },
            RelativePath = "a.md",
            Formulas = new Dictionary<string, BaseExpression> { ["double"] = formula },
            Now = Now,
        };
        Assert.True(BaseExpression.Parse("formula.double == 6").IsTrue(note));
    }
}

public sealed class ObsidianBaseFileTests
{
    [Fact]
    public void ReadsViewsAndListsWhatItCannotInterpret()
    {
        var text = """
            filters:
              and:
                - file.inFolder("Projets")
                - file.hasTag("tache")
            formulas:
              lien: "file.links.length"
            views:
              - type: table
                name: Ouvertes
                filters:
                  not:
                    - 'status == "done"'
                limit: 20
                sort:
                  - property: due
                    direction: ASC
              - type: map
                name: Carte
              - type: table
                name: Liées
                filters: "formula.lien > 0"
            """;
        var file = ObsidianBaseFile.Parse(text);
        Assert.True(file.IsCompatible);
        Assert.Equal(["Ouvertes", "Carte", "Liées"], file.Views.Select(view => view.Name));
        Assert.True(file.Views[0].IsInterpretable);
        Assert.Equal(20, file.Views[0].Limit);
        Assert.Equal([("due", false)], file.Views[0].Sort);
        Assert.False(file.Views[2].IsInterpretable);
        Assert.Contains(file.Incompatibilities, line => line.Contains("Formule « lien »"));
        Assert.Contains(file.Incompatibilities, line => line.Contains("« map »"));
        Assert.Contains("status", file.Properties);
        Assert.Contains("due", file.Properties);
    }

    [Fact]
    public void IsNotCompatibleWhenItsGlobalFiltersCannotBeEvaluated()
    {
        var file = ObsidianBaseFile.Parse("filters:\n  and:\n    - file.hasLink(this.file)\n");
        Assert.False(file.IsCompatible);
        Assert.NotNull(file.Problem);
    }

    [Fact]
    public void ReadsAnUnreadableFileAsAProblem() => Assert.NotNull(ObsidianBaseFile.Parse("filters: [non fermé").Problem);

    [Fact]
    public void TheBaseItCreatesIsFullyInterpretable()
    {
        var text = ObsidianBaseFile.DefaultText(PleyTasksSettings.DefaultTaskFolder, PleyTaskFieldMap.Default);
        var file = ObsidianBaseFile.Parse(text);
        Assert.True(file.IsCompatible);
        Assert.Empty(file.Incompatibilities);
        Assert.Equal(["À faire", "Aujourd’hui", "Par statut", "Terminées"], file.Views.Select(view => view.Name));
        var today = new BaseNoteContext
        {
            Properties = new Dictionary<string, object?> { ["statut"] = "à faire", ["échéance"] = "2026-12-04" },
            RelativePath = "Pley Tasks/Tâches/A.md",
            Now = new DateTime(2026, 12, 4, 9, 0, 0),
        };
        Assert.True(file.Filter!.Matches(today));
        Assert.True(file.Views[1].Filter!.Matches(today));
        Assert.False(file.Views[3].Filter!.Matches(today));
        Assert.False(file.Filter.Matches(new BaseNoteContext { Properties = new Dictionary<string, object?>(), RelativePath = "Autre/B.md" }));
    }
}
