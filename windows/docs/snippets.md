# Extraits de texte (Snippets)

Module livré par la mission 5 de la série « accélération » (décembre 2026). Il est inspiré des Snippets de Raycast : des textes réutilisables qu’on retrouve dans Alt + Espace, qu’on insère dans l’application ouverte ou qu’on copie.

## Ce que fait le module

- **Extraits** : titre, contenu multiligne, mots-clés, catégorie facultative, favori, abréviation facultative.
- **Alt + Espace** : catégorie « Extraits ». Entrée insère l’extrait dans l’application qui était au premier plan, Ctrl + Entrée le copie. Taper `extrait …` ou `snippet …` n’affiche que les extraits. Les commandes « Gérer les extraits » et « Nouvel extrait » ouvrent la fenêtre de gestion.
- **Recherche** sans tenir compte des accents ni de la casse : abréviation exacte d’abord, puis titre, mots-clés, catégorie, et texte (à partir de trois lettres). Les favoris et les extraits souvent utilisés passent devant à score égal.
- **Variables** : `{date}` (01/12/2026), `{heure}` (08:30), `{date-heure}`, `{jour}` (mardi), `{presse-papiers}` (le dernier texte copié, lu seulement à l’insertion) et `{uuid}`. Les noms de Raycast (`{time}`, `{datetime}`, `{day}`, `{clipboard}`) marchent aussi. `{{date}}` écrit `{date}` tel quel.
- **Fenêtre de gestion** (`Windows/Snippets/SnippetManagerWindow.xaml`) : recherche, filtres par catégorie et favoris, édition, copie, suppression avec annulation, import et export. Identité graphite et violet (`Pley.*`), contraste élevé respecté, aucune animation.
- **Import et export** : fichier JSON local. L’import lit aussi l’export des Snippets de Raycast (`name`, `text`, `keyword`) et convertit ses variables : voir [import-raycast.md](import-raycast.md). Un import ne modifie jamais un extrait existant : doublons ignorés, abréviation déjà prise retirée de l’extrait importé.
- **Expansion automatique des abréviations** : **désactivée par défaut**, interrupteur en bas de la fenêtre (préférence `snippets.expansion.enabled`).

## Stockage et sécurité des données

- Fichier : `%LOCALAPPDATA%\PleyCompanion\snippets\snippets.json` (format `pleycompanion-snippets`, version 1). Écriture atomique à chaque modification, avec la version précédente gardée dans `snippets.json.bak`.
- Fichier illisible : une copie est conservée (`snippets.illisible-<date>.json`) avant de repartir d’une liste vide. Si la copie échoue, rien n’est écrit.
- Fichier écrit par une version plus récente (retour de Bêta vers Stable) : lu, jamais réécrit.
- Les compteurs d’utilisation restent sur le PC : ils ne sont pas exportés.

## Règles d’insertion

Le texte n’est inséré que dans la fenêtre d’où le launcher a été ouvert (`LauncherInvocation.TargetWindow`), seulement si elle est encore au premier plan et que la zone active est une zone de texte (ou une application qui ne décrit pas sa zone active, comme pour la dictée). Sinon l’extrait est copié dans le presse-papiers et un message l’explique. Jamais dans un champ de mot de passe ni dans PleyCompanion. Le collage réutilise celui de la dictée (presse-papiers + Ctrl + V, ancien presse-papiers restauré, frappe sur une ligne dans une console).

L’expansion automatique est plus stricte, car personne ne l’a demandée à cet instant :

- seulement après une frontière de mot (début, espace, retour à la ligne, ponctuation) ;
- jamais avec Ctrl, Alt ou Windows enfoncé (AltGr autorisé pour `@`, `#`, `€`), ni pour les frappes injectées par un autre programme ;
- jamais dans un champ de mot de passe, dans PleyCompanion ni dans un gestionnaire de mots de passe (KeePass, KeePassXC, 1Password, Bitwarden, Dashlane, Enpass, NordPass, Proton Pass) ;
- seulement dans une zone qui se déclare zone de texte, et, quand son contenu est lisible, seulement si le texte juste avant le curseur est bien l’abréviation ;
- les touches dites ou collées par la dictée portent la marque de PleyCompanion et sont ignorées : un raccourci vocal ou une prise de dictée ne déclenche jamais une abréviation ;
- les touches mortes du français (`^`, `¨`) restent intactes (ToUnicodeEx sans modifier l’état du clavier).

## Architecture

| Fichier | Rôle |
|---|---|
| `Core/Snippets/Snippet.cs` | Modèle, règles de validation (messages en français), repli d’accents |
| `Core/Snippets/SnippetStore.cs` | Stockage local, sauvegarde, protection des données |
| `Core/Snippets/SnippetExchange.cs` | Import et export JSON |
| `Core/Snippets/SnippetSearch.cs` | Classement et variables de date |
| `Core/Snippets/SnippetDelivery.cs` | Règle d’insertion sûre, copie de repli |
| `Core/Snippets/SnippetLauncherProvider.cs` | Fournisseur `ILauncherProvider` « snippets », ordre 40 |
| `Core/Snippets/SnippetExpansion.cs` | Détection des abréviations et garde-fous |
| `Windows/Snippets/SnippetsModule.cs` | Assemblage du module pour AppComposition |
| `Windows/Snippets/SnippetExpansionService.cs` | Branchement sur le moniteur clavier existant |
| `Windows/Snippets/SnippetManagerWindow.xaml` | Fenêtre de gestion |
| `Windows/Snippets/SnippetProbe.cs` | Sonde CI `--pley-smoke-snippets <dossier>` : captures et mesures |

Tests : `tests/OpenClicky.Core.Tests/Snippets` (73 tests).

## Intégration (fichiers communs)

Le module ne modifie aucun fichier commun. L’intégration est faite par le propriétaire du launcher et d’AppComposition :

```csharp
// AppComposition, après la création de platform et preferences :
snippets = SnippetsModule.Create(platform, preferences, Dispatcher.CurrentDispatcher);
launcherProviders.Register(snippets.LauncherProvider);
snippets.Notice += message => /* notification ou ligne d’état, facultatif */;
// À la fermeture :
snippets.Dispose();

// Program.cs, avec les autres sondes :
if (args is ["--pley-smoke-snippets", var folder]) return Snippets.SnippetProbe.Run(folder);
```

Le moniteur clavier est celui que la dictée utilise déjà (aucun nouveau hook). Il tourne tant que l’application tourne ; le module s’y abonne seulement quand l’expansion est activée.

## Vérifications manuelles (PC Windows 11)

1. Alt + Espace, taper `nouvel extrait`, Entrée : la fenêtre « Extraits » s’ouvre sur un extrait vide.
2. Créer « Signature » avec le contenu sur deux lignes, l’abréviation `;sig` et la catégorie « Travail » ; Ctrl + S.
3. Ouvrir le Bloc-notes, Alt + Espace, taper `sig`, Entrée : le texte est inséré sur deux lignes dans le Bloc-notes.
4. Alt + Espace, `sig`, Ctrl + Entrée : rien n’est inséré, Ctrl + V colle le texte.
5. Dans un champ de mot de passe (par exemple une page de connexion), Alt + Espace, `sig`, Entrée : rien n’est inséré, le texte est dans le presse-papiers.
6. Vérifier que l’interrupteur « Développer les abréviations en tapant » est désactivé. Taper `;sig` dans le Bloc-notes : rien ne se passe.
7. Activer l’interrupteur, taper ` ;sig` dans le Bloc-notes : l’abréviation est remplacée par le texte. Taper `x;sig` : rien ne se passe. Taper `ê` avec la touche morte `^` : l’accent fonctionne toujours.
8. Dicter une phrase avec la dictée habituelle : elle s’insère normalement, sans expansion.
9. Exporter, supprimer un extrait puis cliquer sur « Annuler », importer le fichier exporté : « déjà présent » s’affiche, rien n’est dupliqué.
10. Redémarrer PleyCompanion : les extraits et l’état de l’interrupteur sont conservés.
