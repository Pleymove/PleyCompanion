# Dessins explicatifs (Draw & Explain)

PleyCompanion peut répondre à une question **en dessinant sur l’écran pendant qu’il parle** : un schéma tracé trait par trait, synchronisé avec chaque phrase dite par la voix (Pocket TTS Estelle ou la voix de réponse choisie), ou un modèle 3D qui tourne, que l’on peut faire pivoter et dont on peut cliquer une pièce pour poser une question.

Cette fonction vient d’OpenClicky (MIT, écrite par darkworks pour l’application Windows d’OpenClicky, sans code ni ressource de HeyClicky). La documentation technique complète, en anglais, est dans [docs/draw-stage.md](../../docs/draw-stage.md). Ce document décrit son état dans PleyCompanion.

## Pourquoi la fonction était invisible

Audit du 1er décembre 2026 sur `main` (0.12.10) :

| Vérification | Résultat |
|---|---|
| Code présent et compilé (`Core/Plugins/DrawStage`, `Core/Plugins/Teacher`, `CompanionManager.DrawStage.cs`, `Windows/Plugins/DrawStage`, `Assets/DrawStage`) | Oui, copié dans l’installateur (`Content Include="Assets\DrawStage\**\*"`). |
| Fenêtre de dessin créée au démarrage (`AppComposition`) | Oui. |
| Interrupteur (`openclicky.teacher.lessonsOn`, `teacher.drawingStage`) | Activé par défaut. |
| Branché sur le parcours « question + écran » utilisé avec Parakeet, Claude et Estelle | Oui (`CompanionManager.AskLane` appelle `TryDrawingAnswerAsync` avant la réponse normale). |
| **Questions en français reconnues** | **Non.** C’est la cause. |

Le choix « dessiner ou répondre en mots » se fait avant d’appeler Claude, à partir des mots de la question (`DrawStageLesson.WantsADrawing`). Les listes de mots n’existaient qu’en anglais et en ourdou. Une question comme « Comment fonctionne un moteur à réaction ? » n’était donc jamais envoyée au dessin. Et comme le dessin est activé, l’ancien tableau du professeur (outils `draw_on_screen` et `show_picture`) n’était pas non plus proposé à Claude. Aucun chemin ne menait à un dessin en français.

## Ce qui change

- **Questions en français** (`Core/Plugins/DrawStage/DrawStageFrench.cs`, sans accents ni traits d’union pour tolérer la transcription) :
  - **dessin** : « comment fonctionne… », « comment marche… », « pourquoi… », « qu’est-ce qui se passe quand… », « explique-moi… », « apprends-moi… », « dessine-moi… », « fais un schéma… », « montre-le en 3D », « c’est quoi une cellule ? », « de quoi est faite l’aspirine ? », « l’histoire de… », « un graphique de… » ;
  - **suite d’un dessin affiché** : « zoome sur la tuyère », « et le compresseur ? », « à quoi sert la turbine ? », « ajoute plus de détails », « fais-le plus simple » ;
  - **commandes vocales** : « enregistre-le » (image et vidéo), « enregistre l’image », « télécharge la vidéo », et nouveau « ferme le dessin » / « efface le schéma ».
- **Phrase d’attente en français** : « Un instant, je vous le dessine. », dite seulement quand la réponse est bien un dessin.
- **Clic sur une pièce d’un modèle 3D** : la question posée à Claude est en français quand la conversation l’est.
- **Interface en français** : boutons Image, Vidéo, réduire et fermer, infobulles, progression et messages d’enregistrement, interrupteur « Dessins explicatifs » dans les paramètres.
- **Identité graphite et violet** pour la barre d’outils du dessin, le sous-titre et la pastille d’enregistrement (couleurs de `Theme/PleyPremium.xaml`). La carte de dessin reste un papier clair, lisible comme un tableau. Animations coupées quand Windows les désactive, couleurs système en contraste élevé.

## Dessin pédagogique ou guidage précis

Les deux ne se mélangent pas :

| Demande | Ce qui répond |
|---|---|
| « Comment fonctionne un moteur ? », « dessine-moi le cycle de l’eau », « pourquoi le ciel est bleu ? » | **Dessin pédagogique** : une carte de dessin et la voix. Le dessin peut entourer ou fléchir un élément visible de l’écran, mais il explique une idée, il ne guide pas un clic. |
| « Où est le bouton Exporter ? », « comment je fais pour… », « comment changer le fond d’écran ? », « clique sur… », « ouvre… » | **Guidage** : le curseur pointe l’élément (balise `[POINT]`). Jamais de dessin. |
| « Pourquoi mon code plante ? », « explique cette erreur » | **Réponse en mots** : c’est le travail de la personne, pas une notion à illustrer. |

Le guidage précis (cadre autour d’une cible localisée, distinction cible sûre ou zone approximative) appartient au curseur Éclat (PR #17) et à la future 0.13.2. Le dessin ne simule aucune précision : ses marques sont placées par Claude sur la capture, avec la précision de Claude.

## Confinement du code de dessin

Claude n’envoie pas une image mais un petit programme (`step`, `say`, `circle`, `arrow`, `figure`…). Il ne s’exécute jamais dans l’application :

- **Web Worker** dans WebView2, sans DOM ni pont vers l’application, servi avec sa propre politique de sécurité (`default-src 'none'; script-src 'unsafe-eval'; worker-src 'none'; connect-src 'none'`).
- **Page** sans aucun accès réseau (`connect-src 'none'`), fichiers servis uniquement depuis `Assets/DrawStage` par l’application, navigation et nouvelles fenêtres bloquées.
- **2 secondes par instruction**, au plus 2 000 marques, `random()` fixe.
- **Ajouts PleyCompanion** :
  - minuteries (`setTimeout`, `setInterval`, `queueMicrotask`), messagerie propre du worker (`postMessage`, `addEventListener`, `onmessage`, `MessageChannel`), stockage (`navigator`, système de fichiers de l’origine), notifications et `WebAssembly` neutralisés avant tout programme ;
  - après chaque instruction, la page vérifie que le worker répond encore ; un programme qui laisse tourner une boucle en arrière-plan est arrêté au bout de 2 secondes (protection du processeur) ;
  - les mots de recherche d’une photo (seule donnée qui quitte le PC, vers Wikimedia Commons ou Wikipédia) sont réduits à 6 mots et 60 caractères, sans adresse, lien ni long nombre, pour qu’un texte lu à l’écran ne puisse pas sortir par ce biais (`TeacherPictureFinder.CleanQuery`).

Vérification : `windows/scripts/drawstage-probe.mjs` sert la page comme l’application (même politique pour le worker) et lance 15 tentatives d’évasion dans Chromium headless. Résultat du 1er décembre 2026, sur Linux : aucune requête sortie, aucun message forgé, boucle d’arrière-plan arrêtée, dessin ordinaire intact. Sur `main`, le réseau était déjà bloqué, mais les minuteries, la messagerie, le stockage et les boucles d’arrière-plan ne l’étaient pas.

```sh
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> probe
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> record
```

## Fonctions conservées

Toutes les fonctions d’OpenClicky restent disponibles : schémas animés synchronisés avec la voix, flèches, cercles, surlignages, annotations, cartes, graphiques et frises, modèles 3D (machines, molécules, ADN, cellules, circulation sanguine, mitose), photos de Wikimedia Commons, déplacement par la carte, redimensionnement par les poignées ou la molette, réduction dans le coin, fermeture (bouton, Échap ou « ferme le dessin »), enregistrement en image PNG et en vidéo MP4 avec la voix dans `Vidéos\PleyCompanion`, questions complémentaires qui complètent le dessin affiché.

Aucun compte OpenClicky n’est réintroduit : le dessin utilise le fournisseur de réponses déjà choisi (Claude avec la clé de l’utilisateur).

## Essayer sans poser de question

Quitter PleyCompanion, puis dans PowerShell :

```powershell
$app = "$env:LOCALAPPDATA\PleyCompanion.Windows\current"
& "$app\PleyCompanion.exe" --openclicky-drawstage-smoke "reply:$app\Assets\DrawStage\samples\fusee-fr-reply.md" --speech
& "$app\PleyCompanion.exe" --openclicky-drawstage-smoke "$app\Assets\DrawStage\samples\jet-engine-cutaway-3d.js"
```

Le premier trace la réponse française d’exemple sur l’écran, le second un réacteur en 3D coupé.

## Limites connues

- Les modèles 3D et les exemples fournis sont étiquetés en anglais. Claude écrit en français les dessins qu’il produit.
- Le reste du réglage « Dessins » (source, niveau de détail, instructions, raccourci de marquage) est encore en anglais : sa traduction relève de la simplification des paramètres.
- La décision « dessin ou non » reste une liste de mots. Une tournure absente des listes est répondue en mots ; « dessine-moi… » force toujours le dessin.
