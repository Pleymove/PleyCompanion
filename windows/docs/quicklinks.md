# Liens rapides (Quicklinks)

Gestionnaire de liens rapides inspiré de Raycast : un nom, une adresse web, une icône, des mots-clés et des favoris, ouverts depuis Alt + Espace dans le navigateur par défaut. Tout reste sur le PC.

## Ce que fait la fonction

- **Créer, modifier, supprimer** un lien dans la fenêtre « Liens rapides » (liste à gauche, fiche à droite). La suppression demande un second clic sur « Confirmer la suppression ».
- **Favoris** : affichés dès l’ouverture d’Alt + Espace, avant toute saisie.
- **Recherche immédiate** dans Alt + Espace par nom, mot-clé ou site, sans tenir compte des accents ni des majuscules (« wikipedia » trouve « Wikipédia »).
- **Liens de recherche** : une adresse qui contient `{query}` reçoit le texte tapé après le mot-clé. « yt chats » ouvre la recherche YouTube « chats », « g météo Paris » la recherche Google « météo Paris », « google maps tour Eiffel » la carte.
- **Adresse tapée** dans Alt + Espace (par exemple `github.com/Pleymove`) : « Ouvrir github.com » et « Enregistrer comme lien rapide ».
- **Commandes** dans Alt + Espace : « Créer un lien rapide » et « Gérer les liens rapides ». Ctrl + Entrée sur un lien ouvre sa fiche.
- **Premier lancement** : cinq recherches proposées (Google `g`, YouTube `yt`, Wikipédia `wiki`, Google Maps `maps`/`carte`, DeepL `traduire`). Une fois supprimées, elles ne reviennent pas.
- **Importer…** : le fichier de la commande « Export Quicklinks » de Raycast (arguments convertis en `{query}`, seules les adresses web gardées, doublons ignorés) ou un `quicklinks.json` de PleyCompanion. Détails : [import-raycast.md](import-raycast.md).
- Raccourcis de la fenêtre : Ctrl + N nouveau lien, Ctrl + S enregistrer, Ctrl + F rechercher, Suppr supprimer, Échap fermer.

## Sécurité

- **Seules les adresses http et https s’ouvrent.** `javascript:`, `file:`, `data:`, `ms-settings:`, `shell:`, `mailto:`, les chemins Windows et réseau (`C:\…`, `\\serveur\…`) et tout autre protocole sont refusés à l’enregistrement.
- **L’adresse est vérifiée deux fois** : à l’enregistrement, puis en entier à chaque ouverture. Un fichier modifié à la main ne permet donc pas d’ouvrir autre chose qu’une page web.
- **Le texte recherché ne peut pas changer de site.** Il est encodé (`Uri.EscapeDataString`) et `{query}` n’est accepté que dans le chemin, la requête ou le fragment, jamais dans le protocole, le nom du site ou le port. Après remplacement, le site obtenu doit être identique à celui du lien.
- **Aucun identifiant dans l’adresse** (`https://nom:motdepasse@site`), pour éviter d’enregistrer un secret en clair.
- **Aucune commande système** : l’ouverture passe uniquement par `IDesktopActionExecutor.OpenUrl`, qui refuse lui-même tout ce qui n’est pas http ou https. Aucune icône n’est téléchargée : les icônes viennent d’une liste fixe de pictogrammes Segoe Fluent.

## Stockage

- Fichier `%LOCALAPPDATA%\PleyCompanion\quicklinks.json`, lu une fois au démarrage, réécrit en entier de façon atomique après chaque changement.
- Format versionné, noms de champs stables : `{"version":1,"links":[{"id","name","url","icon","keywords","favorite","createdAt","updatedAt","lastOpenedAt","openCount"}]}`.
- **Aucune perte de données** : un fichier illisible est copié à côté (`quicklinks.illisible-AAAAMMJJ-HHMMSS.json`) avant toute écriture ; un fichier écrit par une version plus récente n’est jamais réécrit ; un fichier verrouillé n’est jamais écrasé.
- Limites : 500 liens, 80 caractères pour un nom, 10 mots-clés de 32 caractères, adresses de 2 048 caractères.

## Code

| Fichier | Rôle |
|---|---|
| `src/OpenClicky.Core/Quicklinks/Quicklink.cs` | Modèle, brouillon validé, icônes |
| `src/OpenClicky.Core/Quicklinks/QuicklinkUrl.cs` | Validation des adresses et remplacement de `{query}` |
| `src/OpenClicky.Core/Quicklinks/QuicklinkStore.cs` | Stockage local |
| `src/OpenClicky.Core/Quicklinks/QuicklinkSearch.cs` | Recherche et classement |
| `src/OpenClicky.Core/Quicklinks/QuicklinksLauncherProvider.cs` | Fournisseur `ILauncherProvider` (id `quicklinks`, ordre 30, catégorie « Liens rapides ») |
| `src/OpenClicky.Windows/Quicklinks/QuicklinksModule.cs` | Assemblage côté Windows et fabrique pour AppComposition |
| `src/OpenClicky.Windows/Quicklinks/QuicklinksWindow.cs` | Fenêtre « Liens rapides » (ressources `Pley.*`, contraste élevé, mouvement réduit) |
| `src/OpenClicky.Windows/Quicklinks/QuicklinksSmoke.cs` | Test d’interface et captures 100, 125, 150 et 200 % |
| `tests/OpenClicky.Core.Tests/Quicklinks/` | Tests xUnit (validation, stockage, recherche, fournisseur) |

## Intégration dans le launcher

Le module ne modifie ni `LauncherWindow`, ni `AppComposition`, ni les paramètres. L’intégration, faite par la mission qui possède ces fichiers, tient en deux lignes :

```csharp
// AppComposition, à côté des autres fournisseurs du launcher :
launcherProviders.Register(Quicklinks.QuicklinksModule.Create(platform.DesktopActions, preferences).Provider);

// Program.cs, avec les autres options de test :
if (args is ["--pley-smoke-quicklinks", var quicklinksFolder]) return Quicklinks.QuicklinksSmoke.Run(quicklinksFolder);
```

Une action qui échoue lève `QuicklinkOpenException` avec un message en français, à afficher dans la ligne d’état du launcher. Dans la CI, `PleyCompanion.exe --pley-smoke-quicklinks <dossier>` écrit `report.txt` et les captures, et se termine par le code 0 si toutes les vérifications passent ; il n’ouvre aucun navigateur et n’utilise jamais le fichier réel de l’utilisateur.

## Vérifications manuelles (après intégration)

1. Alt + Espace, taper `yt chats` puis Entrée : YouTube s’ouvre sur la recherche « chats » dans le navigateur par défaut.
2. Taper `créer un lien` puis Entrée : la fenêtre « Liens rapides » s’ouvre sur une fiche vide.
3. Créer « Mon dépôt », adresse `github.com/Pleymove/PleyCompanion`, mot-clé `pc`, favori. Fermer, rouvrir Alt + Espace : le lien apparaît avant toute saisie.
4. Essayer l’adresse `javascript:alert(1)` puis `file:///C:/Windows` : un message refuse chaque adresse.
5. Supprimer un lien : le premier clic demande confirmation, le second supprime.
6. Redémarrer PleyCompanion : les liens sont toujours là.
7. Activer le contraste élevé de Windows puis rouvrir la fenêtre : textes et bordures restent lisibles.
