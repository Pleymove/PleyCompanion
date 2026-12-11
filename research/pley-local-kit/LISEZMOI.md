# Kit de mesure Pley Local (décembre 2026)

Ce kit mesure un LLM local sur **ton** PC, avec la vraie carte graphique, pour vérifier ce que le rapport n’a pas pu mesurer dans le cloud (aucun GPU là-bas). Il ne modifie pas PleyCompanion et n’envoie aucune donnée : tu renvoies toi-même le zip de résultats dans le fil.

## Ce qu’il fait

1. Il relève le matériel (processeur, mémoire, carte graphique, pilote, secteur ou batterie) sans rien changer.
2. Il télécharge llama.cpp b13146 (paquet CUDA si la carte est NVIDIA) et les modèles choisis, depuis GitHub et Hugging Face, puis vérifie la taille et le SHA-256 de chaque fichier (`pins.json`).
3. Il lance `llama-server` **sur 127.0.0.1 seulement**, avec une clé aléatoire, et mesure plusieurs réglages :
   - processeur seul ;
   - réglage automatique de llama.cpp (`-fit on`) ;
   - experts MoE en mémoire vive (`-cmoe`, l’équivalent de `LLAMA_ARG_CPU_MOE=1`) ;
   - la même chose avec le cache d’experts de 9 000 Mio (`--moe-cache-mib 9000`, l’équivalent de `LLAMA_ARG_MOE_CACHE_MIB=9000`) ;
   - réglage automatique avec un cache de 6 000 Mio ;
   - pour Qwen4 : le meilleur réglage avec MTP (2 jetons anticipés) ;
   - le meilleur réglage avec 65 536 jetons de contexte et un cache KV en q8_0.
4. Pour chaque réglage : temps de chargement, premier jeton à chaud et sans cache, vitesse de lecture du prompt, génération avec des prompts **répétés** et **variables**, génération longue, mémoire du serveur, pic de VRAM, charge du processeur et de la carte.
5. Avec le meilleur réglage : les cas de qualité de PleyCompanion (français, rédaction, consignes, raisonnement, JSON, outils **simulés**, enchaînements d’outils, captures d’écran). Aucune action n’est exécutée sur le PC : les résultats d’outils sont inventés par le kit.
6. Avec `-AvecVoix` : Estelle (Pocket TTS, mêmes fichiers que PleyCompanion) parle en boucle pendant la génération.

## Avant de lancer

- Branche le chargeur et choisis le mode d’alimentation « Performances ». Ferme les jeux et les applications lourdes.
- Place libre : environ **60 Go** pour la liste par défaut (Qwen4 35B-A3B en Q4_K_M fait 35 Go à lui seul ; la version IQ2_XXS ajoute 12 Go et partage la même table engram), **125 Go** avec `-Modeles tout`.
- Durée : 15 à 30 minutes de téléchargement selon le réseau, puis 45 à 90 minutes de mesures.
- **Règles de l’entreprise** : le kit utilise le proxy et les certificats de Windows tels qu’ils sont. Il ne désactive aucune vérification et ne demande pas de droits administrateur. Si un téléchargement, un exécutable ou l’exécution de scripts est bloqué (Zscaler, antivirus, stratégie de groupe), **ne contourne pas le blocage** : lance le kit sur un PC où c’est permis, ou demande l’accès. Vérifie d’abord avec `Get-ExecutionPolicy -List` : si une ligne `MachinePolicy` ou `UserPolicy` est définie, c’est ton entreprise qui décide.

## Lancer

Dans PowerShell, depuis ce dossier :

```powershell
Unblock-File .\Lancer-BancPleyLocal.ps1
.\Lancer-BancPleyLocal.ps1 -Dossier D:\PleyLocalBench
```

Si PowerShell refuse les scripts non signés et que ton entreprise le permet, ouvre une session PowerShell et tape d’abord `Set-ExecutionPolicy -Scope Process RemoteSigned` (cela ne vaut que pour cette fenêtre).

**Conseil** : commence par un essai de 10 à 20 minutes avec un seul petit modèle, pour vérifier que les téléchargements, le moteur et la carte graphique fonctionnent sur ton PC :

```powershell
.\Lancer-BancPleyLocal.ps1 -Dossier D:\PleyLocalBench -Modeles qwen3.5-4b -Essai
```

Puis lance la vraie série (la commande ci-dessus sans `-Modeles` ni `-Essai`, avec `-AvecVoix`).

Options utiles :

| Option | Effet |
|---|---|
| `-Modeles qwen4-35b-a3b,qwen4-35b-a3b-iq2xxs,gpt-oss-20b,qwen3.5-4b` | Liste par défaut. La version IQ2_XXS de Qwen4 (11,9 Go) tient **entière** dans 16 Go de VRAM : c’est l’alternative au déport des experts en RAM. `tout` ajoute qwen4-35b-a3b-iq4xs, qwen3.6-35b-a3b, gemma-4-26b-a4b et qwen3.5-9b. |
| `-AvecVoix` | Estelle parle en boucle pendant une série de mesures. |
| `-Moteur cuda12` / `cuda13` / `vulkan` / `cpu` | Force un paquet (par défaut : CUDA 13.5 si le pilote le permet, sinon CUDA 12.4). Pour comparer CUDA et Vulkan, relance avec `-Moteur vulkan -SansQualite`. |
| `-Essai` | Un seul réglage, une mesure de chaque sorte et 13 cas de qualité : 10 à 20 minutes. |
| `-Rapide` | Moins de réglages (pas de processeur seul, pas de 65 536 jetons). |
| `-SansQualite` | Vitesse seulement. |
| `-HorsLigne` | Aucun téléchargement : les fichiers doivent déjà être dans le dossier. |

Pendant la série « voix », tu peux aussi dicter avec Voxtral dans le Bloc-notes : le kit enregistre la vitesse du LLM au même moment.

## Après

Le kit écrit `resultats-AAAAMMJJ-HHMM\resume.md`, `resultats.json`, les journaux, et un zip du même nom. Le nom d’utilisateur Windows est remplacé par `<utilisateur>` dans les fichiers. Renvoie le zip dans le fil PleyCompanion.

Pour tout effacer : supprime le dossier choisi avec `-Dossier`. Rien d’autre n’est installé.

## Vérifié

- Syntaxe et déroulé complet vérifiés avec un faux serveur sous PowerShell 7 (Linux).
- Déroulé réel sur un runner GitHub Windows Server 2025 **sans GPU** avec Windows PowerShell 5.1, Qwen3.5 4B et Estelle, en mode `-Essai` : voir le rapport. La série complète n’y tient pas : sans GPU, elle dépasse 2 heures et le runner perd le contact.
- **Pas encore vérifié sur une carte NVIDIA** : c’est précisément ce que ton PC apportera.
