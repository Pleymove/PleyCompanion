# Pley Notes et fournisseurs du launcher

Pley Notes remplace le bloc-notes unique de l’encoche par de vraies notes rapides, inspirées de Raycast. Ce document décrit le fonctionnement, la conservation des données et le contrat commun des fournisseurs du launcher, utilisé aussi par les liens rapides et les extraits.

## Ce que fait Pley Notes

- **Plusieurs notes**, chacune avec un titre (facultatif : la première ligne sert de titre) et un texte.
- **Alt + Espace** : « Nouvelle note », capture rapide en tapant `note acheter du pain` (ou `n …`), recherche instantanée dans les titres et les textes, sans tenir compte des accents. Entrée ouvre la note, Ctrl + Entrée copie son texte. `notes` liste toutes les notes, `corbeille` liste les notes supprimées pour les restaurer.
- **Fenêtres flottantes** : déplacement par l’en-tête, redimensionnement par les bords, épinglage au-dessus des autres applications, fond opaque, semi-transparent ou transparent, cinq polices et une taille réglable (Ctrl + plus, Ctrl + moins, Ctrl + 0). Le texte se sélectionne, se modifie et se copie normalement.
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

Les réponses courtes restent dans la bulle près du curseur. Une réponse longue (au moins 320 caractères ou 4 lignes) s’affiche aussi dans une note flottante **temporaire**, sans prendre le focus. Elle devient une note conservée si la personne clique sur « Garder », la modifie ou l’épingle. Sinon, la réponse longue suivante la remplace, et sa fermeture l’envoie à la corbeille. Réglage : préférence `notes.longAnswersInNote` (activée par défaut). Le tableau du Professeur, quand il écrit déjà la réponse, a priorité.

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
- Sonde Windows `PleyCompanion.exe --pley-smoke-notes <dossier>` dans le workflow `windows-release.yml` : profil jetable, import, fenêtres (fonds, épinglage, police), fermeture et réouverture, capture rapide dans le launcher, captures PNG à 100, 125, 150 et 200 %. Artefact `windows-x64-pley-notes`.
