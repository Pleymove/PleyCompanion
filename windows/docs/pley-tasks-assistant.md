# Pley Tasks : assistant, launcher et rappels (lot 4, 0.14)

Ce document décrit ce que le lot 4 ajoute à Pley Tasks : les commandes à la voix et au clavier, l’outil `pley_tasks` des modèles, les lignes « taches » d’Alt + Espace, les actions des routines et les rappels locaux. Le moteur, la base Obsidian et le format des tâches sont décrits dans [pley-tasks.md](pley-tasks.md) (lot 1).

## Règles communes

- **Une seule base** : seule la base connectée dans Pley Tasks est lue et modifiée. Sans base, l’assistant propose « Connecter une base » ou « Créer ma base automatiquement » et ne touche à rien.
- **Un changement à la fois** : une demande qui ajoute, termine, reporte ou rappelle **une** tâche est faite tout de suite. Plusieurs changements (« transforme ta réponse en tâches », « décale tout à demain ») deviennent une **proposition** : rien n’est écrit avant « oui » à la voix ou le bouton « Ajouter » / « Confirmer » de la carte. La proposition expire après 2 minutes.
- **Annuler** : « annule » défait les 10 derniers changements de l’assistant pendant 5 minutes.
- **Lecture seule** : une tâche que le moteur ne peut pas écrire (fichier protégé, format non reconnu) n’est jamais modifiée.
- **Confidentialité** : les commandes reconnues ne partent vers aucun fournisseur IA. Pour une question sur la journée ou les tâches, la réponse de Claude reçoit au plus 30 tâches proches (titre, échéance, priorité, projet), comme des données et jamais comme des instructions. Les descriptions et les chemins ne sont jamais envoyés. Réglage `tasks.assistant.share` (vrai par défaut) pour couper ce partage.

## Commandes reconnues sur le PC

Sur toutes les voies vocales qui transcrivent sur le PC, et dans l’assistant écrit (`Core/TaskAssistant/TaskVoiceCommands.cs`) :

| Phrase | Effet |
|---|---|
| « Ajoute une tâche appeler Marc demain 14 h #perso !haute » | Ajout, avec la lecture française de la date, de l’heure, des #étiquettes, du +Projet, de la !priorité et de la récurrence (« tous les lundis ») |
| « Rappelle-moi d’envoyer le devis vendredi à 9 h » | Ajout avec un rappel |
| « Qu’ai-je à faire aujourd’hui ? », « demain », « cette semaine », « en retard » | La liste dite et affichée |
| « Termine cette tâche », « Marque la tâche devis comme faite » | Terminer (« cette tâche » : la dernière ouverte ou citée, pendant 10 minutes) |
| « Reporte cette tâche à demain », « Décale la tâche devis à lundi » | Reporter (le rappel suit l’échéance) |
| « Rappelle-moi cette tâche dans une heure » | Rappel sur une tâche existante |
| « Transforme ta réponse en tâches » | Les éléments de liste de la dernière réponse, proposés |
| « Ouvre mes tâches » | Le gestionnaire |
| « Oui » / « Non » / « Annule » | Répondre à une proposition, défaire le dernier changement |

« Aide-moi à organiser ma journée » reste une question pour Claude : elle reçoit les tâches du jour et en retard, triées par échéance et priorité, et Claude propose une organisation. S’il veut changer plusieurs tâches, il passe par l’outil `pley_tasks`, donc par une proposition.

## Outil `pley_tasks`

Offert à la voix rapide (Realtime) et aux réponses de Claude tant qu’une base est connectée (`Core/TaskAssistant/TaskAssistantTool.cs`). Arguments : `request` (les mots de la personne), `action` (`add`, `list`, `complete`, `postpone`, `remind`), `tasks` (une tâche par ligne), `when`, `view`. Les mots de la personne passent avant l’action choisie par le modèle. Une action inconnue ne change rien.

## Launcher (Alt + Espace)

- `taches` (ou `todo`) seul : les tâches du jour et en retard ; `taches demain`, `taches retard`, `taches semaine`, `taches toutes`, `taches terminees` : la liste demandée.
- `taches` suivi d’un texte : ligne « Ajouter : « … » » avec l’aperçu de ce qui est compris, puis les tâches qui ressemblent.
- Sans le mot-clé, trois lettres ou plus montrent seulement les tâches qui correspondent bien.
- Entrée ouvre la tâche dans Pley Tasks ; l’action secondaire la termine ; Ctrl + K propose « Reporter à demain », « Me le rappeler dans une heure », « Ouvrir dans Obsidian » et « Copier le titre ».
- Les lignes sont privées (jamais gardées dans l’historique du launcher).

## Extension et routines

Extension intégrée `pley.taches` (permissions `tasks.read`, `tasks.write`, `pley.app`, `clipboard.write`), qui possède le fournisseur `tasks`. Actions pour les routines : `tasks.add` (une ligne d’ajout rapide), `tasks.today` (les tâches du jour dans la bulle) et `tasks.open`. Aucune action de routine ne termine, ne reporte ni ne supprime une tâche existante.

## Rappels locaux

- Le rappel est la propriété « rappel » de la tâche, écrite dans son fichier Markdown : il survit à un redémarrage, à une réinstallation et suit le coffre sur un autre PC.
- **Windows et PleyCompanion doivent être ouverts** pour qu’un rappel s’affiche. Il n’y a ni serveur ni notification envoyée de l’extérieur.
- PleyCompanion regarde les tâches à chaque changement et au moins une fois par minute (un PC sorti de veille ou une horloge changée est vu en moins d’une minute).
- Un rappel venu pendant que PleyCompanion était fermé est montré au démarrage suivant comme « Rappel manqué ». Un rappel manqué depuis plus de 7 jours est seulement noté, pour ne pas inonder l’écran avec un ancien coffre.
- La carte reste jusqu’à la réponse : « Terminer », « Plus tard » (10 minutes) ou « Ouvrir ». Trois cartes au plus ; au-delà, une carte résume les autres. Une tâche terminée ne reçoit jamais de rappel.
- Les rappels déjà montrés sur ce PC sont notés dans `%LOCALAPPDATA%\PleyCompanion\tasks-reminders.json` (identifiants et moments, jamais un titre ; 2 000 entrées au plus). Un fichier abîmé est ignoré sans rien casser.

## Fichiers

| Chemin | Rôle |
|---|---|
| `Core/TaskAssistant/TaskWhen.cs`, `TaskQuickAdd.cs` | Lecture française des dates et de l’ajout rapide |
| `Core/TaskAssistant/TaskVoiceCommands.cs`, `TaskListExtractor.cs` | Commandes reconnues, listes d’une réponse |
| `Core/TaskAssistant/TaskAssistant.cs` | Règles des changements, propositions, annulation |
| `Core/TaskAssistant/TaskAssistantTool.cs`, `TaskPrompt.cs` | Outil `pley_tasks`, tâches données à Claude |
| `Core/TaskAssistant/TasksLauncherProvider.cs`, `TaskActions.cs` | Launcher, extension et actions |
| `Core/TaskAssistant/TaskReminders.cs` | Planificateur et journal des rappels |
| `Core/Companion/CompanionManager.Tasks.cs` | Branchement dans l’assistant vocal et écrit |
| `Windows/TaskReminders/` | Cartes de rappel et de proposition, module, sonde `--pley-smoke-task-reminders` |

## Intégration (AppComposition)

Après la création du moteur (`PleyTasksHub.Service`) et du gestionnaire (`PleyTasksHub.Window`), avant `ExtensionsModule.Create` :

```csharp
taskReminders = TaskReminders.TaskRemindersModule.Create(dispatcher);
providers.Register(taskReminders.LauncherProvider);
```

Puis `try { taskReminders.Dispose(); } catch …` dans `Dispose()`. L’extension `pley.taches` et ses actions sont déjà ajoutées par `BuiltInExtensions.AddAll`.
