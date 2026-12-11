// The Pley Tasks floating widget's preferences (lot 3 of the Pley Tasks mission, 4 December 2026): whether it shows, its
// mode (a small pill, the list without a background, or a full floating panel), whether clicks go through it, its corner
// or free place on which screen, its size, how many tasks it lists, what each row shows, how long the pointer must rest
// before the pill opens, and when it steps aside (a full-screen app in front, or « Masquer pendant… »).
//
// Every key starts with « tasks.widget. »; a missing or unknown value keeps the default below, so an older profile
// reads as « widget off ». The values are read on the UI thread from the in-memory preferences (no disk).

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.TaskWidget;

/// <summary>How the widget looks when it is not being used.</summary>
public enum TaskWidgetMode
{
    /// <summary>A small pill with the number of tasks left; resting the pointer on it opens the list.</summary>
    Compact,
    /// <summary>The tasks themselves, without a background, each line with a readability halo.</summary>
    Transparent,
    /// <summary>A full panel with a graphite background at the chosen opacity.</summary>
    Floating,
}

/// <summary>Where the widget sits on its screen. A corner follows the work area (never under the taskbar).</summary>
public enum TaskWidgetAnchor
{
    TopRight,
    TopLeft,
    BottomRight,
    BottomLeft,
    /// <summary>Where the person dropped it, kept as a fraction of the work area so it survives a resolution change.</summary>
    Free,
}

/// <summary>What else a task's line shows besides its box and title.</summary>
[Flags]
public enum TaskWidgetFields
{
    None = 0,
    Due = 1,
    Priority = 2,
    Project = 4,
    Tags = 8,
}

public sealed class TaskWidgetSettings(Preferences preferences)
{
    public const string EnabledKey = "tasks.widget.enabled";
    public const string ModeKey = "tasks.widget.mode";
    public const string PassiveKey = "tasks.widget.passive";
    public const string OpacityKey = "tasks.widget.opacity";
    public const string AnchorKey = "tasks.widget.anchor";
    public const string ScreenKey = "tasks.widget.screen";
    public const string FreeXKey = "tasks.widget.freeX";
    public const string FreeYKey = "tasks.widget.freeY";
    public const string WidthKey = "tasks.widget.width";
    public const string MaxTasksKey = "tasks.widget.maxTasks";
    public const string FieldsKey = "tasks.widget.fields";
    public const string HoverDelayKey = "tasks.widget.hoverDelayMs";
    public const string HideInFullScreenKey = "tasks.widget.hideInFullScreen";
    public const string HiddenUntilKey = "tasks.widget.hiddenUntil";
    public const string ViewKey = "tasks.widget.view";

    public static IReadOnlyList<string> Keys { get; } =
    [
        EnabledKey, ModeKey, PassiveKey, OpacityKey, AnchorKey, ScreenKey, FreeXKey, FreeYKey, WidthKey, MaxTasksKey,
        FieldsKey, HoverDelayKey, HideInFullScreenKey, HiddenUntilKey, ViewKey,
    ];

    public const double DefaultOpacity = 0.92;
    public const double MinimumOpacity = 0.35;
    public const double DefaultWidth = 300;
    public const double MinimumWidth = 220;
    public const double MaximumWidth = 560;
    public const int DefaultMaxTasks = 6;
    public const int MinimumMaxTasks = 1;
    public const int MaximumMaxTasks = 20;
    public const int DefaultHoverDelayMs = 450;
    public const int MinimumHoverDelayMs = 150;
    public const int MaximumHoverDelayMs = 2000;
    /// <summary>The view the widget lists when none was chosen (the engine's « Aujourd'hui », overdue tasks included).</summary>
    public const string DefaultViewId = "today";

    /// <summary>The hover delays the settings offer, in milliseconds.</summary>
    public static IReadOnlyList<(int Milliseconds, string Title)> HoverDelayChoices { get; } =
    [
        (250, "Court (0,25 s)"),
        (450, "Normal (0,45 s)"),
        (800, "Long (0,8 s)"),
        (1200, "Très long (1,2 s)"),
    ];

    /// <summary>The number of tasks the settings offer.</summary>
    public static IReadOnlyList<int> MaxTaskChoices { get; } = [3, 5, 6, 8, 10, 15, 20];

    public bool IsEnabled
    {
        get => preferences.GetBool(EnabledKey);
        set => preferences.Set(EnabledKey, value);
    }

    public TaskWidgetMode Mode
    {
        get => preferences.GetEnum(ModeKey, TaskWidgetMode.Compact);
        set => preferences.SetEnum(ModeKey, value);
    }

    /// <summary>Clicks go through the widget to the app behind it; only its small handle stays clickable.</summary>
    public bool IsPassive
    {
        get => preferences.GetBool(PassiveKey);
        set => preferences.Set(PassiveKey, value);
    }

    /// <summary>The floating panel's background opacity, between <see cref="MinimumOpacity"/> and 1.</summary>
    public double Opacity
    {
        get => ClampOpacity(preferences.GetOptionalDouble(OpacityKey) ?? DefaultOpacity);
        set => preferences.Set(OpacityKey, ClampOpacity(value));
    }

    public TaskWidgetAnchor Anchor
    {
        get => preferences.GetEnum(AnchorKey, TaskWidgetAnchor.TopRight);
        set => preferences.SetEnum(AnchorKey, value);
    }

    /// <summary>The screen's GDI device name; null means the primary screen.</summary>
    public string? ScreenDeviceName
    {
        get => preferences.GetString(ScreenKey);
        set => preferences.Set(ScreenKey, value);
    }

    /// <summary>The free position's left edge as a fraction (0 to 1) of the room left in the work area.</summary>
    public double FreeX
    {
        get => Clamp01(preferences.GetOptionalDouble(FreeXKey) ?? 1);
        set => preferences.Set(FreeXKey, Clamp01(value));
    }

    /// <summary>The free position's top edge as a fraction (0 to 1) of the room left in the work area.</summary>
    public double FreeY
    {
        get => Clamp01(preferences.GetOptionalDouble(FreeYKey) ?? 0);
        set => preferences.Set(FreeYKey, Clamp01(value));
    }

    /// <summary>The list's width in DIPs (the panel and the transparent list; the pill has its own size).</summary>
    public double Width
    {
        get => ClampWidth(preferences.GetOptionalDouble(WidthKey) ?? DefaultWidth);
        set => preferences.Set(WidthKey, ClampWidth(value));
    }

    public int MaxTasks
    {
        get => Math.Clamp(preferences.GetInt(MaxTasksKey, DefaultMaxTasks), MinimumMaxTasks, MaximumMaxTasks);
        set => preferences.Set(MaxTasksKey, Math.Clamp(value, MinimumMaxTasks, MaximumMaxTasks));
    }

    /// <summary>What each line shows besides the title: the due date and the priority unless changed.</summary>
    public TaskWidgetFields Fields
    {
        get => ReadFields(preferences.GetStringArray(FieldsKey));
        set => preferences.Set(FieldsKey, WriteFields(value));
    }

    public int HoverDelayMs
    {
        get => Math.Clamp(preferences.GetInt(HoverDelayKey, DefaultHoverDelayMs), MinimumHoverDelayMs, MaximumHoverDelayMs);
        set => preferences.Set(HoverDelayKey, Math.Clamp(value, MinimumHoverDelayMs, MaximumHoverDelayMs));
    }

    /// <summary>Concentration: the widget steps aside while a full-screen app (game, presentation, video) is in front. On by default.</summary>
    public bool HidesInFullScreen
    {
        get => preferences.GetBool(HideInFullScreenKey, defaultValue: true);
        set => preferences.Set(HideInFullScreenKey, value);
    }

    /// <summary>« Masquer pendant… »: the widget comes back by itself at this moment; null when not hidden.</summary>
    public DateTimeOffset? HiddenUntil
    {
        get => DateTimeOffset.TryParse(preferences.GetString(HiddenUntilKey), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var until) ? until : null;
        set => preferences.Set(HiddenUntilKey, value?.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The engine's view id the widget lists.</summary>
    public string ViewId
    {
        get => preferences.GetString(ViewKey) is { Length: > 0 } id ? id : DefaultViewId;
        set => preferences.Set(ViewKey, value);
    }

    /// <summary>Calls <paramref name="changed"/> after any of the widget's keys changes; dispose to stop.</summary>
    public IDisposable Observe(Action changed)
    {
        var observations = Keys.Select(key => preferences.Observe(key, changed)).ToList();
        return new Observations(observations);
    }

    public static double ClampOpacity(double value) => double.IsFinite(value) ? Math.Clamp(value, MinimumOpacity, 1) : DefaultOpacity;

    public static double ClampWidth(double value) => double.IsFinite(value) ? Math.Clamp(value, MinimumWidth, MaximumWidth) : DefaultWidth;

    private static double Clamp01(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;

    public static TaskWidgetFields DefaultFields => TaskWidgetFields.Due | TaskWidgetFields.Priority;

    /// <summary>Stored as words (« due », « priority », « project », « tags ») so the file stays readable; unknown words are ignored.</summary>
    public static TaskWidgetFields ReadFields(IReadOnlyList<string>? stored)
    {
        if (stored is null) return DefaultFields;
        var fields = TaskWidgetFields.None;
        foreach (var word in stored)
        {
            fields |= word switch
            {
                "due" => TaskWidgetFields.Due,
                "priority" => TaskWidgetFields.Priority,
                "project" => TaskWidgetFields.Project,
                "tags" => TaskWidgetFields.Tags,
                _ => TaskWidgetFields.None,
            };
        }
        return fields;
    }

    public static IReadOnlyList<string> WriteFields(TaskWidgetFields fields)
    {
        var words = new List<string>();
        if (fields.HasFlag(TaskWidgetFields.Due)) words.Add("due");
        if (fields.HasFlag(TaskWidgetFields.Priority)) words.Add("priority");
        if (fields.HasFlag(TaskWidgetFields.Project)) words.Add("project");
        if (fields.HasFlag(TaskWidgetFields.Tags)) words.Add("tags");
        return words;
    }

    public static string Title(TaskWidgetMode mode) => mode switch
    {
        TaskWidgetMode.Compact => "Pastille compacte",
        TaskWidgetMode.Transparent => "Transparent",
        _ => "Fenêtre flottante",
    };

    public static string Detail(TaskWidgetMode mode) => mode switch
    {
        TaskWidgetMode.Compact => "Une petite pastille avec le nombre de tâches restantes. Posez le pointeur dessus pour voir la liste.",
        TaskWidgetMode.Transparent => "Les tâches sans fond, lisibles sur n’importe quel arrière-plan. Les boutons apparaissent au survol.",
        _ => "Une fenêtre complète, avec une opacité réglable.",
    };

    public static string Title(TaskWidgetAnchor anchor) => anchor switch
    {
        TaskWidgetAnchor.TopRight => "En haut à droite",
        TaskWidgetAnchor.TopLeft => "En haut à gauche",
        TaskWidgetAnchor.BottomRight => "En bas à droite",
        TaskWidgetAnchor.BottomLeft => "En bas à gauche",
        _ => "Position libre",
    };

    public static IReadOnlyList<TaskWidgetMode> Modes { get; } = [TaskWidgetMode.Compact, TaskWidgetMode.Transparent, TaskWidgetMode.Floating];

    public static IReadOnlyList<TaskWidgetAnchor> Anchors { get; } =
        [TaskWidgetAnchor.TopRight, TaskWidgetAnchor.TopLeft, TaskWidgetAnchor.BottomRight, TaskWidgetAnchor.BottomLeft, TaskWidgetAnchor.Free];

    private sealed class Observations(IReadOnlyList<IDisposable> parts) : IDisposable
    {
        private IReadOnlyList<IDisposable>? remaining = parts;

        public void Dispose()
        {
            var parts = Interlocked.Exchange(ref remaining, null);
            if (parts is null) return;
            foreach (var part in parts) part.Dispose();
        }
    }
}
