// --pley-smoke-update <report> [--retry] [--apply] [--channel stable|beta]: the updater the settings panel drives, run
// headless by the update test (windows/scripts/test-update.ps1) on an installed build. It checks the
// feed (in an update test build, PLEY_UPDATE_FEED names the test feed on this PC), downloads with progress, retries once when
// asked, and with --apply hands the package to Velopack, which quits, applies and restarts the app.
// --channel picks the update channel (stable when absent). Each step is a line of the report. Exit codes: 0 ready (or applying), 10 up to date, 20 check
// failed, 30 download failed (network), 31 package invalid, 32 download failed (other).

using System.IO;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Updates;

namespace OpenClicky.Windows.Companion;

internal static class UpdateSmoke
{
    public const string Flag = "--pley-smoke-update";

    public static int Run(string reportPath, bool retry, bool apply, UpdateChannel channel = UpdateChannel.Stable)
    {
        var lines = new List<string>();
        void Report(string line)
        {
            lines.Add(line);
            AppLog.Write($"update smoke: {line}");
            File.WriteAllLines(reportPath, lines);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
        var engine = new VelopackUpdateEngine(requestExit: () =>
        {
            Report("apply: Velopack updater started, the app quits now");
            Environment.Exit(0);
        }, silentApply: true);
        var controller = new UpdateController(engine, Preferences.InMemory());
        controller.Channel = channel;
        Report($"installed: {controller.CurrentVersion}");
        Report($"channel: {UpdateChannels.Name(controller.Channel)}");
        Report($"build: {(VelopackUpdateEngine.IsUpdateTestBuild ? "update test build (reads PLEY_UPDATE_FEED)" : "public build (GitHub releases only)")}");
        Report($"feed: {engine.FeedDescription}");
        if (!controller.IsConfigured)
        {
            Report("result: not installed by Velopack");
            return 2;
        }
        var percents = new List<int>();
        controller.PropertyChanged += (_, _) =>
        {
            if (controller.Status is { Stage: UpdateStage.Downloading, Percent: var percent } && (percents.Count == 0 || percents[^1] != percent)) percents.Add(percent);
        };

        controller.CheckAsync(automatic: false).GetAwaiter().GetResult();
        var status = controller.Status;
        if (status.Stage == UpdateStage.UpToDate)
        {
            if (controller.IgnoredVersion is { } ignored) Report($"check: {ignored} ignored (a prerelease is never offered on the stable channel)");
            Report("check: up to date");
            return 10;
        }
        if (status.Stage == UpdateStage.Failed)
        {
            Report($"check: failed, {status.Failure!.Kind}: {status.Failure.Message}");
            return 20;
        }
        var release = status.Release!;
        Report($"check: {release.Version} available (full {release.FullSizeBytes} bytes, delta {release.DeltaSizeBytes} bytes)");
        Report($"notes: {UpdateText.NotesPlainText(release.NotesMarkdown).Replace('\n', ' ')}");

        if (status.Stage != UpdateStage.ReadyToInstall)
        {
            for (var attempt = 1; ; attempt++)
            {
                percents.Clear();
                if (attempt == 1) controller.DownloadAsync().GetAwaiter().GetResult();
                else controller.RetryAsync().GetAwaiter().GetResult();
                status = controller.Status;
                var progress = percents.Count == 0 ? "none" : string.Join(" ", percents.Distinct());
                if (status.Stage == UpdateStage.ReadyToInstall)
                {
                    Report($"download {attempt}: verified (progress {progress})");
                    break;
                }
                var failure = status.Failure!;
                Report($"download {attempt}: failed, {failure.Kind}: {failure.Message} (progress {progress})");
                Report($"panel: {UpdateText.Present(status, controller.CurrentVersion).Title} / {UpdateText.Present(status, controller.CurrentVersion).PrimaryLabel}");
                if (!retry || attempt >= 2)
                {
                    return failure.Kind switch { UpdateFailureKind.Network => 30, UpdateFailureKind.Integrity => 31, _ => 32 };
                }
            }
        }
        else
        {
            Report("download: already downloaded earlier");
        }

        Report($"panel: {UpdateText.Present(controller.Status, controller.CurrentVersion).Title} / {UpdateText.Present(controller.Status, controller.CurrentVersion).PrimaryLabel}");
        if (!apply) return 0;
        controller.InstallAndRestart();
        // InstallAndRestart quits through requestExit; reaching here means it failed.
        Report($"apply: failed ({controller.Status.Failure?.Message})");
        return 40;
    }
}
