# Rendu Markdown dans Pley Notes

Étude demandée par Pierre le 1er décembre 2026, après la 0.13.0-beta.3. Elle ne modifie pas le code.

## 1. Objectif

Afficher dans une note les titres, le gras, l’italique, les listes, les cases à cocher, les liens et le code, sans perdre ce qui marche déjà : édition libre, sélection et copie, mode sans fond avec halo, sauvegarde automatique.

## 2. Existant

- Une note est un `TextBox` WPF ordinaire (`windows/src/OpenClicky.Windows/Notes/NoteWindow.cs`). Le texte est enregistré tel quel dans `notes.json` (`Core/Notes/PleyNotesStore.cs`).
- Les réponses de l’assistant gardées dans une note (`PleyNotesService.ShowAnswer`, `KeepLastAnswer`) arrivent souvent en Markdown. Aujourd’hui on y voit donc `**`, `#` et `-` bruts.
- Le dépôt ne contient aucun moteur de rendu Markdown. `Core/Updates/UpdateText.NotesPlainText` ne fait que retirer la syntaxe des nouveautés de version.
- Le mode sans fond repose sur des `DropShadowEffect` posés sur le texte et sur sa grille, et depuis la bêta 5 sur une couleur automatique qui suit le fond (`Core/Notes/NoteBackdrop.cs`).

## 3. Options étudiées

| Option | Avantages | Limites |
|---|---|---|
| A. Deux vues : lecture rendue, écriture brute | Le texte reste du Markdown pur, sans perte à l’aller-retour. Un `FlowDocument` WPF garde le halo, la couleur automatique et la sélection. Coût faible, rien à télécharger | Il faut un clic ou une touche pour passer en édition |
| B. Éditeur riche (`RichTextBox`) en direct | Rendu pendant la frappe | Conversion Markdown ↔ document riche avec pertes, curseur et annulation fragiles, beaucoup de code |
| C. WebView2 | Rendu complet (tableaux, code coloré) | Un WebView2 ne peut pas être transparent dans une fenêtre WPF `AllowsTransparency` : le mode sans fond et le halo disparaissent. Environ 80 Mo de mémoire en plus par note ouverte |
| D. Paquet NuGet Markdig (BSD-2) avec un rendu WPF maison | Analyse complète et éprouvée | Nouvelle dépendance à justifier. Notre besoin (une dizaine de règles) ne l’exige pas |

## 4. Recommandation

L’option A, avec un petit analyseur dans Core et sans nouveau paquet.

- **Lecture** : quand la note n’a pas le focus, elle montre le rendu. Les cases à cocher se cochent d’un clic, ce qui change `[ ]` en `[x]` dans le texte. Un lien s’ouvre avec Ctrl + clic.
- **Écriture** : un clic dans le texte, ou Entrée, montre le Markdown brut à l’endroit cliqué. Échap ou un clic ailleurs revient au rendu.
- **Réglage par note** dans le menu « … » : « Afficher le Markdown mis en forme ». Il est activé par défaut pour les réponses de l’assistant et désactivé pour le Bloc-notes importé, qui reste en texte simple.

## 5. Spécification

- **Core**, `Core/Notes/NoteMarkdown.cs` : il transforme le texte en blocs (titre 1 à 3, paragraphe, élément de liste à puces ou numérotée, case à cocher avec sa position dans le texte, bloc de code, citation, ligne) et chaque bloc en segments (normal, gras, italique, code, lien). Il est pur et testable. Il n’interprète ni HTML ni images, ce qui exclut toute requête réseau.
- **Core**, `NoteMarkdown.ToggleCheckbox(text, offset)` renvoie le texte modifié. Le service sauvegarde.
- **Windows**, `Notes/NoteMarkdownView.cs` : il convertit les blocs en `FlowDocument` (styles `Pley.*`, police et taille de la note, couleur de la note ou couleur automatique) dans un `FlowDocumentScrollViewer` placé au-dessus du `TextBox` dans `contentGrid`. Le halo, posé sur la grille, s’applique donc aux deux vues.
- **Données** : `NoteWindowState.RenderMarkdown` (booléen facultatif, absent des anciens fichiers). Le texte de la note ne change jamais de format.
- **Une seule PR** : Core et ses tests, puis la vue Windows, le menu et une étape de la sonde Notes.

## 6. Critères d’acceptation

- Tests Core : chaque règle, le texte non Markdown rendu à l’identique, les cases cochées et décochées, le texte inchangé après un aller-retour lecture/écriture, `<script>` et `![image](http…)` affichés comme du texte.
- Sonde Windows : une réponse en Markdown s’affiche rendue (capture), un vrai clic sur une case la coche et l’enregistre, un vrai clic dans le texte passe en écriture, Échap revient au rendu. Captures en mode sans fond sur fond clair et sombre.
- Mesure : l’ouverture d’une note de 5 000 caractères reste sous 50 ms de plus qu’aujourd’hui.
- À vérifier par Pierre sur son PC : écrire une liste de courses avec des cases, cocher, fermer et rouvrir.

## 7. Risques et questions ouvertes

- Pour Pierre : faut-il le rendu par défaut pour toutes les nouvelles notes, ou seulement pour les réponses de l’assistant ? La recommandation est de commencer par les réponses de l’assistant.
- La sélection dans la vue rendue copie le texte sans la syntaxe. Pour copier le Markdown, il faut passer en écriture. Le menu « Copier » copiera toujours le texte brut.
- Les tableaux Markdown restent en texte brut dans un premier temps.

## 8. Sources

- Code lu sur la branche d’intégration `claude/project-thread-6zo4d3`, commit 702b8ea.
- Transparence des contrôles WebView2 dans WPF : limite connue de l’« airspace » (WebView2 s’affiche dans sa propre fenêtre Win32). À revérifier si l’option C revient un jour.
