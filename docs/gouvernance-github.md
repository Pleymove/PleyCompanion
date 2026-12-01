# Gouvernance GitHub : CI, revue Codex et protection de `main`

Mise à jour : 1er décembre 2026. Ce document explique pourquoi la CI héritée d’OpenClicky échouait, comment les workflows sont répartis depuis la PR #30, comment la revue de Codex s’insère dans le développement, et fixe la protection de la branche `main`. Pierre a validé la fusion de la PR #30 et le principe de la protection le 1er décembre 2026, avec les ajustements intégrés à la section 4. Les agents ne peuvent pas modifier les réglages du dépôt : Pierre les applique en suivant la section 5.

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
| `windows-required.yml` (nouveau) | Chaque PR | Vérification unique `windows-required` : reprend le résultat de `windows-release.yml` quand des fichiers Windows changent, réussit sinon | Nouveau, voir section 4 |
| `macos.yml` (nouveau) | **À la main** (Actions › « macOS (hérité) » › Run workflow), et automatiquement si une PR ou `main` touche `macos/**`, `.swiftlint.yml` ou ce workflow | SwiftLint, build et tests unitaires de l’app macOS, mêmes commandes qu’avant | Nouveau, avec trois essais pour le seul téléchargement des paquets Swift |
| `linux-release.yml`, `upstream-watch.yml` | Réservés au dépôt OpenClicky d’origine (`if: github.repository == ...`) | Publication Linux d’OpenClicky, veille HeyClicky | Aucun : ils ne font rien dans ce dépôt (runs « skipped ») |

Ce qui n’est **pas** fait, volontairement :

- aucun test n’est désactivé, ignoré ou marqué `continue-on-error` ; le test macOS instable n’est pas exclu : s’il échoue lors d’un lancement manuel, le job échoue ;
- les commandes de build et de test macOS sont strictement les mêmes qu’avant ;
- les contrôles TypeScript et Linux restent sur toutes les PR.

Quand le support macOS redeviendra une priorité : rendre `DictationTakeControllerTests` indépendant du temps (attendre un état plutôt qu’une durée), puis remettre le job macOS sur toutes les PR.

## 3. Revue indépendante par Codex

Codex (OpenAI Codex Code Review) relit les PR en lecteur indépendant. Il lit la section `## Code Review Rules` de [AGENTS.md](../AGENTS.md), qui liste ce qu’il doit vérifier en priorité : régressions, sécurité, confidentialité, fuites de mémoire, performances, threading WPF, conservation des données et qualité des mises à jour. Les fichiers `AGENTS.md` plus proches du code (comme `macos/OpenClicky/AGENTS.md`) s’ajoutent pour leur dossier.

- **Déclenchement** : revue automatique à l’ouverture d’une PR prête pour revue ou au passage de brouillon à prête, ou commentaire `@codex review` (indispensable pour une PR en brouillon). Règle d’économie commune à toutes les missions : une demande par PR prête à intégrer, plus une seule après des changements majeurs ([CLAUDE.md](../CLAUDE.md)). Codex, compte `chatgpt-codex-connector[bot]`, réagit avec 👀, tient à jour un commentaire « Codex Review Summary », puis publie ses remarques ou « Didn't find any major issues » (👍). Sur GitHub, il ne signale que les problèmes P0 et P1. Première revue dans ce dépôt : PR #30, aucune remarque majeure.
- **Non bloquant** : Codex n’est pas une vérification requise. Ses remarques sont lues et traitées avant de demander la fusion, mais la décision reste à Pierre.
- **Traitement** : procédure dans [CLAUDE.md](../CLAUDE.md), section « Revue Codex ». Chaque remarque est corrigée, refusée avec une raison écrite dans le fil, ou reportée et notée dans la PR. Le compte rendu de la PR contient une section « Revue Codex ».

## 4. Protection de `main` : configuration finale

Validée par Pierre le 1er décembre 2026, avec ses ajustements : pas de contournement administrateur permanent, Codex consultatif, Secret Scanning et Push Protection, contrôle Windows obligatoire compatible avec toutes les PR, publications Stable et Bêta intactes.

État au moment de l’écriture : `main` n’a aucune protection ni ruleset. Toutes les PR sont ouvertes au nom de `Pleymove` et fusionnées avec un commit de fusion.

### Règles du ruleset de branche « Protection de main »

| Règle | Réglage | Raison |
|---|---|---|
| Cible | Branche par défaut (`main`) | Les autres branches et les étiquettes ne sont pas concernées. |
| Interdire la suppression | Oui | |
| Interdire le force push | Oui | L’historique de `main` sert de référence aux brouillons de release et au test de mise à niveau. |
| Exiger une PR avant fusion | Oui, **0 approbation requise** | Les PR sont ouvertes au nom de Pierre : GitHub ne permet pas d’approuver sa propre PR. L’accord de Pierre reste donné dans la conversation. |
| Exiger la résolution des conversations | Non | Sinon chaque fil de Codex non résolu bloquerait la fusion, ce qui rendrait Codex bloquant. |
| Vérifications requises | `typescript`, `linux-client`, puis `windows-required` | Contrôles qui démarrent sur **toutes** les PR (voir plus bas pour Windows). |
| Exiger une branche à jour | Non | Avec plusieurs PR en parallèle, chaque fusion forcerait les autres à se remettre à jour et à relancer la CI Windows. |
| Historique linéaire, commits signés | Non | Fusions par commit de fusion ; commits des agents non signés. |
| Contournement | **Aucun** | Les règles s’appliquent à tout le monde, administrateur compris, dans le travail quotidien. En cas d’urgence (vérification requise cassée par GitHub lui-même), Pierre passe le ruleset en « Disabled », répare, puis le remet en « Active ». |
| Revue Codex | **Non requise** | Codex reste consultatif. |

### Contrôle Windows obligatoire : `windows-required`

`windows-release.yml` ne démarre que si une PR touche `windows/**`, `.github/workflows/windows-release.yml` ou `LICENSE`. Exiger directement ses jobs bloquerait toutes les PR de documentation. Le workflow `windows-required.yml` démarre sur **toutes** les PR et produit une seule vérification, `windows-required` :

- aucun fichier Windows modifié : réussite immédiate (le build Windows ne tourne pas non plus) ;
- sinon : il attend le run de `windows-release.yml` du même commit et reprend son résultat. Un job en échec, annulé ou hors délai fait échouer `windows-required`. Rien n’est relancé ni masqué ;
- il ne modifie pas `windows-release.yml` : les missions qui y ajoutent des jobs ou des étapes ne sont pas dérangées, et un nouveau job compte aussitôt ;
- après une relance de `windows-release.yml`, relancer aussi `windows-required` (bouton « Re-run » du check).

Vérifié à la main avec le script du workflow contre de vrais runs : PR #30 (aucun fichier Windows) → réussite immédiate ; PR #27 (run Windows réussi, 6 jobs dont `drawstage-sandbox` et `windows-upgrade-from-beta`) → réussite ; run Windows en échec du commit `192f114` → échec avec le lien du run.

`windows-required` n’est ajouté aux vérifications requises qu’**après** la fusion de son workflow sur `main` : sinon toutes les PR seraient bloquées en attente d’un check qui n’existe pas encore. Les PR ouvertes avant cette fusion reçoivent le check au prochain push ou après une mise à jour depuis `main`.

### Compatibilité avec les publications Stable et Bêta

| Workflow | Ce qu’il écrit | Effet de la protection |
|---|---|---|
| `windows-publish.yml`, `preparer-brouillon` et `preparer-beta` | Brouillon de release ou de préversion, par `GITHUB_TOKEN` | Aucun : il ne pousse sur aucune branche. `preparer-beta` peut toujours partir de la branche d’une PR. |
| `windows-publish.yml`, `publier-brouillon` et `publier-beta` | Publication d’un brouillon existant, ce qui crée l’étiquette `vX.Y.Z` ou `vX.Y.Z-beta.N` | Aucun : le ruleset ne vise que la branche `main`, pas les étiquettes ni les releases. |
| `windows-verify-release.yml` | Rien (lecture seule) | Aucun |
| `windows-release.yml`, `windows-required.yml`, `test.yml`, `macos.yml` | Rien | Aucun |
| `upstream-watch.yml` | Pousserait sur `main`, mais ne tourne que dans le dépôt OpenClicky d’origine | Aucun |
| Agents (Claude, Codex) | Branches `claude/...` et PR, fusion par l’API avec l’accord de Pierre | La fusion reste possible dès que les vérifications requises sont vertes. |

Contrôle après activation : `gh api repos/Pleymove/PleyCompanion/rules/branches/main` doit lister `deletion`, `non_fast_forward`, `pull_request` et `required_status_checks`, et aucune règle ne doit s’appliquer à une étiquette `v*` (`gh api repos/Pleymove/PleyCompanion/rulesets` ne contient qu’un ruleset de cible `branch`).

Une protection des étiquettes `v*` (interdire suppression et modification, **sans** restreindre la création utilisée par `windows-publish.yml`) reste possible plus tard. Elle n’est pas nécessaire tout de suite.

### Détection des secrets

Secret Scanning et Push Protection sont gratuits pour un dépôt public. Activés, ils signalent les clés connues présentes dans le dépôt et son historique, et refusent un push qui en contient une. Validé par Pierre le 1er décembre 2026.

## 5. Ce que Pierre fait lui-même

L’environnement des agents n’a pas le droit de modifier les réglages du dépôt (refus vérifié le 1er décembre 2026 pour les rulesets et pour la sécurité). Trois opérations restent donc à faire par Pierre, dans l’ordre :

1. **Secrets** : Settings › Advanced Security (ou Code security) › activer **Secret Protection** / **Secret scanning**, puis **Push protection**.
2. **Ruleset** : Settings › Rules › Rulesets › New ruleset › **Import a ruleset**, choisir le fichier ci-dessous (`ruleset-main.json`), vérifier l’écran (cible « Default », aucun « Bypass », 2 vérifications requises), puis **Create**.
3. **Après la fusion de `windows-required.yml`** : ouvrir le ruleset › Require status checks to pass › Add checks › `windows-required` (source GitHub Actions) › **Save changes**.

Fichier `ruleset-main.json` (étape 2) :

```json
{
  "name": "Protection de main",
  "target": "branch",
  "enforcement": "active",
  "conditions": { "ref_name": { "include": ["~DEFAULT_BRANCH"], "exclude": [] } },
  "bypass_actors": [],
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

`integration_id: 15368` est l’application GitHub Actions (vérifiée sur les vérifications de `main`). Après chaque étape, l’agent vérifie le résultat par l’API (`rules/branches/main`) et le rapporte à Pierre.

## 6. CI Windows : contrôles obligatoires et captures selon les composants

Décidé dans la mission de nuit du 1er décembre 2026 (section 7 de la demande de Pierre). Avant ce changement, `windows-client` durait environ 21 minutes sur chaque PR Windows, près de sa limite de 30 minutes. Environ 13 de ces minutes servaient aux captures avant/après : 6,5 min pour le curseur, 1,3 pour ses démonstrations, 2,2 pour l’encoche, 2,3 pour les paramètres et 0,6 pour le launcher.

| Job | Contenu | Quand |
|---|---|---|
| `windows-client` | Build, tests Core, installateur et SHA-256, mise à niveau depuis 0.12.10, flux public GitHub, sondes Notes, liens rapides, extraits, Ctrl + K, stress de navigation des paramètres, voix française, presse-papiers, pointage | **Toujours** |
| `windows-update`, `windows-update-channels`, `windows-upgrade-from-beta` | Vraie mise à jour, canaux Stable et Bêta, mise à niveau depuis la dernière bêta | **Toujours** |
| `drawstage-sandbox`, `drawstage-video`, `pocket-french-probe` | Confinement du dessin, vrai export vidéo, voix Pocket | **Toujours** |
| `changes` (Ubuntu, quelques secondes) | Lit les fichiers de la PR et décide quelles captures lancer, avec un tableau dans le résumé du run | Toujours |
| `windows-visual` | Captures et mesures avant/après du launcher, du curseur (avec ses démonstrations), de l’encoche et des paramètres, **en parallèle** de `windows-client` | Pour chaque composant modifié |

Règles de `changes` :

- **Tout** tourne si la PR modifie le workflow, la version (`windows/Directory.Build.props`), le SDK, le projet WPF, ses dépendances verrouillées, `App.xaml` ou le thème. C’est le cas de la PR d’intégration d’où partent les bêtas, car sa version diffère de `main`. Tout tourne aussi sur `main` et lors d’un lancement manuel avec « complet » (coché par défaut).
- Sinon, chaque composant est capturé seulement si ses fichiers changent :
  - launcher : `Launcher/` (Windows et Core) ;
  - curseur : `Overlay/`, `Orb/`, Core `Pointing/` et `Companion/` ;
  - encoche : `Island/`, Core `Pointing/`, `Companion/` et `Shortcuts/` ;
  - paramètres : `MainWindow/`, Core `Settings/` et `Configuration/`.
- Une étape lancée qui échoue fait toujours échouer le run, donc `windows-required`. Rien n’est ignoré après coup ni masqué.
- Ajouter un nouveau contrôle fonctionnel ou de sécurité dans `windows-client`. Ajouter une capture ou une démonstration coûteuse dans `windows-visual`, avec la condition du composant concerné.

Effet attendu : une PR Windows qui ne touche aucun de ces composants n’attend plus que `windows-client`, soit environ 13 minutes de captures en moins sur le chemin critique. Quand tout tourne, les captures avancent en parallèle au lieu de s’ajouter à `windows-client`.

### Points de vigilance

- Une PR **en conflit** avec sa branche de base ne déclenche aucun run `pull_request`, ni `windows-release.yml` ni `windows-required` : GitHub n’a pas de commit de fusion à tester. Après chaque push, l’agent vérifie qu’un run a démarré, sinon il lit `mergeable_state` (`gh api repos/Pleymove/PleyCompanion/pulls/<n> --jq .mergeable_state`, `dirty` = conflit) et fusionne la base dans sa branche.
- État de la protection au 1er décembre 2026 au soir (vérifié par l’API) : ruleset 28483288 actif, aucun contournement, contrôles requis `typescript` et `linux-client`. `windows-required` a été vérifié sur la PR #21 et reste à ajouter par Pierre.
