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

    private static readonly float[] EchoLevels = [0.02f, 0.05f, 0.1f];
    private static readonly float[] Ratios = [2f, 4f, 8f];
    private static readonly float[] HeadsetLevels = [0.02f, 0.04f];

    /// <param name="folder">Where the voice smoke saved Estelle's three pieces (pocket-avant-*.wav).</param>
    public static void Run(string folder, byte[] voicePcm16, TextWriter report)
    {
        var pieces = Directory.GetFiles(folder, "pocket-avant-*.wav").Order().Select(ReadMono16k).ToList();
        if (pieces.Count == 0) throw new InvalidOperationException("No Estelle piece to use as echo.");
        var longest = pieces.MaxBy(piece => piece.Length)!;
        var voice = new float[voicePcm16.Length / 2];
        for (var index = 0; index < voice.Length; index++) voice[index] = BitConverter.ToInt16(voicePcm16, index * 2) / 32768f;
        var voiceRms = Rms(voice);
        var noise = new Random(7);
        var room = Enumerable.Range(0, longest.Length).Select(_ => (float)((noise.NextDouble() * 2 - 1) * Room * Math.Sqrt(3))).ToArray();

        report.WriteLine(FormattableString.Invariant($"Barge-in (simulated microphone: Estelle's {pieces.Count} pieces, {pieces.Sum(piece => piece.Length) / (double)Rate:F1} s, as loudspeaker echo at RMS {string.Join("/", EchoLevels.Select(level => level.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))}; a second voice from {VoiceStart.TotalSeconds:F1} s at ×2/×4/×8 the echo, or alone at RMS 0.02/0.04 as with a headset):"));
        foreach (var margin in new[] { 1.5f, 2f, 2.5f })
        {
            foreach (var frames in new[] { 6, 8, 10, 12 })
            {
                var falseStops = 0;
                var falseRuns = 0;
                foreach (var piece in pieces)
                {
                    foreach (var echo in EchoLevels)
                    {
                        falseRuns++;
                        if (FirstTrigger(Mix(room, piece, echo / Rms(piece), voice, 0), margin, frames) is not null) falseStops++;
                    }
                }
                var parts = new List<string>();
                foreach (var ratio in Ratios)
                {
                    var delays = new List<double>();
                    foreach (var echo in EchoLevels)
                    {
                        var at = FirstTrigger(Mix(room, longest, echo / Rms(longest), voice, echo * ratio / voiceRms), margin, frames);
                        if (at is { } time && time >= VoiceStart) delays.Add((time - VoiceStart).TotalMilliseconds);
                    }
                    parts.Add(FormattableString.Invariant($"×{ratio:F0} {delays.Count}/{EchoLevels.Length}{(delays.Count > 0 ? $" ({delays.Average():F0} ms)" : "")}"));
                }
                foreach (var level in HeadsetLevels)
                {
                    var at = FirstTrigger(Mix(room, longest, 0, voice, level / voiceRms), margin, frames);
                    parts.Add(at is { } time && time >= VoiceStart
                        ? FormattableString.Invariant($"headset {level:F2} {(time - VoiceStart).TotalMilliseconds:F0} ms")
                        : FormattableString.Invariant($"headset {level:F2} no"));
                }
                var chosen = margin == BargeInDetector.EchoMargin && frames == BargeInDetector.FramesToTrigger ? " (default)" : "";
                report.WriteLine(FormattableString.Invariant($"  margin {margin:F1}, {frames}/{BargeInDetector.Window} frames{chosen}: false stops {falseStops}/{falseRuns}; {string.Join(", ", parts)}."));
            }
        }
    }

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

    private static TimeSpan? FirstTrigger(float[] microphone, float margin, int frames)
    {
        var detector = new BargeInDetector(Room, margin, frames);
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
