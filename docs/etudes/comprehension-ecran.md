# Compréhension de l'écran et guidage visuel : étude et spécification

- **Date** : 30 novembre 2026
- **Base étudiée** : `main` au commit `c5aabf4` (0.12.6)
- **Plateforme** : Windows 11 x64 d'abord, macOS ensuite
- **Statut** : étude seulement. Aucun code modifié. Mission planifiée en **0.13.2**, après le curseur Éclat (0.13.0) et l'encoche premium (0.13.1), selon la feuille de route validée par Pierre le 30/11/2026. La spécification détaillée et à jour de la mission est `windows/docs/precise-pointing.md`, ajoutée par la PR de la mission ; la section 6 ci-dessous en donne le résumé d'origine.

## En bref

1. **L'essentiel existe déjà.** PleyCompanion a hérité d'OpenClicky une chaîne complète : capture des écrans, OCR Windows, UI Automation, recalage par Claude, garde-fou sur les invites Windows, curseur qui vole vers la cible, guides pas à pas avec vérification du clic. Il ne faut pas tout refaire : il faut brancher, mesurer et compléter.
2. **Le plus gros manque touche la configuration préférée de Pierre.** La voie « question » (Parakeet, Claude, Pocket TTS) pointe à la coordonnée brute donnée par Claude. Seule la voie vocale temps réel passe par la chaîne de recalage (OCR, UI Automation, grounding). Claude choisit le bon élément mais peut se tromper de 30 à 150 px. C'est la cause probable des pointages « à côté ».
3. **La confidentialité de l'écran n'a pas de réglage dédié.** La dictée a un mode incognito, l'écran n'en a pas : pas de pause, pas de liste d'applications exclues (gestionnaires de mots de passe, banque), pas de masquage des champs mot de passe.
4. **La capture utilise GDI BitBlt**, qui déchire sur les fenêtres DirectComposition (mesuré : 16 captures sur 200 abîmées sur la scène de dessin). Windows.Graphics.Capture est déjà dans le code, mais seulement pour les tests.
5. **Recommandation** : une mission « Guidage précis et écran privé » (0.13.2, après le curseur), sans nouveau service payant, organisée en sept lots, détaillés à la section 6. Un modèle de vision local reste une option pour plus tard, comme fournisseur interchangeable.

---

## 1. Ce qui existe aujourd'hui

### 1.1 Le parcours d'une question avec l'écran

```
Question (voix, texte, zone marquée)
   │
   ▼
Capture ── tous les écrans, celui du curseur d'abord
   │       GDI BitBlt, côté long ≤ 1280 px, JPEG qualité 80
   │       fenêtres Pley exclues (WDA_EXCLUDEFROMCAPTURE)
   │       + gros plan 480 px autour du pointeur, ou de la zone marquée
   ▼
Modèle ── voie « question » : Claude (Sonnet 4.6 par défaut) ou autre source
   │      voie temps réel : OpenAI Realtime / Gemini Live
   │      voie agent : CLI openclicky
   ▼
Réponse ── [POINT:x,y:libellé:screenN] au début de la réponse (voie question)
   │       outils point_at / click (voie temps réel)
   ▼
Localisation ── VOIE TEMPS RÉEL SEULEMENT :
   │   1. boutons de fenêtre (DWM) et onglets du navigateur
   │   2. recalage OCR sur le texte visible
   │   3. UI Automation (rôle + nom de la ligne parente)
   │   4. Claude Haiku sur la même capture, puis recalage OCR
   ▼
Garde-fou ── jamais de pointage ni de clic sur une invite Windows (UAC, identifiants, écran verrouillé)
   ▼
Curseur ── vol vers la cible, bulle avec le libellé
   ▼
Guide pas à pas ── attend le clic, vérifie qu'il tombe sur la cible, demande l'étape suivante
```

### 1.2 Inventaire des composants

| Rôle | Fichier | État |
|---|---|---|
| Capture BitBlt + recadrage + exclusion des fenêtres Pley | [`Platform/ScreenCapture.cs`](../../windows/src/OpenClicky.Windows/Platform/ScreenCapture.cs) | En service |
| Capture Windows.Graphics.Capture | [`Platform/MonitorFrameCapture.cs`](../../windows/src/OpenClicky.Windows/Platform/MonitorFrameCapture.cs) | Tests de la scène de dessin seulement |
| Options de capture (1280 px, JPEG 80) | [`Core/Platform/IScreens.cs`](../../windows/src/OpenClicky.Core/Platform/IScreens.cs) | En service |
| OCR Windows.Media.Ocr (agrandi ×2, boîtes par mot) | [`Platform/ScreenTextRecognizer.cs`](../../windows/src/OpenClicky.Windows/Platform/ScreenTextRecognizer.cs) | En service (voie temps réel) |
| Classement OCR | [`Core/Pointing/ScreenTextLocator.cs`](../../windows/src/OpenClicky.Core/Pointing/ScreenTextLocator.cs) | Testé |
| UI Automation (fenêtre au premier plan, 600 éléments, profondeur 12, fil MTA avec délai) | [`Platform/UiaSupport.cs`](../../windows/src/OpenClicky.Windows/Platform/UiaSupport.cs), [`Platform/FocusedElementReader.cs`](../../windows/src/OpenClicky.Windows/Platform/FocusedElementReader.cs) | En service |
| Classement UI Automation | [`Core/Pointing/AccessibleElementLocator.cs`](../../windows/src/OpenClicky.Core/Pointing/AccessibleElementLocator.cs) | Testé |
| Boutons fermer / réduire / agrandir | [`Core/Pointing/WindowControlLocator.cs`](../../windows/src/OpenClicky.Core/Pointing/WindowControlLocator.cs) | Testé |
| Onglets du navigateur | [`Core/Pointing/BrowserTabLocator.cs`](../../windows/src/OpenClicky.Core/Pointing/BrowserTabLocator.cs) | Testé |
| Recalage par Claude Haiku | [`Core/Pointing/ScreenElementGrounder.cs`](../../windows/src/OpenClicky.Core/Pointing/ScreenElementGrounder.cs) | Testé |
| Chaîne de localisation complète | `RealtimeVoiceClient.LocateElementAsync` dans [`Core/Speech/RealtimeVoiceClient.cs`](../../windows/src/OpenClicky.Core/Speech/RealtimeVoiceClient.cs) | Voie temps réel seulement |
| Lecture de la balise [POINT] | [`Core/Pointing/PointTagParser.cs`](../../windows/src/OpenClicky.Core/Pointing/PointTagParser.cs) | Testé |
| Pointage commun, clic de la voie question | [`Core/Companion/CompanionManager.Pointing.cs`](../../windows/src/OpenClicky.Core/Companion/CompanionManager.Pointing.cs) | En service |
| Garde-fou invites Windows | [`Core/Pointing/SystemPromptGuard.cs`](../../windows/src/OpenClicky.Core/Pointing/SystemPromptGuard.cs) | Testé |
| Clics risqués refusés (envoyer, payer, supprimer…) | [`Core/Actions/ScreenNavigation.cs`](../../windows/src/OpenClicky.Core/Actions/ScreenNavigation.cs) | Testé |
| Pointeur et gros plan dans la question | [`Core/Answers/AskPointerContext.cs`](../../windows/src/OpenClicky.Core/Answers/AskPointerContext.cs) | En service |
| Zone marquée au surligneur (Ctrl+Alt+M) | [`Core/Companion/ScreenMarker.cs`](../../windows/src/OpenClicky.Core/Companion/ScreenMarker.cs) | En service |
| Guides pas à pas | [`Core/Answers/GuidedSteps.cs`](../../windows/src/OpenClicky.Core/Answers/GuidedSteps.cs) | En service |
| Consignes [POINT] données à Claude | [`Core/Answers/AskLanePrompts.cs`](../../windows/src/OpenClicky.Core/Answers/AskLanePrompts.cs) | En service |

Tests existants : `windows/tests/OpenClicky.Core.Tests/Pointing/` (11 fichiers).

---

## 2. Diagnostic : ce qui manque

| # | Écart | Effet pour Pierre | Gravité |
|---|---|---|---|
| E1 | La voie question n'utilise pas la chaîne de localisation. `PointAtAnswerTag` et `ClickForAskLaneAsync` prennent les coordonnées de Claude telles quelles. | Avec Claude (configuration préférée), le curseur tombe souvent à côté d'un petit bouton. Un clic demandé peut toucher le mauvais élément. | Haute |
| E2 | La balise [POINT] de la voie question porte une description (« bouton enregistrer ») et non le texte visible. L'OCR ne peut donc rien recaler. | Même si on branche la chaîne, l'OCR ne trouve pas sa cible. | Haute (bloque E1) |
| E3 | Le curseur ne reçoit qu'un point. Ni la taille de l'élément, ni le niveau de confiance. | Impossible d'entourer l'élément ou de montrer « je cherche » quand c'est incertain. | Moyenne |
| E4 | Aucun réglage de confidentialité pour l'écran (seule la dictée a un mode incognito). | Un gestionnaire de mots de passe ou une banque ouverte part chez le fournisseur IA. | Haute |
| E5 | Capture GDI BitBlt : déchirures sur les fenêtres DirectComposition (WebView2, certaines apps modernes). | Captures parfois fausses, donc réponses fausses. | Moyenne |
| E6 | Libellés de bulle en anglais : la consigne demande « a short 1-3 word description ». | Bulles « save button » dans une interface française. | Basse |
| E7 | Aucune mesure Windows de la précision ni de la latence. Les chiffres du code viennent du Mac. | On ne sait pas prouver qu'une modification améliore les choses. | Moyenne |
| E8 | UI Automation ne lit que la fenêtre au premier plan. | Un élément dans une autre fenêtre visible n'est trouvé que par OCR ou Claude. | Basse |

Points déjà solides, à ne pas casser : exclusion des fenêtres Pley des captures, garde-fou UAC, refus des clics qui engagent (envoyer, payer, supprimer), journaux sans contenu de capture, délais de sécurité UI Automation, vérification du clic dans les guides.

---

## 3. Options techniques étudiées

### 3.1 Capture

| Option | Avantages | Limites | Verdict |
|---|---|---|---|
| **GDI BitBlt** (actuel) | Simple, sans GPU, sans bordure | Déchirures DirectComposition, lent en 4K multi-écrans | Garder en secours |
| **Windows.Graphics.Capture** (WGC) | Image composée par DWM, entière, rapide, curseur désactivable, déjà dans le code | Démarrage de session (≈ 50 à 150 ms, estimation à mesurer), bordure jaune possible sans l'accès « sans bordure » (`GraphicsCaptureAccess.RequestAccessAsync(Borderless)` et `IsBorderRequired = false`, Windows 11) | **Moteur par défaut, avec repli BitBlt** |
| DXGI Desktop Duplication | Très rapide en flux continu | Complexe, conçu pour la vidéo, inutile pour une image à la demande | Non |
| PrintWindow par fenêtre | Capture une fenêtre cachée | Lent, résultats inégaux selon les apps | Non |

Pas de capture continue en arrière-plan : une image par question uniquement. C'est plus sobre et plus respectueux de la vie privée.

### 3.2 Trouver les éléments de l'interface

| Source | Précision | Coût | Latence (estimation, à mesurer en L6) | Remarque |
|---|---|---|---|---|
| **UI Automation** (actuel) | Exacte (bornes réelles, rôle, ligne parente) | Gratuit, local | 50 à 400 ms | Excellent sur Win32, WPF, WinUI, Office, Chrome et Edge. Faible sur certains jeux et apps dessinées. |
| **OCR Windows.Media.Ocr** (actuel) | Exacte sur le texte (boîte par mot) | Gratuit, local | 100 à 300 ms à 1280 px ×2 | Pack de langue français requis (présent sur un Windows français). |
| OCR Windows AI APIs (`TextRecognizer`, Windows App SDK) | Meilleure | Gratuit, local | Rapide (NPU) | **PC Copilot+ seulement.** À proposer plus tard en option détectée automatiquement. |
| **Claude Haiku grounding** (actuel) | ≤ 8 px mesurés sur Mac pour des icônes | Payant à l'appel (petit) | 2 à 4 s | Seulement si les sources locales échouent. |
| OmniParser v2 (Microsoft) | Bonne détection d'icônes | Local, GPU conseillé | ≈ 0,5 à 1 s GPU | **Le détecteur d'icônes est sous licence AGPL** : incompatible avec une diffusion MIT simple. À écarter dans l'application. |
| Modèles de grounding locaux (famille UI-TARS, Qwen-VL 7B, modèles de recherche récents) | Bonne à très bonne | Local, GPU 8 à 16 Go | 1 à 3 s | Option future, via un serveur compatible OpenAI (Ollama, LM Studio). Pas de dépendance imposée. |

**Choix recommandé : rester sur la chaîne hybride déterministe** (fenêtre → onglets → OCR → UI Automation → Claude). Elle est gratuite dans la majorité des cas (proportion exacte à mesurer en L6), rapide et déjà testée. Le modèle local deviendra un fournisseur interchangeable de l'étape 4, au même titre que Claude.

### 3.3 Le modèle qui comprend l'écran

La compréhension reste confiée au modèle choisi par Pierre (Claude par défaut). Ce qu'on améliore, c'est ce qu'on lui envoie et ce qu'on fait de sa réponse, pas le modèle :

- garder 1280 px et le gros plan autour du pointeur, qui fonctionnent ;
- lui demander le **texte visible exact** de l'élément, en plus d'un libellé court en français ;
- ne jamais faire confiance à ses pixels pour un clic sans recalage.

### 3.4 Confidentialité

Principes retenus, alignés sur les instructions du projet :

1. **Une image par question, jamais de surveillance continue.** Rien n'est écrit sur disque, sauf si un mode debug explicite est activé.
2. **Applications exclues** : si l'une d'elles est au premier plan, aucune capture n'est faite et Pley le dit. Si elle est visible sans être au premier plan, son rectangle est noirci avant l'envoi.
3. **Champs mot de passe** noircis (UI Automation `IsPassword`), comme la dictée le fait déjà pour ne pas écrire dedans.
4. **Pause écran** en un clic (zone de notification et paramètres) : les questions partent sans capture et le modèle en est informé.
5. Indication visible pendant l'envoi : l'îlot affiche déjà une pause avant l'envoi de l'écran (`AskSendPause`). On la conserve.
6. Les journaux gardent seulement le type d'erreur et les coordonnées, jamais le texte lu à l'écran.

---

## 4. Architecture cible

```
                ┌──────────────────────────────────────────────┐
 Question ───►  │ ScreenPrivacyPolicy  (pause, apps exclues)   │── refus ─► réponse sans écran
                └──────────────────────┬───────────────────────┘
                                       ▼
                ┌──────────────────────────────────────────────┐
                │ ScreenSnapshot  (une par question, partagée) │
                │  • captures (WGC, repli BitBlt)               │
                │  • masques (apps exclues, mots de passe)      │
                │  • OCR lancé tout de suite, en parallèle      │
                │  • UI Automation à la demande                 │
                └──────────────────────┬───────────────────────┘
                                       ▼
          Voie question  ·  Voie temps réel  ·  Guides  ·  Clic
                                       ▼
                ┌──────────────────────────────────────────────┐
                │ ElementLocator  (une seule chaîne, dans Core) │
                │  fenêtre → onglet → OCR → UIA → grounding     │
                │  ► PointingTarget { Point, Bounds?, Confidence,│
                │                     Source, Resolution }      │
                └──────────────────────┬───────────────────────┘
                                       ▼
                SystemPromptGuard ─► Overlay (rendu : étude du curseur animé)
```

**Contrat avec le curseur animé** (mis à jour avec la feuille de route du 30/11/2026) : l'overlay garde `DetectedElementScreenLocation`, `DetectedElementBubbleText` et `PointerStaysOnTarget`. La 0.13.0 (curseur Éclat) **crée** `PointingConfidence`, `TargetBounds` (rectangle facultatif) et `TargetConfidence`, vides par défaut, ainsi que leur rendu. La 0.13.2 (cette étude) **les remplit** grâce à `ElementLocator`, sans les redéfinir. Le rendu et le mouvement relèvent du curseur. La recherche de la cible relève de cette étude.

Niveaux de confiance :

| Niveau | Sources |
|---|---|
| Haute | bouton de fenêtre, onglet navigateur, UI Automation, OCR exact près de l'estimation |
| Moyenne | grounding Claude recalé sur OCR, ou grounding Claude seul |
| Basse | estimation brute du modèle, sans recalage |

Règle de sécurité : **pas de clic automatique en confiance basse**. Pley pointe et demande à Pierre de cliquer.

---

## 5. Pistes écartées pour l'instant

- **Surveillance continue de l'écran** pour des suggestions proactives : coûteuse, intrusive, sans demande de Pierre. À reconsidérer plus tard avec les événements UI Automation, sans captures.
- **Agent qui enchaîne seul plusieurs clics** (type « computer use ») : le projet a déjà un clic unitaire protégé. L'autonomie complète demande une étude de sécurité à part, plus tard.
- **OmniParser intégré** : licence AGPL du détecteur.
- **Modèle de vision local imposé** : contraire au libre choix des modèles. Il viendra en option.

---

## 6. Spécification de la prochaine mission

### Mission « Guidage précis et écran privé » (cible 0.13.2)

**Objectif** : le curseur tombe sur le bon élément avec Claude comme avec la voix temps réel, l'écran ne part jamais quand il ne doit pas partir, et c'est mesuré.

**Préalable** : la 0.12.7 (paramètres), la 0.12.8 (système de mise à jour), la 0.12.9 (stabilisation), la 0.12.10 (canaux Stable et Bêta), la 0.13.0 (curseur Éclat) et la 0.13.1 (encoche) sont fusionnées. La 0.13.0 crée `TargetBounds`, `TargetConfidence` et leur rendu ; cette mission les remplit.

**Branche** : `feature/precise-pointing` · une PR · commits par lot.

#### L1. Chaîne de localisation partagée (refactorisation sans changement visible)

- Extraire `LocateElementAsync` de `RealtimeVoiceClient` vers `Core/Pointing/ElementLocator.cs`, avec les délégués de `RealtimePointingServices`, renommé `PointingServices`.
- Retour : `PointingTarget(ScreenPoint Point, ScreenRect? Bounds, PointingConfidence Confidence, PointingSource Source, string Resolution)`.
- Bornes : boîte OCR de la ligne ou du mot, bornes UI Automation, rectangle du bouton de fenêtre ou de l'onglet. Rien pour Claude seul.
- La voie temps réel appelle `ElementLocator`. Ses journaux restent identiques.
- **Tests** : tous les tests `Pointing/` passent sans modification, plus de nouveaux tests sur les niveaux de confiance et les bornes.

#### L2. La voie question utilise la chaîne

- Format de balise étendu et rétrocompatible : `[POINT:x,y:libellé|texte visible:screenN]`. Le séparateur `|` est autorisé, car le libellé ne peut contenir ni `:` ni `]`. L'ancien format reste valide.
- `PointTagParser` : nouveau champ `ElementText`, plus des tests (avec et sans `|`, texte vide, accents, ancien format).
- `AskLanePrompts` : demander un libellé court **dans la langue de la réponse** et le texte visible exact de l'élément. Mettre à jour les exemples.
- Déroulé : dès la capture, l'OCR démarre en parallèle de l'appel à Claude. À l'arrivée de la balise, le curseur part vers l'estimation, puis se recale dès que la chaîne répond (le recalage en vol existe déjà).
- Budget : OCR et UI Automation ≤ 350 ms au p95. Grounding Claude seulement si rien n'a été trouvé, délai maximal 4 s, sinon confiance basse.
- `ClickForAskLaneAsync` clique sur le point localisé. En confiance basse, il pointe et dit « je préfère que tu cliques toi-même ».
- Les guides pas à pas vérifient le clic par rapport aux bornes quand elles existent, au lieu d'un rayon.

#### L3. Cible enrichie vers l'overlay

- `TargetBounds`, `TargetConfidence` et leur rendu (cadre, anneau « je cherche ») existent déjà, livrés par la 0.13.0 (curseur Éclat). Cette mission ne les redéfinit pas.
- `CompanionManager.PointAt` accepte un `PointingTarget` et remplit ces deux propriétés. Les anciens appels continuent de fonctionner, avec des valeurs vides.

#### L4. Capture Windows.Graphics.Capture

- Nouvelle implémentation `IScreenCapture` en WGC, par écran, curseur exclu, bordure désactivée si Windows l'accepte, et repli automatique sur BitBlt.
- Préférence cachée `capture.engine` = `auto` (par défaut) | `wgc` | `gdi`, pour diagnostiquer chez Pierre.
- Les fenêtres Pley restent exclues (WDA_EXCLUDEFROMCAPTURE fonctionne aussi avec WGC, à vérifier dans un test).
- Mesure : temps de capture par écran (1080p, 1440p, 4K), WGC contre BitBlt, dans le smoke test.

#### L5. Confidentialité de l'écran

- `Core/Configuration/ScreenPrivacySettings.cs` : `ScreenSharingPaused`, `ExcludedApps` (liste par nom d'exécutable), `MaskPasswordFields` (activé par défaut).
- Liste par défaut : `1Password.exe`, `Bitwarden.exe`, `KeePass.exe`, `KeePassXC.exe`, `Dashlane.exe`, `LastPass.exe`, `Proton Pass.exe`. Plus les fenêtres de navigation privée (titre « InPrivate », « Navigation privée », « Incognito »), à confirmer avec Pierre.
- `ScreenPrivacyPolicy` (Core, testable) décide : capturer, capturer avec des masques (liste de rectangles), ou refuser avec une phrase à dire.
- Masquage : rectangles noircis sur l'image **avant** l'encodage JPEG, appliqués aussi au gros plan.
- Interface, avec les composants de la 0.12.7 : section « Écran » dans les Paramètres (pause, apps exclues, mots de passe), et entrée « Ne pas regarder l'écran » dans la zone de notification.
- Quand l'écran est en pause, la question part sans capture et la consigne le dit au modèle (« l'utilisateur n'a pas partagé son écran »).

#### L6. Banc d'essai du pointage

- `windows/tests/fixtures/pointing/` : 30 à 50 captures Windows en français (Explorateur, Paramètres, Edge, Outlook, VS Code, Word), chacune avec un JSON qui donne la question, l'estimation enregistrée du modèle et le rectangle attendu.
- Nouvelle commande smoke `--pointing-bench` : exécute OCR, puis le classement, sur le runner Windows de la CI, **sans appel à un modèle** (estimations rejouées). Elle produit un rapport : taux de réussite (point dans le rectangle) par source, et latence p50 et p95.
- Le grounding Claude n'est mesuré qu'à la main, sur demande, pour éviter toute dépense en CI.

#### L7. Libellés en français

- Couvert par L2 (consigne). Ajouter un test sur la consigne générée en français.

### Fichiers touchés (pour éviter les conflits)

`Core/Pointing/*` (nouveau `ElementLocator.cs`, `PointTagParser.cs`), `Core/Speech/RealtimeVoiceClient.cs` (retrait de la chaîne), `Core/Companion/CompanionManager.{Pointing,AskLane,Realtime}.cs`, `Core/Companion/OverlayModel.cs` (propriétés de la 0.13.0, remplies seulement), `Core/Answers/AskLanePrompts.cs`, `Core/Answers/GuidedSteps.cs`, `Core/Configuration/ScreenPrivacySettings.cs` (nouveau), `Windows/Platform/ScreenCapture.cs` + nouveau `WgcScreenCapture.cs`, une page Paramètres, le menu de la zone de notification, les tests et les fixtures.

Pas de conflit avec le curseur : la 0.13.0 touche `OverlayModel.cs` et elle est fusionnée avant le démarrage de cette mission.

### Critères d'acceptation

| # | Critère | Preuve attendue |
|---|---|---|
| A1 | Tous les tests existants passent | Commande `dotnet test` et résultat réel sur le runner Windows x64 |
| A2 | Banc d'essai : ≥ 90 % de réussite sur les éléments avec texte, en local seulement | Rapport `--pointing-bench` joint à la PR |
| A3 | Recalage local p95 ≤ 350 ms | Même rapport |
| A4 | Voie question : le curseur se recale sur le bon bouton (5 cas manuels ci-dessous) | Captures avant/après |
| A5 | Une app exclue au premier plan n'est jamais capturée ; visible derrière, elle est noircie | Capture du JSON de debug en mode test |
| A6 | Pas de clic en confiance basse | Test unitaire et journal |
| A7 | WGC sans déchirure sur la scène de dessin (200 captures) ; repli BitBlt fonctionnel | Smoke existant |
| A8 | Installateur versionné + SHA-256, mise à niveau depuis 0.13.1 vérifiée, par le système de mise à jour intégré | Lien vers l'artefact GitHub |

### Tests manuels pour Pierre (Windows, configuration Parakeet + Claude + Estelle)

1. Dans l'Explorateur : « Où est le bouton pour créer un nouveau dossier ? » Le curseur doit se poser sur « Nouveau ».
2. Dans Edge : « Clique sur le deuxième onglet. » Le bon onglet doit s'ouvrir.
3. Dans Outlook : « Comment joindre un fichier ? » Le curseur doit se poser sur « Joindre un fichier », avec une bulle en français.
4. Ouvrir Bitwarden (ou KeePass) au premier plan, puis poser une question. Pley doit dire qu'il ne regarde pas cette application.
5. Activer « Ne pas regarder l'écran », puis poser une question. La réponse doit arriver sans capture.

### Hors périmètre

Rendu du cadre et des animations (livré par la 0.13.0, curseur Éclat), modèle de vision local, surveillance continue, agent autonome, macOS.

### Estimation

L1 et L2 : 1 à 1,5 jour. L3 : 0,5 jour. L4 : 1 jour. L5 : 1,5 jour. L6 : 1 jour. Soit environ 5 à 6 jours de travail d'agent, en deux PR possibles si Pierre préfère livrer plus tôt : (L1, L2, L3, L7) puis (L4, L5, L6).

---

## 7. Feuille de route après cette mission

| Étape | Contenu | Condition |
|---|---|---|
| B | Fournisseur de grounding interchangeable : Claude Haiku, modèle local via un serveur compatible OpenAI (Ollama, LM Studio), ou désactivé | Après les mesures de L6 |
| C | OCR Windows AI APIs sur PC Copilot+, détecté automatiquement | Si Pierre a ou vise un tel PC |
| D | UI Automation sur toutes les fenêtres visibles, pas seulement au premier plan | Si le banc d'essai montre des échecs |
| E | Compréhension légère et proactive par événements UI Automation (sans captures) | Après la 0.13.4 |
| F | Portage macOS (la version Swift d'OpenClicky existe déjà) | Après Windows |

## 8. Coûts

- L'étude n'a déclenché aucune dépense.
- La mission ne demande aucun service nouveau. Le seul coût variable est le grounding Claude Haiku, déjà présent, appelé seulement quand les sources locales échouent. Proposition : un compteur d'appels dans le journal pour suivre ce coût.

## Sources

- Code de `Pleymove/PleyCompanion`, commit `c5aabf4`, fichiers cités plus haut.
- Microsoft, [Text Recognition dans le Windows App SDK](https://learn.microsoft.com/windows/ai/apis/text-recognition) et [Windows AI APIs](https://learn.microsoft.com/en-us/windows/ai/apis).
- [OmniParser for Pure Vision Based GUI Agent](https://arxiv.org/pdf/2408.00203).
- [GUI-360° : jeu de données et banc d'essai pour les agents qui utilisent l'ordinateur](https://arxiv.org/pdf/2511.04307).
- [GroundGUI : grounding d'interface](https://arxiv.org/pdf/2610.19100).
- [InnerZoom : grounding d'interface précis et efficace](https://huggingface.co/papers/2606.30084.md).
- [SparkUI-Parser](https://arxiv.org/html/2509.04908v1).
