# Feuille de route PleyCompanion

Mise à jour : 30 novembre 2026 (recentrage décidé par Pierre, puis mises à jour intégrées en 0.12.8). Plateforme prioritaire : Windows 11 x64, puis macOS.

## Cap

PleyCompanion doit devenir un vrai concurrent de HeyClicky, Handy et Raycast, autonome et semi-local :

- **Parakeet Ultra en local** pour la reconnaissance vocale.
- **Pocket TTS Estelle en local** pour la synthèse vocale.
- **API Claude** pour l’intelligence et la vision.
- **Compréhension de l’écran et guidage visuel.**
- **Curseur IA animé.**
- **Launcher et outils locaux.**

Tous les composants partagent une identité visuelle commune, construite sur les ressources `Pley.*` : launcher, paramètres, curseur, encoche, menus, bulles et notifications. Chaque version préserve les acquis et ne doit introduire aucune régression.

Hermes devient une extension facultative à long terme. Son intégration est reportée jusqu’à ce que le produit principal soit mature.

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

Priorité actuelle : terminer la validation. Objectif : une version fonctionnelle, testée et installable.

**But.** Donner aux paramètres et au gestionnaire de modèles vocaux la même qualité que le launcher 0.12.6, en s’inspirant de Handy : navigation claire, réglages lisibles, état des modèles visible d’un coup d’œil.

PR en cours : [#8](https://github.com/Pleymove/PleyCompanion/pull/8) (brouillon). Dossier de validation : [windows/docs/premium-settings.md](../windows/docs/premium-settings.md).

**Périmètre.**

- Fenêtre des paramètres dans la palette Pley graphite et violet : surfaces pleines au lieu de Mica, icônes monochromes, sections groupées façon Handy.
- Titres de pages et chrome de la fenêtre en français. Le contenu des lignes de réglage reste en anglais dans cette version.
- Recherche dans les paramètres insensible aux accents.
- Gestionnaire de modèles vocaux : une carte par modèle avec badges, barres indicatives de précision et de vitesse, progression du téléchargement, aperçu intégré et confirmation avant suppression. Parakeet Ultra et Pocket Estelle sont signalés comme recommandés.

**Hors périmètre.** Nouveaux moteurs vocaux, changement du format de `shell.json`, francisation complète des réglages (0.13.2), mises à jour intégrées (0.12.8), curseur animé (0.12.9), compréhension de l’écran (0.13.0).

**Critères d’acceptation.**

- Tous les réglages existants restent accessibles et gardent leur effet. Aucune fonction validée en 0.12.6 ne régresse : dictée, assistant vocal, launcher, Pocket Estelle.
- Compilation et suite Core complète au vert sur le runner Windows x64.
- Installateur `PleyCompanion-Setup.exe` 0.12.7 et `SHA256SUMS.txt` dans l’artefact du run.
- Mise à niveau 0.12.6 → 0.12.7 vérifiée dans le workflow : réglages, voix, modèles et identifiants conservés.
- Les ressources `Pley.*` de la 0.12.6 restent inchangées. Les nouvelles clés s’ajoutent.
- Captures avant/après dans l’artefact `windows-x64-settings`.
- Validation manuelle par Pierre sur son PC : ouverture des paramètres, recherche, téléchargement et activation d’un modèle, aperçu vocal, dictée dans le Bloc-notes.

## 📋 Versions suivantes

| Version | Objectif | Base |
|---|---|---|
| 🚧 0.12.7 | Terminer la validation des paramètres premium | [PR #8](https://github.com/Pleymove/PleyCompanion/pull/8) |
| 🚧 0.12.8 | Système de mise à jour intégré (Velopack et GitHub Releases) | [PR #10](https://github.com/Pleymove/PleyCompanion/pull/10) |
| 📋 0.12.9 | Curseur animé Éclat : identité visuelle et animations | [étude curseur](etudes/curseur-anime.md) |
| 📋 0.13.0 | Compréhension de l’écran, précision du pointage et guidage visuel | [étude écran](etudes/comprehension-ecran.md) |
| 📋 0.13.1 | Refonte complète de l’encoche (Island) avec l’identité premium PleyCompanion | à étudier |
| 📋 0.13.2 | Nettoyage des menus, traduction française complète, cohérence graphique | à étudier |
| 📋 0.13.3 | Optimisation : stabilité, latence, consommation, qualité des interactions vocales | à étudier |
| 💤 Ensuite | Fonctions avancées de productivité façon Raycast | à étudier |
| 💤 Reporté | Intégration de Hermes | [étude Hermes](etudes/hermes.md), conservée |

Chaque mission démarre après la fusion de la précédente, car elles partagent des fichiers (paramètres, overlay, workflow Windows).

### 🚧 0.12.8 · Mises à jour intégrées

But : ne plus télécharger les ZIP GitHub Actions ni réinstaller PleyCompanion à chaque version. PR en cours : [#10](https://github.com/Pleymove/PleyCompanion/pull/10), construite sur la PR #8 de la 0.12.7 et fusionnable seulement après elle. Publication manuelle depuis `main` par le workflow `windows-publish.yml`. Guide : `windows/docs/updates.md` (ajouté par la PR #10).

**Dans l’application** (interface en français, identité graphite et violet) :

- Vérification manuelle depuis les paramètres et le menu de la zone de notification.
- Vérification automatique réglable, qui ne bloque jamais le démarrage.
- Notification discrète quand une nouvelle version est disponible.
- Version installée, version disponible et nouveautés affichées.
- Téléchargement avec progression, puis bouton « Installer et redémarrer ».
- Erreurs réseau expliquées, avec possibilité de réessayer.
- Mises à jour différentielles quand elles existent, sinon package complet.
- Paramètres, clés API, modèles vocaux et raccourcis intégralement conservés.

**Publication par GitHub Releases** :

- Réutiliser Velopack et le canal `pleycompanion-win-x64` existants, uniquement sur le dépôt Pleymove/PleyCompanion, jamais celui d’OpenClicky.
- Nouveau workflow de publication : packages Velopack, métadonnées du canal, installateur EXE et SHA-256.
- Publication uniquement depuis `main`, après validation et autorisation explicite de Pierre. Une version existante n’est jamais republiée ni écrasée.
- Aucun jeton GitHub dans l’application. Intégrité des packages vérifiée.
- Limites de l’absence de signature numérique documentées (SmartScreen). Aucun service payant.

**Validation** : pas seulement l’installateur classique. Une vraie mise à jour déclenchée depuis l’application, entre deux versions successives, sur un flux Velopack de test : téléchargement, application, redémarrage et vérification de la nouvelle version. Conservation des données, erreurs réseau, téléchargement interrompu et package invalide testés. Livrables : PR dédiée, résultats Windows x64, installateur 0.12.8 et procédure de première publication GitHub Releases.

**Demandes de Pierre avant la validation finale (30 novembre 2026)** :

- Vérifier aussi la mise à niveau directe depuis la 0.12.7, en plus de la 0.12.6.
- Isoler `PLEY_UPDATE_FEED` dans des versions de test compilées exprès pour la CI : une version publique ne peut pas être redirigée vers un autre flux.
- Ne pas promettre la disparition des avertissements SmartScreen sans signature numérique.
- Après la première publication, vérifier le vrai flux GitHub Releases, pas seulement le serveur local de test.
- Préparer un brouillon de GitHub Release pour chaque version validée, publié seulement avec son autorisation.

### 📋 0.12.9 · Curseur animé Éclat

Mission « Curseur Pley 1 » de l’[étude curseur](etudes/curseur-anime.md). Démarrage après la fusion de la 0.12.8.

- Nouvelle apparence originale « l’Éclat » : flèche violet Pley, étincelle, un rendu propre à chaque état (suivi, veille, écoute, réflexion, parole, vol, pointage, clic, rangement).
- Éclat par défaut pour les nouveaux profils seulement. Les profils existants gardent leur apparence, et les autres formes et couleurs restent disponibles.
- Textes du curseur en français, regroupés dans Core pour la traduction complète.
- Bulles graphite aux couleurs Pley, communes avec les futurs menus et notifications.
- Respect de « Réduire les animations », du contraste élevé et de Narrateur.
- Boucle d’animation arrêtée au repos, sonde CPU et captures avant/après dans la CI.

**Dépendances.** Le curseur passe avant la compréhension de l’écran. Il réutilise le système de pointage actuel (balise `[POINT]`, `OverlayModel.PointAt`, vols existants) sans le modifier. Pour préparer la 0.13.0, il ajoute lui-même à `OverlayModel` deux entrées facultatives, `TargetBounds` (rectangle) et `TargetConfidence` (niveau de confiance), vides par défaut. Tant qu’elles sont vides, le curseur pointe comme aujourd’hui avec l’onde d’arrivée. Le cadre autour de la cible et l’anneau « je pense que c’est ici » sont dessinés et testés avec des valeurs de démonstration, puis alimentés pour de vrai par la 0.13.0.

### 📋 0.13.0 · Compréhension de l’écran et guidage visuel

Mission « Guidage précis et écran privé » de l’[étude écran](etudes/comprehension-ecran.md).

- La voie « question » (Parakeet, Claude, Estelle) utilise la chaîne de recalage (OCR, UI Automation, recalage par Claude) au lieu de la coordonnée brute.
- La chaîne remplit `TargetBounds` et `TargetConfidence` créés par la 0.12.9. Pas de clic automatique en confiance basse.
- Capture Windows.Graphics.Capture, avec repli sur GDI.
- Confidentialité de l’écran : pause, applications exclues, champs mot de passe masqués.
- Banc d’essai du pointage en CI, sans appel payant.

### 📋 0.13.1 à 0.13.3

- **0.13.1 · Encoche (Island).** Refonte complète de l’îlot en haut de l’écran avec l’identité premium : états, cartes, réponses et consentements cohérents avec le curseur et les paramètres.
- **0.13.2 · Menus, français et cohérence.** Nettoyage du menu de la zone de notification et des menus contextuels, traduction française complète de l’application, revue graphique de tous les composants.
- **0.13.3 · Optimisation.** Stabilité, latence de bout en bout (voix → réponse → voix), consommation au repos et en conversation, qualité des interactions vocales. Pistes déjà connues : moteur Pocket TTS gardé en mémoire et lecture au fil de l’eau ([étude](../windows/docs/natural-voice-investigation.md)), profil vocal préféré en un geste.

Une étude courte sera rédigée avant chacune de ces versions, comme pour le curseur et l’écran.

### 💤 Ensuite

- Fonctions avancées de productivité façon Raycast : presse-papiers, extraits de texte, gestion des fenêtres, extensions.
- **Curseur Pley 2** : prototype de rendu GPU (Windows.UI.Composition), adopté seulement si les mesures montrent un gain net.
- Signature numérique de l’installateur et des packages, sans service payant si possible.
- Version macOS de PleyCompanion à partir du code macOS hérité.

### 💤 Hermes, reporté

Décision de Pierre du 30 novembre 2026 : Hermes est une extension facultative, à intégrer quand le produit principal sera mature. Les missions H1 et H2 sont suspendues. Aucun développement et aucune configuration de serveur ne sont demandés pour le moment. L’[étude Hermes](etudes/hermes.md) est conservée avec les décisions déjà prises (Claude assistant rapide, Hermes orchestrateur, réseau privé, profil dédié limité, clé chiffrée, captures désactivées par défaut, appel par la voix et le launcher).

## Bases déjà présentes dans le code

- **Curseur** : overlay transparent par moniteur, vols en arc de Bézier, bulle de texte, styles de pointeur (`Windows/Overlay/OverlayWindow.cs`, `Core/Pointing/CursorFlightPlanner.cs`, `Core/Pointing/PointerLook.cs`).
- **Écran** : capture GDI par moniteur avec exclusion des fenêtres du compagnon, OCR `Windows.Media.Ocr`, UI Automation, onglets de navigateur, balises `[POINT:x,y:label:screenN]` et ancrage par modèle de vision (`Windows/Platform/ScreenCapture.cs`, `Core/Pointing/*`, `Core/Answers/ScreenElementGrounding.cs`).
- **Encoche** : îlot en haut de chaque écran, hérité d’OpenClicky (`Windows/Island/`).
- **Fournisseurs** : Claude, OpenAI, OpenRouter, Gemini, Groq, Mistral, xAI, Ollama, LM Studio, serveur compatible OpenAI, Claude Code, Codex (`Core/Providers/AnswerSource.cs`).

## Comment cette feuille de route évolue

- Une version passe à ✅ quand Pierre l’a validée sur son PC et que la PR est fusionnée avec son accord.
- Une version passe de 📋 à 🚧 quand sa mission démarre, après la fusion de la précédente.
- Toute nouvelle demande de Pierre est ajoutée ici avant d’être développée.
