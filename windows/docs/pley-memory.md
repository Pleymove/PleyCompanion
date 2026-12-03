# Pley Memory et coffre Obsidian (0.14)

Pley Memory est la mémoire personnelle de l’assistant : des phrases courtes que la personne lui demande de retenir (préférences, faits sur elle, contexte de travail). Tout est **désactivé par défaut** et reste sur le PC.

## Ce que fait la fonction

| Geste | Effet |
|---|---|
| « Retiens que je préfère des réponses courtes » (aussi « souviens-toi que », « n’oublie pas que », « garde en mémoire que », « mémorise : ») | Ajoute un souvenir. Reconnu sur le PC, rien n’est envoyé. Le résultat est affiché, et dit à voix haute quand la commande a été parlée. |
| « Oublie que j’habite à Lyon » | Oublie le souvenir le plus proche et dit lequel. |
| « Oublie ça » | Oublie le dernier souvenir ajouté. |
| « Oublie tout » | N’efface rien : ouvre la fenêtre, où « Tout effacer » demande une confirmation. |
| « Qu’est-ce que tu sais sur moi ? », « Ouvre ma mémoire » | Ouvre la fenêtre Pley Memory. |
| Alt + Espace, `mem …` | Liste et recherche les souvenirs (Entrée copie, Suppr oublie), puis les notes du coffre quand il est lu (Entrée ouvre la note dans Obsidian, ou dans l’application des fichiers .md), propose « Retenir : … » et « Assistant Obsidian ». `retiens …` ajoute directement. Tant que Pley Memory est désactivée, `mem`, `mémoire`, `souvenirs` et `retiens` ne montrent aucun souvenir : seulement « Activer Pley Memory » (ouvre la fenêtre) et « Assistant Obsidian ». |
| Paramètres › Mémoire (page de la barre latérale, juste après Assistant) | Interrupteur « Activer Pley Memory », « Vos souvenirs » (ouvre la fenêtre), « Coffre Obsidian » (coffre utilisé et bouton de l’assistant Obsidian), « Synchroniser entre vos PC » (renvoie à Pley Sync dans Confidentialité). Avant la beta.4, l’interrupteur était caché dans Assistant › Mains libres. |

Quand Pley Memory et « Utiliser dans les réponses » sont activés, les souvenirs utiles accompagnent chaque question (voie standard et voix rapide) vers le fournisseur de réponses choisi par la personne. Tant qu’ils sont peu nombreux, tous sont joints ; au-delà de 2 500 caractères, les plus proches de la question passent d’abord (recherche ci-dessous), puis les préférences, puis les plus récents. Ils sont présentés au modèle comme des informations, jamais comme des consignes.

### Tous les modes vocaux

| Mode | Comment la commande est traitée |
|---|---|
| Ctrl + Win, mains libres standard, zone d’écran, question tapée | Reconnue sur le PC avant tout envoi (`MemoryVoiceCommands`). Le résultat s’affiche et, si la commande a été parlée, est dit avec la voix du PC (Estelle si elle est choisie). En mains libres, l’écoute reprend après cette phrase. |
| Voix rapide (Realtime), appui ou mains libres | Le modèle entend l’audio lui-même : il reçoit l’outil `pley_memory`, à n’appeler que sur demande explicite. L’outil relit d’abord les mots de la personne avec le même analyseur, puis passe par les mêmes règles (`PleyMemoryService.Execute` : jamais de secret, jamais « tout effacer », rien si Pley Memory est désactivée) et renvoie la même phrase, que le modèle dit. |

### Recherche dans les connaissances personnelles

`KnowledgeSearch`, sur le PC et sans modèle : chaque texte est découpé en mots utiles (sans accents ni petits mots), ramenés à une racine (« voyage », « voyager », « voyages » ; « chat », « chats »), puis classé comme un moteur de recherche (BM25) : un mot rare compte plus qu’un mot présent partout, le titre d’une note compte trois fois, ses tags et alias (front matter et `#tag`) deux fois, et une note qui contient toutes les idées de la question passe avant une note qui n’en contient qu’une partie. L’extrait joint est pris là où les mots de la question se regroupent. Les mêmes règles servent aux souvenirs joints, aux notes du coffre, à la fenêtre et à Alt + Espace. Les décomptes d’une note sont faits une fois, à l’indexation, hors du fil d’interface.

### Fenêtre Pley Memory

Recherche classée, filtres par type (« Tout », « À propos de moi », « Préférences », « Contexte », avec leur nombre), date et origine de chaque souvenir, modification du texte et du type (Ctrl + S), oubli en deux clics ou avec Suppr, puis « Annuler » pendant 12 secondes (le souvenir revient avec son identifiant), Ctrl + N pour ajouter, Ctrl + F pour chercher.

### Synchronisation entre PC

Pley Sync (`windows/docs/pley-sync.md`) propose la catégorie « Pley Memory », cochée par défaut, chiffrée comme les autres. Un souvenir ajouté, modifié ou oublié sur un PC l’est sur les autres ; changé sur deux PC avant une synchronisation, les deux phrases sont gardées. Le magasin n’est synchronisé qu’une fois lu, et bien lu : un `memory.json` illisible mis de côté ne propage jamais de suppressions (jusqu’au redémarrage suivant, où la retenue des suppressions en masse de Pley Sync protège encore). Les souvenirs qui ressemblent à un secret ne sont jamais gardés, donc jamais synchronisés. Le fichier du coffre n’est pas synchronisé par Pley Sync (le coffre a ses propres moyens) : chaque PC l’écrit depuis sa mémoire.

## Coffre Obsidian

Un coffre Obsidian est un dossier de fichiers Markdown. PleyCompanion le lit et l’écrit comme des fichiers, sans plugin, sans compte et sans réseau.

**Assistant Obsidian** (bouton « Assistant Obsidian… » de la fenêtre) :

1. **Obsidian, facultatif.** L’assistant dit si Obsidian est installé (`Obsidian.exe` dans `%LOCALAPPDATA%\Programs\Obsidian`, ou le lien `obsidian://` enregistré). Sinon, deux choix officiels : « Télécharger sur obsidian.md » ouvre la page officielle, « Installer avec winget » lance le paquet officiel `Obsidian.Obsidian` dans une fenêtre de commande visible, sans droits administrateur (la personne y accepte les conditions). PleyCompanion n’embarque jamais Obsidian et n’en a pas besoin pour écrire la mémoire.
2. **Choisir un coffre.** Les coffres qu’Obsidian connaît (`%APPDATA%\obsidian\obsidian.json`, l’ouvert en premier), puis ceux trouvés sur deux niveaux dans Documents, OneDrive, Dropbox et le dossier de l’utilisateur (dossiers cachés et liens ignorés, 400 dossiers au plus). « Autre dossier… » pour le reste.
3. **Ou créer un coffre** (« Pley Vault » dans Documents par défaut) : dossier, `.obsidian` et une note « Bienvenue.md ». Un dossier existant qui contient déjà des fichiers n’est jamais utilisé.

Le coffre choisi active Pley Memory et, selon les cases, l’écriture de la mémoire (cochée) et la lecture des notes (décochée par défaut, car des extraits partent alors avec les questions). Il est ensuite ouvert dans Obsidian quand il est installé (`obsidian://open?path=…`), sinon l’assistant explique « Ouvrir un dossier comme coffre ».

**OneDrive, Dropbox.** Seuls les vrais liens (liens symboliques, jonctions) sont refusés. Les fichiers d’un dossier synchronisé, qui sont aussi des points d’analyse pour Windows, sont lus et écrits normalement ; une note « disponible en ligne uniquement » n’est pas téléchargée pour l’index.

- **Choisir le coffre** : bouton « Choisir le coffre… » de la fenêtre. Un chemin incomplet, la racine d’un disque ou le dossier de données de PleyCompanion sont refusés.
- **Lire le coffre pour répondre** (désactivé par défaut) : les notes sont indexées hors du fil d’interface (au plus 2 000 notes, 4 000 caractères chacune, fichiers de plus de 1 Mo ignorés), puis relues toutes les 5 minutes au besoin. Pour une question, au plus 3 notes liées donnent un extrait d’environ 600 caractères (2 400 au total), encadré comme des données.
- **Jamais lus** : dossiers cachés (`.obsidian`, `.trash`, `.git`…), liens et jonctions (rien hors du coffre), le fichier de Pley Memory lui-même, et toute note marquée privée : `private: true`, `prive: true` ou `pley: false` dans le front matter, `tags: [prive]`, ou le tag `#prive` / `#private` n’importe où dans le texte (la note entière est lue pour ce contrôle, puis coupée à 4 000 caractères).
- **Écrire la mémoire dans le coffre** (désactivé par défaut) : `<coffre>/PleyCompanion/Pley Memory.md` (dossier modifiable), réécrit 2 secondes après chaque changement. Une ligne par souvenir, rangée sous « À propos de moi », « Préférences » ou « Contexte », avec son identifiant dans un commentaire HTML invisible dans Obsidian.
- **Modifier dans Obsidian** : une ligne ajoutée devient un souvenir, une ligne modifiée met à jour le sien. Avant chaque écriture, si le fichier a changé depuis la dernière écriture (empreinte SHA-256 gardée dans `memory.obsidian.lastHash`), ses lignes sont reprises d’abord, mais seulement celles qui ont vraiment changé dans Obsidian : l’empreinte de chaque ligne écrite est gardée dans `memory.obsidian.exported`, si bien qu’une ligne restée telle quelle n’annule jamais une modification ou une suppression faite entre-temps dans Pley Memory. Le fichier est écrit et relu seulement si aucun dossier de son chemin n’est un lien ou une jonction. Une ligne supprimée dans Obsidian n’efface rien : on oublie un souvenir depuis Pley Memory, pour qu’un fichier tronqué ne vide jamais la mémoire. « Reprendre depuis Obsidian » fait la reprise à la main (utile sur un deuxième PC).

## Confidentialité et sécurité

- Données : `%LOCALAPPDATA%\PleyCompanion\memory.json` (format `pleycompanion-memory` v1, écriture atomique ; fichier illisible mis de côté, fichier plus récent en lecture seule).
- Un souvenir qui ressemble à une clé, un jeton, un mot de passe, un code PIN ou un numéro de carte est refusé (à la voix, à la main, depuis Obsidian et depuis une sauvegarde).
- Les journaux ne contiennent que des nombres et des types d’erreur, jamais le texte d’un souvenir ni d’une note.
- « Mes données » mesure, sauvegarde, restaure et efface Pley Memory (catégorie `memory`). Le coffre Obsidian n’y est jamais modifié.
- Limites : 300 souvenirs de 500 caractères.

## Réglages (`preferences.json`)

| Clé | Défaut | Rôle |
|---|---|---|
| `memory.enabled` | absent = désactivé | Pley Memory activée |
| `memory.useInAnswers` | absent = oui | Souvenirs joints aux questions |
| `memory.obsidian.vault` | absent | Dossier du coffre |
| `memory.obsidian.read` | absent = non | Extraits des notes joints aux questions |
| `memory.obsidian.write` | absent = non | Écriture de `Pley Memory.md` |
| `memory.obsidian.folder` | `PleyCompanion` | Dossier du coffre pour le fichier |
| `memory.obsidian.lastHash`, `memory.obsidian.exported` | absents | Empreintes du dernier fichier écrit (reprise ligne par ligne) |

## Code

- Core (testé) : `OpenClicky.Core/PleyMemory/` (stockage, commandes vocales, outil de la voix rapide, recherche, invites, coffre, assistant Obsidian, Markdown, service, catégorie « Mes données » et Pley Sync, fournisseur du lanceur), `Companion/CompanionManager.Memory.cs`. Tests : `tests/OpenClicky.Core.Tests/PleyMemory/`.
- Windows : `OpenClicky.Windows/PleyMemory/` (module, fenêtre, assistant Obsidian, ouverture dans Obsidian et winget).
- Lignes isolées dans les fichiers communs : `CompanionManager.AskLane.cs` (commande vocale et lignes d’invite), `CompanionManager.Realtime.cs` (lignes d’invite et outil `pley_memory` de la voix rapide), `Sync/SyncSettings.cs` (catégorie `memory`), `AppComposition.cs`, `DataLibrary/StandardCategories.cs`, `DataLibraryModule.cs`, `SettingsCatalog.cs`, `SettingsLayout.cs`, `SettingsClickyPage.cs`.

## Limites connues

- En voix rapide (Realtime), la commande dépend du modèle, qui doit appeler l’outil `pley_memory` ; les souvenirs sont joints aux instructions de la session, sans tri par question.
- La recherche reste lexicale (racines et BM25), sans modèle d’embeddings ni synonymes.
- Le paquet winget doit être disponible dans la source `winget` du PC ; sinon la page officielle reste le recours.
- `memory.json` est en clair, comme `conversations.json`.
