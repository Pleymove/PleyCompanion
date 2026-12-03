// The words a streaming model may still change, shown dimmer than the settled ones (0.14, Mission 2). Voxtral Realtime
// answers its text in two parts (LiveTranscript.Latest): the committed start, never rewritten, and the tentative words
// after it. The orb shows the whole line through the usual live words; this only restyles the tail of that line when it
// is the tentative part of the take in progress. Any other line (Parakeet, Whisper, a typed take) is left as it is.

using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Windows.Speech.Transcribe;

internal static class TentativeWords
{
    /// <summary>The tentative words' share of the ink: readable, clearly not final.</summary>
    private const double TentativeOpacity = 0.55;

    /// <summary>
    /// Restyles <paramref name="label"/> (showing <paramref name="liveLine"/>, possibly trimmed at its head) so its
    /// tentative tail is dimmer. Does nothing unless the line is the current streaming take's.
    /// </summary>
    public static void Dim(TextBlock label, string liveLine, Brush ink)
    {
        if (LiveTranscript.Latest is not { Tentative: var tentativeRaw } latest) return;
        var tentative = tentativeRaw.Trim();
        var shown = label.Text;
        if (tentative.Length == 0 || liveLine != latest.Display || !shown.EndsWith(tentative, StringComparison.Ordinal)) return;
        var head = shown[..^tentative.Length];
        var dim = ink.Clone();
        dim.Opacity = ink.Opacity * TentativeOpacity;
        dim.Freeze();
        label.Inlines.Clear();
        if (head.Length > 0) label.Inlines.Add(new Run(head) { Foreground = ink });
        label.Inlines.Add(new Run(tentative) { Foreground = dim });
    }
}
