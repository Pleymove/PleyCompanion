# Pley Local : un assistant gratuit qui tourne entièrement sur le PC

État : 🚧 étude et première intégration en cours (mission du 4 décembre 2026, PR #81 vers `integration/0.14`). Les mesures du banc sont ajoutées à la section 4 dès que le run GitHub Actions est terminé. **Aucun modèle n’est recommandé avant ces mesures.**

## 1. Objectif

Un collègue de Pierre installe PleyCompanion, appuie sur « Installer mon assistant gratuit », accepte le téléchargement, et peut parler à l’assistant sans compte, sans clé API, sans abonnement, et sans installer Ollama, LM Studio, Python ou Docker. L’assistant reste honnête sur ses limites et ne bascule jamais de lui-même vers un service payant.

## 2. Existant

- Fournisseurs IA (`windows/src/OpenClicky.Core/Providers/`) : une source principale et un secours choisis par la personne (`ProviderRoute.cs`), jamais d’autre service payant derrière son dos. Ollama, LM Studio et « votre serveur » sont déjà acceptés comme serveurs compatibles OpenAI (`AnswerProviderFactory.cs`, `OpenAIChatAnswerProvider.cs`), mais la personne doit les installer et les régler elle-même.
- Catalogue vocal (`Core/Speech/Catalog/`) : modèles épinglés par commit, taille et SHA-256, téléchargement qui reprend (`ResumableDownload`, `GgufDownload`), verrou du dossier des modèles (`ModelStorage.TryBeginModelWork`).
- Compréhension de l’écran : OCR Windows et UI Automation donnent déjà le texte visible et les éléments de l’écran ; le pointage `[POINT:x,y:label|texte visible]` se recale sur le texte lu par l’OCR (`Core/Pointing/`).
- Le prompt réel de l’assistant (environ 9 600 caractères) et ses 21 actions rapides forment un préfixe d’environ 6 500 jetons : sur un processeur, sa mise en cache par llama-server compte autant que la vitesse du modèle.

## 3. Options étudiées

### 3.1 Moteur

| Option | Avantages | Limites | Retenue |
|---|---|---|---|
| **llama-server (llama.cpp), processus auxiliaire** | MIT ; binaires Windows officiels (x64, ARM64, Vulkan, CUDA) ; API compatible OpenAI avec streaming, images (`--mmproj`) et outils (`--jinja`) ; écoute réglable sur 127.0.0.1 avec clé ; aucun runtime à installer | ~25 à 40 Mo à télécharger, un processus de plus | **Oui** |
| Ollama ou LM Studio fournis avec l’app | Interface connue | Installation séparée, service qui reste en mémoire, mises à jour hors de notre contrôle ; c’est précisément ce que Pierre ne veut pas imposer | Non (restent possibles comme fournisseurs existants) |
| llama.cpp lié dans le processus (P/Invoke) | Pas de processus | Un plantage du moteur ferme l’application ; Core n’accepte pas de P/Invoke ; mises à jour du moteur plus risquées | Non |
| ONNX Runtime GenAI / DirectML | Bon sur certains GPU | Peu de modèles multimodaux récents avec outils, formats et licences à vérifier un par un | Non pour l’instant |

Version épinglée : **llama.cpp b12939** (3 décembre 2026, commit `0df4073`). Paquets Windows relevés le 4 décembre 2026 en téléchargeant les archives publiées (taille et SHA-256 calculés sur les fichiers, inscrits dans `Core/LocalLlm/LlamaCppPins.cs`) :

| Paquet | Archive(s) | Téléchargement | Décompressé |
|---|---|---|---|
| Processeur x64 | `llama-b12939-bin-win-cpu-x64.zip` | 25,6 Mo | 67 Mo |
| Processeur ARM64 | `llama-b12939-bin-win-cpu-arm64.zip` | 13,5 Mo | |
| Vulkan x64 (AMD, Intel Arc, NVIDIA) | `llama-b12939-bin-win-vulkan-x64.zip` | 38,1 Mo | 109 Mo |
| CUDA 12.4 x64 (NVIDIA) | `llama-b12939-bin-win-cuda-12.4-x64.zip` + `cudart-llama-bin-win-cuda-12.4-x64.zip` | 767 Mo | 876 Mo + bibliothèques CUDA |

Le paquet processeur contient une bibliothèque par génération de processeur (SSE4.2, Haswell/AVX2, Alder Lake, Zen 4…) : llama.cpp choisit seul la bonne au démarrage. Vulkan est le choix par défaut sur carte dédiée : 20 fois plus léger que CUDA, il fonctionne sur les trois fabricants. CUDA reste proposé à la main pour une carte NVIDIA.

### 3.2 Modèles candidats

Mesurés par le banc (`docs/etudes/pley-local/banc/candidats.json`), quantification Q4_K_M sauf mention :

| Modèle | Paramètres | Vision | Licence | Remarque |
|---|---|---|---|---|
| Qwen3.5 0.8B | 0,8 G | oui | Apache 2.0 | plancher : PC à 8 Go |
| Qwen3.5 2B | 2 G | oui | Apache 2.0 | |
| Qwen3.5 4B | 4 G | oui | Apache 2.0 | candidat principal annoncé par Pierre |
| Qwen3.5 9B | 9 G | oui | Apache 2.0 | carte graphique ou 16 Go et plus |
| Gemma 4 E2B / E4B | 2 G / 4 G effectifs | oui | Gemma | |
| Ministral 3 3B / 8B | 3 G / 8 G | oui | Apache 2.0 | bon français attendu, à mesurer |
| Granite 4.2 3B | 3 G | non | Apache 2.0 | texte seul : s’appuie sur l’OCR et l’accessibilité |
| LFM3 1.7B | 1,7 G | non | licence restreinte | jamais recommandé, mesuré pour comparaison |

Les modèles Qwen3.5 4B et 9B réfléchissent à voix haute par défaut : la demande envoie `chat_template_kwargs: {enable_thinking: false}` pour qu’une réponse parlée commence tout de suite.

### 3.3 Réduire la charge de la vision

Le banc compare, pour chaque modèle qui voit : la capture entière, la capture réduite à 768 px, la capture avec la liste des éléments d’accessibilité (rôle, nom, centre), et la liste seule sans image. Le pointage est noté deux fois : coordonnées exactes, puis après recalage sur le texte visible par l’OCR, comme le fait l’application.

## 4. Résultats du banc

**En attente du run GitHub Actions** (workflow `pley-local-bench.yml`). Configurations mesurées, toutes sans GPU (le cas le plus lent) :

- Windows x64, 4 processeurs, 16 Go (runner `windows-2025`) : qualité et vitesse, 2 et 4 threads ;
- Windows ARM64, 4 processeurs, 16 Go (runner `windows-11-arm`) : vitesse et français ;
- démarrage des paquets Vulkan et CUDA sur une machine sans carte graphique (le repli sur le processeur doit fonctionner).

Aucune carte graphique n’a été louée pour le banc (pas de dépense sans l’accord de Pierre). Les gains Vulkan et CUDA restent donc **non mesurés** ; le conseiller ne les annonce que comme « nettement plus rapide », sans chiffre.

## 5. Recommandation (provisoire, avant mesures)

- Moteur : llama-server b12939, paquet processeur par défaut, Vulkan sur carte dédiée d’au moins 4 Go, CUDA à la main.
- Modèle : choisi par le conseiller parmi les **seuls modèles mesurés**, d’après la mémoire vive (4 Go laissés à Windows), la mémoire vidéo (1 Go laissé à l’affichage) et la vitesse mesurée ramenée au nombre de cœurs du PC (au moins 6 jetons par seconde pour une conversation confortable).
- Contexte 16 384 jetons, une seule conversation à la fois, réponse locale plafonnée à 768 jetons.

## 6. Spécification (livrée dans la PR #81)

### Core (`windows/src/OpenClicky.Core/LocalLlm/`, testé sous `windows/tests/OpenClicky.Core.Tests/LocalLlm/`)

| Fichier | Rôle |
|---|---|
| `LocalHardware.cs` | Classe le matériel lu par Windows : fabricant par identifiant PCI, carte dédiée ou intégrée, threads conseillés, lignes « détecté » en français |
| `LlamaCppEngine.cs`, `LlamaCppPins.cs` | Paquets épinglés ; installation vérifiée (hôte `github.com/ggml-org/llama.cpp` seul, SHA-256 avant ouverture, extraction qui refuse tout chemin sortant du dossier, marqueur de version) |
| `LlamaServer.cs` | Ligne de commande (`--host 127.0.0.1`, port libre, clé de 128 bits par l’environnement `LLAMA_API_KEY`, jamais en argument) ; superviseur : démarrage à la demande, `/health`, arrêt après inactivité, repli processeur si le GPU échoue, phrases d’erreur en français, journal limité aux lignes de démarrage et de panne |
| `LocalLlmCatalog.cs`, `LocalLlmPins.cs` | Catalogue des modèles avec mesures ; vide tant que le banc n’a pas mesuré |
| `LocalLlmAdvisor.cs` | Configuration recommandée et ses raisons |
| `LocalLlmSettings.cs` | `%LOCALAPPDATA%\PleyCompanion\pley-local.json` (`package`, `model`, `idleMinutes`, `contextTokens`, `threads`, `offload`), écrit atomiquement ; `shell.json` n’est pas touché |
| `PleyLocalSetup.cs` | Installation complète sous le verrou du dossier des modèles, réglage écrit seulement à la fin ; suppression |
| `PleyLocalAnswerProvider.cs`, `LocalPrompt.cs` | Le fournisseur `pleyLocal` : bail du serveur, plafond de réponse, limites affichées |

Lignes communes : `AnswerSource.PleyLocal` (`"pleyLocal"`), catalogue (« Modèle local gratuit »), routage (après les clés de la personne en mode automatique), fabrique, empreinte du test de connexion.

### Windows

- `LocalLlm/WindowsLocalHardware.cs` : processeur (registre), AVX2, mémoire (`GlobalMemoryStatusEx`), cartes graphiques (registre des cartes d’affichage, mémoire dédiée, identifiant PCI), espace libre.
- `LocalLlm/PleyLocalHost.cs` : superviseur créé au démarrage avec le lanceur de processus de l’application (processus lié à l’application), disponibilité relue hors du fil d’interface, arrêt à la fermeture et avant un déplacement du dossier des modèles.
- `MainWindow/SettingsPleyLocalCard.cs` : carte « Pley Local » en tête de Fournisseurs IA.

### Accueil (étape suivante)

Bouton « Installer mon assistant gratuit » dans l’étape Fournisseur IA quand aucun fournisseur ne répond : même accord, même installation (`PleyLocalSetup`), puis les modèles vocaux locaux recommandés (Parakeet, Estelle) par le catalogue vocal existant. À faire une fois le catalogue rempli, avec le fil d’intégration qui possède l’accueil.

## 7. Critères d’acceptation

- Tests xUnit (Linux et Windows) : classement du matériel, ligne de commande toujours sur 127.0.0.1 et clé hors des arguments, superviseur (démarrage, réutilisation, inactivité, bail en cours, repli GPU, mémoire insuffisante, fichier manquant, changement de modèle), installation (SHA-256, zip-slip, marqueur), réglages, conseiller, routage sans bascule payante, demande sans réflexion.
- CI Windows verte (`windows-release.yml`).
- Vérifications manuelles de Pierre (Windows 11) : carte Pley Local, installation après accord, réponse à une question en français, question sur l’écran, « Libérer la mémoire » (le processus `llama-server.exe` disparaît du Gestionnaire des tâches), arrêt seul après le délai, suppression, aucun port ouvert hors 127.0.0.1 (`netstat -ano | findstr LISTENING`).

## 8. Risques et questions ouvertes

- Les petits modèles se trompent plus souvent : la carte et l’accueil le disent, et la personne peut garder Claude comme secours.
- Antivirus et SmartScreen : `llama-server.exe` est un exécutable téléchargé, non signé par PleyCompanion. Un antivirus peut le bloquer : la phrase d’erreur le dit, sans promettre l’absence d’avertissement.
- Le gain Vulkan et CUDA n’est pas mesuré (pas de GPU sur les runners gratuits). Pierre peut le mesurer sur son PC.
- Mise à jour du moteur : une nouvelle version de llama.cpp demande un nouveau passage du banc ; les anciens dossiers sont repérés (`LlamaCppInstaller.StaleFolders`) pour être nettoyés.

## 9. Sources

- llama.cpp, release b12939 et documentation de llama-server (`tools/server/README.md`), consultées le 4 décembre 2026.
- Fiches Hugging Face des modèles candidats (dépôts dans `banc/candidats.json`), lues par le banc à travers l’API Hugging Face au moment du run.
