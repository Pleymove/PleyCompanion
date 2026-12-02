// What a saved drawing video and an exported animation are made with, besides their frame rate (DrawingVideoRate):
// the video's largest size, and whether the video and the animation carry the drawing's voice. Settings › Dessins.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Plugins.DrawStage;

public static class DrawingVideoQuality
{
    /// <summary>The video's largest size, as its height: 720, 1080 (default) or 1440 lines.</summary>
    public const string ResolutionKey = "drawings.videoResolution";
    public const int DefaultResolution = 1080;

    /// <summary>The video carries the drawing's voice (default on).</summary>
    public const string VideoVoiceKey = "drawings.videoVoice";

    /// <summary>An exported animation carries the drawing's voice, which can be muted in its page (default on).</summary>
    public const string AnimationVoiceKey = "drawings.animationVoice";

    public static IReadOnlyList<(int Value, string Title)> Resolutions { get; } =
    [
        (720, "720p (fichier plus léger)"),
        (1080, "1080p"),
        (1440, "1440p (plus net, plus lourd)"),
    ];

    /// <summary>A known resolution, or the default for anything else (a hand-edited file, an older version).</summary>
    public static int ResolutionFrom(int? value) => value is 720 or 1080 or 1440 ? value.Value : DefaultResolution;

    public static int Resolution(Preferences preferences) => ResolutionFrom(preferences.GetInt(ResolutionKey, DefaultResolution));

    public static bool VideoVoice(Preferences preferences) => preferences.GetBool(VideoVoiceKey, defaultValue: true);

    public static bool AnimationVoice(Preferences preferences) => preferences.GetBool(AnimationVoiceKey, defaultValue: true);

    /// <summary>How a video will be made, in French for the library's Exporter: « 1080p · 30 images/s · avec la voix ».</summary>
    public static string Summary(int framesPerSecond, int resolution, bool voice) =>
        $"{ResolutionFrom(resolution)}p · {DrawingVideoRate.From(framesPerSecond)} images/s · {(voice ? "avec la voix" : "sans la voix")}";

    public static string Summary(Preferences preferences) =>
        Summary(DrawingVideoRate.Read(preferences), Resolution(preferences), VideoVoice(preferences));

    /// <summary>The largest video for <paramref name="resolution"/> lines: 16:9 (1920 × 1080 for 1080).</summary>
    public static (int Width, int Height) LargestSize(int resolution)
    {
        var height = ResolutionFrom(resolution);
        return (height * 16 / 9, height);
    }

    /// <summary>The size of a video of a <paramref name="width"/> × <paramref name="height"/> drawing: never larger than the
    /// drawing nor than <paramref name="resolution"/> allows, its proportions kept, even sides (H.264 asks for them).</summary>
    public static (int Width, int Height) VideoSize(int width, int height, int resolution)
    {
        var (largestWidth, largestHeight) = LargestSize(resolution);
        var scale = Math.Min(1, Math.Min(largestWidth / (double)Math.Max(1, width), largestHeight / (double)Math.Max(1, height)));
        return (Math.Max(2, (int)(width * scale) & ~1), Math.Max(2, (int)(height * scale) & ~1));
    }
}
