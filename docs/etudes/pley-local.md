# Pley Local : un assistant gratuit qui tourne entièrement sur le PC

État : 🗄️ **abandonnée le 4 décembre 2026.** Pley Local a été livré dans la seule `0.14.0-beta.6` (PR #81), puis retiré à la demande de Pierre, que l’expérience d’un LLM local ne convainquait pas assez. Le code, le catalogue, le moteur llama.cpp, le banc (`pley-local-bench.yml`, dossier `banc/`) et l’étape d’accueil ont été supprimés ; les profils de la beta.6 sont migrés et l’application propose de supprimer les fichiers téléchargés (`windows/docs/pley-local-retire.md`). Le banc reste lisible dans l’historique Git (commit bd9b273). Les mesures ci-dessous sont gardées pour référence.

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
| Gemma 4 E2B / E4B | 2 G / 4 G effectifs | oui | Apache 2.0 | |
| Ministral 3 3B / 8B | 3 G / 8 G | oui | Apache 2.0 | bon français attendu, à mesurer |
| Granite 4.2 3B | 3 G | non | Apache 2.0 | texte seul : s’appuie sur l’OCR et l’accessibilité |
| LFM3 1.7B | 1,7 G | non | licence restreinte | jamais recommandé, mesuré pour comparaison |

Les modèles Qwen3.5 4B et 9B réfléchissent à voix haute par défaut : la demande envoie `chat_template_kwargs: {enable_thinking: false}` pour qu’une réponse parlée commence tout de suite.

### 3.3 Réduire la charge de la vision

Le banc compare, pour chaque modèle qui voit : la capture entière, la capture réduite à 768 px, la capture avec la liste des éléments d’accessibilité (rôle, nom, centre), et la liste seule sans image. Le pointage est noté deux fois : coordonnées exactes, puis après recalage sur le texte visible par l’OCR, comme le fait l’application.

## 4. Résultats du banc

Trois campagnes, le 4 décembre 2026, toutes sur des runners GitHub **sans carte graphique** (le cas le plus lent) : Windows x64 `windows-2025` (4 threads, 16 Go) et Windows ARM64 `windows-11-arm` (Cobalt 100, 4 threads). Runs : [47246249973](https://github.com/Pleymove/PleyCompanion/actions/runs/47246249973) (campagne 1), [47255614287](https://github.com/Pleymove/PleyCompanion/actions/runs/47255614287) (campagne 2), [47260634887](https://github.com/Pleymove/PleyCompanion/actions/runs/47260634887) (campagne 3). Les chiffres viennent des lignes `PLEY_BENCH_*` des journaux.

**Limite importante :** les runners x64 sont des processeurs de serveur différents d’un job à l’autre (AMD EPYC 7763, 9V45, 9V74, Intel Xeon 8573C). Les débits donnent un ordre de grandeur ; deux modèles mesurés sur deux processeurs différents ne se comparent pas au dixième près. Aucune carte graphique n’a été louée (pas de dépense sans l’accord de Pierre) : les gains Vulkan et CUDA restent **non mesurés**.

### 4.1 Ce que le banc a changé dans l’application

| Constat (campagne 1) | Décision | Effet mesuré (campagne 2) |
|---|---|---|
| Le prompt complet de l’app (9,6 ko) fait échouer la plupart des petits modèles sur les actions rapides (Qwen3.5 9B : 3/10, Gemma 4 E2B : 1/10) ; le prompt compact les réussit (10/10 et 8/10) | Prompt compact pour Pley Local (`LocalAskTurn.SystemPrompt`, testé mot pour mot contre le banc) | — |
| Aucun petit modèle ne pointe juste depuis la seule image (0 à 1 élément sur 9) | Capture **plus** liste des éléments lus par l’accessibilité de Windows et l’OCR, dans la question | Qwen3.5 4B : 8/9 ; Ministral 3 8B : 7/9 |
| Lire une capture prend de 35 à 100 s sur le processeur | Capture plafonnée à 384 jetons (`--image-max-tokens`) | Qwen3.5 4B : 101 s → 20 s par question sur l’écran, lecture 3/3 conservée |
| La première question paie la lecture du prompt et des outils : de 14 s à 4 min | Préparation dès l’appui sur la touche pour parler (`PleyLocalWarmup`), prompt stable d’une question à l’autre | Première action rapide en 1 à 7 s au lieu de 22 à 166 s |
| Une réponse sur l’écran peut se taire plus de 2 min avant le premier mot | 6 min de silence tolérées pour une réponse locale (au lieu de 120 s) | — |

### 4.2 Résultats par modèle (x64, 4 threads, sans GPU)

Français : 12 questions (campagne 1, Gemma 4 E2B en Q4_0 à la campagne 3). Actions : 10 demandes réelles avec les outils de l’app, prompt compact, après préparation. Écran : éléments montrés sur 9 (recalage sur le texte visible compris) et lectures sur 3, avec la requête réelle de l’app. Débit : génération, llama-bench. Mémoire : pointe du serveur.

| Modèle (fichier) | Français | Actions | Écran : montrer / lire | Débit | Question d’écran | Préparation | Mémoire | Verdict |
|---|---|---|---|---|---|---|---|---|
| Gemma 4 E2B (Q4_0, 3,4 Go) | 8/12 | 8/10 | 4/9 · 3/3 | 13,4 j/s | 13 s | 19 s | 3,6 Go | **Léger** (PC de 8 Go) |
| Qwen3.5 4B (Q4_K_M, 3,4 Go) | 9/12 | 10/10 | 8/9 · 3/3 | 13,5 j/s | 20 s | 60 s | 6,3 Go | **Équilibré, recommandé** |
| Qwen3.5 9B (Q4_K_M, 6,6 Go) | 10/12 | 10/10 | 6/9 · 3/3 | 6,2 j/s | 64 s | 202 s | 8,9 Go | **Le plus juste** (GPU ou 24 Go) |
| Ministral 3 8B (Q4_K_M, 6,1 Go) | 9/12 | 10/10 | 7/9 · 3/3 | 6,4 j/s | 35 s | 140 s | 11,0 Go | Facultatif (lourd) |
| Ministral 3 3B (Q4_K_M, 3,0 Go) | 8/12 | 10/10 | 6/9 · 3/3 | 14,8 j/s | 28 s | 103 s | 6,3 Go | Facultatif |
| Granite 4.2 3B (texte seul) | 8/12 | 6/10 | 9/9 · – | 14,1 j/s | 13 s | 106 s | 4,8 Go | Facultatif (ne voit pas les images) |
| Qwen3.5 2B (Q4_K_M, 1,9 Go) | 4/12 | 5/10 | 5/9 · 3/3 | 29,5 j/s | 11 s | 14 s | 3,8 Go | Facultatif (français faible) |
| Gemma 4 E4B (Q4_0, 5,2 Go) | 9/12 (Q8_0) | 8/10 | 1/9 · 3/3 | 6,8 j/s | 25 s | 66 s | 6,3 Go | Écarté (pointe mal) |
| Qwen3.5 0.8B (Q8_0) | 2/12 | 9/10 | – | 35,5 j/s | – | – | 1,8 Go | Écarté (français) |
| LFM3 1.7B (texte seul) | 7/12 | 4/10 | 2/9 · – | 35,9 j/s | – | – | 2,3 Go | Écarté (licence restreinte) |

« Préparation » : lecture du prompt et des outils au démarrage du serveur, faite pendant que la personne parle ; si elle n’est pas finie, la première question attend la fin. « Question d’écran » : temps moyen d’une réponse avec capture et liste des éléments.

### 4.3 ARM64 (Cobalt 100, 4 threads)

Génération : Qwen3.5 4B 15,0 j/s, Qwen3.5 9B 7,0 j/s, Gemma 4 E2B (Q8_0) 24,6 j/s, Ministral 3 3B 15,5 j/s, Ministral 3 8B 8,1 j/s, Qwen3.5 2B 24,1 j/s. Un PC Snapdragon reçoit donc la même recommandation que x64, avec le paquet `cpu-arm64`.

### 4.4 Moteurs

Les paquets Vulkan et CUDA 12.4 démarrent sur une machine sans carte graphique et répondent en français (repli processeur), en 2,2 s et 1,2 s. Tailles et SHA-256 des cinq paquets : `LlamaCppPins.cs`.

## 5. Recommandation

- **Moteur** : llama-server b12939 ; paquet processeur par défaut (`cpu-x64` ou `cpu-arm64`), Vulkan sur carte dédiée d’au moins 4 Go, CUDA au choix.
- **Modèle** (`LocalLlmAdvisor`, testé sur ces PC types) : PC de bureau de 16 Go sans carte graphique → **Qwen3.5 4B** ; PC de 8 Go → **Gemma 4 E2B** ; 24 Go et plus, ou carte graphique d’au moins 12 Go → **Qwen3.5 9B** ; carte de 8 Go → Qwen3.5 4B (9B ne tient pas). Un modèle facultatif se choisit à la main, jamais recommandé.
- **Requête** : prompt compact, une seule capture (celle du curseur ou la zone marquée) plafonnée à 384 jetons, liste des éléments de l’écran (80 au plus, 2,5 s au plus pour la lire), consignes variables dans la question, réponse plafonnée à 768 jetons, contexte 16 384 jetons, une conversation à la fois.
- **Voix** : Parakeet Ultra et Estelle (si le processeur a AVX2) s’installent avec l’assistant, après le même accord.

## 6. Spécification (livrée dans la PR #81)

### Core (`windows/src/OpenClicky.Core/LocalLlm/`, testé sous `windows/tests/OpenClicky.Core.Tests/LocalLlm/`)

| Fichier | Rôle |
|---|---|
| `LocalHardware.cs` | Classe le matériel lu par Windows : fabricant par identifiant PCI, carte dédiée ou intégrée, threads conseillés, lignes « détecté » en français |
| `LlamaCppEngine.cs`, `LlamaCppPins.cs` | Paquets épinglés ; installation vérifiée (hôte `github.com/ggml-org/llama.cpp` seul, SHA-256 avant ouverture, extraction qui refuse tout chemin sortant du dossier, marqueur de version) |
| `LlamaServer.cs` | Ligne de commande (`--host 127.0.0.1`, port libre, clé de 128 bits par l’environnement `LLAMA_API_KEY`, jamais en argument) ; superviseur : démarrage à la demande, `/health`, arrêt après inactivité, repli processeur si le GPU échoue, phrases d’erreur en français, journal limité aux lignes de démarrage et de panne |
| `LocalLlmCatalog.cs`, `LocalLlmPins.cs` | Catalogue des 7 modèles mesurés (section 4.2), épinglés à leur commit Hugging Face avec taille et SHA-256 |
| `LocalAskTurn.cs`, `PleyLocalWarmup.cs` | Requête d’un petit modèle (prompt compact, liste des éléments de l’écran) et préparation du serveur pendant que la personne parle |
| `LocalLlmAdvisor.cs` | Configuration recommandée et ses raisons |
| `LocalLlmSettings.cs` | `%LOCALAPPDATA%\PleyCompanion\pley-local.json` (`package`, `model`, `idleMinutes`, `contextTokens`, `threads`, `offload`), écrit atomiquement ; `shell.json` n’est pas touché |
| `PleyLocalSetup.cs` | Installation complète sous le verrou du dossier des modèles, réglage écrit seulement à la fin ; suppression |
| `PleyLocalAnswerProvider.cs`, `LocalPrompt.cs` | Le fournisseur `pleyLocal` : bail du serveur, 6 min de silence tolérées, plafond de réponse, limites affichées |

Lignes communes : `AnswerSource.PleyLocal` (`"pleyLocal"`), catalogue (« Modèle local gratuit »), routage (après les clés de la personne en mode automatique), fabrique, empreinte du test de connexion ; fil des questions (`CompanionManager.AskLane` passe la main à `CompanionManager.PleyLocal.cs`, `CompanionManager.Voice` prépare le serveur à l’appui sur la touche).

### Windows

- `LocalLlm/WindowsLocalHardware.cs` : processeur (registre), AVX2, mémoire (`GlobalMemoryStatusEx`), cartes graphiques (registre des cartes d’affichage, mémoire dédiée, identifiant PCI), espace libre.
- `LocalLlm/PleyLocalHost.cs` : superviseur créé au démarrage avec le lanceur de processus de l’application (processus lié à l’application), disponibilité relue hors du fil d’interface, arrêt à la fermeture et avant un déplacement du dossier des modèles.
- `MainWindow/SettingsPleyLocalCard.cs` : carte « Pley Local » en tête de Fournisseurs IA.

### Accueil

Étape Fournisseur IA, quand aucun fournisseur ne répond : bouton principal « Installer mon assistant gratuit », qui ouvre Fournisseurs IA sur la carte Pley Local (conseil selon le matériel, accord qui nomme chaque téléchargement et sa source, puis moteur, modèle, Parakeet Ultra et Estelle).

## 7. Critères d’acceptation

- Tests xUnit (Linux et Windows) : classement du matériel, ligne de commande toujours sur 127.0.0.1 et clé hors des arguments, superviseur (démarrage, réutilisation, inactivité, bail en cours, repli GPU, mémoire insuffisante, fichier manquant, changement de modèle), installation (SHA-256, zip-slip, marqueur), réglages, conseiller, routage sans bascule payante, demande sans réflexion.
- CI Windows verte (`windows-release.yml`).
- Vérifications manuelles de Pierre (Windows 11) : carte Pley Local, installation après accord, réponse à une question en français, question sur l’écran, « Libérer la mémoire » (le processus `llama-server.exe` disparaît du Gestionnaire des tâches), arrêt seul après le délai, suppression, aucun port ouvert hors 127.0.0.1 (`netstat -ano | findstr LISTENING`).

## 8. Risques et questions ouvertes

- Les petits modèles se trompent plus souvent : la carte et l’accueil le disent, et la personne peut garder Claude comme secours.
- Antivirus et SmartScreen : `llama-server.exe` est un exécutable téléchargé, non signé par PleyCompanion. Un antivirus peut le bloquer : la phrase d’erreur le dit, sans promettre l’absence d’avertissement.
- Le gain Vulkan et CUDA n’est pas mesuré (pas de GPU sur les runners gratuits). Pierre peut le mesurer sur son PC.
- Les runners du banc sont des processeurs de serveur : un portable de bureau (DDR4, 4 à 8 cœurs) sera probablement plus lent, surtout sur la préparation (60 s pour Qwen3.5 4B au banc). À mesurer sur le PC de Pierre.
- La liste des éléments relit l’écran (OCR) en plus de la lecture déjà lancée pour le recalage du pointeur : un partage de cette lecture est une optimisation possible.
- En conversation continue (mains libres), la préparation ne part pas à l’appui d’une touche : la première question paie la lecture du prompt.
- Mise à jour du moteur : une nouvelle version de llama.cpp demande un nouveau passage du banc ; les anciens dossiers sont repérés (`LlamaCppInstaller.StaleFolders`) pour être nettoyés.

## 9. Sources

- llama.cpp, release b12939 et documentation de llama-server (`tools/server/README.md`), consultées le 4 décembre 2026.
- Fiches Hugging Face des modèles candidats (dépôts dans `banc/candidats.json`), lues par le banc à travers l’API Hugging Face au moment du run.
