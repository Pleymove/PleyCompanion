using OpenClicky.Core.Routines;
using Xunit;

namespace OpenClicky.Core.Tests.Routines;

public sealed class RoutineValidatorAndPlanTests
{
    [Fact]
    public void ValidRoutineHasNoErrors()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("apps.open", args: ("app", "Outlook")),
            FakeActions.Step("web.open", args: ("url", "https://exemple.fr")));
        Assert.Empty(RoutineValidator.Validate(routine, actions.Registry));
    }

    [Fact]
    public void NameAndStepsAreRequired()
    {
        var actions = new FakeActions();
        var errors = RoutineValidator.Validate(new Routine { Name = " " }, actions.Registry);
        Assert.Contains("Le nom de la routine est obligatoire.", errors);
        Assert.Contains("La routine doit contenir au moins une étape.", errors);
    }

    [Fact]
    public void StepErrorsArePrefixedByTheirNumber()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.ok"),
            FakeActions.Step("web.open", args: ("url", "ftp://exemple.fr")),
            FakeActions.Step("inconnue.action"),
            FakeActions.Step(""),
            FakeActions.Step("files.open", args: ("path", @"C:\outils\virus.exe")));
        var errors = RoutineValidator.Validate(routine, actions.Registry);
        Assert.Equal(4, errors.Count);
        Assert.StartsWith("Étape 2 : ", errors[0]);
        Assert.Contains("http", errors[0]);
        Assert.Equal("Étape 3 : Action inconnue : « inconnue.action ».", errors[1]);
        Assert.Equal("Étape 4 : aucune action choisie.", errors[2]);
        Assert.StartsWith("Étape 5 : ", errors[3]);
        Assert.Contains("programme", errors[3]);
    }

    [Fact]
    public void DisabledExtensionMakesTheStepInvalid()
    {
        var actions = new FakeActions();
        actions.Registry.SetAvailability(_ => false);
        var errors = RoutineValidator.Validate(FakeActions.Routine("Travail", FakeActions.Step("test.ok")), actions.Registry);
        Assert.Single(errors);
        Assert.StartsWith("Étape 1 : ", errors[0]);
        Assert.Contains("désactivée", errors[0]);
    }

    [Fact]
    public void AliasMustBeUniqueAmongOtherRoutinesAndNotReserved()
    {
        var actions = new FakeActions();
        var existing = FakeActions.Routine("Travail", FakeActions.Step("test.ok")) with { Alias = "tr" };
        var other = FakeActions.Routine("Autre", FakeActions.Step("test.ok")) with { Alias = "TR" };
        Assert.Contains(RoutineValidator.Validate(other, actions.Registry, [existing]), e => e.Contains("« Travail »"));
        // The same routine saved again keeps its alias.
        Assert.Empty(RoutineValidator.Validate(existing, actions.Registry, [existing]));
        Assert.Empty(RoutineValidator.Validate(other with { Alias = "au" }, actions.Registry, [existing]));
        Assert.Contains(RoutineValidator.Validate(other with { Alias = "routines" }, actions.Registry, []), e => e.Contains("réservé"));
        Assert.Contains(RoutineValidator.Validate(other with { Alias = "a b" }, actions.Registry), e => e.Contains("espace"));
    }

    [Fact]
    public void PlanDescribesEveryStep()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Réunion",
            FakeActions.Step("web.open", args: ("url", "https://visio.exemple.fr")),
            FakeActions.Step("files.open", label: "Ordre du jour", args: ("path", @"C:\Docs\ordre.pdf")),
            FakeActions.Step("test.ok", continueOnError: true)) with { Description = "Avant la réunion." };
        var plan = RoutinePlan.Build(routine, actions.Registry);

        Assert.True(plan.CanRun);
        Assert.True(plan.HasSensitiveSteps);
        Assert.Equal(1, plan.SensitiveCount);
        Assert.Equal([1, 2, 3], plan.Lines.Select(l => l.Number));
        Assert.Equal("Ouvrir https://visio.exemple.fr", plan.Lines[0].Description);
        Assert.Equal(@"Ouvrir un fichier : C:\Docs\ordre.pdf", plan.Lines[1].Description);
        Assert.Equal("Ordre du jour", plan.Lines[1].Label);
        Assert.True(plan.Lines[1].IsSensitive);
        Assert.False(plan.Lines[0].IsSensitive);
        Assert.True(plan.Lines[2].ContinueOnError);
        Assert.All(plan.Lines, line => Assert.True(line.IsAvailable));

        var text = plan.ToText();
        Assert.StartsWith("Avant la réunion.", text);
        Assert.Contains("1. Ouvrir https://visio.exemple.fr", text);
        Assert.Contains(@"2. Ordre du jour · Ouvrir un fichier : C:\Docs\ordre.pdf (demande une confirmation)", text);
        Assert.Contains("(continue en cas d’échec)", text);
        Assert.DoesNotContain("À corriger", text);
    }

    [Fact]
    public void PlanReportsProblemsAndCannotRun()
    {
        var actions = new FakeActions();
        actions.Registry.SetAvailability(_ => false);
        var routine = FakeActions.Routine("Travail", FakeActions.Step("test.ok"), FakeActions.Step("nope"));
        var plan = RoutinePlan.Build(routine, actions.Registry);
        Assert.False(plan.CanRun);
        Assert.False(plan.HasSensitiveSteps);
        Assert.False(plan.Lines[0].IsAvailable);
        Assert.False(plan.Lines[1].IsAvailable);
        Assert.False(plan.Lines[1].IsValid);
        Assert.Equal("Action inconnue (nope)", plan.Lines[1].Description);
        Assert.Contains("À corriger avant de lancer :", plan.ToText());
        Assert.Contains("(indisponible)", plan.ToText());

        Assert.False(RoutinePlan.Build(new Routine { Name = "Vide" }, actions.Registry).CanRun);
    }

    [Fact]
    public void TemplatesUseTheSharedActionIdsAndNeedFilling()
    {
        var actions = new FakeActions();
        var known = new HashSet<string>
        {
            "apps.open", "web.open", "folders.open", "files.open", "notes.create", "clipboard.copy", "routine.wait", "pley.notice",
        };
        Assert.Equal(["Mode Travail", "Mode Création", "Préparer une réunion", "Capturer une idée", "Ouvrir une sélection"],
            RoutineTemplates.All.Select(t => t.Name));
        Assert.Equal(RoutineTemplates.All.Count, RoutineTemplates.All.Select(t => t.Id).Distinct().Count());
        foreach (var template in RoutineTemplates.All)
        {
            Assert.All(template.Steps, step => Assert.Contains(step.ActionId, known));
            var routine = template.CreateRoutine();
            Assert.Equal("", routine.Id);
            Assert.Empty(routine.CheckShape());
            Assert.NotSame(template.Steps[0].Arguments, routine.Steps[0].Arguments);
        }
        // « Capturer une idée » only needs its fixed title: valid as is. « Mode Travail » needs its applications.
        Assert.Empty(RoutineValidator.Validate(RoutineTemplates.Find("idea")!.CreateRoutine(), actions.Registry));
        Assert.NotEmpty(RoutineValidator.Validate(RoutineTemplates.Find("work")!.CreateRoutine(), actions.Registry));
        Assert.True(RoutinePlan.Build(RoutineTemplates.Find("meeting")!.CreateRoutine(), actions.Registry).HasSensitiveSteps);
        Assert.Null(RoutineTemplates.Find("nope"));
    }

    [Fact]
    public void TemplatesAreNeverSavedByThemselves()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var store = new RoutineStore(path);
        _ = RoutineTemplates.All.Select(t => t.CreateRoutine()).ToList();
        Assert.Empty(store.All);
        Assert.False(File.Exists(path));
    }
}
