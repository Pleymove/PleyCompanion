# Curseur animé Éclat · 0.13.0

Dossier de la version 0.13.0 : ce qui est livré, comment c’est construit, comment c’est mesuré et ce qui reste à vérifier sur un vrai PC. La direction artistique et les choix viennent de l’[étude du curseur](../../docs/etudes/curseur-anime.md).

**0.13.0-beta.2 (refonte).** Pierre n’a pas validé le rendu de la beta.1. La beta.2 reprend la maquette animée présentée dans le projet comme référence : sa flèche (polygone `(0,0) (19,8.5) (9.8,9.8) (8.5,19)` aux angles arrondis de 2,4 DIP), son dégradé `#D6C4FF` → `#8E6BF2`, son contour graphite 1,5 px, son liseré blanc fin, son étincelle, sa bulle et sa trajectoire (Bézier quadratique, hauteur min(d × 0,2 ; 80), durée d / 800 bornée à 0,6–1,4 s). Ce que la beta.1 faisait autrement et qui est retiré : une flèche symétrique tournée de −35°, un liseré blanc épais, une lueur forte, les décalages hérités du triangle (la pointe ne touchait pas la cible), un rebond à 1,18 avec oscillation, une bulle qui rebondissait avec un halo, cinq échos de la flèche en guise de traînée, et une onde de clic sur un simple point comme si la cible était certaine.

## Ce qui change

| Partie | Fichier | Rôle |
|---|---|---|
| Apparence par défaut et migration | `Core/Pointing/PointerLookDefaults.cs` | Nouveau profil : `violet` + `eclat`. Profil existant (décision de Pierre du 1er décembre) : l’apparence d’origine, le triangle rouge enregistré ou par défaut, passe à l’Éclat violet ; toute autre apparence est écrite telle quelle. Décidé une fois (marqueur `pointer.lookDecided`), puis plus jamais modifié. Les profils marqués `pointer.lookMigrated` par la beta.1 sont décidés à nouveau. |
| Contrat de pointage | `Core/Pointing/PointingTarget.cs` | `PointingTarget` (emplacement, écran, libellé, rectangle, confiance, rayon de zone) et `PointingPrecision` : `Point`, `Element` ou `Zone`. Seule entrée entre ce qui trouve une cible (balise [POINT], compréhension de l’écran, Draw & Explain, visites guidées) et le curseur. |
| Chorégraphie | `Core/Pointing/CursorChoreography.cs` | Durées et courbes (ligne de vol, étirement, arrivée posée, respiration, halo lissé, orbite, secousse amortie, onde, tracé du contour, zone) et la variante `Reduced`. Aucune courbe ne dépasse sa valeur finale. |
| Rendu de la cible | `Core/Pointing/TargetPresentation.cs` | `Point` (anneau), `Frame` (contour), `Zone` (pointillés) ou `NotFound`, selon la précision du `PointingTarget`. |
| Textes | `Core/Companion/OverlayTexts.cs` | Textes français du curseur, une clé stable par texte. |
| Modèle | `Core/Companion/OverlayModel.cs` | `PointAt(PointingTarget)`, `TargetBounds`, `TargetConfidence`, `TargetZoneRadius`, `ShowTargetNotFound()`, `ReduceMotion`, `HighContrast`. Les appels `PointAt(point, écran, libellé)` et `PointAt(…, rectangle, confiance)` restent valables. |
| Dessin de l’Éclat | `Windows/Overlay/PleyCursorView.cs` | Flèche de la maquette (19 DIP), dégradé, contour graphite 1,5 px, liseré blanc 0,9 px à 35 %, lueur légère, étincelle, halo, orbite, pastille ambre. La pointe est l’origine : elle touche la cible. |
| Ligne de vol | `Windows/Overlay/CursorTrail.cs` | Une ligne qui suit les 0,14 dernières secondes du trajet depuis l’encoche, 2,2 px sur un trait doux de 6 px, en dégradé jusqu’à la transparence. |
| Cible | `Windows/Overlay/TargetHighlight.cs` | Contour arrondi tracé en 0,45 s depuis le point le plus proche de la pointe, puis un fond léger ; zone en pointillés qui tourne lentement (9 s) ; petit anneau au point ; onde à deux anneaux pour un clic démontré. |
| Overlay | `Windows/Overlay/OverlayWindow.cs` | États, bulles graphite, introuvable, mouvement réduit, contraste élevé, Narrateur, arrêt de la boucle au repos. |
| Jetons | `Windows/Theme/PleyCursorPalette.cs`, `Theme/PleyPremium.xaml` | `Pley.Cursor.*` et `Pley.Bubble.*`, ajoutés sans modifier les clés existantes. |
| Interface de rendu | `Windows/Overlay/ICursorRenderer.cs` | Point d’entrée pour un futur rendu Windows.UI.Composition (mission « Curseur Pley 2 »). |
| Sonde | `Windows/Overlay/CursorProbe.cs`, `scripts/compare-cursor.ps1`, `scripts/cursor-demos.py` | Captures, démonstrations animées et mesures avant/après, budgets. |

## États

| État | Éclat | Formes héritées | Réduire les animations |
|---|---|---|---|
| Suivi | suit la souris, pointe 22 × 18 DIP en bas à droite de la souris | inchangé | identique |
| Repos | une respiration (± 3 %, 2,8 s) et un scintillement de l’étincelle 1,5 s après l’arrêt de la souris, puis immobile | inchangé | immobile |
| Écoute | halo de deux anneaux autour de la flèche, rayon 12 → 22 et opacité 0,25 → 0,6 selon le micro, lissé sur 90 ms | barres | halo fixe |
| Réflexion | deux points en orbite (1,2 s) | spinner | trois points allumés tour à tour |
| Réponse | lueur qui respire à 1 Hz, légende en bulle graphite | inchangé | lueur fixe |
| Vol | Bézier de la maquette, orientation selon la tangente, étirement 6 %, ligne de vol | arc et gonflement × 1,3 | fondu de 120 ms puis apparition sur la cible |
| Arrivée | 1,07 → 1 en 0,32 s, sans dépasser | comme avant | sans effet |
| Élément (`Element`) | contour tracé autour du rectangle, 70 % en confiance moyenne, bulle | cadre | contour affiché d’un coup |
| Position estimée (`Zone`) | zone en pointillés (rayon donné, 22 à 90 DIP), « Je pense que c’est ici », jamais de contour ni d’onde | anneau | zone fixe |
| Point (`Point`) | petit anneau sous la pointe, bulle | onde d’origine | anneau fixe |
| Clic démonstratif | double onde violette | onde d’origine | une onde qui ne grandit pas |
| Introuvable | secousse ± 4 px amortie (2 allers-retours, 0,45 s), pastille ambre, « Je ne le trouve pas » | secousse et bulle | pastille et bulle seules |

L’« élément » et la « position estimée » ne se produisent pas encore en usage réel : toutes les réponses actuelles donnent un point. Le rectangle, la confiance et le rayon seront fournis par la compréhension de l’écran (0.13.2) et Draw & Explain, à travers `PointingTarget`. La sonde, les tests Core et la démonstration les montrent avec des valeurs de test.

Contraste élevé : remplissage `SystemColors.Highlight`, contour `SystemColors.WindowText`, bulles aux couleurs système, ni lueur ni traînée. Le changement est suivi en direct.

## Choix de performance

- **La boucle s’arrête.** L’overlay se désabonne de `CompositionTarget.Rendering` quand il suit une souris immobile depuis 0,5 s, sans état vocal, sans bulle ni animation en cours (et après la respiration de l’Éclat). Un minuteur de 100 ms qui lit la position de la souris, un changement du modèle ou un changement d’apparence la relance. Le niveau du micro seul ne la relance pas : pendant l’écoute, elle tourne déjà.
- **Pas de scintillement périodique au repos.** L’étude prévoyait une étincelle toutes les 6 à 9 s. Chaque scintillement relance la boucle et redessine la fenêtre transparente ; elle scintille donc une seule fois, à chaque arrêt de la souris (au plus toutes les 7 s), pour tenir le budget de 0,2 % au repos.
- **La ligne de vol reste légère.** Deux tracés et un dégradé, sans effet ; la géométrie est relative à la pointe, donc suivre la fenêtre ne coûte qu’un placement.
- **Limite connue.** L’îlot et l’orbe restent abonnés à `CompositionTarget.Rendering` en permanence ; l’application entière ne descend donc pas encore à zéro au repos. La sonde mesure l’overlay seul. La refonte de l’encoche (0.13.1) pourra appliquer la même règle.
- **Limite connue.** La fenêtre de l’overlay est une zone de 680 × 320 DIP autour du curseur. Un cadre plus grand ou loin du curseur serait coupé ; à revoir en 0.13.2 quand de vrais rectangles arriveront.

## Mesures

La sonde `--pley-smoke-cursor <dossier>` crée seulement un `OverlayModel` et ses fenêtres, dans un profil jetable. La CI compile le même fichier dans la 0.12.10 et dans la 0.13.0, puis `scripts/compare-cursor.ps1` écrit `comparison.md` et échoue si un budget est dépassé :

| Mesure | Budget |
|---|---|
| CPU du curseur au repos : processus souris immobile depuis 6 s, curseur visible, moins le même processus sans fenêtre de curseur (p50) | ≤ 0,2 % d’un cœur, boucle arrêtée |
| CPU, souris en mouvement continu (`SetCursorPos` ~60 Hz, p50) | ≤ 0.12.10 + 10 % (+ 0,5 point de bruit) |
| Travail CPU du thread UI par image pendant 50 vols (p95, compteur de cycles du thread entre deux images) | ≤ 4 ms |
| Tas managé après 50 vols (après 12 vols de chauffe non mesurés, qui remplissent les caches du premier usage) | ≤ +1 Mo |
| Mémoire privée sur les 25 derniers vols (une fuite s’y voit, les coûts uniques tombent dans les 25 premiers) | ≤ +10 Mo |
| Mémoire privée après 50 vols | ≤ +20 Mo |
| Départ du vol après `PointAt` | ≤ 1 image (le vol est armé dans l’appel) |

Le CPU est lu avec les compteurs de cycles de Windows (`QueryProcessCycleTime`, `QueryThreadCycleTime`), étalonnés au début de la sonde : `TotalProcessorTime` n’avance que par pas de 15,6 ms, trop gros pour mesurer 0,2 %. Le processus garde un fond d’activité qui n’est pas le curseur (environnement .NET, minuteries) : la sonde le mesure fenêtres du curseur fermées et le soustrait. Les deux valeurs brutes restent dans `metrics.json`. Le temps « mur » d’une image ne convient pas non plus : sur le runner, il vaut environ 16 ms (p50) pour les deux versions, car il comprend l’attente de la présentation de la fenêtre.

Les budgets de mémoire sont des plafonds fixes, pas la croissance de la 0.12.10 plus une marge : sur le même runner, la 0.12.10 gagnait de +3 à +8 Mo selon les runs, ce qui faisait échouer des PR qui ne touchent pas au curseur. La mémoire privée bouge encore d’environ 6 Mo d’elle-même (0.12.10 : −0,46 Mo sur les 25 premiers vols, +5,96 Mo sur les 25 derniers), d’où la marge de 10 Mo ; le tas managé, lui, est stable à 0,1 Mo près et garde le plafond serré. Les valeurs de la 0.12.10 restent dans le tableau, pour information.

L’étude mesurait le repos « souris immobile depuis 2 s ». La 0.13.0 mesure après 6 s, une fois la respiration de l’Éclat terminée (environ 4,3 s après l’arrêt de la souris).

Les chiffres réels de chaque run sont dans l’artefact Actions `windows-x64-cursor` (`before/metrics.json`, `after/metrics.json`, `comparison.md`) et dans le résumé du run.

## Captures

L’artefact `windows-x64-cursor` contient, pour chaque état, la zone de l’overlay rendue par WPF à 96, 120, 144 et 192 DPI sur fond graphite, et à 96 DPI sur fond clair :

- `before/` : 0.12.10 (triangle rouge, bulles rouges, textes anglais) ;
- `after/` : 0.13.0 avec l’Éclat violet, puis `triangle-*` (forme héritée, bulles graphite), `contrast-*` (contraste élevé simulé dans l’overlay avec les couleurs système du runner) et `reduced-*` (mouvement réduit).

## Démonstrations animées (à partir de la beta.2)

La sonde enregistre aussi chaque scénario (`demos/<scénario>/`) : les vraies images de l’overlay rendues par WPF à 192 DPI, au plus une toutes les 30 ms, avec l’heure, la place de la zone de l’overlay et celle de la souris. `demos/scene.json` décrit un faux bureau (une fenêtre « Messagerie » avec un bouton « Envoyer », un trombone et une pièce jointe). `scripts/cursor-demos.py` dessine ce bureau, y pose chaque image et la flèche de la souris, puis écrit un MP4 (30 images/s), un GIF et une planche de six moments. Seul le bureau est simulé.

Scénarios : `suivi`, `voix`, `pointage-element`, `pointage-zone`, `pointage-point`, `clic`, `introuvable`, `mouvement-reduit` (ceux que la 0.12.10 ne connaît pas sont absents de `before/`). Artefact `windows-x64-cursor-demos` ; les images brutes restent cinq jours dans `windows-x64-cursor-frames`. La sonde mesure aussi la régularité des images pendant les vols (`frameIntervalP95Ms`, `longFramesPercent` : part des images arrivées plus de 25 ms après la précédente), à titre d’information : le runner n’a pas de vrai GPU.

## Vérifications manuelles (Windows 11)

1. Installation neuve : l’Éclat violet apparaît avec « Bonjour, je suis Pley. ».
2. Mise à jour depuis la 0.12.10 ou la beta.1 avec le triangle rouge d’origine : l’Éclat violet apparaît. Avec une autre apparence choisie : elle est conservée. Choisir ensuite le triangle rouge dans Paramètres › Assistant › Forme du curseur, redémarrer : il reste.
3. Demander « où est le bouton Envoyer ? » : vol calme, ligne fine, pointe exactement sur la cible, petit anneau, bulle en français, aucun rebond.
4. Parler, attendre, écouter : halo, orbite, lueur qui respire.
5. Activer « Réduire les animations » et refaire le point 3 : fondu, pas de vol.
6. Activer le contraste élevé de Windows : couleurs système, sur fond clair et sombre.
7. Souris immobile quelques secondes : PleyCompanion proche de 0 % dans le Gestionnaire des tâches (l’îlot peut encore consommer un peu).
8. Avec le Narrateur : les bulles sont lues.
9. Si possible, deux écrans de mise à l’échelle différente.
