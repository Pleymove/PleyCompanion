# Espace personnel, étape 6 de l’accueil et visite Obsidian (mission F, 0.14)

Mission F de la refonte de l’accueil du 4 décembre 2026. PR vers `integration/0.14`.

## Ce que voit la personne

- **Étape 6 de l’accueil, « Donnez une mémoire à votre assistant »** : ce qu’Obsidian apporte (second cerveau, Markdown, contexte pour l’IA, préférences choisies, échanges gardés, tâches et projets, données lisibles sans PleyCompanion). Elle dit aussi ce qu’Obsidian ne fait pas : le modèle IA ne se réentraîne pas. Le coffre reste sur le PC, et des extraits ne partent au fournisseur IA configuré que si la personne l’autorise. Le bouton « Configurer mon espace Obsidian » ouvre la visite dans la même fenêtre. L’étape est facultative, et elle n’est notée réussie qu’après la vraie vérification.
- **Visite Obsidian** (`ObsidianTourStep`, 9 pages) : principe, Obsidian (détection, installation officielle par winget `Obsidian.Obsidian` ou page obsidian.md, jamais de plugin), coffre (coffres trouvés, création, autre dossier), préparation (dossiers `PleyCompanion/…` et base Pley Tasks), notes (migration accompagnée), permissions (Pley Memory, écriture, contexte IA, lecture des notes), échanges conservés (facultatif), vérification réelle (`VaultCheckup`), découverte avec de vrais exercices. Sa progression est dans `pley.obsidianTour`. Elle se relance depuis Paramètres › Général › « Visite Obsidian », depuis la page Espace personnel, ou depuis tout ancien bouton « Configurer Obsidian » (sauf si l’accueil est déjà ouvert : l’ancien assistant s’ouvre alors).
- **Page « Espace personnel »** des paramètres (identifiant `memory` inchangé, ligne `personal.space` en tête) : sept cartes (Obsidian et coffre, Mes notes, Mes tâches, Ma mémoire, Mes connaissances, Échanges conservés, Stockage et synchronisation), avec leur état et leur action. Commande « Espace personnel » dans Alt + Espace.

## Les notes dans le coffre

| Clé | Rôle |
|---|---|
| `notes.vault.enabled` | Le coffre est la référence des notes (après une migration vérifiée). Désactivé par défaut. |
| `notes.vault.folder` | Dossier des notes dans le coffre, `PleyCompanion/Notes` par défaut. |
| `notes.vault.migratedAt` | Date de la migration. |
| `memory.obsidian.keepExchanges` | Les échanges choisis sont gardés dans `PleyCompanion/Échanges`. Désactivé par défaut. |

- **Migration** (`NoteVaultMigration`, `NoteVaultBridge.MigrateAsync`). D’abord un aperçu, qui n’écrit rien. Après la confirmation, PleyCompanion copie `notes.json` dans `Notes\sauvegardes\notes-avant-obsidian-….json`, fait un premier passage, puis relit chaque note dans son fichier. Le coffre ne devient la référence qu’après cette relecture. Une note Markdown déjà présente dans le dossier devient une note, et un fichier identique est relié sans doublon.
- **Fichier** : une note donne un fichier `.md`, avec les propriétés `pley-id`, `created`, `origin`, `favorite`. Les autres propriétés écrites dans Obsidian sont gardées. Le titre vient du nom du fichier, ou de la première ligne quand elle lui correspond.
- **Réconciliation** (`NoteVaultReconciler`, Core, testée). Elle compare deux empreintes par note, celle du fichier et celle de la note. Elle suit les renommages et les déplacements, et importe une modification faite dans Obsidian seulement si la note n’a pas changé entre-temps. Si les deux côtés ont changé, elle garde une copie « (conflit du …) ». Une note mise à la corbeille envoie son fichier dans `.trash` du coffre, et l’inverse est vrai aussi. Elle retient les suppressions quand au moins 3 notes, et plus de la moitié, disparaissent d’un coup, jusqu’à ce que la personne confirme. Elle ignore les fichiers cloud non téléchargés, ceux de plus de 1 Mo, les liens et les jonctions.
- **Passages** (`NoteVaultBridge`) : 1,5 s après une modification locale, 1 s après un changement de fichier (FileSystemWatcher), et toutes les 2 minutes par sécurité. Les fichiers sont lus hors du fil de l’interface.
- **Coffre inaccessible** : l’état est affiché, et rien n’est recréé ailleurs. Les notes restent modifiables (cache `notes.json`) et sont réécrites au retour du coffre.
- **Un mécanisme par fichier** : quand le coffre est la référence, Pley Sync ne transporte plus les notes (`ISyncableCategory.SyncedElsewhere`). La synchronisation du coffre s’en charge. Pley Tasks garde sa base, Pley Memory son fichier `PleyCompanion/Pley Memory.md`. L’apparence et la place des notes flottantes restent sur le PC.
- **Quitter** : « Garder mes notes sur ce PC » défait les liens, et les fichiers restent dans le coffre.

## Vérifications automatiques

- Tests Core : `tests/OpenClicky.Core.Tests/PersonalSpace/` (migration, aller-retour, conflits, renommage, corbeille, retenue, coffre absent, Pley Sync, visite, état de l’espace, vérification, échanges).
- Sonde `--pley-smoke-personal-space <dossier>` (job `windows-client`, artefact `windows-x64-personal-space`). Elle utilise un profil et un coffre temporaires, le vrai pont, Pley Memory et Pley Tasks. Elle vérifie l’aperçu sans écriture, la migration sauvegardée et vérifiée, les modifications dans les deux sens, l’absence de doublon, la suppression vers la corbeille, le coffre inaccessible puis revenu, et le départ du coffre. Elle dessine la page (100 à 200 %) et les 9 pages de la visite.
- Sonde de l’accueil : l’étape 6 et les 9 pages de la visite dans `windows-x64-onboarding` (`accueil-06-memory-obsidian-…`).
