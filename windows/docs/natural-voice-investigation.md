# Synthèse vocale naturelle : état de l'étude

État : l'intégration 0.12.5 utilise désormais le moteur natif pour Estelle dans le catalogue, l'aperçu et les réponses de l'assistant. Le test de l'application publiée a validé téléchargement, activation persistée, génération, annulation et suppression. Voir [le guide actuel](../README.md#pocket-tts--estelle-0125) pour l'utilisation et les limitations. Les sections d'étude ci-dessous conservent les vérifications initiales ; le streaming natif et le maintien du moteur en mémoire sont reportés.

## Pocket TTS

- [Implémentation officielle](https://github.com/kyutai-labs/pocket-tts), code consulté au commit `9c26eb08dcdc4b2bcec88036f0e97f55db676610` : port Rust, binaires Windows x64, synthèse par blocs, modèles français et choix de voix. Les binaires x64 normaux demandent AVX2 ; une variante v2 existe pour les processeurs SSE4.2. Le code est MIT.
- La configuration française distingue les [poids avec clonage](https://huggingface.co/kyutai/pocket-tts) des [poids sans clonage](https://huggingface.co/kyutai/pocket-tts-without-voice-cloning). Les cartes indiquent CC BY 4.0 ; les poids avec clonage sont soumis à acceptation des conditions sur Hugging Face. La gestion du consentement et de l'accès doit être conçue avant toute option de clonage. Les licences des [enregistrements de référence](https://huggingface.co/kyutai/tts-voices) sont distinctes et doivent être vérifiées par voix.
- La documentation officielle identifie Estelle comme voix française. Les fichiers et les embeddings compatibles avec la version exacte du modèle et du moteur restent à vérifier en exécutant une synthèse Windows ; il ne faut pas déduire que toutes les autres voix prédéfinies sont françaises.
- Le port Rust applique la configuration de fin de phrase du modèle et ignore une détection EOS prématurée au début. Ce comportement mérite une comparaison avec les phrases longues et courtes ; il ne prouve pas l'absence de troncature pour tous les modèles. Un [signalement Sherpa](https://github.com/k2-fsa/sherpa-onnx/issues/3755) décrit des troncatures avec des exports français et une version précise de Sherpa. Cela ne permet pas de conclure que tous les exports ou versions actuels sont incompatibles.
- Le serveur officiel diffuse le WAV progressivement, mais il faut encore valider le protocole, l'annulation, la durée de vie du processus et la lecture au fil de l'eau dans PleyCompanion. Le chemin actuel de `LocalSpeechVoice` attend un WAV complet : le simple ajout d'un modèle ne fournit pas le streaming.

## Alternative Phonon

Le moteur [xn-ptts](https://github.com/gradium-ai/xn-ptts) est proposé sous licences MIT/Apache-2.0 ; les droits des modèles sont distincts. [Phonon 40M français](https://huggingface.co/gradium/phonon-40m-fr) est annoncé sous CC BY-NC 4.0 avec accès soumis à conditions ; ce n'est pas une substitution générale sans restriction commerciale. Aucun essai de ce modèle n'a été effectué ici.

## Critères de validation initiaux (historique)

Épingler et vérifier les binaires, les poids et les voix, puis tester sur Windows x64 le téléchargement, l'installation, la sélection, la suppression, la prévisualisation, les longues phrases et l'arrêt pendant génération et lecture. Mesurer sur le même matériel la latence jusqu'au premier échantillon, les temps froid et chaud, le facteur temps réel et le pic mémoire du processus moteur. Contrôler la mise à niveau depuis 0.12.4 et écouter les WAV comparatifs avant toute conclusion perceptive.

Le smoke test existant enregistre désormais `kokoro-fr.wav` et `piper-fr.wav` sur la même phrase dans l'artefact `windows-x64-voice-measurements`. Le rapport indique les temps de génération complète et le rapport durée de génération / durée audio ; ce n'est ni une mesure de premier son ni un benchmark contrôlé. Les fichiers et chiffres n'existent que si le job Windows a effectivement réussi à les produire.

## Première synthèse Pocket sur Windows x64

Le [job Windows du 29 novembre 2026](https://github.com/Pleymove/PleyCompanion/actions/runs/46272921199/job/141377649412) a exécuté le binaire officiel de la release `v4.0.1` (CLI 3.3.0) avec la configuration française, les poids sans clonage et l'embedding Estelle locaux. La sortie est disponible dans [l'artefact WAV](https://github.com/Pleymove/PleyCompanion/actions/runs/46272921199/artifacts/15314309688). Le WAV est structurellement valide ; aucune écoute ni vérification de l'intégralité de la phrase n'a été faite.

Empreintes SHA-256 relevées lors de l'essai et désormais vérifiées par le script :

- Archive Windows x64 : `98753041f2e65744b989776f87bccb93f1f574a08afe1890c5427ec94cd6309c` (correspond au SHA256SUMS de la release).
- Poids français : `56366cfed6c25bfcd3bf4c61e66e06efaf52e78a5d06e1dcade1c588495bc699`.
- Tokenizer : `6211acffe9cb95172f71f0051f18e26ea305b2b32ea00b331ee976551c70887f`.
- Embedding Estelle : `d9efd55657f74ba9483caec23f9fd1d155e121b058feef86af3760d54ea8aa15`.

La carte des voix Kyutai décrit l'enregistrement source d'Estelle `unmute-prod-website/developpeuse-3.wav` comme CC0 (les exceptions nommées dans la [carte](https://huggingface.co/kyutai/tts-voices) ne le concernent pas). Les poids restent soumis aux conditions CC BY 4.0 de leur dépôt. L'exécutable testé demande AVX2 selon la documentation officielle ; ce seul essai ne valide pas les machines plus anciennes.

Le processus a mis 1,224 s pour générer un WAV de 3,04 s sur ce runner, chargement compris. Ce chiffre isolé n'est pas une mesure de latence du premier son ni une comparaison à chaud ou une mesure de mémoire.

## Latence d'Estelle (0.13.0, mission « Réduire la latence vocale », PR #36)

Mesures sur le runner `windows-2025` de GitHub Actions, sonde `VoiceLatencyProbe` du test `--pley-smoke-voice-fr`, mêmes textes et même binaire officiel v4.0.1 (CLI 3.3.0) mesurés l'un après l'autre sur le même runner. « Premier son, partie locale » = l'audio du premier morceau prêt à jouer ; le délai du fournisseur de réponses (réseau, modèle) s'y ajoute et n'est pas mesuré en CI.

Version livrée (tampon adaptatif, run [46768138523](https://github.com/Pleymove/PleyCompanion/actions/runs/46768138523), job `windows-client`) :

| Mesure | Avant (un processus par morceau) | Lecture progressive (défaut) | Serveur gardé prêt (facultatif) |
|---|---|---|---|
| Premier morceau, 2,12 s d'audio | 820 ms | **527 ms** (tampon 300 ms), 0 attente | 631 ms |
| Deuxième morceau, 5,88 s | 1 807 ms | jouable à 1 866 ms (tampon 600 ms), 0 attente | 1 541 ms |
| Troisième morceau, 13,64 s | 4 240 ms | jouable à 2 058 ms (tampon 600 ms), 0 attente | 3 505 ms |

Les morceaux suivants sont préparés pendant que le précédent est dit : leur temps ne s'entend pas (0 ms de silence entre les morceaux, avant comme après). Seul le premier morceau fixe le délai entendu.

Historique des réglages du tampon de démarrage (même sonde) :

| Run | Tampon | Premier morceau avant → progressif | Attentes pendant la lecture |
|---|---|---|---|
| [46758984172](https://github.com/Pleymove/PleyCompanion/actions/runs/46758984172) | 300 ms partout | 799 → 524 ms | 1 attente de 174 ms (morceau de deux phrases) |
| [46764364822](https://github.com/Pleymove/PleyCompanion/actions/runs/46764364822) | 600 ms partout | 907 → 801 ms | aucune |
| [46768138523](https://github.com/Pleymove/PleyCompanion/actions/runs/46768138523) | 300 ms pour une phrase courte, 600 ms sinon | 820 → 527 ms | aucune |

- Le chargement du modèle et de la voix coûte environ 250 ms à chaque processus.
- Lecture progressive : le même processus `generate` qu'avant, son WAV lu pendant qu'il est écrit. Les durées audio sont identiques à l'avant (2,12 / 5,88 / 13,64 s) ; les échantillons ne sont pas identiques bit à bit d'un lancement à l'autre (le moteur n'est pas strictement reproductible), comme deux lancements de l'avant. Pocket marque une pause dans sa sortie à chaque nouvelle phrase d'un morceau, d'où le tampon de 600 ms pour un morceau de plusieurs phrases. Désactivable : `shell.json`, `localVoiceProgressive` = `off`.
- Serveur gardé prêt (`pocket-tts serve`) : gain plus faible que la lecture progressive sur le premier morceau, et le serveur officiel n'a ni jeton d'accès ni contrôle de l'en-tête Host. Son interruption est irrégulière : 13 ms, 29 ms puis 3 563 ms selon les runs. Il reste désactivé par défaut (`localVoiceKeepReady` = `listening` ou `always` pour l'essayer).
- Parakeet Ultra : 2 516 ms à froid, 479 ms à chaud pour 3 s d'audio. Le préchargement à l'appui de Ctrl + Win existe déjà. Piste non traitée : une lecture des mots en direct (toutes les secondes, sur toute la prise) encore en cours au relâchement retarde la transcription finale.

## Parakeet Ultra gardé prêt et interruption par la voix (PR #45)

Deux options, **désactivées par défaut**, mesurées dans le test vocal Windows (`--pley-smoke-voice-fr`, run [46779982910](https://github.com/Pleymove/PleyCompanion/actions/runs/46779982910), job `windows-client`).

**Parakeet Ultra gardé prêt** (`shell.json` : `"dictationKeepReady": "always"`). Par défaut, le modèle se charge à l'appui de Ctrl + Win et se libère après 3 minutes sans prise. Délai entre le relâchement et le texte final, prise envoyée en temps réel avec les mots en direct :

| Prise | Après une pause (défaut) | Gardé prêt |
|---|---|---|
| Courte (1,2 s) | 2 137 ms | 228 ms |
| Phrase (3,23 s) | 816 ms | 390 ms |

Mêmes mots dans les deux cas. Le prix : 699 Mo de mémoire privée (734 Mo de mémoire de travail) pour le processus d'Ultra, tant que l'application tourne. La mémoire basse libère toujours le modèle, qui attend alors la prise suivante. Un premier run (46777059943) donnait 2 701 → 382 ms pour la prise courte.

**Interruption d'Estelle par la voix en mains libres** (`"handsFreeInterrupt": "on"`). Sans annulation d'écho : la voix doit être nettement plus forte que l'écho de la réponse capté par le micro. Réglages balayés sur les trois vraies pièces d'Estelle (21,6 s) mélangées comme écho à trois niveaux, avec une seconde vraie voix par-dessus :

- Aucune fausse interruption sur Estelle seule, pour toutes les combinaisons essayées (marge 1,5 à 2,5, 6 à 12 trames sur 15).
- Réglage retenu, marge 2 et 8 trames sur 15 : une voix 4 fois plus forte que l'écho arrête Estelle (540 ms en moyenne, silence initial de la voix compris), 8 fois en 420 ms ; avec un casque, une voix à RMS 0,02 en 420 ms. Une voix 2 fois plus forte que l'écho n'interrompt pas.
- Le premier réglage (marge 2,5, 12 trames sur 15) ratait une voix calme au casque : c'est ce qui a fait changer les valeurs.
- Une vraie pièce (réverbération, couleur des haut-parleurs) reste à vérifier à la main. D'où la désactivation par défaut et le conseil du casque.
