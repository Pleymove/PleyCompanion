# Composants Pley · système visuel commun

Mission 8 (refonte visuelle), 2 décembre 2026. Ce document est la référence de toutes les fenêtres de PleyCompanion : launcher, paramètres, notes, extraits, presse-papiers, liens rapides, dessins, menus et notifications. Il complète [premium-launcher.md](premium-launcher.md), qui a introduit les ressources `Pley.*` en 0.12.6.

## Où sont les composants

| Fichier | Rôle |
|---|---|
| `src/OpenClicky.Windows/Theme/PleyPremium.xaml` | Ressources de la 0.12.6 (surfaces, texte, accent, menus). **Jamais renommées, supprimées ni changées de sens.** |
| `src/OpenClicky.Windows/Theme/PleyComponents.xaml` | Composants communs. Fusionne `PleyPremium.xaml`. Seulement de **nouvelles** clés. |
| `src/OpenClicky.Windows/Theme/PleyTheme.cs` | Chargement depuis le code, messages (`PleyTheme.Message`), boutons (`PleyTheme.MakeButton`). |
| `src/OpenClicky.Windows/Theme/PleyToast.cs` | Notification premium (`PleyToast.Show`). |
| `src/OpenClicky.Windows/Theme/PleyAppearance.cs` | Contraste élevé et « Réduire les animations », pour les clés 0.12.6 et les nouvelles. |
| `src/OpenClicky.Core/Appearance/PleyDesignTokens.cs` | Valeurs des couleurs et paires texte/fond à garder lisibles, testées dans Core. |
| `src/OpenClicky.Windows/Theme/PleyGallery.cs` | La galerie : tous les composants sur une page, avec le nom de leur ressource. |

**Voir la galerie** : `PleyCompanion.exe --pley-gallery` (fenêtre graphite, Échap pour fermer). La CI la dessine à chaque PR avec `--pley-smoke-gallery` (artefact `windows-x64-gallery`, 100, 125, 150 et 200 %, plus une version contraste élevé).

## Utiliser les composants

Fenêtre XAML :

```xml
<Window.Resources>
 <ResourceDictionary>
  <ResourceDictionary.MergedDictionaries>
   <ResourceDictionary Source="../Theme/PleyComponents.xaml"/>
  </ResourceDictionary.MergedDictionaries>
 </ResourceDictionary>
</Window.Resources>
…
<TextBox Style="{StaticResource Pley.Field.Search}" Tag="Rechercher un extrait…"/>
<Button Style="{StaticResource Pley.Button.Primary}" Content="Enregistrer"/>
```

Fenêtre construite en code :

```csharp
PleyTheme.Install(this, reduceMotion);            // composants + contraste élevé + animations
var save = PleyTheme.MakeButton("Pley.Button.Primary", "Enregistrer");
panel.Children.Add(PleyTheme.Message(PleyMessageKind.Error, "Le téléchargement a échoué",
    "Vérifiez votre connexion, puis réessayez. Vos réglages n’ont pas changé."));
PleyToast.Show(PleyMessageKind.Success, "Sauvegarde terminée", "142 notes enregistrées dans Documents.");
```

Appeler `PleyAppearance.Apply` à nouveau quand Windows change de couleurs (`SystemParameters.StaticPropertyChanged`) ou quand le réglage « Réduire les animations » change, comme le font déjà les fenêtres Extraits et Presse-papiers.

## Couleurs

Toutes les couleurs passent par `DynamicResource`, pour que le contraste élevé les remplace par les couleurs système.

| Clé | Valeur | Usage |
|---|---|---|
| `Pley.Surface`, `.Raised`, `.Hover` | `#17161E`, `#211F2B`, `#292635` | Fond de fenêtre, champs et cartes, survol (0.12.6) |
| `Pley.Text`, `.Secondary`, `.Tertiary` | `#F5F2FC`, `#BBB4CD`, `#8F88A3` | Texte, explication, indication et légende |
| `Pley.Accent`, `Pley.Focus`, `Pley.Selection` | `#C5ACFF`, `#D6C4FF`, `#39304F` | Icônes et liens, anneau de focus, sélection (0.12.6) |
| `Pley.Accent.Fill`, `.Fill.Hover`, `.OnFill` | `#C5ACFF`, `#D6C4FF`, `#17161E` | Bouton principal, interrupteur activé, case cochée |
| `Pley.Danger`, `.Fill`, `.Fill.Hover`, `.OnFill`, `.Surface` | `#F07A7E`, `#C93A45`, `#B02C38`, `#FFFFFF`, `#2C1A22` | Actions destructives, erreurs |
| `Pley.Warning`, `.Surface` | `#F2B35B`, `#2B2419` | Avertissements |
| `Pley.Success`, `.Surface` | `#7FD8A6`, `#18291F` | Réussites |
| `Pley.Info.Surface` | `#262036` | Messages d’information |
| `Pley.Overlay.Scrim` | `#99000000` | Voile derrière une boîte de dialogue |

Chaque paire texte/fond de `PleyDesignTokens.Pairs` atteint au moins 4,5:1 (3:1 pour l’anneau de focus et les bordures sélectionnées). Les tests `PleyDesignTokensTests` le vérifient, et la sonde vérifie que le XAML garde les mêmes valeurs. Pour ajouter une couleur : l’ajouter aux deux fichiers et ajouter ses paires.

## Typographie

Inter, compilée dans l’application (`Assets/Fonts`, licence SIL OFL 1.1), avec Segoe UI Variable derrière elle pour les caractères manquants.

| Style | Taille | Usage |
|---|---|---|
| `Pley.Heading.Display` | 26 demi-gras | Titre d’une fenêtre ou d’une page |
| `Pley.Heading.Title` | 18 demi-gras | Titre d’une carte, d’un élément ouvert |
| `Pley.Heading.Section` | 11 demi-gras, tertiaire | Titre de section, en capitales dans le texte |
| `Pley.Body`, `Pley.Body.Secondary` | 14 | Texte courant, explication |
| `Pley.Label` | 12 demi-gras | Étiquette de champ |
| `Pley.Caption` | 12 | Légende (0.12.6) |

Familles : `Pley.Font.Ui`, `Pley.Font.Display` (Inter) et `Pley.Font.Code` (Cascadia Mono). `Pley.Font` (Segoe UI Variable, 0.12.6) reste valable pour les fenêtres pas encore migrées.

## Icônes

Segoe Fluent Icons, avec repli Segoe MDL2 Assets (`Pley.Icons`). Un pictogramme par sens, partout : `Pley.Glyph.Search`, `.Add`, `.Edit`, `.Delete`, `.Copy`, `.Paste`, `.Close`, `.Settings`, `.Favorite`, `.Info`, `.Warning`, `.Error`, `.Success`, `.Folder`, `.Link`, `.Note`, `.Microphone`, etc. (liste complète dans la galerie). Style `Pley.Icon` pour un pictogramme seul ; un bouton d’icône a toujours un nom pour les lecteurs d’écran (`AutomationProperties.Name`).

## Composants

| Clé | Contrôle | Remarques |
|---|---|---|
| `Pley.Button.Primary` | Button | Une seule action principale par zone |
| `Pley.Button.Secondary`, `.Ghost` | Button | Actions secondaires, discrètes |
| `Pley.Button.Danger` | Button | Suppression : toujours précédée d’une confirmation ou suivie d’« Annuler » |
| `Pley.Button.Icon`, `.TitleBar` | Button | 32 × 32 et 40 × 34 |
| `Pley.Chip`, `Pley.ChoiceChip` | Button, ToggleButton | Filtres et étiquettes |
| `Pley.Field`, `Pley.Field.Search` | TextBox | `Tag` = texte d’indication affiché quand le champ est vide |
| `Pley.Switch`, `Pley.CheckBox` | ToggleButton, CheckBox | |
| `Pley.ListRow` | ListBoxItem | Survol, sélection bordée, focus clavier |
| `Pley.Card`, `Pley.Badge`, `Pley.Separator` | Border, Separator | |
| `Pley.ProgressBar`, `Pley.ToolTip` | ProgressBar, ToolTip | |
| `Pley.Message`, `.Success`, `.Warning`, `.Error` | Border | Construits par `PleyTheme.Message` |
| `Pley.Toast` | Border | Construit par `PleyToast.Show` |
| `Pley.Menu`, `Pley.MenuItem`, `Pley.Scrollbar`, `Pley.QuietButton`, `Pley.Keycap` | | 0.12.6, inchangés |

États communs à tous les boutons : léger voile au survol et à l’appui, anneau de focus `Pley.Focus` à l’extérieur, demi-opacité quand le bouton est désactivé.

## Messages d’erreur

Un message dit **ce qui s’est passé**, puis **quoi faire**, en français simple, sans code d’erreur ni texte d’exception (ceux-ci vont dans `app.log`, sans données personnelles). Il rassure quand c’est vrai (« Vos réglages n’ont pas changé »). Il vouvoie, comme le reste de l’application, et propose au plus une action. Les messages d’erreur sont annoncés tout de suite aux lecteurs d’écran, les autres poliment.

## Notifications

`PleyToast.Show` remplace les bulles Windows de l’icône de notification : carte graphite en bas à droite de la zone de travail, au-dessus de la barre des tâches, trois au plus à l’écran. Elle ne prend jamais le focus et n’apparaît pas dans Alt + Tab. Elle se ferme seule après 6 s (10 s avec une action), et le délai s’arrête tant que la souris est dessus. Elle apparaît en fondu seulement si les animations sont permises.

## Animations

Discrètes et courtes : `Pley.Motion.Fast` (120 ms) pour les changements d’état, `Pley.Motion.Toast` (180 ms) pour les notifications. Aucune animation si Windows les désactive, si « Réduire les animations » est activé, ou en contraste élevé (`PleyAppearance.GetMotionEnabled`).

## Contraste élevé

`PleyAppearance.Apply` remplace chaque couleur par une couleur système : fonds `Window`, texte `WindowText`, remplissages et sélection `Highlight`, texte sur remplissage `HighlightText`. Aucune couleur graphite ou violette ne reste. La galerie est dessinée dans ce mode par la CI (`galerie-contraste-eleve-100.png`).

## Migrer une fenêtre

1. Fusionner `PleyComponents.xaml` (ou `PleyTheme.Install` en code).
2. Remplacer les styles locaux qui copient un composant (`Snippets.Field`, `Clips.Switch`…) par la clé commune.
3. Remplacer les couleurs codées en dur par des clés `Pley.*`.
4. Passer les textes en `Pley.Font.Ui` (Inter).
5. Vérifier les textes en français, les noms des boutons d’icône et les messages d’erreur.
6. Captures avant/après à 100, 125, 150 et 200 % dans la PR.
