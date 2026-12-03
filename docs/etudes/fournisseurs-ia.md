# Fournisseurs IA : audit, conformité et page unifiée

Mission 4 de la série du 3 décembre 2026. Code livré dans la même PR que cette étude, vers `integration/0.14`.

## 1. Objectif

Chaque personne utilise le modèle de son choix, sans compte PleyCompanion. Une page « Fournisseurs IA » permet de :

- choisir un fournisseur principal et, si on le souhaite, un secours ;
- tester réellement chaque fournisseur ;
- voir qui a vraiment répondu ;
- distinguer un abonnement existant, une API facturée à l’usage et un modèle local.

Aucun fournisseur payant n’est utilisé sans que la personne l’ait choisi.

## 2. Inventaire des fournisseurs

Le tableau décrit ce que l’intégration sait faire. Ce qu’une clé et un modèle donnés font vraiment, seul le bouton « Tester » le dit.

| Fournisseur | Facturation | Connexion | Vision | Streaming | Outils | État |
|---|---|---|---|---|---|---|
| Anthropic (Claude) | API à l’usage | clé API | oui | oui | oui | proposé |
| OpenAI | API à l’usage | clé API | oui | oui | oui | proposé |
| Google Gemini | API à l’usage | clé AI Studio | oui | oui | oui | proposé |
| Mistral | API à l’usage | clé API | selon le modèle | oui | oui | proposé |
| OpenRouter | API à l’usage | clé API | selon le modèle | oui | selon le modèle | proposé |
| Groq | API à l’usage | clé API | selon le modèle | oui | selon le modèle | proposé |
| xAI (Grok) | API à l’usage | clé API | selon le modèle | oui | oui | proposé |
| ChatGPT par Codex | abonnement existant | connexion ChatGPT officielle, par Codex | oui | oui | par actions rapides `[ACTION: …]` | proposé |
| Ollama, LM Studio | modèle local gratuit | aucune | selon le modèle | oui | selon le modèle | proposé |
| Votre serveur compatible OpenAI | votre serveur | adresse, clé facultative | selon le modèle | oui | selon le modèle | proposé |
| Claude par Claude Code | abonnement existant | abonnement Claude | | | | **masqué** (section 4) |
| Crédits OpenClicky | service hérité | compte OpenClicky | | | | désactivé dans PleyCompanion |

Ces descriptions sont dans `Core/Providers/ProviderCatalog.cs`. La page suit l’ordre de `ProviderCatalog.Offered`.

## 3. Abonnement ChatGPT : Codex App Server

### Ce qui existait

`CodexAnswerProvider` lançait `codex exec` pour chaque question, avec une réponse d’un bloc. `PlanCLIs` détectait Codex et sa connexion par `codex login status`.

### Ce qui change

Le fournisseur passe par **Codex App Server** (`codex app-server`). C’est l’interface documentée par OpenAI pour intégrer Codex dans une application : JSON-RPC sur l’entrée et la sortie standard, une ligne JSON par message. `codex exec` reste en repli si la version de Codex est trop ancienne pour l’app-server, et seulement si `codex login status` indique une connexion ChatGPT.

Échanges vérifiés **en direct** le 3 décembre 2026 avec codex-cli 0.173.0, sans compte connecté :

| Besoin | Méthode | Résultat observé |
|---|---|---|
| Démarrer | `initialize` (clientInfo), puis la notification `initialized` | accepté |
| État réel de connexion | `account/read` | `account: null` hors connexion. Les types `chatgpt` (avec `planType`) et `apiKey` sont décrits par le schéma. |
| Connexion officielle | `account/login/start {type:"chatgpt"}` | renvoie `authUrl` sur auth.openai.com et un `loginId`. La fin arrive par la notification `account/login/completed`. |
| Annuler | `account/login/cancel` | accepté |
| Choix du modèle | `model/list` | 11 modèles, avec `inputModalities`, `isDefault` et `hidden` |
| Limites de l’abonnement | `account/rateLimits/read` | erreur -32600 hors connexion. Le schéma connecté décrit `usedPercent` et `resetsAt`. |
| Conversation et streaming | `thread/start`, `turn/start`, notifications `item/agentMessage/delta` puis `turn/completed` | refus propre hors connexion : « Codex n’est pas connecté à ChatGPT » |

Le cas connecté n’a pas été joué en direct : aucun compte n’a été utilisé. Il est couvert par des tests simulés (`CodexAppServerTests`, `ProviderPageTests`) et reste à vérifier sur le PC de Pierre (section 7).

Garde-fous :

- **Connexion.** La page de connexion s’ouvre dans le navigateur, et seulement si elle est en https sur openai.com ou chatgpt.com. Codex garde la connexion. PleyCompanion ne lit, ne copie et ne stocke ni mot de passe, ni cookie, ni jeton.
- **Aucune API privée de ChatGPT.**
- **Une connexion par clé API OpenAI n’est jamais prise pour l’abonnement.** Elle serait facturée à l’usage, donc la question est refusée avec une explication.
- **Codex ne peut rien faire sur le PC.** Fil éphémère, bac à sable en lecture seule, `approvalPolicy: never`, recherche web coupée et fonctions d’action désactivées (`--disable …`). Toute demande d’approbation du serveur reçoit un refus.
- **Erreurs traduites.** `usageLimitExceeded`, `rateLimitExceeded`, `unauthorized` et `modelNotFound` deviennent des phrases claires. Une limite atteinte affiche l’heure à laquelle l’abonnement redevient disponible.

### Capacités

- **Texte et vision :** les captures sont envoyées en `localImage`.
- **Streaming :** réel.
- **Outils :** par les lignes `[ACTION: …]` de `PlanToolProtocol`.

## 4. Abonnement Claude par Claude Code : analyse de conformité

Pierre a demandé de vérifier précisément la section « Can customers offer Claude Code in their products? » de la page juridique de Claude Code. Il a aussi fixé la règle : conserver l’intégration si la conformité est clairement établie, la masquer sinon, et garder le code.

### Ce que disent les conditions (lu le 3 décembre 2026)

- « Can customers offer Claude Code in their products? » : *« Unless we've mutually agreed otherwise, preinstalling or running Claude Code in your products or services (…) requires agreeing to our Commercial Terms of Service and complying with the conditions below »*. Les conditions :
  1. le binaire n’est pas modifié et aucune méthode d’authentification n’est retirée ;
  2. pas de revente ni d’intermédiation : *« Each end user must authenticate with their own Anthropic API key, Claude subscription plan credentials, or 3P inference provider credential »*.
- « Authentication and credential use » : *« Developers building products or services that interact with Claude's capabilities, including those using the Agent SDK, should use API key authentication »*, puis *« Anthropic does not permit third-party developers to offer Claude.ai login into their own applications, or to route requests through Free, Pro, Max, or Ultra plan credentials on behalf of their users »*.

### Notre intégration, point par point

| Condition | PleyCompanion | Verdict |
|---|---|---|
| Binaire non modifié | `claude` lancé tel qu’installé par Anthropic | conforme |
| Authentification individuelle | chaque personne utilise son propre abonnement ; aucun jeton OAuth lu ni stocké | conforme |
| Conditions commerciales | non acceptées, pas d’accord particulier | **non rempli** |
| Usage | les instructions de Claude Code sont remplacées (`--system-prompt`), ses outils retirés (`--tools ""`), et il sert de moteur caché à l’assistant de PleyCompanion | **relève de « route requests through … plan credentials on behalf of their users »** |

L’exception du texte permet à une personne de se connecter avec son abonnement au binaire Claude Code non modifié, y compris quand une plateforme l’héberge. Elle vise Claude Code utilisé comme Claude Code, pas comme moteur d’inférence d’une autre application.

### Décision

La conformité n’est **pas clairement établie**. Conformément à la consigne :

- la source est **masquée dans les versions distribuées** (`ProviderAvailability.Retired`) ;
- `CanAnswer` est toujours faux et le routeur ne la choisit jamais ;
- la fabrique refuse avec l’explication `ProviderCatalog.ClaudeCodeRetiredNote` ;
- il n’y a **pas d’option expérimentale** : un avertissement ne doit pas servir à contourner une interdiction ;
- un ancien `shell.json` avec `useClaudeCodePlan: true` se charge toujours. La page affiche alors l’explication et propose de désactiver l’ancien réglage ;
- **le code est conservé** (`ClaudeCodeAnswerProvider.cs`, `PlanCLIs`), prêt à revenir si Anthropic confirme par écrit que cet usage est permis.

Claude reste disponible par la clé API Anthropic, la voie fiable.

## 5. Principal, secours et « qui a vraiment répondu »

- **Le principal** est `answerSource` dans `shell.json`. « Automatique » prend le premier configuré : clés, puis modèles locaux, puis ChatGPT.
- **Le secours** est le nouveau champ `answerFallbackSource`, facultatif, absent par défaut. Il répond seulement dans deux cas :
  1. le principal choisi n’est pas configuré ;
  2. le principal échoue **avant d’avoir écrit quoi que ce soit**.

  Une réponse à moitié écrite n’est jamais terminée par un autre fournisseur.
- **Aucun repli silencieux.** Sans secours choisi, l’échec est dit tel quel, même si une autre clé existe. La page avertit quand le secours est facturé à l’usage.
- **`ProviderUsage`** retient qui a répondu, à quelle heure, et si c’était le secours, avec la raison. La page l’affiche : « Dernière réponse : Ollama, à 10:42 (secours : Mistral a échoué). »
- Le champ `answerFallbackSource` fait partie des réglages sauvegardés par « Mes données » (`SettingsDataCategory`).

## 6. Tests réels et tests simulés

- **Test réel**, seulement quand la personne appuie sur « Tester ». `ProviderConnectionTest` pose deux questions par le même chemin qu’une vraie question, sans secours :
  1. un carré rouge à décrire, puis « compter jusqu’à douze ». Ce test vérifie le texte, la vision (« rouge ») et le streaming (au moins deux morceaux) ;
  2. le même carré avec un outil `noter_couleur` à appeler.

  Le résultat est daté et rangé dans `%LOCALAPPDATA%\PleyCompanion\provider-checks.json`. Il contient l’empreinte SHA-256 tronquée de la clé ou de l’adresse, jamais la clé elle-même. Une clé changée repasse en « Non testé ».
- **« Connecté » n’est jamais affiché** parce qu’une clé existe ou qu’un exécutable est installé. Avant un test réussi, l’état reste « Non testé ».
- **Tests automatiques, tous simulés** (aucun réseau, aucune clé) : `ProviderCatalogTests`, `ProviderRouteTests`, `ProviderConnectionTestTests`, `ProviderPageTests`, `CodexAppServerTests`.
- **Tests réels**, à faire sur le PC de Pierre (section 7). La sonde en direct de Codex App Server n’a été lancée que dans le conteneur de développement, sans compte. Elle n’est pas dans le dépôt.

## 7. Vérifications manuelles sur Windows 11

1. Ouvrir Paramètres › Fournisseurs IA. La page commence par « Fournisseur principal et secours ». Les modèles locaux sont plus bas et les clés des services vocaux sont repliées en bas.
2. Ajouter une clé (Anthropic, par exemple) avec « Ajouter et tester ». Le fournisseur apparaît dans « Vos fournisseurs ». Il affiche d’abord « Test en cours », puis « Vérifié » avec la ligne Texte · Vision · Streaming · Outils, ou « Échec » avec la raison.
3. Choisir un secours facturé à l’usage. L’avertissement s’affiche.
4. Choisir un principal non configuré sans secours, puis poser une question. L’assistant dit que le fournisseur n’est pas configuré et n’en utilise aucun autre.
5. Si Codex est installé : « Se connecter avec ChatGPT » ouvre la page d’OpenAI. Une fois connecté, la carte affiche le plan, l’utilisation et la liste des modèles. « Tester » puis « Utiliser » permettent ensuite de le choisir comme principal.
6. Poser une question. « Dernière réponse » indique le fournisseur qui a répondu.
7. Avec un ancien réglage Claude Code actif dans `shell.json`, l’avis « Masqué en attendant une confirmation d’Anthropic » apparaît, avec « Désactiver l’ancien réglage ».

## 8. Limites et suites

- Le choix du modèle pour Ollama, LM Studio et votre serveur reste dans « Modèles locaux » (listes existantes).
- La déconnexion de ChatGPT se fait avec Codex lui-même (`codex logout`). PleyCompanion ne la propose pas encore.
- Si Anthropic confirme par écrit que l’usage de Claude Code est permis, il suffit de rendre la source disponible dans `ProviderCatalog` et d’ajouter sa carte.

## 9. Sources

- Anthropic, Claude Code, « Legal and compliance », sections « Can customers offer Claude Code in their products? » et « Authentication and credential use » : https://code.claude.com/docs/en/legal-and-compliance (lu le 3 décembre 2026).
- OpenAI, Codex App Server : https://learn.chatgpt.com/docs/app-server (lu le 3 décembre 2026), et le schéma JSON généré par `codex app-server generate-json-schema` de codex-cli 0.173.0.
