# Annotation contextuelle synchronisée avec la voix : étude et spécification

- **Date** : 1er décembre 2026
- **Base étudiée** : branche d’intégration de la `0.13.0-beta.3` (PR #21, commit `71c3ea0`), qui contient le curseur Éclat (PR #17), Draw & Explain (PR #20), Pley Notes, les liens rapides et les extraits. `main` au commit `b259846` (0.12.10).
- **Plateforme** : Windows 11 x64 d’abord, macOS ensuite
- **Statut** : étude seulement. Aucun fichier de code, de workflow ni la feuille de route n’est modifié. Elle ne retarde pas la `0.13.0-beta.3`.
- **Demande** : Pierre, 1er décembre 2026, à partir d’une vidéo de référence (voir 1.3).

## Objectif

Pendant qu’Estelle explique, PleyCompanion annote **les éléments réels de l’écran** : il souligne un mot, entoure un bouton, trace une flèche d’un élément vers un autre, suit le contour d’une forme, pose une légende et déplace son curseur au fil de l’explication. Chaque tracé apparaît progressivement, au moment où la phrase correspondante est prononcée. Pierre peut effacer les annotations, les garder quand c’est utile, et enregistrer l’explication dans Pley Notes.

## En bref

1. **Le moteur existe déjà à 80 %.** La scène de dessin (DrawStage, Draw & Explain) couvre tout l’écran, laisse passer les clics, reste absente des captures, trace trait par trait et synchronise chaque battement (`step` + `say`) avec la voix par `SpeechQueue`. Elle sait déjà dessiner « sur le vrai écran » hors de sa carte.
2. **Ce qui manque, c’est l’ancrage.** Aujourd’hui, une marque posée sur l’écran utilise les coordonnées estimées par Claude sur la capture. Elles peuvent être décalées de plusieurs dizaines de pixels, et rien ne suit l’élément si la fenêtre bouge ou défile.
3. **Recommandation** : étendre DrawStage avec des **marques ancrées**. Claude ne donne plus des pixels, il désigne l’élément par son texte visible, son rôle et un point approximatif (`find("Exporter", {role: 'button', near: [x, y]})`). L’application résout l’élément **sur le PC**, par l’OCR et UI Automation, pendant que Claude écrit encore. La marque reçoit la précision réellement obtenue (`PointingTarget` : `Element`, `Point` ou `Zone`) et ne la dépasse jamais.
4. **Synchronisation** : par phrase dès la première livraison (mécanisme existant), puis au mot près, par estimation sur la durée exacte du WAV d’Estelle. Pocket TTS ne donne pas l’horodatage des mots.
5. **Changements d’écran** : les annotations sont liées à une fenêtre et à un élément. Elles suivent un déplacement de fenêtre, se recalent après un défilement, et s’effacent proprement quand le contenu change ou n’est plus retrouvé.
6. **Découpage proposé** : quatre lots (A1 à A4), livrés en bêtas successives. A1 peut démarrer après la `0.13.0-beta.3`, en parallèle de la 0.13.2, sans toucher aux fichiers du pointage.

---

## 1. Contexte et vidéo de référence

### 1.1 Ce que Pierre veut

- Souligner du texte, entourer des éléments, tracer des flèches, suivre des formes, ajouter des légendes.
- Déplacer le curseur en fonction de ce qui est expliqué oralement.
- Faire apparaître les tracés progressivement, au moment où Estelle prononce la phrase correspondante.
- Une identité premium graphite et violet, une bonne précision spatiale, des animations fluides, la gestion des changements à l’écran.
- Effacer, conserver, enregistrer dans Pley Notes.

### 1.2 Différence avec l’existant

| Fonction | Ce qu’elle fait | Limite pour cette demande |
|---|---|---|
| Draw & Explain (DrawStage) | Un schéma pédagogique sur une carte, tracé pendant que la voix parle. Peut entourer ou fléchir un élément de l’écran. | Les marques sur l’écran sont placées aux coordonnées de Claude, sans vérification. Rien ne suit l’écran. |
| Curseur Éclat et `[POINT]` | Vole vers **une** cible, l’encadre si ses bornes sont connues. | Une seule cible par réponse, pas de tracé, pas de légende, pas de synchronisation phrase par phrase. |
| Tableau du Professeur (TeacherSketch) | Un croquis dans un cadre placé sur une zone calme. Le curseur se pose à côté de chaque légende. | Dessine à côté du contenu, pas dessus. Remplacé par DrawStage quand la scène est activée. |

L’annotation contextuelle réunit les trois : plusieurs marques posées **sur** les éléments, synchronisées comme DrawStage, avec la précision honnête du pointage.

### 1.3 Vidéo de référence

Lien fourni : `https://www.youtube.com/watch?v=s7HZ9EUX79A`.

- **Lu** : le titre (« we hit $1m arr last week. here's what's next. »), la chaîne (heyclicky), la date de publication (30 novembre 2026) et la description (iPad, suggestions, corrections). Source : page YouTube et oEmbed, consultés le 1er décembre 2026.
- **Non lu** : l’image et le son. YouTube a répondu par une protection anti-robot, la page ne contient ni sous-titres ni transcription, et le téléchargement d’un extrait n’est pas autorisé dans l’environnement de travail. **Le passage de 0:33 à 0:42 n’a donc pas été vu.** Cette étude s’appuie sur la description écrite par Pierre, pas sur la vidéo.
- Comme pour OpenClicky, aucun code, texte, prompt ni ressource de HeyClicky n’est repris. La direction artistique reste celle de PleyCompanion.

À faire par Pierre (facultatif) : décrire en quelques mots ce qu’on voit entre 0:33 et 0:42 (type de tracé, rythme, curseur, effacement), ou autoriser l’ouverture de la vidéo dans son navigateur. L’étude sera complétée si un détail change la recommandation.

---

## 2. Existant (lu dans le code, commit `71c3ea0`)

### 2.1 La scène de dessin (DrawStage)

| Élément | Fichier | Utilité pour l’annotation |
|---|---|---|
| Fenêtre Win32 transparente, DirectComposition + WebView2, clics traversants, exclue des captures (`WDA_EXCLUDEFROMCAPTURE`) | `Windows/Plugins/DrawStage/DrawStageWindow.cs` | La surface de dessin par-dessus l’écran existe. Une capture prise pendant l’annotation voit l’écran, pas les tracés. |
| Programme écrit par le modèle, exécuté instruction par instruction dans un Web Worker confiné | `Assets/DrawStage/stage.js`, `stage-worker.js` | Le langage s’étend par de nouvelles fonctions, sans nouveau moteur. Le confinement renforcé par la PR #20 reste valable. |
| Coordonnées en unités du canevas = la capture envoyée au modèle (1280 px de large en général), mises à l’échelle sur le moniteur | `DrawStageLesson.SystemPrompt` | Les rectangles de l’OCR sont déjà dans ce repère. Ceux d’UI Automation se convertissent par `ScreenCaptureGeometry`. |
| Battements `step(n); say("…")`, chaque marque appartient à la ligne `say` qui la précède | `stage.js`, `DrawingAnswer.cs` | La synchronisation par phrase est faite. |
| Horloge `speech` : la page envoie `lineDue(k)`, l’application répond `lineStarted(k)` / `lineEnded(k)` d’après `SpeechQueue.PieceStarted/PieceEnded` | `DrawStageMessages.cs`, `DrawingAnswer.cs` | Il suffit d’ajouter la durée de la ligne pour synchroniser au mot. |
| Exécution pendant le flux (`feed {code, done}`) | `DrawStageController.Feed` | Les ancres peuvent être résolues pendant que Claude écrit. |
| Échange asynchrone page ↔ application (`pieceWanted` → `piece`) | `PieceMakers.cs` | Le même schéma sert à résoudre une ancre (`anchorWanted` → `anchor`). |
| Fermeture par Échap, bouton, « ferme le dessin » ; une nouvelle question efface sauf suite | `DrawStageFrench.cs`, `TeacherPlugin.ClearBoard` | Base de l’effacement. |
| Sauvegarde PNG et MP4 avec la voix | `DrawingRecorder.cs`, `DrawingVideo.cs` | Réutilisable plus tard pour une explication annotée en vidéo. |
| Zone marquée (Ctrl + Alt + M) avec gros plan envoyé à la question | `Companion/ScreenMarker.cs` | Une zone marquée restreint naturellement l’annotation. |
| Routage « dessin, guidage ou mots » avant d’appeler Claude | `DrawStageLesson.WantsADrawing`, `DrawStageFrench.AsksToDoSomethingOnScreen` | À compléter par une intention « explique ce qui est à l’écran ». |

### 2.2 Le tableau du Professeur (TeacherSketch)

`Core/Plugins/Teacher/TeacherSketch.cs`, `TeacherBoard.cs`, `TeacherBoardPlacement.cs`.

- Langage en lignes (`shape`, `arrow`, `circle`, `text`…), géométrie « main levée » pure et testée : `WobblyPolyline`, `WobblyArc`, `SmoothCurve`, `Trimmed` (tracé partiel selon l’avancement), `ArrowHead`, calendrier des traits (`TeacherSketchTimeline`).
- `TeacherBoard.LabelStops` : le curseur se pose **à côté** de chaque légende pendant qu’elle s’écrit, au plus six arrêts espacés d’au moins 1,2 s, pour ne pas s’agiter.
- `TeacherBoardPlacement` : lecture de la capture en niveaux de gris par cellules de 16 DIP, détection des zones calmes et de leur luminosité.

À réutiliser : la règle de rythme du curseur (`LabelStops`), la lecture en niveaux de gris de la capture (pour le suivi de contour et la vérification des changements), le choix encre claire ou foncée selon le fond. Le rendu WPF du tableau n’est pas le bon véhicule : il dessine dans un cadre, pas sur tout l’écran, et il est remplacé par DrawStage quand la scène est active.

### 2.3 Le pointage

| Élément | Fichier | Ce qu’il apporte |
|---|---|---|
| Contrat `PointingTarget(Location, DisplayFrame, Label, Bounds, Confidence, ZoneRadius)` et `PointingPrecision` `Point` / `Element` / `Zone` | `Core/Pointing/PointingTarget.cs` (PR #17) | La règle « ne jamais montrer plus de précision qu’on n’en a » s’applique telle quelle aux annotations. |
| `PointingConfidence` `Low` / `Medium` / `High` | `Core/Pointing/PointingConfidence.cs` | Même échelle. |
| `TargetPresentation` : cadre, point, zone pointillée, « introuvable » | `Core/Pointing/TargetPresentation.cs` | Les annotations reprennent les mêmes états visuels. |
| `OverlayModel.PointAt(PointingTarget)` | `Core/Companion/OverlayModel.cs` | Le curseur Éclat suit l’explication par cet appel. |
| `ScreenTextLocator.Locate(hint, guess, lines, …)` : recalage sur le texte reconnu le plus proche, boîte par mot (`ScreenTextLine.BoxFor`) | `Core/Pointing/ScreenTextLocator.cs` | Souligner un mot précis dans une ligne. |
| `AccessibleElementLocator.BestMatch` : rôle, nom, conteneurs (lève l’ambiguïté de deux « Modifier ») | `Core/Pointing/AccessibleElementLocator.cs` | Entourer le bon bouton parmi plusieurs identiques. |
| `WindowControlLocator`, `BrowserTabLocator` | `Core/Pointing/` | Boutons de fenêtre et onglets. |
| `ScreenElementGrounder` (Claude Haiku) | `Core/Pointing/ScreenElementGrounder.cs` | Dernier recours payant : **non utilisé** pour l’annotation (voir 4.2). |
| Chaîne de localisation seulement dans `RealtimeVoiceClient.LocateElementAsync` | `Core/Speech/RealtimeVoiceClient.cs` | La 0.13.2 la déplace dans `ElementLocator` (L1). L’annotation la réutilisera ensuite. |

### 2.4 OCR et UI Automation

- `IScreenTextRecognizer` (Core) et `ScreenTextRecognizer` (Windows) : `Windows.Media.Ocr`, image agrandie 2×, lignes et mots avec leurs boîtes dans les pixels de la capture. Gratuit, local. Latence estimée par l’étude écran : 100 à 300 ms à 1280 px (à mesurer, banc L0 de la 0.13.2).
- `UiaSupport` : client UI Automation géré (`System.Windows.Automation`), chaque requête sur son propre thread MTA avec délai maximal, pour qu’une application figée ne bloque rien. Parcours limité à 600 éléments et 12 niveaux.
- Capture : GDI BitBlt par défaut, `MonitorFrameCapture` (Windows.Graphics.Capture) pour les sondes. La 0.13.2 (L4) rend WGC disponible par défaut avec repli GDI.
- Les fenêtres Pley sont exclues des captures (`WDA_EXCLUDEFROMCAPTURE`).
- `FrontmostAppObserver` : crochet `EVENT_SYSTEM_FOREGROUND` déjà en place.

### 2.5 La voix

- `SpeechQueue` : découpe la réponse en morceaux, demande l’audio jusqu’à deux morceaux à l’avance, joue dans l’ordre, publie `PieceStarted(k)` et `PieceEnded(k)`.
- `PocketVoice` (Estelle) : un processus `pocket-tts.exe` par morceau, sortie WAV entière. **Pas d’horodatage des mots.** La durée exacte d’un morceau se lit dans l’en-tête WAV.
- Mesure isolée sur le runner CI : 1,224 s pour générer un WAV de 3,04 s, chargement compris (`windows/docs/natural-voice-investigation.md`). Ce n’est pas une mesure de latence au premier son sur le PC de Pierre.

### 2.6 Pley Notes

- `AnswerNotes.Current?.Keep(titre, texte)` : crée une note conservée et l’ouvre. `ShowAnswer(question, texte)` : note temporaire. `null` dans les tests (`windows/docs/pley-notes.md`, PR #21).
- Les notes sont du texte (`notes.json`), sans pièce jointe aujourd’hui.

---

## 3. Options étudiées

### Option A · Tableau du Professeur (TeacherSketch) étendu à l’écran entier

- **Pour** : géométrie main levée déjà testée en C#, rendu WPF, le curseur suit les légendes.
- **Contre** : le rendu est un cadre WPF posé dans une zone calme, pas une surface plein écran. Il faudrait recréer la transparence plein écran, le flux, la synchronisation voix et le confinement déjà présents dans DrawStage. Il est désactivé quand la scène est active.
- **Verdict** : on garde ses idées (rythme du curseur, lecture en gris, géométrie), pas son véhicule.

### Option B · DrawStage tel quel, coordonnées de Claude

- **Pour** : aucun développement. Le prompt permet déjà « un `circle()`, une `arrow()` ou un `highlight()` sur la chose réelle ».
- **Contre** : précision de Claude, sans vérification. L’étude écran rapporte 30 à 150 px d’écart possible sur la voie question ; les mesures plus fines (≤ 8 px) viennent du Mac et d’un appel de grounding dédié. Un soulignement à 20 px sous le mot est pire que pas de soulignement. Aucun suivi si la fenêtre bouge.
- **Verdict** : insuffisant. Il viole la règle de précision honnête.

### Option C · DrawStage + marques ancrées résolues sur le PC (recommandée)

- Claude désigne l’élément (texte visible, rôle, point approximatif). L’application le retrouve dans l’OCR et l’arbre UI Automation de la capture qu’elle a déjà prise, et renvoie sa boîte et sa précision.
- **Pour** : réutilise la scène, son confinement, son flux et sa synchronisation. Précision des sources locales (boîte réelle du mot ou du contrôle). Aucune latence ajoutée avant Claude : l’OCR tourne pendant que Claude réfléchit. Aucun service payant supplémentaire. L’ancre connue rend possible le suivi des changements.
- **Contre** : les éléments sans texte ni accessibilité (icône seule dans une application dessinée, jeu, bureau à distance) restent en précision `Zone`. Nouvelles fonctions du langage à enseigner à Claude.

### Option C-bis · Liste de repères numérotés envoyée à Claude (« set of marks »)

- Avant l’appel, l’application envoie la liste des éléments trouvés (`#12 bouton « Exporter » (x, y, l, h)`), et Claude écrit `underline(R(12))`.
- **Pour** : Claude choisit dans une liste fermée, aucune ambiguïté de résolution.
- **Contre** : l’OCR et UI Automation doivent finir **avant** l’appel à Claude (≈ 150 à 400 ms ajoutés, estimation). Environ 2 000 jetons d’entrée de plus par question (estimation pour 120 repères), sur la clé de l’utilisateur. Liste tronquée sur un écran chargé.
- **Verdict** : gardée comme variante à mesurer dans le banc de A1. Elle ne devient la règle que si la résolution par texte (option C) se trompe trop souvent (seuil proposé : plus de 10 % de mauvaises ancres sur le banc).

### Option D · Couche d’annotation native WPF dans l’overlay du curseur

- **Pour** : même moteur de rendu que le curseur Éclat, pas de WebView2.
- **Contre** : il faudrait réécrire le stylo, le calendrier, le flux, les légendes anti-collision et l’enregistrement vidéo. Les grandes fenêtres WPF transparentes coûtent cher en CPU, alors que le curseur a un budget de 0,2 % au repos. La scène WebView2 est déjà préparée à l’appui sur la touche de parole.
- **Verdict** : écartée pour l’instant. À reconsidérer seulement si la mémoire de WebView2 devient un problème mesuré.

### Synthèse

| Critère | A | B | **C** | C-bis | D |
|---|---|---|---|---|---|
| Réutilisation | Moyenne | Totale | **Forte** | Forte | Faible |
| Précision | Faible | Faible | **Élevée si texte ou UIA** | Élevée | Selon la source |
| Latence ajoutée avant la réponse | 0 | 0 | **0** | 150 à 400 ms (estimation) | 0 |
| Coût API supplémentaire | 0 | 0 | **0** | ≈ 2 000 jetons par question | 0 |
| Suivi des changements possible | Non | Non | **Oui** | Oui | Oui |
| Effort | Élevé | Nul | **Moyen** | Moyen | Élevé |

---

## 4. Recommandation

**Option C**, livrée en quatre lots. L’annotation devient un mode de la scène de dessin : même fenêtre, même page, même voix, avec une couche « annotation » dont chaque marque est ancrée à un élément réel.

### 4.1 Principe

```
Question (voix Parakeet, ou texte) + capture de l’écran du curseur
   │
   ├──► OCR + UI Automation de la fenêtre au premier plan        (sur le PC, en parallèle)
   │        └─► cache « éléments de cette capture »
   │
   └──► Claude (capture + prompt d’annotation)
            │  programme en flux : step / say / underline(find(...)) / arrowTo / note / cursorTo
            ▼
       stage-worker.js : exécute, émet des marques « ancre demandée »
            │  anchorWanted {id, text, role, near, container}
            ▼
       AnnotationAnchors (Core) : résout dans le cache → boîte + précision + source
            │  anchor {id, rect, precision, confidence, windowId, elementKey}
            ▼
       stage.js : dessine la marque au rythme de sa phrase (lineStarted + durée)
            │  cursorTo → OverlayModel.PointAt(PointingTarget)
            ▼
       AnnotationTracker (Windows) : fenêtre déplacée, défilement, contenu changé
```

### 4.2 Règles de précision (non négociables)

Chaque ancre est un `PointingTarget`. La marque dessinée dépend de `Precision`, jamais de ce que Claude a demandé :

| Source de l’ancre | Précision | Marques permises |
|---|---|---|
| UI Automation, bornes du contrôle | `Element`, confiance `High` | souligner, encadrer, entourer serré, suivre le contour, légende affirmative |
| OCR, mot ou expression exacte | `Element`, `High` | souligner le mot exact, surligner, encadrer |
| OCR, correspondance approchée (accents, casse, coupure) | `Element`, `Medium` | idem, opacité 0,85 |
| Point de Claude recalé sur un bord net de la capture (contour, voir 6.6) | `Element`, `Medium` | entourer large, suivre le contour |
| Point de Claude seul | `Zone`, `Low` | zone pointillée « environ ici », flèche vers la zone. **Pas** de soulignement ni d’encadrement net. |
| Rien de trouvé | introuvable | rien sur l’écran, la voix continue. Une ligne dans le journal. |

- Un soulignement ou un encadrement net exige une boîte connue. Sinon la marque est **convertie** en zone, automatiquement.
- Le grounding par Claude Haiku (`ScreenElementGrounder`) n’est pas utilisé pour les annotations : il ajoute 2 à 4 s et un coût par ancre. Une ancre introuvable reste une zone.
- Les marques en coordonnées brutes (`circle(x, y, r)`) restent permises pour la carte pédagogique. Posées hors de la carte, sur l’écran, elles sont dessinées en style zone tant qu’elles ne sont pas recalées.

### 4.3 Ce que l’utilisateur voit

1. Il demande « Explique-moi ce tableau » ou « Qu’est-ce que cette page veut dire ? ».
2. Estelle commence : « Ce tableau résume les ventes du trimestre. » La ligne de titre se souligne de gauche à droite pendant la phrase, le curseur Éclat se pose juste à côté.
3. « La colonne Total est la plus importante. » Un encadrement violet se trace autour de l’en-tête « Total ».
4. « Et ici, ce chiffre en rouge montre une baisse. » Une flèche courbe part de l’en-tête vers la cellule, puis une petite légende graphite « baisse de 12 % » apparaît.
5. La dernière phrase finie, les annotations restent 8 s, puis s’estompent. Une petite barre propose « Garder », « Effacer » et « Enregistrer dans les notes ».

---

## 5. Direction artistique

Identité commune avec le curseur Éclat (`Pley.Cursor.*`, `Pley.Bubble.*`, PR #17). Nouvelles clés seulement, aucune clé `Pley.*` existante modifiée.

### 5.1 Encre

- **Trait principal** : dégradé violet `#D6C4FF` → `#8E6BF2` (les couleurs de l’Éclat), 3 px à 100 %, extrémités arrondies.
- **Liseré de lisibilité** : un trait graphite `#17161E` à 35 % d’opacité, 1,5 px plus large, dessous. Il garde le violet lisible sur fond blanc comme sur fond sombre, sans halo lumineux.
- **Surlignage** : violet `#C5ACFF` à 22 % en mode « produit », bords légèrement irréguliers, posé derrière le texte (le texte reste net).
- **Zone estimée** : pointillés violets à 60 %, sans remplissage, et « environ ici » dans la légende si elle existe.
- **Introuvable** : rien sur l’écran. La couleur ambre `#F2B35B` reste réservée au curseur (« Je ne le trouve pas »).
- **Légende** : bulle graphite `#211F2B`, bord `#454050`, texte `#F2F0F7`, Segoe UI Variable 13 à 14 px, coins de 8 px, reliée à l’élément par un trait fin violet. Pas d’écriture manuscrite pour les légendes posées sur l’écran (elle reste réservée à la carte pédagogique). Placement anti-collision repris de `stage.js` (« Labels keep apart »).
- **Numéros d’étape** : pastille violette 20 px, chiffre graphite, pour une explication en plusieurs étapes.

Clés proposées (A1) : `Pley.Annotation.Ink.Light`, `Pley.Annotation.Ink.Deep`, `Pley.Annotation.Halo`, `Pley.Annotation.Highlight`, `Pley.Annotation.Label.Surface`, `Pley.Annotation.Label.Border`, `Pley.Annotation.Label.Text`. La page reçoit leurs valeurs dans `beginStream` (une seule source de vérité : `PleyPremium.xaml`).

### 5.2 Mouvement

| Marque | Animation | Durée |
|---|---|---|
| Souligner | trait de gauche à droite, légère ondulation main levée (amplitude 1 px, graine fixe) | 350 à 600 ms selon la longueur |
| Entourer | ellipse ouverte qui dépasse légèrement son point de départ, comme un feutre | 500 à 800 ms |
| Encadrer | rectangle à coins arrondis 6 px, tracé depuis le coin haut gauche | 450 à 700 ms |
| Flèche | courbe de Bézier quadratique, la pointe tracée après la tige | 500 à 800 ms |
| Surligner | balayage de gauche à droite | 300 à 500 ms |
| Suivre un contour | le long du contour détecté, vitesse constante | 600 à 1 200 ms |
| Légende | fondu + glissement de 4 px | 180 ms |
| Effacement | fondu de 250 ms, la dernière marque d’abord | 250 ms |

- Courbe d’accélération douce (sortie ralentie), aucun rebond, aucun clignotement.
- **Réduire les animations** (préférence Windows ou réglage Pley) : chaque marque apparaît entière par un fondu de 150 ms, le curseur se déplace sans vol.
- **Contraste élevé** : couleurs système (`Highlight`, `HighlightText`, `WindowText`), trait de 4 px, pas de transparence.

### 5.3 Curseur

- Le curseur se pose **à côté** de la marque, jamais dessus : à gauche et un peu sous un mot souligné, à l’extérieur d’un cadre, au départ d’une flèche. Règle reprise de `TeacherBoard.LabelStops` : au plus un déplacement par phrase et au moins 1,2 s entre deux déplacements.
- Il reçoit le `PointingTarget` de l’ancre. Comme l’annotation trace déjà le cadre, il est appelé en mode « accompagnement » : la pointe touche, mais le curseur ne trace pas son propre cadre par-dessus. Ce mode demande un petit ajout au curseur (voir 7.3), à faire par la mission annotation après accord avec le propriétaire du curseur.

---

## 6. Spécification technique

### 6.1 Langage d’annotation (ajouts à `stage-worker.js`)

```js
step(1); say("Ce tableau résume les ventes du trimestre.")
const titre = find("Ventes du trimestre", {role: 'text', near: [420, 140]})
underline(titre)
cursorTo(titre)

step(2); say("La colonne Total est la plus importante.")
const total = find("Total", {role: 'header', near: [910, 220], within: titre})
frame(total)

step(3); say("Et ici, ce chiffre en rouge montre une baisse.")
const baisse = find("-12 %", {near: [930, 410]})
cue("chiffre")                       // les marques suivantes partent quand « chiffre » est prononcé
arrowTo(baisse, {from: total})
note(baisse, "baisse de 12 %")
```

| Fonction | Rôle |
|---|---|
| `find(texte, {role, near, within, nth})` | Une ancre : texte visible (ou nom accessible), rôle facultatif (`button`, `link`, `text`, `header`, `cell`, `tab`, `menu`, `field`, `image`), point approximatif en unités du canevas, conteneur facultatif. Résolue par l’application. |
| `area(x, y, w, h)` | Une zone estimée, toujours `Zone`. |
| `words(ancre, "mot")` | Une partie d’une ligne reconnue (boîte par mot de l’OCR). |
| `underline(a)`, `highlight(a)`, `frame(a)`, `encircle(a)` | Marques sur l’ancre. |
| `arrowTo(a, {from})` | Flèche courbe depuis une autre ancre, un point ou la carte. |
| `trace(a)` | Suit le contour détecté de l’élément (voir 6.6). |
| `note(a, mots, {side})` | Légende graphite reliée à l’ancre. |
| `stepBadge(a, n)` | Pastille numérotée. |
| `cursorTo(a)` | Le curseur Éclat se pose près de l’ancre. |
| `focus(a)` | Assombrit légèrement le reste de l’écran (12 %), le temps de la phrase. |
| `cue(mot)` | Les marques suivantes du battement partent quand ce mot est prononcé (A4). Sans `cue`, elles s’étalent sur la phrase comme aujourd’hui. |
| `keepMarks()` | Demande de conserver les marques après la fin (la personne décide toujours). |

- Plafonds : 40 ancres et 60 marques d’annotation par réponse, en plus des limites existantes (2 000 marques, 2 s par instruction).
- Le worker ne voit jamais l’OCR ni l’arbre UI Automation : il ne reçoit que des rectangles et une précision. Le confinement de la PR #20 ne change pas.

### 6.2 Messages page ↔ application (ajouts à `DrawStageMessages`)

| Sens | Message | Contenu |
|---|---|---|
| App → page | `beginStream` (champ ajouté) | `annotation: {palette, reducedMotion, highContrast}` |
| Page → app | `anchorWanted` | `{id, text, role, near, within, nth, beat}` |
| App → page | `anchor` | `{id, rect?, precision, confidence, source}` ; `rect` absent si introuvable |
| App → page | `lineStarted` (champ ajouté) | `{k, duration}` : durée réelle de l’audio de la ligne, en secondes (A4) |
| Page → app | `cursorTo` | `{id}` : l’application appelle `PointAt` avec la cible de l’ancre |
| App → page | `anchorsMoved` | `{moves: [{id, rect}]}` : suivi des changements (A2) |
| App → page | `anchorsLost` | `{ids}` : la page estompe ces marques |
| App → page | `marks {visible: bool}` | masquer ou rétablir toutes les annotations (fenêtre cachée, défilement en cours) |
| Page → app | `annotations {count, keepAsked}` | à la fin, pour proposer Garder ou Enregistrer |

### 6.3 Résolution des ancres (Core, pur et testé)

Nouveau dossier `Core/Annotations/`.

- `ScreenElementsSnapshot` : pour une capture, les lignes et mots OCR (`ScreenTextLine`) et les contrôles UI Automation (`AccessibleElementCandidate` + bornes), tous dans les unités du canevas, avec l’identifiant de la fenêtre et l’heure.
- `AnnotationAnchors.Resolve(request, snapshot) → AnchorResult(PointingTarget?, Source, ElementKey)` :
  1. Contrôle UI Automation dont le nom correspond (rôle et conteneur pour départager, comme `AccessibleElementLocator`).
  2. Sinon texte OCR (`ScreenTextLocator`, puis `BoxFor` pour le mot exact).
  3. Sinon point de Claude recalé sur un contour net (6.6).
  4. Sinon `Zone` autour du point de Claude (rayon par défaut de `TargetPresentation`).
- À partir de la 0.13.2 (L1), les étapes 1 à 3 appellent `ElementLocator` plutôt que leur propre copie, pour garder une seule chaîne.
- L’instantané démarre à la capture de la question et tourne pendant que Claude réfléchit. Une ancre demandée avant la fin de l’OCR attend au plus 400 ms, puis devient une zone.

### 6.4 Synchronisation avec Estelle

**Par phrase (A1).** Mécanisme existant : les marques d’un battement s’étalent sur la durée de sa ligne (`lineStarted` → `lineEnded`). Claude écrit des battements courts (une phrase, 8 à 20 mots) pour l’annotation.

**Au mot (A4).** Pocket TTS rend un WAV entier par morceau, sans horodatage. L’application lit la durée exacte dans l’en-tête WAV et l’envoie avec `lineStarted`. La page place chaque `cue(mot)` à une position proportionnelle au nombre de syllabes estimées avant ce mot (pondération : voyelles françaises, pauses de ponctuation). Écart attendu : environ 200 à 300 ms, à mesurer sur des enregistrements réels d’Estelle.

Variante à mesurer avant d’être retenue : aligner les mots en passant le WAV d’Estelle dans le moteur Parakeet local, s’il fournit les horodatages des jetons. Coût CPU d’une transcription par phrase, à comparer au gain.

**Délais.** `SpeechQueue` prépare deux lignes à l’avance. La phrase d’attente (« Un instant, je vous le dessine. ») est remplacée par une phrase adaptée (« Je vous montre sur l’écran. ») quand la réponse est une annotation.

**Voix en échec.** Comportement existant de DrawStage : les marques restantes sont tracées d’un coup et la voix système lit le reste.

### 6.5 Suivi des changements d’écran (A2)

Chaque ancre garde : la fenêtre (`HWND`), sa position au moment de la capture, la clé de l’élément (identifiant d’exécution UI Automation, ou texte OCR + boîte), et une empreinte en niveaux de gris de 32 × 32 de sa zone.

| Événement | Détection | Réaction |
|---|---|---|
| Fenêtre déplacée ou redimensionnée | `SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE)` limité au processus de la fenêtre, hors contexte | Translation des marques avec la fenêtre, à l’image suivante. Redimensionnement : masquage, puis nouvel ancrage quand le mouvement s’arrête (300 ms). |
| Fenêtre minimisée, cachée ou passée derrière une autre | `EVENT_SYSTEM_MINIMIZESTART`, `EVENT_SYSTEM_FOREGROUND` (déjà écouté), test d’occlusion simple | `marks {visible: false}`, rétablies au retour |
| Défilement | molette (crochet souris existant), `EVENT_OBJECT_VALUECHANGE` des barres de défilement, `ScrollPattern` UI Automation | Marques à 30 % pendant le défilement, puis nouvel ancrage local (OCR de la fenêtre) 300 ms après l’arrêt. L’élément retrouvé : les marques glissent à leur nouvelle place en 180 ms. Hors de vue : elles s’estompent. |
| Contenu modifié (page rechargée, onglet changé, texte édité) | Vérification toutes les 500 ms de l’empreinte de chaque ancre visible, sur une petite capture qui exclut les fenêtres Pley | Empreinte très différente : nouvel ancrage. Échec : `anchorsLost`, fondu en 250 ms. |
| Changement d’écran ou de DPI | `WM_DISPLAYCHANGE`, `WM_DPICHANGED` | Effacement des annotations (cas rare, pas de reconstruction en A2). |

- Les vérifications tournent **seulement** tant que des annotations sont visibles. Aucune annotation : aucun crochet, aucune capture.
- Le nouvel ancrage n’appelle jamais Claude : il cherche le même élément dans l’OCR ou l’arbre de la fenêtre, sur le PC.
- Une annotation n’est jamais laissée au mauvais endroit : en cas de doute, elle disparaît.

### 6.6 Suivre une forme

- Sur une ancre de précision `Element` : contour du rectangle arrondi, ou contour détecté dans ce rectangle.
- Détection locale, pure et testée (`Core/Annotations/ShapeOutline.cs`) : capture en niveaux de gris (même décodage que `TeacherBoardPlacement`), gradient de Sobel, plus grand contour fermé, simplification de Douglas-Peucker à 1,5 px, lissage.
- Un tracé proposé par Claude (une courbe de graphique, une zone d’image) est recalé sur les bords nets à moins de 12 px. Si au moins 80 % des points se recalent, le tracé est `Element` `Medium`. Sinon il est dessiné en style zone (pointillés).
- Budget : 15 ms au p95 pour une zone de 400 × 300 px.

### 6.7 Effacer, garder, enregistrer

**Effacer**

- Échap : les annotations d’abord, puis la zone marquée au second appui (chaîne existante de `ScreenMarker.EscClearsTheMark`).
- Voix, reconnue sur le PC avant tout envoi : « efface », « efface les annotations », « enlève les traits » (extension de `DrawStageFrench`).
- Une nouvelle question efface, sauf si c’est une suite (« et cette colonne ? ») : les nouvelles marques s’ajoutent, comme `keep()` pour les dessins.
- Par défaut : fondu 8 s après la dernière phrase (réglage `annotations.fadeSeconds`, 0 = jamais).

**Garder**

- « Garde les annotations », bouton « Garder » de la petite barre, ou `keepMarks()` de Claude **et** confirmation de la personne.
- Une annotation gardée reste liée à sa fenêtre et la suit (A2). Elle disparaît quand la fenêtre se ferme, à Échap ou après 30 minutes.
- Rien n’est conservé après un redémarrage de PleyCompanion (choix de confidentialité pour la première version).

**La petite barre**

- Pastille graphite près du coin de la fenêtre annotée : « Garder », « Effacer », « Enregistrer dans les notes ». Elle seule reçoit la souris. Les annotations restent traversées par les clics.
- Elle s’affiche à la fin de l’explication, disparaît avec les annotations et n’apparaît jamais dans les captures.

**Enregistrer dans Pley Notes** (A3)

- « Enregistre l’explication », « garde ça en note » ou le bouton : `AnswerNotes.Current?.Keep(titre, texte)`.
- Titre : la question, raccourcie à 60 caractères.
- Texte (Markdown simple) :

```
Question : Explique-moi ce tableau
Application : Excel · Ventes T4
1er décembre 2026, 11 h 20

Ce tableau résume les ventes du trimestre.
La colonne Total est la plus importante.
Et ici, ce chiffre en rouge montre une baisse.

Éléments annotés
1. « Ventes du trimestre » (souligné)
2. « Total » (encadré)
3. « -12 % » (flèche, légende « baisse de 12 % »)
```

- Le nom de la fenêtre n’est inclus que s’il ne vient pas d’une application exclue ou d’une navigation privée (règles de la 0.13.2).
- **Image facultative** (après A3) : une capture recadrée de la zone annotée, tracés compris. Elle demande une pièce jointe dans Pley Notes, qui n’existe pas encore. À demander au propriétaire de Pley Notes. Jamais automatique : seulement sur demande explicite, car elle contient le contenu de l’écran.
- **Vidéo facultative** (plus tard) : `DrawingRecorder` sait déjà rejouer un dessin avec sa voix. Pour une annotation, l’écran lui-même ferait partie de la vidéo : même règle, seulement sur demande.

### 6.8 Routage des questions

| Question | Réponse |
|---|---|
| « Explique-moi ce tableau », « que veut dire cette page ? », « commente ce graphique », « montre-moi sur l’écran », question posée sur une zone marquée | **Annotation** (nouvelle intention `DrawStageFrench.AsksToExplainTheScreen`) |
| « Comment fonctionne un moteur ? », « dessine-moi… » | Dessin pédagogique (inchangé). Il peut contenir quelques ancres. |
| « Où est le bouton Exporter ? », « clique sur… » | Guidage `[POINT]` (inchangé) |
| « Pourquoi mon code plante ? » | Réponse en mots (inchangé). Une annotation de la ligne fautive pourra être proposée plus tard. |

Comme pour le dessin, Claude peut répondre `NONE` si l’annotation n’aide pas, et la question repart vers la réponse en mots, avant que quoi que ce soit ne soit dit. Réglage « Annoter l’écran pendant les explications » (activé par défaut), dans la section Dessins.

### 6.9 Confidentialité et sécurité

- OCR, UI Automation, suivi et contours restent sur le PC. Rien de nouveau ne quitte le PC : Claude reçoit déjà la capture, il ne reçoit pas l’OCR (option C).
- Champs mot de passe (`IsPassword`) : jamais d’ancre, jamais d’annotation, même demandée.
- Applications exclues et pause de l’écran (0.13.2, L5) : pas d’instantané, pas d’annotation.
- Fenêtres élevées (administrateur) : UI Automation ne les lit pas depuis un processus normal. L’OCR fonctionne sur la capture. Les annotations peuvent s’afficher par-dessus, sans interagir.
- Bureau sécurisé (UAC), écran de verrouillage : aucune annotation.
- Données de test : fenêtres de démonstration générées par la sonde, jamais des captures de l’écran de Pierre (dépôt public).

### 6.10 Budgets de performance

| Mesure | Budget | Méthode |
|---|---|---|
| Latence ajoutée avant la réponse de Claude | 0 ms (OCR et UI Automation en parallèle) | journal horodaté, sonde |
| Instantané OCR + UI Automation, écran 1920 × 1080 | ≤ 400 ms au p95 | sonde, fenêtres de démonstration |
| Résolution d’une ancre dans l’instantané | ≤ 5 ms au p95 | tests Core (chronométrés), sonde |
| Écart entre le début de l’audio d’une phrase et le début de sa première marque | ≤ 120 ms au p95 | sonde avec voix enregistrée |
| Écart d’un `cue` au mot (A4) | ≤ 300 ms au p95 | enregistrements Estelle annotés à la main |
| Fluidité du tracé | ≥ 58 images/s au p50, aucune image > 50 ms | traces WebView2 de la sonde |
| Thread UI de PleyCompanion pendant l’annotation | ≤ 4 ms de travail par image au p95 (budget du curseur) | compteur de cycles de la sonde du curseur |
| CPU, annotations immobiles affichées | ≤ 0,3 % d’un cœur (page sans demande d’images) | sonde |
| CPU, suivi actif (vérification 500 ms) | ≤ 1 % d’un cœur en moyenne | sonde |
| CPU et crochets sans annotation | 0 (aucun crochet installé) | sonde |
| Mémoire ajoutée | ≤ 30 Mo au-delà de la scène de dessin déjà chargée | sonde |
| Déplacement de fenêtre → marques recalées | ≤ 1 image (16 ms) de retard au p95 | sonde (`SetWindowPos` scripté) |
| Défilement → nouvel ancrage | ≤ 400 ms après l’arrêt au p95 | sonde (défilement scripté) |

Toutes les valeurs sont des cibles, pas des mesures. Elles sont vérifiées par la sonde de A1 et A2 sur le runner `windows-2025`, puis ressenties par Pierre sur son PC.

---

## 7. Découpage en versions

L’annotation peut avancer **en parallèle** des missions numérotées. Le numéro de version de chaque bêta est fixé par l’intégrateur, comme pour la beta.3.

### 7.1 Lots

| Lot | Contenu | Dépend de | Taille estimée |
|---|---|---|---|
| **A1 · Annotations ancrées** | Instantané OCR + UI Automation, `find` / `area` / `words`, souligner, surligner, encadrer, entourer, flèche, légende, numéro, `cursorTo`, synchronisation par phrase, précision honnête, effacement (Échap, voix, fondu, nouvelle question), DA graphite et violet, réduction des animations et contraste élevé, routage `AsksToExplainTheScreen`, sonde et banc (dont la variante C-bis). Aucun suivi : au moindre changement de fenêtre, les annotations disparaissent. | `0.13.0-beta.3` fusionnée | 4 à 5 jours |
| **A2 · Suivi de l’écran** | Déplacement et redimensionnement de fenêtre, minimisation, occlusion, défilement, contenu modifié, nouvel ancrage local | A1 ; capture WGC de la 0.13.2 (L4) conseillée | 3 à 4 jours |
| **A3 · Garder et Pley Notes** | Barre Garder / Effacer / Enregistrer, annotations gardées liées à la fenêtre, export texte vers Pley Notes, commandes vocales | A1 (A2 pour garder pendant les mouvements) | 2 jours |
| **A4 · Synchronisation fine et formes** | `cue` au mot sur la durée du WAV, mesure de l’alignement par Parakeet, `trace` (contours), recalage des tracés de Claude, `focus`, image jointe dans la note si Pley Notes l’accepte | A1 à A3 | 3 à 4 jours |

### 7.2 Ordre proposé

1. Publier la `0.13.0-beta.3` (aucun lien avec cette étude).
2. A1 en bêta, en parallèle du démarrage de la 0.13.2. Pierre teste sur le canal Bêta.
3. A2 après la L4 de la 0.13.2 (WGC), A3 en parallèle de A2 (fichiers distincts).
4. A4 en dernier, quand les retours de Pierre sur le rythme sont connus.

### 7.3 Fichiers par lot (propriété proposée)

| Lot | Fichiers créés | Fichiers modifiés (partagés) |
|---|---|---|
| A1 | `Core/Annotations/ScreenElementsSnapshot.cs`, `AnnotationAnchors.cs`, `AnnotationPrompt.cs`, `Windows/Annotations/ScreenElementsReader.cs` (UIA + OCR), `Assets/DrawStage/annotate.js`, `samples/annotation-*.js`, `windows/docs/annotation.md`, tests `tests/OpenClicky.Core.Tests/Annotations/*` | `stage-worker.js`, `stage.js`, `DrawStageMessages.cs`, `DrawStageController.cs`, `DrawingAnswer.cs`, `DrawStageFrench.cs`, `CompanionManager.DrawStage.cs`, `Theme/PleyPremium.xaml` (nouvelles clés), `drawstage-probe.mjs`, `windows-release.yml` (une étape de sonde) |
| A2 | `Windows/Annotations/AnnotationTracker.cs`, `Core/Annotations/AnchorTracking.cs` (décisions pures) | `DrawStageWindow.cs` |
| A3 | `Windows/Annotations/AnnotationBar.cs`, `Core/Annotations/AnnotationNote.cs` | `DrawStageFrench.cs` (commandes vocales) |
| A4 | `Core/Annotations/CueTiming.cs`, `ShapeOutline.cs` | `DrawingAnswer.cs`, `stage.js` |

- Les fichiers du pointage (`Core/Pointing/**`) ne sont **pas** modifiés par l’annotation : ils appartiennent à la 0.13.2. A1 utilise `ScreenTextLocator` et `AccessibleElementLocator` tels quels, puis `ElementLocator` quand il existe.
- Le mode « accompagnement » du curseur (5.3) demande un booléen facultatif à côté de `PointAt`. À ajouter par la mission annotation, avec l’accord du propriétaire du curseur, sans changer le comportement par défaut.
- `AppComposition.cs` et les paramètres restent au fil qui les possède. L’annotation lui demande une ligne d’enregistrement et un interrupteur.

---

## 8. Critères d’acceptation

### 8.1 Tests automatiques (Core, xUnit)

- Résolution : UI Automation avant OCR, départage par rôle et conteneur, mot exact par `BoxFor`, repli en zone, introuvable.
- Précision : un soulignement sans boîte devient une zone ; une ancre `Low` ne produit jamais de cadre net.
- Champs mot de passe et applications exclues : aucune ancre.
- Suivi (A2) : décisions pures (déplacer, masquer, réancrer, perdre) à partir d’instantanés avant et après.
- Synchronisation (A4) : position d’un `cue` selon la durée et le texte, ponctuation et nombres.
- Note (A3) : format du texte, titre raccourci, nom d’application masqué si exclue.

### 8.2 Sonde de la page (Playwright, Linux)

- `drawstage-probe.mjs` étendu : programmes d’annotation d’exemple, ancres simulées, rendu de chaque marque, style zone, réduction des animations, contraste élevé. Les 15 tentatives d’évasion existantes restent au vert.

### 8.3 Sonde Windows (`--pley-smoke-annotate <dossier>`, runner `windows-2025`)

- Une fenêtre de démonstration WPF générée (tableau, boutons, texte) ; programme écrit à l’avance, **aucun appel à un modèle** ni à un service payant.
- Rectangle de chaque marque comparé aux bornes UI Automation : recouvrement ≥ 0,9 pour `Element`.
- Mesures de la section 6.10 dans `metrics.json`, échec si un budget est dépassé.
- (A2) Fenêtre déplacée, défilée, modifiée : marques suivies, réancrées ou estompées comme prévu.
- Captures à 100, 125, 150 et 200 % et démonstrations animées, dans un artefact `windows-x64-annotation`.

### 8.4 Vérifications manuelles pour Pierre (Windows 11, après A1)

1. Ouvrir une page web avec un tableau. Demander « Explique-moi ce tableau ». Les tracés apparaissent pendant les phrases d’Estelle, sur les bons éléments.
2. Vérifier qu’un élément non trouvé n’est pas souligné au hasard (zone pointillée ou rien).
3. Le curseur Éclat se pose à côté des tracés, sans s’agiter.
4. Échap efface. « Efface les annotations » efface. Sans rien faire, elles s’estompent après quelques secondes.
5. Pendant l’annotation, cliquer dans la page : le clic passe.
6. Avec « Réduire les animations », les tracés apparaissent sans animation.
7. (A2) Déplacer la fenêtre, puis défiler : les annotations suivent ou disparaissent proprement.
8. (A3) « Enregistre l’explication » : une note apparaît avec les phrases et les éléments annotés.

---

## 9. Risques

| Risque | Effet | Parade |
|---|---|---|
| Claude choisit le mauvais élément (bonne précision, mauvais sens) | Un tracé net sur le mauvais mot | Texte visible exigé dans `find`, départage par rôle et conteneur, ambiguïté non résolue → zone. Correction à la voix (« non, l’autre ») à étudier en A3. |
| Applications sans accessibilité ni texte (jeux, bureau à distance, canevas) | Peu d’ancres précises | Style zone assumé. Le dessin reste utile, il n’affiche pas de fausse précision. |
| Chrome et Edge activent leur arbre d’accessibilité à la première requête UI Automation | Pic CPU dans le navigateur à la première annotation | Mesurer dans la sonde. Limiter le parcours à la fenêtre au premier plan et à 600 éléments (plafond existant). |
| Latence d’Estelle par phrase sur le PC de Pierre | Pauses entre les battements | Préparation de deux lignes à l’avance (existant). Phrases courtes. Mesure réelle avant A4. |
| Synchronisation au mot imprécise | Un tracé en avance ou en retard | Mesure avant de livrer A4. Repli par phrase si l’écart dépasse 300 ms. |
| Bordure jaune de Windows.Graphics.Capture | Cadre visible pendant le suivi | Petites captures GDI pour les empreintes tant que WGC sans bordure n’est pas confirmé (même règle que la 0.13.2). |
| Fichiers de DrawStage partagés avec Draw & Explain | Conflits | A1 démarre après la fusion de la beta.3. Aucune autre mission ne touche DrawStage ensuite, sauf accord. |
| Mémoire de WebView2 | Plus élevée qu’un rendu natif | Déjà chargée pour les dessins. Mesure dans la sonde. Option D gardée en réserve. |

## 10. Questions ouvertes pour Pierre (valeur par défaut si pas de réponse)

1. **Vidéo de référence** : que montre le passage de 0:33 à 0:42 ? Par défaut : l’étude suit la description écrite par Pierre.
2. **Durée de vie** : fondu 8 s après la fin de l’explication, avec « Garder » pour conserver. Autre choix possible : conserver jusqu’à Échap.
3. **Déclenchement** : automatique quand Claude juge l’annotation utile pour une question sur l’écran (réglage activé par défaut), ou seulement sur demande explicite (« montre-moi sur l’écran »). Par défaut : automatique.
4. **Image dans la note** : texte seul en A3, image jointe plus tard si Pley Notes accepte les pièces jointes. Par défaut : texte seul.
5. **Version** : A1 en bêta juste après la beta.3, en parallèle de la 0.13.2. Par défaut : numéro choisi par l’intégrateur.

## 11. Sources

- Code lu sur la branche d’intégration `claude/project-thread-6zo4d3` (PR #21), commit `71c3ea0`, le 1er décembre 2026 : `Core/Plugins/DrawStage/*`, `Core/Plugins/Teacher/*`, `Core/Pointing/*` (dont `PointingTarget.cs`, `PointingConfidence.cs`, `TargetPresentation.cs`, `ScreenTextLocator.cs`, `AccessibleElementLocator.cs`, `ScreenElementGrounder.cs`, `WindowControlLocator.cs`), `Core/Speech/SpeechQueue.cs`, `AnswerVoicePlayer.cs`, `PocketVoice.cs`, `Core/Companion/ScreenMarker.cs`, `OverlayModel.cs`, `CompanionManager.AskLane.cs`, `CompanionManager.DrawStage.cs`, `Core/Platform/IScreenTextRecognizer.cs`, `IFocusedElementReader.cs`, `Windows/Platform/ScreenTextRecognizer.cs`, `UiaSupport.cs`, `MonitorFrameCapture.cs`, `Windows/Theme/PleyPremium.xaml`, `Assets/DrawStage/stage.js`.
- Documentation : [docs/draw-stage.md](../draw-stage.md), `windows/docs/draw-explain.md` (PR #20), `windows/docs/pley-notes.md` (PR #21), `windows/docs/pley-cursor.md` (PR #17), [windows/docs/natural-voice-investigation.md](../../windows/docs/natural-voice-investigation.md), [études écran](comprehension-ecran.md) et [curseur](curseur-anime.md), spécification de la mission 0.13.2 (notes du projet).
- Vidéo : `https://www.youtube.com/watch?v=s7HZ9EUX79A` et son oEmbed, consultés le 1er décembre 2026. Titre, chaîne, date et description seulement ; images et son non consultés (voir 1.3).
- Aucune mesure n’a été faite pendant cette étude. Toutes les latences et tous les budgets sont des estimations ou des cibles, à vérifier par la sonde.
