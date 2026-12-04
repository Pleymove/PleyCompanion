# Cohérence selon les capacités et suggestions de configuration

Mission G du 4 décembre 2026 (demande de Pierre, point 7 « Suggestions de configuration intelligentes » et point 9 « Cohérence générale de l’application »). Branche `claude/project-thread-39qomg`, PR vers `integration/0.14`.

## Les quatre capacités facultatives

PleyCompanion marche sans rien configurer. Quatre capacités s’ajoutent si la personne le veut. Elles sont lues sur le PC, sans aucune requête réseau (`Core/Setup/SetupCapabilities.cs`, branchées dans `Windows/Setup/SetupComposition.cs`) :

| Capacité | Considérée comme présente quand | Où la configurer |
|---|---|---|
| Fournisseur IA | une source répond maintenant (`RouteOnboardingProviders.Answering`, la même règle que l’accueil) | Paramètres › Fournisseurs IA |
| Reconnaissance vocale | un modèle de reconnaissance téléchargé est installé (modèles du code et modèles installés depuis le catalogue) | Paramètres › Reconnaissance vocale |
| Obsidian | un coffre Pley Memory est relié (`memory.obsidian.vault`) ou la base Pley Tasks est connectée | assistant Obsidian (`PleyMemoryModule.ShowObsidianSetup`) |
| Pley Sync | `SyncEngine.IsConfigured` | fenêtre Pley Sync |

Une lecture qui échoue compte comme « pas configuré » : une suggestion de trop vaut mieux qu’un plantage.

## Personnaliser votre expérience

Des cartes discrètes en tête de **Paramètres › Général**, une par capacité absente : le bénéfice en une phrase, un bouton d’action, une petite croix. Depuis l’**encoche**, une étincelle avec un point violet apparaît dans la bande tant qu’une suggestion attend ; elle ouvre Paramètres › Général. Aucune fenêtre surgissante, aucune configuration obligatoire.

- **Croix** : la carte est masquée durablement (préférence `pley.suggestions`, champ `dismissed`). Elle ne revient pas au démarrage suivant.
- **Réafficher** : un lien sous les cartes (« Réafficher les suggestions (N masquées) ») et une ligne « Suggestions de configuration » dans le groupe des visites de Général.
- **Visite contextuelle** : quand une capacité qui manquait est configurée plus tard, sa carte devient une seule proposition, « Lancer la visite » (ou « Essayer la dictée »). Lancée ou masquée, elle ne revient plus. Seules les capacités vues manquantes **après** l’accueil la proposent : ce qui est configuré pendant l’accueil, ou déjà présent lors d’une mise à jour, ne propose jamais de visite.
- **Pendant l’accueil** (installation neuve dont l’accueil va encore se rouvrir seul) rien n’est noté. Une visite relancée par la personne ne compte pas comme un accueil en cours.

Les visites sont inscrites par les missions qui les possèdent dans `SetupTourRegistry.Shared` (`Register(SetupFeature, Action)`). Tant qu’aucune n’est inscrite, un repli ouvre l’endroit où la fonction se découvre :

| Capacité | Repli actuel | Visite prévue |
|---|---|---|
| Fournisseur IA | Paramètres › Assistant | visite IA de l’accueil (missions C et E, `OnboardingHub.TryReplay(OnboardingTour.Ai)`) |
| Reconnaissance vocale | Vos mots › Essayer ici | essai vocal de l’accueil (mission D) |
| Obsidian | page Mémoire (Espace personnel) | visite Obsidian (missions C et F, via `ShowObsidianSetup`) |
| Pley Sync | fenêtre Pley Sync | aucune autre prévue |

État JSON (noms de champs figés) :

```json
{ "version": 1, "dismissed": ["obsidian"], "seenMissing": ["aiProvider", "obsidian"], "toursDone": ["aiProvider"] }
```

Une valeur inconnue est ignorée, un état illisible repart de zéro sans rien effacer d’autre.

## Audit de cohérence

Table unique des besoins : `Core/Setup/CapabilityRequirements.cs`. La même phrase explique un manque partout.

### Ce qui marche sans aucune configuration

Launcher (Alt + Espace), dictée brute, Pley Notes et notes flottantes (stockage local), liens rapides, extraits, historique du presse-papiers, recherche de fichiers. Vérifié dans la table (`WorkWithoutSetup`) et par les tests `CapabilityRequirementsTests`.

### Écrans vérifiés

| Surface | Sans IA | Sans modèle vocal | Sans Obsidian | Statut |
|---|---|---|---|---|
| Paramètres › Général | cartes « Personnaliser votre expérience » | carte modèle vocal | carte Obsidian | **corrigé dans cette PR** |
| Paramètres › Assistant › Parler | avis « Un fournisseur IA est nécessaire » + bouton, en tête de section | inchangé | inchangé | **corrigé dans cette PR** |
| Paramètres › Assistant › Dessins | même avis, en tête de section | inchangé | inchangé | **corrigé dans cette PR** |
| Question à l’assistant (Ctrl + Win, Double Ctrl, zone marquée, suite d’un guidage) | s’arrête **avant** toute capture d’écran et affiche la phrase « il me faut un fournisseur d’IA » ; auparavant l’écran était capturé puis la question échouait | — | — | **corrigé dans cette PR** (`CapabilityRequirements.AskBlockedSentence`) |
| Encoche, bouton « i » | explique la dictée et le launcher, puis comment ajouter l’IA, au lieu de promettre l’assistant (`CapabilityRequirements.ExplainMessage`) | — | — | **corrigé dans cette PR** |
| Menu de la zone de notification, ligne de raccourcis | « Alt + Espace pour le launcher · … pour dicter » au lieu de « Maintenez Ctrl + Win pour parler » | « Double Ctrl pour écrire à l’assistant » si l’IA répond | — | **corrigé dans cette PR** |
| Menu de la zone de notification, « Réessayer le raccourci du lanceur » | affiché seulement quand Alt + Espace n’a pas pu être enregistré | | | **corrigé dans cette PR** |
| Encoche, bande | étincelle « Personnaliser votre expérience » quand une suggestion attend | | | **ajouté dans cette PR** |
| Encoche, pastille micro | — | pastille orange « ! » et bouton de configuration du moteur (existant) | — | déjà cohérent |
| Dictée intelligente (reformulation) | message « la dictée reçoit seulement une correction locale » (existant) | — | — | déjà cohérent |
| Sélection de zone et OCR | OCR local disponible, actions IA refusées avec « Aucun fournisseur IA n’est configuré » (existant) | — | — | déjà cohérent |
| Encoche et widget Pley Tasks | — | — | « Connecter une base » / « Créer ma base automatiquement » (existant) | déjà cohérent |
| Paramètres › Mémoire, coffre Obsidian | — | — | bouton de configuration du coffre (existant) | déjà cohérent ; page renommée « Espace personnel » par la mission F |
| Pley Notes | — | — | stockage local, aucune mention d’Obsidian obligatoire | déjà cohérent |

### Reporté à d’autres missions

- **Phrase « ou choisissez un modèle local »** de `ProviderRouter.NeedsAnthropicKeySentence` : elle parle aussi d’Ollama et LM Studio, qui restent. Si la mission A retire tout modèle local de cette phrase, la question bloquée la reprend automatiquement.
- **Carte « Pley Local » et groupe « Assistant gratuit sur ce PC »** de la page Fournisseurs IA : retirés par la mission A.
- **Relancer individuellement la présentation générale, la visite IA ou la visite Obsidian** depuis les paramètres : missions C, E et F. Les cartes « Découvrir » de cette PR s’y brancheront par `SetupTourRegistry`.
- **Suggestion « Ranger vos notes dans Obsidian »** (`notes.vault.enabled`, mission F) : possible plus tard comme cinquième carte, une fois la migration accompagnée livrée.

## Vérifications

- Core (xUnit, `tests/OpenClicky.Core.Tests/Setup`) : règles des cartes, persistance, réaffichage, visites, accueil, mise à jour, lectures en échec, table de cohérence, placement des lignes, ligne du menu, question bloquée.
- Windows : sonde `--pley-smoke-suggestions` (job `windows-client`, artefact `windows-x64-suggestions`) : la croix masque une carte au-delà d’un redémarrage, « Réafficher » la ramène, le bouton ouvre la configuration, une fonction configurée après l’accueil ne propose que sa visite, chaque bouton a un nom pour le Narrateur ; captures sombre et clair à 100, 125, 150 et 200 %, avis IA et bouton de l’encoche.
