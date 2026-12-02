# Mes données : sauvegarde, restauration, conservation et effacement

Mission 7 (branche d’intégration 0.14). Fenêtre « Mes données », ouverte depuis Paramètres › Confidentialité › Mes données, ou dans Alt + Espace en tapant « données », « sauvegarde » ou « restaurer ».

## Ce que la fenêtre montre

Une ligne par catégorie de données, avec sa taille sur le disque et son nombre d’éléments :

| Catégorie | Où | Sauvegardée | Effaçable | Conservation |
|---|---|---|---|---|
| Notes | `Notes\notes.json` | oui (sans la corbeille, sans la position des fenêtres) | oui, vers la corbeille des notes (30 jours) | |
| Extraits | `snippets\snippets.json` | oui (sans les compteurs d’utilisation) | oui | |
| Liens rapides | `quicklinks.json` | oui | oui | |
| Dessins | `Vidéos\PleyCompanion` | projets, vidéos et images ; **pas** les animations HTML | oui, vers la corbeille de Windows | |
| Mots et styles de dictée | `dictation\*.json` | oui | dictionnaire et raccourcis vocaux (les styles restent) | |
| Routines | `routines.json` | oui, chaque routine revérifiée à l’import (`RoutineValidator`, actions connues de cette version) | oui | |
| Réglages | `preferences.json`, `shell.json` | oui, **sans aucun secret** (voir plus bas) | non | |
| Historique du presse-papiers | `clipboard\` (chiffré) | jamais | oui | réglage existant du presse-papiers (30 jours par défaut) |
| Historique des dictées | `dictation.sqlite` | jamais | oui | `dictation.history.retentionDays`, 0 = jusqu’à effacement (par défaut, comportement inchangé) |
| Audio des dictées échouées | `TakeAudio\` | jamais | oui | 100 au plus (inchangé) |
| Conversations | `conversations.json` | jamais | oui, par le store de l’assistant (oubliées aussitôt) | réglage de l’assistant vocal (`conversationRetentionDays`) |
| Journaux | `Logs\` | jamais | oui (fichiers en cours gardés) | |
| Cache des dessins | `DrawStage\` (WebView2) | jamais | oui (fichiers en cours gardés) | |
| Copies de sécurité | `Sauvegardes\` | jamais | oui | 5 dernières |
| Modèles vocaux | `Models\` | jamais | non : Paramètres › Modèles | |
| Autres fichiers | le reste du dossier | jamais | non | |

Les historiques sont élagués deux minutes après le démarrage, puis une fois par jour, et tout de suite quand une durée change. Les éléments épinglés ne sont jamais élagués.

## Le fichier de sauvegarde

`Sauvegarde PleyCompanion AAAA-MM-JJ HH.mm.pleysauvegarde` : une archive ZIP avec un `manifest.json` (format `pleycompanion-backup`, version 1, date, version de l’application, catégories, et pour chaque fichier sa taille et son SHA-256), puis un dossier par catégorie. Chaque catégorie écrit son propre petit JSON versionné (`pleycompanion-notes`, `pleycompanion-snippets`, `pleycompanion-quicklinks`, `pleycompanion-words`, `pleycompanion-routines`, `pleycompanion-settings`), indépendant du fichier interne de son module.

### Ce qui n’est jamais sauvegardé

- Les clés API, jetons, mots de passe et identifiants : un réglage est exclu si son nom le dit (`anthropicApiKey`, `refreshToken`, `amazonPollyCredentials`…) ou si sa valeur en a la forme (`sk-ant-…`, `AIza…`, `ghp_…`, JWT, clé privée…), voir `SecretFilter`.
- De `shell.json`, seuls les choix de voix, de langue, de fournisseur et de dessin voyagent (liste blanche `PortableShellFields`). Les adresses de serveurs, la commande de l’agent, ses dossiers autorisés, l’e-mail du compte restent sur le PC.
- Les préférences qui décrivent le PC plutôt que la personne : état des mises à jour et du canal, positions de fenêtres, migrations, visites guidées (`LocalOnlyPrefixes`).
- Les notes et extraits dont le texte ressemble à une clé : laissés de côté et nommés dans le résumé, sauf si la case « Inclure les notes et extraits qui ressemblent à une clé ou un mot de passe » est cochée.
- Les historiques (presse-papiers, dictées, conversations), les extensions, les journaux, les caches et les modèles.

## Restaurer

1. Ouvrir la sauvegarde : elle est vérifiée **entièrement** avant tout changement. Elle est refusée si elle est trop grosse (4 Go), a trop de fichiers (20 000), un nom de fichier qui pourrait sortir de son dossier (`..`, lecteur, racine, barre oblique inverse, caractère de contrôle, nom réservé de Windows), un fichier absent du manifeste ou en double, une taille ou un SHA-256 différent, un taux de compression de bombe ZIP (plus de 200:1), ou un format plus récent que l’application.
2. Aperçu : pour chaque catégorie, combien d’éléments sont nouveaux, déjà présents, ou en double avec un contenu différent, et ceux refusés (avec la raison). Les catégories inconnues de cette version sont listées et ignorées.
3. Choix des catégories et des doublons : « Garder ma version » (par défaut), « Garder les deux » (l’élément importé est ajouté avec « (importé) »), « Remplacer par la sauvegarde ». Pour un réglage, « Garder les deux » garde le vôtre.
4. Avant le premier changement, une copie de sécurité des mêmes catégories est écrite dans `Sauvegardes\Avant restauration … .pleysauvegarde`. Si elle échoue, rien n’est restauré.

Chaque élément importé repasse par la validation de son module, comme s’il était saisi à la main : longueur des textes, abréviations déjà prises (l’extrait arrive sans), liens en http et https seulement. Un dessin est relu comme projet PleyCompanion (`DrawingProject.Read`), une image doit commencer comme un PNG et une vidéo comme un MP4 ; les fichiers sont écrits à côté puis renommés une fois complets.

## Ajouter une catégorie (pour les autres modules)

Implémenter `IDataCategory` (ou dériver `ItemCategory<T>` pour une liste d’éléments avec identité), puis `DataLibrary.Register(...)`. Un historique implémente `IRetainedDataCategory` avec sa clé de conservation. Les appels aux stores passent par `StoreThread` (le dispatcher WPF dans l’application). Branchés depuis : routines (Mission 6) et conversations (Mission 2). Prévu : réglages de la dictée intelligente (`dictation\smart-dictation.json`, Mission 1). Les extensions (dossiers, `extensions.json`) ne sont jamais sauvegardées.

## Fichiers

- Core : `windows/src/OpenClicky.Core/DataLibrary/**` ; tests : `windows/tests/OpenClicky.Core.Tests/DataLibrary/**`.
- Windows : `windows/src/OpenClicky.Windows/DataLibrary/**` (module, fenêtre, sonde).
- Lignes d’intégration (commit séparé) : `AppComposition.cs`, `Program.cs`, `SettingsCatalog.cs`, `SettingsLayout.cs`, `SettingsPrivacyPage.cs`, étape de sonde dans `windows-release.yml`.

## Vérifications manuelles (PC Windows)

1. Paramètres › Confidentialité › Mes données › Ouvrir… : la fenêtre affiche chaque catégorie avec une taille, et un total.
2. Créer une sauvegarde dans Documents. Ouvrir le fichier avec l’Explorateur (renommé en .zip) : aucune clé API dans `settings/settings.json`.
3. Supprimer une note de test, puis Restaurer › ouvrir la sauvegarde : l’aperçu annonce 1 nouveau pour Notes ; restaurer : la note revient, une copie de sécurité est proposée.
4. Restaurer la même sauvegarde une seconde fois : l’aperçu n’annonce rien à restaurer.
5. Historique des dictées › Conserver : 7 jours. Les dictées plus anciennes non épinglées disparaissent de l’historique.
6. Journaux › Effacer… : confirmation, puis la taille baisse.
7. Alt + Espace, taper « sauvegarde » : « Sauvegarder mes données » ouvre la fenêtre sur la sauvegarde.
