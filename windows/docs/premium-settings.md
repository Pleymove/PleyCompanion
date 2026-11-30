# PleyCompanion 0.12.7 — paramètres et modèles vocaux

## Design

La fenêtre des paramètres reprend l’identité graphite et violette du launcher 0.12.6, avec une organisation inspirée des réglages de Handy. Elle reste construite en code C# sur WPF-UI ; aucune page, aucun réglage et aucun moteur ne change de comportement.

- **Palette.** `MainWindowTheme` (`MainWindow/SettingsLook.cs`) remplace l’accent orange hérité par le violet Pley (`#C5ACFF` en sombre, `#6B4FD8` en clair, texte blanc à 5,9:1) et pose des surfaces pleines (`PleySettingsPalette`) à la place de Mica : graphite `#141319`/`#17161E`/`#211F2B` en sombre, gris lilas en clair. Les valeurs sombres reprennent `Pley.Surface*`, `Pley.Text*` et `Pley.Selection` de `Theme/PleyPremium.xaml`, qui n’est pas modifié. En contraste élevé, aucune surface n’est remplacée et Mica revient : les couleurs système s’appliquent.
- **Barre latérale.** Icônes Segoe Fluent monochromes dans la couleur de l’élément ; la page choisie est marquée en violet. Titres de pages en français : Dictée, Assistant, Reconnaissance vocale, Synthèse vocale, Island, Clés et compte, Confidentialité, Général. Recherche, retour, apparence, mode incognito et pied de section sont traduits.
- **Sections.** Chaque section a un intitulé court en capitales, et ses lignes sont réunies dans un seul conteneur arrondi séparé par de fines lignes. Les cartes existantes perdent leur fond et leur contour dans ce conteneur via deux clés de ressources surchargées localement (`SettingsFormView.GroupContainer`), sans toucher aux constructeurs de lignes.
- **Recherche.** Elle ignore désormais les accents (« general » trouve « Général ») et le nom anglais d’une page la trouve encore (« privacy »).

## Gestionnaire de modèles vocaux

Chaque modèle de **Reconnaissance vocale** et de **Synthèse vocale** est une carte :

- nom, badges (« Actif · dictée et assistant », « Installé », « Recommandé ») et boutons à droite (Utiliser, Télécharger, Annuler, Réessayer, corbeille) ;
- moteur, langues et taille ;
- deux barres de cinq crans, **Précision** (ou **Naturel** pour une voix) et **Vitesse**, indicatives ;
- progression « Téléchargement · 46 % sur 465 Mio », puis « Vérification et extraction… » ;
- l’aperçu **Écouter** intégré à la carte de la voix ;
- un contour violet pour le modèle utilisé.

La suppression d’un modèle demande désormais une confirmation, puisqu’il faut le télécharger de nouveau. Parakeet Ultra et Pocket TTS · Estelle portent le badge « Recommandé », conformément à la configuration vocale préférée. Les scores sont des repères qualitatifs saisis dans `VoiceModelCatalog` et non des mesures de WER ou de latence. Les textes sont formés par `VoiceModelPresentation` dans Core et couverts par `VoiceModelPresentationTests`.

## Validation reproductible

Sur Windows x64, depuis `windows/` :

```powershell
dotnet build OpenClicky.Windows.sln -c Release -p:RestoreLockedMode=true
dotnet test tests/OpenClicky.Core.Tests -c Release --no-build
./installer/build-release.ps1
Start-Process publish/win-x64/PleyCompanion.exe -Wait -ArgumentList '--openclicky-window-demo', '--shots', 'C:\Temp\pley-settings'
```

Le workflow Windows conserve l’installateur 0.12.7 et sa somme SHA-256 dans `PleyCompanion-windows-x64`. Le test d’installation part du commit `c5aabf4312aac497310bda1fe2d1907f3fb6f63f` de main (0.12.6) et exige 0.12.7.0 après mise à niveau, avec les préférences, identifiants factices et marqueurs de modèles intacts. Les tests vocaux et la comparaison du launcher restent exécutés.

L’artefact `windows-x64-settings` contient les captures de la démonstration de la fenêtre (profil temporaire, chaque page en clair puis en sombre, début et fin de page, recherche) :

- `before-0.12.6/` : la fenêtre de la 0.12.6 publiée sur main ;
- `after-0.12.7/` : la fenêtre de cette version. Les pages de modèles vocaux montrent le vrai gestionnaire sur un profil vide (rien n’est téléchargé), alors que la démonstration 0.12.6 indiquait « Moteur indisponible dans ce contexte ».

Le runner hébergé (1024 × 768) ne valide ni le rendu à d’autres échelles, ni Narrateur, ni un vrai téléchargement depuis l’interface, ni le contraste élevé. Sur Windows 11 x64, vérifier ces points ainsi que : télécharger, utiliser puis supprimer un modèle depuis chaque page, écouter Pocket TTS · Estelle, et la conservation des choix après mise à niveau. Aucun de ces contrôles manuels ne doit être présenté comme exécuté par la CI.
