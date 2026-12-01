# Gouvernance GitHub : CI, revue Codex et protection de `main`

Mise à jour : 1er décembre 2026. Ce document explique pourquoi la CI héritée d’OpenClicky échouait, comment les workflows sont répartis depuis cette PR, comment la revue de Codex s’insère dans le développement, et propose une protection de la branche `main`. **Aucune protection n’est appliquée par ce document** : elle ne le sera qu’avec l’accord explicite de Pierre.

## 1. Analyse des échecs du workflow `tests`

Période analysée : les 153 runs du workflow `tests` (`.github/workflows/test.yml`), du 27 novembre au 1er décembre 2026, lus par l’API GitHub (jobs, journaux et annotations).

| Résultat | Nombre de runs |
|---|---|
| Runs en échec | 104 |
| dont échec dû **uniquement** au job `macos-app` | 102 |
| dont échec du job `typescript` | 2 |
| Échecs du job `linux-client` | 0 sur 153 |

Détail du job `macos-app` (153 exécutions) :

| Issue | Nombre | Cause |
|---|---|---|
| Réussi | 46 | |
| Annulé sans démarrer | 94 | Aucun runner macOS arm64 (`macos-26`) disponible : GitHub annule le job au bout d’environ 15 minutes avec « The job was not acquired by Runner of type hosted even after multiple attempts » et « Due to capacity constraints, jobs targeting macOS arm64 runners may experience longer queue times ». Aucune étape n’a été exécutée. |
| Test instable | 11 | `DictationTakeControllerTests` (10 fois `aCancelledTakeNeverPastesIntoTheNextOne`, 1 fois `aTextBoxClickedJustAfterLettingGoGetsTheWords`). Ces tests reposent sur des délais fixes (polisseur de 0,4 s, attente de 0,6 s) et échouent quand le runner est chargé. |
| Téléchargement | 1 | Le paquet Sparkle (`Sparkle-for-Swift-Package-Manager.zip`) n’a pas pu être téléchargé depuis GitHub. |

Constat : **aucune PR de PleyCompanion n’a modifié `macos/`** (dernier changement de ce dossier : 23 novembre 2026, avant le fork). Les échecs macOS n’ont donc jamais signalé une régression de notre travail. Ils rendaient presque toutes les PR rouges et noyaient les vrais signaux.

Les 2 échecs `typescript` sont de vrais défauts (erreurs ESLint `no-undef` dans du JavaScript de `draw-stage` sur des branches en cours) : ce contrôle reste en place tel quel.

## 2. Nouvelle répartition des workflows (stratégie Windows First)

| Workflow | Déclenchement | Contenu | Changement de cette PR |
|---|---|---|---|
| `windows-release.yml` | PR et `main` qui touchent `windows/**`, à la main | Build, tests Core, installateur, mise à niveau, sondes, mises à jour | Aucun (le fil d’intégration de la bêta 3 en est propriétaire) |
| `windows-publish.yml`, `windows-verify-release.yml` | Version sur `main`, à la main, publication | Brouillons, publication, vérification du vrai flux | Aucun |
| `test.yml` (`tests`) | Chaque PR et `main` | `typescript` (typecheck, lint, skills, changelog, tests, builds) et `linux-client` (pytest) | Job `macos-app` déplacé ; un nouveau push sur une PR remplace le run précédent de cette PR |
| `macos.yml` (nouveau) | **À la main** (Actions › « macOS (hérité) » › Run workflow), et automatiquement si une PR ou `main` touche `macos/**`, `.swiftlint.yml` ou ce workflow | SwiftLint, build et tests unitaires de l’app macOS, mêmes commandes qu’avant | Nouveau, avec trois essais pour le seul téléchargement des paquets Swift |
| `linux-release.yml`, `upstream-watch.yml` | Réservés au dépôt OpenClicky d’origine (`if: github.repository == ...`) | Publication Linux d’OpenClicky, veille HeyClicky | Aucun : ils ne font rien dans ce dépôt (runs « skipped ») |

Ce qui n’est **pas** fait, volontairement :

- aucun test n’est désactivé, ignoré ou marqué `continue-on-error` ; le test macOS instable n’est pas exclu : s’il échoue lors d’un lancement manuel, le job échoue ;
- les commandes de build et de test macOS sont strictement les mêmes qu’avant ;
- les contrôles TypeScript et Linux restent sur toutes les PR.

Quand le support macOS redeviendra une priorité : rendre `DictationTakeControllerTests` indépendant du temps (attendre un état plutôt qu’une durée), puis remettre le job macOS sur toutes les PR.

## 3. Revue indépendante par Codex

Codex (OpenAI Codex Code Review) relit les PR en lecteur indépendant. Il lit la section `## Code Review Rules` de [AGENTS.md](../AGENTS.md), qui liste ce qu’il doit vérifier en priorité : régressions, sécurité, confidentialité, fuites de mémoire, performances, threading WPF, conservation des données et qualité des mises à jour. Les fichiers `AGENTS.md` plus proches du code (comme `macos/OpenClicky/AGENTS.md`) s’ajoutent pour leur dossier.

- **Déclenchement** : revue automatique à l’ouverture d’une PR prête pour revue ou au passage de brouillon à prête, ou commentaire `@codex review` (indispensable pour une PR en brouillon). Codex, compte `chatgpt-codex-connector[bot]`, réagit avec 👀, tient à jour un commentaire « Codex Review Summary », puis publie ses remarques ou « Didn't find any major issues » (👍). Sur GitHub, il ne signale que les problèmes P0 et P1. Première revue dans ce dépôt : PR #30, aucune remarque majeure.
- **Non bloquant** : Codex n’est pas une vérification requise. Ses remarques sont lues et traitées avant de demander la fusion, mais la décision reste à Pierre.
- **Traitement** : procédure dans [CLAUDE.md](../CLAUDE.md), section « Revue Codex ». Chaque remarque est corrigée, refusée avec une raison écrite dans le fil, ou reportée et notée dans la PR. Le compte rendu de la PR contient une section « Revue Codex ».

## 4. Proposition de protection de `main` (à valider par Pierre)

État actuel : `main` n’a aucune protection ni ruleset. Toutes les PR sont ouvertes au nom de `Pleymove` et fusionnées par Pierre avec un commit de fusion.

### Règles proposées (ruleset de branche « Protection de main »)

| Règle | Proposition | Raison |
|---|---|---|
| Cible | Branche par défaut (`main`) | |
| Interdire la suppression | Oui | |
| Interdire le force push | Oui | L’historique de `main` sert de référence aux brouillons de release (`--target` sur un commit de `main`) et au test de mise à niveau. |
| Exiger une PR avant fusion | Oui, **0 approbation requise** | Les PR sont ouvertes au nom de Pierre : GitHub ne permet pas d’approuver sa propre PR, une approbation obligatoire bloquerait tout. L’accord de Pierre reste donné dans la conversation, comme aujourd’hui. |
| Exiger la résolution des conversations | Non, pour l’instant | Sinon chaque fil de Codex non résolu bloquerait la fusion, ce qui rendrait Codex bloquant. |
| Vérifications requises | `typescript` et `linux-client` (application GitHub Actions) | Ce sont les seuls contrôles qui tournent sur **toutes** les PR. |
| Exiger une branche à jour | Non | Avec plusieurs PR en parallèle, chaque fusion forcerait les autres à se remettre à jour et à relancer la CI Windows (temps et minutes). |
| Historique linéaire | Non | Les PR sont fusionnées par commit de fusion. |
| Commits signés | Non | Les commits des agents ne sont pas signés aujourd’hui. |
| Contournement | Rôle administrateur du dépôt (Pierre), réservé aux urgences | Permet de réparer `main` si une vérification requise est cassée par GitHub lui-même. |
| Revue Codex | **Non requise** | Décision de Pierre du 1er décembre 2026. |

### Pourquoi les vérifications Windows ne sont pas requises dès maintenant

`windows-release.yml` ne démarre que si la PR touche `windows/**`. Une vérification requise qui ne démarre jamais reste « en attente » et bloque la fusion des PR de documentation. Étape suivante proposée, **après** la fin des missions qui modifient ce workflow :

1. faire démarrer `windows-release.yml` sur toutes les PR, avec un premier job léger qui regarde les fichiers changés ; les jobs Windows sont ignorés (`if:`) quand rien ne touche `windows/**`. Un job ignoré compte comme réussi pour GitHub ;
2. ajouter alors `windows-client`, `windows-update` et `windows-update-channels` aux vérifications requises.

### Compatibilité avec les workflows de publication

| Workflow | Ce qu’il écrit | Effet de la protection |
|---|---|---|
| `windows-publish.yml` | Brouillons et releases, étiquette `vX.Y.Z` créée à la publication, par `GITHUB_TOKEN` | Aucun : il ne pousse jamais sur `main`. Les règles portent sur la branche, pas sur les étiquettes. |
| `windows-verify-release.yml` | Rien (lecture seule) | Aucun |
| `windows-release.yml`, `test.yml`, `macos.yml` | Rien | Aucun |
| `upstream-watch.yml` | Pousserait sur `main`, mais ne tourne que dans le dépôt OpenClicky d’origine | Aucun |
| Agents (Claude, Codex) | Branches `claude/...` et PR | Aucun : ils ne poussent jamais sur `main`. |

Une protection des étiquettes de version est possible plus tard (ruleset d’étiquettes `v*` interdisant suppression et modification, **sans** restreindre la création, que `windows-publish.yml` utilise). Elle n’est pas nécessaire tout de suite.

### Autre recommandation, gratuite pour un dépôt public

Activer **Secret scanning** et **Push protection** (Settings › Code security, nommé Advanced Security sur certains comptes) : GitHub refuse alors un push qui contient une clé reconnue. Cela répond à la règle du projet sur la détection automatique des secrets. À activer seulement avec l’accord de Pierre.

### Mise en place (par Pierre, après accord)

Settings › Rules › Rulesets › New ruleset › Import a ruleset, avec le fichier suivant, puis vérifier l’écran avant d’enregistrer :

```json
{
  "name": "Protection de main",
  "target": "branch",
  "enforcement": "active",
  "conditions": { "ref_name": { "include": ["~DEFAULT_BRANCH"], "exclude": [] } },
  "bypass_actors": [
    { "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }
  ],
  "rules": [
    { "type": "deletion" },
    { "type": "non_fast_forward" },
    {
      "type": "pull_request",
      "parameters": {
        "required_approving_review_count": 0,
        "dismiss_stale_reviews_on_push": false,
        "require_code_owner_review": false,
        "require_last_push_approval": false,
        "required_review_thread_resolution": false
      }
    },
    {
      "type": "required_status_checks",
      "parameters": {
        "strict_required_status_checks_policy": false,
        "required_status_checks": [
          { "context": "typescript", "integration_id": 15368 },
          { "context": "linux-client", "integration_id": 15368 }
        ]
      }
    }
  ]
}
```

`actor_id: 5` désigne le rôle administrateur du dépôt ; `integration_id: 15368` est l’application GitHub Actions (vérifiée sur les vérifications de `main`). Après l’activation : ouvrir une PR de test qui ne touche que la documentation et vérifier qu’elle est fusionnable une fois `typescript` et `linux-client` verts, puis qu’un push direct sur `main` est refusé.
