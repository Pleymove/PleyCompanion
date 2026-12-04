// L’étape 4 de l’accueil (« Gardez vos idées à portée de main ») : une vraie note Pley Notes, créée par un bouton ou
// depuis Alt + Espace, puis montrée dans plusieurs styles et personnalisée par la personne. Ici, la logique sans
// interface : reconnaître la note créée depuis le launcher, et les styles de la démonstration.

using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Onboarding;

public static class OnboardingDemoNote
{
    /// <summary>Les fonds proposés, dans l’ordre de l’interface.</summary>
    public static IReadOnlyList<(NoteBackground Value, string Label)> Backgrounds { get; } =
    [
        (NoteBackground.Opaque, "Opaque"),
        (NoteBackground.Translucent, "Semi-transparent"),
        (NoteBackground.Transparent, "Transparent"),
    ];

    /// <summary>Les couleurs de texte proposées (un choix court ; toutes restent dans la note).</summary>
    public static IReadOnlyList<(string Value, string Label)> TextColors { get; } =
        NoteColors.Choices.Where(choice => choice.Id is "auto" or "violet" or "jaune" or "vert" or "bleu" or "rose")
            .Select(choice => (choice.Id, choice.Label)).ToArray();

    /// <summary>Les polices proposées.</summary>
    public static IReadOnlyList<(string Value, string Label)> Fonts { get; } =
        NoteFonts.Choices.Where(choice => choice.Id is "moderne" or "titres" or "classique" or "manuscrite")
            .Select(choice => (choice.Id, choice.Label)).ToArray();

    /// <summary>
    /// La démonstration des styles : quatre apparences jouées l’une après l’autre sur la vraie note, puis la note
    /// reprend l’apparence qu’elle avait (<paramref name="start"/>). La position de la fenêtre et le premier plan ne
    /// changent pas.
    /// </summary>
    public static IReadOnlyList<(string Caption, NoteLook Look)> Showcase(NoteLook start) =>
    [
        ("Fond semi-transparent, texte violet", start with { Background = NoteBackground.Translucent, TextColor = "violet", Font = "titres" }),
        ("Fond transparent, texte jaune, sans bordure", start with { Background = NoteBackground.Transparent, TextColor = "jaune", ShowBorder = false, Font = "moderne" }),
        ("Police classique, texte vert", start with { Background = NoteBackground.Opaque, TextColor = "vert", Font = "classique", ShowBorder = true }),
        ("Police manuscrite, texte rose", start with { Background = NoteBackground.Translucent, TextColor = "rose", Font = "manuscrite", ShowBorder = true }),
    ];

    /// <summary>
    /// La note personnelle apparue depuis <paramref name="before"/> (créée depuis Alt + Espace pendant l’étape), la plus
    /// récente ; null s’il n’y en a pas. Les réponses de l’assistant et les notes supprimées ne comptent pas.
    /// </summary>
    public static PleyNote? NewPersonalNote(IReadOnlySet<string> before, IEnumerable<PleyNote> now) =>
        now.Where(note => !note.IsDeleted && note.Origin == NoteOrigin.Personal && note.Id != PleyNotesStore.ScratchpadId && !before.Contains(note.Id))
            .OrderByDescending(note => note.CreatedAt)
            .FirstOrDefault();
}
