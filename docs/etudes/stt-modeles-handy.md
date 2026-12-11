# Modèles de reconnaissance vocale du catalogue Handy

Étude rattachée à la Mission 2 de la 0.14 (Voxtral en temps réel par transcribe.cpp). Elle compare, pour le français et sous Windows, les modèles que Handy publie au format GGUF, et dit lesquels mériteraient d’être proposés dans PleyCompanion. Elle ne change pas le modèle recommandé.

## 1. Objectif

Pierre veut pouvoir choisir d’autres modèles que Parakeet Ultra (Qwen3-ASR, Canary, Cohere Transcribe, Nemotron Streaming, Granite Speech, Whisper Large v3…) en sachant ce qu’ils valent en français, ce qu’ils demandent comme matériel et sous quelle licence, sans perdre Parakeet Ultra comme recommandation tant qu’aucune comparaison ne le justifie.

## 2. Existant

- Parakeet Ultra, Parakeet V3, Canary 180M Flash, Whisper (Turbo, Small, Base, Tiny), Parakeet V2 et Moonshine tournent avec sherpa-onnx (`windows/src/OpenClicky.Core/Speech/VoiceModelCatalog.cs`). Parakeet Ultra est le modèle recommandé.
- La Mission 2 ajoute le moteur transcribe.cpp 0.5.2 (MIT), embarqué avec ses backends processeur et Vulkan (`windows/src/OpenClicky.Windows/TranscribeNative.targets`), et trois modèles Voxtral (`windows/src/OpenClicky.Core/Speech/Transcribe/`).
- La Mission 1 (catalogue dynamique) lit le catalogue public de Handy, paquet npm `@handy-computer/models` (`windows/catalog/handy-models.json`, version 0.3.0, 76 modèles), et le convertit en entrées PleyCompanion. Le moteur transcribe.cpp n’accepte que les familles GGUF vérifiées sur la CI Windows (`TranscribeCppEngineFacts.Families`, aujourd’hui `voxtral_realtime` et `voxtral`).

## 3. Mesures publiées

Toutes les valeurs ci-dessous sont **celles de Handy**, lues dans `handy-models.json` 0.3.0 (champs `results` et `benchmarks`). PleyCompanion ne les a pas mesurées lui-même.

Conditions de Handy :

- **Erreurs** : taux d’erreur sur les mots (WER), FLEURS français, partie test, quantification Q8_0, transcribe.cpp. Plus bas est meilleur.
- **Vitesse** : multiple du temps réel (10 = dix secondes d’audio lues en une seconde), sur un portable AMD Ryzen 7 4750U, d’une part sur le processeur, d’autre part avec Vulkan sur sa carte graphique intégrée (Radeon). Ni GPU NVIDIA, ni RTX : aucune mesure publiée ne correspond au PC de Pierre.
- **Taille** : fichier Q8_0. Les variantes Q5_K_M ou Q4_K_M sont plus petites, sans mesure de précision publiée pour toutes.

| Modèle | Erreurs FLEURS fr | Vitesse processeur | Vitesse Vulkan (GPU intégré) | Taille Q8_0 | Streaming | Licence |
|---|---:|---:|---:|---:|---|---|
| Voxtral Small 24B 2507 | 3,86 % | non mesurée | non mesurée | 25,8 Go | non | Apache 2.0 |
| Voxtral Mini 3B 2507 | 4,51 % | 0,56 × | 1,09 × | 5,0 Go | non | Apache 2.0 |
| Qwen3-ASR 1.7B | 4,52 % | 2,5 × | 4,1 × | 2,2 Go | non | Apache 2.0 |
| **Parakeet Ultra** | **4,66 %** | **13,3 ×** | **23 ×** | **0,74 Go** | non | CC-BY 4.0 |
| Canary 1B v2 | 5,09 % | 8,3 × | 14,1 × | 1,1 Go | non | CC-BY 4.0 |
| Cohere Transcribe 03-2026 | 5,23 % | 4,3 × | 8,1 × | 2,4 Go | non | Apache 2.0 |
| Parakeet TDT 0.6B v3 | 5,30 % | 13,7 × | 25,1 × | 0,74 Go | non | CC-BY 4.0 |
| Whisper Large v3 | 5,39 % | 0,97 × | 2,0 × | 1,7 Go | non | Apache 2.0 |
| Whisper Large v3 Turbo | 5,51 % | 1,4 × | 3,1 × | 0,89 Go | non | Apache 2.0 |
| Voxtral Mini 4B Realtime 2602 | 6,29 % | 0,59 × | 0,76 × | 4,7 Go | **oui** | Apache 2.0 |
| Granite Speech 4.1 2B | 7,61 % | 2,8 × | 4,6 × | 2,6 Go | non | Apache 2.0 |
| Qwen3-ASR 0.6B | 7,76 % | 5,3 × | 9,7 × | 0,85 Go | non | Apache 2.0 |
| Canary 180M Flash | 8,53 % | 21,7 × | 33,1 × | 0,22 Go | non | CC-BY 4.0 |
| Nemotron 3.5 ASR Streaming 0.6B | 10,78 % | 10,6 × | 17,1 × | 0,75 Go | **oui** | licence NVIDIA propre (« other ») |
| Whisper Small | 13,30 % | 5,9 × | 11,7 × | 0,27 Go | non | Apache 2.0 |

Modèles du catalogue sans mesure française : **non évalués** ici (par exemple Parakeet Unified English, anglais seulement).

Remarques sur ces chiffres :

- Le Parakeet Ultra mesuré par Handy est sa conversion GGUF Q8_0. PleyCompanion utilise aujourd’hui sa version sherpa-onnx : même modèle, autre moteur et autre quantification, donc pas exactement le même résultat. Une mesure de nos deux versions sur les mêmes phrases reste à faire.
- Les écarts de moins d’un demi-point (4,51 à 4,66 % par exemple) sont du même ordre que l’intervalle de confiance que Handy publie (`ciLower`) : ils ne départagent pas les modèles.
- La vitesse « Vulkan » est celle d’une carte graphique intégrée de 2020. Une carte dédiée récente sera bien plus rapide, mais de combien n’est pas publié : **non évalué**.

## 4. Analyse

1. **Parakeet Ultra reste le meilleur compromis pour le français.** Il est dans le groupe de tête en précision (4,66 %, à moins de 0,2 point des trois modèles devant lui) et 5 à 25 fois plus rapide qu’eux sur le processeur, pour un fichier 3 à 30 fois plus petit. Aucun résultat publié ne justifie de le remplacer comme recommandation.
2. **Voxtral Mini 4B Realtime n’est pas plus précis** (6,29 % contre 4,66 %), et sur un processeur ou une carte intégrée il est **plus lent que le temps réel** (0,59 × et 0,76 ×) : la dictée prendrait du retard sur la voix. Son intérêt est ailleurs : c’est le seul modèle multilingue précis qui écrit les mots **pendant** qu’on parle, sans relire la prise. Il a sa place comme option « temps réel » pour les PC équipés d’une carte graphique dédiée, ce qui correspond à la description de Handy (« Best on Apple Silicon or discrete GPUs »).
3. **Voxtral Small 24B** est le plus précis publié (3,86 %), mais il pèse 14,3 Go en Q4_K_M, ne fait pas de streaming et sa vitesse n’est pas mesurée. Il reste « Expérimental · matériel puissant », sans téléchargement automatique. Avec son cache de décodage et ses tampons, il dépasse vraisemblablement 16 Go de mémoire vidéo (estimation de `HardwareFit`, environ 15,5 Go hors affichage) : il n’est pas présenté comme compatible avec une RTX 4090 Laptop de 16 Go, et tournerait alors sur le processeur, lentement.
4. **Candidats à proposer ensuite**, dans l’ordre :
   - **Canary 1B v2** (5,09 %, 8,3 × sur processeur, 1,1 Go, CC-BY 4.0) : rapide et précis, 25 langues.
   - **Qwen3-ASR 1.7B** (4,52 %, 2,5 × sur processeur, 2,2 Go, Apache 2.0) : aussi précis que Parakeet Ultra, plus lent ; intéressant avec un GPU.
   - **Cohere Transcribe** (5,23 %, 4,3 ×, Apache 2.0).
   - **Whisper Large v3 Turbo** existe déjà en sherpa-onnx dans PleyCompanion (Whisper Turbo) : pas de doublon utile.
5. **À écarter pour le français** : Nemotron 3.5 Streaming (10,78 %, licence NVIDIA propre à relire avant toute distribution), Granite Speech (7,61 %, six langues), Whisper Small et plus petits (au-delà de 13 %). Canary 1B (première version) est sous licence non commerciale (CC-BY-NC 4.0) : jamais proposé par défaut.

## 5. Recommandation

- **Garder Parakeet Ultra comme modèle recommandé.**
- Proposer Voxtral Mini 4B Realtime (Q5_K_M, et Q4_K_M plus léger) comme option « temps réel », avec l’estimation matérielle sur la carte du modèle et la mention « GPU conseillé ».
- Garder Voxtral Small 24B en « Expérimental · matériel puissant », sans téléchargement automatique.
- Activer ensuite Canary 1B v2 puis Qwen3-ASR 1.7B dans le moteur transcribe.cpp, une famille à la fois, chacune après sa propre sonde Windows.

## 6. Spécification de la suite

Pour chaque nouvelle famille (`canary`, `qwen3_asr`, `cohere_asr`) :

1. Ajouter la famille à `TranscribeCppEngineFacts.Families` (`windows/src/OpenClicky.Core/Speech/Transcribe/TranscribeCppModels.cs`).
2. Vérifier dans l’assistant (`windows/src/OpenClicky.Windows/Speech/Transcribe/TranscribeHelperMain.cs`) les options propres à la famille : indication de langue (Canary ne détecte pas la langue), contexte maximal, ponctuation.
3. Étendre la sonde `--pley-smoke-voxtral` (ou une sonde sœur) : téléchargement, lecture de `fleurs-fr.wav` et `jfk.wav`, temps de chargement, durée de lecture.
4. Mesurer sur la CI les mêmes phrases avec Parakeet Ultra (sherpa-onnx) et le modèle candidat, pour comparer dans nos propres conditions.

## 7. Critères d’acceptation

- Un modèle n’apparaît dans la liste que si sa famille a passé la sonde Windows.
- Chaque carte affiche les erreurs publiées avec leurs conditions, ou « Non évalué ».
- Parakeet Ultra reste marqué recommandé, et la préférence existante de l’utilisateur n’est jamais changée.

## 8. Risques et questions ouvertes

- **Vitesse sur une carte NVIDIA** : aucune mesure publiée. À mesurer sur le PC de Pierre (RTX 4090 Laptop) avec Voxtral Mini Realtime, puis à reporter ici.
- **Licences NVIDIA** : CC-BY 4.0 impose de citer l’auteur (fait sur la carte du modèle) ; la licence de Nemotron 3.5 est à relire avant toute proposition.
- **Taille des téléchargements** : de 0,2 à 26 Go ; les variantes au-delà de 40 Gio sont déjà écartées par le catalogue.

## 9. Sources

- Catalogue Handy `@handy-computer/models` 0.3.0, `catalog.json` (schéma 2), copie dans `windows/catalog/handy-models.json` de la branche du catalogue vocal (commit 3ae9a5a), lu le 3 décembre 2026. Méthode : FLEURS test, Q8_0, AMD Ryzen 7 4750U processeur et Vulkan.
- transcribe.cpp v0.5.2 : https://github.com/handy-computer/transcribe.cpp/tree/v0.5.2, `docs/models/voxtral-realtime.md` et `docs/models/voxtral-small-24b-2507.md`.
- Cartes des modèles : https://huggingface.co/mistralai/Voxtral-Mini-4B-Realtime-2602, https://huggingface.co/mistralai/Voxtral-Small-24B-2507.
- Fichiers GGUF épinglés et leurs SHA-256 : vérifiés sur l’API Hugging Face par le job `hf-metadata` du workflow `windows-voxtral.yml`.
