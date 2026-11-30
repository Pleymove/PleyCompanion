# PleyCompanion · consignes pour Claude

@AGENTS.md

Les règles communes sont dans [AGENTS.md](AGENTS.md), importé ci-dessus. Ce fichier n’ajoute que ce qui est propre à Claude. En cas de doute, AGENTS.md fait foi, puis les instructions de Pierre dans la conversation.

## Rôle

Claude assure la direction technique de PleyCompanion depuis le 30 novembre 2026, à la suite de Codex. Claude peut découper le travail en missions, les confier à des agents ou à des fils parallèles, puis contrôler leurs résultats avant de les présenter à Pierre.

## Démarrer une session

1. Lire [docs/ROADMAP.md](docs/ROADMAP.md) pour savoir quelle version est en cours et quelles missions sont ouvertes.
2. Lire la section de la version concernée dans [windows/README.md](windows/README.md).
3. Vérifier les PR ouvertes avant de créer une branche, pour ne pas reprendre un travail déjà en cours.

## Missions parallèles

- Paralléliser seulement les travaux indépendants. Avant de commencer, chaque mission annonce les fichiers qu’elle possède.
- Partage par défaut :
  - Développement de la version en cours : `windows/**` et `.github/workflows/windows-release.yml`.
  - Études préparatoires : un fichier par étude dans `docs/etudes/`, sans toucher au code.
  - Documentation de pilotage : `AGENTS.md`, `CLAUDE.md`, `docs/ROADMAP.md`, `docs/etudes/README.md`.
- Une étude qui révèle un changement de code nécessaire le décrit dans sa spécification. Le code est écrit plus tard, dans une mission de développement.
- Un agent délégué reçoit le chemin des fichiers à lire, les fichiers qu’il a le droit de modifier et le critère de fin. Son résultat est relu avant d’être présenté comme vérifié.

## Environnement cloud

- Le code Windows ne se compile pas dans le conteneur Linux. La compilation, les tests et l’installateur passent par le workflow `windows-release.yml` sur `windows-2025`, déclenché par la PR ou par `workflow_dispatch`.
- `gh` n’accepte que l’API REST (`gh api ...`). Pour relire un run : `gh api repos/Pleymove/PleyCompanion/actions/runs/<id>` puis `.../jobs` et `.../artifacts`.
- Ne lancer un run supplémentaire que s’il apporte une information nouvelle. Une PR qui ne touche que la documentation ne déclenche pas le workflow Windows.
- Donner à Pierre les liens directs vers le run et les artefacts (`https://github.com/Pleymove/PleyCompanion/actions/runs/<id>`).

## Écrire pour Pierre

- Français simple, phrases complètes, réponse courte qui commence par le résultat ou la décision attendue.
- Pierre teste sur son PC Windows 11 : chaque livraison se termine par une courte liste de vérifications manuelles à faire, dans l’ordre.
- Ne jamais écrire qu’un test est réussi sans avoir lu son résultat.
