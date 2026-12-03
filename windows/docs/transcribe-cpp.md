# Moteur transcribe.cpp et Voxtral (0.14, Mission 2)

PleyCompanion embarque [transcribe.cpp](https://github.com/handy-computer/transcribe.cpp) 0.5.2 (MIT) pour faire tourner des modèles GGUF de reconnaissance vocale, d’abord Voxtral Mini 4B Realtime (vrai streaming) et Voxtral Small 24B (expérimental, hors ligne). Parakeet Ultra (sherpa-onnx) reste le modèle recommandé ; la comparaison est dans [docs/etudes/stt-modeles-handy.md](../../docs/etudes/stt-modeles-handy.md).

## Ce qui est livré

| Élément | Fichier |
|---|---|
| Paquet natif épinglé, copié dans `transcribe\` à côté de `PleyCompanion.exe` | `src/OpenClicky.Windows/TranscribeNative.targets` |
| Liaison native (fonctions, structures vérifiées contre l’ABI au chargement) | `src/OpenClicky.Windows/Speech/Transcribe/TranscribeNative.cs` |
| Processus auxiliaire `PleyCompanion.exe --pley-transcribe-helper` | `src/OpenClicky.Windows/Speech/Transcribe/TranscribeHelperMain.cs` |
| Protocole JSON ligne à ligne | `src/OpenClicky.Core/Speech/Transcribe/TranscribeCppProtocol.cs` |
| Côté application : démarrage, modèle gardé chargé, abandon, arrêt | `src/OpenClicky.Core/Speech/Transcribe/TranscribeCppEngine.cs` |
| Prise en streaming (texte validé et texte provisoire, latence) | `src/OpenClicky.Core/Speech/Transcribe/TranscribeCppStreamingSession.cs` |
| Fichiers GGUF épinglés, mesures publiées, faits du moteur | `src/OpenClicky.Core/Speech/Transcribe/TranscribeCppModels.cs` |
| Téléchargement reprenable d’un fichier GGUF | `src/OpenClicky.Core/Speech/Transcribe/GgufDownload.cs` |
| Estimation matérielle (GPU, mémoire vive, disque) | `src/OpenClicky.Core/Speech/Transcribe/HardwareFit.cs` |
| Moteur « transcribe-cpp » du catalogue, liaison des entrées, sessions de dictée | `src/OpenClicky.Core/Speech/Transcribe/TranscribeCppCatalog.cs` |
| Sonde Windows `--pley-smoke-voxtral` | `src/OpenClicky.Windows/Speech/Transcribe/VoxtralProbe.cs` |
| CI : fichiers épinglés revérifiés sur Hugging Face, sonde sur `windows-2025` | `.github/workflows/windows-voxtral.yml` |

## Le paquet natif

- Source : `transcribe-native-0.5.2-windows-x86_64-cpu-vulkan.tar.gz`, release officielle v0.5.2 de handy-computer/transcribe.cpp, 17 825 819 octets, SHA-256 `1a6e671b2cbf12020772583b14aad0ee0b23b8264cd5fec376fee1112eb028ae`.
- Le build le télécharge une fois (cache dans `obj\transcribe-native\`), vérifie son SHA-256, le décompresse avec `tar.exe` de Windows, vérifie `contract.json` (version 0.5.2, ABI `d550d6960224e260`) et copie `transcribe.dll`, les `ggml*.dll`, `contract.json` et les licences dans `transcribe\` (57 Mo décompressés). Une autre archive arrête le build.
- Backends : processeur (variante choisie à l’exécution selon le jeu d’instructions) et Vulkan. Vulkan n’exige rien de plus : les pilotes NVIDIA, AMD et Intel fournissent `vulkan-1.dll`. Sans lui, le modèle tourne sur le processeur. CUDA n’est pas embarqué : il faudrait compiler transcribe.cpp et distribuer les bibliothèques CUDA (plusieurs centaines de Mo) ; Vulkan couvre les cartes NVIDIA.
- Hors Windows x64 (vérifications Linux, win-arm64) et avec `-p:TranscribeNativeSkip=true`, rien n’est téléchargé et l’application indique que le moteur est absent.
- Licences : transcribe.cpp, ggml, miniz et Silero VAD, toutes MIT, copiées dans `transcribe\licenses\`.

## Fonctionnement

- **Processus auxiliaire.** Le modèle (3 à 15 Go) et le pilote graphique vivent dans un processus à part, lancé avec `EndsWithApp` (il ne survit jamais à l’application). Il s’arrête après 10 minutes sans usage, à la suppression du modèle ou en cas de manque de mémoire : c’est ainsi que la mémoire est rendue.
- **Modèle gardé chargé.** Le chargement a lieu une fois ; les prises suivantes réutilisent les poids et le contexte (aucun rechargement par phrase).
- **Vrai streaming.** Chaque morceau d’audio (au moins 160 ms) est envoyé une seule fois au modèle, qui garde ses caches entre les morceaux ; la prise n’est jamais relue depuis le début. Le modèle répond le texte validé (jamais réécrit) et les mots provisoires qui le suivent. Pendant qu’il calcule, l’audio qui arrive attend et part dans le morceau suivant : un GPU rapide reçoit de petits morceaux, un processeur lent de plus gros, sans retard qui s’accumule. Au relâchement, le reste de l’audio et la fin du flux partent ensemble et le modèle répond le texte final.
- **Interruption.** « abort » est lu immédiatement par l’auxiliaire, hors de la file des requêtes, et arrête le calcul en cours ; la prise annulée ne répond rien et la suivante démarre normalement.
- **GPU puis processeur.** En mode automatique, le modèle se charge sur le GPU ; s’il n’y tient pas, il se charge sur le processeur et la réponse le dit (`note`).
- **Latence.** Chaque prise écrit dans le journal le nombre de morceaux, leur délai moyen et le délai final (jamais le texte). `TranscribeCppStreamingSession.LatencyReport` garde ces mesures pour la page des réglages.
- **Confidentialité.** L’audio et le texte restent sur le PC : seul le fichier du modèle est téléchargé, depuis Hugging Face, à un commit fixe, vérifié par taille et SHA-256.

## Modèles

Les modèles viennent du catalogue Handy (`windows/catalog/handy-models.json`, compilé dans l’application, puis mis à jour par le catalogue dynamique, voir [voice-catalog.md](voice-catalog.md)). Le moteur s’enregistre sous l’id `transcribe-cpp` dans `BuiltInEngines.All`. Il n’accepte que les familles GGUF vérifiées par la sonde Windows (`voxtral_realtime` et `voxtral`), et seulement un fichier `.gguf` sur huggingface.co épinglé à un commit, avec sa taille et son SHA-256. Les autres familles du catalogue s’affichent avec la raison « Famille de modèle pas encore prise en charge ». Une entrée ne peut apporter que des données, jamais de code ni de moteur.

Les variantes vérifiées sur la CI :

| Id (variante) | Fichier | Taille | Mode |
|---|---|---:|---|
| `voxtral-mini-4b-realtime-2602-gguf--q5-k-m` | Voxtral-Mini-4B-Realtime-2602-Q5_K_M.gguf | 3,28 Go | streaming |
| `voxtral-mini-4b-realtime-2602-gguf--q4-k-m` | Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf | 2,83 Go | streaming |
| `voxtral-small-24b-2507-gguf--q4-k-m` | Voxtral-Small-24B-2507-Q4_K_M.gguf | 14,30 Go | hors ligne, expérimental |

Chaque variante a son dossier `transcribe-<id>` dans `%LOCALAPPDATA%\PleyCompanion\Models`. Quand le fichier du catalogue est l’un de ceux épinglés dans `TranscribeCppModels.cs` (même taille et même SHA-256), l’estimation de mémoire et le mode viennent de ces valeurs vérifiées. Sinon, ils sont estimés à partir de la famille et de la taille.

Voxtral Small 24B : la mémoire nécessaire est estimée à environ 15,5 Go (poids, cache de décodage limité à 8 192 jetons, tampons). transcribe.cpp 0.5.2 charge tout le modèle sur un seul appareil (pas de répartition GPU et processeur) : sur une carte de 16 Go qui affiche aussi l’écran, il est trop juste et tourne sur le processeur, lentement. Il n’est jamais téléchargé automatiquement.

## Vérifier

```powershell
# Linux ou Windows : tests Core
dotnet test tests/OpenClicky.Core.Tests --filter "FullyQualifiedName~Speech.Transcribe"
# Windows : la sonde (dossier contenant fleurs-fr.wav et jfk.wav, échantillons de transcribe.cpp 0.5.2)
publish\win-x64\PleyCompanion.exe --pley-smoke-voxtral C:\temp\voxtral
```

La sonde écrit `results.txt` et `metrics.json` dans le dossier, et renvoie le nombre de vérifications échouées.
