# Curseur animé Éclat · 0.13.0

Dossier de la version 0.13.0 : ce qui est livré, comment c’est construit, comment c’est mesuré et ce qui reste à vérifier sur un vrai PC. La direction artistique et les choix viennent de l’[étude du curseur](../../docs/etudes/curseur-anime.md).

## Ce qui change

| Partie | Fichier | Rôle |
|---|---|---|
| Apparence par défaut et migration | `Core/Pointing/PointerLookDefaults.cs` | Nouveau profil : `violet` + `eclat`. Profil existant : apparence écrite une fois (`red` + `triangle` si rien n’était choisi), jamais un choix existant. Marqueur `pointer.lookMigrated`. |
| Chorégraphie | `Core/Pointing/CursorChoreography.cs` | Durées et courbes (traînée, étirement, rebond, respiration, halo, orbite, secousse, onde, cadre) et la variante `Reduced`. |
| Rendu de la cible | `Core/Pointing/TargetPresentation.cs` | Onde, cadre, anneau de recherche ou introuvable, selon `TargetBounds` et `TargetConfidence`. |
| Textes | `Core/Companion/OverlayTexts.cs` | Textes français du curseur, une clé stable par texte. |
| Modèle | `Core/Companion/OverlayModel.cs` | `TargetBounds`, `TargetConfidence`, `ShowTargetNotFound()`, `ReduceMotion`, `HighContrast`. L’appel `PointAt(point, écran, libellé)` est inchangé. |
| Dessin de l’Éclat | `Windows/Overlay/PleyCursorView.cs` | Flèche à encoche 22 DIP, dégradé, contour graphite 1,5 px, liseré blanc 35 %, lueur, étincelle, halo, orbite, pastille ambre. |
| Traînée | `Windows/Overlay/CursorTrail.cs` | Cinq échos d’un bitmap figé, 40 ms d’écart, opacité 0,35 → 0,05. |
| Cible | `Windows/Overlay/TargetHighlight.cs` | Cadre tracé en 250 ms, anneau pointillé qui tourne, onde à deux anneaux. |
| Overlay | `Windows/Overlay/OverlayWindow.cs` | États, bulles graphite, introuvable, mouvement réduit, contraste élevé, Narrateur, arrêt de la boucle au repos. |
| Jetons | `Windows/Theme/PleyCursorPalette.cs`, `Theme/PleyPremium.xaml` | `Pley.Cursor.*` et `Pley.Bubble.*`, ajoutés sans modifier les clés existantes. |
| Interface de rendu | `Windows/Overlay/ICursorRenderer.cs` | Point d’entrée pour un futur rendu Windows.UI.Composition (mission « Curseur Pley 2 »). |
| Sonde | `Windows/Overlay/CursorProbe.cs`, `scripts/compare-cursor.ps1` | Captures et mesures avant/après, budgets. |

## États

| État | Éclat | Formes héritées | Réduire les animations |
|---|---|---|---|
| Suivi | suit la souris (ressort inchangé) | inchangé | identique |
| Repos | une respiration (1,00 → 1,04, 2,8 s) et un scintillement de l’étincelle 1,5 s après l’arrêt de la souris, puis immobile | inchangé | immobile |
| Écoute | halo autour de la flèche, rayon 12 → 22 et opacité 0,25 → 0,6 selon le micro | barres | halo fixe |
| Réflexion | deux points en orbite (1,1 s), flèche à 80 % | spinner | trois points allumés tour à tour |
| Réponse | lueur qui pulse à 1,2 Hz, légende en bulle graphite | inchangé | lueur fixe |
| Vol | arc de Bézier conservé, étirement 1,12, traînée | arc et gonflement × 1,3 | fondu de 120 ms puis apparition sur la cible |
| Arrivée | rebond 1,18 → 1 (0,35 s), onde violette | sans onde, comme avant | sans rebond, onde fixe |
| Cadre (confiance haute ou moyenne avec rectangle) | cadre lumineux, 70 % en confiance moyenne | cadre | cadre fixe |
| Recherche (confiance basse) | anneau pointillé, « Je pense que c’est ici », pas d’onde de clic | anneau | anneau fixe |
| Clic démonstratif | double onde violette | onde d’origine | une onde qui ne grandit pas |
| Introuvable | secousse ± 5 px, pastille ambre, « Je ne le trouve pas » | secousse et bulle | pastille et bulle seules |

Le « cadre » et la « recherche » ne se produisent pas encore en usage réel : `TargetBounds` et `TargetConfidence` seront fournis par la compréhension de l’écran (0.13.2). La sonde, les tests Core et la démonstration les montrent avec des valeurs de test.

Contraste élevé : remplissage `SystemColors.Highlight`, contour `SystemColors.WindowText`, bulles aux couleurs système, ni lueur ni traînée. Le changement est suivi en direct.

## Choix de performance

- **La boucle s’arrête.** L’overlay se désabonne de `CompositionTarget.Rendering` quand il suit une souris immobile depuis 0,5 s, sans état vocal, sans bulle ni animation en cours (et après la respiration de l’Éclat). Un minuteur de 100 ms qui lit la position de la souris, un changement du modèle ou un changement d’apparence la relance. Le niveau du micro seul ne la relance pas : pendant l’écoute, elle tourne déjà.
- **Pas de scintillement périodique au repos.** L’étude prévoyait une étincelle toutes les 6 à 9 s. Chaque scintillement relance la boucle et redessine la fenêtre transparente ; elle scintille donc une seule fois, à chaque arrêt de la souris (au plus toutes les 7 s), pour tenir le budget de 0,2 % au repos.
- **La traînée ne calcule rien par image.** Le bitmap de la flèche est rendu une fois (`RenderTargetBitmap` gelé) à l’échelle de l’écran, puis placé cinq fois.
- **Limite connue.** L’îlot et l’orbe restent abonnés à `CompositionTarget.Rendering` en permanence ; l’application entière ne descend donc pas encore à zéro au repos. La sonde mesure l’overlay seul. La refonte de l’encoche (0.13.1) pourra appliquer la même règle.
- **Limite connue.** La fenêtre de l’overlay est une zone de 680 × 320 DIP autour du curseur. Un cadre plus grand ou loin du curseur serait coupé ; à revoir en 0.13.2 quand de vrais rectangles arriveront.

## Mesures

La sonde `--pley-smoke-cursor <dossier>` crée seulement un `OverlayModel` et ses fenêtres, dans un profil jetable. La CI compile le même fichier dans la 0.12.10 et dans la 0.13.0, puis `scripts/compare-cursor.ps1` écrit `comparison.md` et échoue si un budget est dépassé :

| Mesure | Budget |
|---|---|
| CPU du curseur au repos : processus souris immobile depuis 6 s, curseur visible, moins le même processus sans fenêtre de curseur (p50) | ≤ 0,2 % d’un cœur, boucle arrêtée |
| CPU, souris en mouvement continu (`SetCursorPos` ~60 Hz, p50) | ≤ 0.12.10 + 10 % (+ 0,5 point de bruit) |
| Travail CPU du thread UI par image pendant 50 vols (p95, compteur de cycles du thread entre deux images) | ≤ 4 ms |
| Mémoire privée après 50 vols | ≤ croissance de la 0.12.10 + 5 Mo |
| Départ du vol après `PointAt` | ≤ 1 image (le vol est armé dans l’appel) |

Le CPU est lu avec les compteurs de cycles de Windows (`QueryProcessCycleTime`, `QueryThreadCycleTime`), étalonnés au début de la sonde : `TotalProcessorTime` n’avance que par pas de 15,6 ms, trop gros pour mesurer 0,2 %. Le processus garde un fond d’activité qui n’est pas le curseur (environnement .NET, minuteries) : la sonde le mesure fenêtres du curseur fermées et le soustrait. Les deux valeurs brutes restent dans `metrics.json`. Le temps « mur » d’une image ne convient pas non plus : sur le runner, il vaut environ 16 ms (p50) pour les deux versions, car il comprend l’attente de la présentation de la fenêtre.

L’étude mesurait le repos « souris immobile depuis 2 s ». La 0.13.0 mesure après 6 s, une fois la respiration de l’Éclat terminée (environ 4,3 s après l’arrêt de la souris).

Les chiffres réels de chaque run sont dans l’artefact Actions `windows-x64-cursor` (`before/metrics.json`, `after/metrics.json`, `comparison.md`) et dans le résumé du run.

## Captures

L’artefact `windows-x64-cursor` contient, pour chaque état, la zone de l’overlay rendue par WPF à 96, 120, 144 et 192 DPI sur fond graphite, et à 96 DPI sur fond clair :

- `before/` : 0.12.10 (triangle rouge, bulles rouges, textes anglais) ;
- `after/` : 0.13.0 avec l’Éclat violet, puis `triangle-*` (forme héritée, bulles graphite), `contrast-*` (contraste élevé simulé dans l’overlay avec les couleurs système du runner) et `reduced-*` (mouvement réduit).

## Vérifications manuelles (Windows 11)

1. Installation neuve : l’Éclat violet apparaît avec « Bonjour, je suis Pley. ».
2. Mise à jour depuis la 0.12.10 : l’apparence ne change pas. Choisir ensuite « Éclat » dans Paramètres › Assistant › Forme du curseur (l’aperçu change).
3. Demander « où est le bouton Envoyer ? » : vol, traînée, onde, bulle en français.
4. Parler, attendre, écouter : halo, orbite, lueur qui pulse.
5. Activer « Réduire les animations » et refaire le point 3 : fondu, pas de vol.
6. Activer le contraste élevé de Windows : couleurs système, sur fond clair et sombre.
7. Souris immobile quelques secondes : PleyCompanion proche de 0 % dans le Gestionnaire des tâches (l’îlot peut encore consommer un peu).
8. Avec le Narrateur : les bulles sont lues.
9. Si possible, deux écrans de mise à l’échelle différente.
