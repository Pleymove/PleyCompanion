# Encoche premium · 0.13.1

Dossier de la refonte de l’encoche (l’îlot en haut de chaque écran, `Windows/Island/`, « island » dans le code) : ce qui change, comment c’est construit, comment c’est mesuré et ce qui reste à vérifier sur un vrai PC. Ni numéro de version ni publication dans cette mission : elle sera intégrée dans une bêta.

Les quatre recommandations de la spécification de mission sont appliquées :

1. **Graphite par défaut, avec migration.** Nouveau style `Graphite` (surface `#17161E`, liseré `#302C3C`). Nouveau profil : Graphite. Profil existant : le style Noir hérité, enregistré ou par défaut, passe au Graphite une seule fois (marqueur `pley.island.style.graphiteOnce`) ; Verre et Fondu sont conservés et prennent une teinte graphite. Le style Noir reste disponible.
2. **Plus d’aperçu « click to open ».** Le survol ne fait plus apparaître de bande ni de texte en anglais. L’état `Peek` existe toujours dans Core, mais il a la taille de la poignée : avec « S’ouvre quand le pointeur s’y pose » désactivé, la poignée s’éclaire (52 DIP) et un clic ouvre l’encoche. L’option « When you hover it » quitte les paramètres ; la préférence reste lisible.
3. **Pastille d’état** de 6 DIP sur la poignée fermée : violette quand le résultat d’un agent attend (ouvrir le panneau la fait disparaître), ambre quand quelque chose demande Pierre (moteur de dictée bloqué). Rien sinon.
4. **Ombre portée** (opacité 0,35, flou 18, décalage 4) sous l’encoche ouverte (panneau, saisie, connexion, autorisation, visite), sans ombre sur le verre ni en contraste élevé ; la marge de la fenêtre passe de 16 à 24 DIP pour la contenir. Son coût est mesuré par la sonde (images et CPU au repos).

En plus : un **œil barré** à côté de l’état du panneau ouvert quand Pley ne regarde pas l’écran (préférence `screen.paused` de la confidentialité de l’écran, basculée dans Paramètres > Confidentialité > Écran ou depuis la zone de notification). L’encoche ne fait que la lire.

## Ce qui change

| Partie | Fichier | Rôle |
|---|---|---|
| Style et migration | `Core/Companion/IslandAppearance.cs` | `IslandLook.Graphite`, style par défaut, `MoveToGraphiteOnce`, titres et notes en français. |
| Géométrie | `Core/Pointing/IslandGeometry.cs` | `Peek` = taille de la poignée, `WindowMargin = 24`. |
| Survol | `Core/Companion/IslandHoverIntent.cs` | `HoldUntilExit()` : un panneau fermé sous un pointeur immobile ne se rouvre pas tout seul avant que le pointeur ait quitté la poignée. Les délais de la 0.12.9 (intention 150 ms, jauge jusqu’à 0,6 s, court 0,35 s, long 1 s) sont inchangés et testés. |
| Pastille | `Core/Companion/IslandStatusBadge.cs` | `IslandBadge` et `IslandBadgeTracker`. |
| Textes | `Core/Companion/IslandTexts.cs` | Tous les textes de l’encoche en français (clés `island.*`), plus jamais « OpenClicky ». |
| Palette | `Windows/Theme/PleyIslandPalette.cs`, `Theme/PleyPremium.xaml` | Jetons `Pley.Island.*`, `Pley.Text.Tertiary`, `Pley.Progress.*`, `Pley.Motion.Island.*`, ajoutés en fin de fichier sans modifier les clés existantes. Contraste élevé : couleurs système. |
| Fenêtre | `Windows/Island/IslandWindow.cs` | Surface graphite, liseré, ombre, ressort 0,34 / 0,86 sans rebond, contenu en fondu (plus de mise à l’échelle), tailles immédiates avec « Réduire les animations ». La boucle `CompositionTarget.Rendering` ne tourne que lorsque quelque chose bouge (`Wake` / `Sleep`). |
| Vues | `Windows/Island/IslandViews.cs`, `IslandEclatMark.cs`, `IslandUi.cs`, `IslandDashboardStyle.cs`, `IslandComponentViews.cs` | Poignée 40 × 5 avec jauge violette en dégradé, marque Éclat (la flèche du curseur en petit, deux points en orbite pendant la réflexion), onde vocale violette, cartes et boutons en accent, erreurs en ambre. |
| Modules | `Windows/Plugins/*` (calendrier, minuteur, météo, presse-papiers, système, agents, médias) | Couleurs codées en dur remplacées par les jetons. Notes et Teacher ne sont pas touchés. |
| Paramètres | `Core/Settings/SettingsCatalog.cs`, `SettingsLayout.cs`, `Windows/MainWindow/SettingsIslandPage.cs` | Choix Graphite / Verre / Fondu / Noir, option d’aperçu retirée, textes en français. |
| Sonde | `Windows/Island/IslandProbe.cs`, `Program.cs`, `windows-release.yml` | `--pley-smoke-island`, la même sonde dans la 0.12.10 et dans cette version. |

## Mesure

La sonde (`--pley-smoke-island <dossier>`) crée l’encoche seule sur un profil jetable, sans orbe ni curseur. La CI la copie dans la 0.12.10 et lance les deux versions (étape « Capture and measure the 0.12.10 and 0.13.1 islands », artefact `windows-x64-island`, dossiers `before` et `after`).

- Captures PNG de chaque état (repli, jauge, panneau, styles, cartes) sur une page sombre et une page claire à 100 %, et des états principaux à 125, 150 et 200 %. Ce sont des rendus WPF de la fenêtre, ombre comprise.
- `results.txt` et `metrics.json` : images dessinées et CPU du processus pendant 5 s au repos, temps d’ouverture au repos avec la vraie souris, mémoire privée après 100 ouvertures, cohérence des jetons entre le code et `PleyPremium.xaml`.
- La version après échoue si un contrôle échoue ; la 0.12.10 sert seulement de référence.

## Reste à vérifier sur un vrai PC

- Contraste élevé (Windows ne le pilote pas dans la CI) et Narrateur.
- Écrans réels à 125, 150 et 200 %, et deux écrans d’échelles différentes.
- Les onglets du navigateur restent accessibles : passer, cliquer ou glisser le long du bord n’ouvre rien.

## Suites possibles

- Échap pour fermer le panneau : demande un changement dans `CompanionManager.Voice.cs`, fichier partagé.
- Effet de pression à 0,97 et navigation au clavier (Tab) : la fenêtre de l’encoche n’est pas activable aujourd’hui.
