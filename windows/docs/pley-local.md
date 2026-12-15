# Pley Local (expérimental)

Pley Local est l’assistant qui répond sur ce PC, sans compte, sans clé et sans Internet une fois installé. PleyCompanion télécharge et démarre lui-même le moteur [llama.cpp](https://github.com/ggml-org/llama.cpp) et le modèle : ni Ollama, ni LM Studio, ni Python.

Historique : livré dans la 0.14.0-beta.6 (PR #81), retiré dans la beta.7 (PR #82), **réintroduit en expérimental le 11 décembre 2026** à la demande de Pierre, après l’étude du 10 décembre (Qwen4 35B-A3B, modèles à experts, llama.cpp b13146, CUDA). Le code repart de celui de la beta.6, mis à jour.

## Où le trouver

Paramètres › Fournisseurs IA › **Pley Local (expérimental)**. La carte lit le matériel, propose une configuration, télécharge après accord, puis montre l’état du moteur, le placement en mémoire, le dernier temps de chargement, « Tester », « Libérer la mémoire », « Changer de modèle » et « Supprimer ». Pour qu’il réponde : choisir « Pley Local » comme fournisseur principal en haut de la page.

## Profils

| PC | Moteur | Modèle conseillé | Placement |
|---|---|---|---|
| Carte NVIDIA ≥ 8 Go et ≥ 32 Go de mémoire vive | CUDA 12.4 (CUDA 13.5 pour une RTX 50 avec pilote ≥ 580) | Qwen4 35B-A3B (UD-Q4_K_M, 35,2 Go en deux parties + 0,9 Go de vision) | Experts en mémoire vive (`--cpu-moe`), cache d’experts sur la carte (`--moe-cache-mib` = mémoire vidéo − 7 400 Mo, à partir de 1 Go), sinon placement automatique (`--fit on`) |
| Carte NVIDIA ≥ 14 Go et ≥ 16 Go de mémoire vive | idem | Qwen4 35B-A3B compact (UD-IQ2_XXS, 23,4 Go en deux parties) | Tout sur la carte (`--fit on`) |
| Autres PC | Vulkan ou processeur (beta.6) | Gemma 4 E2B, Qwen3.5 4B ou 9B, selon le banc de décembre | Comme en beta.6 |

Options communes de Qwen4 (vérifiées sur b13146 par le banc) : `-fa on -ot per_layer_token_embd=CPU --load-mode mmap --lazy-mode on --reasoning off --cache-reuse 256`, contexte 32 768. La 2e partie (table engram, 11,5 Go, identique pour les deux quantifications) reste sur le processeur et n’est lue qu’à la demande : un SSD est nécessaire.

Repli au démarrage : si le cache d’experts ne tient pas, llama.cpp place lui-même (`--fit on`) ; si la carte refuse, le processeur prend le relais (`--device none`), et la carte le dit.

## Réglages (`%LOCALAPPDATA%\PleyCompanion\pley-local.json`)

`package`, `model`, `idleMinutes`, `contextTokens`, `threads`, `offload` (`auto` ou `none`) comme en beta.6, plus `moeCacheMib` : la taille du cache d’experts en Mo, choisie à l’installation d’après la mémoire vidéo. `0` ou absent : placement automatique. Modifiable à la main pour comparer, l’application relit le fichier au démarrage.

## Sécurité et confidentialité

- Le moteur n’écoute que `127.0.0.1`, sur un port libre, avec une clé aléatoire passée par l’environnement à chaque démarrage. Aucune option de modèle ne peut changer l’adresse, le port ou la clé (refusé dans `LlamaServerCommand`).
- Téléchargements : moteur depuis les releases GitHub de ggml-org, modèles depuis Hugging Face à un commit fixe, chaque fichier vérifié par sa taille et son SHA-256. Ils passent par le proxy choisi dans Paramètres, sans aucun contournement.
- Rien de ce que la personne dit ou montre n’entre dans le journal : seules les lignes de démarrage et de panne du moteur y sont gardées.
- `llama-server.exe` n’est pas signé par PleyCompanion : un antivirus ou une règle d’entreprise peut le bloquer. L’application le dit sans chercher à contourner.

## Réseau qui refuse le téléchargement

Sur un réseau d’entreprise, un filtre (Zscaler par exemple) peut refuser Hugging Face (HTTP 403), alors que les mêmes adresses répondent normalement sans jeton depuis GitHub Actions (vérifié le 11 décembre 2026 sous Linux et Windows : redirection vers `us.aws.cdn.hf.co`, dépôt public non restreint). PleyCompanion le dit et nomme le filtre quand il se présente, sans jamais le contourner. Deux voies : une autorisation du service informatique pour `huggingface.co` et `cdn.hf.co`, ou les fichiers placés à la main dans le dossier du modèle (« Ouvrir le dossier du modèle »), vérifiés par taille et SHA-256 à l’installation.

Depuis la 0.14.0-beta.11, les fichiers Qwen4 ont une source de secours officielle : le même dépôt `unsloth/Qwen4-35B-A3B-GGUF` sur ModelScope (modelscope.cn), épinglé au commit `926874980b8d`. Les cinq fichiers y ont exactement la même taille et le même SHA-256 (vérifié le 11 décembre 2026 en CI, Linux et Windows). ModelScope n’est demandé que si Hugging Face refuse ou ne répond pas avant le premier octet ; un téléchargement commencé reprend là où il s’était arrêté, et le fichier reçu passe par la même vérification. Si les deux sources sont refusées, le message le dit (« refuse les deux sources officielles du modèle ») avec les deux réponses, nomme le filtre quand il se présente, et renvoie vers le service informatique (`huggingface.co`, `cdn.hf.co` ou `modelscope.cn`) ou vers le dépôt à la main. Aucun miroir non officiel, aucune copie des poids sur GitHub (limite de 2 Go par fichier, et ce serait choisir un hôte pour échapper au filtre).

Depuis la 0.14.0-beta.12, le téléchargement suit la même route réseau que le reste de l'application (proxy de Windows, script PAC et liste de secours compris, ou proxy réglé dans Fournisseurs avancés, session Windows si elle est activée), avec un User-Agent honnête (`PleyCompanion-Windows/<version> (model download)`, jamais celui d'un navigateur). Un refus affiche l'adresse refusée sans ses paramètres, la route (proxy ou directe) et le titre et les premiers mots de la page de refus (adresses e-mail masquées), à transmettre au service informatique. Pour savoir si le filtre bloque le fichier lui-même ou seulement l'application, ouvrir l'adresse directe d'un fichier dans le navigateur : si le navigateur est refusé aussi, seule une autorisation du service informatique peut aider.

## Conversation et longueur des réponses

Contexte : 32 768 jetons pour Qwen4 (`--ctx-size` explicite, une seule conversation à la fois, `--fit` ne le réduit pas). L'historique transmis est celui des autres fournisseurs : les 10 derniers échanges. Depuis la 0.14.0-beta.13, le prompt système est celui du banc suivi de `LocalAskTurn.ConversationLines` (suivre la conversation, développer quand on le demande), le mode écrit ajoute une consigne dans la question (le prompt système reste fixe pour le cache du serveur), et une réponse locale est plafonnée à 1 536 jetons au lieu de 768. Le raisonnement reste désactivé (`--reasoning off`) : il retarderait le premier mot parlé.

## Mise à jour depuis une bêta précédente

Le moteur passe de b12939 à b13146 : un moteur installé en beta.6 n’est plus utilisé, et l’assistant local ne répond pas tant que « Installer » ou « Utiliser ce modèle » n’a pas été relancé (seul le moteur est retéléchargé, les modèles déjà présents sont gardés). Rien n’est réactivé en silence.

## Ce qui reste à mesurer

Sur le PC de Pierre (portable RTX 4090 16 Go) : vitesse de génération avec et sans Estelle et la dictée, premier mot à chaud, chargement, mémoire, et justesse des actions rapides. Voir le rapport de l’étude dans les fichiers du projet (`pley-local-2026-12/rapport.md`).
