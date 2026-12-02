// The welcome tour starts on its own only on the very first launch of a new profile (0.14), never on an existing
// profile, never once finished, never in an automated run.

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Tests.Companion;

public class WelcomeTourLaunchTests
{
    [Fact]
    public void OnlyANewProfileGetsTheTourOnItsOwn()
    {
        Assert.True(FirstRunTourController.ShouldStartOnLaunch(profileIsNew: true, isFinished: false, isAutomatedRun: false));
        Assert.False(FirstRunTourController.ShouldStartOnLaunch(profileIsNew: false, isFinished: false, isAutomatedRun: false));
        Assert.False(FirstRunTourController.ShouldStartOnLaunch(profileIsNew: true, isFinished: true, isAutomatedRun: false));
        Assert.False(FirstRunTourController.ShouldStartOnLaunch(profileIsNew: true, isFinished: false, isAutomatedRun: true));
    }

    [Fact]
    public void OnlyGitHubActionsCountsAsAnAutomatedRunUnlessTheTourTestAsksForIt()
    {
        static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
            name => variables.FirstOrDefault(variable => variable.Name == name).Value;

        Assert.False(FirstRunTourController.IsAutomatedRun(Environment()));
        Assert.True(FirstRunTourController.IsAutomatedRun(Environment(("GITHUB_ACTIONS", "true"))));
        Assert.False(FirstRunTourController.IsAutomatedRun(Environment(("GITHUB_ACTIONS", "true"), ("PLEY_TEST_WELCOME_TOUR", "1"))));
        Assert.True(FirstRunTourController.IsAutomatedRun(Environment(("GITHUB_ACTIONS", "true"), ("PLEY_TEST_WELCOME_TOUR", "0"))));
        Assert.False(FirstRunTourController.IsAutomatedRun(Environment(("PLEY_TEST_WELCOME_TOUR", "1"))));
    }
}
