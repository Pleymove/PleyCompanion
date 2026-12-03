# Catalogue dynamique des modèles vocaux

Mission « Catalogue dynamique STT et TTS » (décembre 2026). Ce document est le **contrat** commun aux missions qui ajoutent des modèles vocaux : catalogue (Mission 1), Voxtral et transcribe.cpp (Mission 2), synthèse vocale (Mission 3), accueil (Mission 6).

## Principe

- Le catalogue est un **manifeste JSON versionné**, publié à part de l’application et **signé** (ECDSA P-256, SHA-256). L’application embarque la clé publique.
- L’application embarque aussi une copie du catalogue (ressource de `OpenClicky.Core`), utilisée au premier démarrage et hors ligne.
- Au démarrage, une vérification **asynchrone** télécharge le catalogue distant et sa signature, sans retarder l’ouverture. Un catalogue valide est gardé en cache (`%LOCALAPPDATA%\PleyCompanion\catalog\voice-models.json` et `.sig`).
- Un catalogue n’est accepté que si : la signature est valide pour une clé embarquée ; `schemaVersion` est lu par l’application ; `catalogVersion` est **strictement plus grand** que celui en cache ou embarqué (pas de retour en arrière) ; chaque entrée passe la validation (ci-dessous). Sinon, le dernier catalogue valide reste en place.
- Le catalogue est **une donnée** : il nomme un moteur que l’application contient déjà (registre de moteurs). Il n’apporte jamais de script, d’exécutable, de bibliothèque native ni de moteur.
- Un modèle installé reste utilisable et visible (section « Installés ») même s’il disparaît du catalogue distant.

## Fichiers

| Chemin | Rôle |
|---|---|
| `windows/catalog/voice-models.json` | Manifeste source, relu en PR. Embarqué dans l’application. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogManifest.cs` | Types du manifeste (schéma 1). |
| `windows/src/OpenClicky.Core/Speech/Catalog/InferenceEngineRegistry.cs` | Registre des moteurs, contrôle de compatibilité, versions. |
| `windows/src/OpenClicky.Core/Speech/Catalog/BuiltInEngines.cs` | Moteurs sherpa-onnx et Pocket TTS. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogValidator.cs` | Règles de sécurité de chaque entrée. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogSignature.cs` | Vérification de la signature et clés publiques. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogStore.cs` | Catalogue embarqué, cache, actualisation distante. |

## Schéma 1

```jsonc
{
  "schemaVersion": 1,
  "catalogVersion": 2026120301,          // yyyyMMddNN, strictement croissant
  "published": "2026-12-03T00:00:00Z",
  "minAppVersion": "0.14.0",
  "models": [
    {
      "id": "parakeet-ultra",              // [a-z0-9-], jamais renommé : valeurs de shell.json (parakeetModel, speechVoice)
      "kind": "stt",                       // stt | tts
      "name": "Parakeet Ultra",
      "detail": "Parakeet V3 affiné par Moondream · ONNX int8",
      "publisher": "NVIDIA, Moondream",
      "engine": "sherpa-onnx-transducer",  // id du registre
      "minEngineVersion": "1.13.8",
      "minAppVersion": "0.14.0",
      "tier": "recommended",               // recommended | catalog | experimental | restricted | candidate
      "rank": 1,                           // ordre dans les recommandations
      "default": false,                    // choix par défaut d’un nouveau profil (un par type au plus)
      "languages": ["fr", "en"],           // ISO 639-1 ; null = toutes celles que le moteur détecte
      "languagesLabel": "25 langues européennes · détection automatique",
      "streaming": "none",                 // none | progressive | native
      "hardware": { "cpu": true, "avx2Required": false, "gpu": ["vulkan"], "realtime": "cpu", "ramMb": 1500, "vramMb": null },
      "license": { "name": "CC BY 4.0", "commercialUse": "allowed", "note": null, "url": "https://…" },
      "homepage": "https://huggingface.co/…",
      "download": {
        "format": "tar.bz2",               // tar.bz2 | files | app-managed (Pocket seulement)
        "storageFolder": "ParakeetUltra",  // sous le dossier des modèles ; noms existants conservés
        "archiveFolder": "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8",
        "archive": { "url": "https://github.com/k2-fsa/sherpa-onnx/releases/download/…", "sha256": "…", "bytes": 487134290 },
        "members": null,                   // entrées de l’archive à extraire (null : toutes, après contrôle)
        "files": null,                     // format files : [{ "path": "model.gguf", "url": "…/resolve/<commit>/…", "sha256": "…", "bytes": 0 }]
        "installedBytes": 650000000
      },
      "engineOptions": { "filePrefix": "turbo" },   // propre au moteur, chaînes simples
      "voices": [ { "id": "piper-tom", "name": "Tom", "language": "fr-FR", "speaker": 0, "gender": "male", "license": { … }, "sample": { … } } ],
      "sample": { "url": "https://…", "sha256": "…", "bytes": 0, "text": "Bonjour…" },
      "benchmarks": [
        { "metric": "wer", "value": 5.2, "language": "fr", "dataset": "FLEURS fr (test)", "hardware": "…", "conditions": "…",
          "source": "https://…", "date": "2026-12-03" }
      ],
      "notice": "Expérimental : demande un GPU puissant."
    }
  ]
}
```

Signature détachée `voice-models.json.sig` :

```json
{ "keyId": "pley-catalog-1", "algorithm": "ecdsa-p256-sha256", "signature": "<base64 r||s, 64 octets>" }
```

La signature porte sur les **octets exacts** du fichier JSON publié.

## Règles de validation (refus de l’entrée, le reste du catalogue est gardé)

- `id` : `[a-z0-9-]`, 3 à 64 caractères, unique. `kind` connu. `name` non vide.
- URL : `https` uniquement, sans identifiants ni port. Hôtes autorisés : `github.com` (chemins `/<propriétaire>/<dépôt>/releases/download/…`), `huggingface.co` (chemin `/…/resolve/<commit de 40 caractères hexadécimaux>/…`, jamais `main`), `raw.githubusercontent.com/Pleymove/PleyCompanion/` (échantillons). Les redirections de téléchargement sont suivies, l’intégrité étant garantie par SHA-256 et taille.
- `sha256` : 64 caractères hexadécimaux. `bytes` : de 1 octet à 40 Go par fichier.
- Chemins (`path`, `members`, `storageFolder`, `archiveFolder`) : relatifs, sans `..`, sans racine, sans lecteur, sans `:`, sans `\`, sans caractère de contrôle.
- Extensions interdites dans un fichier téléchargé ou une entrée d’archive : `.exe .dll .sys .bat .cmd .ps1 .psm1 .vbs .js .jse .wsf .msi .msp .scr .com .lnk .reg .hta .cpl .jar`. Seul le moteur `pocket-tts` installe un exécutable, et ses URL sont épinglées dans le code (`app-managed`), pas dans le catalogue.
- Archives : liste des entrées lue avant l’extraction ; refus des liens symboliques ou physiques, des chemins absolus ou avec `..`, des extensions interdites ; extraction dans un dossier temporaire puis déplacement atomique.
- `tier: candidate` : jamais affiché ni installable.
- `tier: recommended` exige `commercialUse: allowed`. Une entrée `forbidden` ou `unclear` est rangée dans `restricted`.
- Le moteur nommé doit exister dans le registre et être assez récent ; sinon l’entrée est affichée « Nécessite une version plus récente de PleyCompanion » et n’est pas téléchargeable.

## Scores

Aucun score inventé. Chaque valeur vient d’une mesure sourcée (`benchmarks`) avec matériel et conditions. Sans mesure, l’interface affiche « Non évalué ».

- STT, précision en français : `wer` (ou `cer`) avec `language: "fr"`, plus bas = meilleur.
- TTS, naturel : `mos` (1 à 5) avec `language: "fr"`.
- Vitesse : `rtf` (facteur temps réel, plus bas = plus rapide), `firstAudioMs` (TTS, premier son), `latencyMs` (STT, fin de parole → texte final).
- Mémoire : `ramMb`, `vramMb` mesurés ; `hardware.ramMb` et `hardware.vramMb` sont des **recommandations**.

## Moteurs (registre)

| id | Type | Formats | Fichiers requis | Options |
|---|---|---|---|---|
| `sherpa-onnx-transducer` | STT | tar.bz2 | encoder/decoder/joiner int8, tokens.txt | — |
| `sherpa-onnx-whisper` | STT | tar.bz2 | `<filePrefix>-encoder.int8.onnx`, `-decoder.int8.onnx`, `-tokens.txt` | `filePrefix` |
| `sherpa-onnx-canary` | STT | tar.bz2 | encoder/decoder int8, tokens.txt | `languages` obligatoire |
| `sherpa-onnx-moonshine` | STT | tar.bz2 | preprocess, encode, uncached/cached decode, tokens.txt | — |
| `sherpa-onnx-vits` | TTS | tar.bz2 | `<modelFile>`, tokens.txt, espeak-ng-data/ | `modelFile`, `voices` |
| `sherpa-onnx-kokoro` | TTS | tar.bz2 | model.onnx, voices.bin, tokens.txt, espeak-ng-data/ | `voices` |
| `pocket-tts` | TTS | app-managed | runtime officiel épinglé dans le code | — |
| `transcribe-cpp` | STT | files (GGUF) | fichiers listés | `quant` — enregistré par la Mission 2 |

Un nouveau moteur s’ajoute **dans le code** (une PR relue), jamais par le catalogue : une classe qui déclare un `InferenceEngine` et l’enregistre par `InferenceEngineRegistry.Register`.

## Publication et signature

1. Une modification du catalogue passe par une PR sur `windows/catalog/voice-models.json`. Le workflow de validation vérifie le schéma, les règles et, pour chaque fichier nouveau ou modifié, la taille et le SHA-256 réels.
2. Après fusion sur `main`, le workflow de publication signe le fichier avec la clé privée (secret GitHub `PLEY_CATALOG_SIGNING_KEY`, jamais dans le dépôt) et le pousse sur la branche `voice-catalog` : `https://raw.githubusercontent.com/Pleymove/PleyCompanion/voice-catalog/voice-models.json` et `.sig`.
3. L’application lit cette adresse ; tant qu’elle n’existe pas, elle garde le catalogue embarqué.

## Veille

Le workflow de veille interroge chaque semaine les sources autorisées (Hugging Face, versions de sherpa-onnx, transcribe.cpp) et liste les nouveaux modèles candidats dans son résumé. Il ne rend jamais un modèle installable : un candidat devient une entrée du catalogue seulement par une PR relue, validée et fusionnée.
