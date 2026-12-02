# Modèles vocaux locaux

PleyCompanion propose des modèles de reconnaissance (STT) et des voix (TTS) qui tournent sur le processeur du PC, sans compte ni abonnement. Aucun n’est inclus dans l’installateur, sauf Moonshine Tiny : chacun se télécharge à la demande dans **Paramètres › Reconnaissance vocale** ou **Synthèse vocale**, se vérifie par taille et SHA-256, puis se supprime d’un clic. Les fournisseurs en ligne (OpenAI, ElevenLabs, Google, Amazon Polly, Sarvam, Gemini) restent disponibles avec la clé de l’utilisateur.

La configuration recommandée ne change pas : **Parakeet Ultra** pour la reconnaissance, **Pocket TTS Estelle** pour la voix.

## Reconnaissance vocale

| Modèle | Moteur | Langues | Téléchargement | Licence | Remarques |
|---|---|---|---|---|---|
| Parakeet V3 | NeMo transducteur | 25 langues européennes | 465 Mio | CC BY 4.0 | modèle par défaut |
| Parakeet Ultra | NeMo transducteur | 25 langues européennes | 465 Mio | CC BY 4.0 | recommandé |
| Canary 180M Flash | NeMo Canary | français, anglais, allemand, espagnol | 147 Mio | CC BY 4.0 | ponctuation, rapide |
| Whisper Turbo | Whisper large-v3-turbo | près de 100 langues | 538 Mio | MIT | le plus précis des Whisper, plus lent sur CPU |
| Whisper Small | Whisper | près de 100 langues | 610 Mio | MIT | 375 Mio sur le disque |
| Whisper Base | Whisper | près de 100 langues | 198 Mio | MIT | |
| Whisper Tiny | Whisper | près de 100 langues | 111 Mio | MIT | le plus léger, peu précis |
| Parakeet V2 · anglais | NeMo transducteur | anglais | 460 Mio | CC BY 4.0 | |
| Moonshine Base | Moonshine | anglais | 239 Mio | MIT | très rapide |
| Moonshine Tiny | Moonshine | anglais | inclus | MIT | dans l’installateur |

- Les archives de sherpa-onnx contiennent parfois des fichiers inutiles (versions pleine précision de Whisper, enregistrements de test). Seuls les fichiers int8 lus par le moteur sont extraits (`ModelDownload.Members`).
- Whisper reçoit la langue de la dictée, ou la détecte lui-même quand la dictée est en détection automatique. Canary ne détecte pas la langue : en détection automatique, il prend la langue de l’assistant, sinon l’anglais.
- Un modèle qui n’entend pas la langue choisie reste installé mais ne peut pas être activé ; la carte indique ses langues.
- Le choix est enregistré dans `shell.json` sous la clé existante `parakeetModel` (identifiant du modèle ; absente = Parakeet V3) avec `transcriptionProvider: "parakeet"`. Aucune clé n’a été ajoutée ni renommée.

## Synthèse vocale

| Voix | Moteur | Langue | Téléchargement | Licence | Usage commercial |
|---|---|---|---|---|---|
| Pocket TTS · Estelle | Kyutai Pocket TTS | français | environ 250 Mo (recommandée) | CC BY 4.0 (poids), CC0 (voix) | oui |
| Kokoro v1.0 | Kokoro | 8 langues, plusieurs voix | 350 Mo | Apache 2.0 | oui |
| Piper · Siwis | VITS | français | 67 Mo | CC BY 4.0 (enregistrements) | à vérifier, affinée depuis Lessac |
| Piper · Tom | VITS | français | 67 Mo | AGPL v3 | oui (copyleft) |
| Piper · Gilles | VITS (16 kHz) | français | 67 Mo | CC0 (enregistrements) | à vérifier, affinée depuis Ryan |
| Piper · Miro | VITS | français | 67 Mo | CC BY-NC-SA 4.0 | **non** |
| Piper · UPMC | VITS | français | 80 Mo | CC BY-SA 4.0 (enregistrements) | à vérifier, affinée depuis Lessac |
| Piper · Lessac | VITS | anglais (États-Unis) | 67 Mo | licence Blizzard 2013 du CSTR | **non**, recherche uniquement |

- Chaque voix Piper a son dossier, son processus auxiliaire (`--pley-piper-<voix>-helper`) et sa valeur `speechVoice` (`piper-tom`, `piper-gilles`, `piper-miro`, `piper-upmc`, `piper-lessac`). Les valeurs existantes (`piper-siwis`, `pocket-estelle`, `kokoro`) ne changent pas.
- Une voix choisie à la main mais pas encore téléchargée laisse parler la voix locale la plus rapide (Kokoro, sinon la voix de Windows), comme pour Siwis et Estelle.

## Licences

Chaque carte du gestionnaire affiche la licence du modèle à côté de ses langues et de sa taille (`VoiceModelInfo.License`). Quand la licence limite l’usage commercial, une ligne le dit sous la carte : « Usage non commercial uniquement » ou « Usage commercial à vérifier », avec la raison. PleyCompanion est gratuit et ne revend aucun modèle : ces lignes informent les personnes qui l’utiliseraient dans un cadre professionnel.

Relevé du 2 décembre 2026, d’après la fiche (`MODEL_CARD` ou `README.md`) incluse dans chaque archive de sherpa-onnx :

- **Parakeet V3, Parakeet V2, Canary** (NVIDIA) et **Parakeet Ultra** (Moondream, dérivé de Parakeet V3) : CC BY 4.0.
- **Whisper** (OpenAI) et **Moonshine** (Useful Sensors) : MIT. **Kokoro** : Apache 2.0.
- **Pocket TTS · Estelle** : poids de Kyutai en CC BY 4.0, enregistrement d’Estelle en CC0, moteur sous MIT (fichier `NOTICE.txt` écrit à l’installation).
- **Piper · Tom** : AGPL v3. L’usage commercial est permis ; un modèle modifié et redistribué garde la même licence.
- **Piper · Miro** : CC BY-NC-SA 4.0, usage non commercial uniquement.
- **Piper · Lessac** : licence Blizzard 2013 du CSTR (université d’Édimbourg), qui réserve les enregistrements à la recherche et exclut tout usage commercial, y compris pour un produit de synthèse vocale.
- **Piper · Siwis** (CC BY 4.0) et **Piper · UPMC** (CC BY-SA 4.0) : la licence citée par la fiche est celle des enregistrements français, mais ces voix ont été affinées à partir de Lessac. Leur usage commercial reste donc à vérifier.
- **Piper · Gilles** : enregistrements en CC0, affinée à partir de la voix anglaise Ryan, dont la fiche ne donne pas la licence.

La configuration recommandée (Parakeet Ultra, Pocket TTS Estelle) et le modèle par défaut (Parakeet V3) permettent tout usage.

## Ajouter un modèle

1. Choisir une archive des releases `asr-models` ou `tts-models` de [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx/releases), compatible avec la version épinglée du paquet `org.k2fsa.sherpa.onnx`.
2. Relever sa taille exacte et son SHA-256, les noms des fichiers qu’elle contient, et sa licence (fiche du modèle, et licence de la voix d’origine pour une voix affinée).
3. L’ajouter dans `Core/Speech/VoiceModelCatalog.cs` (fonction `Recognizer` ou `PiperVoice`, avec sa `License`) et dans la liste `Recognition` ou `Synthesis`. Une voix demande aussi une valeur de `SpeechVoiceChoice`.
4. Compléter `tests/OpenClicky.Core.Tests/Speech/VoiceModelChoiceTests.cs`.

## Vérifications

- Tests Core : `VoiceModelChoiceTests` (catalogue, dossiers distincts, fichiers extraits, langues, choix de la voix, licence de chaque modèle et de chaque voix).
- CI Windows, étape « Verify French CPU voice » (`--pley-smoke-voice-fr`) : `VoiceModelChoiceProbe` télécharge Piper Tom, Canary et Whisper Tiny par le vrai gestionnaire, fait parler Tom, dicte une phrase française avec Canary puis Whisper Tiny, supprime les modèles et vérifie que la sélection précédente est rétablie.
