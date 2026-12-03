// RecordedVoice in another language than its English recordings: the translated line is said by this PC's
// voice and no recording plays, not even a Windows one; without a translation the recordings play as before.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class RecordedVoiceLanguageTests
{
    private sealed class CountingPlayer : IAudioPlayer
    {
        public readonly List<byte[]> Played = [];

        public Task PlayToCompletionAsync(byte[] audio, CancellationToken cancellationToken = default)
        {
            lock (Played) Played.Add(audio);
            return Task.CompletedTask;
        }

        public Task PlayPcm16ToCompletionAsync(byte[] pcm16, int sampleRate, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsPlaying => false;
        public void StopPlayback() { }
    }

    private static string FolderWithWindowsRecording(RecordedVoice.Line line)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"pley-recorded-voice-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, RecordedVoice.FileName(line)), [9, 9, 9]);
        File.WriteAllBytes(Path.Combine(folder, RecordedVoice.WindowsFileName(line)), [8, 8, 8]);
        return folder;
    }

    [Fact]
    public async Task ATranslatedLineIsSaidByThisPcsVoiceInsteadOfAnyRecording()
    {
        var player = new CountingPlayer();
        var rendered = new List<string>();
        var voice = new RecordedVoice(player, FolderWithWindowsRecording(RecordedVoice.Line.TourDictate),
            windowsSentence: line => RecordedVoice.WindowsSentence(line, "right control"),
            renderSentence: (text, _) => { lock (rendered) rendered.Add(text); return Task.FromResult(new byte[] { 1 }); },
            spokenInstead: line => line == RecordedVoice.Line.TourDictate ? "Maintenez Ctrl droit et dites une phrase." : null);

        Assert.True(voice.Play(RecordedVoice.Line.TourDictate));
        await Task.Delay(100);

        Assert.Equal(["Maintenez Ctrl droit et dites une phrase."], rendered);
        Assert.Equal(new byte[] { 1 }, Assert.Single(player.Played));
    }

    [Fact]
    public async Task WithoutATranslationTheRecordingStillPlays()
    {
        var player = new CountingPlayer();
        var rendered = 0;
        var voice = new RecordedVoice(player, FolderWithWindowsRecording(RecordedVoice.Line.TourHello),
            renderSentence: (_, _) => { rendered++; return Task.FromResult(new byte[] { 1 }); },
            spokenInstead: _ => null);

        Assert.True(voice.Play(RecordedVoice.Line.TourHello));
        await Task.Delay(100);

        Assert.Equal(0, rendered);
        Assert.Equal(new byte[] { 8, 8, 8 }, Assert.Single(player.Played));
    }
}
