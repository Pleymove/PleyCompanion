# Pley Notes et fournisseurs du launcher

Pley Notes remplace le bloc-notes unique de l’encoche par de vraies notes rapides, inspirées de Raycast. Ce document décrit le fonctionnement, la conservation des données et le contrat commun des fournisseurs du launcher, utilisé aussi par les liens rapides et les extraits.

## Ce que fait Pley Notes

- **Plusieurs notes**, chacune avec un titre (facultatif : la première ligne sert de titre) et un texte.
- **Alt + Espace** : « Nouvelle note », capture rapide en tapant `note acheter du pain` (ou `n …`), recherche instantanée dans les titres et les textes, sans tenir compte des accents. Entrée ouvre la note, Ctrl + Entrée copie son texte. `notes` liste toutes les notes, `corbeille` liste les notes supprimées pour les restaurer.
- **Fenêtres flottantes** : déplacement par l’en-tête, redimensionnement par les bords, fond opaque, semi-transparent ou sans fond, contour affiché ou masqué indépendamment du fond, cinq polices, huit couleurs de texte et une taille réglable (Ctrl + plus, Ctrl + moins, Ctrl + 0). Le texte se sélectionne, se modifie et se copie normalement, y compris sans fond.
- **Toujours au premier plan** par défaut pour toute nouvelle note (depuis la bêta 4). Le bouton épingle, Ctrl + P ou « Toujours au premier plan » dans le menu « … » le désactivent pour cette note seulement, et ce choix est gardé.
- **Sans fond, le texte reste lisible** : chaque lettre reçoit un halo de la luminosité opposée (sombre pour un texte clair, clair pour un texte sombre), en deux épaisseurs, pour se détacher d’un fond clair, sombre ou chargé. L’en-tête et un voile léger n’apparaissent qu’au survol.
- **Couleur automatique selon le fond** (depuis la bêta 5) : sans fond et avec la couleur « Automatique », le texte devient sombre au-dessus d’une page claire et redevient clair au-dessus d’une page sombre. La note lit une bande de 6 pixels juste autour de ses bords (jamais son propre texte), toutes les 1,5 s et après un déplacement ; la moyenne est calculée par `Core/Notes/NoteBackdrop.cs` (deux seuils, 0,40 et 0,25, pour éviter le clignotement) et les pixels sont aussitôt oubliés : rien n’est gardé ni envoyé. Avec « Ne pas regarder l’écran », cette lecture s’arrête et le texte garde sa couleur. La sonde Windows vérifie le texte sombre sur fond clair et clair sur fond sombre.
- **Mise en forme Markdown** (depuis la mission « Réponses écrites ») : une note peut s’afficher mise en forme, avec titres, gras, italique, listes, cases à cocher, tableaux, code, citations et liens. Un double-clic, le bouton crayon ou Ctrl + E ouvre le texte brut ; Échap ou un clic en dehors revient à la mise en forme. Les réponses de l’assistant sont mises en forme par défaut, les notes personnelles restent en texte brut tant que la personne n’a pas coché « Afficher la mise en forme (Markdown) » dans le menu « … ». Cliquer sur une case coche la tâche dans le texte. Détails : [reponses-ecrites.md](reponses-ecrites.md).
- **Barre de mise en forme légère** (mission de nuit du 1er décembre) : pendant l’écriture d’une note mise en forme, une rangée de boutons écrit les signes Markdown dans le texte : gras (Ctrl + B), italique (Ctrl + I), titre (Ctrl + Maj + T), liste à puces (Ctrl + Maj + L), liste numérotée (Ctrl + Maj + N), case à cocher (Ctrl + Maj + C), code (Ctrl + Maj + K) et lien (Ctrl + K). Entrée à la fin d’un élément de liste continue la liste, Entrée sur un élément vide la termine, Ctrl + Entrée coche ou décoche la case de la ligne. Chaque changement s’annule en une fois avec Ctrl + Z. La note reste du texte brut lisible partout.
- **Markdown pour les notes personnelles, au choix** : « Mise en forme Markdown pour les nouvelles notes » dans le menu « … » l’active pour les prochaines notes ; « Utiliser cette apparence pour les nouvelles notes » emporte aussi ce choix. Les réponses de l’assistant restent toujours mises en forme.
- **Favoris** : Ctrl + D, ou « Ajouter aux favoris » dans le menu « … » ou dans le menu d’actions d’Alt + Espace (Ctrl + K). Les favoris passent en tête dans Alt + Espace (★), et `favoris` les liste.
- **Étiquettes** : un `#mot` écrit dans le texte est une étiquette (pas un titre `# Titre`, ni `#1`, ni une couleur, ni du code). Taper `#courses` dans Alt + Espace ne montre que les notes qui la portent ; `#cou` montre aussi les notes dont une étiquette commence ainsi.
- **Recherche** : tous les mots, dans n’importe quel ordre, dans le titre, le texte ou les étiquettes, sans tenir compte des accents. La ligne trouvée s’affiche sous le titre pour voir pourquoi la note correspond.
- **Aperçu dans Alt + Espace** : la note sélectionnée s’affiche dans le volet de droite (texte brut, jamais interprété) avec la date de modification, ses étiquettes et, s’il y a lieu, « Favori » ; Ctrl + Y l’agrandit. Une note mise en favori du lanceur, en alias ou en raccourci global est retrouvée par son identifiant, même renommée. La ligne « Nouvelle note : texte tapé » n’est jamais mémorisée par le lanceur.
- **Export** : « Exporter en Markdown (.md)… » ou « Exporter en texte (.txt)… » (menu « … » ou Ctrl + K dans Alt + Espace) demande où enregistrer le fichier, en UTF-8. Le texte brut enlève les signes Markdown.
- **Notes ouvertes** : « Ranger les notes ouvertes » les place côte à côte à droite de l’écran, sans chevauchement et sans changer leur taille ; « Fermer toutes les notes » ferme les fenêtres sans supprimer les notes. Les deux sont dans le menu « … » (dès deux notes ouvertes) et dans Alt + Espace (`notes`, `ranger`, `fermer toutes`).
- **Copier** : le bouton copier met le texte sans la syntaxe Markdown et la version mise en forme (RTF, collée telle quelle dans Word, Outlook ou OneNote). Le menu « … » propose aussi « Copier le texte Markdown ».
- **Aperçu immédiat** : dans les menus Fond et Texte, survoler un choix (ou le sélectionner au clavier) l’affiche sur la note sans l’enregistrer. Fermer le menu sans choisir revient à l’apparence enregistrée.
- **Apparence des nouvelles notes** : « Utiliser cette apparence pour les nouvelles notes » dans le menu « … » enregistre le fond, le contour, la police, la taille, la couleur et le premier plan pour les prochaines notes. Les notes existantes gardent la leur.
- **Sauvegarde automatique** sur ce PC, un instant après la dernière modification, et à la fermeture.
- **Réouverture** au démarrage des notes ouvertes quand PleyCompanion a été quitté, à leur place.
- **Fermer n’est pas supprimer** : la croix ferme la fenêtre et garde la note. « Supprimer la note… » demande confirmation et place la note dans la corbeille pendant 30 jours.
- **Encoche** : le bloc-notes de l’encoche est désormais la note « Bloc-notes », retrouvable dans Alt + Espace.

## Voix et réponses de l’assistant

Les commandes de note sont reconnues sur le PC, avant tout envoi à un fournisseur IA :

| Phrase | Effet |
|---|---|
| « Crée une note : acheter du pain » | Nouvelle note, ouverte |
| « Crée une note intitulée Courses : du pain » | Nouvelle note avec titre |
| « Prends note que la réunion est à 15 h » | Nouvelle note |
| « Ajoute à la note Courses : des œufs » | Texte ajouté à la fin de « Courses » |
| « Complète la note Courses avec des œufs » | Idem |
| « Ouvre la note Courses » | Ouvre sa fenêtre |
| « Garde ta réponse en note » | La dernière réponse devient une note conservée |

Une note personnelle n’est jamais remplacée par l’assistant : il peut seulement ajouter du texte à la fin, à la demande de la personne (`PleyNotesStore.ReplaceContent` refuse sinon). Si la note demandée n’est pas trouvée, rien n’est modifié et la bulle le dit.

Les réponses courtes restent dans la bulle près du curseur. Une réponse **écrite** s’affiche dans une note flottante **temporaire**, mise en forme, sans prendre le clavier de l’application utilisée :

- quand le modèle appelle l’outil `show_written_answer` (étapes, liste, tableau, code, texte à copier, ou réponse trop longue à dire) : il ne prononce alors qu’un court résumé ;
- quand la réponse parlée est longue (au moins 320 caractères ou 4 lignes) ou structurée (titre, liste d’au moins deux éléments, tableau, code, citation), avec la préférence `notes.longAnswersInNote` (activée par défaut) ;
- quand le Professeur est activé et que la personne ne peut pas entendre la réponse (question tapée, son coupé ou très bas) : la note remplace l’écriture manuscrite du Professeur, qui ne sert plus que si les notes ne sont pas disponibles.

Elle devient une note conservée si la personne clique sur « Garder », la modifie ou l’épingle. Sinon, la réponse suivante la remplace, et sa fermeture l’envoie à la corbeille. Une leçon ou un dessin du Professeur qui montre déjà la réponse a priorité, sauf si le modèle a demandé une réponse écrite. Les légendes courtes du pointage restent des bulles près du curseur : elles ne deviennent jamais des notes.

### Interface pour les autres composants

Les composants qui affichent du texte de l’assistant (bulles du curseur, tableau du Professeur, scène de dessin) peuvent proposer « Garder en note » sans dépendre des fenêtres :

```csharp
OpenClicky.Core.Notes.AnswerNotes.Current?.Keep(titre, texte);        // note conservée, ouverte
OpenClicky.Core.Notes.AnswerNotes.Current?.ShowAnswer(question, texte); // note temporaire
```

`AnswerNotes.Current` vaut `null` dans les tests et les outils.

## Données et conservation

- Fichier : `%LOCALAPPDATA%\PleyCompanion\Notes\notes.json` (format versionné, champ `version`).
- À la première ouverture, `Notes\notes.txt` (bloc-notes de l’encoche jusqu’à la 0.12.10) est importé dans la note « Bloc-notes ». **Ce fichier n’est ni modifié ni supprimé** : revenir à une version antérieure le retrouve tel quel.
- Un `notes.json` illisible est d’abord copié en `notes.json.illisible-<date>`, puis un message s’affiche dans les notes.
- Un `notes.json` écrit par une version plus récente est lu mais jamais réécrit.
- Bêta 4 : chaque fenêtre gagne `showBorder` et `textColor`, et le fichier gagne `newNoteLook` seulement si la personne a enregistré une apparence. Les notes de la bêta 3 se lisent sans changement : contour affiché, couleur du thème, premier plan tel qu’il était.
- Mission de nuit : chaque note peut gagner `isFavorite: true` (absent sinon), et `newNoteLook` peut gagner `renderMarkdown`. Les étiquettes ne sont pas enregistrées à part : elles sont lues dans le texte. Une version plus ancienne lit le fichier et ignore ces champs.
- Réponses écrites : chaque fenêtre peut gagner `renderMarkdown` (`true` ou `false`), seulement si la personne a changé l’affichage. Absent, une réponse de l’assistant est mise en forme et une note personnelle reste en texte brut : les fichiers existants se lisent sans changement. Les réponses utilisent la police Inter tant qu’aucune apparence des nouvelles notes n’a été enregistrée (sinon, cette apparence).
- La corbeille garde les notes supprimées 30 jours.
- Rien ne quitte le PC.

## Contrat des fournisseurs du launcher

Fichier : `windows/src/OpenClicky.Core/Launcher/LauncherProviders.cs`. Un module (notes, liens rapides, extraits, futurs modules) n’édite jamais `LauncherWindow` : il implémente `ILauncherProvider` dans son dossier, et `AppComposition` l’enregistre avec une ligne.

- `Search(LauncherQuery)` est synchrone et en mémoire : aucun accès disque, réseau ou processus. `LauncherQuery.Keyword` et `Argument` servent aux commandes à mot-clé (`g météo`).
- Score sur l’échelle de `LauncherSearch.Score` (0 = masqué, 100 = exact). Requête vide : favoris ou récents avec un score faible, ou rien.
- Au plus 4 lignes par fournisseur sans saisie, 8 pendant une recherche.
- Un fournisseur dont la meilleure ligne vaut au moins la meilleure application passe avant les applications, sinon après (`LauncherArrangement`). Les lignes restent groupées par catégorie.
- Entrée lance `Primary`, Ctrl + Entrée lance `Secondary`. Les libellés d’action s’affichent en bas du launcher.
- L’action reçoit `LauncherInvocation` après que le launcher s’est masqué et a rendu le focus à la fenêtre d’avant (`TargetWindow`). Une exception affiche son message dans la ligne d’état du launcher.
- `IconPath` accepte seulement un chemin local, jamais une URL.
- Ordre réservé : Notes 20, Liens rapides 30, Extraits 40.

## Vérifications

- Tests Core : `windows/tests/OpenClicky.Core.Tests/Notes` et `Launcher/LauncherProvidersTests.cs` (import, corbeille, fichier illisible ou plus récent, assistant qui ne remplace jamais une note personnelle, commandes vocales, fournisseur et ordre des lignes).
- Sonde Windows, boutons et menus utilisés par de vrais clics souris (SetCursorPos et mouse_event) : chaque menu doit s’ouvrir avec le fond Pley, le survol prévisualise sans enregistrer, le clic enregistre, puis premier plan, contour, apparence des nouvelles notes, suppression annulée, « Garder » et fermeture d’une réponse. La note sans fond est capturée depuis l’écran sur des fonds clair, sombre et chargé (`readability-*.png`).
- Cause du défaut de la bêta 3 (« les boutons en haut à droite ne répondent pas ») : les menus ouverts par le code n’avaient pas accès aux ressources `Pley.*` de la fenêtre. Leur fond et leur texte restaient vides, si bien que le menu était invisible et laissait passer les clics. De plus, les traits de séparation recevaient le style des lignes de menu, et WPF refusait alors d’ouvrir les menus Texte et « … ». Chaque menu reçoit maintenant le thème, et chaque séparateur son propre style.
- Sonde Windows `PleyCompanion.exe --pley-smoke-notes <dossier>` dans le workflow `windows-release.yml` : profil jetable, import, fenêtres (fonds, épinglage, police), fermeture et réouverture, capture rapide dans le launcher, captures PNG à 100, 125, 150 et 200 %. Artefact `windows-x64-pley-notes`.
- Réponses écrites, dans la même sonde : réponse Markdown affichée pendant qu’une autre fenêtre garde le clavier, blocs rendus comptés, épingle, copie (texte sans syntaxe et RTF) et case à cocher par de vrais clics, double-clic vers le texte brut et Échap, temps de construction d’une note de 5 000 caractères. Captures `answer-before-raw.png` (avant : texte brut de la bêta 4), `answer-markdown-inter.png`, `answer-markdown-segoe.png`, `answer-editing.png` et `answer-transparent-light.png` / `answer-transparent-dark.png`.
- Organisation des notes, dans la même sonde : gras puis case à cocher par de vrais clics sur la barre de mise en forme (`notes-format-bar.png`, puis rendu `notes-format-rendered.png`), et « Ranger les notes ouvertes » sans aucun chevauchement. Tests Core : `Notes/NotesOrganisationTests.cs`, `Markdown/MarkdownEditingTests.cs`, `Notes/NotesLauncherTests.cs`.
