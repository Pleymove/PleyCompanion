// How many frames per second a saved drawing video has: 30 (default, quicker to save) or 60 (smoother, twice as long
// to save and about twice the size). Settings › Assistant › Dessins.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Plugins.DrawStage;

public static class DrawingVideoRate
{
    public const string PreferenceKey = "drawings.videoFramesPerSecond";
    public const int Default = 30;

    public static IReadOnlyList<(int Value, string Title)> Choices { get; } =
    [
        (30, "30 images/s"),
        (60, "60 images/s (plus fluide)"),
    ];

    /// <summary>A known rate, or the default for anything else (a hand-edited file, an older version).</summary>
    public static int From(int? value) => value is 60 ? 60 : Default;

    public static int Read(Preferences preferences) => From(preferences.GetInt(PreferenceKey, Default));
}
