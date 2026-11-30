# Étude : intégration de Hermes dans PleyCompanion

Version 2 du 30/11/2026, mise à jour avec les décisions de Pierre. Auteur : Claude (mission 5). Statut : étude, aucun code modifié.
Chemin dans le dépôt : `docs/etudes/hermes.md`. **Le dépôt est public** : ce document ne contient ni nom ni adresse de serveur, ni nom de profil personnel, ni secret.

> **Statut au 30/11/2026, 13 h : suspendu.** Pierre recentre PleyCompanion sur le fonctionnement autonome semi-local (Parakeet, Pocket TTS Estelle, API Claude). Hermes devient une extension facultative à long terme, reportée jusqu'à ce que le produit principal soit mûr. Les missions H1 et H2 ne sont pas engagées ; cette étude est conservée telle quelle pour la reprise.

Légende : **[vérifié]** lu dans le code ou la documentation officielle · **[à vérifier]** à confirmer sur l'instance réelle.

---

## 1. En bref

- Hermes est **Hermes Agent de Nous Research** (logiciel libre, MIT), installé sur le serveur personnel de Pierre (VPS Linux). Il est opérationnel ; l'activation et la version de son API restent à vérifier (procédure fournie à part).
- Répartition décidée par Pierre : **Claude reste l'assistant rapide**, **Hermes devient l'orchestrateur des missions complexes**. Hermes s'appelle **à la voix et depuis le launcher**.
- Hermes expose une **API compatible OpenAI** et une **API de tâches** (`/v1/runs`) avec suivi en direct, approbations et questions. PleyCompanion sait déjà parler à un serveur compatible OpenAI. **[vérifié]**
- Sécurité décidée : **Tailscale** (réseau privé), **profil Hermes dédié à permissions limitées**, **API jamais exposée publiquement**, **clé jamais stockée en clair**, **captures d'écran désactivées par défaut** et envoyées seulement avec l'accord de Pierre.
- Deux missions : **H1** « Connexion et appel de Hermes », **H2** « Missions Hermes » (tâches longues). La partie de H1 qui ne touche que des fichiers nouveaux peut avancer pendant la validation de la 0.12.7 ; le reste attend cette validation.
- Aucune dépense : Tailscale est gratuit en usage personnel, Hermes est déjà en place.

## 2. Décisions de Pierre (30/11/2026)

| Sujet | Décision |
|---|---|
| Rôles | Claude = assistant rapide. Hermes = orchestrateur des missions complexes. |
| Réseau | Tailscale, sous réserve de compatibilité avec ses équipements. Aucune exposition publique de l'API. |
| Profil | Profil Hermes dédié à PleyCompanion, permissions limitées. |
| Clé | Jamais en clair (ni fichier de réglages, ni journal, ni dépôt). |
| Captures d'écran | Envoi facultatif, **désactivé par défaut**, soumis à l'autorisation de Pierre. |
| Invocation | Voix **et** launcher. |
| Modèles | Vérifier la compatibilité multimodale (images). |
| Calendrier | Ne rien engager qui dépende de la 0.12.7 avant sa validation. Préparer en parallèle ce qui est indépendant. |

## 3. Ce que Hermes expose (documentation officielle)

Sources : [API Server](https://hermes-agent.nousresearch.com/docs/user-guide/features/api-server), [Profils](https://hermes-agent.nousresearch.com/docs/user-guide/profiles), [Commandes de profil](https://hermes-agent.nousresearch.com/docs/reference/profile-commands/), [Commandes CLI](https://hermes-agent.nousresearch.com/docs/reference/cli-commands), [Open WebUI + Hermes](https://docs.openwebui.com/getting-started/quick-start/connect-an-agent/hermes-agent).

**API**
- Activation : `API_SERVER_ENABLED=true` et `API_SERVER_KEY=…` dans le `.env` du profil, puis lancement du gateway. Écoute par défaut sur `127.0.0.1:8642` (`API_SERVER_HOST`, `API_SERVER_PORT`).
- Authentification : `Authorization: Bearer <clé>`, obligatoire même en local.
- Questions : `POST /v1/chat/completions` (flux SSE, images `image_url` en `data:` acceptées), `POST /v1/responses`.
- Tâches : `POST /v1/runs` → `run_id`, `GET /v1/runs/{id}` (état), `GET /v1/runs/{id}/events` (SSE : `tool.started`, `tool.completed`, `message.delta`, `run.completed`…), `POST …/stop`, `…/approval`, `…/clarify`.
- Mémoire de conversation : en-têtes `X-Hermes-Session-Key` (portée stable) et `X-Hermes-Session-Id` (une conversation).
- Divers : `GET /v1/models`, `GET /health`, `GET /health/detailed` (authentifié), `GET /v1/capabilities`, `GET /v1/toolsets`, en-tête `Idempotency-Key`, commentaire `: keepalive` toutes les 10 s, événement `hermes.tool.progress`, 10 tâches simultanées par défaut (429 au-delà).

**Profils** **[vérifié]**
- `hermes profile create <nom>` crée un profil dans `~/.hermes/profiles/<nom>/` (`config.yaml`, `.env`, `SOUL.md`, mémoire, sessions, skills). Les clés de canal (dont `API_SERVER_KEY`) ne sont **jamais** copiées d'un autre profil.
- **Chaque profil lance son propre gateway** (`hermes -p <nom> gateway start`, ou `gateway install` pour un service systemd). Un profil dédié peut donc avoir **sa propre API, sur son propre port, avec sa propre clé**.
- Outils d'un profil : liste `toolsets:` dans son `config.yaml` (ex. `web`, `vision`, `memory`, `session_search`, `clarify`, `todo`, `skills`, `terminal`, `file`, `code_execution`, `delegation`, `cronjob`). Un outil dont les prérequis manquent est retiré sans bruit ; `hermes doctor` le signale.
- Attention : **un profil n'est pas un bac à sable**. Il tourne avec le même utilisateur Linux. La limitation vient de la liste d'outils, pas d'une isolation du système.

**[à vérifier]** : le préfixe d'URL `/p/<profil>/` cité par la doc de l'API (lu dans un résumé, non confirmé ailleurs) ; la liste d'outils réellement appliquée aux appels API (`GET /v1/toolsets` le dira) ; la commande d'approbation fine des commandes (non documentée dans les pages lues).

## 4. Ce que PleyCompanion a déjà (Windows)

| Brique | Fichier | Utilité pour Hermes |
|---|---|---|
| Fournisseurs, dont « votre serveur OpenAI » | `windows/src/OpenClicky.Core/Providers/AnswerSource.cs` | Permet un test immédiat (niveau 0). |
| Routeur des fournisseurs | `Providers/ProviderRoute.cs` | Accepte une URL avec ou sans `/v1`. |
| Client OpenAI en flux | `Answers/OpenAIChatAnswerProvider.cs` | Envoie prompt, historique, images et outils ; redemande sans outils si un serveur auto-hébergé les refuse ; ignore les commentaires SSE (`: keepalive` passe) ; délai de silence 120 s. |
| Liste des modèles | `Providers/LocalModels.cs` | Appelle `/v1/models` avec la clé. |
| Voie « question » | `Companion/CompanionManager.AskLane.cs` | Pointage par balise texte `[POINT:x,y]` : fonctionne avec tout modèle qui voit les images. |
| Voie « agent » (Codex via CLI) | `Companion/CompanionManager.AgentLane.cs`, `Agent/OpenClickyAgentClient.cs` | Exige un compte OpenClicky + CLI Node ; inutilisée. **Hermes peut la remplacer.** |
| Launcher | `OpenClicky.Core/Launcher/LocalTools.cs`, `OpenClicky.Windows/Launcher/` | Registre d'outils locaux : point d'entrée de la commande « Hermes ». |
| Réglages | `%LOCALAPPDATA%\PleyCompanion\shell.json` | Clés stockées **en clair** : interdit pour la clé Hermes. |

## 5. Architecture retenue

```
 PC Windows 11 (PleyCompanion)                        Serveur Linux de Pierre
 ┌──────────────────────────────┐                    ┌─────────────────────────────┐
 │ Voix (Parakeet) ─┐           │                    │ Hermes, profil principal    │
 │ Launcher Alt+Esp ┼─► Routeur │                    │   (inchangé, non exposé)    │
 │                  │   │       │   Tailscale        │                             │
 │  « question »  ◄─┘   │       │   (réseau privé,   │ Hermes, profil dédié        │
 │  Claude direct       │       │    HTTPS)          │   gateway sur 127.0.0.1:8643│
 │                      └─ « Hermes, … » ───────────►│   outils limités            │
 │  Capture écran : seulement si autorisée           │   ▲ tailscale serve (privé) │
 │  Clé Hermes : chiffrée DPAPI                      └───┴─────────────────────────┘
 │  Réponse lue par Pocket TTS Estelle               │
 └──────────────────────────────┘
```

- **Gateway séparé pour le profil dédié**, sur un port local distinct (8643 proposé), avec sa propre clé. Le profil principal et ses canaux restent inchangés.
- **Tailscale Serve** publie ce port **uniquement dans le réseau privé Tailscale**, en HTTPS, à une adresse du type `https://<machine>.<réseau>.ts.net:<port>`. Hermes continue d'écouter seulement sur `127.0.0.1`. **Funnel** (public) est interdit.
- **Outils du profil dédié, au départ** : `web`, `vision`, `memory`, `session_search`, `clarify`, `todo`, `skills`. **Exclus** : `terminal`, `file`, `code_execution`, `cronjob`, `messaging`. `delegation` (confier une mission à d'autres profils) ne sera ajouté qu'avec l'accord de Pierre, au moment de H2.
- **Invocation** :
  1. Voix : une demande qui commence par « Hermes, … » ou « Demande à Hermes … » part chez Hermes (préfixe retiré). Tout le reste va à Claude.
  2. Launcher : entrée « Hermes » dans Alt + Espace ; le texte tapé après devient la demande.
- **Captures d'écran** : réglage « Autoriser l'envoi de l'écran à Hermes » **désactivé par défaut**. Il est stocké dans la préférence commune `screen.sharingBySource` (id de source `hermes` → `false` par défaut) créée par la mission 0.12.8 (lot L5, `ScreenPrivacyPolicy`) : une seule règle de confidentialité pour toutes les sources. Quand il est désactivé et que la demande semble porter sur l'écran (« regarde », « ce que je vois », « à l'écran »…), PleyCompanion demande : « Envoyer une capture de l'écran à Hermes ? Oui, une fois / Toujours / Non ». Sans capture, pas de pointage `[POINT]`.
- **Multimodal** : le test de connexion vérifie que le modèle du profil lit une image (section 7, critère T3). Si ce n'est pas le cas, PleyCompanion n'envoie jamais d'image à Hermes et le dit.

### Niveau 0 — test sans code

Dès que Tailscale et le gateway dédié sont en place : Paramètres → Modèles → « Your OpenAI-compatible server », URL Tailscale du profil, clé du profil. Sert uniquement à vérifier la connexion et la qualité des réponses. **Attention** : dans ce mode, la clé est enregistrée en clair et les captures sont envoyées ; à n'utiliser que pour un essai court, puis effacer la clé. La procédure de vérification propose un test équivalent en PowerShell, sans ces deux défauts.

## 6. Sécurité et confidentialité

- API Hermes jamais exposée sur Internet : pas de Funnel, pas de redirection de port, pas de bloc Caddy public.
- Profil dédié, outils limités, sans accès aux données professionnelles ni aux autres profils.
- Clé du profil : générée sur le serveur, saisie une fois dans PleyCompanion, **chiffrée avec DPAPI** (compte Windows de Pierre), jamais affichée en entier, jamais journalisée, jamais dans `shell.json`.
- Captures : désactivées par défaut, consentement explicite, indicateur visible quand une capture part.
- Dépôt public : aucun nom de machine, adresse, nom de profil personnel ni secret dans le code, les tests, la doc ou les artefacts. Les tests utilisent un faux serveur.
- Tailscale Serve ajoute des en-têtes d'identité (`Tailscale-User-Login`…). Ils ne remplacent pas la clé Bearer, qui reste obligatoire.

## 7. Mission H1 — Connexion et appel de Hermes

**But** : Pierre dit « Hermes, … » ou tape « Hermes » dans le launcher, et obtient une réponse de son Hermes, lue par Estelle, en toute sécurité.
**Branche** : `feature/windows-hermes-connection`. **Estimation** : 2 jours.
**Prérequis** : procédure de vérification faite (API active, version connue, Tailscale opérationnel).

### Découpage pour respecter la 0.12.7

- **H1a — peut démarrer pendant la validation de la 0.12.7** (fichiers **nouveaux uniquement**, aucun fichier existant modifié) :
  - `OpenClicky.Core/Hermes/HermesSettings.cs` : URL, nom de profil affiché, option captures, option « toujours » (sans la clé).
  - `OpenClicky.Core/Hermes/HermesClient.cs` : santé (`/health`, `/health/detailed`), `/v1/models`, `/v1/capabilities`, `/v1/toolsets`, question en flux sur `/v1/chat/completions` avec `X-Hermes-Session-Key`, `X-Hermes-Session-Id`, `Idempotency-Key`, sans les outils de PleyCompanion.
  - `OpenClicky.Core/Hermes/HermesStreamReader.cs` : lecture SSE avec nom d'événement (`hermes.tool.progress` → texte d'avancement), `: keepalive`, erreurs 401 / 404 / 409 / 429 traduites en phrases françaises.
  - `OpenClicky.Core/Hermes/HermesInvocation.cs` : détection et retrait du préfixe vocal (« Hermes, », « Demande à Hermes », variantes de transcription « Hermès », « Ermes »).
  - `OpenClicky.Core/Hermes/HermesScreenConsent.cs` : gère seulement le consentement **ponctuel** (« Oui, une fois ») et la détection d'une demande qui porte sur l'écran. L'autorisation durable est la valeur `screen.sharingBySource["hermes"]` (défaut `false`), « Toujours » la passe à `true`. La décision finale passe par `ScreenPrivacyPolicy.Decide` de la 0.12.8 (pause, applications exclues, masques). H1 ne recrée pas cette politique : si H1 fusionne avant la 0.12.8, elle lit seulement la clé `screen.sharingBySource` avec la même valeur par défaut, et la 0.12.8 branche ensuite la source Hermes dans sa politique.
  - `OpenClicky.Core/Hermes/HermesVisionCheck.cs` : génère une petite image avec un mot connu, la soumet, vérifie la réponse.
  - `OpenClicky.Core/Platform/ISecretStore.cs` (interface) et `OpenClicky.Windows/Platform/DpapiSecretStore.cs` (DPAPI, portée utilisateur).
  - Tests unitaires dans `windows/tests/OpenClicky.Core.Tests/Hermes/` avec faux serveur.
- **H1b — après validation de la 0.12.7** (fichiers existants) :
  - Bloc « Hermes » dans la page Modèles issue de la 0.12.7, ressources `Pley.*` : URL, clé (champ masqué), bouton « Tester la connexion », interrupteur captures (désactivé), résultat du test multimodal.
  - Branchement de la voie « question » (`CompanionManager.AskLane.cs`) : préfixe détecté → Hermes, sinon source habituelle.
  - Entrée « Hermes » dans le launcher.
  - Carte de consentement capture dans l'îlot ; texte d'avancement « Hermes : recherche web… ».
  - Champs JSON ajoutés à `shell.json` (sans la clé), noms compatibles.
  - Points de rencontre avec la 0.12.8 : `AnswerSource.cs` et `CompanionManager.AskLane.cs`. La mission qui fusionne en second rebase.

### Tests et critères d'acceptation

- **T1 — unitaires (CI Windows x64)** : en-têtes, absence d'outils, keepalive, `hermes.tool.progress`, erreurs traduites, préfixes FR et variantes, consentement capture (défaut refus), clé absente de `shell.json` et des journaux, URL Tailscale avec port.
- **T2 — non-régression** : suite complète, dont `AnswerProviderHttpTests` et le routeur. Toutes les fonctions validées en 0.12.6 / 0.12.7 inchangées.
- **T3 — multimodal** : le test de connexion indique « Hermes lit les images » ou « Hermes ne lit pas les images : aucune capture ne lui sera envoyée ».
- **T4 — manuel (Pierre)** : « Hermes, quel temps fait-il demain ? » ; question tapée dans le launcher ; refus puis acceptation d'une capture ; conversation de 3 tours (Hermes se souvient) ; Tailscale coupé (message clair) ; mise à niveau depuis 0.12.7 avec réglages conservés.
- Livrables : installateur versionné + SHA-256 dans les artefacts GitHub Actions, captures avant/après de la page Modèles.

## 8. Mission H2 — Missions Hermes (tâches longues)

**But** : « Hermes, prépare… » lance une vraie mission ; PleyCompanion montre l'avancement, relaie les questions et validations, et rend le résultat.
**Branche** : `feature/windows-hermes-missions`. **Prérequis** : H1 fusionnée. **Estimation** : 3 jours.

- Choix de la voie : « Hermes, lance une mission … » ou entrée launcher « Mission Hermes » → `/v1/runs` ; une simple question reste sur H1. (Option ultérieure : Hermes répond lui-même qu'une demande mérite une mission.)
- Démarrage : `POST /v1/runs` avec la demande, une consigne « réponds en français, court », la capture seulement si autorisée, `Idempotency-Key`.
- Suivi : `GET /v1/runs/{id}/events` → îlot « Hermes travaille : recherche web (2/5)… » ; liste des missions en cours dans le panneau Agents existant, à la place des sessions Codex.
- Validation et questions : `approval` / `clarify` lues par Estelle et affichées avec boutons ; réponse vocale ou clic renvoyée à Hermes. Aucune validation automatique.
- Arrêt : « Stop » ou Échap → `POST /v1/runs/{id}/stop`.
- Reprise : au redémarrage, PleyCompanion relit l'état des missions connues (`GET /v1/runs/{id}`) ; les notifications hors PC restent celles de l'application Hermes.
- Carte de résultat existante remplie avec la réponse finale ; lecture par Estelle.
- La voie Codex n'est pas supprimée : réglage « Voie agent : Hermes / Codex ».
- Permissions : ajout éventuel de `delegation` au profil dédié, seulement avec l'accord de Pierre.
- Tests : faux serveur d'événements (démarrage, outil, question, validation, fin, interruption, 429), non-régression, test manuel d'une mission de 10 minutes avec une validation.

## 9. Questions encore ouvertes

1. Version de Hermes et état de l'API : réponse attendue de la procédure de vérification.
2. Tailscale fonctionne-t-il sur le serveur et le PC (et le téléphone, si utile) ?
3. Quel modèle utilise le profil dédié, et lit-il les images ? (Le test T3 répondra.)
4. Pour H2 : Hermes pourra-t-il confier des missions à tes autres profils (outil `delegation`) ?

## 10. Risques

| Risque | Effet | Parade |
|---|---|---|
| Hermes plus lent que Claude | Attente perçue | Claude reste la voix rapide ; Hermes seulement sur appel explicite, avec texte d'avancement. |
| Profil non isolé du système | Un outil mal limité agit sur le serveur | Pas de `terminal`, `file`, `code_execution` ; vérification par `GET /v1/toolsets`. |
| Préfixe vocal mal transcrit | Hermes pas appelé | Variantes reconnues ; launcher en secours. |
| Modèle sans vision | Pas de pointage via Hermes | Test T3, captures jamais envoyées dans ce cas. |
| Historique envoyé deux fois (PleyCompanion + session Hermes) | Réponses confuses | Avec `X-Hermes-Session-Id`, n'envoyer que la dernière demande ; à confirmer au premier test. |
| Évolution de l'API Hermes | Panne après mise à jour | `GET /v1/capabilities` au test de connexion, message clair. |
| Conflit avec la 0.12.7 | Fusion difficile | H1a en fichiers nouveaux uniquement ; H1b après validation. |
