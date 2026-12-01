//
//  IslandAppearance.cs
//  OpenClicky (Windows port of IslandAppearance.swift)
//
//  The island's style, in the Mac's keys. Since 0.13.1 Graphite is the default: Pley's graphite
//  surface (Pley.Island.Surface), shared with the launcher, Settings and the Éclat's bubbles. Black
//  is the inherited solid black. Blend is graphite melting into a translucent bottom; glass is the
//  whole open island translucent under a graphite tint. Windows draws the island in a layered
//  window, which cannot blur what is behind it, so the glass styles are translucent tints without
//  the Mac's frost (Island/IslandWindow.cs). Graphite and black colour every state of the island;
//  only the open panel takes the see-through styles.
//
//  The hover's direction (sideways or down) belonged to the "click to open" peek, which 0.13.1
//  removed: the stored choice is still read, never erased, and no longer changes anything.
//

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Companion;

public enum IslandLook
{
    Blend,
    Glass,
    Black,
    /// <summary>Pley's graphite, the default since 0.13.1.</summary>
    Graphite,
}

/// <summary>Which way the old "click to open" peek grew (removed in 0.13.1): still read so a stored choice survives, but
/// the island no longer uses it.</summary>
public enum IslandPeekDirection
{
    Sideways,
    Down,
}

public static class IslandLooks
{
    public const string DefaultsKey = "openclicky.island.style";
    public const IslandLook DefaultLook = IslandLook.Graphite;
    /// <summary>Set once a profile still on black has moved to graphite (<see cref="MoveToGraphiteOnce"/>, 0.13.1).</summary>
    public const string GraphiteOnceKey = "pley.island.style.graphiteOnce";
    /// <summary>Set once the style has been put back to black (<see cref="ResetToBlackOnce"/>).</summary>
    public const string BlackResetKey = "openclicky.island.style.blackReset";
    /// <summary>The old glass slider (0 all black, above 0 a melt), read once for someone who set it by hand.</summary>
    public const string LegacyGlassLevelKey = "openclicky.island.glassLevel";

    public static string RawValue(this IslandLook look) => look switch
    {
        IslandLook.Blend => "blend",
        IslandLook.Black => "black",
        IslandLook.Graphite => "graphite",
        _ => "glass",
    };

    public static IslandLook? FromRawValue(string? raw) => raw switch
    {
        "blend" => IslandLook.Blend,
        "glass" => IslandLook.Glass,
        "black" => IslandLook.Black,
        "graphite" => IslandLook.Graphite,
        _ => null,
    };

    /// <summary>The picker's choices, in order.</summary>
    public static IReadOnlyList<IslandLook> Choices { get; } = [IslandLook.Graphite, IslandLook.Glass, IslandLook.Blend, IslandLook.Black];

    /// <summary>The picker's names.</summary>
    public static string Title(this IslandLook look) => look switch
    {
        IslandLook.Blend => "Fondu",
        IslandLook.Black => "Noir",
        IslandLook.Graphite => "Graphite",
        _ => "Verre",
    };

    /// <summary>The line under the picker for the chosen style.</summary>
    public static string Footnote(this IslandLook look) => look switch
    {
        IslandLook.Blend => "Graphite en haut, de plus en plus transparent vers le bas.",
        IslandLook.Black => "Noir uni partout, comme l’ancienne encoche.",
        IslandLook.Graphite => "Le graphite de Pley, comme le launcher et les paramètres.",
        _ => "Transparent partout, teinté de graphite pour que le texte reste lisible.",
    };

    /// <summary>True when the open island is see-through at all.</summary>
    public static bool HasGlass(this IslandLook look) => look is IslandLook.Glass or IslandLook.Blend;

    /// <summary>The stored style; else the old glass slider's meaning (a melt when it was above 0, black at 0); else the
    /// default.</summary>
    public static IslandLook Current(Preferences preferences)
    {
        if (FromRawValue(preferences.GetString(DefaultsKey)) is { } look) return look;
        if (preferences.GetOptionalDouble(LegacyGlassLevelKey) is { } level) return level > 0 ? IslandLook.Blend : IslandLook.Black;
        return DefaultLook;
    }

    /// <summary>Black became the default style for everyone: the first start of a build with this in it forgets an
    /// earlier choice (and the old slider), once. A style picked afterwards is kept.</summary>
    public static void ResetToBlackOnce(Preferences preferences)
    {
        if (preferences.GetBool(BlackResetKey)) return;
        preferences.Remove(DefaultsKey);
        preferences.Remove(LegacyGlassLevelKey);
        preferences.Set(BlackResetKey, true);
    }

    /// <summary>Graphite became the default in 0.13.1: a profile still on black (stored, or the old default) moves to
    /// graphite, once. Glass and blend are kept, and so is any style picked afterwards, black included.</summary>
    public static void MoveToGraphiteOnce(Preferences preferences)
    {
        if (preferences.GetBool(GraphiteOnceKey)) return;
        if (Current(preferences) == IslandLook.Black)
        {
            preferences.Remove(DefaultsKey);
            preferences.Remove(LegacyGlassLevelKey);
        }
        preferences.Set(GraphiteOnceKey, true);
    }
}

public static class IslandPeekDirections
{
    public const string DefaultsKey = "openclicky.island.peekDirection";
    public const IslandPeekDirection DefaultDirection = IslandPeekDirection.Sideways;

    public static string RawValue(this IslandPeekDirection direction) => direction == IslandPeekDirection.Down ? "down" : "sideways";

    public static string Title(this IslandPeekDirection direction) => direction == IslandPeekDirection.Down ? "Vers le bas" : "Sur les côtés";

    public static IslandPeekDirection Current(Preferences preferences) => preferences.GetString(DefaultsKey) switch
    {
        "down" => IslandPeekDirection.Down,
        _ => DefaultDirection,
    };
}

/// <summary>The island's look for Settings (Island › More on the Mac): the style and the hover's direction, read and
/// written in the preferences; <see cref="Observe"/> follows either changing.</summary>
public sealed class IslandAppearanceSettings(Preferences preferences)
{
    public static IReadOnlyList<string> Keys { get; } =
        [IslandLooks.DefaultsKey, IslandLooks.LegacyGlassLevelKey, IslandPeekDirections.DefaultsKey, IslandHoverIntent.OpensOnRestKey, IslandHoverIntent.RestDelayKey];

    /// <summary>"S’ouvre quand le pointeur s’y pose" (0.12.9, on by default): resting opens it; off, hovering lights the handle
    /// and only a click opens (0.13.1: no more "click to open" peek).</summary>
    public bool OpensOnRest
    {
        get => preferences.GetBool(IslandHoverIntent.OpensOnRestKey, defaultValue: true);
        set => preferences.Set(IslandHoverIntent.OpensOnRestKey, value);
    }

    /// <summary>"Délai d’ouverture": "short", "normal" (the default) or "long".</summary>
    public string RestDelay
    {
        get => preferences.GetString(IslandHoverIntent.RestDelayKey) switch { "short" => "short", "long" => "long", _ => "normal" };
        set => preferences.Set(IslandHoverIntent.RestDelayKey, value);
    }

    /// <summary>"Style": graphite (the default since 0.13.1), glass, blend or black.</summary>
    public IslandLook Look
    {
        get => IslandLooks.Current(preferences);
        set => preferences.Set(IslandLooks.DefaultsKey, value.RawValue());
    }

    /// <summary>The old peek's direction (no longer shown in Settings since 0.13.1); kept readable.</summary>
    public IslandPeekDirection PeekDirection
    {
        get => IslandPeekDirections.Current(preferences);
        set => preferences.Set(IslandPeekDirections.DefaultsKey, value.RawValue());
    }

    /// <summary>Calls <paramref name="changed"/> whenever the style or the direction changes; dispose to stop.</summary>
    public IDisposable Observe(Action changed) => PreferenceObservations.ObserveAll(preferences, Keys, changed);
}

/// <summary>Several keys observed as one.</summary>
public static class PreferenceObservations
{
    public static IDisposable ObserveAll(Preferences preferences, IEnumerable<string> keys, Action changed)
    {
        var observations = keys.Select(key => preferences.Observe(key, changed)).ToList();
        return new Group(observations);
    }

    private sealed class Group(List<IDisposable> observations) : IDisposable
    {
        public void Dispose()
        {
            foreach (var observation in observations) observation.Dispose();
            observations.Clear();
        }
    }
}
