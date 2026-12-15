# PleyCompanion · instructions pour les agents

Ce fichier est la référence commune de tous les agents de développement (Claude, Codex et autres). [CLAUDE.md](CLAUDE.md) l’importe et n’ajoute que des consignes propres à Claude. Les deux fichiers, la [feuille de route](docs/ROADMAP.md) et le [guide Windows](windows/README.md) sont tenus à jour dans chaque PR qui change leur contenu.

PleyCompanion est un fork sous licence MIT d’[OpenClicky](https://github.com/prasanthsasikumar/openclicky). Le dépôt est https://github.com/Pleymove/PleyCompanion. La plateforme prioritaire est Windows 11 x64. macOS viendra ensuite.

## Vision

Un assistant desktop autonome et semi-local qui remplace progressivement Raycast, Handy et HeyClicky, sans abonnement supplémentaire obligatoire.

- Launcher et outils de productivité (Alt + Espace).
- Dictée vocale universelle.
- Assistant vocal naturel en français.
- Curseur IA animé.
- Compréhension de l’écran et guidage visuel.
- Plus tard, en extension facultative : intégration de l’orchestrateur personnel Hermes (reportée, voir la [feuille de route](docs/ROADMAP.md)).
- Fournisseurs IA et modèles vocaux interchangeables (STT, TTS, LLM).

Configuration cible (décision de Pierre du 4 décembre 2026) : Voxtral Mini 4B Realtime Q4_K_M en local (STT, environ 2,83 Go, modèle recommandé et proposé par défaut aux nouveaux profils ; Parakeet Ultra et les autres modèles restent au catalogue, et le choix d’un utilisateur existant n’est jamais remplacé), Pocket TTS Estelle en local (TTS), un fournisseur IA au choix pour l’intelligence et la vision (abonnement ChatGPT par Codex App Server ou API comme Claude ; Ollama, LM Studio et serveurs compatibles dans « Fournisseurs avancés »). L’infrastructure LLM locale intégrée (Pley Local, llama.cpp), retirée le 4 décembre, revient le 11 décembre en option **expérimentale** à la demande de Pierre (profil Pro NVIDIA avec Qwen4 35B-A3B, [guide](windows/docs/pley-local.md)) ; elle n’est jamais imposée, et les modèles vocaux locaux restent essentiels.

Objectif de langue : toute l’application en français. Chaque nouvelle interface ou interface modifiée est livrée en français.

## État actuel

- Versions Windows validées par Pierre et fusionnées : **0.12.7** (paramètres et gestionnaire de modèles vocaux premium, PR #8), **0.12.8** (mises à jour intégrées par Velopack et GitHub Releases, PR #10), **0.12.9** (stabilisation et nettoyage, PR #11) et **0.12.10** (canaux de mise à jour Stable et Bêta, PR #14, 7 vérifications sur 7 réussies sur le PC de Pierre). Version dans [windows/Directory.Build.props](windows/Directory.Build.props).
- Publiées sur les GitHub Releases du dépôt le 30 novembre 2026, avec l’autorisation de Pierre : **0.12.8**, **0.12.9** (première vraie mise à jour distribuée depuis l’application) et **0.12.10**.
- En cours : **0.13.0**, livrée en bêtas sur le canal Bêta. `0.13.0-beta.2` (curseur Éclat), `0.13.0-beta.3` (Pley Notes, liens rapides, extraits, dessins explicatifs) `0.13.0-beta.4` (guidage précis, annotations, confidentialité de l’écran, curseur affiné) `0.13.0-beta.5` (encoche premium, menu d’actions Ctrl + K, export vidéo et HTML des dessins) `0.13.0-beta.6` (annotations qui suivent les éléments, réponses écrites en Markdown) et `0.13.0-beta.7` (lanceur complet avec calculatrice, presse-papiers et recherche de fichiers, bibliothèque des dessins, Pley Notes v2, Estelle plus rapide) publiées les 1er et 2 décembre 2026. `0.13.0-beta.8` (correctif des dessins, Parakeet gardé prêt) publiée le 2 décembre ; elle est intégrée dans la branche commune de la PR #21, seule PR de la 0.13.0 vers `main`, non fusionnée. Les bêtas 1 à 3 de la 0.13.0 ont été retirées des Releases (tags conservés) pour respecter la limite de Velopack. Aucune publication stable sans la validation de Pierre.
- En cours aussi : **0.14.0**, missions parallèles intégrées dans la branche `integration/0.14` (PR des missions vers cette branche). `0.14.0-beta.1` publiée le 2 décembre 2026 (dictée intelligente, assistant vocal avancé, sélection de zone et OCR, launcher système, routines et extensions, Mes données, refonte visuelle, import Raycast). `0.14.0-beta.2` (Pley Memory et coffre Obsidian, Pley Sync) `0.14.0-beta.3` (Pley Memory série 2, Sync plus prudent) et `0.14.0-beta.4` (page Mémoire, modèles vocaux, interface en français) publiées le même jour. PR #63 fusionnée dans `main` le 3 décembre avec l’accord de Pierre ; le brouillon de la stable 0.14.0 a été supprimé à sa demande pour finir la 0.14 avant de la partager. `0.14.0-beta.5` (paramètres en français, nouvel accueil, catalogue vocal dynamique, Voxtral en temps réel, Supertonic 3, page Fournisseurs IA, Claude Code masqué) publiée le 3 décembre. `0.14.0-beta.6` (Pley Tasks sur Obsidian Bases, gestionnaire, encoche et widget, launcher, voix et rappels ; Pley Local, assistant gratuit par llama.cpp) publiée le 4 décembre. Le même jour, Pierre a retiré des Releases toutes les bêtas précédentes (tags conservés sauf `v0.14.0-beta.5`). `0.14.0-beta.7` (refonte UX : retrait de Pley Local, Voxtral Realtime recommandé et insertion progressive de la dictée, nouvel accueil interactif en 7 étapes, espace personnel et visite Obsidian, réglages suggérés) publiée le 4 décembre à 15 h 28. Ne pas préparer le brouillon stable X.Y.Z tant que des bêtas X.Y.Z sont encore prévues : Velopack refuse ensuite une bêta plus ancienne que ce brouillon. Pierre autorise la publication des bêtas suivantes de la 0.14 après les contrôles habituels ; aucune stable. Le test de mise à niveau de cette branche part de la dernière bêta publiée.
- Méthode depuis le 1er décembre 2026 : fonctionnalités opérationnelles et itérations rapides en bêta, design amélioré progressivement sans bloquer les livraisons (backlog design dans la [feuille de route](docs/ROADMAP.md)), développements indépendants parallélisés. Aucune mission secondaire ne change un numéro de version ni ne publie de release de sa propre initiative.
- Ensuite : encoche premium (0.13.1, déjà intégrée dans la branche commune), suite de la compréhension de l’écran et du guidage (0.13.2), 0.13.3 simplification complète des paramètres, 0.13.4 optimisation. Hermes reste suspendu. Voir la [feuille de route](docs/ROADMAP.md).
- PleyCompanion est entièrement gratuit, sans compte ni abonnement obligatoire. Les fournisseurs IA externes restent facultatifs. Les crédits d’OpenClicky et la licence MIT restent dans la documentation et dans la fenêtre « À propos ».
- L’installateur est non signé. Chaque version validée est distribuée par les GitHub Releases de ce dépôt (canal `pleycompanion-win-x64`, workflow manuel `windows-publish.yml` depuis `main`), d’abord en brouillon. Aucune release n’est publiée sans l’autorisation explicite de Pierre.

## Organisation de l’équipe

| Rôle | Qui |
|---|---|
| Direction technique, coordination des agents, revue technique | Claude (depuis le 30 novembre 2026, à la suite de Codex) |
| Pilotage produit et revue des livraisons | ChatGPT |
| Tests sur PC Windows 11 x64, décision de fusion | Pierre (propriétaire, `Pleymove`) |

Aucune PR n’est fusionnée sans l’autorisation explicite de Pierre.

## Carte du dépôt

| Chemin | Contenu | Statut |
|---|---|---|
| `windows/` | Client Windows C# / .NET 8 / WPF, tests, installateur Velopack | **Actif, prioritaire** |
| `windows/src/OpenClicky.Core` | Logique testable sans WPF ni Win32 : dictée, voix, fournisseurs, launcher, pointage | Actif |
| `windows/src/OpenClicky.Windows` | Exécutable WPF : interface, overlay, paramètres, adaptateurs Win32 | Actif |
| `windows/tests/OpenClicky.Core.Tests` | Tests xUnit de Core | Actif |
| `windows/installer`, `windows/scripts` | Packaging Velopack, tests de mise à niveau, sondes | Actif |
| `.github/workflows/windows-release.yml` | Build, tests, installateur, mise à niveau, captures et mesures sur `windows-2025` | Actif |
| `.github/workflows/windows-required.yml` | Vérification `windows-required` sur chaque PR, qui reprend le résultat de `windows-release.yml` | Actif |
| `.github/workflows/test.yml`, `.github/workflows/macos.yml` | Contrôles TypeScript et Linux sur chaque PR ; app macOS héritée à la main ou si `macos/` change ([gouvernance GitHub](docs/gouvernance-github.md)) | Actif |
| `docs/ROADMAP.md`, `docs/etudes/` | Feuille de route et études préparatoires | Actif |
| `macos/`, `linux/`, `agent/`, `backend/` | Code hérité d’OpenClicky | Hérité, ne pas modifier sans besoin explicite |
| `skills/`, `app-skills/`, `draw-stage/` | Skills et stage de dessin partagés | Hérité, partagé |
| `docs/` (hors fichiers ci-dessus), `reference/` | Documentation et recherches d’OpenClicky, en anglais | Référence amont |

Documentation technique Windows :

- [windows/README.md](windows/README.md) : compiler, tester, récupérer l’installateur, identité, fonctions livrées par version.
- [windows/PORTING.md](windows/PORTING.md) : architecture Core / Windows et correspondances avec la version macOS.
- [windows/docs/premium-launcher.md](windows/docs/premium-launcher.md) : système visuel `Pley.*` et protocole de validation graphique.
- [windows/docs/natural-voice-investigation.md](windows/docs/natural-voice-investigation.md) : étude Pocket TTS.
- [windows/docs/code-signing.md](windows/docs/code-signing.md) : état de la signature.
- `windows/docs/updates.md` (à partir de la 0.12.8, PR #10) : mises à jour intégrées et procédure de publication GitHub Releases.

## Architecture Windows en bref

- `OpenClicky.Core` ne référence ni WPF, ni WinForms, ni WinRT, ni P/Invoke. Tout appel système passe par une interface de `OpenClicky.Core/Platform`, implémentée dans `OpenClicky.Windows/Platform`.
- `AppComposition.cs` relie Core aux adaptateurs Windows. `Program.cs` gère l’instance unique, les processus auxiliaires Sherpa et les options de test (`--openclicky-*`, `--pley-*`).
- Les modèles vocaux téléchargeables sont décrits dans `Core/Speech/VoiceModelCatalog.cs` et vérifiés par taille et SHA-256 avant usage.
- Les fournisseurs de réponses sont listés dans `Core/Providers/AnswerSource.cs` et choisis par `ProviderRoute`.
- Le pointage passe par les balises `[POINT:x,y:label:screenN]` (`Core/Pointing/PointTagParser.cs`) et l’overlay par moniteur (`Windows/Overlay/OverlayWindow.cs`).
- Le réseau passe par `Core/Network` : proxy choisi (`NetworkRouting`, appliqué à `HttpClient.DefaultProxy`) et passerelle IA facultative (`AiGatewayHandler` dans `HttpClients.Shared`, réécriture des websockets vocaux). Un nouvel appel à un fournisseur d’IA utilise `HttpClients.Shared` ou `ClientSpeechWebSocket`, jamais un `HttpClient` à lui ([guide](windows/docs/reseau-entreprise.md)).
- Les données utilisateur sont dans `%LOCALAPPDATA%\PleyCompanion` (`shell.json`, préférences, modèles, journaux).

## Direction artistique

- Identité premium graphite et violet, **commune à tous les composants** : launcher, paramètres, curseur, encoche, menus, bulles et notifications.
- Références : Raycast pour le launcher, Handy pour les paramètres, HeyClicky pour le compagnon animé.
- Toute nouvelle interface WPF importe `Theme/PleyPremium.xaml` et utilise explicitement les clés `Pley.*`. Ne pas renommer, supprimer ou changer le sens des ressources `Pley.*` introduites en 0.12.6 : ajouter de nouvelles clés plutôt que modifier les existantes.
- Respecter le contraste élevé, la préférence Windows d’animations et le réglage Réduire les animations (`PleyAppearance`).
- Pictogrammes : Segoe Fluent Icons avec repli MDL2. Police : Segoe UI Variable.

## Principes

- Performances, simplicité et qualité avant la quantité de fonctions.
- Solutions locales et sans abonnement supplémentaire en priorité.
- Libre choix des modèles STT, TTS et LLM : aucun fournisseur ne devient obligatoire.
- Ne jamais sacrifier une fonctionnalité validée pour en ajouter une nouvelle.
- Respecter les protections Windows (UAC, champs sécurisés, fenêtres élevées, SmartScreen) et la confidentialité : audio, captures et textes restent sur le PC sauf choix explicite d’un service distant.
- Le dépôt est public : n’y écrire aucun détail de l’infrastructure personnelle de Pierre (serveurs, adresses, profils Hermes, abonnements) ni de données professionnelles.
- Compiler dans le cloud avec GitHub Actions. Aucun service payant ni secret supplémentaire sans accord de Pierre.

## Méthode de développement

1. **Une branche et une PR par mission cohérente.** Commits intermédiaires lisibles. Une PR ne mélange pas code et grande refonte documentaire sans raison.
2. **Pas de modifications concurrentes des mêmes fichiers.** Quand plusieurs missions avancent en parallèle, chaque mission annonce les fichiers qu’elle possède. Les études préparatoires écrivent uniquement dans `docs/etudes/`.
3. **Logique testable dans Core**, tests xUnit à côté (`windows/tests/OpenClicky.Core.Tests/<Dossier>`). Interface et cycle de vie dans `OpenClicky.Windows`. Interface mise à jour sur le dispatcher WPF.
4. **Conventions C#** de [windows/PORTING.md](windows/PORTING.md). Noms de champs JSON compatibles. Pas de nouveau paquet NuGet sans justification dans la PR. SDK .NET et CLI Velopack épinglés, CLI et référence NuGet Velopack mis à jour ensemble. Restauration en mode verrouillé (`packages.lock.json`).
5. **Identité distincte d’OpenClicky** : package `PleyCompanion.Windows`, données `%LOCALAPPDATA%\PleyCompanion`, canal `pleycompanion-win-x64`.
6. **Préserver** la licence MIT, les crédits d’OpenClicky et des contributeurs amont, ainsi que les instructions locales comme [macos/OpenClicky/AGENTS.md](macos/OpenClicky/AGENTS.md).
7. **Revue indépendante par Codex, non bloquante.** Codex relit chaque PR selon la section « Code Review Rules » ci-dessous, sur une seule demande par PR prête à intégrer (règle d’économie dans [CLAUDE.md](CLAUDE.md)). L’agent auteur lit et traite chacune de ses remarques (corrigée, refusée avec une raison, ou reportée) avant de demander la fusion, et le résume dans la PR. Un test n’est jamais désactivé pour satisfaire une remarque. Détails : [docs/gouvernance-github.md](docs/gouvernance-github.md).

## Livrer une version Windows

Chaque version livrée suit cette liste. Une case non vérifiée est signalée comme telle dans la PR.

1. Incrémenter `<Version>` dans `windows/Directory.Build.props`.
2. Mettre à jour la version de référence du test de mise à niveau dans `windows-release.yml` (commit de la version précédente sur `main` et `-ExpectedBaselineVersion`).
3. Compiler et tester sur le runner Windows x64 :
   ```powershell
   Set-Location windows
   dotnet build OpenClicky.Windows.sln -c Release -p:RestoreLockedMode=true
   dotnet test tests/OpenClicky.Core.Tests -c Release --no-build
   ./installer/build-release.ps1
   ```
4. Tests de non-régression : suite Core complète, voix et dictée, launcher, mise à niveau depuis la version précédente avec conservation des préférences, modèles et identifiants. À partir de la 0.12.8, ajouter la vraie mise à jour intégrée vers la nouvelle version (job `windows-update`).
5. Installateur versionné `PleyCompanion-Setup.exe` et `SHA256SUMS.txt` dans l’artefact `PleyCompanion-windows-x64`.
6. Changement graphique : captures avant/après (100, 125, 150 et 200 %) dans un artefact, comme pour le launcher 0.12.6.
7. Dans la PR : liens directs vers le run Actions et vers chaque artefact, commandes lancées et résultat réel, liste des vérifications manuelles restant à faire par Pierre sur son PC.
8. Mettre à jour `windows/README.md` (section de la version) et [docs/ROADMAP.md](docs/ROADMAP.md).
9. Écrire les nouveautés de la version dans `windows/release-notes/X.Y.Z.md` (obligatoire à partir de la 0.12.8) : elles s’affichent dans l’application et sur la GitHub Release.
10. Tenir à jour la page GitHub du dépôt : le [README](README.md) (fonctions, version en cours, feuille de route résumée) et, si besoin, la description « About », le lien et les sujets du dépôt, modifiés seulement avec l’accord de Pierre. La page présente PleyCompanion, jamais OpenClicky, et garde les crédits d’OpenClicky et la licence MIT.

### Publier une version (à partir de la 0.12.8)

Procédure détaillée : `windows/docs/updates.md` (PR #10).

1. Après la fusion sur `main` avec l’accord de Pierre, `windows-publish.yml` prépare le **brouillon** de GitHub Release `vX.Y.Z`. Un brouillon est invisible pour les applications installées. Chaque version validée reçoit ainsi son brouillon, jamais une publication automatique.
2. Pierre relit le brouillon (nouveautés, installateur, paquets, flux du canal, `SHA256SUMS.txt`).
3. Publication **uniquement à la main et avec l’accord explicite de Pierre** : workflow `windows-publish.yml`, action `publier-brouillon`, confirmation `PUBLIER X.Y.Z`. Une version déjà publiée n’est jamais remplacée.
4. Ensuite, `windows-verify-release.yml` vérifie une vraie mise à jour à travers GitHub Releases, pas seulement le serveur local de test. Le résultat réel est rapporté à Pierre.

### Publier une bêta (à partir de la 0.12.10)

Procédure détaillée : `windows/docs/updates.md`, section « Canaux Stable et Bêta » (PR #14, fusionnée). Une bêta permet à Pierre de tester une version depuis l’application avant sa publication stable.

1. Sur la branche de la PR, `windows/Directory.Build.props` porte déjà la version visée `X.Y.Z`. Nouveautés dans `windows/release-notes/X.Y.Z-beta.N.md`, sinon `X.Y.Z.md`.
2. Préparation : workflow `windows-publish.yml` lancé **depuis la branche de la PR**, action `preparer-beta`, version `X.Y.Z-beta.N`. Le workflow refuse une version qui n’est pas plus récente que toutes les publications, bêtas comprises. Il compile, lance les tests Core, vérifie chaque SHA-256, crée le **brouillon de préversion** `vX.Y.Z-beta.N`, puis le retélécharge et le revérifie.
3. Publication **uniquement avec l’accord explicite de Pierre** : même workflow lancé **depuis `main`**, action `publier-beta`, confirmation `PUBLIER BETA X.Y.Z-beta.N`. La bêta est publiée comme préversion GitHub, jamais « Latest ».
4. `windows-verify-release.yml` (canal `beta`) vérifie que le canal Stable ignore la bêta et que le canal Bêta la télécharge, l’installe et redémarre. Le résultat réel est rapporté à Pierre.
5. Une fois la PR validée et fusionnée, la stable `X.Y.Z` suit la procédure habituelle et remplace la bêta chez tout le monde.

Règles des canaux :

- Un seul canal Velopack, `pleycompanion-win-x64`. Le canal Stable, par défaut, ne reçoit jamais de bêta (filtre de Velopack, filtre de l’application, contrôles du workflow). Les actions stables refusent toute version avec suffixe.
- Revenir au canal Stable ne rétrograde rien : la bêta reste installée jusqu’à la stable suivante, et les données de `%LOCALAPPDATA%\PleyCompanion` ne sont jamais touchées.
- Velopack ne lit que les 10 dernières publications : le workflow refuse une 9e bêta après la dernière stable. Supprimer d’anciennes bêtas reste manuel et soumis à l’accord de Pierre.

Règles permanentes :

- `PLEY_UPDATE_FEED` n’existe que dans les versions de test de la CI, compilées avec `build-release.ps1 -UpdateTestFeed`. Ces versions ne sont jamais publiées. Une version publique lit uniquement les GitHub Releases de ce dépôt, sans jeton.
- Sans signature numérique, Windows SmartScreen, Smart App Control ou un antivirus peuvent afficher des avertissements ou bloquer l’exécution. Ne jamais promettre leur disparition ni expliquer comment les contourner.

## Règles de compte rendu

- Communiquer en français, de façon claire et courte.
- Ne jamais présenter un test non réalisé comme réussi. Distinguer ce que la CI a vérifié, ce qui a été vérifié à la main et ce qui reste à vérifier.
- Indiquer pour chaque vérification la plateforme, la commande et le résultat réel.
- Signaler les blocages dès qu’ils apparaissent.
- Ne jamais fusionner une PR sans autorisation explicite de Pierre.
- Ne déclencher aucune dépense supplémentaire (service payant, runner plus grand, secret, abonnement) sans son accord.
- Garder les clés API, jetons, réglages personnels et journaux locaux hors du dépôt et des artefacts.

## Code Review Rules

Règles destinées à Codex (OpenAI Codex Code Review) et à tout relecteur des PR. Codex est un relecteur indépendant et **consultatif** : ses remarques ne bloquent pas la fusion, que seul Pierre décide. Elles complètent la CI sans la remplacer. Les fichiers `AGENTS.md` plus proches du code (par exemple [macos/OpenClicky/AGENTS.md](macos/OpenClicky/AGENTS.md)) s’ajoutent pour leur dossier.

### Portée et format

- Écrire les remarques en français. Pour chacune : fichier et ligne, scénario concret qui casse (entrée, état, résultat faux), correction proposée.
- Relire en priorité `windows/**` et `.github/workflows/**`. Le code hérité (`macos/`, `linux/`, `agent/`, `backend/`) seulement quand la PR le modifie.
- Ne pas signaler le style, la mise en forme ou ce que le lint vérifie déjà.
- Tout manquement aux règles ci-dessous qui peut atteindre un utilisateur, ses données ou une release est au moins P1.

### Régressions

- Une fonction validée (dictée, voix, Alt + Espace, modèles vocaux, paramètres, mises à jour, curseur, encoche) ne disparaît pas et ne change pas de comportement sans que la PR l’annonce.
- Un test supprimé, ignoré (`Skip`, filtre, `continue-on-error`, `|| true`, exclusion de projet) ou affaibli pour rendre la CI verte est un P1.
- Une logique nouvelle dans `OpenClicky.Core` vient avec ses tests xUnit. `OpenClicky.Core` ne référence ni WPF, ni WinForms, ni WinRT, ni P/Invoke.

### Sécurité

- Aucun secret, jeton, clé API, adresse privée ou réglage personnel dans le code, les journaux, les artefacts ou les releases.
- Workflows : permissions minimales ; une valeur venant d’une PR, d’une branche ou d’un champ libre passe par `env:` et n’est jamais interpolée avec `${{ }}` dans un script `run` ; aucun nouveau secret ni service payant.
- Une version publique lit uniquement les GitHub Releases de ce dépôt : `PLEY_UPDATE_FEED` et `-UpdateTestFeed` restent réservés aux versions de test de la CI.
- Commandes, chemins et URL venant d’une IA ou de l’utilisateur : validés, jamais exécutés avec élévation ; UAC, champs sécurisés et fenêtres élevées respectés.
- Pas de nouveau paquet NuGet ou npm sans justification ; `packages.lock.json` cohérent.

### Confidentialité

- Audio, captures d’écran, texte dicté et presse-papiers restent sur le PC, sauf choix explicite d’un service distant par l’utilisateur.
- Aucune transcription, aucun contenu d’écran, aucune clé ni aucun jeton dans les journaux.
- Les champs de mot de passe et les fenêtres protégées ne sont jamais capturés ni envoyés. Pas de télémétrie.

### Fuites de mémoire et ressources

- Chaque abonnement à un événement (surtout statique), minuteur (`DispatcherTimer`, `Timer`), `CancellationTokenSource`, processus auxiliaire Sherpa, hook clavier ou souris, flux audio, handle natif et fenêtre d’overlay a une libération claire (`Dispose`, désabonnement, `Close`).
- Animations et storyboards arrêtés à la fermeture ; caches, historiques et listes bornés.

### Performances

- Rien de long sur le thread d’interface : fichiers, réseau, chargement de modèle, inférence, capture, attente de processus.
- Pas de travail lourd ni d’allocation répétée dans les boucles de rendu (`CompositionTarget.Rendering`, minuteurs rapides).
- Pas de nouveau travail synchrone au démarrage ni à l’ouverture d’Alt + Espace.

### Threading WPF

- Tout accès à un objet WPF se fait sur son dispatcher (`Dispatcher.InvokeAsync`, `CheckAccess`).
- Pas de `.Result`, `.Wait()` ni `GetAwaiter().GetResult()` sur le thread d’interface ; pas d’`async void` hors gestionnaires d’événements ; exceptions des tâches observées.
- Une exception dans un gestionnaire ne laisse pas l’interface dans un état incohérent (cause du gel de menu de la 0.12.8).

### Conservation des données

- `%LOCALAPPDATA%\PleyCompanion` (préférences, `shell.json`, modèles, identifiants, historiques) n’est jamais effacé ni écrasé par une mise à jour, une migration ou un changement de canal.
- Noms de champs JSON compatibles ; une valeur absente ou inconnue garde le comportement précédent ; une préférence existante n’est jamais réinitialisée.
- Identité inchangée : package `PleyCompanion.Windows`, canal `pleycompanion-win-x64`.

### Qualité des mises à jour

- Un changement de `<Version>` dans `windows/Directory.Build.props` s’accompagne de `windows/release-notes/X.Y.Z.md` et de la version de référence du test de mise à niveau dans `windows-release.yml`.
- Le canal Stable ne reçoit jamais de préversion. Aucune action ne publie ni ne remplace une release sans confirmation manuelle. Chaque paquet est vérifié par SHA-256.
- CLI et référence NuGet Velopack mis à jour ensemble ; SDK .NET épinglé.

### Interface

- Textes visibles en français. Ressources `Pley.*` jamais renommées, supprimées ni changées de sens. Contraste élevé et « Réduire les animations » respectés.
