# Catalogue dynamique des modèles vocaux

Mission « Catalogue dynamique STT et TTS » (décembre 2026). Ce document est le **contrat** commun aux missions qui ajoutent des modèles vocaux : catalogue (Mission 1), Voxtral et transcribe.cpp (Mission 2), synthèse vocale (Mission 3), accueil (Mission 6).

## Principe

Le catalogue est **autonome** : aucune clé à créer, aucune liste à tenir à jour, aucune action de Pierre quand un nouveau modèle sort (décision de Pierre, 3 décembre 2026).

- **Modèles intégrés** : `windows/catalog/voice-models.json`, embarqué dans l’application (Parakeet, Whisper, Canary, Moonshine, Piper, Kokoro, Pocket TTS…). Il change seulement avec une version de l’application, par une PR relue.
- **Source publique automatique** : le catalogue que [Handy](https://github.com/cjpais/Handy) publie pour transcribe.cpp, paquet npm public [`@handy-computer/models`](https://www.npmjs.com/package/@handy-computer/models) (licence MIT, fichier `catalog.json`, schéma 2). Chaque modèle y est épinglé à un commit Hugging Face (`handy-computer/*-gguf`), avec la taille et le SHA-256 de chaque fichier, les mesures FLEURS (taux d’erreur par langue) et la vitesse mesurée sur un AMD Ryzen 7 PRO 4750U.
- Une copie de `@handy-computer/models` 0.3.0 est embarquée (`windows/catalog/handy-models.json`) : premier démarrage et hors ligne.
- Au démarrage (et à l’ouverture de la page), une vérification **asynchrone**, au plus toutes les 20 heures, lit `https://registry.npmjs.org/@handy-computer/models/latest`. Une version plus récente est téléchargée et vérifiée **comme le fait npm** : signature ECDSA P-256 du registre npm sur `<nom>@<version>:<intégrité>` (clé publique du registre embarquée, liste officielle `https://registry.npmjs.org/-/npm/v1/keys` acceptée après une rotation), puis empreinte SHA-512 de l’archive `.tgz`, lecture du seul fichier `package/catalog.json` (taille bornée). Le dernier catalogue valide est gardé en cache (`%LOCALAPPDATA%\PleyCompanion\catalog\handy-models.json` et `.version`). Jamais de retour à une version plus ancienne.
- Le catalogue est **une donnée** : il nomme un moteur que l’application contient déjà (registre de moteurs). Il n’apporte jamais de script, d’exécutable, de bibliothèque native ni de moteur. Rien n’est téléchargé sans un clic de l’utilisateur ; un modèle expérimental ou de plus de 10 Go demande une confirmation.
- Les modèles d’une source qui ne sont pas encore exécutables (moteur pas intégré, famille non prise en charge, version trop ancienne, trop lourds pour ce PC, source non vérifiable) sont **affichés avec leur statut réel**, sans bouton de téléchargement.
- Un modèle installé reste utilisable et visible même s’il disparaît du catalogue (`catalog\installed-models.json`).

### Ce que devient une entrée de Handy

| Handy | PleyCompanion |
|---|---|
| `id` (`Voxtral-Mini-4B-Realtime-2602`) | `voxtral-mini-4b-realtime-2602-gguf` (jamais en collision avec un id intégré) |
| `files` par quantification | `variants` ; fichiers de plus de 40 Gio écartés |
| `quant` de référence | version proposée par défaut, sauf Q4_K_M au-delà de 10 Go et Q5_K_M au-delà de 2,5 Go |
| version installable | `<id>--<quantification>` (`…-gguf--q5-k-m`), écrit dans `parakeetModel`, un dossier `transcribe-<id de la version>` par version |
| `results.accuracy.fr.error` | `wer` FLEURS fr (test), mesuré par Handy à la quantification de référence |
| `results.performance.cpu` / `accelerated` | `rtf` = 1 / facteur, matériel « AMD Ryzen 7 PRO 4750U, CPU » ou « …, GPU Vulkan » |
| `license` SPDX | licence et usage professionnel (`allowed` pour MIT, Apache-2.0, CC-BY-4.0…, sinon à vérifier ou interdit) |
| référentiel hors `handy-computer/` ou révision non épinglée | affiché « Source du modèle non vérifiable », jamais téléchargeable |
| `role` autre que `asr` (VAD, identification de langue…) | ignoré |

### Recommandations pour le français

Calculées, jamais saisies à la main (`VoiceRecommendations`) : d’abord les recommandations intégrées (Parakeet Ultra en tête, jamais remplacé sans résultats probants), puis, parmi les modèles de Handy exécutables sur ce PC, autorisés en usage professionnel et à moins de 20 % d’erreur en français, la méthode publiée par Handy : « Meilleur équilibre » (erreur et attente après 30 s de dictée sur GPU), « Le plus rapide sur CPU », « Le plus précis ». Six au plus.

## Fichiers

| Chemin | Rôle |
|---|---|
| `windows/catalog/voice-models.json` | Modèles intégrés, relus en PR. Embarqués dans l’application. |
| `windows/catalog/handy-models.json` | Copie de `catalog.json` de `@handy-computer/models` 0.3.0 (MIT, © Handy), pour le hors-ligne. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogManifest.cs` | Forme normalisée d’une entrée (schéma 1). |
| `windows/src/OpenClicky.Core/Speech/Catalog/NpmPackage.cs` | Vérification du registre npm (signature, SHA-512) et lecture bornée du `.tgz`. |
| `windows/src/OpenClicky.Core/Speech/Catalog/HandyCatalog.cs` | Conversion du catalogue de Handy en entrées. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogStore.cs` | Modèles intégrés + Handy, cache, actualisation en arrière-plan. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceRecommendations.cs` | Recommandations françaises. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogPresentation.cs` | Statut réel sur ce PC, textes des mesures, mémoire, recherche, filtres. |
| `windows/src/OpenClicky.Core/Speech/Catalog/InferenceEngineRegistry.cs` | Registre des moteurs, compatibilité, versions. |
| `windows/src/OpenClicky.Core/Speech/Catalog/BuiltInEngines.cs` | Moteurs sherpa-onnx et Pocket TTS. |
| `windows/src/OpenClicky.Core/Speech/Catalog/VoiceCatalogValidator.cs` | Règles de sécurité de chaque entrée. |
| `windows/src/OpenClicky.Core/Speech/Catalog/ResumableDownload.cs`, `ModelStorage.cs` | Téléchargement reprenable, dossier des modèles déplaçable. |
| `windows/src/OpenClicky.Windows/MainWindow/SettingsVoiceCatalogPage.cs` | En-tête, catalogue complet, dossier des modèles. |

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

## Nouveaux modèles et maintenance

- **Reconnaissance** : un nouveau modèle publié par Handy apparaît tout seul dans la page, avec son statut. Il devient téléchargeable dès que le moteur de sa famille est intégré à l’application (une PR de code, pas de catalogue).
- **Modèles intégrés** (`voice-models.json`) : modifiés seulement par une PR, avec la taille et le SHA-256 réels de chaque fichier.
- Aucune clé, aucun secret, aucun workflow de publication, aucune branche de catalogue. Pas de workflow de veille : la source publique est elle-même mise à jour par Handy.
