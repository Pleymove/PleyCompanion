// The voice-over-the-answer detector (shell.json "handsFreeInterrupt", off by default) on real voices, in the French
// voice smoke: Estelle's long piece as the microphone would hear it through loudspeakers at several echo levels, with
// and without a second voice (Piper's sentence) starting over it. Reported: false interruptions on Estelle alone, and
// how long after the second voice starts the answer stops. No microphone exists on the runner, so the mix is built
// here; a real room (reverberation, the speakers' own colour) remains a manual check.

using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OpenClicky.Core.Speech;

namespace OpenClicky.Windows.Speech;

internal static class BargeInProbe
{
    private const int Rate = UtteranceDetector.SampleRate;
    private const float Room = 0.002f;
    private static readonly TimeSpan VoiceStart = TimeSpan.FromSeconds(2.5);

    public static void Run(string estelleWavPath, byte[] voicePcm16, TextWriter report)
    {
        var estelle = ReadMono16k(estelleWavPath);
        var voice = new float[voicePcm16.Length / 2];
        for (var index = 0; index < voice.Length; index++) voice[index] = BitConverter.ToInt16(voicePcm16, index * 2) / 32768f;
        var estelleRms = Rms(estelle);
        var voiceRms = Rms(voice);
        var noise = new Random(7);
        var room = Enumerable.Range(0, estelle.Length).Select(_ => (float)((noise.NextDouble() * 2 - 1) * Room * Math.Sqrt(3))).ToArray();

        report.WriteLine(FormattableString.Invariant($"Barge-in (simulated microphone, Estelle's {estelle.Length / (double)Rate:F1} s piece as echo, a second voice from {VoiceStart.TotalSeconds:F1} s):"));
        var falseTriggers = 0;
        foreach (var echo in new[] { 0f, 0.02f, 0.05f, 0.1f })
        {
            var echoGain = echo == 0 ? 0 : echo / estelleRms;
            var alone = Mix(room, estelle, echoGain, voice, 0);
            var falseAt = FirstTrigger(alone);
            if (falseAt is not null) falseTriggers++;
            var line = new List<string>();
            foreach (var ratio in new[] { 2f, 4f, 8f })
            {
                // A headset (no echo): the voice at a speaking level instead of a ratio to the echo.
                var voiceLevel = echo == 0 ? 0.01f * ratio : echo * ratio;
                var mixed = Mix(room, estelle, echoGain, voice, voiceLevel / voiceRms);
                var at = FirstTrigger(mixed);
                line.Add(at is { } time && time >= VoiceStart
                    ? FormattableString.Invariant($"voice {Label(echo, ratio)} stops it after {(time - VoiceStart).TotalMilliseconds:F0} ms")
                    : at is null ? $"voice {Label(echo, ratio)} does not stop it" : $"voice {Label(echo, ratio)}: stopped before the voice");
            }
            report.WriteLine(FormattableString.Invariant($"  echo RMS {echo:F2}: Estelle alone {(falseAt is { } wrong ? $"STOPPED at {wrong.TotalSeconds:F2} s" : "never stops")}; {string.Join("; ", line)}."));
        }
        if (falseTriggers > 0) report.WriteLine($"  false interruptions on Estelle alone: {falseTriggers} of 4 echo levels.");
    }

    private static string Label(float echo, float ratio) =>
        echo == 0 ? FormattableString.Invariant($"at RMS {0.01f * ratio:F2} (headset)") : FormattableString.Invariant($"×{ratio:F0} the echo");

    private static float[] Mix(float[] room, float[] estelle, float echoGain, float[] voice, float voiceGain)
    {
        var mixed = new float[estelle.Length];
        var start = (int)(VoiceStart.TotalSeconds * Rate);
        for (var index = 0; index < mixed.Length; index++)
        {
            var value = room[index] + estelle[index] * echoGain;
            var offset = index - start;
            if (voiceGain > 0 && offset >= 0 && offset < voice.Length) value += voice[offset] * voiceGain;
            mixed[index] = Math.Clamp(value, -1f, 1f);
        }
        return mixed;
    }

    private static TimeSpan? FirstTrigger(float[] microphone)
    {
        var detector = new BargeInDetector(Room);
        for (var offset = 0; offset + BargeInDetector.FrameLength <= microphone.Length; offset += BargeInDetector.FrameLength)
        {
            if (detector.Process(microphone[offset..(offset + BargeInDetector.FrameLength)]))
                return TimeSpan.FromSeconds((offset + BargeInDetector.FrameLength) / (double)Rate);
        }
        return null;
    }

    private static float Rms(float[] samples)
    {
        double sum = 0;
        var counted = 0;
        foreach (var sample in samples)
        {
            if (Math.Abs(sample) < 1e-4) continue;
            sum += sample * sample;
            counted++;
        }
        return counted == 0 ? 0 : (float)Math.Sqrt(sum / counted);
    }

    private static float[] ReadMono16k(string path)
    {
        using var reader = new WaveFileReader(path);
        ISampleProvider samples = reader.ToSampleProvider();
        if (samples.WaveFormat.Channels > 1) samples = new StereoToMonoSampleProvider(samples);
        if (samples.WaveFormat.SampleRate != Rate) samples = new WdlResamplingSampleProvider(samples, Rate);
        var all = new List<float>();
        var buffer = new float[Rate];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
        return all.ToArray();
    }
}
