# Étude : curseur animé PleyCompanion (Windows 11)

Statut : **spécification validée par Pierre le 30/11/2026** pour la mission « Curseur Pley 1 », planifiée en **0.13.0** par la feuille de route du 30/11/2026 (après la stabilisation et le nettoyage de la 0.12.9 et les canaux Stable et Bêta de la 0.12.10). Mission lancée officiellement par Pierre le 30/11/2026, après la validation de la 0.12.10 : première préversion `0.13.0-beta.1` sur le canal Bêta, publication stable seulement après ses tests. Aucune modification du code dans cette étude.
Lue sur `main` au commit `c5aabf4` (0.12.6), puis recoupée avec la branche de la 0.12.7 (PR #8) et l'étude [comprehension-ecran.md](comprehension-ecran.md) le 30/11/2026.

## Objectif

Pierre voit un curseur compagnon à l'identité Pley, qui montre clairement ce qu'il fait (écoute, réflexion, parole, pointage, hésitation, échec), qui respecte les préférences Windows et ne consomme presque rien quand il ne bouge pas.

## 1. En bref

- **Le moteur existe déjà.** PleyCompanion hérite d'OpenClicky un curseur compagnon complet : il suit la souris, vole en arc vers un élément, affiche une bulle, écoute (barres), réfléchit (spinner), clique pour montrer, gère plusieurs écrans et se range dans l'îlot. Il ne faut pas le réécrire, il faut lui donner une identité Pley et le rendre plus économe.
- **Ce qui manque :** l'identité (rouge `#F0452B`, textes « Hi, I'm OpenClicky. » et « right here! » en anglais), un vrai caractère visuel par état, le respect de « Réduire les animations » et du contraste élevé, un rendu moins coûteux au repos, et la mise en valeur d'une zone (rectangle) plutôt que d'un simple point.
- **Proposition graphique originale : « l'Éclat ».** Une pointe de flèche arrondie violet Pley, cerclée de graphite, avec une petite étincelle à quatre branches qui scintille. Chaque état a sa signature : halo qui suit la voix, deux points en orbite pour la réflexion, traînée de comète pendant le vol, cadre lumineux autour de la cible.
- **Recommandation technique :** rester en WPF pour la prochaine mission (moteur validé, risque faible), avec une couche de rendu isolée, l'arrêt de la boucle d'animation au repos et une sonde de mesure CPU. Évaluer ensuite Windows.UI.Composition (rendu GPU, déjà accessible avec le framework actuel) dans un prototype séparé, et ne l'adopter que si les mesures le justifient.
- **Ordre validé (30/11/2026, nouvelle feuille de route) :** 0.12.7 (paramètres premium), 0.12.8 (système de mise à jour intégré), 0.12.9 (stabilisation et nettoyage), 0.12.10 (canaux Stable et Bêta), **0.13.0 : Curseur Pley 1**, 0.13.1 (encoche premium), puis 0.13.2 (compréhension de l'écran et précision du pointage). Le curseur réutilise le pointage existant tel quel et prépare l'affichage des futurs rectangles et niveaux de confiance, sans en dépendre. Il touche les paramètres et le workflow Windows : le code démarre **après la fusion de la 0.12.10**.

## 2. Ce qui existe dans le code

| Élément | Fichier | Rôle |
|---|---|---|
| Fenêtre overlay, une par écran | `windows/src/OpenClicky.Windows/Overlay/OverlayWindow.cs`, `OverlayWindowManager.cs` | Fenêtre WPF transparente, au premier plan, traversée par les clics, exclue des captures. Sa fenêtre réelle est une « fenêtre-viewport » de 680 × 320 DIP qui se déplace avec le curseur (le plein écran coûtait la moitié d'un cœur CPU ; le viewport environ un dixième de cela, d'après le commentaire du fichier). |
| Dessins du curseur | `Overlay/BuddyIndicators.cs` | `PointerTriangleView` (triangle 16 px incliné de −35°, lueur), `WaveformView` (5 barres), `SpinnerView` (arc tournant). |
| Mouvement | `Overlay/Motion.cs` | Ressort façon SwiftUI (réponse 0,2 s, amortissement 0,6), interpolations `Tween`, horloge commune. |
| Vols | `OverlayWindow.cs` + `Core/Pointing/CursorFlightPlanner.cs` | Arc de Bézier quadratique, durée 0,6 à 1,4 s, pointe orientée selon la courbe, grossissement ×1,3 au sommet ; vols entre écrans en deux étapes. |
| Apparence choisie | `Core/Pointing/PointerLook.cs` | 10 couleurs (rouge par défaut) et 4 formes : triangle, flèche, point, anneau. Réglages → Clicky → Pointer. |
| Présence | `Core/Pointing/PointerPresence.cs` | Toujours / pendant le mouvement / après une secousse (bascule automatique après 5 usages). |
| Contrat avec l'IA | `Core/Companion/OverlayModel.cs` | `PointAt(point, écran, libellé)`, `DetectedElementBubbleText`, `PointerStaysOnTarget`, `ShowPointerClick`, légendes (`StreamCursorCaption`). |
| Démo et captures | `Overlay/UiDemo.cs` (`--openclicky-ui-demo`) | Parcourt les états et enregistre des PNG (suivi, légende, écoute, réflexion, vol, pointage, clic). Non exécutée par la CI aujourd'hui. |
| Tests | `windows/tests/OpenClicky.Core.Tests/Pointing/` | Planificateur de vol, apparence, présence, localisation des éléments. |

### Points faibles relevés (à confirmer par mesure sur Windows)

1. **Boucle d'animation permanente.** `OverlayWindow` s'abonne à `CompositionTarget.Rendering` dès sa création et ne se désabonne qu'à la fermeture. Tant que l'overlay existe, WPF calcule une image à chaque rafraîchissement de l'écran, même quand rien ne bouge. Coût probable faible mais constant, multiplié par la fréquence d'écran (60 à 165 Hz).
2. **Effets flous en rendu logiciel.** Une fenêtre WPF transparente (`AllowsTransparency`) est une fenêtre « layered » dessinée par le processeur. Les `DropShadowEffect` (lueur du triangle, bulles, barres, spinner) y sont coûteux. Une traînée de comète faite de la même façon multiplierait ce coût.
3. **« Réduire les animations » ignoré par l'overlay.** Le réglage `general.reduceMotion` ne concerne que l'orbe et l'îlot. Le curseur vole, grossit et pulse quand même.
4. **Contraste élevé non géré.** Le curseur garde sa couleur et sa lueur en mode contraste élevé.
5. **Identité OpenClicky.** Couleur rouge, message d'accueil et phrases de pointage en anglais, titre de fenêtre « OpenClicky pointer ».
6. **Un point, pas une zone.** L'IA ne transmet qu'un point. Impossible d'entourer un bouton ou un champ, et impossible de montrer une hésitation quand la localisation est incertaine.
7. **Accessibilité.** Le texte de la bulle n'est pas annoncé aux lecteurs d'écran (Narrateur).

## 3. Direction graphique : « l'Éclat »

Design original Pley. Aucune ressource, forme ou couleur de HeyClicky n'est reprise ; le triangle hérité d'OpenClicky (MIT) reste disponible comme option.

### Forme

- Pointe de flèche à encoche, dans une boîte de 22 × 22 DIP, coins arrondis (rayon 2,5), pointe en haut à gauche comme un curseur Windows, inclinaison au repos 0°.
- Remplissage en dégradé : `#D6C4FF` (pointe, `Pley.Focus`) vers `#8E6BF2` (talon, nouveau jeton `Pley.Cursor.Deep`).
- Contour intérieur 1,5 px `#17161E` (`Pley.Surface`) pour la lisibilité sur fond clair, liseré extérieur 1 px blanc à 35 % pour les fonds sombres.
- Lueur douce `#C5ACFF` (`Pley.Accent`) à 35 %, rayon 6.
- **Signature :** une étincelle à quatre branches (5 px) logée dans l'encoche, qui scintille toutes les 6 à 9 secondes au repos. *Écart retenu en développement (PR #17) : l'étincelle scintille une seule fois à chaque arrêt de la souris, au plus toutes les 7 s, et plus périodiquement au repos, pour tenir le budget de 0,2 % CPU.*

### Jetons à ajouter (sans modifier les jetons `Pley.*` existants)

| Jeton | Valeur | Usage |
|---|---|---|
| `Pley.Cursor.Light` | `#D6C4FF` | Haut du dégradé, étincelle |
| `Pley.Cursor.Deep` | `#8E6BF2` | Bas du dégradé, anneau de cible |
| `Pley.Cursor.Outline` | `#17161E` | Contour |
| `Pley.Cursor.Glow` | `#C5ACFF` | Lueur, halo, traînée |
| `Pley.Cursor.Warn` | `#F2B35B` | Introuvable / erreur |
| `Pley.Bubble.Surface` | `#211F2B` | Fond des bulles (= `Pley.Surface.Raised`) |
| `Pley.Bubble.Border` | `#454050` | Bord des bulles (= `Pley.Border`) |

Bulles : fond graphite, bord 1 px, rayon 9, texte `#F5F2FC` en Segoe UI Variable Text 12, une pastille violette de 6 px à gauche. Plus de bulle rouge pleine.

### États

| État | Déclencheur actuel | Rendu Éclat | Avec « Réduire les animations » |
|---|---|---|---|
| Suivi | souris | Suit à (35, 25) DIP, ressort 0,2 s / 0,6 (inchangé) | Identique |
| Veille | souris immobile > 1,5 s | Respiration 1,00 → 1,04 sur 2,8 s, étincelle qui scintille une fois à l'arrêt de la souris (au plus toutes les 7 s, voir § 3) | Statique |
| Écoute | `VoiceState.Listening` | La flèche reste visible ; un halo circulaire suit le niveau du micro (rayon 12 → 22, opacité 0,25 → 0,6) | Halo fixe, opacité selon le niveau |
| Réflexion | `Processing` | Deux points violets en orbite autour de la flèche (1 tour / 1,1 s), flèche à 80 % | Trois points fixes qui s'allument tour à tour |
| Parole | `Responding` | Lueur qui pulse avec la voix (ou 1,2 Hz si le niveau audio n'est pas disponible), légende en bulle | Lueur fixe |
| Vol | `PointAt` | Arc de Bézier conservé ; traînée de comète (5 échos, 40 ms d'écart, opacité 0,35 → 0,05) ; étirement 1,12 dans le sens du mouvement au lieu du gonflement ×1,3 | Disparition 120 ms puis apparition sur la cible |
| Arrivée / pointage | fin du vol | Petit rebond (1,18 → 1, ressort 0,35 s), cadre lumineux autour de la cible si un rectangle est fourni, sinon onde au point ; bulle qui s'écrit | Cadre fixe, bulle complète |
| Recherche (confiance basse) | nouveau | Anneau en pointillés qui tourne autour du point, bulle « Je pense que c'est ici » | Anneau fixe |
| Clic démonstratif | `ShowPointerClick` | Double onde violette | Une onde sans agrandissement |
| Introuvable | nouveau | Secousse ±5 px (3 allers-retours, 0,3 s), pastille ambre, bulle « Je ne le trouve pas » | Pastille ambre seule |
| Rangement dans l'îlot | vol `ToDock` | Inchangé, avec la traînée | Fondu |

### Textes (français par défaut)

- Accueil : « Bonjour, je suis Pley. » (le nom suit le réglage existant `clicky.assistantName` s'il est renseigné).
- Pointage : « C'est ici », « Juste là », « Celui-ci », « Cliquez ici », « Trouvé ».
- Recherche : « Je pense que c'est ici ».
- Introuvable : « Je ne le trouve pas ».
- Titre de fenêtre : « PleyCompanion pointer ».

Les phrases passent dans `OpenClicky.Core` (testables) au lieu d'être codées dans la fenêtre.

### Contraste élevé

Remplissage `SystemColors.Highlight`, contour `SystemColors.WindowText`, aucune lueur ni traînée, bulles aux couleurs système, comme `PleyAppearance.Apply` le fait pour le launcher.

## 4. Options techniques de rendu

| Option | Principe | Avantages | Limites | Effort |
|---|---|---|---|---|
| **A. WPF amélioré** (recommandé maintenant) | Garder la fenêtre-viewport layered, nouveau dessin Éclat, effets précalculés | Réutilise un moteur validé, aucun nouveau paquet, risque faible | Rendu processeur ; le flou et la traînée doivent rester sobres | Moyen |
| **B. Windows.UI.Composition** (prototype à mesurer) | Visuels composés par DWM sur une fenêtre `WS_EX_NOREDIRECTIONBITMAP` via `ICompositorDesktopInterop` | Rendu GPU, animations exécutées hors du thread UI, ombres et dégradés gratuits, fenêtre plein écran sans copie | Clic traversant, exclusion de capture et multi-DPI à revalider ; code d'interop à écrire | Élevé |
| C. Direct2D / swap chain | Dessin GPU manuel | Contrôle total | Nouvelle dépendance (Vortice ou équivalent), beaucoup de code | Élevé |
| D. WinUI 3 / Lottie | Animations vectorielles de designer | Rendu riche | Ajoute Windows App SDK au runtime, intégration WPF lourde | Très élevé |
| E. WebView2 transparent | Curseur en HTML/CSS | Itération graphique rapide | Plus de 100 Mo de mémoire pour un curseur, latence | Rejeté |

Le framework cible actuel (`net8.0-windows10.0.19041.0`) donne déjà accès à `Windows.UI.Composition` sans paquet supplémentaire. L'option B reste donc gratuite à essayer.

**Stratégie :** introduire une interface de rendu (`ICursorRenderer`) dans la mission 1, implémentée en WPF. Le prototype B l'implémente dans un fichier séparé, activé par un drapeau de ligne de commande, et se compare à A sur la même sonde. Aucune fonctionnalité validée n'est retirée.

## 5. Budgets de performance

Mesurés par une nouvelle sonde `--pley-smoke-cursor <dossier>` sur le runner Windows x64, avant (0.12.10) et après, même machine, 5 échauffements puis 25 échantillons, médiane et p95, comme la sonde du launcher.

| Mesure | Budget |
|---|---|
| CPU du processus, souris immobile depuis 6 s (2 s dans l'étude ; porté à 6 s en développement, car la respiration de l'Éclat dure environ 4,3 s), curseur visible | ≤ 0,2 % d'un cœur (boucle d'animation arrêtée) |
| CPU du processus, souris en mouvement continu (`SetCursorPos` synthétique, 60 Hz) | ≤ valeur 0.12.8 + 10 % |
| Temps de travail du thread UI par image pendant un vol | p95 ≤ 4 ms |
| Mémoire privée après 50 vols | ≤ valeur 0.12.8 + 5 Mo, pas de croissance continue |
| Latence de démarrage du vol après `PointAt` | ≤ 1 image |

Les chiffres CI ne remplacent pas un essai sur un vrai GPU : la fluidité perçue et le multi-écran DPI mixte restent des tests manuels.

## 6. Spécification : mission « Curseur Pley 1 » (0.13.0)

| | |
|---|---|
| Version | 0.13.0 (feuille de route validée par Pierre le 30/11/2026) |
| Branche | `feature/pley-cursor`, une seule PR, commits intermédiaires |
| Démarrage | après la fusion de la 0.12.10 (canaux Stable et Bêta), elle-même après la 0.12.9 (stabilisation et nettoyage) et les 0.12.7 et 0.12.8 (mêmes fichiers de paramètres et de workflow) |
| Entrées | Le pointage existant, sans le modifier : `OverlayModel.PointAt(point, écran, libellé)`, `DetectedElementBubbleText`, `PointerStaysOnTarget`, `ShowPointerClick`. Cette mission ajoute en plus deux propriétés facultatives, vides par défaut, que la 0.13.2 remplira : `TargetBounds` (`ScreenRect?`, en pixels écran globaux comme `DetectedElementScreenLocation`) et `TargetConfidence` (`PointingConfidence?`) |
| Hors périmètre | localisation des éléments et consignes envoyées à Claude (0.13.2), refonte de l'îlot (0.13.1), traduction du reste de l'application (0.13.3), personnage ou mascotte, sons, rendu Composition (Curseur Pley 2) |

### Décisions de Pierre appliquées

1. **Éclat par défaut pour les nouveaux profils uniquement.** Un profil créé avant la 0.13.0 garde exactement son apparence, même s'il n'avait jamais ouvert le réglage.
2. **Textes du curseur en français.**
3. **Traduction complète à terme.** Les textes du curseur sont regroupés dans Core pour être repris par la traduction de toute l'application prévue en 0.13.3.
4. **Identité visuelle commune.** Le curseur et ses bulles utilisent les mêmes jetons `Pley.*` que le launcher et les paramètres. Les jetons `Pley.Bubble.*` créés ici sont prévus pour être repris par l'îlot (0.13.1), les menus et les notifications (0.13.3).

### Travaux, dans l'ordre des commits

1. **Apparence et migration (Core)**
   - `Core/Pointing/PointerLook.cs` : ajouter `PointerStyle.Eclat` (valeur stockée `eclat`, titre « Éclat ») et la couleur `violet` (`#C5ACFF`, titre « Violet »). Les dix couleurs et quatre formes existantes restent.
   - Nouveau `Core/Pointing/PointerLookDefaults.cs`, fonction pure `Resolve(storedColor, storedStyle, isExistingProfile)` :
     - nouveau profil sans préférence : `violet` + `eclat` ;
     - profil existant sans préférence : écrire une fois `red` + `triangle` dans les préférences (son apparence actuelle) ;
     - préférence présente : ne jamais la modifier.
   - Profil existant : `OverlayModel.HasShownOverlayBefore` vrai, ou fichier de préférences antérieur à la mise à niveau. La migration s'exécute une fois et pose un marqueur `pointer.lookMigrated`.
2. **Chorégraphie et textes (Core, testables)**
   - Nouveau `Core/Pointing/CursorChoreography.cs` : durées, courbes, traînée (5 échos, 40 ms), halo (rayon 12 → 22), orbite (1,1 s), rebond (1,18 → 1), secousse (±5 px, 0,3 s), et `ForReducedMotion()` qui renvoie la variante sans mouvement.
   - Nouveau `Core/Pointing/TargetPresentation.cs` : décide du rendu de la cible à partir de `TargetBounds` et `TargetConfidence` :

     | Confiance | Rectangle connu | Rendu | Bulle par défaut |
     |---|---|---|---|
     | Haute | oui | cadre lumineux autour du rectangle | libellé reçu ou « C'est ici » |
     | Haute | non | onde au point | libellé reçu ou « C'est ici » |
     | Moyenne | oui ou non | cadre (ou onde) plus discret, opacité 70 % | libellé reçu ou « Juste là » |
     | Basse | indifférent | anneau pointillé, pas de cadre | « Je pense que c'est ici » |
     | aucune cible (échec) | | état introuvable | « Je ne le trouve pas » |

     **Sans rectangle ni confiance (cas réel de toute la 0.13.0)** : onde au point, bulle avec le libellé reçu ou « C'est ici », exactement le parcours de pointage actuel avec le rendu Éclat. Les autres lignes sont dessinées et testées avec des valeurs de démonstration (sonde, démo UI, tests Core) et seront alimentées pour de vrai en 0.13.2.

     Le cadre est agrandi de 5 DIP et limité à l'écran. En confiance basse, aucune onde de clic démonstratif (cohérent avec la règle « pas de clic automatique en confiance basse » prévue en 0.13.2).
   - Nouveau `Core/Companion/OverlayTexts.cs` : accueil (« Bonjour, je suis Pley. », ou le nom de `clicky.assistantName`), phrases de pointage, recherche, introuvable. Une clé stable par texte (`overlay.welcome`, `overlay.point.1`…) pour la traduction future. Le titre de fenêtre devient « PleyCompanion pointer ».
   - `Core/Companion/OverlayModel.cs` : ajouter `TargetBounds` et `TargetConfidence` (facultatives, vides par défaut, remises à vide par `ClearDetectedElementLocation`), une surcharge `PointAt(point, écran, libellé, bounds = null, confidence = null)` qui laisse l'appel actuel inchangé, un événement `TargetNotFound` (état introuvable) et les entrées `ReduceMotion` et `HighContrast`. Nouveau `Core/Pointing/PointingConfidence.cs` : `enum PointingConfidence { Low, Medium, High }` (basse, moyenne, haute), au format convenu avec la mission 0.13.2 (lot L3 de sa spécification), pour qu'elle n'ait qu'à les remplir.
3. **Rendu Éclat (Windows)**
   - Nouveaux `Overlay/ICursorRenderer.cs` et `Overlay/PleyCursorView.cs` (géométrie, dégradé, double contour, étincelle). `PointerTriangleView` sert toujours les formes Triangle, Arrow, Dot et Ring.
   - Nouveau `Overlay/CursorTrail.cs` : échos rendus une fois en bitmap (`RenderTargetBitmap` gelé), sans effet de flou par image.
   - Nouveau `Overlay/TargetHighlight.cs` : cadre (tracé progressif 250 ms, maintien, fondu) et anneau pointillé.
   - `Overlay/BuddyIndicators.cs` : halo d'écoute et orbite de réflexion pour l'Éclat ; barres et spinner inchangés pour les autres formes.
   - `Overlay/OverlayWindow.cs` : brancher les états du §3, bulles graphite (`Pley.Bubble.*`), état introuvable, textes de `OverlayTexts`, annonce Narrateur du texte de la bulle (`AutomationPeer.RaiseNotificationEvent`).
   - `Theme/PleyPremium.xaml` : ajouter `Pley.Cursor.*` et `Pley.Bubble.*` (ajout seulement). En thème clair, l'accent des bulles suit `SettingsLook.AccentLight` (`#6B4FD8`) livré par la 0.12.7.
4. **Repos et préférences Windows**
   - Arrêt de la boucle : se désabonner de `CompositionTarget.Rendering` quand la souris est immobile depuis 500 ms et que tous les ressorts et interpolations sont au repos ; un minuteur de 100 ms (`GetCursorPos`) ou un changement du modèle relance la boucle.
   - « Réduire les animations » (`general.reduceMotion`) et `SystemParameters.ClientAreaAnimation` appliquent `CursorChoreography.ForReducedMotion()`. Mettre à jour la description du réglage : il concerne aussi le curseur.
   - Contraste élevé : couleurs système, aucune lueur, aucune traînée, suivi des changements en direct (`SystemParameters.StaticPropertyChanged`).
5. **Paramètres** (page Assistant de la 0.12.7, lignes `clicky.pointerColor` et `clicky.pointerStyle` dans `MainWindow/SettingsClickyPage.cs`) : « Éclat » et « Violet » dans les sélecteurs, petit aperçu animé du curseur choisi à côté des sélecteurs. Titres de formes et de couleurs en français.
6. **Sonde, CI et démo**
   - `--pley-smoke-cursor <dossier>` (dans `Program.cs`) : PNG de chaque état du §3 à 96, 120, 144 et 192 DPI, en normal, contraste élevé et mouvement réduit ; `metrics.json` avec les mesures du §5 (5 échauffements, 25 échantillons, médiane et p95) ; code de sortie non nul si un budget est dépassé.
   - `.github/workflows/windows-release.yml` : sonde avant (0.12.10) et après, artefact `windows-x64-cursor` (`before/`, `after/`, `metrics.json`, `comparison.md`), sur le modèle de l'artefact du launcher.
   - `windows/scripts/test-upgrade.ps1` (0.12.7) : ajouter deux cas de mise à niveau depuis la 0.12.10 (profil « Red/Triangle » choisi, profil sans choix) et un profil vierge.
   - `Overlay/UiDemo.cs` : nouveaux états.
7. **Documentation** : `windows/docs/pley-cursor.md` (design, états, jetons, mesures réelles), CHANGELOG, roadmap. Captures avant/après dans la PR.

### Tests automatiques

- `PointerLookDefaultsTests` : nouveau profil, profil existant sans choix, préférence présente, migration exécutée une seule fois.
- `CursorChoreographyTests` : valeurs par défaut, variante mouvement réduit sans vol, traînée, respiration ni secousse.
- `TargetPresentationTests` : les cinq lignes du tableau, cadre limité aux bords de l'écran, aucune onde en confiance basse.
- `OverlayTextsTests` : textes français, nom d'assistant personnalisé, clés uniques.
- Existants inchangés et verts : `CursorFlightPlannerTests`, `PointerLookTests`, `PointerPresenceTests`, tests du pointage existant (`PointingTests`, `ScreenElementGrounderTests`).
- CI Windows : sonde curseur, sonde launcher, voix française, presse-papiers, test de mise à niveau ; installateur versionné 0.13.0 et SHA-256.

### Critères d'acceptation

- [ ] Profil vierge : Éclat violet, accueil « Bonjour, je suis Pley. ».
- [ ] Mise à niveau d'un profil sans choix : il garde le triangle rouge.
- [ ] Mise à niveau d'un profil « Blue/Ring » : il garde Blue/Ring.
- [ ] Les 11 états du §3 visibles dans les captures CI, aux quatre DPI.
- [ ] Pointage réel (sans rectangle ni confiance) : vol, onde et bulle comme aujourd'hui, avec le rendu Éclat.
- [ ] Valeurs de démonstration : confiance haute avec rectangle, cadre ; confiance basse, anneau et « Je pense que c'est ici », sans onde de clic.
- [ ] « Réduire les animations » : aucun vol animé, aucune traînée, respiration ou secousse.
- [ ] Contraste élevé : couleurs système, aucune lueur.
- [ ] Le curseur n'apparaît dans aucune capture envoyée à l'IA (exclusion conservée).
- [ ] Budgets du §5 respectés, chiffres réels publiés dans `metrics.json`.
- [ ] Aucune option existante retirée (10 couleurs, 4 formes, 3 modes de présence).

### Tests manuels pour Pierre (Windows 11)

1. Installation neuve : vérifier l'Éclat et l'accueil.
2. Mise à niveau depuis la 0.12.8 : vérifier que l'apparence ne change pas, puis choisir « Éclat » dans Paramètres → Assistant.
3. Demander « où est le bouton Envoyer ? » : vol, traînée, cadre, bulle en français.
4. Demander un élément ambigu : anneau pointillé et « Je pense que c'est ici ».
5. Parler, attendre, écouter : halo, orbite, lueur qui pulse.
6. Activer « Réduire les animations », refaire le point 3.
7. Activer le contraste élevé Windows, vérifier sur fond clair et sombre.
8. Souris immobile : PleyCompanion proche de 0 % dans le Gestionnaire des tâches.
9. Si possible, deux écrans de mise à l'échelle différente.

## 7. Mission suivante : « Curseur Pley 2 » (prototype GPU)

- `Overlay/Composition/CompositionCursorRenderer.cs` derrière le drapeau `--pley-cursor-composition`, sur l'interface `ICursorRenderer`.
- Points à prouver d'abord : clic traversant (`WS_EX_LAYERED | WS_EX_TRANSPARENT` avec `WS_EX_NOREDIRECTIONBITMAP`), exclusion de capture (`WDA_EXCLUDEFROMCAPTURE`), DPI par écran, `DispatcherQueue` sur le thread WPF.
- Adoption seulement si la sonde montre un gain net, sinon le prototype reste documenté et désactivé.

## 8. Risques

| Risque | Parade |
|---|---|
| Conflit sur `OverlayModel.cs` avec la 0.13.2 | La 0.13.0 pose les deux propriétés et la surcharge de `PointAt` ; la 0.13.2 les remplit sans les redéfinir et démarre après la fusion de la 0.13.0 |
| Libellés de bulle venant de Claude encore en anglais (« save button ») | Hors périmètre : la consigne envoyée à Claude relève de la 0.13.2 ; les textes propres au curseur sont en français dès la 0.13.0 |
| Détection d'un profil existant incorrecte | Double critère (overlay déjà montré ou préférences antérieures) et tests de mise à niveau en CI |
| Traînée trop coûteuse en rendu logiciel | Échos en bitmap, nombre réduit si le budget est dépassé |
| Arrêt de la boucle qui retarde la reprise du suivi | Minuteur 100 ms et reprise sur événement du modèle, latence mesurée |
| Lisibilité du violet sur fonds violets | Double contour graphite et blanc, vérifié sur captures |
| Ressemblance avec un produit existant | Forme, couleur, étincelle et états propres à Pley, revue visuelle avant fusion |

## 9. Décisions et questions ouvertes

Décidé par Pierre le 30/11/2026 : système de mise à jour en 0.12.8, stabilisation en 0.12.9, canaux Stable et Bêta en 0.12.10, curseur Éclat en 0.13.0, encoche en 0.13.1, puis compréhension de l'écran en 0.13.2, identité visuelle commune à tous les composants, Éclat par défaut pour les nouveaux profils avec préférences existantes conservées, textes en français, traduction complète de l'application à terme.

Reste à vérifier pendant la mission (non mesuré dans cette étude) : coût réel de la boucle d'animation permanente, coût des lueurs en rendu logiciel, fluidité sur un vrai GPU.

## 10. Sources

- Code lu sur `main` au commit `c5aabf4` (30/11/2026) : `windows/src/OpenClicky.Windows/Overlay/` (`OverlayWindow.cs`, `BuddyIndicators.cs`, `Motion.cs`, `FloatingWindowSupport.cs`, `OverlayWindowManager.cs`, `UiDemo.cs`), `windows/src/OpenClicky.Core/Pointing/` (`PointerLook.cs`, `PointerPresence.cs`, `CursorFlightPlanner.cs`), `windows/src/OpenClicky.Core/Companion/OverlayModel.cs`, `windows/src/OpenClicky.Windows/Theme/`, `windows/docs/premium-launcher.md`, `.github/workflows/windows-release.yml`.
- Branche de la PR #8 (0.12.7) : `windows/docs/premium-settings.md`, `MainWindow/SettingsLook.cs`, liste des fichiers modifiés.
- Étude [comprehension-ecran.md](comprehension-ecran.md) : contrat `PointingTarget` et niveaux de confiance.
- Prototype visuel interactif (non versionné) : page « Curseur Pley : l'Éclat » publiée pour Pierre.
