# Pley Sync : vos données sur tous vos PC

Mission « Pley Sync » (branche d’intégration 0.14). Fenêtre « Pley Sync », ouverte depuis Paramètres › Confidentialité › Mes données › Pley Sync, ou dans Alt + Espace en tapant « sync », « synchroniser » ou « autres PC ». **Désactivée par défaut** : rien ne quitte le PC tant que la personne n’a pas choisi un dossier et une phrase secrète.

## Le principe

PleyCompanion reste gratuit, sans compte et sans serveur. Pley Sync passe par un dossier que la personne synchronise déjà entre ses PC : OneDrive, Dropbox, Google Drive, un partage réseau ou un NAS, Syncthing, ou même une clé USB. PleyCompanion ne parle jamais à ces services : il lit et écrit des fichiers dans le dossier, le service fait le reste.

Tout ce qui est écrit dans le dossier est **chiffré sur le PC** avant d’y arriver. Le service de stockage ne voit que des octets illisibles.

## Ce qui est synchronisé

| Catégorie | Par défaut | Remarque |
|---|---|---|
| Notes (Pley Notes et bloc-notes) | oui | une note supprimée sur un autre PC va dans la corbeille (30 jours) |
| Extraits | oui | une abréviation déjà prise arrive sans elle |
| Liens rapides | oui | http et https seulement, comme à la saisie |
| Mots et styles de dictée | oui | dictionnaire, raccourcis vocaux, styles |
| Routines | oui | chaque routine revérifiée par `RoutineValidator` |
| Pley Memory | oui | jamais un souvenir qui ressemble à un secret ; changé sur deux PC, les deux phrases restent (`windows/docs/pley-memory.md`) |
| Réglages | **non** (à cocher) | sans clé API, jeton, adresse de serveur ni réglage propre au PC |

Jamais synchronisés : clés API, jetons, mots de passe, historiques (presse-papiers, dictées, conversations), dessins et vidéos, modèles vocaux, journaux. Les notes et extraits dont le texte ressemble à une clé restent sur le PC (une modification ou une suppression venue d’un autre PC ne les touche pas), sauf si la case « Inclure les notes et extraits qui ressemblent à une clé ou un mot de passe » est cochée. Les préférences `sync.*` (dossier, nom du PC, choix) ne sont ni sauvegardées ni synchronisées.

Les catégories sont celles de « Mes données » (`windows/docs/data-library.md`) : chaque élément arrivant d’un autre PC passe par les méthodes ordinaires de son module, comme s’il était saisi à la main.

## Le dossier

Dans le dossier choisi, Pley Sync crée `PleyCompanion Sync\` :

- `pleysync.json` : format, identifiant du dossier, sel et nombre de tours de la dérivation de clé, et une vérification scellée de la clé (pour refuser une mauvaise phrase secrète). Rien de secret.
- `appareils\<id>.pleysync` : un fichier par PC, écrit **uniquement** par ce PC. Deux PC n’écrivent donc jamais le même fichier, et le service de stockage ne crée pas ses propres « copies en conflit ».

Chaque fichier `.pleysync` : `PLEYSYNC`, un octet de version, puis AES-256-GCM (nonce de 12 octets, étiquette de 16 octets) sur le contenu compressé (GZip). Les données associées lient le fichier à son dossier et à son PC : un fichier renommé, déplacé ou modifié est refusé entier. Taille maximale : 64 Mo scellés, 256 Mo décompressés.

## La clé

- Dérivée de la phrase secrète (8 caractères au moins, normalisée en NFC) par PBKDF2-SHA256, 600 000 tours, sel aléatoire de 16 octets gardé dans `pleysync.json`.
- La phrase secrète n’est jamais gardée. La clé dérivée est gardée sur le PC dans `%LOCALAPPDATA%\PleyCompanion\sync\cle.dat`, protégée par DPAPI pour le compte Windows (`DpapiSyncKeyProtector`).
- Phrase secrète oubliée : « Arrêter sur ce PC », puis recréer la synchronisation dans un autre dossier. Les données restent sur chaque PC.

## La fusion

Chaque PC tient un registre par élément (`%LOCALAPPDATA%\PleyCompanion\sync\etat.json`) : empreinte de la dernière version (vide une fois supprimé), date, PC qui l’a faite, version dont elle est partie et jusqu’à 8 versions antérieures (empreintes courtes). Le registre est publié avec les éléments dans le fichier du PC.

- **La version la plus récente gagne** (date, puis identifiant du PC : tous les PC font le même choix).
- **Deux PC ont changé le même élément** depuis leur dernier accord : la plus récente prend la place, l’autre est gardée à côté, marquée « (copie en conflit) », une seule fois, par le PC qui perd. Les réglages n’ont pas de copie : la plus récente gagne.
- **Un PC resté éteint** pendant plusieurs modifications, ou une modification suivie d’une suppression, les suit sans copie : la version qu’il garde est reconnue comme ancêtre. Au-delà de 8 versions manquées, une copie est gardée par prudence.
- **Une modification l’emporte sur une suppression** faite en même temps : l’élément revient partout.
- **Un PC qui rejoint** un dossier existant : ce qu’il avait déjà compte comme ancien. Les versions du dossier gagnent (une copie est gardée en cas de différence), ses propres éléments sont ajoutés aux autres PC.
- **Horloges décalées** : un changement est toujours daté après la version qu’il suit, même si l’horloge du PC retarde.
- **Suppressions en masse retenues** : si au moins 10 éléments et au moins la moitié d’une catégorie disparaissent d’un coup (ou toute une catégorie, à partir de 3), la suppression n’est pas envoyée. La fenêtre propose « Supprimer aussi sur les autres PC » ou « Récupérer depuis les autres PC ». Un module qui n’a pas pu lire ses données (notes en lecture seule, routines pas encore prêtes, illisibles, trop volumineuses ou d’une version plus récente) n’est pas synchronisé.
- **Fichier abîmé mis de côté** (notes, extraits, liens rapides, routines) : le module repart vide et garde une copie du fichier à côté (`*.illisible-*`, `routines.json.broken-*`). Dès qu’une nouvelle copie apparaît (toutes les copies comptent, pas seulement la plus récente), même après un redémarrage, Pley Sync ne propage aucune suppression pour ce module : il récupère ses éléments depuis les autres PC, une seule fois par copie, et le signale dans la fenêtre. Si le fichier d’un autre PC est illisible à ce moment-là, la récupération reprend aux synchronisations suivantes (pendant 7 jours au plus).
- Les suppressions sont oubliées après 180 jours : un PC éteint plus longtemps peut faire revenir un élément supprimé.

## Quand

Trente secondes après le démarrage, puis toutes les 3 minutes tant que PleyCompanion est ouvert, et 15 secondes après qu’un autre PC a écrit son fichier (surveillance du dossier `appareils`). « Synchroniser maintenant » relit tous les fichiers. Le fichier du PC n’est réécrit que si son contenu a changé. Tout se passe hors du thread d’interface, une synchronisation à la fois.

## Fichiers

- Core : `windows/src/OpenClicky.Core/Sync/**` (chiffrement, registre et fusion, moteur, réglages, commande Alt + Espace) ; tests : `windows/tests/OpenClicky.Core.Tests/Sync/**` (46 tests, dont deux PC simulés sur un même dossier).
- Mes données : `ItemCategory<T>` implémente `ISyncableCategory` ; suppression unitaire par catégorie (`Remove`), copie d’un fichier abîmé (`SyncRecoveryMark`), marque « (copie en conflit) » (`BesideMark`), une note de la corbeille revient au lieu d’être doublée, préfixe `sync.` dans `LocalOnlyPrefixes`.
- Windows : `windows/src/OpenClicky.Windows/Sync/**` (module, fenêtre, protection DPAPI).
- Lignes d’intégration (commit séparé) : `AppComposition.cs`, `SettingsCatalog.cs`, `SettingsLayout.cs`, `SettingsPrivacyPage.cs`.

## Vérifications manuelles (deux PC Windows, ou un PC et une machine virtuelle)

1. Paramètres › Confidentialité › Pley Sync › Ouvrir… : la fenêtre explique le principe, propose le dossier OneDrive s’il existe.
2. PC 1 : choisir un dossier synchronisé, taper une phrase secrète deux fois, « Activer la synchronisation ». Le dossier `PleyCompanion Sync` apparaît avec `pleysync.json` et `appareils\`.
3. Ouvrir un fichier `.pleysync` dans le Bloc-notes : il est illisible.
4. PC 2 : même dossier. La fenêtre annonce « Ce dossier contient déjà Pley Sync » et ne demande la phrase qu’une fois. Une mauvaise phrase est refusée ; la bonne fait rejoindre.
5. Créer une note sur le PC 1, attendre (ou « Synchroniser maintenant » des deux côtés) : elle apparaît sur le PC 2.
6. Modifier la note sur le PC 2 : la modification arrive sur le PC 1.
7. Modifier la même note sur les deux PC avant de synchroniser : les deux versions existent ensuite partout, l’une marquée « (copie en conflit) ».
8. Supprimer la note sur le PC 1 : elle part dans la corbeille de Pley Notes du PC 2.
9. Alt + Espace, « synchroniser » : « Synchroniser maintenant » lance une synchronisation.
10. « Arrêter sur ce PC… » puis confirmer : les notes restent, le fichier du PC disparaît du dossier.
