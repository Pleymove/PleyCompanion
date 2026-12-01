// Annotation contextuelle : retrouver un texte visible dans les lignes lues par l'OCR, mot à mot, pour souligner ou
// entourer exactement ce que Claude a nommé. Pur et testé ; l'OCR lui-même est celui de la plateforme
// (IScreenTextRecognizer). Provisoire : la chaîne de localisation complète (OCR + UI Automation) appartient à la 0.13.2.

using System.Globalization;
using System.Text;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

/// <summary>Un passage retrouvé : son rectangle dans la capture, s'il correspond exactement, et le texte lu.</summary>
public sealed record TextMatch(ScreenRect Bounds, bool Exact, string Text);

public static class ScreenTextMatching
{
    /// <summary>Le plus long texte cherché (au-delà, Claude cite une phrase entière : on en garde le début).</summary>
    public const int LongestQuery = 80;

    /// <summary>Marge autour d'une zone « dans » (within), en pixels de la capture.</summary>
    public const double WithinMargin = 8;

    /// <summary>Minuscules, sans accents, sans ponctuation ni espaces : « Chiffre d’affaires » et « chiffre d'affaires »
    /// se valent, comme « -12 % » et « -12% ».</summary>
    public static string Fold(string text)
    {
        var decomposed = (text ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character) || character is '%' or '€' or '$' or '+' or '-' or '=' or '@' or '#') builder.Append(character);
        }
        return builder.ToString();
    }

    /// <summary>Tous les passages de <paramref name="lines"/> qui correspondent à <paramref name="query"/> : une suite de mots
    /// consécutifs d'une même ligne dont le texte replié est celui demandé (exact), ou qui le contient de peu (approché :
    /// un mot lu avec un caractère en trop, « Total: » pour « Total »). Dans l'ordre de lecture.</summary>
    public static IReadOnlyList<TextMatch> Matches(string query, IReadOnlyList<RecognizedTextLine> lines, ScreenRect? within = null)
    {
        var wanted = Fold(query.Length > LongestQuery ? query[..LongestQuery] : query);
        if (wanted.Length == 0) return [];
        var found = new List<TextMatch>();
        foreach (var line in lines)
        {
            var words = line.Words.Count > 0 ? line.Words : [new RecognizedTextWord(line.Text, line.Box)];
            var folded = words.Select(word => Fold(word.Text)).ToArray();
            for (var start = 0; start < words.Count; start++)
            {
                if (folded[start].Length == 0) continue;
                var joined = "";
                for (var end = start; end < words.Count; end++)
                {
                    joined += folded[end];
                    if (joined.Length > wanted.Length + 3) break;
                    var exact = joined == wanted;
                    // Approché : le passage contient ce qui est demandé, avec au plus 2 caractères de plus (ponctuation lue
                    // comme une lettre, un « s »), et commence ou finit pareil.
                    var near = !exact && joined.Length - wanted.Length is > 0 and <= 2 && wanted.Length >= 3
                        && (joined.StartsWith(wanted, StringComparison.Ordinal) || joined.EndsWith(wanted, StringComparison.Ordinal));
                    if (!exact && !near) continue;
                    var box = Union(words.Skip(start).Take(end - start + 1).Select(word => word.Box));
                    var bounds = new ScreenRect(box.X, box.Y, box.Width, box.Height);
                    if (within is { } zone && !Contains(Grown(zone, WithinMargin), Centre(bounds))) continue;
                    found.Add(new TextMatch(bounds, exact, string.Join(" ", words.Skip(start).Take(end - start + 1).Select(word => word.Text))));
                    break;
                }
            }
        }
        // Un passage exact passe avant un approché au même endroit.
        return [.. found
            .Where(match => match.Exact || !found.Any(other => other.Exact && Overlaps(other.Bounds, match.Bounds)))
            .OrderBy(match => Math.Round(match.Bounds.Y / 8)).ThenBy(match => match.Bounds.X)];
    }

    /// <summary>Le passage choisi : le plus proche du point donné par Claude ; sans point, le n-ième dans l'ordre de lecture.
    /// Un passage exact l'emporte sur un approché, sauf s'il est bien plus loin.</summary>
    public static TextMatch? Choose(IReadOnlyList<TextMatch> matches, ScreenPoint? near, int nth = 0)
    {
        if (matches.Count == 0) return null;
        if (near is not { } point) return matches[Math.Clamp(nth, 0, matches.Count - 1)];
        double Cost(TextMatch match) => Centre(match.Bounds).DistanceTo(point) + (match.Exact ? 0 : 60);
        return matches.OrderBy(Cost).First();
    }

    public static ScreenPoint Centre(ScreenRect rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    private static ScreenRect Grown(ScreenRect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    private static bool Contains(ScreenRect rect, ScreenPoint point) =>
        point.X >= rect.X && point.Y >= rect.Y && point.X <= rect.X + rect.Width && point.Y <= rect.Y + rect.Height;

    private static bool Overlaps(ScreenRect a, ScreenRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static DoubleRect Union(IEnumerable<DoubleRect> boxes)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var box in boxes)
        {
            left = Math.Min(left, box.X);
            top = Math.Min(top, box.Y);
            right = Math.Max(right, box.Right);
            bottom = Math.Max(bottom, box.Bottom);
        }
        return left > right ? new DoubleRect(0, 0, 0, 0) : new DoubleRect(left, top, right - left, bottom - top);
    }
}
