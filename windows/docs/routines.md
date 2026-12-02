# Routines personnelles (Mission 6)

Une **routine** enchaîne plusieurs actions autorisées en une seule commande : « Mode Travail » ouvre tes applications et tes sites, « Capturer une idée » crée une note, « Préparer une réunion » ouvre tes notes et tes outils. Code : `windows/src/OpenClicky.Core/Routines/` (logique et tests), `windows/src/OpenClicky.Windows/Routines/` (fenêtres).

## Utiliser

- **Créer ou modifier** : Alt + Espace › « Gérer les routines », ou tape `routine Mon nom` puis Entrée. Pars d’un modèle (Mode Travail, Mode Création, Préparer une réunion, Capturer une idée, Ouvrir une sélection) ou d’une routine vide.
- **Lancer** : tape son nom ou son **alias** dans Alt + Espace (l’alias exact arrive en premier), puis Entrée. `routine` seul liste toutes les routines.
- **Raccourci global** : dans Alt + Espace, sélectionne la routine, Ctrl + K, puis « Raccourci » (raccourcis du lanceur, beta.7).
- **Aperçu** : bouton « Aperçu » de l’éditeur, Ctrl + Y dans le lanceur, et la fenêtre d’exécution qui affiche toutes les étapes avant de commencer.
- **Progression et annulation** : la fenêtre d’exécution montre l’état de chaque étape ; « Annuler » (ou Échap) arrête avant l’étape suivante. Elle se ferme seule quelques secondes après un succès.
- **Erreurs** : une étape qui échoue arrête la routine, sauf si « Continuer la routine si cette étape échoue » est coché. Le message final dit combien d’étapes ont réussi.

## Sécurité

- Les étapes sont **uniquement des actions du registre commun** des extensions (voir [extensions.md](extensions.md)) : ouvrir une application par son nom, une adresse http(s), un dossier, un document, créer une note, copier un texte, attendre, afficher un message, ouvrir les paramètres ou la dictée. **Aucun script shell, aucune ligne de commande**, rien de généré ni d’exécuté par une IA.
- Un programme ou un script (`.exe`, `.bat`, `.ps1`, `.lnk`…) n’est jamais ouvert, même confirmé.
- Les **actions sensibles** (ouvrir un fichier, et plus tard verrouiller la session ou agir sur les fenêtres) demandent une confirmation à chaque lancement.
- La routine est revalidée juste avant de démarrer : si une extension a été désactivée ou un argument n’est plus valide, rien ne s’exécute et la fenêtre dit quoi corriger.
- Une même routine ne tourne qu’une fois à la fois.

## Données

`%LOCALAPPDATA%\PleyCompanion\routines.json`, format versionné `{ "version": 1, "routines": [ … ] }` (au plus 200 routines, 40 étapes chacune). Un fichier illisible est mis de côté (`routines.json.broken-<date>`) et jamais écrasé ; un fichier écrit par une version plus récente est lu sans être réécrit. Ce fichier ne contient ni clé ni jeton. L’export et la restauration passent par la bibliothèque de données (Mission 7), qui revalide chaque routine importée.

## Vérifications

- Tests Core : `windows/tests/OpenClicky.Core.Tests/Routines/` (stockage, validation, aperçu, exécution, annulation, lanceur).
- Sonde CI : `PleyCompanion.exe --pley-smoke-routines <dossier>` (artefact `windows-x64-routines`), avec les vraies actions sur des services simulés : rien n’est lancé sur le runner.
