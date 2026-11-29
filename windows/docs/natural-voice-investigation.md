# Synthèse vocale naturelle : état de l'étude

État : travail en cours, aucun nouveau moteur n'est proposé dans l'application. Aucun test d'écoute, essai de Pocket sur Windows, mesure de premier son ou comparaison de mémoire n'a été réalisé dans cette étude.

## Pocket TTS

- [Implémentation officielle](https://github.com/kyutai-labs/pocket-tts), code consulté au commit `9c26eb08dcdc4b2bcec88036f0e97f55db676610` : port Rust, binaires Windows x64, synthèse par blocs, modèles français et choix de voix. Les binaires x64 normaux demandent AVX2 ; une variante v2 existe pour les processeurs SSE4.2. Le code est MIT.
- La configuration française distingue les [poids avec clonage](https://huggingface.co/kyutai/pocket-tts) des [poids sans clonage](https://huggingface.co/kyutai/pocket-tts-without-voice-cloning). Les cartes indiquent CC BY 4.0 ; les poids avec clonage sont soumis à acceptation des conditions sur Hugging Face. La gestion du consentement et de l'accès doit être conçue avant toute option de clonage. Les licences des [enregistrements de référence](https://huggingface.co/kyutai/tts-voices) sont distinctes et doivent être vérifiées par voix.
- La documentation officielle identifie Estelle comme voix française. Les fichiers et les embeddings compatibles avec la version exacte du modèle et du moteur restent à vérifier en exécutant une synthèse Windows ; il ne faut pas déduire que toutes les autres voix prédéfinies sont françaises.
- Le port Rust applique la configuration de fin de phrase du modèle et ignore une détection EOS prématurée au début. Ce comportement mérite une comparaison avec les phrases longues et courtes ; il ne prouve pas l'absence de troncature pour tous les modèles. Un [signalement Sherpa](https://github.com/k2-fsa/sherpa-onnx/issues/3755) décrit des troncatures avec des exports français et une version précise de Sherpa. Cela ne permet pas de conclure que tous les exports ou versions actuels sont incompatibles.
- Le serveur officiel diffuse le WAV progressivement, mais il faut encore valider le protocole, l'annulation, la durée de vie du processus et la lecture au fil de l'eau dans PleyCompanion. Le chemin actuel de `LocalSpeechVoice` attend un WAV complet : le simple ajout d'un modèle ne fournit pas le streaming.

## Alternative Phonon

Le moteur [xn-ptts](https://github.com/gradium-ai/xn-ptts) est proposé sous licences MIT/Apache-2.0 ; les droits des modèles sont distincts. [Phonon 40M français](https://huggingface.co/gradium/phonon-40m-fr) est annoncé sous CC BY-NC 4.0 avec accès soumis à conditions ; ce n'est pas une substitution générale sans restriction commerciale. Aucun essai de ce modèle n'a été effectué ici.

## Validation à terminer

Épingler et vérifier les binaires, les poids et les voix, puis tester sur Windows x64 le téléchargement, l'installation, la sélection, la suppression, la prévisualisation, les longues phrases et l'arrêt pendant génération et lecture. Mesurer sur le même matériel la latence jusqu'au premier échantillon, les temps froid et chaud, le facteur temps réel et le pic mémoire du processus moteur. Contrôler la mise à niveau depuis 0.12.4 et écouter les WAV comparatifs avant toute conclusion perceptive.

Le smoke test existant enregistre désormais `kokoro-fr.wav` et `piper-fr.wav` sur la même phrase dans l'artefact `windows-x64-voice-measurements`. Le rapport indique les temps de génération complète et le rapport durée de génération / durée audio ; ce n'est ni une mesure de premier son ni un benchmark contrôlé. Les fichiers et chiffres n'existent que si le job Windows a effectivement réussi à les produire.
