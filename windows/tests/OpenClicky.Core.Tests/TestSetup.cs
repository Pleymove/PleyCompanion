// Set once before any test runs: what the tests must not take from the machine's own shell.json.

using System.Runtime.CompilerServices;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Tests;

internal static class TestSetup
{
    [ModuleInitializer]
    internal static void PinTheMachineSettings()
    {
        // A user who renamed their assistant would otherwise see the prompt tests fail.
        AssistantName.Pinned = AssistantName.Default;
        GiveTheThreadPoolRoom();
    }

    /// <summary>
    /// xUnit runs the test classes in parallel, and some of them block a pool thread while they wait (a scripted server,
    /// a fake process, a synchronous read). On a CI runner with few cores the pool then ran out of free threads and a
    /// continuation as small as the one after a Task.Yield waited 10 to 15 s for the pool to add one
    /// (DrawingAnswerTests timed out that way on several windows-client runs on 3 and 4 December 2026, its log showing the
    /// whole delay between two lines of the test's own fake reply). More threads from the start remove that wait; no
    /// assertion and no time limit of any test changes. The app itself never runs thousands of tests side by side.
    /// </summary>
    private static void GiveTheThreadPoolRoom()
    {
        ThreadPool.GetMinThreads(out var workers, out var completionPorts);
        var wanted = Math.Max(workers, Math.Max(32, Environment.ProcessorCount * 8));
        ThreadPool.SetMinThreads(wanted, Math.Max(completionPorts, wanted));
    }
}
