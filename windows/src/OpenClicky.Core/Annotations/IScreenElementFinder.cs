// Annotation contextuelle (livraison 1, étude docs/etudes/annotation-contextuelle.md) : ce dont les tracés ancrés ont
// besoin pour retrouver un élément réel de l'écran. L'annotation ne localise rien elle-même : la localisation (OCR, UI
// Automation, recalage) appartient à la compréhension de l'écran (0.13.2), qui fournit une implémentation de cette
// interface. En attendant, InterimTextElementFinder s'appuie sur l'OCR existant.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

/// <summary>Ce que Claude désigne : le texte visible (ou le nom accessible), un rôle facultatif ("button", "link", "text",
/// "header", "cell", "tab", "menu", "field", "image"), un point approximatif et une zone qui le contient, en pixels de la
/// capture (= unités du canevas de la scène de dessin).</summary>
/// <param name="Nth">Quand plusieurs éléments correspondent sans autre indice : lequel, dans l'ordre de lecture (0 = premier).</param>
public sealed record ElementQuery(string Text, string? Role = null, ScreenPoint? Near = null, ScreenRect? Within = null, int Nth = 0);

/// <summary>Un élément retrouvé. <paramref name="Target"/> est en pixels écran globaux, avec la précision réellement
/// obtenue (jamais plus) ; <paramref name="BoundsInScreenshot"/> est son rectangle en pixels de la capture, null quand on ne
/// connaît qu'un point ou une zone ; <paramref name="Source"/> dit d'où il vient ("ocr", "uia", "estimate"…), pour le journal.</summary>
public sealed record FoundElement(PointingTarget Target, ScreenRect? BoundsInScreenshot, string Source);

/// <summary>La recherche d'éléments sur une capture : préparée une fois par question (OCR, arbre UI Automation), pendant
/// que Claude écrit, puis interrogée pour chaque ancre de la réponse.</summary>
public interface IScreenElementFinder
{
    IScreenElementSession Begin(CompanionScreenCapture capture, CancellationToken cancellationToken);
}

public interface IScreenElementSession : IDisposable
{
    /// <summary>L'élément demandé, ou null quand rien ne correspond assez sûrement.</summary>
    Task<FoundElement?> FindAsync(ElementQuery query, CancellationToken cancellationToken);
}
