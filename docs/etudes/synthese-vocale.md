# Étude : moderniser la synthèse vocale (Mission 3 de la 0.15)

Rédigée le 3 décembre 2026. Cette étude ne change pas de code. Elle prépare l’entrée du TTS dans le catalogue dynamique ([windows/docs/voice-catalog.md](../../windows/docs/voice-catalog.md)) et choisit les nouveaux modèles à proposer.

## En bref

- **Estelle (Pocket TTS) reste la voix recommandée.** Aucun modèle étudié ne la dépasse sur les trois critères à la fois : français natif, licence permissive, lecture progressive sur CPU.
- **Supertonic 3** est le meilleur ajout immédiat : 10 voix (5 féminines, 5 masculines) qui parlent français, une archive de 129 Mo, un moteur déjà présent dans le paquet sherpa-onnx 1.13.8 épinglé, aucun nouveau paquet NuGet. Licence OpenRAIL-M : usage professionnel permis, avec des restrictions d’usage (annexe A). Rang proposé : catalogue, pas recommandé.
- **Voxtral TTS (Mistral) n’est pas intégrable comme voix normale** : poids et voix sous CC BY-NC 4.0, donc usage professionnel interdit, et environnement de référence vLLM sur GPU de 16 Go. Il peut figurer plus tard dans la section restreinte, si Pierre le souhaite, par un moteur GGUF tiers ; il n’est pas téléchargé automatiquement.
- Les autres modèles récents qui parlent français (Qwen3-TTS, Kyutai TTS 1.6B, Chatterbox Multilingual) demandent Python et CUDA. Ils ne sont pas compatibles avec notre architecture Windows actuelle. Ils restent dans la veille.
- Les voix dont l’usage professionnel est interdit (Piper Miro, Piper Lessac) ou incertain (Piper Siwis, UPMC, Gilles) vont dans la section restreinte du catalogue, jamais dans les recommandations. Elles restent installables pour qui les a déjà, sans changement de préférence.

## 1. Ce qui existe (0.14)

| Voix | Moteur | Lecture | Licence, usage pro |
|---|---|---|---|
| Pocket TTS · Estelle | runtime officiel Kyutai (`pocket-tts.exe`) | progressive : WAV lu pendant l’écriture (tampon 300 ou 600 ms) | poids CC BY 4.0, voix CC0, moteur MIT : autorisé |
| Kokoro v1.0 (voix Siwis pour le français) | sherpa-onnx | phrase par phrase | Apache 2.0 : autorisé |
| Piper Siwis, Tom, Gilles, Miro, UPMC, Lessac | sherpa-onnx (VITS) | phrase par phrase | Tom AGPL autorisé ; Miro et Lessac interdits ; Siwis, UPMC, Gilles à vérifier |

- Le streaming d’Estelle et l’interruption (`SpeechQueue`, `BargeInDetector`, `handsFreeInterrupt`) ne dépendent pas du catalogue. La Mission 3 ne les modifie pas.
- `speechVoice` dans `shell.json` garde ses valeurs (`pocket-estelle`, `kokoro`, `piper-*`). Les identifiants du catalogue sont ces mêmes valeurs.

## 2. Modèles étudiés

| Modèle | Français | Licence des poids, usage pro | Exécution sous Windows dans notre architecture | Décision |
|---|---|---|---|---|
| **Supertonic 3** (Supertone) | oui, 31 langues, 10 voix prédéfinies | OpenRAIL-M : autorisé, restrictions d’usage | sherpa-onnx 1.13.8 (déjà embarqué), CPU, ONNX int8 | **Ajouter** (rang catalogue) |
| Voxtral 4B TTS 2603 (Mistral) | oui, 9 langues, 20 voix dont `fr_female`, `fr_male` | CC BY-NC 4.0 : **interdit** | vLLM-Omni sur GPU ≥ 16 Go (référence) ; ports GGUF tiers (CrispASR, audio.cpp) sans mesure publiée sous Windows | Section restreinte, plus tard, sur décision de Pierre |
| Kyutai TTS 1.6B en/fr | oui (anglais et français) | CC BY 4.0 : autorisé | Python (Moshi) ou serveur Rust, CUDA ; pas de version Windows CPU | Veille |
| Qwen3-TTS 0.6B / 1.7B | oui, mais aucune voix française native (9 voix multilingues) | Apache 2.0 : autorisé | Python, CUDA, FlashAttention ; aucun port ONNX ou C# documenté | Veille |
| Chatterbox Multilingual V3 | 23 langues (français non confirmé par les sources lues) | MIT ; filigrane audio permanent ; projet retiré en août 2026 | Python | Écarté |
| Kokoro v1.0 | 1 voix (Siwis) | Apache 2.0 | déjà intégré | Garder |
| Pocket TTS · Estelle | 1 voix française | CC BY 4.0, voix CC0 | déjà intégré | Garder, recommandée |
| XTTS-v2 (Coqui) | oui | CPML : interdit | Python | Écarté |
| F5-TTS | non (chinois, anglais) | CC BY-NC : interdit | Python | Écarté |
| Fish Audio S2 Pro | multilingue | licence de recherche : interdit sans contrat | GPU 24 Go | Écarté |
| VibeVoice | non | « recherche uniquement » | Python | Écarté |

Sources : fiches Hugging Face de [Voxtral 4B TTS](https://huggingface.co/mistralai/Voxtral-4B-TTS-2603), [Voxtral TTS GGUF (CrispASR)](https://huggingface.co/cstr/voxtral-4b-tts-GGUF), [Supertonic 3](https://huggingface.co/Supertone/supertonic-3) et sa [licence](https://huggingface.co/Supertone/supertonic-3/blob/main/LICENSE), [page sherpa-onnx de Supertonic](https://csukuangfj.github.io/sherpa/onnx/tts/supertonic.html), [Pocket TTS](https://github.com/kyutai-labs/pocket-tts), [voix Kyutai](https://huggingface.co/kyutai/tts-voices), [Kyutai TTS 1.6B](https://huggingface.co/kyutai/tts-1.6b-en_fr), [Qwen3-TTS](https://github.com/QwenLM/Qwen3-TTS), comparatifs de licences de [Yaps](https://www.yaps.ai/blog/best-local-tts-models) (10/10/2026) et [Cekura](https://www.cekura.ai/blogs/open-source-tts) (20/11/2026). Consultées le 3 décembre 2026.

### Voxtral TTS en détail

- La fiche dit que les voix de référence sont sous CC BY-NC 4.0 et que le modèle « hérite » de cette licence. Un usage par des collègues dans un cadre professionnel n’est donc pas couvert.
- La seule mesure publiée (latence 70 ms, RTF 0,103 à une requête) vient d’une NVIDIA H200 sous vLLM. Elle ne dit rien d’un PC Windows. Aucun chiffre de premier son sur CPU n’existe.
- Des fichiers GGUF existent (Q4_K environ 2,4 Go, Q8_0 4,35 Go), lus par CrispASR ou audio.cpp. Ces moteurs ne sont pas dans l’application et la fiche ne dit rien de Windows. Les intégrer reviendrait à embarquer un nouveau moteur natif pour une voix non commerciale.
- Proposition : ne pas l’intégrer dans la 0.15. Si Pierre veut l’essayer à titre personnel, le mettre plus tard en « Restreint · usage non commercial », jamais par défaut, après mesure réelle sur son GPU.

### Supertonic 3 en détail

- Archive `sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2` des releases `tts-models` de sherpa-onnx : 128 774 318 octets, SHA-256 `82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427`, 139 Mo une fois extraite. Sept fichiers : `duration_predictor.int8.onnx`, `text_encoder.int8.onnx`, `vector_estimator.int8.onnx`, `vocoder.int8.onnx`, `tts.json`, `unicode_indexer.bin`, `voice.bin`, plus `LICENSE` (MIT du code d’exemple) et `README.md`.
- Le paquet NuGet `org.k2fsa.sherpa.onnx` 1.13.8 contient `OfflineTtsSupertonicModelConfig` et `GenerateWithConfig` (langue passée par `Extra["lang"] = "fr"`). Aucun changement de paquet.
- 10 locuteurs. Mesure de la hauteur médiane de la voix sur la même phrase française : identifiants 0 à 4 entre 176 et 217 Hz (voix féminines F1 à F5), 5 à 9 entre 93 et 135 Hz (voix masculines M1 à M5). Sortie à 44,1 kHz.
- Licence BigScience OpenRAIL-M (18 août 2022) : licence gratuite, mondiale, irrévocable, redistribution permise. Conditions : transmettre la licence et ses restrictions d’usage, garder les mentions d’attribution. Les restrictions de l’annexe A interdisent notamment l’usage illégal, l’usurpation d’identité, la désinformation et la diffusion de contenu généré sans le signaler. L’application écrira `LICENSE` et une `NOTICE` dans le dossier du modèle, comme pour Estelle.
- Le dépôt GitHub de Supertone aurait été archivé en septembre 2026 (Yaps, non vérifié). Le modèle est figé ; l’archive de sherpa-onnx reste la source épinglée par SHA-256.

## 3. Mesures

### Conditions

- Conteneur Linux du cloud, processeur Intel Xeon à 2,3 GHz (AVX2, AVX-512), 4 cœurs logiques, 15 Go de mémoire. **Ce n’est pas le PC de Pierre** : les valeurs comparent les modèles entre eux, pas la vitesse réelle chez lui.
- sherpa-onnx 1.13.8 en Python, même bibliothèque native que le paquet NuGet de l’application. 3 fils de calcul, comme l’application sur un PC à 4 cœurs (`ThreadCount`). Une phrase à la fois (`MaxNumSentences = 1`), `SilenceScale = 0.2`, vitesse 1,0.
- Une phrase de préchauffage, puis cinq phrases françaises : courte (38 caractères), moyenne (2 phrases), chiffres et date, question, longue (3 phrases). Scripts : `tts_bench.py` et `roundtrip.py` (voir § 6).
- **Premier son** : temps de génération de la première phrase. L’application découpe la réponse en phrases et joue la première dès qu’elle est prête : c’est la part locale du délai avant la voix.
- **RTF** : temps de calcul divisé par la durée de l’audio (plus bas = plus rapide).
- **Mémoire** : mémoire résidente ajoutée par le chargement du modèle.
- **Intelligibilité** : chaque WAV est retranscrit par Parakeet V3 ; taux d’erreur de mots (WER) moyen sur les quatre phrases sans chiffres. C’est une mesure d’intelligibilité, **pas de naturel** : aucune note de naturel (MOS) en français n’a été trouvée pour ces modèles, l’interface affichera donc « Non évalué » pour le naturel.

### Résultats

| Voix | Chargement | Premier son (phrase courte) | RTF moyen | Mémoire ajoutée | WER retranscrit |
|---|---|---|---|---|---|
| Supertonic 3 · F1 (44,1 kHz) | 0,67 s | 631 ms | 0,154 | 183 Mo | 0 % |
| Kokoro · Siwis (24 kHz) | 1,60 s | 807 ms | 0,371 | 415 Mo | 0 % |
| Piper · Siwis (22,05 kHz) | 0,66 s | 114 ms | 0,046 | 87 Mo | 0 % |
| Piper · Tom (44,1 kHz) | 0,75 s | 274 ms | 0,100 | 87 Mo | 2,1 % |

Détails utiles :

- Supertonic génère les phrases enchaînées d’un seul bloc dans sherpa-onnx 1.13.8 (le rappel arrive une fois à la fin). Le découpage en phrases de l’application suffit à garder un premier son court.
- Sur la phrase avec chiffres, Supertonic omet « € » et « 2e », Piper Tom lit les nombres en toutes lettres (« douze mars deux mille vingt-six »). Une normalisation du texte avant la synthèse (montants, ordinaux) profiterait à toutes les voix ; c’est une piste, pas une mesure de cette étude.
- Supertonic parle plus lentement que les autres voix (18,3 s pour la phrase longue contre 13,6 à 15,2 s). Le réglage de vitesse de l’application s’applique.

### Sur Windows, Estelle comprise

La sonde `TtsComparisonProbe` (smoke `--pley-smoke-voice-fr`) fait dire les mêmes cinq phrases aux voix installées, dans l’application elle-même (processus auxiliaire, réglages réels), sur le runner GitHub `windows-2025` (Windows 10.0.26100, 4 cœurs logiques). Run [47080204350](https://github.com/Pleymove/PleyCompanion/actions/runs/47080204350), job `windows-client`, 3 décembre 2026. Ces valeurs sont celles du catalogue.

| Voix | Chargement | Premier son (phrase courte) | RTF moyen | Pic mémoire du moteur | WER retranscrit (Parakeet Ultra) |
|---|---|---|---|---|---|
| Estelle (Pocket TTS) | 0,70 s | **749 ms** en lecture progressive (869 ms pour la phrase entière) | 0,339 | non retenu (voir plus bas) | 0,6 % |
| Supertonic 3 · Aurore | 2,56 s | 1 192 ms | 0,266 | 522 Mo | 2,1 % |
| Kokoro · Siwis | 2,11 s | 1 426 ms | 0,603 | 690 Mo | 0 % |
| Piper · Siwis | 1,26 s | 186 ms | 0,080 | 415 Mo | 0 % |

- Supertonic est vérifié de bout en bout sous Windows : téléchargement par le vrai gestionnaire (8,6 s), voix Aurore et Arno comprises par Parakeet Ultra, suppression.
- Le runner est plus lent que le conteneur Linux (environ 1,7 fois pour Kokoro et Supertonic). L’ordre des voix ne change pas : Piper est la plus rapide, Supertonic plus rapide et moins gourmande que Kokoro, Estelle garde le premier son le plus court des voix naturelles grâce à sa lecture progressive.
- La mémoire d’Estelle (1 081 Mo) additionne tous les processus `pocket-tts` présents pendant la mesure, y compris le serveur gardé prêt par la sonde précédente : ce n’est pas la mémoire d’une seule voix, elle n’est donc pas reportée dans le catalogue.
- La mesure précédente d’Estelle (527 ms en lecture progressive, run [46768138523](https://github.com/Pleymove/PleyCompanion/actions/runs/46768138523)) venait d’un autre runner : l’écart montre la variation d’une machine à l’autre.

## 4. Proposition pour le catalogue (blocs `kind: "tts"`)

| id | Rang | Streaming | Voix françaises | Usage pro |
|---|---|---|---|---|
| `pocket-estelle` | recommandé, rang 1, défaut | progressive | Estelle | autorisé |
| `supertonic-3` (nouveau) | catalogue | none (phrase par phrase) | 10 : Aurore, Brune, Céleste, Dalia, Elsa, Arno, Bastien, Côme, Denis, Émile (F1 à F5, M1 à M5) | autorisé, restrictions OpenRAIL-M |
| `kokoro` | catalogue | none | Siwis | autorisé |
| `piper-tom` | catalogue | none | Tom | autorisé (AGPL) |
| `piper-siwis`, `piper-upmc`, `piper-gilles` | restreint | none | une voix chacun | à vérifier |
| `piper-miro` | restreint | none | Miro | interdit |
| `piper-lessac` | restreint | none | aucune (anglais) | interdit |

- Les noms français des voix Supertonic sont des noms d’affichage choisis par PleyCompanion ; la fiche ne nomme que F1 à F5 et M1 à M5, qui restent visibles en détail.
- Mesures : Estelle, Supertonic, Kokoro et Piper Siwis reçoivent celles du runner Windows ; Piper Tom, mesuré seulement dans le conteneur, garde celles du § 3 avec leur matériel. `mos` reste absent (« Non évalué »).
- Échantillons : un MP3 court de la même phrase par voix (« Bonjour, je suis la voix de PleyCompanion. Que puis-je faire pour toi ? »), généré par le vrai moteur, publié dans `windows/catalog/samples/` et lu par l’interface avant le téléchargement. Pas d’échantillon pour les voix à usage interdit.
- Phrase personnalisée : l’interface appelle la voix installée et joue l’audio par la file de lecture existante, pour que l’arrêt et l’interruption fonctionnent comme pour une réponse.

## 5. Code prévu (mission de développement, après le contrat du catalogue)

1. Moteur `sherpa-onnx-supertonic` déclaré dans `Core/Speech/Catalog` et enregistré dans le registre ; fichiers requis : les sept fichiers ci-dessus.
2. Prise en charge dans le processus auxiliaire sherpa-onnx (configuration Supertonic, `GenerateWithConfig` avec `lang`, un processus propre à Supertonic comme pour chaque voix Piper).
3. Entrées TTS du catalogue avec voix, licences, mesures et échantillons.
4. Sonde Windows dans le smoke `--pley-smoke-voice-fr` : premier son, RTF, mémoire privée du processus auxiliaire et WER retranscrit pour Estelle, Kokoro, Piper Siwis, Piper Tom et Supertonic, sur les cinq phrases. WAV joints à l’artefact de la CI.
5. Tests xUnit : validation des entrées TTS (voix décrites, licences, rangs), choix de la voix Supertonic, préférences existantes inchangées.

## 6. Reproduire les mesures

```bash
python -m venv venv && venv/bin/pip install sherpa-onnx==1.13.8 soundfile numpy
# archives : https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/<nom>.tar.bz2
venv/bin/python -I tts_bench.py supertonic3 <dossier_modeles> <sortie> 3 0
venv/bin/python -I roundtrip.py <dossier_parakeet_v3> <sortie> .
```

Les scripts et les résultats bruts (JSON, WAV) sont dans les fichiers du projet, dossier `tts/mesures-2026-12-03/`.
