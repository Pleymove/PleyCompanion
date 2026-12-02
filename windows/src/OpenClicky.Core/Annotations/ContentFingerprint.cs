// Annotation contextuelle, option B du suivi de secours (docs/etudes/suivi-de-secours.md), désactivée par défaut.
//
// Une ancre « aveugle » (une fenêtre qui n'expose ni élément ni zone de défilement : un jeu, un bureau à distance, un
// canevas) se masque dès qu'une entrée peut avoir changé son contenu (option A). Avec l'option B, la petite zone de l'ancre
// est relue une seule fois quand l'entrée est finie, réduite à une empreinte, et comparée à celle prise à l'attache : les
// tracés reviennent si rien n'a changé, et restent masqués sinon.
//
// L'empreinte : la luminance moyenne de la zone et, sur une grille de 17 × 17 cases, le sens de chaque écart entre cases
// voisines (plus clair, plus sombre ou semblable, à une marge près), soit 512 comparaisons. L'image elle-même n'est jamais
// gardée : seule l'empreinte reste en mémoire, le temps de l'explication. Rien n'est écrit ni envoyé. Pur et testé.

namespace OpenClicky.Core.Annotations;

public sealed class ContentFingerprint
{
    /// <summary>Le nombre de comparaisons par ligne et par colonne (la grille a une case de plus).</summary>
    public const int Grid = 16;
    /// <summary>Deux cases voisines dont la luminance diffère de moins que cela (sur 255) sont tenues pour semblables : le
    /// bruit du rendu (lissage, compression d'un bureau à distance) ne change pas l'empreinte.</summary>
    public const int Margin = 6;
    /// <summary>En dessous, la zone est presque unie : son empreinte ne distingue rien et l'option A s'applique.</summary>
    public const int LeastEdges = 12;
    /// <summary>La part des écarts qui peut changer entre deux lectures du même contenu.</summary>
    public const double MostChangedEdges = 0.12;
    /// <summary>Le changement de luminance moyenne (sur 255) au-delà duquel le contenu a changé.</summary>
    public const int MostMeanShift = 10;

    private readonly sbyte[] signs;

    private ContentFingerprint(sbyte[] signs, byte mean)
    {
        this.signs = signs;
        Mean = mean;
        Edges = signs.Count(sign => sign != 0);
    }

    /// <summary>La luminance moyenne de la zone (0 à 255).</summary>
    public byte Mean { get; }

    /// <summary>Le nombre d'écarts nets entre cases voisines : la quantité de détails que l'empreinte voit.</summary>
    public int Edges { get; }

    /// <summary>Faux pour une zone presque unie, dont l'empreinte ne prouverait rien.</summary>
    public bool IsReliable => Edges >= LeastEdges;

    /// <summary>L'empreinte d'une image BGRA de <paramref name="width"/> × <paramref name="height"/> pixels, lignes contiguës.</summary>
    public static ContentFingerprint Of(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "The image is empty.");
        if (bgra.Length < width * height * 4) throw new ArgumentException("The buffer is smaller than the image.", nameof(bgra));
        const int cells = Grid + 1;
        var light = new double[cells * cells];
        double total = 0;
        for (var row = 0; row < cells; row++)
        {
            var (top, bottom) = Span(row, cells, height);
            for (var column = 0; column < cells; column++)
            {
                var (left, right) = Span(column, cells, width);
                double sum = 0;
                for (var y = top; y < bottom; y++)
                {
                    var line = y * width * 4;
                    for (var x = left; x < right; x++)
                    {
                        var at = line + x * 4;
                        sum += 0.114 * bgra[at] + 0.587 * bgra[at + 1] + 0.299 * bgra[at + 2];
                    }
                }
                var average = sum / ((bottom - top) * (right - left));
                light[row * cells + column] = average;
                total += average;
            }
        }
        var signs = new sbyte[2 * Grid * Grid];
        var index = 0;
        for (var row = 0; row < Grid; row++)
        {
            for (var column = 0; column < Grid; column++)
            {
                var here = light[row * cells + column];
                signs[index++] = Sign(here - light[row * cells + column + 1]);
                signs[index++] = Sign(here - light[(row + 1) * cells + column]);
            }
        }
        return new ContentFingerprint(signs, (byte)Math.Clamp(Math.Round(total / light.Length), 0, 255));
    }

    /// <summary>Le nombre de comparaisons qui ont changé de sens.</summary>
    public int Distance(ContentFingerprint other)
    {
        var changed = 0;
        for (var index = 0; index < signs.Length; index++)
        {
            if (signs[index] != other.signs[index]) changed++;
        }
        return changed;
    }

    /// <summary>Si <paramref name="other"/> montre le même contenu : même luminance d'ensemble, et presque tous les écarts
    /// au même endroit et dans le même sens.</summary>
    public bool Matches(ContentFingerprint other)
    {
        if (Math.Abs(Mean - other.Mean) > MostMeanShift) return false;
        var allowed = Math.Max(3, (int)Math.Floor(MostChangedEdges * Math.Max(Edges, other.Edges)));
        return Distance(other) <= allowed;
    }

    private static (int Start, int End) Span(int cell, int cells, int length)
    {
        var start = Math.Min(cell * length / cells, length - 1);
        var end = Math.Max(start + 1, Math.Min((cell + 1) * length / cells, length));
        return (start, end);
    }

    private static sbyte Sign(double difference) => difference > Margin ? (sbyte)1 : difference < -Margin ? (sbyte)-1 : (sbyte)0;
}

/// <summary>
/// La relecture d'une ancre aveugle (option B) : après une entrée dans sa fenêtre, ses tracés sont masqués ; une fois
/// l'entrée finie (<see cref="Settle"/>), la zone est relue une seule fois et comparée à l'empreinte de départ. Une
/// relecture par série d'entrées, jamais sans entrée, et au plus une toutes les <see cref="Spacing"/> : aucun flux continu.
/// </summary>
public sealed class BlindContentCheck(ContentFingerprint reference)
{
    /// <summary>Le temps sans nouvelle entrée avant de relire : un défilement ou un clic a fini de redessiner.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);
    /// <summary>Le plus court écart entre deux relectures de la même ancre.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(500);

    private DateTimeOffset judgedInput = DateTimeOffset.MinValue;
    private DateTimeOffset lastSample = DateTimeOffset.MinValue;
    private bool same = true;

    /// <summary>Combien de fois la zone a été relue.</summary>
    public int Samples { get; private set; }

    /// <summary>Si les tracés peuvent se montrer. <paramref name="lastInput"/> : la dernière entrée vue dans la fenêtre (null :
    /// aucune). <paramref name="sample"/> relit la zone, ou rend null quand elle ne peut pas être lue maintenant (couverte par
    /// une autre fenêtre, fenêtre déplacée ou redimensionnée) : les tracés restent masqués et la relecture attend.</summary>
    public bool Shows(DateTimeOffset? lastInput, DateTimeOffset now, Func<ContentFingerprint?> sample)
    {
        if (lastInput is not { } input || input <= judgedInput) return same;
        if (now - input < Settle || now - lastSample < Spacing) return false;
        var seen = sample();
        if (seen is null) return false;
        lastSample = now;
        Samples++;
        judgedInput = input;
        same = reference.Matches(seen);
        return same;
    }
}
