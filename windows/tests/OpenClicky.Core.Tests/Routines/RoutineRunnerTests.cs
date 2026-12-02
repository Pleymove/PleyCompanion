using OpenClicky.Core.Extensions;
using OpenClicky.Core.Routines;
using Xunit;

namespace OpenClicky.Core.Tests.Routines;

public sealed class RoutineRunnerTests
{
    [Fact]
    public async Task RunsEveryStepInOrderAndReports()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.ok", label: "Un"),
            FakeActions.Step("apps.open", args: ("app", "Outlook")),
            FakeActions.Step("web.open", args: ("url", "https://exemple.fr")),
            FakeActions.Step("test.ok"));
        var progress = new ListProgress<RoutineProgress>();

        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, progress, FakeActions.Accept);

        Assert.True(result.Succeeded);
        Assert.True(result.Started);
        Assert.False(result.Cancelled);
        Assert.Equal("Routine « Travail » terminée : 4 étapes sur 4.", result.Message);
        Assert.Equal(["test.ok", "apps.open", "web.open", "test.ok"], actions.Ran);
        Assert.All(result.Steps, step => Assert.Equal(RoutineStepState.Succeeded, step.State));
        Assert.Equal(4, result.SucceededCount);
        Assert.Equal(8, progress.Values.Count);
        Assert.Equal(new RoutineProgress(0, 4, "Un", RoutineStepState.Running), progress.Values[0]);
        Assert.Equal(RoutineStepState.Succeeded, progress.Values[1].State);
        Assert.Equal("Fait.", progress.Values[1].Message);
        Assert.Equal("Ouvrir https://exemple.fr", progress.Values[4].Label);
        Assert.Equal(4, progress.Values[7].Number);
    }

    [Fact]
    public async Task FailedStepStopsTheRoutine()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.ok"), FakeActions.Step("test.fail"), FakeActions.Step("test.ok"), FakeActions.Step("test.ok"));

        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept);

        Assert.False(result.Succeeded);
        Assert.False(result.Cancelled);
        Assert.Equal(["test.ok", "test.fail"], actions.Ran);
        Assert.Equal([RoutineStepState.Succeeded, RoutineStepState.Failed, RoutineStepState.Skipped, RoutineStepState.Skipped],
            result.Steps.Select(s => s.State));
        Assert.Equal("Routine « Travail » arrêtée à l’étape 2 : Impossible de faire ça.", result.Message);
    }

    [Fact]
    public async Task ThrowingActionIsAFailureNotACrash()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail", FakeActions.Step("test.throw"), FakeActions.Step("test.ok"));
        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept);
        Assert.False(result.Succeeded);
        Assert.Equal(RoutineStepState.Failed, result.Steps[0].State);
        Assert.Equal(RoutineStepState.Skipped, result.Steps[1].State);
    }

    [Fact]
    public async Task ContinueOnErrorGoesOn()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.fail", continueOnError: true), FakeActions.Step("test.ok"), FakeActions.Step("test.ok"));

        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept);

        Assert.True(result.Succeeded);
        Assert.Equal(["test.fail", "test.ok", "test.ok"], actions.Ran);
        Assert.Equal(RoutineStepState.Failed, result.Steps[0].State);
        Assert.Equal("Routine « Travail » terminée : 2 étapes sur 3, 1 en échec ignoré.", result.Message);
    }

    [Fact]
    public async Task CancellingInTheMiddleStopsBeforeTheNextStep()
    {
        var actions = new FakeActions();
        using var cancellation = new CancellationTokenSource();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.ok"), FakeActions.Step("test.ok"), FakeActions.Step("test.ok"), FakeActions.Step("test.ok"));
        // Cancel as soon as the second step has finished.
        var progress = new CallbackProgress(p =>
        {
            if (p.Index == 1 && p.State == RoutineStepState.Succeeded) cancellation.Cancel();
        });

        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, progress, FakeActions.Accept, cancellation.Token);

        Assert.True(result.Cancelled);
        Assert.False(result.Succeeded);
        Assert.Equal(2, actions.Ran.Count);
        Assert.Equal([RoutineStepState.Succeeded, RoutineStepState.Succeeded, RoutineStepState.Cancelled, RoutineStepState.Cancelled],
            result.Steps.Select(s => s.State));
        Assert.Equal("Routine « Travail » annulée : 2 étapes sur 4.", result.Message);
    }

    [Fact]
    public async Task CancellingDuringAStepMarksItCancelled()
    {
        var actions = new FakeActions { Gate = new TaskCompletionSource() };
        using var cancellation = new CancellationTokenSource();
        var routine = FakeActions.Routine("Travail", FakeActions.Step("test.ok"), FakeActions.Step("test.slow"), FakeActions.Step("test.ok"));
        var run = new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept, cancellation.Token);
        while (!actions.Ran.Contains("test.slow")) await Task.Delay(5);
        cancellation.Cancel();

        var result = await run;

        Assert.True(result.Cancelled);
        Assert.Equal([RoutineStepState.Succeeded, RoutineStepState.Cancelled, RoutineStepState.Cancelled], result.Steps.Select(s => s.State));
        Assert.Equal(["test.ok", "test.slow"], actions.Ran);
    }

    [Fact]
    public async Task SensitiveStepsAreRefusedWithoutConfirmation()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Réunion", FakeActions.Step("test.sensitive"), FakeActions.Step("test.ok"));
        var asked = new List<string>();

        var refused = await new RoutineRunner().RunAsync(routine, actions.Registry, null, (action, description) =>
        {
            asked.Add(action.Id);
            return Task.FromResult(false);
        });
        Assert.False(refused.Succeeded);
        Assert.Equal(["test.sensitive"], asked);
        Assert.Empty(actions.Ran);
        Assert.Contains("n’a pas été confirmée", refused.Steps[0].Message);
        Assert.Equal(RoutineStepState.Skipped, refused.Steps[1].State);

        var noQuestion = await new RoutineRunner().RunAsync(routine, actions.Registry, null, null!);
        Assert.False(noQuestion.Succeeded);
        Assert.Empty(actions.Ran);

        var accepted = await new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept);
        Assert.True(accepted.Succeeded);
        Assert.Equal(["test.sensitive", "test.ok"], actions.Ran);
    }

    [Fact]
    public async Task SecondLaunchWhileRunningIsRefused()
    {
        var actions = new FakeActions { Gate = new TaskCompletionSource() };
        var runner = new RoutineRunner();
        var routine = FakeActions.Routine("Travail", FakeActions.Step("test.slow"));
        var first = runner.RunAsync(routine, actions.Registry, null, FakeActions.Accept);
        while (!actions.Ran.Contains("test.slow")) await Task.Delay(5);
        Assert.True(runner.IsRunning(routine.Id));

        var second = await runner.RunAsync(routine, actions.Registry, null, FakeActions.Accept);
        Assert.False(second.Started);
        Assert.False(second.Succeeded);
        Assert.Equal("La routine « Travail » est déjà en cours.", second.Message);

        // Another routine can run meanwhile.
        var other = await runner.RunAsync(FakeActions.Routine("Autre", FakeActions.Step("test.ok")), actions.Registry, null, FakeActions.Accept);
        Assert.True(other.Succeeded);

        actions.Gate.SetResult();
        Assert.True((await first).Succeeded);
        Assert.False(runner.IsRunning(routine.Id));
        Assert.True((await runner.RunAsync(routine, actions.Registry, null, FakeActions.Accept)).Succeeded);
    }

    [Fact]
    public async Task InvalidRoutineRunsNothing()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail",
            FakeActions.Step("test.ok"), FakeActions.Step("web.open", args: ("url", "javascript:alert(1)")));

        var result = await new RoutineRunner().RunAsync(routine, actions.Registry, null, FakeActions.Accept);

        Assert.False(result.Started);
        Assert.False(result.Succeeded);
        Assert.Empty(actions.Ran);
        Assert.Empty(result.Steps);
        Assert.StartsWith("Routine « Travail » non lancée : Étape 2 : ", result.Message);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task RevalidatesAgainstTheRegistryAsItIsNow()
    {
        var actions = new FakeActions();
        var routine = FakeActions.Routine("Travail", FakeActions.Step("test.ok"));
        var runner = new RoutineRunner();
        Assert.True((await runner.RunAsync(routine, actions.Registry, null, FakeActions.Accept)).Succeeded);

        // The extension was turned off since the routine was saved.
        actions.Registry.SetAvailability(_ => false);
        var result = await runner.RunAsync(routine, actions.Registry, null, FakeActions.Accept);
        Assert.False(result.Started);
        Assert.Single(actions.Ran);
    }

    [Fact]
    public async Task ActionReportsReachTheProgress()
    {
        var actions = new FakeActions();
        actions.Registry.Register("test.other", new ActionDefinition("test.report", "Rapport", "", "", ExtensionPermission.PleyApp,
            (args, context, cancellation) =>
            {
                context.Report("Ouverture…");
                return Task.FromResult(ActionResult.Ok());
            }));
        var progress = new ListProgress<RoutineProgress>();
        await new RoutineRunner().RunAsync(FakeActions.Routine("R", FakeActions.Step("test.report")), actions.Registry, progress, FakeActions.Accept);
        Assert.Contains(progress.Values, p => p.State == RoutineStepState.Running && p.Message == "Ouverture…");
    }

    private sealed class CallbackProgress(Action<RoutineProgress> onReport) : IProgress<RoutineProgress>
    {
        public void Report(RoutineProgress value) => onReport(value);
    }
}
