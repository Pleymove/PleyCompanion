// The headless checks (OpenClickyApp.swift's launch flags), each printing to the console it was
// started from and exiting with a code:
//
//   --pley-smoke-update <report> [--retry] [--apply] [--channel stable|beta]  the in-app updater on an installed build (Companion/UpdateSmoke)
//   --openclicky-platform-smoke                    the OS layer on this PC (Platform/PlatformSmoke)
//   --openclicky-smoke-run "<text>"                gate + agent run through the openclicky CLI
//   --openclicky-smoke-transcribe <wav> [engine]   one dictation engine on a recording (moonshine, offline, parakeet, sarvam, openclicky, assemblyai)
//   --openclicky-voice-smoke <voice> [--play]      two sentences rendered in one voice (SpeechVoiceChoice raw value); --play plays them
//   --openclicky-mic-smoke <seconds> [engine]      records the microphone, prints its level, saves a WAV and transcribes it
//   --openclicky-check-source <source>             Settings' Test button for one answer source
//   --openclicky-answer-smoke                      one real question (a red square) through ClaudeAPI
//   --openclicky-reveal-smoke <file> [<file>…]     selects each file in Explorer in turn, in the window already on its folder
//   --openclicky-teacher-smoke [sketch | picture:<words> | lesson:<question>] [--shot <png>]
//                                                  draws a Teacher lesson on the cursor's screen (Plugins/Teacher/TeacherSmoke)
//   --openclicky-drawstage-smoke [program.js | reply:<file> | lesson:<question>] [--speech] [--voice] [--shot <png>]
//                                                  streams a drawing program onto the drawing stage (Plugins/DrawStage/DrawStageSmoke)
//   --openclicky-action-smoke <tool> [<json>] [--after <seconds>]
//                                                  one fast action through the real executor, e.g. scroll {"direction":"down"}

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OpenClicky.Core.Agent;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows;

internal static class SmokeCommands
{
    public static int? TryRun(string[] args)
    {
        string? Argument(string flag, int offset = 1)
        {
            var index = Array.IndexOf(args, flag);
            return index >= 0 && index + offset < args.Length ? args[index + offset] : null;
        }

        if (Argument(Companion.UpdateSmoke.Flag) is { } updateReport)
        {
            return Companion.UpdateSmoke.Run(updateReport, retry: args.Contains("--retry"), apply: args.Contains("--apply"),
                channel: OpenClicky.Core.Updates.UpdateChannels.Parse(Argument("--channel")));
        }
        if (Argument(ScreenUnderstanding.PointingProbe.Flag) is { } pointingFolder)
        {
            return ScreenUnderstanding.PointingProbe.Run(pointingFolder);
        }
        if (Argument("--pley-smoke-clipboard") is { } clipboardReport)
        {
            return ClipboardSmoke(clipboardReport);
        }
        if (Argument("--pley-smoke-voice-fr") is { } voiceReport)
        {
            return Task.Run(() => FrenchVoiceSmokeAsync(voiceReport)).GetAwaiter().GetResult();
        }
        if (args.Contains(PlatformSmoke.Flag))
        {
            ConsoleAttachment.Attach();
            return PlatformSmoke.RunAsync(Console.Out).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-smoke-run") is { } transcript)
        {
            ConsoleAttachment.Attach();
            return Task.Run(() => SmokeRunAsync(transcript)).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-smoke-transcribe") is { } wavPath)
        {
            ConsoleAttachment.Attach();
            var engineName = Argument("--openclicky-smoke-transcribe", 2) ?? "offline";
            return Task.Run(() => TranscribeAsync(wavPath, engineName)).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-smoke-handsfree-file") is { } handsFreeWavPath)
        {
            ConsoleAttachment.Attach();
            // Optional: a volume to scale the recording by (a quiet microphone), and --as-recorded to skip raising quiet turns.
            var volume = double.TryParse(Argument("--openclicky-smoke-handsfree-file", 2), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
            return Task.Run(() => HandsFreeFileAsync(handsFreeWavPath, volume, !args.Contains("--as-recorded"))).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-voice-smoke") is { } voiceName)
        {
            ConsoleAttachment.Attach();
            var play = args.Contains("--play");
            return Task.Run(() => VoiceSmokeAsync(voiceName, play)).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-mic-smoke") is { } secondsText)
        {
            ConsoleAttachment.Attach();
            var engineName = Argument("--openclicky-mic-smoke", 2) ?? "parakeet";
            return Task.Run(() => MicSmokeAsync(double.Parse(secondsText, System.Globalization.CultureInfo.InvariantCulture), engineName)).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-check-source") is { } sourceName)
        {
            ConsoleAttachment.Attach();
            return Task.Run(() => CheckSourceAsync(sourceName)).GetAwaiter().GetResult();
        }
        if (Argument("--openclicky-reveal-smoke") is not null)
        {
            ConsoleAttachment.Attach();
            // Each file in turn, from a pool thread like a save: files in one folder share one Explorer window.
            var paths = args.SkipWhile(argument => argument != "--openclicky-reveal-smoke").Skip(1).ToList();
            return Task.Run(async () =>
            {
                var failed = 0;
                foreach (var path in paths)
                {
                    var shown = ExplorerReveal.Select(path);
                    Console.WriteLine($"smoke: reveal {Path.GetFileName(path)}: {(shown ? "shown" : "not shown")}");
                    if (!shown) failed++;
                    await Task.Delay(TimeSpan.FromSeconds(2));
                }
                return failed == 0 ? 0 : 1;
            }).GetAwaiter().GetResult();
        }
        if (args.Contains("--openclicky-answer-smoke"))
        {
            ConsoleAttachment.Attach();
            return Task.Run(AnswerSmokeAsync).GetAwaiter().GetResult();
        }
        if (args.Contains(Plugins.Teacher.TeacherSmoke.Flag)) return Plugins.Teacher.TeacherSmoke.Run(args);
        if (args.Contains(Plugins.DrawStage.DrawStageSmoke.Flag)) return Plugins.DrawStage.DrawStageSmoke.Run(args);
        if (args.Contains(Overlay.ScreenMarkerSmoke.Flag)) return Overlay.ScreenMarkerSmoke.Run();
        if (Argument("--openclicky-action-smoke") is { } toolName)
        {
            ConsoleAttachment.Attach();
            var argumentsJson = Argument("--openclicky-action-smoke", 2) ?? "{}";
            var delaySeconds = double.TryParse(Argument("--after"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var after) ? after : 0;
            return Task.Run(() => ActionSmokeAsync(toolName, argumentsJson, delaySeconds)).GetAwaiter().GetResult();
        }
        return null;
    }

    /// <summary>
    /// One fast action (open_folder, find_files, scroll, find_on_page…) through the app's runner and
    /// the real executor, after <paramref name="delaySeconds"/> (time to bring a window to the front).
    /// Prints the three texts; the console is the person's own, so file names may show there.
    /// </summary>
    private static async Task<int> ActionSmokeAsync(string toolName, string argumentsJson, double delaySeconds)
    {
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        if (delaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
        var clipboard = new Win32Clipboard();
        var executor = new DesktopActionExecutor(new FrontAppTextInserter(clipboard), new FocusedElementReader());
        var arguments = System.Text.Json.Nodes.JsonNode.Parse(argumentsJson) as System.Text.Json.Nodes.JsonObject ?? [];
        var stopwatch = Stopwatch.StartNew();
        var outcome = await Core.Actions.DesktopActionRunner.Live(executor).PerformToolCallAsync(toolName, arguments);
        if (outcome is null)
        {
            Console.WriteLine($"{toolName} is not a fast action");
            return 2;
        }
        Console.WriteLine($"outcome: {outcome.GetType().Name} in {stopwatch.ElapsedMilliseconds} ms");
        Console.WriteLine($"spoken: {outcome.SpokenSentence}");
        Console.WriteLine($"model: {outcome.ToolOutput}");
        Console.WriteLine($"log: {outcome.LogDescription}");
        return outcome.DidSomething ? 0 : 1;
    }

    private static async Task<int> SmokeRunAsync(string transcript)
    {
        var agentClient = new OpenClickyAgentClient(new ProcessRunner());
        var lane = await agentClient.ClassifyLaneAsync(transcript);
        Console.WriteLine($"smoke: lane={lane}");
        if (lane != "agent") return 0;
        try
        {
            var result = await agentClient.RunAgentAsync(transcript, null, null, milestone => Console.WriteLine($"smoke: ▸ {milestone}"));
            Console.WriteLine($"smoke: status={result.Status} thread={result.ThreadId ?? "-"}");
            Console.WriteLine($"smoke: text={result.Text}");
            Console.WriteLine($"smoke: artifacts=[{string.Join(", ", result.Artifacts)}]");
            return result.Status == "completed" ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.WriteLine($"smoke: error={error.Message}");
            return 1;
        }
    }

    /// <summary>Any audio file as 16 kHz mono float samples.</summary>
    private static float[] LoadMono16k(string path)
    {
        using var reader = new AudioFileReader(path);
        return ReadMono16k(reader);
    }

    private static float[] ReadMono16k(ISampleProvider samples)
    {
        if (samples.WaveFormat.Channels > 1) samples = new StereoToMonoSampleProvider(samples);
        if (samples.WaveFormat.SampleRate != 16_000) samples = new WdlResamplingSampleProvider(samples, 16_000);
        var all = new List<float>();
        var buffer = new float[16_000];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
        return all.ToArray();
    }

    /// <summary>A recording through standard hands-free's own detector and the on-device hearing a free account uses,
    /// the way CompanionManager.StandardHandsFree asks each turn (the Mac's --openclicky-smoke-handsfree-file).</summary>
    private static async Task<int> HandsFreeFileAsync(string wavPath, double volume, bool raisesQuietTurns)
    {
        var platform = new HeadlessPlatform();
        var provider = new OnDeviceHearingProvider(platform.OfflineSpeech);
        Console.WriteLine($"hands-free: {provider.DisplayName} on {Path.GetFileName(wavPath)} at ×{volume}, {(raisesQuietTurns ? "raising quiet turns" : "as recorded")}");
        // A quieter microphone, simulated.
        var samples = LoadMono16k(wavPath).Select(sample => (float)(sample * volume)).ToArray();
        var detector = new UtteranceDetector();
        var turns = 0;
        var heardAny = false;
        for (var offset = 0; offset + UtteranceDetector.FrameLength <= samples.Length; offset += UtteranceDetector.FrameLength)
        {
            var detected = detector.Process(samples.AsSpan(offset, UtteranceDetector.FrameLength).ToArray());
            switch (detected)
            {
                case UtteranceDetector.Event.Started:
                    Console.WriteLine($"hands-free: speech started at {offset / (double)UtteranceDetector.SampleRate:0.00} s");
                    break;
                case UtteranceDetector.Event.Discarded:
                    Console.WriteLine("hands-free: discarded (too short)");
                    break;
                case UtteranceDetector.Event.Finished finished:
                    turns++;
                    var stopwatch = Stopwatch.StartNew();
                    try
                    {
                        var gain = 1f;
                        var turnSamples = raisesQuietTurns ? UtteranceDetector.Normalized(finished.Samples, out gain) : finished.Samples;
                        var heard = await RecordedAudioTranscription.TranscribeAsync(UtteranceDetector.Pcm16(turnSamples), provider, keyterms: []);
                        heardAny |= heard.Trim().Length > 0;
                        Console.WriteLine($"hands-free: turn {turns} ({finished.Samples.Length / (double)UtteranceDetector.SampleRate:0.0} s, peak {UtteranceDetector.PeakDecibels(finished.Samples):0} dBFS, gain ×{gain:0.0}) heard \"{heard}\" in {stopwatch.Elapsed.TotalSeconds:0.0} s; sign-off {HandsFreeSignOff.IsSignOff(heard)}");
                    }
                    catch (Exception error)
                    {
                        Console.WriteLine($"hands-free: turn {turns} failed: {error.GetType().Name}: {error.Message}");
                    }
                    break;
            }
        }
        if (turns == 0) Console.WriteLine("hands-free: no turn found");
        return heardAny ? 0 : 2;
    }

    private static async Task<int> TranscribeAsync(string wavPath, string engineName)
    {
        if (DictationEngineChoices.FromRawValue(engineName) is not { } engine)
        {
            Console.WriteLine($"transcribe: unknown engine {engineName}");
            return 1;
        }
        var platform = new HeadlessPlatform();
        var settings = DictationSettings.Shared;
        if (engine == DictationEngineChoice.Parakeet && !ParakeetDictation.IsInstalled)
        {
            Console.WriteLine("transcribe: parakeet isn't downloaded; downloading it first");
            var parakeet = ParakeetDictation.Shared!;
            parakeet.Download();
            while (parakeet.State is not (ModelInstallState.InstalledState or ModelInstallState.FailedState)) await Task.Delay(500);
            if (parakeet.State is ModelInstallState.FailedState failed)
            {
                Console.WriteLine($"transcribe: download failed: {failed.Message}");
                return 1;
            }
        }
        var provider = DictationEngineResolver.MakeProvider(engine, settings, new DictationProviderFactory(platform.OfflineSpeech));
        Console.WriteLine($"transcribe: {provider.DisplayName} on {Path.GetFileName(wavPath)}");
        if (provider.UnavailableExplanation is { } explanation)
        {
            Console.WriteLine($"transcribe: unavailable: {explanation}");
            return 1;
        }
        var samples = LoadMono16k(wavPath);
        var finalWords = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();
        var session = await provider.StartStreamingSessionAsync([],
            partial => Console.WriteLine($"transcribe: … {partial}"),
            words => finalWords.TrySetResult(words),
            error => finalWords.TrySetException(error));
        const int chunk = 1_600;
        for (var offset = 0; offset < samples.Length; offset += chunk)
        {
            var slice = samples.AsSpan(offset, Math.Min(chunk, samples.Length - offset)).ToArray();
            session.AppendAudio(new AudioFrame(slice, BuddyPCM16AudioConverter.FloatToPcm16(slice), 16_000, 0.1f));
            await Task.Delay(20);
        }
        session.RequestFinalTranscript();
        var finished = await Task.WhenAny(finalWords.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        if (finished != finalWords.Task)
        {
            Console.WriteLine("transcribe: no final words after 30 s");
            session.Cancel();
            return 1;
        }
        string raw;
        try { raw = await finalWords.Task; }
        catch (Exception error)
        {
            Console.WriteLine($"transcribe: error: {error.Message}");
            return 1;
        }
        var context = new TakeFormattingContext { Style = DictationStyle.Seeded()[0], Language = settings.Language };
        Console.WriteLine($"transcribe: raw \"{raw}\" in {stopwatch.Elapsed.TotalSeconds:0.0} s");
        Console.WriteLine($"transcribe: formatted \"{TakeFormatter.FormatLocally(raw, context).Text}\"");
        return raw.Trim().Length > 0 ? 0 : 2;
    }

    // A synthetic clip exercises the installed CPU runtimes and the model downloads without opening audio devices.
    private static async Task<int> FrenchVoiceSmokeAsync(string reportPath)
    {
        var scratch = Directory.CreateTempSubdirectory("pley-voice-smoke-").FullName;
        OpenClickyPaths.OverrideRoots(scratch, scratch);
        using var report = new StreamWriter(reportPath) { AutoFlush = true };
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        var cancellationToken = deadline.Token;
        const string sentence = "Bonjour, j’ai préparé le café. Où est passée la clé ?";
        try
        {
            _ = new HeadlessPlatform();
            var kokoro = KokoroVoice.Shared!;
            var parakeet = ParakeetDictation.Shared!;
            report.WriteLine($"{RuntimeInformation.OSDescription} / {RuntimeInformation.ProcessArchitecture} / {Environment.ProcessorCount} logical CPUs");
            var timer = Stopwatch.StartNew();
            kokoro.Download();
            await WaitForModelAsync(() => kokoro.State, cancellationToken);
            report.WriteLine(FormattableString.Invariant($"Kokoro download, verification and extraction: {timer.Elapsed.TotalSeconds:F2} s"));
            timer.Restart();
            parakeet.Download();
            await WaitForModelAsync(() => parakeet.State, cancellationToken);
            report.WriteLine(FormattableString.Invariant($"Parakeet download, verification and extraction: {timer.Elapsed.TotalSeconds:F2} s"));

            for (var iteration = 1; iteration <= 4; iteration++)
            {
                timer.Restart();
                var wav = await kokoro.AudioAsync(sentence, "fr", cancellationToken);
                var ttsMilliseconds = timer.Elapsed.TotalMilliseconds;
                using var reader = new WaveFileReader(new MemoryStream(wav));
                if (iteration == 1)
                    await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "kokoro-fr.wav"), wav, cancellationToken);
                report.WriteLine(FormattableString.Invariant($"Kokoro run {iteration} complete-audio RTF: {ttsMilliseconds / 1000 / reader.TotalTime.TotalSeconds:F3}"));
                var samples = ReadMono16k(reader.ToSampleProvider());
                var pcm = BuddyPCM16AudioConverter.FloatToPcm16(samples);
                timer.Restart();
                var heard = await parakeet.TranscribeAsync(pcm, cancellationToken);
                report.WriteLine(FormattableString.Invariant(
                    $"Run {iteration}: {samples.Length / 16_000.0:F2} s audio, Kokoro {ttsMilliseconds:F0} ms, Parakeet {timer.Elapsed.TotalMilliseconds:F0} ms"));
                report.WriteLine(heard);
                if (!heard.Contains("préparé", StringComparison.OrdinalIgnoreCase) || !heard.Contains("clé", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The French recording did not produce the expected accented words.");
            }

            await kokoro.UnloadAsync();
            await parakeet.UnloadAsync();
            await VoiceModelManagerSmokeAsync(report, reportPath, sentence, cancellationToken);
            return 0;
        }
        catch (Exception error)
        {
            report.WriteLine($"Failed: {error.GetType().Name}: {error.Message}");
            return 1;
        }
        finally
        {
            OpenClickyPaths.ResetOverrides();
            try { Directory.Delete(scratch, recursive: true); }
            catch (IOException) { }
        }
    }

    private static async Task VoiceModelManagerSmokeAsync(TextWriter report, string reportPath, string phrase, CancellationToken cancellationToken)
    {
        var runtime = VoiceModelRuntime.Shared!;
        var piper = runtime.FindVoice(SpeechVoiceChoice.Piper)!;
        var ultra = runtime.FindRecognizer(VoiceModelCatalog.ParakeetUltra)!;
        var settings = new DictationSettings(Preferences.InMemory()) { LanguageCode = "fr-FR" };
        OpenClickyConfiguration.Update(shell =>
        {
            shell.Language = "fr";
            shell.KokoroSpeaker = 30;
            shell.SpeechVoice = "kokoro";
            shell.TranscriptionProvider = "parakeet";
        });

        piper.Download();
        piper.CancelDownload();
        while (piper.State.IsBusy) await Task.Delay(100, cancellationToken);
        if (piper.State != ModelInstallState.NotInstalled || piper.IsModelInstalled)
            throw new InvalidOperationException("Piper did not return to the uninstalled state after cancellation.");
        report.WriteLine("Piper download cancellation: passed.");

        foreach (var model in new DownloadableVoiceModel[] { piper, ultra })
        {
            var install = Stopwatch.StartNew();
            model.Download();
            await WaitForModelAsync(() => model.State, cancellationToken);
            report.WriteLine(FormattableString.Invariant($"{model.Info.Name} verified and installed in {install.Elapsed.TotalSeconds:F2} s."));
        }
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.Kokoro || ParakeetDictation.Current != ParakeetDictation.Shared)
            throw new InvalidOperationException("Installing models changed the active selection.");

        runtime.SelectVoice(VoiceModelCatalog.Piper);
        runtime.SelectRecognizer(VoiceModelCatalog.ParakeetUltra, settings);
        OpenClickyConfiguration.Reload();
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.Piper || ParakeetDictation.Current != ultra
            || settings.Engine != DictationEngineChoice.Parakeet || OpenClickyConfiguration.Settings.KokoroSpeaker != 30)
            throw new InvalidOperationException("The selected models did not persist or changed the Kokoro speaker.");

        var timer = Stopwatch.StartNew();
        var wav = await CloudVoiceSpeaker.AudioAsync(phrase, SpeechVoiceChoices.Current(), cancellationToken: cancellationToken);
        var generationTime = timer.Elapsed;
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "piper-fr.wav"), wav, cancellationToken);
        using var reader = new WaveFileReader(new MemoryStream(wav));
        if (reader.WaveFormat.SampleRate != 22_050 || reader.TotalTime.TotalSeconds < 1)
            throw new InvalidOperationException("Piper did not return the expected French audio.");
        var pcm = BuddyPCM16AudioConverter.FloatToPcm16(ReadMono16k(reader.ToSampleProvider()));
        report.WriteLine(FormattableString.Invariant($"Piper generated {reader.TotalTime.TotalSeconds:F2} s in {generationTime.TotalMilliseconds:F0} ms; complete-audio RTF {generationTime.TotalSeconds / reader.TotalTime.TotalSeconds:F3}."));

        IOfflineSpeechRecognizer offline = new WindowsSpeechRecognizer();
        var dictation = DictationEngineResolver.MakeProvider(settings.Engine, settings, new DictationProviderFactory(offline));
        var assistant = BuddyTranscriptionProviderFactory.MakeDefaultProvider(offline);
        foreach (var (name, provider) in new[] { ("dictation", dictation), ("assistant", assistant) })
        {
            timer.Restart();
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = await provider.StartStreamingSessionAsync([], _ => { },
                text => result.TrySetResult(text), error => result.TrySetException(error), cancellationToken);
            try
            {
                if (session is not ParakeetTranscriptionSession localSession || provider.DisplayName != ultra.Info.Name)
                    throw new InvalidOperationException($"{name} did not select the Ultra transcriber.");
                localSession.AppendPcm16(pcm);
                localSession.RequestFinalTranscript();
                var heard = await result.Task.WaitAsync(cancellationToken);
                report.WriteLine(FormattableString.Invariant($"{name} through Ultra ({timer.Elapsed.TotalMilliseconds:F0} ms): {heard}"));
                if (!heard.Contains("préparé", StringComparison.OrdinalIgnoreCase)
                    || !heard.Contains("clé", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"{name} missed the expected French words.");
            }
            finally
            {
                session.Cancel();
            }
        }

        await Speech.DictationLatencyProbe.RunAsync(ultra, dictation, pcm, report, cancellationToken);

        var pocket = runtime.FindVoice(SpeechVoiceChoice.Pocket)!;
        pocket.Download();
        await WaitForModelAsync(() => pocket.State, cancellationToken);
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.Piper || ParakeetDictation.Current != ultra)
            throw new InvalidOperationException("Pocket installation changed the user selection.");
        // Preview through the same service used by Settings, before activation.
        var preview = await pocket.AudioAsync(phrase, "fr", cancellationToken);
        using (var previewReader = new WaveFileReader(new MemoryStream(preview)))
            if (previewReader.TotalTime.TotalSeconds < 1) throw new InvalidOperationException("Pocket preview is empty.");
        runtime.SelectVoice(VoiceModelCatalog.Pocket);
        OpenClickyConfiguration.Reload();
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.Pocket || ParakeetDictation.Current != ultra)
            throw new InvalidOperationException("Pocket activation did not persist or changed Ultra.");
        timer.Restart();
        var pocketWav = await CloudVoiceSpeaker.AudioAsync(phrase, SpeechVoiceChoices.Current(), cancellationToken: cancellationToken);
        var pocketTime = timer.Elapsed;
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "pocket-estelle-fr.wav"), pocketWav, cancellationToken);
        using (var pocketReader = new WaveFileReader(new MemoryStream(pocketWav)))
        {
            report.WriteLine(FormattableString.Invariant($"Pocket assistant chunk: {pocketTime.TotalMilliseconds:F0} ms for {pocketReader.TotalTime.TotalSeconds:F2} s audio; complete-audio RTF {pocketTime.TotalSeconds / pocketReader.TotalTime.TotalSeconds:F3}."));
            if (pocketReader.WaveFormat.SampleRate != 24_000 || pocketReader.TotalTime.TotalSeconds < 1)
                throw new InvalidOperationException("Pocket assistant audio is invalid.");
        }
        using (var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            interrupted.CancelAfter(50);
            try
            {
                await pocket.AudioAsync(string.Join(" ", Enumerable.Repeat(phrase, 20)), "fr", interrupted.Token);
                throw new InvalidOperationException("Pocket generation was not cancelled.");
            }
            catch (OperationCanceledException) when (interrupted.IsCancellationRequested) { }
        }
        await Speech.VoiceLatencyProbe.RunAsync((PocketVoice)pocket, report, Path.GetDirectoryName(Path.GetFullPath(reportPath))!, cancellationToken);
        Speech.BargeInProbe.Run(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, pcm, report);
        await pocket.RemoveAsync();
        if (pocket.IsModelInstalled || SpeechVoiceChoices.Current() != SpeechVoiceChoice.Kokoro)
            throw new InvalidOperationException("Pocket removal or local fallback failed.");
        report.WriteLine("Pocket: verified download, preview, persisted activation, assistant WAV, cancellation and removal passed; Ultra selection preserved.");
        runtime.SelectVoice(VoiceModelCatalog.Piper);
        await Speech.VoiceModelChoiceProbe.RunAsync(runtime, settings, offline, phrase, pcm, report,
            Path.GetDirectoryName(Path.GetFullPath(reportPath))!, cancellationToken);

        await runtime.RemoveRecognizerAsync(VoiceModelCatalog.ParakeetUltra);
        await piper.RemoveAsync();
        if (ultra.IsModelInstalled || piper.IsModelInstalled || ParakeetDictation.Current != ParakeetDictation.Shared
            || SpeechVoiceChoices.Current() != SpeechVoiceChoice.Kokoro)
            throw new InvalidOperationException("Removal did not restore the available local models.");
        report.WriteLine("Switching, saved preferences, removal and local fallback: passed.");
    }

    private static async Task WaitForModelAsync(Func<ModelInstallState> state, CancellationToken cancellationToken)
    {
        while (state() is not ModelInstallState.InstalledState)
        {
            if (state() is ModelInstallState.FailedState failure) throw new InvalidOperationException(failure.Message);
            await Task.Delay(200, cancellationToken);
        }
    }

    private static int ClipboardSmoke(string reportPath)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true"
            || Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted") return 2;
        using var report = new StreamWriter(reportPath) { AutoFlush = true };
        try
        {
            VerifyUnicodeClipboard(report);
            report.WriteLine("Win32 Unicode clipboard and conditional restore: passed.");
            return 0;
        }
        catch (Exception error)
        {
            report.WriteLine($"Win32 clipboard check failed: {error.Message}");
            return 1;
        }
    }

    private static void VerifyUnicodeClipboard(TextWriter report)
    {
        using var clipboard = new Win32Clipboard();
        const string previous = "Presse-papiers synthétique";
        const string dictated = "À bientôt, chère amie !";
        if (!clipboard.SetText(previous)) throw new InvalidOperationException("Could not seed the Win32 clipboard.");
        if (clipboard.GetText() != previous) throw new InvalidOperationException("Could not read the seeded Win32 Unicode text.");
        report.WriteLine("Seeded Win32 Unicode text was read back.");
        if (!clipboard.SetText(previous)) throw new InvalidOperationException("Could not seed the Win32 clipboard for the snapshot.");
        var snapshot = clipboard.Snapshot();
        if (!snapshot.CanRestore || snapshot.IsEmpty)
            throw new InvalidOperationException("Could not snapshot the seeded Win32 clipboard.");
        if (!clipboard.SetText(dictated, excludeFromHistory: true) || clipboard.GetText() != dictated)
            throw new InvalidOperationException("The Unicode clipboard round-trip failed.");
        var pasteSequence = clipboard.SequenceNumber;
        if (!clipboard.RestoreIfUnchanged(snapshot, pasteSequence) || clipboard.GetText() != previous)
            throw new InvalidOperationException("Could not restore the previous clipboard.");
        if (clipboard.RestoreIfUnchanged(snapshot, pasteSequence))
            throw new InvalidOperationException("The clipboard was overwritten after its sequence changed.");
    }

    private static async Task<int> VoiceSmokeAsync(string voiceName, bool play)
    {
        _ = new HeadlessPlatform();
        var voice = SpeechVoiceChoices.FromStored(voiceName);
        if (voice == SpeechVoiceChoice.Kokoro && !KokoroVoice.IsInstalled)
        {
            var kokoro = KokoroVoice.Shared!;
            kokoro.Download();
            var lastTenth = -1;
            while (kokoro.State is not (ModelInstallState.InstalledState or ModelInstallState.FailedState))
            {
                if (kokoro.State is ModelInstallState.DownloadingState downloading && (int)(downloading.Fraction * 10) != lastTenth)
                {
                    lastTenth = (int)(downloading.Fraction * 10);
                    Console.WriteLine($"voice-smoke: kokoro downloading {lastTenth * 10}%");
                }
                await Task.Delay(500);
            }
            if (kokoro.State is ModelInstallState.FailedState failed)
            {
                Console.WriteLine($"voice-smoke: kokoro download failed: {failed.Message}");
                return 1;
            }
            Console.WriteLine("voice-smoke: kokoro installed");
        }
        var sentences = ReplyLanguage.CurrentCode == "fr"
            ? new[] { "Bonjour, j’ai préparé le café. Où est passée la clé ?", "Cliquez sur le bouton bleu pour enregistrer." }
            : new[] { "see that blue button up top? click it to start.", "then choose save as from the file menu, and pick your desktop." };
        foreach (var sentence in sentences)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var audio = await CloudVoiceSpeaker.AudioAsync(sentence, voice);
                Console.WriteLine($"voice-smoke: {voice.RawValue()} rendered {audio.Length / 1024} KB ({AudioSeconds(audio):0.0} s of audio) in {stopwatch.Elapsed.TotalSeconds:0.00} s");
                if (play)
                {
                    var playing = Stopwatch.StartNew();
                    await new AudioPlayer().PlayToCompletionAsync(audio);
                    Console.WriteLine($"voice-smoke: played in {playing.Elapsed.TotalSeconds:0.0} s");
                }
            }
            catch (Exception error)
            {
                Console.WriteLine($"voice-smoke: {voice.RawValue()} error {error.Message}");
                return 1;
            }
        }
        return 0;
    }

    /// <summary>Records the default microphone through the app's own capture path, then runs one engine on it.</summary>
    private static async Task<int> MicSmokeAsync(double seconds, string engineName)
    {
        var capture = new AudioCapture();
        var samples = new List<float>();
        var peakLevel = 0f;
        capture.FramesAvailable += frame =>
        {
            lock (samples) samples.AddRange(frame.Samples);
            if (frame.Level > peakLevel) peakLevel = frame.Level;
        };
        var started = await capture.StartAsync(new AudioCaptureOptions { SampleRate = 16_000 });
        Console.WriteLine($"mic-smoke: {started.Description}; recording {seconds:0} s — speak now");
        for (var elapsed = 0.0; elapsed < seconds; elapsed += 0.5)
        {
            await Task.Delay(500);
            Console.WriteLine($"mic-smoke: {elapsed + 0.5:0.0} s level {capture.CurrentLevel:0.000}");
        }
        capture.Stop();
        float[] recorded;
        lock (samples) recorded = samples.ToArray();
        var wavPath = Path.Combine(Path.GetTempPath(), "openclicky-mic-smoke.wav");
        using (var writer = new WaveFileWriter(wavPath, WaveFormat.CreateIeeeFloatWaveFormat(16_000, 1))) writer.WriteSamples(recorded, 0, recorded.Length);
        var rootMeanSquare = recorded.Length == 0 ? 0 : Math.Sqrt(recorded.Average(sample => (double)sample * sample));
        Console.WriteLine($"mic-smoke: {recorded.Length / 16_000.0:0.0} s recorded, peak level {peakLevel:0.000}, rms {rootMeanSquare:0.0000}, saved {wavPath}");
        return await TranscribeAsync(wavPath, engineName);
    }

    /// <summary>How long a WAV or MP3 plays, when NAudio can read it.</summary>
    private static double AudioSeconds(byte[] audio)
    {
        try
        {
            using var stream = new MemoryStream(audio);
            using WaveStream reader = audio.Length > 4 && audio[0] == 'R' && audio[1] == 'I' ? new WaveFileReader(stream) : new Mp3FileReader(stream);
            return reader.TotalTime.TotalSeconds;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static async Task<int> CheckSourceAsync(string sourceName)
    {
        if (AnswerSources.FromRawValue(sourceName) is not { } source)
        {
            Console.WriteLine("check-source: unknown source");
            return 1;
        }
        var outcome = await AnswerSourceCheck.RunAsync(source, ProviderRouter.CurrentCredentials(), OpenClickyConfiguration.Settings.AnswerModels ?? new Dictionary<string, string>());
        Console.WriteLine($"check-source: {sourceName}: {outcome.Sentence}");
        return outcome is AnswerSourceCheck.Outcome.Works ? 0 : 1;
    }

    private static async Task<int> AnswerSmokeAsync()
    {
        var route = ProviderRouter.Current(ProviderCapability.Claude);
        Console.WriteLine($"answer-smoke: route {route.LogName}");
        var api = new ClaudeAPI(() => $"{OpenClickyConfiguration.BackendBaseUrl}/chat");
        var chunks = 0;
        try
        {
            var (text, toolCalls, duration) = await api.AnalyzeImageStreamingAsync(
                [(AnswerSourceCheck.RedSquarePng(), "a test image")], "answer in lowercase, one word.", null,
                "what color is this square?", null, _ => Interlocked.Increment(ref chunks));
            Console.WriteLine($"answer-smoke: \"{text}\" in {duration.TotalSeconds:0.0} s, {chunks} chunk updates, {toolCalls.Count} tool calls");
            return text.Contains("red", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.WriteLine($"answer-smoke: error {error.Message}");
            return 1;
        }
    }

    /// <summary>The few services the headless checks need, with the local voices registered as in the app.</summary>
    private sealed class HeadlessPlatform
    {
        public IOfflineSpeechRecognizer OfflineSpeech { get; } = new WindowsSpeechRecognizer();

        public HeadlessPlatform()
        {
            AppComposition.RegisterLocalModels(new ProcessRunner(), mainThread: null);
            SpeechVoiceServices.Current = SpeechVoiceServices.ForThisPC(new WindowsSystemVoice());
        }
    }
}
