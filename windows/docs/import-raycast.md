# Importer ses Snippets et Quicklinks depuis Raycast

Mission « Migration des Snippets et Quicklinks Raycast » (0.14, décembre 2026). Elle réutilise les modules [Extraits](snippets.md) et [Liens rapides](quicklinks.md) : aucune nouvelle fenêtre, aucun nouveau fichier de données.

## Côté Raycast

Raycast exporte ces données avec deux commandes, sur Mac comme sur Windows :

- **Export Snippets** : un fichier JSON `[{"name", "text", "keyword"}]`.
- **Export Quicklinks** : un fichier JSON `[{"name", "link", "openWith", "iconName"}]`.

Ces fichiers ne sont pas chiffrés. L’export complet « Export Settings & Data » produit un fichier `.rayconfig` **chiffré** par une phrase de passe : PleyCompanion ne le lit pas et le dit (« utilisez plutôt Export Snippets et Export Quicklinks »).

## Côté PleyCompanion

- Extraits : bouton **Importer…** de la fenêtre Extraits.
- Liens rapides : bouton **Importer…** sous la liste de la fenêtre Liens rapides.

Chaque fenêtre reconnaît le contenu du fichier, pas son nom. Un fichier de liens choisi dans Extraits, ou l’inverse, donne un message qui indique la bonne fenêtre. La ligne d’état résume l’import ; le détail (éléments ignorés et ce qui a été adapté) s’affiche au survol.

Un import n’écrase jamais rien :

- Extraits : même titre et même texte qu’un extrait existant = doublon ignoré ; abréviation déjà prise = extrait importé sans abréviation.
- Liens rapides : même adresse qu’un lien existant (sans tenir compte de la casse) = doublon ignoré, comme dans Raycast. Limite de 500 liens.

## Variables Raycast

### Extraits

| Raycast | Dans PleyCompanion |
|---|---|
| `{date}`, `{time}`, `{datetime}`, `{day}` | Gardées, au format français (`01/12/2026`, `08:30`, `mardi`). |
| `{date format="…"}`, `offset="…"` | Remplacées par `{date}` (ou la variable de base), avec une note. |
| `{clipboard}` | Gardée : le dernier texte copié. Nouveau nom français `{presse-papiers}`. |
| `{clipboard offset=2}`, `{clipboard \| uppercase}` | `{clipboard}`, avec une note (pas d’historique ni de transformation). |
| `{uuid}` | Gardée : un identifiant unique à chaque insertion. |
| `{cursor}` | Retirée, avec une note : le curseur reste à la fin du texte inséré. |
| `{snippet name="X"}` | Remplacée par le texte de l’extrait X du même fichier (3 niveaux au plus, boucles arrêtées). |
| `{argument …}`, `{selection}`, `{browser-tab}`… | Laissées telles quelles, avec une note. |
| `{heure}`, `{jour}`, `{date-heure}`, `{presse-papiers}` | Échappées en `{{…}}` : Raycast les écrivait telles quelles, elles restent du texte. |

`{presse-papiers}` et `{uuid}` fonctionnent aussi dans les extraits créés dans PleyCompanion. Le presse-papiers n’est lu que si l’extrait contient la variable, au moment de l’insertion, et son contenu ne va nulle part ailleurs que dans le texte inséré (aucun journal).

### Liens rapides

- `{argument}`, `{argument name="query"}` et l’ancien `{Query}` deviennent `{query}` : on tape le texte après le nom du lien dans Alt + Espace (« DuckDuckGo chats de bureau »). La valeur `default` et les modificateurs (`| raw`) sont ignorés ; le texte est toujours encodé.
- `{clipboard}` et `{selection}` deviennent aussi `{query}`, avec une note.
- Un lien à plusieurs arguments, ou avec une autre variable (`{date}`…), est ignoré avec sa raison.
- Seules les adresses `http` et `https` sont importées. Dossiers (`~/Downloads`), fichiers et liens d’application (`shortcuts://`, `slack://`…) restent dans Raycast, ignorés avec leur raison. Chaque adresse repasse par la vérification habituelle (`QuicklinkUrl.Check`).
- `openWith` est ignoré : le lien s’ouvre dans le navigateur par défaut (une note le signale). `iconName` est remplacé par l’icône que PleyCompanion propose pour le site.
- Raycast n’exporte pas les alias : les liens importés n’ont pas de mot-clé. Ils se trouvent par leur nom ; on peut ajouter des mots-clés ensuite.

La fenêtre Liens rapides lit aussi un `quicklinks.json` de PleyCompanion (`{"version": 1, "links": [...]}`), par exemple celui d’un autre PC.

## Code

| Fichier | Rôle |
|---|---|
| `Core/Raycast/RaycastPlaceholders.cs` | Lecture des variables `{nom attr="v" \| modif}` et conversion pour les extraits et les liens. |
| `Core/Raycast/RaycastImport.cs` | Reconnaissance du fichier (extraits, liens, `.rayconfig` chiffré) et messages d’orientation. |
| `Core/Snippets/SnippetExchange.cs` | Import des extraits : conversion des textes Raycast, notes. |
| `Core/Snippets/SnippetSearch.cs` (`SnippetText`) | Variables `{presse-papiers}` / `{clipboard}` et `{uuid}`. |
| `Core/Quicklinks/QuicklinkExchange.cs` | Lecture d’un fichier de liens (Raycast ou PleyCompanion). |
| `Core/Quicklinks/QuicklinkStore.cs` (`Import`) | Ajout groupé, doublons, limite, un seul enregistrement. |
| `Windows/Quicklinks/QuicklinksWindow.cs` | Bouton « Importer… » et compte rendu. |
| `Windows/Snippets/*` | Lecture du presse-papiers branchée (`IClipboard.GetText`), compte rendu de l’import. |
| `tests/…/Raycast/RaycastImportTests.cs` | Tests xUnit. |

La sonde `--pley-smoke-quicklinks` (déjà lancée par la CI) importe un faux export Raycast : lien converti, dossier ignoré, second import sans doublon, fichier d’extraits orienté vers la bonne fenêtre. Aucun fichier commun (AppComposition, paramètres, workflow) n’est modifié.

## Vérifications manuelles (PC Windows 11)

1. Dans Raycast, lancer « Export Snippets » et « Export Quicklinks ».
2. Alt + Espace, ouvrir Extraits, « Importer… », choisir l’export des Snippets : le nombre d’extraits ajoutés s’affiche ; survoler le message pour voir les adaptations.
3. Insérer un extrait importé qui contenait `{clipboard}` ou `{date}` : la valeur est bien remplacée.
4. Ouvrir Liens rapides, « Importer… », choisir l’export des Quicklinks : les liens web sont ajoutés, les dossiers et applications sont listés comme ignorés au survol.
5. Dans Alt + Espace, taper le nom d’un lien de recherche importé suivi d’un texte : la recherche s’ouvre dans le navigateur.
6. Refaire les deux imports : rien n’est ajouté en double.
7. Choisir un fichier `.rayconfig` : le message explique qu’il est chiffré.
