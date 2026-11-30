# PleyCompanion 0.12.6 — launcher Windows

## Design

Le launcher conserve WPF et utilise son cadre natif `WindowChrome` pour éviter une fenêtre à transparence par pixel. Il utilise une palette graphite et violette, une recherche au premier plan, des catégories intégrées aux résultats et une sélection avec son action clavier. Les pictogrammes système proviennent de Segoe Fluent Icons avec repli MDL2 ; les applications gardent leurs véritables icônes Shell. Aucun appel réseau ni service IA n’est ajouté à la saisie.

`Theme/PleyPremium.xaml` expose des ressources nommées `Pley.*` pour les couleurs, la typographie, les espacements en DIPs, les rayons, bordures, boutons, menus, touches et transitions. Importer ce dictionnaire dans une future fenêtre et utiliser explicitement ses clés. Il n’installe aucun style implicite dans l’application. `PleyAppearance.Apply` utilise les couleurs de contraste élevé et la préférence Windows `ClientAreaAnimation` et le réglage existant Réduire les animations de PleyCompanion. `MotionEnabled` est hérité par les éléments ; la sélection, l’ouverture, la fermeture et la progression respectent cette valeur. Le launcher réagit aussi aux changements système pendant son utilisation.

Les catégories ne sont pas des éléments sélectionnables supplémentaires : ↑/↓ parcourent toujours uniquement les actions. L’ordre calculatrice, commandes, applications, fichiers reste celui du launcher existant. Les icônes asynchrones et les fichiers conservent la sélection. Ctrl+Entrée est indiqué uniquement pour un fichier doté d’une action Emplacement. Le bouton du raccourci reste accessible par Tab, avec un contour de focus et son menu utilisable au clavier.

## Validation reproductible

Sur Windows x64, depuis `windows/` :

```powershell
dotnet build OpenClicky.Windows.sln -c Release -p:RestoreLockedMode=true
dotnet test tests/OpenClicky.Core.Tests -c Release --no-build
./installer/build-release.ps1
Start-Process publish/win-x64/PleyCompanion.exe -Wait -ArgumentList '--pley-smoke-launcher', 'C:\Temp\pley-launcher-probe'
```

Le workflow Windows conserve l’installateur 0.12.6 et sa somme SHA-256 dans `PleyCompanion-windows-x64`. Le test d’installation part du commit `a050d92ef434db3f6ff05a294c7e59125f44bac7` de main (0.12.5), contrôle les préférences, le raccourci enregistré, les identifiants factices, les marqueurs des modèles et le lancement d’un profil vierge. Les tests vocaux existants restent exécutés sans modifier les moteurs.

L’artefact `windows-x64-launcher` contient :

- `before/` : 0.12.5, avec uniquement la sonde de mesure remplacée par celle de la branche.
- `after/` : 0.12.6 publiée et utilisée dans l’installateur.
- Pour chaque version, une capture de la fenêtre réelle du bureau hébergé (`home-desktop-native.png`), et des PNG WPF à 96, 120, 144 et 192 DPI : chargement, accueil sans saisie, recherche applicative, saisie de fichiers vide, aucun résultat et calculatrice. La nouvelle version ajoute l’état sans animations.
- `metrics.json`, `timings.txt` et `comparison.md` : même catalogue et même requête, 5 échauffements puis 25 échantillons, médiane et p95. Ouverture : première disposition synchrone, premier événement WPF Rendering (avant présentation GPU), puis dispatcher inactif. Le délai du dispatcher inclut le travail différé et ne mesure pas à lui seul le premier affichage. Recherche : affectation du texte et première disposition synchrone, hors délai de recherche des fichiers. Allocations sur le thread UI et mémoire privée/managée du processus fournies à titre diagnostique ; la mémoire est relevée dans le même état de recherche, après GC réservé à la sonde et avant les captures complémentaires. Budgets p95 : 100 ms pour l’ouverture, 50 ms pour la recherche.

La sonde vérifie le conflit RegisterHotKey 1409 et sa récupération, une véritable injection Alt+Espace, ↑/↓, le mode fichiers, Échap, le calcul et sa copie effective dans le presse-papiers, l’annulation d’une ancienne recherche et la fermeture immédiate sans animations. Les tests Core couvrent le placement à 100/125/150/200 %, les origines négatives et les petites zones de travail. Les résultats ne doivent être déclarés validés qu’après lecture du run Actions concerné.

Les PNG sont des captures du rendu WPF exporté à plusieurs DPI, pas des captures de plusieurs moniteurs physiques. Le runner hébergé ne valide ni la perception des animations sur GPU réel, ni Narrateur, ni un déplacement entre deux écrans physiques de DPI différents. Sur Windows 11 x64, vérifier ces trois points ainsi que les icônes Store, la mise à l’échelle système, le mode contraste élevé, la réduction des animations modifiée pendant l’ouverture et le retour du focus à l’application cible. Aucun de ces contrôles manuels ne doit être présenté comme exécuté par la CI.
