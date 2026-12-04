# Pley Tasks : module de l’encoche et widget flottant (lot 3)

Ce document décrit la partie visible en permanence de Pley Tasks : le module « Tâches » de l’encoche et le widget flottant. Le moteur (coffre Obsidian, bases, écriture des fichiers) est décrit dans [pley-tasks.md](pley-tasks.md). Ces deux surfaces n’ont pas de modèle à elles : elles lisent `IPleyTaskService.Snapshot` et passent chaque changement par le moteur.

## Fichiers

| Chemin | Rôle |
|---|---|
| `Core/TaskWidget/TaskWidgetSettings.cs` | Réglages du widget (`tasks.widget.*`) et textes français des modes et positions |
| `Core/TaskWidget/TaskWidgetLayout.cs` | Placement multi-écrans en pixels : coins, position libre, aimantation, ouverture de la pastille |
| `Core/TaskWidget/TaskWidgetBehaviour.cs` | Survol avec délai, mode passif (retour après 2 s), visibilité (masqué un moment, plein écran) |
| `Core/TaskWidget/TaskLines.cs` | Lignes de tâches lisibles en français (échéance, priorité, sous-tâches), compteur, messages sans base |
| `Core/Plugins/Tasks/TasksPlugin.cs` | Composant « Tâches » de l’encoche et ses réglages (`tasks.island.*`) |
| `Core/Plugins/Tasks/TasksSettingsItems.cs` | Lignes de Paramètres › Encoche |
| `Windows/TaskWidget/*` | Widget (fenêtre, poignée, gestionnaire), liste commune, actions, sonde |
| `Windows/Plugins/Tasks/*` | Vue de l’encoche, compteur près de la poignée, cartes de réglages |

## Encoche

- Le module s’active dans Paramètres › Encoche › Outils › « Tâches ».
- Il affiche la vue choisie (Aujourd’hui par défaut), ses premières tâches à cocher, un champ d’ajout, « Ouvrir le gestionnaire » et « Épingler le widget ».
- Le nombre de tâches restantes s’affiche à gauche de la poignée de l’encoche fermée (réglable). Il n’apparaît ni sans base, ni quand tout est fait, ni dans un tiroir latéral.
- Sans base : « Connecter une base » ouvre le gestionnaire sur ce choix, « Créer ma base automatiquement » crée `Pley Tasks/Pley Tasks.base` sans jamais remplacer un fichier.
- L’ouverture au survol ou au clic est le réglage commun de l’encoche.

## Widget flottant

- Trois apparences : pastille compacte (compteur, la liste s’ouvre après le délai de survol), tâches transparentes avec halo de lisibilité et couleur de texte automatique (comme Pley Notes), fenêtre flottante à opacité réglable.
- Mode passif : les clics traversent le widget. Une petite poignée ronde le rend utilisable ; il redevient passif 2 s après le départ du pointeur.
- Position : un des quatre coins de l’écran choisi, ou la place où on l’a glissé (aimanté aux coins à moins de 28 px). Toujours dans la zone de travail : jamais sur la barre des tâches.
- Concentration : masqué automatiquement devant une application en plein écran (réglable), ou masqué 30 min, 1 h ou jusqu’à demain matin.
- Le widget ne prend jamais le clavier : seul son champ d’ajout l’emprunte, et Entrée ou Échap le rend à l’application de devant. Le champ comprend l’ajout rapide en français du lot 4 (« demain 14 h », « #courses », « !haute »).
- Tous les réglages sont dans son menu « … » et dans Paramètres › Encoche › Widget des tâches.

## Préférences

| Clé | Défaut |
|---|---|
| `tasks.widget.enabled` | désactivé |
| `tasks.widget.mode` | `compact` |
| `tasks.widget.passive` | désactivé |
| `tasks.widget.opacity` | 0,92 (0,35 à 1) |
| `tasks.widget.anchor` | en haut à droite |
| `tasks.widget.screen`, `freeX`, `freeY`, `width` | écran principal, 300 DIP |
| `tasks.widget.maxTasks` | 6 |
| `tasks.widget.fields` | échéance, priorité |
| `tasks.widget.hoverDelayMs` | 450 ms |
| `tasks.widget.hideInFullScreen` | activé |
| `tasks.widget.hiddenUntil` | aucun |
| `tasks.widget.view`, `tasks.island.view` | `today` |
| `tasks.island.maxVisible` | 5 |
| `tasks.island.fields` | échéance, priorité |
| `tasks.island.showCount` | activé |

Une valeur absente ou inconnue garde le défaut ; rien n’est réécrit au démarrage.

## Vérification

- Tests Core : `TaskWidgetTests`, `TaskLinesTests`, `TasksSettingsItemsTests`, `IslandComponentsTests`.
- Sonde Windows `--pley-smoke-task-widget <dossier>` (job `windows-client`, artefact `windows-x64-pley-task-widget`) : clavier laissé à l’application de devant, délai de survol, quatre coins, clics traversants et poignée, couleur de texte automatique, état sans base, module de l’encoche et compteur, captures à 96, 120, 144 et 192 ppp.
