# Historique du presse-papiers

Module livré par la mission de nuit du 1er décembre 2026 (« Faire de PleyCompanion un véritable remplaçant de Raycast »). Il garde ce que vous copiez, sur ce PC seulement, et le retrouve depuis Alt + Espace.

## Ce que fait le module

- **Enregistrement** des textes, liens, fichiers copiés dans l’Explorateur et images, du plus récent au plus ancien. Une copie refaite remonte en tête sans doublon (elle garde son épingle).
- **Alt + Espace** : tapez `pp` (ou `presse-papiers`, `clip`), puis un mot. Seul l’historique répond alors (contrat du lanceur v2, `ClaimsQuery`), jusqu’à 50 lignes, épinglées en tête. La recherche ordinaire du lanceur ne montre **jamais** le contenu copié : seules les commandes « Historique du presse-papiers » et « Effacer l’historique du presse-papiers » y apparaissent.
- **Actions** (menu Ctrl + K) : Entrée colle dans l’application qui était au premier plan, Ctrl + Entrée copie, Ctrl + P épingle ou désépingle, Ctrl + Y ouvre l’aperçu complet dans la fenêtre de l’historique, Ctrl + Maj + Suppr supprime (demandé avant).
- **Aperçu** dans le volet du lanceur : le texte, les chemins des fichiers ou la miniature de l’image, avec le type, l’application d’origine et l’heure de la copie.
- **Fenêtre « Historique du presse-papiers »** (`Windows/ClipHistory/ClipHistoryWindow.xaml`) : recherche, aperçu complet (texte entier, image, chemins), Copier (Entrée), Épingler (Ctrl + P), Supprimer (Suppr), « Tout effacer… » confirmé dans le bouton lui-même, et les réglages. Identité graphite et violet (`Pley.*`), contraste élevé respecté, aucune animation.
- **Réglages** (dans la fenêtre, préférences `clipboardHistory.*`) : activer ou mettre en pause, durée de conservation (1 jour, 1 semaine, 1 mois par défaut, 3 mois, 1 an, sans limite), nombre maximal de copies (200 par défaut, de 50 à 1 000), garder les images, ignorer les clés probables, ignorer la navigation privée, applications ignorées. Les copies épinglées ne comptent pas dans les limites et ne sont jamais effacées automatiquement.

## Ce qui n’est jamais enregistré

Vérifié dans cet ordre, avant même de lire le contenu pour les quatre premiers points :

1. l’historique est en pause ;
2. la copie porte les marques « ne pas enregistrer » de Windows (`ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore`, `CanIncludeInClipboardHistory` à 0), que posent les gestionnaires de mots de passe et la dictée de PleyCompanion ;
3. PleyCompanion vient de coller ou de remettre l’ancien presse-papiers (dictée, extrait inséré) ;
4. la copie vient d’un gestionnaire de mots de passe connu (KeePass, KeePassXC, 1Password, Bitwarden, Dashlane, LastPass, Enpass, NordPass, Proton Pass, RoboForm, Keeper…), d’une application de la liste « Applications ignorées », ou d’une application que l’écran ne regarde jamais (réglage `screen.excludedApps` de la confidentialité) ; l’application est celle qui possède le presse-papiers, sinon celle au premier plan ;
5. une fenêtre de navigation privée est au premier plan (Edge InPrivate, Chrome, Brave, Firefox) ;
6. la copie est vide, trop grande (texte de plus de 100 000 caractères, image de plus de 20 Mo ou de 40 millions de pixels, plus de 500 fichiers), ou c’est une image alors que les images sont désactivées ;
7. le texte ressemble à un secret : bloc de clé privée, jetons GitHub, OpenAI, Anthropic, AWS, Google, Slack, Stripe, GitLab, JWT. Un mot de passe seul n’a pas de forme reconnaissable : il est couvert par les points 2 et 4.

Le journal n’écrit que la décision (« copie ignorée : application ignorée »), jamais le contenu. L’historique n’est envoyé à aucun service ni à aucune IA.

## Stockage

- Dossier `%LOCALAPPDATA%\PleyCompanion\clipboard\` : `history.dat` (la liste, JSON au format `pleycompanion-clipboard-history` version 1), `images\<id>.dat` (chaque image en PNG). Ces fichiers sont **chiffrés avec DPAPI pour le compte Windows courant** : illisibles depuis un autre compte ou un autre PC. Aucun paquet ni clé à gérer.
- `thumbnails\<id>.png` : miniature de 320 pixels au plus, non chiffrée, pour l’aperçu du lanceur (qui ne lit qu’un fichier local). Supprimée avec sa copie et par « Tout effacer ».
- Écriture atomique, en arrière-plan, une seconde après un changement. Lecture en arrière-plan au démarrage : rien de bloquant sur le thread d’interface.
- Fichier illisible (autre compte, fichier abîmé) : mis de côté (`history.illisible-<date>.dat`), puis l’historique repart vide. Si la mise de côté échoue, rien n’est écrit. Fichier d’une version plus récente : lu, jamais réécrit.
- Les autres données de `%LOCALAPPDATA%\PleyCompanion` ne sont jamais touchées. L’ancien module d’encoche « Clipboard » (mémoire seulement, 30 copies) est inchangé et indépendant.

## Fichiers du module

- Core : `windows/src/OpenClicky.Core/ClipHistory/` (réglages, politique de capture, détection des secrets, stockage, magasin, collage, fournisseur du lanceur, recherche).
- Windows : `windows/src/OpenClicky.Windows/ClipHistory/` (chiffrement DPAPI, écoute et lecture du presse-papiers sur un thread STA dédié, module, fenêtre, sonde CI).
- Tests : `windows/tests/OpenClicky.Core.Tests/ClipHistory/`.
- Branchement : une ligne d’enregistrement et son `Dispose` dans `AppComposition.cs`, l’option `--pley-smoke-clipboard-history <dossier>` dans `Program.cs`, l’étape « Check the clipboard history on the real clipboard » et l’artefact `windows-x64-clipboard-history` dans `windows-release.yml`.

## Vérifications manuelles sur le PC

1. Copier une phrase dans le Bloc-notes, ouvrir Alt + Espace, taper `pp` : la phrase est en tête, avec son aperçu à droite.
2. Taper `pp` puis un mot de la phrase : seule cette copie reste. Taper le même mot sans `pp` : aucune copie n’apparaît.
3. Dans le Bloc-notes, Alt + Espace, `pp`, Entrée sur une ancienne copie : elle est collée. Ctrl + Entrée : elle est seulement copiée.
4. Copier une image (Outil Capture, Win + Maj + S) : elle apparaît avec sa miniature.
5. Copier un mot de passe depuis Bitwarden, KeePass ou 1Password : il n’apparaît pas.
6. Copier un texte dans une fenêtre InPrivate d’Edge : il n’apparaît pas.
7. Ctrl + P sur une copie : elle est épinglée et reste en tête. Ctrl + Maj + Suppr : supprimée après confirmation.
8. Ouvrir « Historique du presse-papiers » depuis Alt + Espace, ouvrir Réglages, choisir « 1 jour » et 50 copies, ajouter une application ignorée, enregistrer.
9. « Tout effacer… » puis confirmer : l’historique est vide.
