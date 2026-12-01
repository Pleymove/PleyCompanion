# Menu d’actions du lanceur (Ctrl + K)

Tout ce qu’on peut faire avec un résultat d’Alt + Espace, au clavier comme à la souris, sans ouvrir de fenêtre de gestion. Le menu est commun à tous les résultats : applications, fichiers, calculs, commandes, notes, liens rapides, extraits et les modules à venir.

## Utilisation

| Touche | Action |
|---|---|
| `Ctrl + K` | Ouvrir ou fermer le menu d’actions du résultat sélectionné |
| `↵` (Entrée) | Action principale (ouvrir, insérer, copier le résultat…) |
| `Ctrl + ↵` | Action secondaire, comme avant : copier (notes, extraits, liens rapides), afficher l’emplacement (fichiers) |
| `Ctrl + E` | Modifier l’élément |
| `Ctrl + D` | Ajouter aux favoris ou les retirer |
| `Ctrl + P` | Épingler une note au premier plan, ou ne plus l’épingler (comme `Ctrl + P` dans la note) |
| `Ctrl + Maj + C` | Seconde copie quand `Ctrl + ↵` fait déjà autre chose (chemin d’un fichier) |
| `Ctrl + Maj + Suppr` | Supprimer, toujours après confirmation |
| `Ctrl + Y` | Aperçu complet, pour les modules qui en proposent un |
| `Échap` | Fermer la confirmation, puis le menu, puis le mode fichiers, puis le lanceur |

Dans le menu : flèches pour choisir, Entrée pour lancer, et le champ « Rechercher une action… » filtre la liste (accents et majuscules ignorés). Chaque ligne affiche son raccourci.

À la souris : clic droit sur un résultat, ou bouton « Actions · Ctrl + K » en bas à droite, puis clic sur l’action. La confirmation a ses deux boutons « Annuler » et « Supprimer ».

| Module | Actions |
|---|---|
| Notes | Ouvrir, copier le texte, modifier (ouvre la note), épingler ou non au premier plan, mettre à la corbeille. Dans « corbeille » : restaurer et ouvrir, restaurer sans ouvrir, copier le texte |
| Liens rapides | Ouvrir, copier l’adresse (`Ctrl + ↵`, auparavant « Modifier »), modifier (`Ctrl + E`), favoris, supprimer |
| Extraits | Insérer, copier, modifier, favoris, supprimer |
| Fichiers | Ouvrir, afficher l’emplacement, copier le chemin |
| Applications, calculs, commandes | Leur action habituelle ; une application installée (raccourci ou programme sur le disque) propose aussi « Afficher l’emplacement » et « Copier le chemin » (`Ctrl + Maj + C`), comme un fichier |

## Gestion du lanceur (favoris, fréquents, alias, mots-clés, raccourcis)

Tout se règle depuis `Ctrl + K`, sur n’importe quel résultat (application, fichier, commande, note, lien rapide, extrait…) :

| Action du menu | Effet |
|---|---|
| Ajouter aux favoris (`Ctrl + D` quand le module n’a pas ses propres favoris) | Le résultat s’affiche en tête de l’accueil, section « Favoris ». Pour les liens rapides et les extraits, `Ctrl + D` garde leur favori à eux et l’entrée s’appelle « Ajouter aux favoris du lanceur ». |
| Définir un alias… | Un mot court (« vs ») : le taper dans le lanceur met ce résultat en premier. Accents et majuscules ignorés, un alias par résultat, jamais deux fois le même. |
| Ajouter des mots-clés… | Jusqu’à 8 mots personnels séparés par des virgules (« impots, banque ») : taper le début de l’un d’eux (deux lettres au moins) affiche ce résultat en tête, section « Mots-clés », sous l’alias éventuel. Plusieurs résultats peuvent partager un mot ; le plus utilisé passe devant. Un champ vide les retire. |
| Attribuer un raccourci global… | Une combinaison qui lance l’action principale depuis n’importe quelle application, lanceur fermé. Vérifiée avant l’enregistrement : il faut Alt, ou Ctrl + Maj, ou une touche F avec un modificateur ; jamais la touche Windows ; jamais Ctrl + Alt + chiffre ou E (AltGr sur un clavier français : @ # € …) ; jamais un raccourci de Windows (Alt + Tab, Alt + F4…), du lanceur (Alt + Espace, Ctrl + Espace, Ctrl + Maj + P), du marqueur d’écran (Ctrl + Alt + M) ou d’un autre résultat. Windows a le dernier mot : une combinaison déjà prise par une autre application est refusée avec un message. `Suppr` puis `Entrée` retire le raccourci. |
| Retirer des fréquents | Oublie l’usage de ce résultat, sans toucher à ses favoris, alias, mots-clés ou raccourci. |

- **Accueil** (lanceur ouvert sans rien taper) : « Favoris » dans l’ordre où ils ont été ajoutés, puis les cinq « Fréquents », puis les suggestions habituelles des modules.
- **Classement selon l’usage** (activé par défaut) : parmi les résultats qui correspondent, ceux utilisés le plus souvent et le plus récemment passent devant. Une correspondance exacte du titre reste en tête et la calculatrice reste première. La commande « Classement des résultats : selon l’usage ou ordre fixe » l’active ou le désactive ; « Effacer l’historique des fréquents du lanceur » oublie tous les usages.
- **Données** : `%LOCALAPPDATA%\PleyCompanion\launcher.json`, sur ce PC uniquement (titre, sous-titre et identifiant des résultats choisis, nombre d’utilisations). Un module marque `LauncherItem.IsPrivate` (presse-papiers, lignes construites à partir du texte tapé) pour que ses lignes n’y soient jamais écrites. Les changements s’appliquent tout de suite en mémoire ; le fichier est écrit hors du thread du lanceur, 400 ms après le dernier changement, puis à la fermeture et à la sortie de l’application. Un fichier illisible n’est jamais réécrit.

## Protections

- Toute action destructive passe par une confirmation, que la demande vienne du raccourci, du menu ou de la souris. Le lanceur l’impose même si un module oublie de la demander.
- Une Entrée arrivée moins de 350 ms après l’apparition de la question, ou répétée par une touche maintenue, est ignorée : un double appui ne supprime rien.
- `Ctrl + Maj + Suppr` n’est jamais pris pour une suppression quand du texte est sélectionné dans le champ de recherche ou de filtre. Aucune touche d’édition de texte n’est utilisée (`Suppr`, `Ctrl + Suppr`, `Maj + Suppr`, `Ctrl + C`, `Ctrl + A` restent au champ). Les raccourcis n’existent que dans le lanceur : rien n’est intercepté dans les autres applications ni dans les notes.
- Une note supprimée va dans la corbeille pendant 30 jours. Un lien rapide ou un extrait supprimé l’est définitivement, ce que la question dit.

## Pour les modules (développeurs)

Le contrat est dans `Core/Launcher/LauncherProviders.cs` : un `LauncherItem` garde `Primary` (Entrée) et `Secondary` (Ctrl + Entrée), et ajoute ses autres actions dans `Actions`. Chaque `LauncherAction` peut porter `Shortcut` (une valeur de `LauncherShortcut`, liste fixée par le lanceur), `Glyph`, `IsDestructive`, `Confirm` et `Done` (phrase affichée après une action qui garde le lanceur ouvert). `LauncherInvocation.CopyText` copie dans le presse-papiers sans dépendance supplémentaire.

`Core/Launcher/LauncherActions.cs` construit le menu (ordre, raccourcis, doublons écartés, destructives en dernier et toujours confirmées), traduit les touches et filtre. Un module ne dessine jamais son propre menu et ne lie jamais ses propres touches.

### Contrat v2 (nuit du 1er décembre 2026)

Pour les modules presse-papiers, calculatrice et recherche de fichiers, sans toucher à `LauncherWindow` :

- **Aperçu** : `LauncherItem.Preview` (`LauncherPreview` : `Text`, `ImagePath` local, `Facts` en paires `LauncherFact(Label, Value)`, `Title`) s’affiche dans un volet à droite du résultat sélectionné. `LauncherItem.LoadPreview` lit l’aperçu seulement quand la ligne est sélectionnée, hors du thread d’interface, et il est annulé quand la sélection bouge. Le volet reste ouvert tant qu’un des résultats a un aperçu. Le texte n’est jamais exécuté ni interprété, une image n’est lue que sur un disque local (PNG, JPG, BMP, GIF, 32 Mo au plus).
- **Portée** : `ILauncherProvider.ClaimsQuery(query)` (faux par défaut). Un module qui reconnaît son mot-clé (« pp … ») prend tout le lanceur : seules ses lignes s’affichent, jusqu’à `LauncherProviderRegistry.MaxPerScope` (50).
- **Fournisseurs lents** : `IAsyncLauncherProvider` (`Core/Launcher/AsyncLauncherProviders.cs`), enregistré dans le même `LauncherProviderRegistry`. Le lanceur l’interroge après sa pause (`Debounce`) et à partir de `MinimumQueryLength` caractères, hors du thread d’interface, et ajoute ses lignes à la fin dès qu’elles arrivent. Une nouvelle frappe annule la recherche.
- **Remplacement des sources intégrées** : un fournisseur enregistré sous `LauncherProviderIds.Files` (`"files"`) remplace la recherche de fichiers intégrée et devient la seule source du mode « Rechercher des fichiers » (50 lignes). Sous `LauncherProviderIds.Calculator` (`"calculator"`), il remplace la ligne de calculatrice intégrée.
- **Lignes privées** : `LauncherItem.IsPrivate` empêche le lanceur de mémoriser la ligne (fréquents, favoris, alias, raccourcis). À utiliser pour le contenu sensible et pour toute ligne construite à partir du texte tapé (« Nouvelle note : … », « Ouvrir l’adresse tapée »), qui ne pourrait pas être retrouvée plus tard.
- **Identifiants stables** : le lanceur retrouve un résultat mémorisé par `ILauncherProvider.Find(id)` (ou `IAsyncLauncherProvider.FindAsync(id, jeton)`) du fournisseur nommé par le préfixe de son `Id` (« notes:… »), même renommé. Sans `Find`, il cherche le titre mémorisé et ne garde qu’une ligne de même `Id` **et** de même titre : un résultat renommé apparaît alors « Introuvable pour le moment » au lieu d’une mauvaise ligne. Une ligne privée n’est jamais retrouvée. Un fournisseur lent est interrogé seulement quand le favori est lancé (`AsyncLauncherSearch.RecallAsync`). Liens rapides et Extraits implémentent `Find`.
- **Aperçu complet** : `LauncherShortcut.Preview` (`Ctrl + Y`). Sur une ligne sans cette action, `Ctrl + Y` reste le « Rétablir » du champ de recherche.

## Vérifications

- Tests Core : `LauncherActionsTests` et les tests launcher de Notes, Liens rapides et Extraits.
- Sonde Windows `--pley-smoke-launcher-actions <dossier>` (étape « Check the launcher's action menu with real keys and clicks », artefact `windows-x64-launcher-actions`) : vraies touches et vrais clics par SendInput sur un lanceur au premier plan, magasins jetables, captures du menu, de la confirmation, de l’accueil avec favoris, des saisies d’alias, de mots-clés et de raccourci et du volet d’aperçu à 100, 125, 150 et 200 %. La partie D vérifie l’alias, les mots-clés, les favoris, les refus de raccourcis (Ctrl + A, AltGr, marqueur d’écran), un vrai Ctrl + Alt + J pressé lanceur fermé, une source lente et `Ctrl + Y`.
