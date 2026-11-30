# Feuille de route PleyCompanion

Mise à jour : 30 novembre 2026. Plateforme prioritaire : Windows 11 x64, puis macOS.

Ce document dit ce qui est livré, ce qui est en cours et ce qui vient ensuite. Il est mis à jour dans chaque PR qui livre une version ou termine une étude. Les règles de travail sont dans [AGENTS.md](../AGENTS.md).

Légende : ✅ livré et validé par Pierre · 🚧 en cours · 🔎 étude · 📝 spécification rendue · 📋 prévu · 💤 plus tard

## Versions livrées

| Version | Contenu | PR |
|---|---|---|
| ✅ Phase 1 | Chaîne de compilation, tests et installateur Windows x64, identité PleyCompanion distincte d’OpenClicky | [#1](https://github.com/Pleymove/PleyCompanion/pull/1) |
| ✅ 0.12.2 | Voix française et dictée Windows x64 (Parakeet V3 et Ultra, Kokoro, Piper Siwis) | [#2](https://github.com/Pleymove/PleyCompanion/pull/2) |
| ✅ 0.12.3 | Lanceur clavier Alt + Espace : applications, fichiers, calculatrice | [#3](https://github.com/Pleymove/PleyCompanion/pull/3) |
| ✅ 0.12.4 | Gestionnaire de modèles vocaux : télécharger, utiliser, écouter, supprimer | [#4](https://github.com/Pleymove/PleyCompanion/pull/4) |
| ✅ 0.12.5 | Pocket TTS Estelle dans le catalogue et les réponses vocales | [#5](https://github.com/Pleymove/PleyCompanion/pull/5) |
| ✅ 0.12.6 | Launcher premium graphite et violet, ressources WPF `Pley.*` réutilisables | [#6](https://github.com/Pleymove/PleyCompanion/pull/6) |

Le détail de chaque version est dans [windows/README.md](../windows/README.md).

## 🚧 0.12.7 · Paramètres premium et gestionnaire de modèles vocaux

Priorité actuelle. Objectif : une version fonctionnelle, testée et installable.

**But.** Donner aux paramètres et au gestionnaire de modèles vocaux la même qualité que le launcher 0.12.6, en s’inspirant de Handy : navigation claire, réglages lisibles, état des modèles visible d’un coup d’œil.

PR en cours : [#8](https://github.com/Pleymove/PleyCompanion/pull/8) (brouillon). Dossier de validation : [windows/docs/premium-settings.md](../windows/docs/premium-settings.md).

**Périmètre.**

- Fenêtre des paramètres dans la palette Pley graphite et violet : surfaces pleines au lieu de Mica, icônes monochromes, sections groupées façon Handy.
- Titres de pages et chrome de la fenêtre en français. Le contenu des lignes de réglage reste en anglais dans cette version.
- Recherche dans les paramètres insensible aux accents.
- Gestionnaire de modèles vocaux : une carte par modèle avec badges, barres indicatives de précision et de vitesse, progression du téléchargement, aperçu intégré et confirmation avant suppression. Parakeet Ultra et Pocket Estelle sont signalés comme recommandés.

**Hors périmètre.** Nouveaux moteurs vocaux, changement du format de `shell.json`, francisation complète des réglages, curseur animé, compréhension de l’écran, Hermes.

**Critères d’acceptation.**

- Tous les réglages existants restent accessibles et gardent leur effet. Aucune fonction validée en 0.12.6 ne régresse : dictée, assistant vocal, launcher, Pocket Estelle.
- Compilation et suite Core complète au vert sur le runner Windows x64.
- Installateur `PleyCompanion-Setup.exe` 0.12.7 et `SHA256SUMS.txt` dans l’artefact du run.
- Mise à niveau 0.12.6 → 0.12.7 vérifiée dans le workflow : réglages, voix, modèles et identifiants conservés.
- Les ressources `Pley.*` de la 0.12.6 restent inchangées. Les nouvelles clés s’ajoutent.
- Captures avant/après dans l’artefact `windows-x64-settings`.
- Validation manuelle par Pierre sur son PC : ouverture des paramètres, recherche, téléchargement et activation d’un modèle, aperçu vocal, dictée dans le Bloc-notes.

## 🔎 Études préparatoires

Elles avancent en parallèle de la 0.12.7 et ne modifient pas le code. Chaque étude aboutit à une spécification prête à développer : architecture, fichiers touchés, découpage en PR, critères d’acceptation, risques et coût éventuel. Index et format : [docs/etudes/README.md](etudes/README.md).

| Étude | Question principale | Document | État | Suite proposée |
|---|---|---|---|---|
| Curseur animé façon HeyClicky | Quel compagnon animé, avec quel rendu, quelles animations et quel coût CPU/GPU sur Windows ? | [curseur-anime.md](etudes/curseur-anime.md) | 📝 spécification rendue | Missions « Curseur Pley 1 » et « Curseur Pley 2 » |
| Compréhension de l’écran et guidage visuel | Comment voir l’écran, désigner le bon élément et guider pas à pas, en respectant la confidentialité ? | [comprehension-ecran.md](etudes/comprehension-ecran.md) | 📝 spécification rendue | Mission « Guidage précis et écran privé » |
| Intégration de Hermes | Comment PleyCompanion parle à l’orchestrateur personnel de Pierre : protocole, sécurité, place dans les fournisseurs et les outils ? | [hermes.md](etudes/hermes.md) | 📝 spécification rendue | Test sans code, puis missions H1 et H2 |

Ordre validé par Pierre : guidage précis (0.12.8), puis curseur (0.12.9). Hermes avance à part.

## Bases déjà présentes dans le code

Les études partent de ce qui existe déjà, hérité d’OpenClicky et porté sous Windows :

- **Curseur** : overlay transparent par moniteur, vols en arc de Bézier, bulle de texte, styles de pointeur (`Windows/Overlay/OverlayWindow.cs`, `Core/Pointing/CursorFlightPlanner.cs`, `Core/Pointing/PointerLook.cs`).
- **Écran** : capture GDI par moniteur avec exclusion des fenêtres du compagnon, OCR `Windows.Media.Ocr`, UI Automation, onglets de navigateur, balises `[POINT:x,y:label:screenN]` et ancrage par modèle de vision (`Windows/Platform/ScreenCapture.cs`, `Core/Pointing/*`, `Core/Answers/ScreenElementGrounding.cs`).
- **Fournisseurs** : Claude, OpenAI, OpenRouter, Gemini, Groq, Mistral, xAI, Ollama, LM Studio, serveur compatible OpenAI, Claude Code, Codex (`Core/Providers/AnswerSource.cs`). Hermes pourrait s’ajouter ici ou comme agent.

## 📋 Ensuite (après la 0.12.7)

Ces missions démarrent après la fusion de la 0.12.7, car elles touchent les paramètres refondus.

**Hermes · décisions de Pierre (30 novembre 2026).** Claude reste l’assistant rapide, Hermes devient l’orchestrateur des missions complexes. Hermes s’appelle par la voix et par le launcher. Un profil Hermes dédié, aux permissions limitées, lui répond. L’API Hermes n’est jamais exposée publiquement : Tailscale est privilégié, sous réserve de compatibilité. La clé n’est jamais stockée en clair. L’envoi des captures d’écran est facultatif, désactivé par défaut et soumis à son autorisation. La compatibilité du modèle avec les images est à vérifier. Détails dans l’[étude Hermes](etudes/hermes.md) (section 2).

**Hermes · niveau 0, vérification (à faire par Pierre).** Vérifier l’activation et la version de l’API Hermes, installer Tailscale sur le serveur et le PC, lancer le gateway du profil dédié. Un test rapide avec le réglage « serveur compatible OpenAI » reste possible, mais il enregistre la clé en clair et envoie les captures : à réserver à un essai court, puis effacer la clé.

**📋 0.12.8 · Guidage précis et écran privé** ([spécification](etudes/comprehension-ecran.md#6-spécification-de-la-prochaine-mission)).

- La voie « question » (Parakeet, Claude, Estelle) utilise enfin la chaîne de recalage (OCR, UI Automation, recalage par Claude) au lieu de la coordonnée brute.
- La cible transmise au curseur porte un rectangle et un niveau de confiance. Pas de clic automatique en confiance basse.
- Capture Windows.Graphics.Capture, avec repli sur GDI.
- Confidentialité de l’écran : pause, applications exclues, champs mot de passe masqués.
- Banc d’essai du pointage en CI, sans appel payant.
- Environ 5 à 6 jours d’agent, en une ou deux PR.

**📋 Hermes H1 · Connexion et appel de Hermes** ([spécification](etudes/hermes.md), section 7). Environ 2 jours.

- **H1a, possible pendant la validation de la 0.12.7** : uniquement des fichiers nouveaux dans `Core/Hermes/`, le stockage chiffré de la clé (DPAPI) et leurs tests, sans toucher aux fichiers existants.
- **H1b, après la validation de la 0.12.7** : bloc Hermes dans la page Modèles, appel par « Hermes, … » et par le launcher, carte de consentement pour les captures, avancement dans l’îlot.
- Test de connexion qui vérifie aussi que le modèle du profil lit les images. Sans cela, aucune capture n’est envoyée.
- Les captures passent par la même règle de confidentialité que la 0.12.8, désactivées par défaut pour Hermes.

**📋 Hermes H2 · Missions Hermes.** Tâches longues via `/v1/runs`, suivi dans l’îlot et dans le panneau Agents, validations et questions lues par Estelle, arrêt à la voix, carte de résultat. La voie Codex héritée reste disponible. Environ 3 jours, après H1.

**📋 0.12.9 · Curseur Pley 1** ([spécification](etudes/curseur-anime.md)).

- Nouvelle apparence originale « l’Éclat » : flèche violet Pley, étincelle, un rendu propre à chaque état (écoute, réflexion, parole, vol, pointage, recherche, introuvable).
- Éclat par défaut pour les nouveaux profils et textes du curseur en français (validés par Pierre). Les apparences existantes restent disponibles et une préférence déjà choisie est conservée.
- Respect de « Réduire les animations », du contraste élevé et de Narrateur.
- Boucle d’animation arrêtée au repos, avec une sonde CPU et des captures avant/après dans la CI.
- Cadre autour de la cible et anneau de recherche, à partir du rectangle et de la confiance livrés par la mission précédente.

**💤 Curseur Pley 2.** Prototype de rendu GPU (Windows.UI.Composition), adopté seulement si les mesures montrent un gain net.

**Pourquoi cet ordre.** Le guidage précis corrige d’abord un défaut réel de la configuration préférée (Claude pointe parfois à côté) et produit le rectangle et la confiance que le nouveau curseur affiche. Les deux missions touchent `Core/Companion/OverlayModel.cs` : elles ne doivent pas tourner en même temps. Pierre a validé cet ordre le 30 novembre 2026.

**Autres sujets prévus**

- **Application entièrement en français** (objectif validé par Pierre) : traduire progressivement toute l’interface, en commençant par le contenu des lignes de réglage que la 0.12.7 laisse en anglais. Chaque version qui touche une interface la livre en français.
- **Profil vocal préféré en un geste** : Parakeet Ultra, Claude et Pocket Estelle sélectionnés ensemble, avec vérification des prérequis (AVX2, clé Claude).
- **Pocket TTS plus rapide** : moteur gardé en mémoire et lecture au fil de l’eau, pour supprimer le délai entre les morceaux ([étude](../windows/docs/natural-voice-investigation.md)).

## 💤 Plus tard

- Signature de l’installateur, publication de releases et mises à jour automatiques par Velopack (canal `pleycompanion-win-x64`, aujourd’hui désactivé). Demande une phase de validation distincte.
- Version macOS de PleyCompanion à partir du code macOS hérité.
- Remplacement complet de Raycast : extensions, presse-papiers, extraits de texte, gestion des fenêtres.

## Comment cette feuille de route évolue

- Une version passe à ✅ quand Pierre l’a validée sur son PC et que la PR est fusionnée avec son accord.
- Une étude passe de 🔎 à 📋 quand sa spécification est rendue et que Pierre a validé l’ordre des versions.
- Toute nouvelle demande de Pierre est ajoutée ici avant d’être développée.
