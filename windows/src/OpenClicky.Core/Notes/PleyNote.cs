// Pley Notes (mission 3, after 0.13.0): several quick notes, each with a title, a text and its own floating window.
// The data lives in %LOCALAPPDATA%\PleyCompanion\Notes\notes.json; the island's old single notepad (notes.txt) is
// imported once into the "Bloc-notes" note and never modified or deleted (PleyNotesStore).

using System.Text.Json.Serialization;

namespace OpenClicky.Core.Notes;

/// <summary>Who wrote a note first. The assistant may add to a personal note when asked, never replace it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NoteOrigin>))]
public enum NoteOrigin
{
    Personal,
    Assistant,
}

/// <summary>The floating window's background.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NoteBackground>))]
public enum NoteBackground
{
    Opaque,
    Translucent,
    Transparent,
}

/// <summary>Where and how a note's floating window shows. Sizes and positions are WPF device-independent pixels.</summary>
public sealed record NoteWindowState
{
    public const double DefaultWidth = 380;
    public const double DefaultHeight = 320;
    public const double MinimumWidth = 240;
    public const double MinimumHeight = 160;
    public const double MinimumFontSize = 10;
    public const double MaximumFontSize = 32;
    public const double DefaultFontSize = 14;

    public double? Left { get; init; }
    public double? Top { get; init; }
    public double Width { get; init; } = DefaultWidth;
    public double Height { get; init; } = DefaultHeight;

    /// <summary>Open when the app last ran: reopened at the next start.</summary>
    public bool IsOpen { get; init; }

    /// <summary>Kept above other applications.</summary>
    public bool IsPinned { get; init; }

    public NoteBackground Background { get; init; } = NoteBackground.Opaque;

    /// <summary>One of <see cref="NoteFonts.Choices"/>' ids; an unknown id falls back to the first.</summary>
    public string Font { get; init; } = NoteFonts.DefaultId;

    public double FontSize { get; init; } = DefaultFontSize;

    /// <summary>The window's outline, shown or hidden whatever the background (0.13.0-beta.4).</summary>
    public bool ShowBorder { get; init; } = true;

    /// <summary>One of <see cref="NoteColors.Choices"/>' ids; « auto » follows the theme.</summary>
    public string TextColor { get; init; } = NoteColors.DefaultId;

    /// <summary>
    /// Show the text rendered from Markdown (titles, bold, lists, tables, code) until the person edits it; null follows
    /// the note's origin: on for the assistant's answers, off for personal notes (study docs/etudes/notes-markdown.md).
    /// </summary>
    public bool? RenderMarkdown { get; init; }

    /// <summary>This window's look (background, outline, text, pinning) without its place, size or open state.</summary>
    public NoteLook Look => new(IsPinned, Background, ShowBorder, Font, FontSize, TextColor, RenderMarkdown);

    /// <summary>The same place, size and open state with <paramref name="look"/>.</summary>
    public NoteWindowState WithLook(NoteLook look) => this with
    {
        IsPinned = look.IsPinned, Background = look.Background, ShowBorder = look.ShowBorder,
        Font = look.Font, FontSize = look.FontSize, TextColor = look.TextColor, RenderMarkdown = look.RenderMarkdown,
    };

    /// <summary>The same state with sizes clamped to what the window accepts.</summary>
    public NoteWindowState Sanitized() => this with
    {
        Width = double.IsFinite(Width) ? Math.Max(MinimumWidth, Width) : DefaultWidth,
        Height = double.IsFinite(Height) ? Math.Max(MinimumHeight, Height) : DefaultHeight,
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, MinimumFontSize, MaximumFontSize) : DefaultFontSize,
        Font = NoteFonts.Find(Font).Id,
        TextColor = NoteColors.Find(TextColor).Id,
    };
}

/// <summary>
/// How a note looks, kept apart from where its window is: the look new notes get (« Utiliser cette apparence pour les
/// nouvelles notes »). New notes stay above other applications by default (Pierre, 1 December 2026).
/// </summary>
public sealed record NoteLook(
    bool IsPinned = true,
    NoteBackground Background = NoteBackground.Opaque,
    bool ShowBorder = true,
    string Font = NoteFonts.DefaultId,
    double FontSize = NoteWindowState.DefaultFontSize,
    string TextColor = NoteColors.DefaultId,
    bool? RenderMarkdown = null)
{
    public static NoteLook Default { get; } = new();
}

/// <summary>One note.</summary>
public sealed record PleyNote
{
    public required string Id { get; init; }

    /// <summary>What the person named it; may be empty, see <see cref="DisplayTitle"/>.</summary>
    public string Title { get; init; } = "";

    public string Content { get; init; } = "";

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    public NoteOrigin Origin { get; init; } = NoteOrigin.Personal;

    /// <summary>
    /// False for an assistant's long answer shown in a note until the person keeps it (a button, an edit, pinning):
    /// a temporary answer note is replaced by the next long answer and goes to the bin when closed.
    /// </summary>
    public bool IsKept { get; init; } = true;

    /// <summary>Set when the note was moved to the bin; it is erased for good 30 days later.</summary>
    public DateTimeOffset? DeletedAt { get; init; }

    public NoteWindowState Window { get; init; } = new();

    /// <summary>A favourite: listed first in Alt + Espace. Null (not written) for the others, so older files read unchanged.</summary>
    public bool? IsFavorite { get; init; }

    /// <summary>
    /// The note's Markdown file in the Obsidian vault, once Pley Notes keeps its notes there (Espace personnel, 0.14).
    /// Null (not written) while the notes are stored on this PC only, so older files read unchanged.
    /// </summary>
    public NoteVaultLink? Vault { get; init; }

    [JsonIgnore]
    public bool IsDeleted => DeletedAt is not null;

    [JsonIgnore]
    public bool Favorite => IsFavorite == true;

    /// <summary>The « #mot » labels written in the text (<see cref="NoteTags"/>).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Tags => NoteTags.Of(Content);

    /// <summary>The title, else the text's first line, else « Note sans titre ».</summary>
    [JsonIgnore]
    public string DisplayTitle => TitleFor(Title, Content);

    public static string TitleFor(string title, string content)
    {
        if (!string.IsNullOrWhiteSpace(title)) return title.Trim();
        var firstLine = content.Split('\n', 2)[0].Trim();
        if (firstLine.Length == 0) return EmptyTitle;
        return firstLine.Length <= 60 ? firstLine : firstLine[..59].TrimEnd() + "…";
    }

    public const string EmptyTitle = "Note sans titre";
}

/// <summary>The fonts a note can use: modern Windows faces with safe fallbacks.</summary>
public static class NoteFonts
{
    public sealed record Choice(string Id, string Label, string Families);

    public const string DefaultId = "moderne";

    /// <summary>
    /// The written answers' font while the person has not saved a look for new notes (Mission 1 of 1 December 2026):
    /// Inter, embedded in the app (SIL OFL 1.1), drawn for screens and very readable at small sizes.
    /// </summary>
    public const string AnswerDefaultId = "inter";

    public static IReadOnlyList<Choice> Choices { get; } =
    [
        new(DefaultId, "Moderne", "Segoe UI Variable Text, Segoe UI"),
        new(AnswerDefaultId, "Inter", "Inter, Segoe UI Variable Text, Segoe UI"),
        new("titres", "Affichage", "Segoe UI Variable Display, Segoe UI"),
        new("classique", "Classique", "Georgia, Cambria, Times New Roman"),
        new("code", "Chasse fixe", "Cascadia Mono, Consolas, Courier New"),
        new("manuscrite", "Manuscrite", "Segoe Print, Ink Free, Segoe UI"),
    ];

    public static Choice Find(string? id) => Choices.FirstOrDefault(choice => choice.Id == id) ?? Choices[0];
}

/// <summary>The text colours a note can use, as #RRGGBB; « auto » is the theme's text colour.</summary>
public static class NoteColors
{
    public sealed record Choice(string Id, string Label, string? Hex);

    public const string DefaultId = "auto";

    public static IReadOnlyList<Choice> Choices { get; } =
    [
        new(DefaultId, "Automatique", null),
        new("blanc", "Blanc", "#FFFFFF"),
        new("noir", "Noir", "#16151C"),
        new("violet", "Violet", "#C4B0FF"),
        new("jaune", "Jaune", "#FFD966"),
        new("vert", "Vert", "#86E3A8"),
        new("bleu", "Bleu", "#8CC8FF"),
        new("rose", "Rose", "#FF9BC4"),
    ];

    public static Choice Find(string? id) => Choices.FirstOrDefault(choice => choice.Id == id) ?? Choices[0];

    /// <summary>Relative luminance (0 dark, 1 light) of a #RRGGBB colour, for the halo that keeps text readable without a background.</summary>
    public static double Luminance(string hex)
    {
        var value = Convert.ToInt32(hex.TrimStart('#'), 16);
        static double Channel(int c) { var s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel((value >> 16) & 0xFF) + 0.7152 * Channel((value >> 8) & 0xFF) + 0.0722 * Channel(value & 0xFF);
    }
}
