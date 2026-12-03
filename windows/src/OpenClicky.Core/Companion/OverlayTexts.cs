// Everything the cursor says by itself (0.13.0), in French and in one place: the welcome, the words it points with when
// the model gave none, its doubt and its failure. One stable key per text, so the full French/English translation planned
// for 0.13.3 can take these over without touching the overlay. The model's own labels are not translated here.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Companion;

public static class OverlayTexts
{
    public const string WelcomeKey = "overlay.welcome";
    public const string PointHereKey = "overlay.point.1";
    public const string PointJustThereKey = "overlay.point.2";
    public const string PointThisOneKey = "overlay.point.3";
    public const string PointClickHereKey = "overlay.point.4";
    public const string PointFoundKey = "overlay.point.5";
    public const string SearchingKey = "overlay.searching";
    public const string NotFoundKey = "overlay.notFound";
    public const string WindowTitleKey = "overlay.windowTitle";

    /// <summary>The product's name in the welcome while the assistant keeps its default name.</summary>
    public const string ProductName = "Pley";

    private static readonly IReadOnlyDictionary<string, string> French = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [WelcomeKey] = "Bonjour, je suis {0}.",
        [PointHereKey] = "C’est ici",
        [PointJustThereKey] = "Juste là",
        [PointThisOneKey] = "Celui-ci",
        [PointClickHereKey] = "Cliquez ici",
        [PointFoundKey] = "Trouvé",
        [SearchingKey] = "Je pense que c’est ici",
        [NotFoundKey] = "Je ne le trouve pas",
        [WindowTitleKey] = "Pointeur PleyCompanion",
    };

    /// <summary>Every key, for the translation to come and the tests.</summary>
    public static IReadOnlyCollection<string> Keys => (IReadOnlyCollection<string>)French.Keys;

    /// <summary>The words pointing uses when the model sent none, picked by index (wraps around).</summary>
    public static IReadOnlyList<string> PointPhraseKeys { get; } =
        [PointHereKey, PointJustThereKey, PointThisOneKey, PointClickHereKey, PointFoundKey];

    public static string Text(string key) => French.TryGetValue(key, out var text) ? text : key;

    /// <summary>"Bonjour, je suis Pley." or the name the person gave the assistant.</summary>
    public static string Welcome(string? assistantName)
    {
        var name = AssistantName.Cleaned(assistantName);
        if (name is null || string.Equals(name, AssistantName.Default, StringComparison.OrdinalIgnoreCase)) name = ProductName;
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, Text(WelcomeKey), name);
    }

    public static string PointPhrase(int index)
    {
        var count = PointPhraseKeys.Count;
        return Text(PointPhraseKeys[((index % count) + count) % count]);
    }

    public static string Searching => Text(SearchingKey);
    public static string NotFound => Text(NotFoundKey);
    public static string WindowTitle => Text(WindowTitleKey);
}
