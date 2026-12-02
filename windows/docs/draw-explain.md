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

## Dessin, réponse écrite et export HTML (correctif de la bêta 7)

En bêta 7, une demande de dessin ou d’animation pouvait finir dans une petite fenêtre de réponse écrite remplie de code HTML brut, au lieu d’être dessinée à l’écran. Cause : depuis les réponses écrites (bêta 6, outil `show_written_answer`), une question que la scène ne prenait pas (formulation inconnue comme « fais-moi une animation du système solaire », réponse du modèle de dessin écrite en ` ```html ` au lieu du langage de dessin, historique qui contenait déjà une telle page) arrivait dans la voie des questions, où la seule sortie visuelle du modèle était la fenêtre de réponse écrite. Il y écrivait une page HTML d’animation.

Règles depuis le correctif (`Core/Plugins/DrawStage/DrawingRequestGuard.cs`, tests `DrawingRegressionBeta7Tests`) :

- Seul un bloc JavaScript (` ```js `, ` ```javascript ` ou sans langue) est le programme du dessin. Un bloc ` ```html `, ` ```svg ` ou ` ```css ` n’est jamais envoyé à la scène ; une réponse de dessin qui est une page web est redemandée une fois dans le langage de dessin.
- Le modèle de dessin ne lit dans l’historique que ce qui a été dit, jamais le contenu des réponses écrites.
- Quand la scène est active, la voie des questions propose l’outil `draw_on_screen` : l’appeler confie la question à la scène, qui dessine et anime pendant que la voix explique. Une page web de dessin ou d’animation écrite sans que la personne ait demandé du code est confiée à la scène, et n’est jamais affichée en réponse écrite.
- « Fais-moi une animation… », « anime… », « simule… », « montre-le en mouvement » vont directement à la scène. Une animation de diapositive ou du travail de la personne (« ajoute une animation à ma diapo ») reste une réponse en mots ou un guidage.
- Demander du code reste possible : « écris-moi le code HTML d’une animation CSS » s’affiche toujours en réponse écrite.
- L’export HTML reste un export : le bouton **Animation** écrit un vrai fichier `.html` autonome (voir plus bas), il ne remplace jamais le dessin à l’écran. PNG, MP4 et `.pleydessin` sont inchangés.

Contrôle Windows : le job CI `drawstage-video` dessine réellement (WebView2) le moteur à réaction en 3D suivi d’une question qui garde le dessin, le cycle de l’eau et un moteur électrique animé, et vérifie qu’une réponse en page HTML (`samples/page-html-reply.md`) n’est ni exécutée ni dessinée.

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
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> frames [exemple]
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> realtime [exemple]
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> export <animation.html>
```

Pour produire une animation à essayer sans Windows : `PLEY_EXPORT_OUT=<fichier.html> PLEY_EXPORT_RECORDING=<dossier>/recording.json dotnet test windows/tests/OpenClicky.Core.Tests --filter TheAnimationIsOnePage` (l’enregistrement vient du mode `frames`).

## Vidéo fluide (décembre 2026)

### Cause des saccades

Avant, la vidéo était faite en rejouant le dessin **en temps réel** et en photographiant la page aussi vite que possible : capture WebView2 de **tout le moniteur** (`CapturePreviewAsync`, JPEG), puis 55 ms d’attente, puis la capture suivante. Chaque capture prend du temps (lecture et compression d’un écran entier, d’autant plus long que l’écran est grand ou à 150-200 %), et le rendu de la page attend pendant ce temps. Le résultat : une dizaine de captures par seconde au mieux, à intervalles irréguliers, horodatées après la capture. La vidéo à 15 images/s répétait la dernière capture pour combler les trous : des images figées puis des sauts.

Mesure dans Chromium (Linux, sans GPU, sur l’exemple de la fusée, `drawstage-probe.mjs realtime`) : 11,4 captures par seconde, 88 ms en moyenne entre deux captures (jusqu’à 128 ms), 105 images répétées sur 437. Sous Windows avec WebView2 et un grand écran, c’est en général pire. Le journal d’une sauvegarde l’indique (`draw: video recorded frame by frame … capture N ms on average`).

### Solution : image par image, à cadence fixe

- La page a une **horloge virtuelle** (`frameAt` dans `stage.js`) : pendant l’enregistrement, elle n’avance que quand l’application le demande. Pour chaque image, l’application démarre ou termine les phrases prévues à cet instant (`DrawingTimeline`), règle l’horloge sur l’instant exact de l’image (n / 30 s), la page fait avancer le stylo, les animations, la légende et les modèles 3D, puis répond `frameReady` quand l’image est à l’écran.
- Seul le **cadre du dessin** est capturé (protocole DevTools `Page.captureScreenshot` avec découpe, repli sur la capture entière), puis envoyé à l’encodeur **au fil de l’eau** (`DrawingVideoWriter` : file de 6 images, encodage H.264 sur son propre fil). Plus de liste de toutes les images en mémoire.
- **30 images par seconde**, chacune à son instant : la durée d’une capture change seulement le temps d’enregistrement, jamais la vidéo. 60 images/s est possible (`DrawingRecorder.FramesPerSecond`), mais double le temps d’enregistrement : à exposer plus tard dans les réglages.
- Le dessin est rejoué **depuis son enregistrement** (les traits produits par le programme, les photos et les pièces 3D déjà reçues), sans redemander de photo ni refaire de pièce 3D. Le programme est seulement relancé, sans rien dessiner, pour qu’une question complémentaire retrouve ses noms.
- La voix est placée au début exact de chaque phrase sur la même ligne de temps.

Vérification dans Chromium (`drawstage-probe.mjs frames`) : 873 images à 30 i/s pour 29 s de dessin, aucune image répétée, le dessin terminé identique au dessin direct ; même chose avec le réacteur 3D. Vidéos avant/après jointes à la PR.

## Exporter l’animation (HTML autonome)

Le bouton **Animation** du dessin (ou « exporte l’animation », « enregistre-le en HTML », « sauvegarde le projet ») enregistre dans `Vidéos\PleyCompanion` :

- `<titre> <date>.html` : **une seule page** qui rejoue le dessin dans n’importe quel navigateur, **hors ligne**. Commandes : Lire / Pause (Espace), Recommencer (R), barre de progression cliquable (flèches : ±5 s), voix activée ou coupée (M). Les légendes s’affichent comme dans l’application. Les modèles 3D se tournent à la souris et se zooment à la molette. La page s’adapte à la taille de la fenêtre.
- `<titre> <date>.pleydessin` : le projet du dessin (voir plus bas).

Contenu de la page : la feuille de style et le code de la scène de dessin (`stage.js`, `figure3d.js`, three.js), le lecteur (`player.js`, `player.css`), l’enregistrement du dessin, sa ligne de temps et, si le dessin en a, la voix de chaque phrase (WAV ou MP3). Environ 1,2 Mo sans la voix, à cause de three.js.

### Confinement dans l’export

- **Aucun programme généré par l’IA** dans la page : seulement les traits qu’il a produits (données). Le lecteur n’exécute rien du dessin.
- Politique de sécurité de la page : `default-src 'none'`, scripts uniquement en `data:` (ceux de l’application) et la carte d’imports autorisée par son empreinte SHA-256, styles par empreinte, **pas d’`unsafe-inline` ni d’`unsafe-eval`**, `connect-src 'none'`, `worker-src 'none'`, images, sons et polices uniquement intégrés.
- Les données du dessin sont dans un bloc JSON non exécutable, avec `<` échappé : un texte du dessin ne peut pas fermer le bloc.
- `DrawingRecording.Clean` ne garde que ce que le lecteur lit ; une photo ou une pièce 3D n’est jamais un lien, seulement une image ou un modèle intégré.
- Jamais dans l’export : la capture de l’écran, la question posée, la position à l’écran, les clés, les réglages, les journaux.

Vérification dans Chromium (`drawstage-probe.mjs export`, page ouverte depuis le disque) : aucune requête réseau, aucune erreur, lecture, pause, saut, recommencer, voix synchronisée et arrêtée à la pause, redimensionnement, modèle 3D.

Limites : un clic sur une pièce 3D ne pose pas de question (il faut PleyCompanion) ; un dessin en ourdou utilise les polices de Windows au lieu de la police fournie.

## Format de projet `.pleydessin`

But : garder un dessin pour le **rouvrir plus tard dans PleyCompanion**, le rejouer et le compléter par une question. JSON, version 1 (`DrawingProject.cs`) :

| Champ | Contenu |
|---|---|
| `format`, `version` | `"pleycompanion.drawing"`, `1` |
| `app`, `saved` | version de PleyCompanion, date UTC |
| `title`, `canvas` | titre, taille du canevas `{w, h}` |
| `thumbnail` | miniature facultative pour la bibliothèque : JPEG ou PNG en `data:` (256 Ko au plus), placée avant les phrases pour être lue sans le reste |
| `lines` | phrases : `text`, `seconds`, `pauseBefore`, `audio` facultatif `{type, base64}` |
| `program` | le programme de dessin écrit par le modèle |
| `recording` | l’enregistrement (traits, photos, pièces 3D), même forme que dans l’export HTML |

Ce qui n’y est jamais : la capture d’écran, les questions posées, la position à l’écran, les clés ou réglages.

Lecture (`DrawingProject.Read`, testée) : format et version vérifiés, limites (400 phrases, 4 000 caractères par phrase, programme de 512 Ko, sons de 24 Mo), sons acceptés seulement s’ils sont de vrais WAV, MP3, Ogg ou FLAC, enregistrement nettoyé comme pour l’export.

Chaque enregistrement (image, vidéo ou animation) écrit désormais aussi le projet, avec sa miniature, à côté des autres fichiers.

## Bibliothèque des dessins et réouverture (décembre 2026)

- **Bibliothèque** (`DrawingLibrary.cs`, fenêtre `DrawingLibraryWindow`) : une carte par dessin de `Vidéos\PleyCompanion` (miniature, titre, date, ce qu’il contient), regroupant ses fichiers de même nom. Seuls le projet et les fichiers nommés « Titre AAAA-MM-JJ HH.mm.ss » sont listés. La liste ne lit que le début de chaque projet (titre, date, miniature), hors du fil de l’interface. Actions : **Ouvrir à l’écran** (Entrée, double clic), **Lire** (animation ou vidéo), **Exporter** (vidéo, animation ou image, refaites depuis le projet), **Renommer** (F2 : tous les fichiers et le titre du projet, sans écraser un autre dessin), **Afficher** dans l’Explorateur, **Supprimer** (deux clics ; les fichiers vont dans la corbeille de Windows). **Ouvrir un fichier…** (Ctrl + O) ouvre un `.pleydessin` venu d’ailleurs.
- **Ouverture** : on l’ouvre par la bibliothèque, par le launcher ou en disant « ouvre mes dessins ». Le projet est relu comme une donnée non fiable (`DrawingLibrary.ReadProject` : 96 Mo au plus, puis `DrawingProject.Read`) et doit contenir son enregistrement. Le dessin est redessiné depuis `recording` sur l’écran du pointeur, phrase par phrase avec sa propre voix. Il reste ensuite affiché comme un dessin terminé : une question complémentaire le complète, et il peut être enregistré de nouveau. Échap, une nouvelle question ou le bouton Fermer arrêtent la reprise : le dessin est alors terminé d’un coup et gardé pour la question.
- **Confinement** : rien n’est demandé au réseau (les photos et pièces 3D d’un enregistrement sont des `data:`, les adresses sont retirées au nettoyage). Le `program` d’un projet n’est exécuté que dans le Web Worker confiné de la scène, en mode silencieux (il ne dessine rien, seuls ses noms servent à une question complémentaire). Un projet venu d’ailleurs n’a donc pas plus de droits qu’une réponse de Claude. Limite connue : lors d’une question complémentaire, ce programme est envoyé à Claude avec la question, comme pour un dessin fait dans la session.
- **Launcher** (`DrawingsLauncherProvider`, catégorie « Dessins ») : un dessin se retrouve par son titre dans Alt + Espace. Entrée l’ouvre à l’écran, Ctrl + Entrée copie le chemin, Ctrl + K propose Lire l’animation, Lire la vidéo, Exporter en vidéo, Exporter l’animation, Renommer (Ctrl + E), Afficher dans le dossier (Ctrl + Maj + C) et Supprimer (Ctrl + Maj + Suppr, confirmé). Taper « dessins » affiche la bibliothèque et les derniers dessins. La recherche lit un index en mémoire, rafraîchi en arrière-plan après chaque enregistrement.
- **Qualité** (`DrawingVideoQuality.cs`, à brancher dans Paramètres › Dessins) : `drawings.videoResolution` (720, 1080 par défaut ou 1440 lignes), `drawings.videoVoice` (voix dans la vidéo) et `drawings.animationVoice` (voix dans l’animation), en plus de `drawings.videoFramesPerSecond` (30 ou 60).
- **Annulation** : le bandeau de progression a un bouton **Annuler** (comme Échap). Il reste cliquable pendant l’enregistrement de la vidéo, car il est hors du cadre filmé. Une vidéo annulée est supprimée et le dessin reste affiché.

## Qualité, progression et poids des exports

- **Qualité au moment d’exporter** : le menu « Exporter » de la bibliothèque indique la qualité de la prochaine vidéo (« 1080p · 30 images/s · avec la voix ») et propose « Qualité des vidéos » : 30 ou 60 images/s, 720p, 1080p ou 1440p, voix dans la vidéo, voix dans l’animation. Ce sont les mêmes préférences que Paramètres › Dessins. Le bandeau d’enregistrement l’annonce aussi au départ.
- **Progression** (`DrawingExportProgress`) : la vidéo est enregistrée jusqu’à ce que la page dise que le dessin est fini, puis une courte fin. Sa longueur n’est connue qu’à la fin : la fraction est calculée sur ce qui est connu, n’avance que vers l’avant et ne montre jamais 100 % tant que des images sont enregistrées (97 % au plus, le reste pour finaliser le fichier). Le bandeau affiche le pourcentage et, dès 5 % et 2 s, le temps restant (« environ 40 s restantes »).
- **Mesure** : la sonde `--save` mesure chaque export vidéo (mémoire privée toutes les 200 ms, attente d’une entrée sur le thread d’interface toutes les 50 ms, collectes complètes), puis fait l’export le plus lourd (60 images/s, 1440p). Lignes `smoke: export load:` du job `drawstage-video`. Mesuré sur `windows-2025` le 2 décembre 2026 (dessin de 27,7 s) : à 30 images/s et 1080p, 52 s, mémoire au plus 113 Mo (+87 Mo), attente de l’interface au plus 42 ms ; à 60 images/s et 1440p, 104 s, 166 Mo au plus (+103 Mo), attente au plus 3 ms. Aucune attente de plus de 100 ms : la file de l’encodeur est bornée à 6 images, et chaque image est capturée par WebView2 de façon asynchrone. Aucun correctif n’était nécessaire.

## Fonctions conservées

Toutes les fonctions d’OpenClicky restent disponibles : schémas animés synchronisés avec la voix, flèches, cercles, surlignages, annotations, cartes, graphiques et frises, modèles 3D (machines, molécules, ADN, cellules, circulation sanguine, mitose), photos de Wikimedia Commons, déplacement par la carte, redimensionnement par les poignées ou la molette, réduction dans le coin, fermeture (bouton, Échap ou « ferme le dessin »), enregistrement en image PNG et en vidéo MP4 avec la voix dans `Vidéos\PleyCompanion` (désormais image par image, voir plus haut), export de l’animation en HTML, questions complémentaires qui complètent le dessin affiché.

Aucun compte OpenClicky n’est réintroduit : le dessin utilise le fournisseur de réponses déjà choisi (Claude avec la clé de l’utilisateur).

## Essayer sans poser de question

Quitter PleyCompanion, puis dans PowerShell :

```powershell
$app = "$env:LOCALAPPDATA\PleyCompanion.Windows\current"
& "$app\PleyCompanion.exe" --openclicky-drawstage-smoke "reply:$app\Assets\DrawStage\samples\fusee-fr-reply.md" --speech
& "$app\PleyCompanion.exe" --openclicky-drawstage-smoke "$app\Assets\DrawStage\samples\jet-engine-cutaway-3d.js"
```

Le premier trace la réponse française d’exemple sur l’écran, le second un réacteur en 3D coupé.

Avec `--save` (réponse `reply:`), le dessin est enregistré en image et en vidéo, puis la bibliothèque est vérifiée : le projet est listé avec sa miniature, relu comme un fichier ouvert, redessiné depuis son enregistrement et exporté de nouveau en animation (lignes `smoke: library:` et `smoke: reopen:` du journal).

## Limites connues

- Les modèles 3D et les exemples fournis sont étiquetés en anglais. Claude écrit en français les dessins qu’il produit.
- Le reste du réglage « Dessins » (source, niveau de détail, instructions, raccourci de marquage) est encore en anglais : sa traduction relève de la simplification des paramètres.
- La décision « dessin ou non » reste une liste de mots. Une tournure absente des listes est répondue en mots ; « dessine-moi… » force toujours le dessin.
