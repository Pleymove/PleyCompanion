# Réponses écrites de l’assistant

Mission 1 du 1er décembre 2026. Les réponses que l’assistant écrit à l’écran deviennent de vraies fenêtres flottantes, mises en forme en Markdown, construites sur les fenêtres de [Pley Notes](pley-notes.md). Aucun numéro de version n’est changé par cette mission : elle est intégrée dans une bêta par le fil d’intégration.

## Ce qui change pour la personne

| Avant (bêta 4) | Maintenant |
|---|---|
| Question tapée ou son coupé : réponse écrite à la main (police manuscrite Ink Free) sur le tableau du Professeur, ni déplaçable, ni copiable | Réponse dans une note flottante mise en forme, déplaçable, redimensionnable, personnalisable et au premier plan |
| Réponse longue : note temporaire en texte brut, symboles `##`, `**` et `|` visibles | Titres, gras, listes, cases à cocher, tableaux, code, citations et liens rendus |
| Le modèle lisait à voix haute les longues listes | Le modèle peut appeler `show_written_answer` : la réponse complète s’affiche et il ne dit qu’un court résumé |
| Copier donnait le texte avec sa syntaxe | Copier donne le texte propre et sa mise en forme (RTF) |

Les légendes courtes liées au pointage (`[POINT:…]`) ne changent pas : elles restent des bulles près du curseur et disparaissent seules. Une réponse écrite est une fenêtre qui reste jusqu’à ce qu’on la ferme ou qu’une autre réponse la remplace.

## Typographie

- **Inter** (SIL Open Font License 1.1) est embarquée dans l’application, en cinq fichiers réduits aux caractères latins : Regular, Medium, SemiBold, Bold et Italic ([Assets/Fonts](../src/OpenClicky.Windows/Assets/Fonts/README.md)). Elle n’est pas installée dans Windows. Inter a été dessinée pour l’écran : hauteur d’x élevée, chiffres tabulaires, lettres ambiguës bien distinctes (l, I, 1), et de vraies graisses intermédiaires pour la hiérarchie.
- **Segoe UI Variable** reste disponible dans le menu Police des notes (« Segoe UI Variable », avec la coupe « Display » pour les titres). Elle est plus étroite et plus proche du reste de Windows 11.
- **Choix par défaut** : Inter pour les réponses de l’assistant tant que la personne n’a pas enregistré une « apparence des nouvelles notes ». Si elle en a enregistré une, les réponses la suivent. Les notes personnelles gardent leur police par défaut. La sonde Windows capture la même réponse dans les deux polices (`answer-markdown-inter.png` et `answer-markdown-segoe.png`) pour comparer.
- **Hiérarchie** : titres à 1,5, 1,28 et 1,12 fois la taille du texte, en SemiBold ; interligne 1,5 ; espace avant les titres plus grand qu’après ; puces rondes, puis cercles et carrés pour les sous-listes, retrait proportionnel à la taille du texte ; code en Cascadia Mono sur un fond teinté ; citations avec une barre violette ; tableaux à en-tête teinté, colonnes alignées selon le Markdown. Les couleurs viennent du thème de la note (opaque, semi-transparente ou sans fond), avec un violet plus soutenu pour les liens sur un texte sombre.

## Comportement

- **Ne vole pas le clavier** : la fenêtre d’une réponse s’ouvre avec `WS_EX_NOACTIVATE`. On peut la déplacer, la redimensionner, l’épingler, la copier ou cocher une case sans quitter l’application utilisée. Elle ne prend le clavier que lorsqu’on modifie son texte (double-clic, crayon ou Ctrl + E), puis Échap revient à la mise en forme.
- **Position** : à droite de l’écran où se trouve la souris, sous le haut de la zone de travail, 440 px de large (520 avec un tableau), hauteur estimée selon le texte et limitée à 70 % de l’écran. Une fois déplacée, la note garde sa place comme toute note.
- **Garder** : « Garder » en fait une note conservée, comme avant. « Garde ta réponse en note » à la voix fonctionne toujours.
- **Liens** : seuls les liens `http` et `https` complets s’ouvrent, dans le navigateur par défaut. Les images et le HTML restent du texte.
- **Taille** : une réponse de plus de 20 000 caractères est tronquée avec une mention. L’analyse Markdown s’arrête à 200 000 caractères et 12 niveaux d’imbrication.

## Code

| Fichier | Rôle |
|---|---|
| `Core/Markdown/MarkdownParser.cs`, `MarkdownDocument.cs` | Lecteur Markdown sans dépendance (CommonMark courant et tableaux, cases et barré de GitHub), texte sans syntaxe pour la copie, cases à cocher modifiées dans le texte |
| `Core/Answers/WrittenAnswer.cs` | Outil `show_written_answer`, consigne du modèle, règle de choix entre parole seule, note flottante et tableau du Professeur |
| `Core/Companion/CompanionManager.Notes.cs`, `.AskLane.cs`, `.Realtime.cs` | Branchement de la réponse écrite dans le parcours d’une question |
| `Core/Notes/PleyNote.cs`, `PleyNotesService.cs` | Police Inter, champ `renderMarkdown`, apparence des réponses |
| `Windows/Theme/PleyFonts.cs`, `Windows/Assets/Fonts` | Inter embarquée |
| `Windows/Notes/NoteMarkdownView.cs` | Rendu WPF (FlowDocument), copie RTF |
| `Windows/Notes/NoteWindow.cs`, `NoteWindowManager.cs` | Vue mise en forme et texte brut, bouton copier, fenêtre sans activation, placement |
| `Windows/Notes/NotesProbe.cs` | Vérifications Windows et captures |

Aucun nouveau paquet NuGet.

## Vérifications

- Tests Core : `tests/OpenClicky.Core.Tests/Markdown/MarkdownParserTests.cs`, `Answers/WrittenAnswerTests.cs`, `Notes/AnswerNoteTests.cs`.
- Sonde Windows `--pley-smoke-notes`, étape « réponses écrites » : voir [pley-notes.md](pley-notes.md#vérifications).

## Limites connues

- Pas de coloration syntaxique dans les blocs de code.
- Les images Markdown ne sont pas affichées.
- Les réponses en mode conversation continue (temps réel) passent par la règle des réponses longues, car ce mode n’a pas l’outil `show_written_answer`.
