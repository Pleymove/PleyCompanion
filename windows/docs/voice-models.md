# Modèles vocaux locaux

PleyCompanion propose des modèles de reconnaissance (STT) et des voix (TTS) qui tournent sur le processeur du PC, sans compte ni abonnement. Aucun n’est inclus dans l’installateur, sauf Moonshine Tiny : chacun se télécharge à la demande dans **Paramètres › Reconnaissance vocale** ou **Synthèse vocale**, se vérifie par taille et SHA-256, puis se supprime d’un clic. Les fournisseurs en ligne (OpenAI, ElevenLabs, Google, Amazon Polly, Sarvam, Gemini) restent disponibles avec la clé de l’utilisateur.

La configuration recommandée ne change pas : **Parakeet Ultra** pour la reconnaissance, **Pocket TTS Estelle** pour la voix.

## Reconnaissance vocale

| Modèle | Moteur | Langues | Téléchargement | Remarques |
|---|---|---|---|---|
| Parakeet V3 | NeMo transducteur | 25 langues européennes | 465 Mio | modèle par défaut |
| Parakeet Ultra | NeMo transducteur | 25 langues européennes | 465 Mio | recommandé |
| Canary 180M Flash | NeMo Canary | français, anglais, allemand, espagnol | 147 Mio | ponctuation, rapide |
| Whisper Turbo | Whisper large-v3-turbo | près de 100 langues | 538 Mio | le plus précis des Whisper, plus lent sur CPU |
| Whisper Small | Whisper | près de 100 langues | 610 Mio | 375 Mio sur le disque |
| Whisper Base | Whisper | près de 100 langues | 198 Mio | |
| Whisper Tiny | Whisper | près de 100 langues | 111 Mio | le plus léger, peu précis |
| Parakeet V2 · anglais | NeMo transducteur | anglais | 460 Mio | |
| Moonshine Base | Moonshine | anglais | 239 Mio | très rapide |
| Moonshine Tiny | Moonshine | anglais | inclus | dans l’installateur |

- Les archives de sherpa-onnx contiennent parfois des fichiers inutiles (versions pleine précision de Whisper, enregistrements de test). Seuls les fichiers int8 lus par le moteur sont extraits (`ModelDownload.Members`).
- Whisper reçoit la langue de la dictée, ou la détecte lui-même quand la dictée est en détection automatique. Canary ne détecte pas la langue : en détection automatique, il prend la langue de l’assistant, sinon l’anglais.
- Un modèle qui n’entend pas la langue choisie reste installé mais ne peut pas être activé ; la carte indique ses langues.
- Le choix est enregistré dans `shell.json` sous la clé existante `parakeetModel` (identifiant du modèle ; absente = Parakeet V3) avec `transcriptionProvider: "parakeet"`. Aucune clé n’a été ajoutée ni renommée.

## Synthèse vocale

| Voix | Moteur | Langue | Téléchargement |
|---|---|---|---|
| Pocket TTS · Estelle | Kyutai Pocket TTS | français | environ 250 Mo (recommandée) |
| Kokoro v1.0 | Kokoro | 8 langues, plusieurs voix | 350 Mo |
| Piper · Siwis | VITS | français | 67 Mo |
| Piper · Tom | VITS | français | 67 Mo |
| Piper · Gilles | VITS (16 kHz) | français | 67 Mo |
| Piper · Miro | VITS | français | 67 Mo |
| Piper · UPMC | VITS | français | 80 Mo |
| Piper · Lessac | VITS | anglais (États-Unis) | 67 Mo |

- Chaque voix Piper a son dossier, son processus auxiliaire (`--pley-piper-<voix>-helper`) et sa valeur `speechVoice` (`piper-tom`, `piper-gilles`, `piper-miro`, `piper-upmc`, `piper-lessac`). Les valeurs existantes (`piper-siwis`, `pocket-estelle`, `kokoro`) ne changent pas.
- Une voix choisie à la main mais pas encore téléchargée laisse parler la voix locale la plus rapide (Kokoro, sinon la voix de Windows), comme pour Siwis et Estelle.

## Ajouter un modèle

1. Choisir une archive des releases `asr-models` ou `tts-models` de [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx/releases), compatible avec la version épinglée du paquet `org.k2fsa.sherpa.onnx`.
2. Relever sa taille exacte et son SHA-256, ainsi que les noms des fichiers qu’elle contient.
3. L’ajouter dans `Core/Speech/VoiceModelCatalog.cs` (fonction `Recognizer` ou `PiperVoice`) et dans la liste `Recognition` ou `Synthesis`. Une voix demande aussi une valeur de `SpeechVoiceChoice`.
4. Compléter `tests/OpenClicky.Core.Tests/Speech/VoiceModelChoiceTests.cs`.

## Vérifications

- Tests Core : `VoiceModelChoiceTests` (catalogue, dossiers distincts, fichiers extraits, langues, choix de la voix).
- CI Windows, étape « Verify French CPU voice » (`--pley-smoke-voice-fr`) : `VoiceModelChoiceProbe` télécharge Piper Tom, Canary et Whisper Tiny par le vrai gestionnaire, fait parler Tom, dicte une phrase française avec Canary puis Whisper Tiny, supprime les modèles et vérifie que la sélection précédente est rétablie.
