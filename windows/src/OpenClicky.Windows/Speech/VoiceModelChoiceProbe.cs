// The wider choice of local models (0.14), checked on Windows inside --pley-smoke-voice-fr: Piper Tom, Whisper Tiny and
// Canary go through the real model manager (download, SHA-256, bsdtar unpacking only the files the engine reads), Piper Tom
// speaks the sentence, and Canary then Whisper Tiny hear the French take through the dictation provider, each selected the
// way the Utiliser button selects it. Everything is removed at the end and the person's previous models are selected again.

using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Windows.Speech;

internal static class VoiceModelChoiceProbe
{
    public static async Task RunAsync(VoiceModelRuntime runtime, DictationSettings settings, IOfflineSpeechRecognizer offline,
        string phrase, byte[] frenchPcm16, TextWriter report, string folder, CancellationToken cancellationToken)
    {
        var previousVoice = VoiceModelCatalog.FindVoice(SpeechVoiceChoices.Current());
        var previousRecognizer = ParakeetDictation.SelectedModel;
        var tom = runtime.FindVoice(SpeechVoiceChoice.PiperTom)!;
        var canary = runtime.FindRecognizer(VoiceModelCatalog.Canary)!;
        var whisper = runtime.FindRecognizer(VoiceModelCatalog.WhisperTiny)!;

        foreach (var model in new DownloadableVoiceModel[] { tom, canary, whisper })
        {
            var install = Stopwatch.StartNew();
            model.Download();
            while (model.State is not ModelInstallState.InstalledState)
            {
                if (model.State is ModelInstallState.FailedState failure) throw new InvalidOperationException($"{model.Info.Name}: {failure.Message}");
                await Task.Delay(200, cancellationToken);
            }
            var files = Directory.GetFiles(model.Package.ModelFolder).Length;
            report.WriteLine(FormattableString.Invariant($"{model.Info.Name} verified and installed in {install.Elapsed.TotalSeconds:F2} s ({files} files)."));
        }
        foreach (var recognizer in new[] { canary, whisper })
        {
            // Only the int8 files the engine reads were unpacked (no full-precision copies, no test recordings).
            var unpacked = Directory.GetFiles(recognizer.Package.ModelFolder).Select(path => Path.GetFileName(path)).Order().ToList();
            if (!unpacked.SequenceEqual(recognizer.Model.Files.Order()))
                throw new InvalidOperationException($"{recognizer.Info.Name} unpacked {string.Join(", ", unpacked)}.");
        }
        if (VoiceModelCatalog.FindVoice(SpeechVoiceChoices.Current()) != previousVoice || ParakeetDictation.SelectedModel != previousRecognizer)
            throw new InvalidOperationException("Installing more models changed the active selection.");

        runtime.SelectVoice(VoiceModelCatalog.PiperTom);
        OpenClickyConfiguration.Reload();
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.PiperTom)
            throw new InvalidOperationException("Piper Tom did not become the voice.");
        var timer = Stopwatch.StartNew();
        var wav = await CloudVoiceSpeaker.AudioAsync(phrase, SpeechVoiceChoices.Current(), cancellationToken: cancellationToken);
        var generation = timer.Elapsed;
        await File.WriteAllBytesAsync(Path.Combine(folder, "piper-tom-fr.wav"), wav, cancellationToken);
        using (var reader = new WaveFileReader(new MemoryStream(wav)))
        {
            if (reader.TotalTime.TotalSeconds < 1) throw new InvalidOperationException("Piper Tom returned no French audio.");
            report.WriteLine(FormattableString.Invariant($"Piper Tom spoke {reader.TotalTime.TotalSeconds:F2} s in {generation.TotalMilliseconds:F0} ms."));
        }

        // « clé » is not checked: Canary writes the other correct spelling, « clef » (CI run 46919859268).
        foreach (var (recognizer, mustHear) in new[] { (canary, new[] { "préparé", "café" }), (whisper, new[] { "bonjour" }) })
        {
            runtime.SelectRecognizer(recognizer.Model, settings);
            OpenClickyConfiguration.Reload();
            var provider = DictationEngineResolver.MakeProvider(settings.Engine, settings, new DictationProviderFactory(offline));
            if (ParakeetDictation.Current != recognizer || provider.DisplayName != recognizer.Info.Name)
                throw new InvalidOperationException($"{recognizer.Info.Name} was not selected for dictation.");
            timer.Restart();
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = await provider.StartStreamingSessionAsync([], _ => { },
                text => result.TrySetResult(text), error => result.TrySetException(error), cancellationToken);
            try
            {
                if (session is not ParakeetTranscriptionSession local) throw new InvalidOperationException("Not a local session.");
                local.AppendPcm16(frenchPcm16);
                local.RequestFinalTranscript();
                var heard = await result.Task.WaitAsync(TimeSpan.FromSeconds(90), cancellationToken);
                report.WriteLine(FormattableString.Invariant($"Dictation through {recognizer.Info.Name} ({timer.Elapsed.TotalMilliseconds:F0} ms, first load included): {heard}"));
                foreach (var word in mustHear)
                    if (!heard.Contains(word, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"{recognizer.Info.Name} missed « {word} ».");
            }
            finally
            {
                session.Cancel();
            }
            await recognizer.UnloadAsync();
        }

        runtime.SelectRecognizer(previousRecognizer, settings);
        if (previousVoice is not null) runtime.SelectVoice(previousVoice);
        OpenClickyConfiguration.Reload();
        await runtime.RemoveRecognizerAsync(VoiceModelCatalog.Canary);
        await runtime.RemoveRecognizerAsync(VoiceModelCatalog.WhisperTiny);
        await tom.RemoveAsync();
        if (canary.IsModelInstalled || whisper.IsModelInstalled || tom.IsModelInstalled
            || ParakeetDictation.SelectedModel != previousRecognizer
            || VoiceModelCatalog.FindVoice(SpeechVoiceChoices.Current()) != previousVoice)
            throw new InvalidOperationException("Removing the extra models did not restore the previous selection.");
        report.WriteLine("More models (Piper Tom, Canary, Whisper Tiny): verified download, partial unpacking, speech, French dictation, removal; previous selection restored.");
    }
}
