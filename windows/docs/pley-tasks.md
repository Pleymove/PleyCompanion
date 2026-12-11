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

## Fonctionnement du moteur (`PleyTaskService`)

- **Lecture.** Au démarrage (hors du thread d’interface), puis à chaque changement vu par la surveillance du coffre (`FileSystemWatcher`, 500 ms d’attente), et toutes les 15 minutes par sécurité. Une note modifiée est relue seule ; un dossier renommé ou la base modifiée relancent une lecture complète. Au plus 5 000 notes et 20 000 tâches.
- **Notes de tâche.** Une note est une tâche quand les filtres globaux de la base l’acceptent. Le titre est le nom du fichier (ou une propriété choisie dans la correspondance) ; le texte avant la première case à cocher est la description ; les cases à cocher de la note sont ses sous-tâches.
- **Cases à cocher.** Lues dans le dossier de la base (ou les dossiers choisis) et dans les notes de tâche, jamais dans un bloc de code. Une case indentée sous une autre est sa sous-tâche. Le projet d’une case est sa note.
- **Vues.** Les vues de la base dont tous les filtres sont interprétables listent leurs notes de tâche ; les autres sont marquées « non interprétable » avec la raison. Les cases à cocher n’apparaissent que dans les vues intégrées (une base liste des fichiers, pas des lignes).
- **Écriture.** Fusion à trois voies (version affichée, fichier actuel, changement voulu) ; conflit si un même champ a changé des deux côtés ; le fichier n’est remplacé que s’il n’a pas changé depuis sa lecture (sinon la fusion recommence une fois). Écriture atomique, fin de ligne et BOM conservés.
- **Identité.** `pley-id` écrit dans une note au premier changement (même valeur que l’identité affichée, donc stable après un déplacement ou un renommage). Une case à cocher reçoit `^pley-…` au premier changement. Une note ou une ligne copiée reçoit sa propre identité.
- **Titre d’une note.** Changer le titre renomme le fichier, jamais par-dessus une autre note. Obsidian ne met pas à jour les liens vers une note renommée hors de lui : à faire dans Obsidian si besoin.
- **Récurrence.** Une note de tâche répétée reste une seule note : ses dates passent à l’occurrence suivante et `terminée le` garde le jour où elle a été faite. Une case à cocher répétée suit Obsidian Tasks : la prochaine occurrence est une nouvelle ligne au-dessus, l’ancienne est cochée.
- **Suppression.** Une note va dans `.trash` du coffre, comme avec Obsidian ; une case à cocher est retirée avec ses lignes indentées. Les deux s’annulent.
- **Création de la base.** `Pley Tasks/Pley Tasks.base` (4 vues : À faire, Aujourd’hui, Par statut, Terminées) et le dossier `Pley Tasks/Tâches`, avec une tâche d’accueil. Un fichier existant n’est jamais remplacé.

## Limites connues

- Expressions des bases interprétées : voir l’en-tête de `BaseExpression.cs`. Liens, `this`, fonctions anonymes et regex ne le sont pas (signalés comme tels).
- Les clés de tri des vues ne sont pas documentées par Obsidian : `sort` (propriété et direction) est lu quand il est présent, sinon le tri intelligent s’applique.
- Une case à cocher n’a pas d’heure d’échéance (le format d’Obsidian Tasks n’en a pas) ; un rappel `⏰` peut en porter une.
- Le plugin Obsidian Tasks n’est pas nécessaire ; ses options avancées (statuts personnalisés, dépendances `⛔` évaluées, filtre global en dehors d’une étiquette) ne sont pas interprétées, mais toujours conservées dans le fichier.
- Les rappels ne sonnent que si Windows et PleyCompanion tournent (lot 4).

## Tests

`windows/tests/OpenClicky.Core.Tests/PleyTasks` : YAML, propriétés conservées, expressions et refus, bases, cases à cocher, récurrences, requêtes, et service sur un coffre temporaire (création de la base, fusion et conflit, renommage, déplacement, copie, corbeille et annulation, notes privées, base anglaise existante).

## État

- 4 décembre 2026 : contrat (8cded94), moteur, tests et lignes communes (démarrage dans `AppComposition`) sur la branche `claude/project-thread-4ixmho`, PR vers `integration/0.14`.
