# Étude : intégration de Hermes dans PleyCompanion

Date : 30/11/2026. Auteur : Claude (mission 5). Statut : étude, aucun code modifié.
Version publique : les détails de l'infrastructure personnelle de Pierre (serveur, noms de profils, abonnements) sont retirés de ce dépôt public.

Légende : **[vérifié]** lu dans le code ou la documentation officielle · **[hypothèse]** à confirmer par Pierre ou par un test.

---

## 1. En bref

- Hermes est **Hermes Agent de Nous Research** (logiciel libre, MIT). Il expose déjà une **API compatible OpenAI** (`/v1/chat/completions`, `/v1/responses`) et une **API de tâches** (`/v1/runs`) avec suivi en direct, approbations et questions. **[vérifié]**
- PleyCompanion sait déjà parler à **n'importe quel serveur compatible OpenAI** (réglage « Your OpenAI-compatible server »). On peut donc **tester Hermes dès aujourd'hui, sans une ligne de code** (niveau 0). **[vérifié dans le code]**
- La vraie valeur arrive en deux missions courtes après la 0.12.7 :
  - **H1** : Hermes comme fournisseur « question » à part entière (profil dédié, mémoire de conversation, clé protégée, indicateur « Hermes utilise l'outil… »).
  - **H2** : Hermes comme **voie « agent »** pour les tâches longues (« Hermes, prépare… »), avec suivi, approbation à la voix et carte de résultat. Elle remplace la voie Codex héritée d'OpenClicky, qui demande un compte OpenClicky.
- Point bloquant principal : **comment le PC Windows joint le serveur Hermes** en sécurité. Hermes écoute par défaut sur `127.0.0.1:8642` et son API donne accès au terminal du serveur. Recommandation : **réseau privé (Tailscale, gratuit)** plutôt qu'une exposition publique.
- Aucune dépense nécessaire.

## 2. Ce qu'on sait de Hermes chez Pierre

| Fait | Source |
|---|---|
| Hermes = Hermes Agent (Nous Research). Les skills OpenClicky reprennent déjà son format `SKILL.md`. | `reference/hermes-skill-license.txt`, `docs/architecture.md` **[vérifié]** |
| Pierre utilise Hermes comme orchestrateur personnel, avec plusieurs profils spécialisés, et migre vers une instance auto-hébergée sur son propre serveur. Modèles distants (Claude, Codex), pas d'inférence locale. | Informations de Pierre **[vérifié]** |
| L'API serveur (`API_SERVER_ENABLED`) est-elle activée sur le nouveau serveur ? | **[inconnu]** |
| Certains profils sont professionnels : ils doivent rester hors de portée de PleyCompanion. | Informations de Pierre **[vérifié]** |

## 3. Ce que Hermes expose (documentation officielle)

Source : [API Server](https://hermes-agent.nousresearch.com/docs/user-guide/features/api-server), [Open WebUI + Hermes](https://docs.openwebui.com/getting-started/quick-start/connect-an-agent/hermes-agent), [Subscription Proxy](https://hermes-agent.nousresearch.com/docs/user-guide/features/subscription-proxy).

- **Activation** : `API_SERVER_ENABLED=true` et `API_SERVER_KEY=…` dans le `.env` de Hermes, puis `hermes gateway`. Écoute par défaut `127.0.0.1:8642` (`API_SERVER_HOST`, `API_SERVER_PORT`).
- **Authentification** : `Authorization: Bearer <API_SERVER_KEY>`, obligatoire même en local. Un **préfixe par profil** existe (`/p/<profil>/…`) avec la clé propre au profil ; un profil sans clé est refusé.
- **Questions** : `POST /v1/chat/completions` (flux SSE, images `image_url` en `data:` acceptées), `POST /v1/responses` (historique gardé côté serveur via `previous_response_id` ou `conversation`).
- **Tâches** : `POST /v1/runs` → `run_id`, puis `GET /v1/runs/{id}/events` (SSE : `tool.started`, `tool.completed`, `message.delta`, `run.completed`…), `POST …/stop`, `…/approval`, `…/clarify`.
- **Mémoire de conversation** : en-tête `X-Hermes-Session-Key` (portée stable, mémoire) et `X-Hermes-Session-Id` (conversation précise). Sans en-tête, la session est déduite du prompt système + premier message.
- **Divers** : `GET /v1/models` (renvoie le nom du profil, ou `hermes-agent`), `GET /health`, `GET /health/detailed` (authentifié), `GET /v1/capabilities`, `Idempotency-Key`, commentaire `: keepalive` toutes les 10 s dans les flux, 10 tâches simultanées par défaut. Événement SSE propre `hermes.tool.progress` dans `/v1/chat/completions`.
- **Exécution** : les outils de Hermes (terminal, fichiers, web, mémoire, skills) tournent **sur le serveur Hermes**, pas sur le PC.
- **Subscription proxy** (`hermes proxy`, port 8645) : simple relais d'inférence sans agent ni outils, et sans authentification. **Pas utile** ici.

Les points de la fin de la page officielle (profils, `/v1/runs` détaillé, CORS) ont été lus via un résumé : **à revérifier** sur l'instance réelle (`hermes --version`).

## 4. Ce que PleyCompanion a déjà (Windows)

| Brique | Fichier | Utilité pour Hermes |
|---|---|---|
| Liste des fournisseurs, dont « votre serveur OpenAI » | `windows/src/OpenClicky.Core/Providers/AnswerSource.cs` | Point d'entrée naturel d'un fournisseur `Hermes`. |
| Routeur unique des fournisseurs | `Providers/ProviderRoute.cs` | Accepte une URL avec ou sans `/v1`, donc aussi `https://…/p/pleycompanion`. |
| Client compatible OpenAI en flux | `Answers/OpenAIChatAnswerProvider.cs` | Envoie prompt système, historique, captures d'écran et outils ; si un serveur auto-hébergé refuse les outils (400), redemande sans. Ignore les commentaires SSE, donc le `: keepalive` de Hermes passe. Délai de silence : 120 s. |
| Création du fournisseur | `Answers/AnswerProviderFactory.cs` | Sans modèle choisi, prend le premier de `/v1/models` : avec Hermes, ce sera le profil. |
| Liste des modèles | `Providers/LocalModels.cs` | Appelle `/v1/models` avec la clé. |
| Réglage de la source | `MainWindow/SettingsModelsPage.cs` | URL + clé facultative (en cours de refonte dans la 0.12.7). |
| Voie « question » | `Companion/CompanionManager.AskLane.cs` | Le pointage passe par une balise texte `[POINT:x,y]` : il marche avec tout modèle qui voit les images, donc avec Hermes si le modèle derrière voit les images. |
| Voie « agent » (Codex via la CLI `openclicky`) | `Companion/CompanionManager.AgentLane.cs`, `Agent/OpenClickyAgentClient.cs` | Ne tourne que si un compte « clés propres » + la CLI Node sont présents. Pierre ne l'utilise pas. **Hermes peut la remplacer.** |
| Réglages | `%LOCALAPPDATA%\PleyCompanion\shell.json` (`Configuration/OpenClickyShellSettings.cs`) | Les clés y sont **en clair**. Acceptable pour une clé de modèle, **pas pour une clé Hermes** qui ouvre un terminal sur le serveur. |

## 5. Architecture proposée

```
 PC Windows (PleyCompanion)                         Serveur Hermes
 ┌───────────────────────────┐   réseau privé    ┌──────────────────────────┐
 │ Voix (Parakeet) ─┐        │   (Tailscale)     │ Hermes gateway :8642     │
 │ Launcher Alt+Esp ┼─► Routeur ─── HTTPS/Bearer ──►  profil « pleycompanion »│
 │ Capture écran ───┘   │    │                   │   outils, mémoire, cron  │
 │                      ▼    │                   │   délégation profils     │
 │  Claude direct (rapide)   │                   └──────────────────────────┘
 │  Pocket TTS Estelle ◄─────┘ réponse lue à voix haute
 └───────────────────────────┘
```

Principe : **Claude reste la voix rapide** (configuration préférée de Pierre). **Hermes devient le « cerveau long »** : mémoire personnelle, tâches, outils serveur. On choisit Hermes par une règle simple, pas par un classifieur payant :

1. **Phrase d'appel** : une question qui commence par « Hermes, … » ou « Demande à Hermes … » part chez Hermes (le préfixe est retiré).
2. **Launcher** : commande « Hermes » dans Alt + Espace (texte libre → tâche).
3. **Réglage** « Hermes répond à toutes mes questions » (désactivé par défaut).

### Niveau 0 — test sans code (possible dès que le serveur est accessible)

Paramètres → Modèles → « Your OpenAI-compatible server » : URL du serveur Hermes (ex. `https://hermes.<réseau-privé>/p/pleycompanion`), clé = clé API du profil. Puis choisir cette source pour répondre.

Ce qu'on vérifie : réponse en français, lecture vocale, délai, pointage `[POINT]` sur une capture, comportement de la mémoire d'une question à l'autre, refus éventuel des outils PleyCompanion (le client redemande alors sans eux).

Limites connues : pas de mémoire de session maîtrisée, clé en clair, pas d'indication pendant que Hermes travaille, délai de 120 s si Hermes reste muet (le `keepalive` devrait l'éviter).

### Niveau 1 — mission H1 : fournisseur Hermes dédié (voie « question »)

Spécification détaillée en section 7.

### Niveau 2 — mission H2 : Hermes comme voie « agent »

- « Hermes, prépare le compte rendu de… » → `POST /v1/runs` avec la transcription, l'instruction « réponds en français, court », et la capture **seulement si Pierre l'a autorisé**.
- L'îlot affiche l'avancement (`tool.started` → « Hermes cherche sur le web… »), la carte de résultat affiche la réponse finale, Estelle la lit.
- `approval` et `clarify` : la question de Hermes est lue à voix haute et affichée avec deux boutons ; la réponse vocale de Pierre est renvoyée.
- « Stop » ou Échap → `POST /v1/runs/{id}/stop`.
- Les tâches qui durent (Pierre ferme le PC) restent côté Hermes, qui notifie déjà via son application ; PleyCompanion ne fait que relire l'état au retour (`GET /v1/runs/{id}`).
- Remplace la voie Codex dans `CompanionManager.AgentLane.cs`, sans casser cette dernière (choix de la voie agent dans les réglages).

### Niveau 3 — plus tard : Hermes pilote PleyCompanion

Hermes appelle PleyCompanion pour **montrer** quelque chose à l'écran (pointer, surligner, guider pas à pas). À concevoir avec les études 3 (curseur) et 4 (compréhension de l'écran) : un petit serveur MCP local exposé uniquement sur le réseau privé, ou un canal retour dans la réponse (`[POINT]`). Hors périmètre de H1/H2.

## 6. Réseau, sécurité et confidentialité

| Option d'accès | Coût | Avis |
|---|---|---|
| **Tailscale** (serveur + PC dans le même réseau privé) | gratuit (usage personnel) | **Recommandé.** Hermes peut rester sur une adresse privée, rien d'exposé sur Internet. |
| Tunnel SSH (`ssh -L 8642:127.0.0.1:8642`) | gratuit | Bien pour le test du niveau 0, pénible au quotidien. |
| Caddy HTTPS public + clé | gratuit | Déconseillé : l'API donne un terminal sur le serveur ; une clé qui fuit suffit. Si retenu : liste d'IP autorisées et profil très restreint. |

Règles à appliquer :
- **Profil dédié `pleycompanion`** avec sa propre clé, ses propres outils et **aucun accès** aux profils professionnels ni à leurs données.
- **Clé Hermes chiffrée sur le PC** (DPAPI Windows, compte utilisateur), jamais dans `shell.json` en clair, jamais dans les journaux.
- **Captures d'écran** : elles quittent le PC vers le serveur puis vers le modèle distant. Envoi **facultatif et désactivé par défaut**, pour les questions comme pour les tâches, et seulement après autorisation explicite de Pierre dans les réglages (décision du 30/11/2026).
- Aucune donnée personnelle ou secret dans le dépôt, les tests ou les artefacts CI. Les tests utilisent un faux serveur.

## 7. Spécification de la mission H1 (prochaine mission Hermes)

**Titre** : Hermes comme fournisseur de réponses (Windows).
**Branche** : `feature/windows-hermes-provider`. **Prérequis** : 0.12.7 fusionnée (elle refond la page des réglages de modèles) et niveau 0 testé par Pierre.
**Estimation** : 1 à 2 jours de développement, une PR.

### Comportement attendu

1. Nouvelle source `Hermes` dans la liste des fournisseurs, avec son propre bloc de réglages : adresse du serveur, profil (texte, défaut `pleycompanion`), clé, bouton **« Tester la connexion »**.
2. « Tester la connexion » appelle `GET /health` puis `GET /health/detailed` et `GET /v1/models` avec la clé ; affiche « Connecté à Hermes (profil pleycompanion) » ou une phrase claire (serveur muet, clé refusée, profil inconnu).
3. Les questions envoyées à Hermes portent :
   - `X-Hermes-Session-Key: pleycompanion` (mémoire stable de Pierre côté Hermes) ;
   - `X-Hermes-Session-Id` : un identifiant par conversation, renouvelé quand la conversation PleyCompanion est remise à zéro ;
   - `Idempotency-Key` : un identifiant par question (pas de double exécution en cas de nouvelle tentative).
4. Les outils rapides de PleyCompanion **ne sont pas envoyés** à Hermes (il a les siens) ; la consigne de réponse courte en français reste dans le prompt. La capture d'écran n'est jointe que si Pierre a activé le réglage « Envoyer l'écran à Hermes » (désactivé par défaut) ; la consigne de pointage `[POINT]` n'est ajoutée que dans ce cas.
5. L'événement `hermes.tool.progress` met à jour le texte de l'îlot (« Hermes : recherche web… ») sans casser la lecture du flux.
6. Routage : phrase d'appel « Hermes, … » / « Demande à Hermes … » (FR et EN), commande « Hermes » dans le launcher Alt + Espace (texte libre), plus le réglage « Hermes répond à toutes mes questions » (désactivé par défaut). Les autres questions gardent la source actuelle, Claude par défaut.
7. Clé enregistrée chiffrée via une abstraction de plateforme (`ISecretStore` dans Core, DPAPI dans `OpenClicky.Windows`) ; migration automatique si Pierre avait mis la clé dans « votre serveur OpenAI ».
8. Erreurs lues à voix haute en français simple : « Hermes ne répond pas », « Hermes a refusé la clé », « Hermes est occupé, réessaie dans un instant » (429).

### Fichiers concernés (indicatif)

- `OpenClicky.Core/Providers/AnswerSource.cs`, `ProviderRoute.cs` : nouvelle source et ses réglages.
- `OpenClicky.Core/Answers/AnswerProviderFactory.cs`, `OpenAIChatAnswerProvider.cs` : en-têtes supplémentaires, option « sans outils », lecture de `event:`.
- `OpenClicky.Core/Hermes/HermesConnection.cs` (nouveau) : santé, modèles, phrase d'appel.
- `OpenClicky.Core/Configuration/OpenClickyShellSettings.cs` : `hermesUrl`, `hermesProfile`, `hermesAnswersEverything` (noms JSON compatibles, pas de clé en clair).
- `OpenClicky.Core/Platform/ISecretStore.cs` (nouveau) + implémentation DPAPI côté Windows.
- Page de réglages Modèles (fichier issu de la 0.12.7), avec les ressources graphiques `Pley.*`.
- Textes FR dans les fichiers de phrases existants.

### Tests

- **Unitaires (CI Windows x64)**, avec faux serveur SSE : en-têtes envoyés, absence d'outils, `keepalive` ignoré, `hermes.tool.progress` reconnu, 401 / 404 / 429 traduits, phrase d'appel détectée et retirée, URL avec `/p/<profil>`, clé jamais présente dans le journal ni dans `shell.json`.
- **Non-régression** : toute la suite existante, notamment `AnswerProviderHttpTests` et les tests du routeur.
- **Manuels (Pierre, PC Windows)** : connexion, question vocale, question avec pointage, conversation de 3 tours (Hermes se souvient), coupure réseau, mise à niveau depuis 0.12.7 (réglages conservés).

### Critères d'acceptation

- Installateur versionné + SHA-256 dans les artefacts GitHub Actions.
- Toutes les fonctions validées en 0.12.6 / 0.12.7 inchangées.
- Captures avant/après de la page de réglages.
- Aucun secret dans le dépôt, les journaux ou les artefacts.

### Hors périmètre de H1

Tâches longues (`/v1/runs`, H2), Hermes qui pilote le curseur (niveau 3), installation ou configuration du serveur Hermes lui-même.

## 8. Décisions de Pierre (30/11/2026)

- **API** : Hermes est opérationnel sur son serveur personnel. L'activation de l'API et sa version restent à vérifier (`API_SERVER_ENABLED`, `hermes --version`).
- **Réseau** : Tailscale privilégié, sous réserve de compatibilité avec ses équipements. L'API Hermes n'est jamais exposée publiquement.
- **Profil** : un profil dédié `pleycompanion`, aux permissions limitées.
- **Clé** : jamais stockée en clair (DPAPI côté Windows).
- **Captures d'écran** : envoi facultatif, désactivé par défaut, soumis à son autorisation.
- **Invocation** : par la voix et par le launcher.
- **Rôles** : Claude reste l'assistant rapide, Hermes l'orchestrateur des missions complexes.
- **Modèles multimodaux** : vérifier que le modèle du profil voit les images avant d'activer l'envoi d'écran et le pointage via Hermes.

## Questions posées à Pierre (historique)

1. **L'API de Hermes est-elle activée** sur le nouveau serveur (`API_SERVER_ENABLED=true`) ? Quelle version tourne (`hermes --version`) ?
2. **Comment veux-tu relier ton PC au serveur** : Tailscale (recommandé, gratuit), tunnel SSH, ou adresse HTTPS publique ?
3. **Quel profil** doit répondre à PleyCompanion : un nouveau profil `pleycompanion` (recommandé) ou ton profil principal ?
4. Es-tu d'accord pour que les **captures d'écran** partent vers Hermes pour les questions ? Et pour les tâches longues ?
5. Quel **modèle** utilise ce profil, et voit-il les images ? (Sinon le pointage ne marchera pas via Hermes.)
6. Préfères-tu appeler Hermes par la **voix** (« Hermes, … »), par le **launcher**, ou les deux ?

## 9. Risques

| Risque | Effet | Parade |
|---|---|---|
| Hermes plus lent qu'un appel direct à Claude | Conversation vocale moins fluide | Claude reste la voix rapide ; Hermes sur demande. |
| Exposition de l'API | Accès terminal au serveur | Réseau privé, profil restreint, clé chiffrée. |
| Hermes ignore le prompt système de PleyCompanion | Réponses longues, pas de `[POINT]` | Test niveau 0 ; consigne dans le SOUL du profil `pleycompanion`. |
| Historique envoyé deux fois (PleyCompanion + session Hermes) | Réponses confuses, coût en jetons | Test niveau 0 ; si confirmé, n'envoyer que la dernière question quand une session Hermes est active. |
| Changements d'API entre versions de Hermes | Panne après mise à jour du serveur | `GET /v1/capabilities` au test de connexion, message clair. |
| Conflit avec la 0.12.7 | Fusion difficile | H1 démarre après la fusion de la 0.12.7. |
