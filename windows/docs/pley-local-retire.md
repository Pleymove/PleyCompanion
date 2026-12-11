# Pley Local retiré (4 décembre 2026)

Pley Local, l’assistant que PleyCompanion faisait tourner lui-même avec llama.cpp, n’a existé que dans la `0.14.0-beta.6` (PR #81). Pierre l’a retiré le 4 décembre 2026 : l’expérience d’un LLM local intégré ne le convainquait pas assez. Cette page dit ce qui reste et ce que devient un profil qui l’a utilisé. L’étude d’origine est gardée dans [docs/etudes/pley-local.md](../../docs/etudes/pley-local.md).

## Ce qui a été retiré

- Le code `Core/LocalLlm` et `Windows/LocalLlm`, la carte « Assistant gratuit sur ce PC » de Fournisseurs IA, la préparation du serveur pendant la question (`CompanionManager.PleyLocal`), le prompt compact local.
- Le moteur llama.cpp (téléchargement, `llama-server`, superviseur), le catalogue des 7 modèles de langage, le banc `pley-local-bench.yml` et son dossier.
- Le bouton d’accueil « Installer mon assistant gratuit » (retiré par la mission de l’accueil).

## Ce qui est gardé

- Tous les modèles et moteurs vocaux locaux : Parakeet, Voxtral (transcribe.cpp), Moonshine, Estelle (Pocket TTS), Supertonic, Kokoro et les autres. Rien dans leurs dossiers n’est lu ni supprimé.
- Les fournisseurs cloud, l’abonnement ChatGPT par Codex App Server, les clés API.
- Ollama, LM Studio et le serveur compatible OpenAI, regroupés avec les clés des services vocaux dans le pli « Fournisseurs avancés » de Fournisseurs IA, fermé par défaut.

## Profil qui utilisait Pley Local

- `shell.json` n’est pas réécrit. `answerSource` ou `answerFallbackSource` à `"pleyLocal"` désigne une source **retirée** (`ProviderAvailability.Retired`) : elle n’est jamais routée, jamais remplacée par le mode automatique. Si c’était le fournisseur principal, seul le secours que la personne a choisi peut répondre ; sinon l’assistant dit « Pley Local a été retiré de PleyCompanion. Choisissez un autre fournisseur… ». Le sélecteur affiche « Pley Local (retiré) » jusqu’à ce qu’un autre choix soit fait.
- Vingt secondes après le démarrage, l’application lit en arrière-plan ce que Pley Local a laissé et, s’il y a quelque chose à dire, affiche **une seule** notification (préférence `pleyLocal.retired.notified`) qui ouvre Fournisseurs IA.
- La carte « Pley Local a été retiré », sous le choix du fournisseur, explique ce qui a changé et propose « Supprimer ses fichiers (taille) » après confirmation, ou « Masquer ce message » (préférence `pleyLocal.retired.noticeHidden`).

## Fichiers supprimés sur accord

Seulement ces noms exacts (`Core/Providers/PleyLocalRetirement.cs`) :

| Où | Quoi |
|---|---|
| dossier des modèles | `llm-<id>` pour les 7 modèles du catalogue de la beta.6 |
| dossier des modèles | `llama.cpp/<version>-<paquet>` contenant `pley-engine.json`, et `llama.cpp/_downloads` ; `llama.cpp` lui-même seulement s’il est vide ensuite |
| `%LOCALAPPDATA%\PleyCompanion` | `pley-local.json` |

Avant la suppression, un `llama-server` encore ouvert depuis `llama.cpp` du dossier des modèles est arrêté ; aucun autre processus n’est touché. La suppression prend le verrou du dossier des modèles (`ModelStorage.TryBeginModelWork`) : elle attend la fin d’un déplacement ou d’un téléchargement.

## Vérifier à la main (PC avec la beta.6 et Pley Local installé)

1. Installer la bêta suivante par la mise à jour intégrée.
2. Au bout d’environ 20 secondes, une notification « Pley Local a été retiré » apparaît une fois.
3. Fournisseurs IA : la carte explique la situation ; le fournisseur principal affiche « Pley Local (retiré) » ; une question à l’assistant répond par la phrase de retrait (ou par le secours choisi).
4. « Supprimer ses fichiers » : confirmation, puis notification avec l’espace libéré. Les dossiers `llm-*` et `llama.cpp` ont disparu du dossier des modèles ; Parakeet, Voxtral et Estelle fonctionnent toujours.
5. Choisir un autre fournisseur principal : la carte disparaît.
