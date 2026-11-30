# Étude : curseur animé PleyCompanion (Windows 11)

Statut : étude préparatoire, aucune modification du code. Rédigée le 30/11/2026 à partir de `main` (commit `c5aabf4`, version 0.12.6).
Chemin cible dans le dépôt : `docs/etudes/curseur-anime.md`.

## 1. En bref

- **Le moteur existe déjà.** PleyCompanion hérite d'OpenClicky un curseur compagnon complet : il suit la souris, vole en arc vers un élément, affiche une bulle, écoute (barres), réfléchit (spinner), clique pour montrer, gère plusieurs écrans et se range dans l'îlot. Il ne faut pas le réécrire, il faut lui donner une identité Pley et le rendre plus économe.
- **Ce qui manque :** l'identité (rouge `#F0452B`, textes « Hi, I'm OpenClicky. » et « right here! » en anglais), un vrai caractère visuel par état, le respect de « Réduire les animations » et du contraste élevé, un rendu moins coûteux au repos, et la mise en valeur d'une zone (rectangle) plutôt que d'un simple point.
- **Proposition graphique originale : « l'Éclat ».** Une pointe de flèche arrondie violet Pley, cerclée de graphite, avec une petite étincelle à quatre branches qui scintille. Chaque état a sa signature : halo qui suit la voix, deux points en orbite pour la réflexion, traînée de comète pendant le vol, cadre lumineux autour de la cible.
- **Recommandation technique :** rester en WPF pour la prochaine mission (moteur validé, risque faible), avec une couche de rendu isolée, l'arrêt de la boucle d'animation au repos et une sonde de mesure CPU. Évaluer ensuite Windows.UI.Composition (rendu GPU, déjà accessible avec le framework actuel) dans un prototype séparé, et ne l'adopter que si les mesures le justifient.
- **Dépendance :** la mission curseur touche la page Réglages → Clicky et le workflow Windows. Elle doit démarrer **après la fusion de la 0.12.7** pour éviter les modifications concurrentes.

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
- **Signature :** une étincelle à quatre branches (5 px) logée dans l'encoche, qui scintille toutes les 6 à 9 secondes au repos.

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
| Veille | souris immobile > 1,5 s | Respiration 1,00 → 1,04 sur 2,8 s, étincelle qui scintille | Statique |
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

Mesurés par une nouvelle sonde `--pley-smoke-cursor <dossier>` sur le runner Windows x64, avant (version précédente) et après, même machine, 5 échauffements puis 25 échantillons, médiane et p95, comme la sonde du launcher.

| Mesure | Budget |
|---|---|
| CPU du processus, souris immobile depuis 2 s, curseur visible | ≤ 0,2 % d'un cœur (boucle d'animation arrêtée) |
| CPU du processus, souris en mouvement continu (`SetCursorPos` synthétique, 60 Hz) | ≤ valeur de la version précédente + 10 % |
| Temps de travail du thread UI par image pendant un vol | p95 ≤ 4 ms |
| Mémoire privée après 50 vols | ≤ valeur de la version précédente + 5 Mo, pas de croissance continue |
| Latence de démarrage du vol après `PointAt` | ≤ 1 image |

Les chiffres CI ne remplacent pas un essai sur un vrai GPU : la fluidité perçue et le multi-écran DPI mixte restent des tests manuels.

## 6. Spécification de la prochaine mission : « Curseur Pley 1 »

**Version :** 0.12.9 (validée par Pierre, après le guidage précis en 0.12.8). **Branche :** `feature/pley-cursor`. **Démarrage :** après la livraison de la 0.12.8.

### Objectif

Remplacer l'identité OpenClicky du curseur par l'Éclat Pley, rendre chaque état lisible, respecter les préférences Windows et réduire le coût au repos, sans retirer aucune option existante.

### Travaux

1. **Core (testable)**
   - `Core/Pointing/PointerLook.cs` : ajouter `PointerStyle.Eclat` (valeur stockée `eclat`) et la couleur `violet` Pley `#C5ACFF`. Défaut pour une préférence absente : Éclat + violet. Une préférence déjà choisie n'est jamais modifiée.
   - Nouveau `Core/Pointing/CursorChoreography.cs` : durées, courbes, paramètres de traînée et de halo, politique « mouvement réduit » (fonctions pures).
   - Nouveau `Core/Companion/OverlayTexts.cs` : phrases françaises, choix de la phrase, nom de l'assistant.
   - `Core/Companion/OverlayModel.cs` : ajouter `TargetBounds` (rectangle facultatif) et `TargetConfidence` (Haute / Moyenne / Basse), valeurs par défaut sans effet. Format convenu avec l'étude « compréhension de l'écran » : `{ point, rectangle facultatif, confiance, source }`.
   - Ajouter `ReduceMotion` et `HighContrast` comme entrées de l'overlay.
2. **Windows (rendu)**
   - Nouveau `Overlay/ICursorRenderer.cs` et `Overlay/PleyCursorView.cs` (Éclat : géométrie, dégradé, contour, étincelle). `PointerTriangleView` reste pour les quatre formes existantes.
   - Nouveaux `Overlay/CursorTrail.cs` (échos en bitmap mis en cache, pas de flou par image) et `Overlay/TargetHighlight.cs` (cadre lumineux, anneau pointillé).
   - `Overlay/BuddyIndicators.cs` : variantes halo d'écoute et orbite de réflexion pour l'Éclat ; barres et spinner conservés pour les autres formes.
   - `Overlay/OverlayWindow.cs` : brancher les états, bulles aux couleurs Pley, état « introuvable », textes depuis Core, et **arrêt de la boucle** : désabonnement de `CompositionTarget.Rendering` quand la souris est immobile et que toutes les animations sont terminées ; relance par un minuteur léger (10 Hz, `GetCursorPos`) ou par un changement du modèle.
   - Annonce UI Automation (`RaiseNotificationEvent`) du texte de pointage pour Narrateur.
   - `Theme/PleyPremium.xaml` : ajouter les jetons `Pley.Cursor.*` et `Pley.Bubble.*` (ajout seulement).
   - Réglages → Clicky → Pointer : ajouter « Éclat » et « Violet » aux sélecteurs, avec un aperçu animé.
3. **Mesure et preuves**
   - `--pley-smoke-cursor <dossier>` : PNG de chaque état à 96, 120, 144 et 192 DPI, en thème normal, contraste élevé et mouvement réduit ; `metrics.json` avec les mesures du §5.
   - Workflow Windows : étape de sonde avant/après et artefact `windows-x64-cursor` (captures, `metrics.json`, `comparison.md`).
   - `UiDemo` : ajouter les nouveaux états.
4. **Documentation :** `docs/cursor.md` (design, états, jetons, mesures), mise à jour de la roadmap et du CHANGELOG.

### Tests de non-régression

- Core : choix de l'apparence par défaut et conservation d'une préférence existante ; politique de mouvement réduit ; choix des phrases ; géométrie du cadre de cible limitée à l'écran ; `CursorFlightPlanner` inchangé et vert.
- Windows (CI) : sonde curseur, sonde launcher, voix française et presse-papiers existantes toujours vertes ; installateur versionné et SHA-256 ; mise à niveau depuis 0.12.8 qui garde la couleur et la forme choisies.

### Critères d'acceptation

- [ ] Nouvelle installation : l'Éclat violet apparaît, accueil « Bonjour, je suis Pley. ».
- [ ] Mise à niveau d'un profil qui avait choisi « Red / Triangle » : il les garde.
- [ ] Les 11 états du tableau §3 sont visibles dans les captures CI.
- [ ] « Réduire les animations » : aucun vol animé, aucune traînée, aucune respiration.
- [ ] Contraste élevé : couleurs système, aucune lueur.
- [ ] Le curseur n'apparaît dans aucune capture d'écran envoyée à l'IA.
- [ ] Budgets du §5 respectés, chiffres réels publiés dans l'artefact.
- [ ] Captures avant/après jointes à la PR.

### Tests manuels pour Pierre (Windows 11)

1. Suivre la souris sur deux écrans de DPI différents si possible.
2. Demander « où est le bouton Envoyer ? » dans une application : vol, traînée, cadre, bulle en français.
3. Parler : halo qui suit la voix. Attendre la réponse : orbite. Écouter : lueur qui pulse.
4. Activer « Réduire les animations », refaire le point 2.
5. Activer le contraste élevé Windows, vérifier la lisibilité sur fond clair et sombre.
6. Vérifier dans le Gestionnaire des tâches que PleyCompanion reste proche de 0 % CPU souris immobile.

### Hors périmètre

Localisation des éléments (étude « compréhension de l'écran »), personnage ou mascotte expressive, sons, rendu Composition (mission suivante).

## 7. Mission suivante : « Curseur Pley 2 » (prototype GPU)

- `Overlay/Composition/CompositionCursorRenderer.cs` derrière le drapeau `--pley-cursor-composition`.
- Points à prouver d'abord : clic traversant (`WS_EX_LAYERED | WS_EX_TRANSPARENT` avec `WS_EX_NOREDIRECTIONBITMAP`), exclusion de capture (`WDA_EXCLUDEFROMCAPTURE`), DPI par écran, file `DispatcherQueue` sur le thread WPF.
- Adoption seulement si la sonde montre un gain net, sinon le prototype reste documenté et désactivé.

## 8. Risques

| Risque | Parade |
|---|---|
| Conflit avec la refonte des réglages 0.12.7 | Démarrer après sa fusion |
| Traînée trop coûteuse en rendu logiciel | Échos en bitmap mis en cache, nombre réduit si le budget est dépassé |
| Arrêt de la boucle qui retarde la reprise du suivi | Minuteur 10 Hz + reprise sur événement du modèle, mesure de latence |
| Lisibilité du violet sur fonds violets | Double contour graphite et blanc, vérifié sur captures |
| Ressemblance avec un produit existant | Forme, couleur, étincelle et états propres à Pley ; revue visuelle avant fusion |

## 9. Décisions de Pierre (30/11/2026)

1. **Validé** : l'Éclat devient l'apparence par défaut pour les nouveaux profils. Les préférences existantes sont conservées.
2. **Validé** : textes du curseur en français.
3. **Ordre validé** : « Guidage précis et écran privé » en 0.12.8, puis « Curseur Pley 1 » en 0.12.9.
