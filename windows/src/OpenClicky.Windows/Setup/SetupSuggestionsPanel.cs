// Les cartes « Personnaliser votre expérience » (Mission G), dessinées avec les composants de la fenêtre des paramètres
// (Ui, SettingsLook) pour avoir le même graphite et violet que les autres lignes. Une carte : un pictogramme dans une
// pastille violette, le titre et le bénéfice, le bouton d’action, une petite croix qui la masque durablement. Aucune
// animation : rien à couper quand « Réduire les animations » est actif.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Setup;
using OpenClicky.Windows.AppWindow;

namespace OpenClicky.Windows.Setup;

internal static class SetupSuggestionsPanel
{
    private const string FluentIcons = "Segoe Fluent Icons, Segoe MDL2 Assets";

    /// <summary>Les cartes, puis le lien « Réafficher » quand des cartes ont été masquées.</summary>
    /// <param name="act">Le bouton d’une carte.</param>
    /// <param name="dismiss">La croix d’une carte.</param>
    /// <param name="showAgain">« Réafficher les suggestions ».</param>
    public static StackPanel Build(IReadOnlyList<SetupSuggestion> cards, int dismissedCount, string query,
        Action<SetupSuggestion> act, Action<SetupSuggestion> dismiss, Action showAgain)
    {
        var stack = new StackPanel();
        foreach (var card in cards) stack.Children.Add(Card(card, query, act, dismiss));
        if (cards.Count == 0)
        {
            stack.Children.Add(Ui.Card(Ui.Row(dismissedCount > 0 ? "Suggestions masquées" : SetupSuggestionTexts.AllSetTitle,
                dismissedCount > 0 ? "Vous avez masqué toutes les suggestions. Elles restent disponibles si vous changez d’avis." : SetupSuggestionTexts.AllSetDetail,
                query, null)));
        }
        if (dismissedCount > 0)
        {
            var link = Ui.LinkButton(dismissedCount == 1 ? $"{SetupSuggestionTexts.ShowAgainLabel} (1 masquée)" : $"{SetupSuggestionTexts.ShowAgainLabel} ({dismissedCount} masquées)", showAgain);
            link.Margin = new Thickness(4, 6, 0, 2);
            Ui.AutomationProperties(link, SetupSuggestionTexts.ShowAgainLabel);
            stack.Children.Add(link);
        }
        return stack;
    }

    public static Border Card(SetupSuggestion card, string query, Action<SetupSuggestion> act, Action<SetupSuggestion> dismiss)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 140 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        badge.SetResourceReference(Border.BackgroundProperty, SettingsLook.AccentTint);
        var glyph = new TextBlock { Text = card.Glyph, FontFamily = new FontFamily(FluentIcons), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.Accent);
        badge.Child = glyph;
        grid.Children.Add(badge);

        var text = Ui.TitleAndDetail(card.Title, card.Benefit, query, titleWeight: FontWeights.SemiBold);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var action = Ui.Button(card.ActionLabel, () => act(card),
            card.Kind == SetupSuggestionKind.Discover ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary);
        action.Margin = new Thickness(16, 0, 8, 0);
        action.VerticalAlignment = VerticalAlignment.Center;
        Ui.AutomationProperties(action, card.ActionLabel, card.Title);
        Grid.SetColumn(action, 2);
        grid.Children.Add(action);

        var close = CloseButton(card.DismissName, () => dismiss(card));
        Grid.SetColumn(close, 3);
        grid.Children.Add(close);

        var border = Ui.Card(grid, new Thickness(14, 12, 10, 12));
        border.Margin = new Thickness(0, 0, 0, 6);
        return border;
    }

    /// <summary>La petite croix : discrète au repos, visible au survol et au clavier.</summary>
    private static Button CloseButton(string spokenName, Action onClick)
    {
        var cross = new TextBlock { Text = "", FontFamily = new FontFamily(FluentIcons), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        cross.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.TextSecondary);
        var surface = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Child = cross };
        var button = new Button
        {
            Content = surface,
            Template = Ui.TransparentButtonTemplate(),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = "Masquer",
            Focusable = true,
            IsTabStop = true,
        };
        Ui.AutomationProperties(button, spokenName);
        void Hover(bool on)
        {
            if (on) surface.SetResourceReference(Border.BackgroundProperty, SettingsLook.SubtleFill);
            else surface.Background = Brushes.Transparent;
            cross.SetResourceReference(TextBlock.ForegroundProperty, on ? SettingsLook.TextPrimary : SettingsLook.TextSecondary);
        }
        button.MouseEnter += (_, _) => Hover(true);
        button.MouseLeave += (_, _) => Hover(false);
        button.GotKeyboardFocus += (_, _) => Hover(true);
        button.LostKeyboardFocus += (_, _) => Hover(false);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>L’avis « Un fournisseur IA est nécessaire » en tête d’une section : l’explication et le bouton qui le règle.</summary>
    public static Border RequirementNotice(MissingRequirement missing, string query, Action configure)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 140 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new TextBlock { Text = "", FontFamily = new FontFamily(FluentIcons), FontSize = 16, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        info.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.Accent);
        grid.Children.Add(info);
        var text = Ui.TitleAndDetail(missing.Title, missing.Explanation, query, titleWeight: FontWeights.SemiBold);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var button = Ui.Button(missing.ActionLabel, configure, Wpf.Ui.Controls.ControlAppearance.Primary);
        button.Margin = new Thickness(16, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(button, 2);
        grid.Children.Add(button);
        var card = Ui.Card(grid);
        card.SetResourceReference(Border.BorderBrushProperty, SettingsLook.Accent);
        return card;
    }
}
