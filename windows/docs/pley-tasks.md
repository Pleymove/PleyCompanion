# Pley Tasks · gestionnaire de tâches sur Obsidian

Mission Pley Tasks de la 0.14 (demande de Pierre du 4 décembre 2026), en quatre lots parallèles :

| Lot | Contenu | Dossiers possédés |
|---|---|---|
| 1 | Moteur de tâches et intégration Obsidian (ce document) | `Core/PleyTasks/**`, `tests/…/PleyTasks/**`, ce fichier |
| 2 | Gestionnaire de tâches (fenêtre) | `Windows/PleyTasks/**` |
| 3 | Module Tâches de l’encoche et widget flottant | `Core/Plugins/Tasks`, `Core/TaskWidget`, `Windows/Plugins/Tasks`, `Windows/TaskWidget` |
| 4 | Launcher, outils IA, commandes vocales et rappels | `Core/TaskAssistant/**`, `Core/Companion/CompanionManager.Tasks.cs`, `Windows/TaskReminders/**` |

Les fichiers communs (`AppComposition`, `Program.cs`, paramètres partagés, workflows, version, notes de version) restent au fil d’intégration de la 0.14 : chaque lot lui fournit ses lignes dans un commit séparé « Lignes communes ».

## Principes

- **Les fichiers Markdown du coffre sont la source de vérité.** Pley Tasks ne garde aucune autre base : il lit le coffre, garde un instantané en mémoire, et écrit chaque changement directement dans la note concernée.
- **Le coffre est celui de Pley Memory** (`memory.obsidian.vault`, Paramètres › Mémoire › Assistant Obsidian). Aucun second réglage de coffre.
- **Un seul moteur de synchronisation par fichier.** Pley Sync ne transporte jamais les tâches : c’est la synchronisation du coffre lui-même (Obsidian Sync, OneDrive, Syncthing…) qui les porte d’un PC à l’autre. Pley Tasks se contente de relire les fichiers quand ils changent.
- **Aucun plugin obligatoire, Obsidian peut être fermé.** Les bases (`.base`) sont du YAML et les tâches des notes Markdown : PleyCompanion les lit et les écrit comme des fichiers.
- **Rien n’est écrasé.** Chaque écriture est un correctif champ par champ : propriétés inconnues, ordre des propriétés, corps de la note et autres lignes conservés. Une modification faite dans Obsidian depuis la lecture est fusionnée ; un même champ changé des deux côtés donne un conflit, et rien n’est écrit.
- **Confidentialité.** Mêmes règles que Pley Memory : dossiers cachés, liens et jonctions jamais suivis, notes privées (`pley: false`, `private: true`, `#prive`) jamais lues, rien en dehors du coffre. Les journaux ne contiennent que des nombres.
- **Honnêteté sur les bases.** Une formule, un filtre ou un type de vue que PleyCompanion ne sait pas interpréter est listé dans `PleyTaskConnection.Incompatibilities` et la vue concernée est marquée « non interprétable », au lieu d’afficher un résultat faux.

## Contrat Core (`OpenClicky.Core.PleyTasks`)

Les trois autres lots codent contre ce contrat. Il ne change que dans ce dossier, avec les autres lots prévenus.

| Type | Rôle |
|---|---|
| `PleyTask` | Une tâche, immuable : `Id` stable, `Title`, `Status` (À faire, En cours, Terminée, Annulée), `Due` + `DueTime`, `Start`, `Scheduled`, `Priority` (6 niveaux d’Obsidian Tasks), `Project`, `Tags`, `Description`, `ParentId`, `Recurrence`, `Reminder`, `Created`, `Completed`, `Source` (note ou case à cocher, chemin, ligne), `Version`, `IsWritable`. |
| `PleyTaskDraft` | Une nouvelle tâche (seul le titre est obligatoire). |
| `PleyTaskRecurrence` | Règle de répétition, lue en français (« chaque lundi et jeudi », « tous les 2 jours ») et dans l’anglais d’Obsidian Tasks (« every week on Monday when done ») ; `Next(…)` donne la prochaine occurrence ; une règle illisible est gardée telle quelle et ne crée pas d’occurrence. |
| `PleyTaskSnapshot` | Instantané immuable : connexion, tâches, vues, membres des vues des bases, heure de lecture. Lecture gratuite sur n’importe quel thread. |
| `PleyTaskQueries.Run(instantané, requête, maintenant)` | Requête synchrone en mémoire : vue, texte, projet, étiquettes, priorité minimale, statuts, sous-tâches, tri, limite. `CountRemaining` pour le compteur de l’encoche. |
| `PleyTaskViews` | Vues intégrées aux id stables : `today`, `overdue`, `upcoming`, `all`, `done`. Vues des bases : `base:<chemin du .base>#<nom de la vue>`. |
| `IPleyTaskService` | `Snapshot`, `Changed` (levé hors du thread d’interface), `RefreshAsync`, `CreateAsync`, `UpdateAsync` (tâche modifiée avec `with`, sa `Version` sert de base à la fusion), `CompleteAsync` (crée l’occurrence suivante d’une tâche répétée), `ReopenAsync`, `DeleteAsync` (note mise dans `.trash` du coffre, comme Obsidian), `UndoAsync`, `FindBasesAsync`, `ConnectBaseAsync`, `CreateDefaultBaseAsync`. |
| `PleyTaskResult` | `Outcome` (réussi, conflit, introuvable, refusé, échec), tâche après changement, problème en français, `Undo` à repasser à `UndoAsync`, `NextOccurrence`, champs en conflit. |
| `PleyTaskConnection` | État (désactivé, pas de coffre, pas de base, chargement, connecté, indisponible), base, vue, problème et incompatibilités en français. |
| `PleyTasksHub` | `Service` et `Window` statiques, comme `PleyMemoryHub`. |
| `IPleyTasksWindow` | Implémentée par le lot 2 : `Show(vue)`, `ShowTask(id)`, `ShowQuickAdd()`, `ShowConnectBase()`. |
| `PleyTaskLinks.ObsidianUri` | `obsidian://open?path=…` de la note d’une tâche. |
| `PleyTaskFieldMap` | Correspondance entre propriétés d’une base et champs de tâche, configurable ; `Guess` la propose à partir des propriétés d’une base existante. |
| `PleyTaskWords` | Libellés français des statuts et priorités, communs à tous les lots. |
| `InMemoryPleyTaskService` | Service en mémoire (tests, galeries, développement des autres lots), mêmes règles de version, de conflit et d’annulation. |

L’ajout rapide en français (« Appeler Marc demain 14h #perso !haute ») appartient au lot 4 : `OpenClicky.Core.TaskAssistant.TaskQuickAdd.Parse(texte, maintenant)` → `PleyTaskDraft`.

## Préférences (`preferences.json`)

Toutes désactivées par défaut ; une clé absente garde le comportement précédent. Elles restent sur ce PC.

| Clé | Rôle | Défaut |
|---|---|---|
| `tasks.enabled` | Pley Tasks actif | `false` |
| `tasks.base` | Base connectée, relative au coffre | aucune |
| `tasks.view` | Vue de la base affichée par défaut | première vue |
| `tasks.fieldMap` | Correspondance des propriétés (JSON) | noms français ci-dessous |
| `tasks.checkboxes.enabled` | Lire aussi les cases à cocher `- [ ]` | `true` |
| `tasks.checkboxes.folders` | Dossiers où les lire | dossier de la base |
| `tasks.checkboxes.tag` | Seules les lignes avec cette étiquette (`#task`) | toutes |
| `tasks.newTaskFolder` | Dossier des nouvelles tâches | `Pley Tasks/Tâches` |

## Format des fichiers

### Note de tâche (base Pley Tasks)

```markdown
---
pley-id: t-8f3a2c
statut: à faire
échéance: 2026-12-05
heure: "14:00"
priorité: haute
projet: Maison
tags:
  - perso
rappel: 2026-12-05T13:45
récurrence: every week on Monday
parent: "[[Préparer le déménagement]]"
créée: 2026-12-04T09:12
---
Description libre en Markdown.
```

Les valeurs sont lues en français et en anglais (`done`, `in-progress`, `high`…). À l’écriture, PleyCompanion garde le mot déjà utilisé par le fichier quand il a le même sens.

### Case à cocher (Markdown et Obsidian Tasks)

```markdown
- [ ] Appeler Marc 🔼 📅 2026-12-05 🔁 every week ^pley-8f3a2c
- [/] Rédiger le devis ⏫ 🛫 2026-12-04
- [x] Envoyer la facture ✅ 2026-12-03
```

Statuts `[ ]`, `[/]`, `[x]`, `[-]`. Dates et priorités au format emoji d’Obsidian Tasks (📅 ⏳ 🛫 ➕ ✅ ❌, 🔺 ⏫ 🔼 🔽 ⏬, 🔁, 🆔). Une case indentée sous une autre est sa sous-tâche.

## État

- 4 décembre 2026 : contrat publié (modèle, requêtes, service en mémoire). Moteur sur le coffre, bases, correspondance, création automatique et tests en cours.
