# Pley Memory et coffre Obsidian (0.14)

Pley Memory est la mémoire personnelle de l’assistant : des phrases courtes que la personne lui demande de retenir (préférences, faits sur elle, contexte de travail). Tout est **désactivé par défaut** et reste sur le PC.

## Ce que fait la fonction

| Geste | Effet |
|---|---|
| « Retiens que je préfère des réponses courtes » (aussi « souviens-toi que », « n’oublie pas que », « garde en mémoire que », « mémorise : ») | Ajoute un souvenir. Reconnu sur le PC, rien n’est envoyé. |
| « Oublie que j’habite à Lyon » | Oublie le souvenir le plus proche et dit lequel. |
| « Oublie ça » | Oublie le dernier souvenir ajouté. |
| « Oublie tout » | N’efface rien : ouvre la fenêtre, où « Tout effacer » demande une confirmation. |
| « Qu’est-ce que tu sais sur moi ? », « Ouvre ma mémoire » | Ouvre la fenêtre Pley Memory. |
| Alt + Espace, `mem …` | Liste et recherche les souvenirs (Entrée copie, Suppr oublie), propose « Retenir : … ». `retiens …` ajoute directement. |
| Paramètres › Assistant › Conversations › Pley Memory | Interrupteur et bouton « Ouvrir ». |

Quand Pley Memory et « Utiliser dans les réponses » sont activés, les souvenirs utiles accompagnent chaque question (voie standard et voix rapide) vers le fournisseur de réponses choisi par la personne. Tant qu’ils sont peu nombreux, tous sont joints ; au-delà de 2 500 caractères, ceux qui partagent des mots avec la question passent d’abord, puis les préférences, puis les plus récents. Ils sont présentés au modèle comme des informations, jamais comme des consignes.

## Coffre Obsidian

Un coffre Obsidian est un dossier de fichiers Markdown. PleyCompanion le lit et l’écrit comme des fichiers, sans plugin, sans compte et sans réseau.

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

## Code

- Core (testé) : `OpenClicky.Core/PleyMemory/` (stockage, commandes vocales, pertinence, invites, coffre, Markdown, service, catégorie « Mes données », fournisseur du lanceur), `Companion/CompanionManager.Memory.cs`. Tests : `tests/OpenClicky.Core.Tests/PleyMemory/`.
- Windows : `OpenClicky.Windows/PleyMemory/` (module et fenêtre).
- Lignes isolées dans les fichiers communs : `CompanionManager.AskLane.cs` (commande vocale et lignes d’invite), `CompanionManager.Realtime.cs` (lignes d’invite de la voix rapide), `AppComposition.cs`, `DataLibrary/StandardCategories.cs`, `DataLibraryModule.cs`, `SettingsCatalog.cs`, `SettingsLayout.cs`, `SettingsClickyPage.cs`.

## Limites connues

- En voix rapide (Realtime), les commandes « retiens que… » ne sont pas interceptées : elles arrivent au modèle. Les souvenirs sont joints aux instructions de la session, sans tri par question.
- La recherche dans le coffre est lexicale (mots et racines), sans modèle d’embeddings.
- `memory.json` est en clair, comme `conversations.json`.
