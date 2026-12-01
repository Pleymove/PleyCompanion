using System.Globalization;
using System.Text;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;
using Xunit.Abstractions;

namespace OpenClicky.Core.Tests.ScreenUnderstanding;

/// <summary>
/// The pointing bench (0.13.2, lot L0), deterministic and free: synthetic screens with their true rectangles (a file
/// explorer's command bar, a list whose rows all have « Modifier », icons with and without an accessible name, a cookie
/// banner, a settings page with accents), what the OCR and UI Automation would read on them (with OCR misreads), and the
/// model's estimate simulated as the true centre plus 30 to 150 px in a random direction, five draws per element with a
/// fixed seed. No real screen, no network, no Claude.
///
/// It compares the ask lane before 0.13.2 (Claude's raw point) with the shared locator, and fails when the locator gets
/// worse than the thresholds: elements with text pointed inside their rectangle ≥ 90 %, and a high confidence outside
/// the rectangle ≤ 2 %. The report goes to the test output and to pointing-bench.md next to the test assembly.
/// </summary>
public class PointingBenchTests(ITestOutputHelper output)
{
    public const double TextHitThreshold = 0.90;
    public const double FalseHighThreshold = 0.02;
    private const int DrawsPerElement = 5;
    private const int Seed = 1302;

    private enum Kind { Text, Repeated, Icon }

    /// <param name="Text">The visible text Claude would copy after the "|" (empty for an icon).</param>
    /// <param name="Label">Claude's short description.</param>
    private sealed record BenchElement(string Name, Kind Kind, ScreenRect Bounds, string Text, string Label, string? Request = null);

    private sealed record BenchScreen(string Name, IReadOnlyList<BenchElement> Elements, IReadOnlyList<ScreenTextLine> Lines, IReadOnlyList<AccessibleElementCandidate> Controls);

    private static CompanionScreenCapture Capture() =>
        new([1], "image/jpeg", "user's screen (cursor is here)", true, 1280, 720, new PixelRect(0, 0, 1280, 720), 1.0, "DISPLAY1", 1280, 720);

    private static ScreenTextLine Line(string text, ScreenRect box) => new(text, box);

    private static AccessibleElementCandidate Control(string role, string title, ScreenRect bounds, params string[] containers) =>
        new(role, title, containers, bounds.Center, bounds);

    /// <summary>The caption's box inside a control: centred, a bit smaller, as text sits in a button.</summary>
    private static ScreenRect TextBoxIn(ScreenRect control, string text) =>
        new(control.MidX - Math.Min(control.Width - 8, text.Length * 7) / 2, control.MidY - 7, Math.Min(control.Width - 8, text.Length * 7), 14);

    private static IReadOnlyList<BenchScreen> Screens()
    {
        var screens = new List<BenchScreen>();

        // 1. A file explorer's command bar (texts, buttons), one caption misread by the OCR (« Renommer » → « Rennmer »).
        {
            var names = new[] { "Nouveau", "Couper", "Copier", "Coller", "Renommer", "Partager", "Supprimer", "Trier", "Afficher" };
            var elements = new List<BenchElement>();
            var lines = new List<ScreenTextLine>();
            var controls = new List<AccessibleElementCandidate>();
            for (var index = 0; index < names.Length; index++)
            {
                var bounds = new ScreenRect(20 + index * 104, 64, 96, 32);
                elements.Add(new BenchElement($"explorateur/{names[index]}", Kind.Text, bounds, names[index], names[index].ToLowerInvariant()));
                lines.Add(Line(names[index] == "Renommer" ? "Rennmer" : names[index], TextBoxIn(bounds, names[index])));
                controls.Add(Control("Button", names[index], bounds, "Barre de commandes"));
            }
            lines.Add(Line("Ce PC > Documents", new ScreenRect(40, 120, 160, 14)));
            screens.Add(new BenchScreen("Explorateur", elements, lines, controls));
        }

        // 2. A list whose five rows each end with « Modifier »: the request names the row.
        {
            var rows = new[] { "Rapport annuel", "Budget 2027", "Planning équipe", "Factures", "Contrats" };
            var elements = new List<BenchElement>();
            var lines = new List<ScreenTextLine>();
            var controls = new List<AccessibleElementCandidate>();
            for (var index = 0; index < rows.Length; index++)
            {
                var top = 200 + index * 44;
                lines.Add(Line(rows[index], new ScreenRect(80, top + 12, rows[index].Length * 7, 14)));
                controls.Add(Control("Text", rows[index], new ScreenRect(80, top + 12, rows[index].Length * 7, 14), rows[index]));
                var button = new ScreenRect(900, top + 6, 90, 28);
                lines.Add(Line("Modifier", TextBoxIn(button, "Modifier")));
                controls.Add(Control("Button", "Modifier", button, rows[index]));
                elements.Add(new BenchElement($"liste/Modifier {rows[index]}", Kind.Repeated, button, "Modifier", "modifier",
                    $"comment je modifie la ligne {rows[index].ToLowerInvariant()}"));
            }
            screens.Add(new BenchScreen("Liste", elements, lines, controls));
        }

        // 3. Icons: three with an accessible name, two without any (only an estimate can be given).
        {
            var named = new (string Name, string Label, ScreenRect Bounds)[]
            {
                ("Paramètres", "paramètres", new ScreenRect(1220, 12, 32, 32)),
                ("Rechercher", "rechercher", new ScreenRect(1180, 12, 32, 32)),
                ("Notifications", "notifications", new ScreenRect(1140, 12, 32, 32)),
            };
            var elements = named.Select(icon => new BenchElement($"icônes/{icon.Name}", Kind.Icon, icon.Bounds, "", icon.Label)).ToList();
            var controls = named.Select(icon => Control("Button", icon.Name, icon.Bounds, "Barre de titre")).ToList();
            elements.Add(new BenchElement("icônes/engrenage sans nom", Kind.Icon, new ScreenRect(600, 400, 24, 24), "", "engrenage"));
            elements.Add(new BenchElement("icônes/crayon sans nom", Kind.Icon, new ScreenRect(640, 400, 24, 24), "", "crayon"));
            screens.Add(new BenchScreen("Icônes", elements, [Line("Mon application", new ScreenRect(20, 20, 120, 14))], controls));
        }

        // 4. A cookie banner: a sentence quoting the button sits nearer the estimate than the button itself.
        {
            var button = new ScreenRect(980, 600, 140, 36);
            var refuse = new ScreenRect(820, 600, 140, 36);
            var lines = new List<ScreenTextLine>
            {
                Line("En cliquant sur « Tout accepter », vous acceptez nos cookies.", new ScreenRect(260, 560, 520, 14)),
                Line("Tout accepter", TextBoxIn(button, "Tout accepter")),
                Line("Tout refuser", TextBoxIn(refuse, "Tout refuser")),
            };
            var controls = new List<AccessibleElementCandidate> { Control("Button", "Tout accepter", button), Control("Button", "Tout refuser", refuse) };
            var elements = new List<BenchElement>
            {
                new("bannière/Tout accepter", Kind.Text, button, "Tout accepter", "accepter"),
                new("bannière/Tout refuser", Kind.Text, refuse, "Tout refuser", "refuser"),
            };
            screens.Add(new BenchScreen("Bannière", elements, lines, controls));
        }

        // 5. A settings page: accents, a link, an entry whose UI Automation name is missing (OCR only).
        {
            var items = new (string Text, ScreenRect Bounds, bool HasControl)[]
            {
                ("Arrière-plan", new ScreenRect(300, 180, 400, 48), true),
                ("Couleurs", new ScreenRect(300, 232, 400, 48), true),
                ("Écran de verrouillage", new ScreenRect(300, 284, 400, 48), true),
                ("Thèmes", new ScreenRect(300, 336, 400, 48), false),
                ("Polices", new ScreenRect(300, 388, 400, 48), true),
            };
            var elements = new List<BenchElement>();
            var lines = new List<ScreenTextLine>();
            var controls = new List<AccessibleElementCandidate>();
            foreach (var item in items)
            {
                elements.Add(new BenchElement($"paramètres/{item.Text}", Kind.Text, item.Bounds, item.Text, item.Text.ToLowerInvariant()));
                lines.Add(Line(item.Text, new ScreenRect(item.Bounds.Left + 56, item.Bounds.MidY - 7, item.Text.Length * 7, 14)));
                if (item.HasControl) controls.Add(Control("ListItem", item.Text, item.Bounds, "Personnalisation"));
            }
            var link = new ScreenRect(300, 460, 150, 18);
            lines.Add(Line("Obtenir de l'aide", link));
            controls.Add(Control("Hyperlink", "Obtenir de l'aide", link));
            elements.Add(new BenchElement("paramètres/lien d'aide", Kind.Text, link, "Obtenir de l'aide", "aide"));
            screens.Add(new BenchScreen("Paramètres", elements, lines, controls));
        }
        return screens;
    }

    private sealed class Tally
    {
        public int Draws;
        public int RawHits;
        public int Hits;
        public int FalseHigh;
        public int Located;
        public readonly Dictionary<ElementSource, int> Sources = new();
    }

    [Fact]
    public async Task TheLocatorPointsInsideTheElementAndNeverClaimsAFalseFrame()
    {
        var random = new Random(Seed);
        var capture = Capture();
        var byKind = Enum.GetValues<Kind>().ToDictionary(kind => kind, _ => new Tally());
        var misses = new List<string>();
        foreach (var screen in Screens())
        {
            var snapshot = ScreenElementsSnapshot.Of(capture, screen.Lines, screen.Controls);
            foreach (var element in screen.Elements)
            {
                for (var draw = 0; draw < DrawsPerElement; draw++)
                {
                    var angle = random.NextDouble() * Math.PI * 2;
                    var distance = 30 + random.NextDouble() * 120;
                    var guess = new ScreenPoint(
                        Math.Clamp(element.Bounds.MidX + Math.Cos(angle) * distance, 0, 1279),
                        Math.Clamp(element.Bounds.MidY + Math.Sin(angle) * distance, 0, 719));
                    var found = await ElementLocator.LocateAsync(
                        new ElementQuery(element.Text, Near: guess, Label: element.Label, UserRequest: element.Request), snapshot);
                    var tally = byKind[element.Kind];
                    tally.Draws++;
                    if (Inside(element.Bounds, guess)) tally.RawHits++;
                    var point = found!.PointInScreenshot;
                    var hit = Inside(element.Bounds, point);
                    if (hit) tally.Hits++;
                    if (found.IsLocated) tally.Located++;
                    if (found.Confidence == PointingConfidence.High && !hit) tally.FalseHigh++;
                    tally.Sources[found.Source] = tally.Sources.GetValueOrDefault(found.Source) + 1;
                    if (!hit && found.IsLocated) misses.Add($"{element.Name}: {found.Resolution}");
                }
            }
        }

        var report = Report(byKind, misses);
        output.WriteLine(report);
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "pointing-bench.md"), report); }
        catch (IOException) { }

        var textual = new[] { byKind[Kind.Text], byKind[Kind.Repeated] };
        var textHitRate = textual.Sum(tally => tally.Hits) / (double)textual.Sum(tally => tally.Draws);
        var allDraws = byKind.Values.Sum(tally => tally.Draws);
        var falseHighRate = byKind.Values.Sum(tally => tally.FalseHigh) / (double)allDraws;
        Assert.True(textHitRate >= TextHitThreshold, $"elements with text pointed inside: {textHitRate:P1} < {TextHitThreshold:P0}\n{report}");
        Assert.True(falseHighRate <= FalseHighThreshold, $"high confidence outside the element: {falseHighRate:P1} > {FalseHighThreshold:P0}\n{report}");
        // An icon with no name and no text can only be estimated: it must never be claimed as found.
        Assert.Equal(byKind[Kind.Icon].Draws - 2 * DrawsPerElement, byKind[Kind.Icon].Located);
    }

    private static bool Inside(ScreenRect bounds, ScreenPoint point) =>
        point.X >= bounds.Left && point.X <= bounds.Right && point.Y >= bounds.Top && point.Y <= bounds.Bottom;

    private static string Report(Dictionary<Kind, Tally> byKind, List<string> misses)
    {
        static string Percent(int part, int whole) => whole == 0 ? "–" : (part / (double)whole).ToString("P0", CultureInfo.GetCultureInfo("fr-FR"));
        var text = new StringBuilder();
        text.AppendLine("# Banc d'essai du pointage (synthétique, déterministe)");
        text.AppendLine();
        text.AppendLine($"Graine {Seed}, {DrawsPerElement} estimations par élément, écart de 30 à 150 px. Sans écran réel, sans réseau, sans Claude.");
        text.AppendLine();
        text.AppendLine("| Type | Estimations | Avant (point brut de Claude) dans l'élément | Après (localisation partagée) dans l'élément | Confirmé | Confiance haute hors de l'élément |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var (kind, tally) in byKind)
        {
            var name = kind switch { Kind.Text => "Texte", Kind.Repeated => "Libellé répété", _ => "Icône" };
            text.AppendLine($"| {name} | {tally.Draws} | {Percent(tally.RawHits, tally.Draws)} | {Percent(tally.Hits, tally.Draws)} | {Percent(tally.Located, tally.Draws)} | {Percent(tally.FalseHigh, tally.Draws)} |");
        }
        text.AppendLine();
        text.AppendLine("Sources : " + string.Join(", ", byKind.Values.SelectMany(tally => tally.Sources)
            .GroupBy(pair => pair.Key).Select(group => $"{group.Key} {group.Sum(pair => pair.Value)}")));
        if (misses.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Confirmés mais hors de l'élément :");
            foreach (var miss in misses.Distinct()) text.AppendLine($"- {miss}");
        }
        return text.ToString();
    }
}
