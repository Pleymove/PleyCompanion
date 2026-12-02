//
//  DataLibraryLauncherProvider.cs
//  PleyCompanion (Mes données)
//
//  Alt + Espace: « Mes données », « Sauvegarder mes données » and « Restaurer une sauvegarde » open the window on
//  the right section. Shown only for a typed word that fits them well (« données », « sauvegarde », « espace
//  disque », « backup »…), never on a fuzzy hit and never when nothing is typed.
//

using System.Globalization;
using System.Text;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.DataLibrary;

/// <summary>Which part of the window a command opens.</summary>
public enum DataLibrarySection { Overview, Backup, Restore }

public sealed class DataLibraryLauncherProvider(Action<DataLibrarySection> open) : ILauncherProvider
{
    public const string ProviderId = "data";
    private const string Category = "Données";

    private sealed record Command(string Id, string Title, string Subtitle, string Glyph, DataLibrarySection Section, string[] Names);

    private static readonly Command[] Commands =
    [
        new("data:overview", "Mes données", "Espace disque, sauvegarde, conservation et effacement de vos données", "", DataLibrarySection.Overview,
            ["Mes données", "Données personnelles", "Espace disque", "Stockage", "Effacer mes données", "Confidentialité des données", "Data"]),
        new("data:backup", "Sauvegarder mes données", "Notes, extraits, liens, dessins, mots, routines et réglages dans un fichier, sans aucune clé", "", DataLibrarySection.Backup,
            ["Sauvegarder mes données", "Sauvegarde", "Exporter mes données", "Export", "Backup"]),
        new("data:restore", "Restaurer une sauvegarde", "Ouvrir une sauvegarde, voir ce qu’elle change et choisir quoi restaurer", "", DataLibrarySection.Restore,
            ["Restaurer une sauvegarde", "Restauration", "Importer mes données", "Import", "Restore"]),
    ];

    public string Id => ProviderId;
    public int Order => 90;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var term = Fold(query.Trimmed);
        if (term.Length < 3) yield break;
        foreach (var command in Commands)
        {
            var score = command.Names.Max(name => LauncherSearch.Score(Fold(name), term));
            if (score >= 60) yield return Item(command, Math.Min(score, 80));
        }
    }

    public LauncherItem? Find(string id) => Commands.FirstOrDefault(command => command.Id == id) is { } command ? Item(command, 50) : null;

    private LauncherItem Item(Command command, int score) =>
        new(command.Id, command.Title, command.Subtitle, command.Glyph, Category, score,
            new LauncherAction("Ouvrir", _ => open(command.Section)) { Glyph = "", Shortcut = LauncherShortcut.Primary });

    /// <summary>Lower case without accents (« Données » and « donnees » match).</summary>
    internal static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
