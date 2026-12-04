// Le bouton « Personnaliser votre expérience » de l’encoche (Mission G) : une étincelle ronde dans la bande, avec un petit
// point violet, seulement quand une suggestion attend. Il ouvre Paramètres › Général, où sont les cartes. Le nombre vient
// de la dernière lecture des suggestions (SetupSuggestionCenter.LastCount) : l’encoche s’ouvre sans toucher au disque.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using OpenClicky.Core.Setup;
using OpenClicky.Windows.Island;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Setup;

internal static class SetupIslandButton
{
    /// <summary>Le bouton, ou null quand aucune suggestion n’attend.</summary>
    public static FrameworkElement? Make(Action open) => Make(SetupSuggestionCenter.Shared?.LastCount ?? 0, open);

    public static FrameworkElement? Make(int count, Action open)
    {
        if (count <= 0) return null;
        var toolTip = SetupSuggestionTexts.IslandToolTip(count);
        var button = new IslandIconButton(Icons.Sparkle, 12, toolTip, open);
        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = DS.HUD.PointerBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 1, 0),
            IsHitTestVisible = false,
        };
        var holder = new Grid { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        holder.Children.Add(button);
        holder.Children.Add(dot);
        System.Windows.Automation.AutomationProperties.SetName(button, toolTip);
        return holder;
    }
}
