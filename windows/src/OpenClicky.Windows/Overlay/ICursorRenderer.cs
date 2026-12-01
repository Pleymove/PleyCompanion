//
//  ICursorRenderer.cs
//  PleyCompanion 0.13.0
//
//  What the overlay needs from a pointer drawing: the element to place, its turn and its scale.
//  PointerTriangleView (the four inherited shapes) and PleyCursorView (the Éclat) implement it in
//  WPF; a later renderer (Windows.UI.Composition, "Curseur Pley 2") can implement it too and be
//  compared with them on the same probe (--pley-smoke-cursor).
//

using System.Windows;

namespace OpenClicky.Windows.Overlay;

public interface ICursorRenderer
{
    /// <summary>The element the overlay places on its canvas.</summary>
    FrameworkElement Visual { get; }

    /// <summary>Rotation of the tip, which points up at 0° (-35° at rest, the flight's tangent + 90° in flight).</summary>
    double RotationDegrees { get; set; }

    /// <summary>Uniform scale (the flight's swoop, the landing bounce, the breathing, docking).</summary>
    double FlightScale { get; set; }
}
