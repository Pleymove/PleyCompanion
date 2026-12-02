# Extensions PleyCompanion (Mission 5)

PleyCompanion s’enrichit par des **extensions** décrites par un manifeste versionné. Le lanceur (Alt + Espace), le menu Ctrl + K et les routines utilisent le même mécanisme. Code : `windows/src/OpenClicky.Core/Extensions/`, interface : `windows/src/OpenClicky.Windows/Extensions/`.

## Deux sortes d’extensions

| | Intégrées | Locales |
|---|---|---|
| Où | Compilées dans PleyCompanion et relues avec lui | Un dossier `%LOCALAPPDATA%\PleyCompanion\Extensions\<id>\` contenant un `extension.json` |
| Code | Oui (C#, dans le dépôt) | **Aucun** : uniquement des données |
| Par défaut | Activées | Désactivées jusqu’à ce que tu les actives |
| Exemples | Calculatrice, presse-papiers, Pley Notes, dessins, liens rapides, extraits, fichiers, commandes système | Recherche sur un site, texte à copier, note pré-remplie |

Règles de sécurité :

- **Aucune exécution de code tiers.** Une extension locale ne peut qu’ouvrir une adresse http(s), copier un texte ou lancer une action du registre commun pour laquelle elle a la permission.
- **Aucun téléchargement.** PleyCompanion ne télécharge et n’installe jamais d’extension : tu copies toi-même le dossier.
- **Permissions explicites.** Le manifeste les déclare, la fenêtre « Extensions » les affiche, et l’activation demande un second clic « Autoriser ces permissions et activer ». Une nouvelle version qui demande plus est désactivée jusqu’à une nouvelle approbation.
- **Adresses verrouillées.** Le site (schéma et nom d’hôte) est fixé par le manifeste ; le texte tapé est encodé et ne peut aller que dans le chemin, la requête ou le fragment.
- **Isolation.** Une erreur dans une extension est interceptée et journalisée. Après 3 erreurs de suite, l’extension est suspendue pour la session et le lanceur continue sans elle. Une copie dans le presse-papiers sans la permission `clipboard.write` est refusée.
- **Actions sensibles confirmées** (ouvrir un fichier, verrouiller la session…).

## Gérer les extensions

Alt + Espace, puis « Gérer les extensions ». La fenêtre liste les extensions intégrées puis locales, avec leur état (activée, désactivée, incompatible, manifeste invalide, suspendue, nouvelles permissions à approuver), leurs permissions, leurs commandes, leurs réglages et leurs erreurs. Les boutons « Ouvrir le dossier des extensions » et « Recharger » servent aux extensions locales.

Les décisions (activée ou non, permissions approuvées, réglages) sont dans `%LOCALAPPDATA%\PleyCompanion\extensions.json`. Ce fichier ne contient jamais de clé ni de jeton. Un fichier illisible ou écrit par une version plus récente n’est jamais écrasé.

## Créer une extension locale (exemple minimal)

1. Crée le dossier `%LOCALAPPDATA%\PleyCompanion\Extensions\exemple.wikipedia\` (le nom du dossier est l’identifiant).
2. Copie-y [`extensions/exemple.wikipedia/extension.json`](extensions/exemple.wikipedia/extension.json).
3. Ouvre « Gérer les extensions », clique « Recharger », sélectionne « Wikipédia », relis les permissions et active.
4. Tape `wiki tour eiffel` dans Alt + Espace : Entrée ouvre la recherche, Ctrl + K propose « Copier la recherche » et « Garder dans une note ».

```json
{
  "schema": 1,
  "id": "exemple.wikipedia",
  "name": "Wikipédia",
  "version": "1.0.0",
  "permissions": ["web.open"],
  "commands": [
    {
      "id": "rechercher",
      "title": "Rechercher sur Wikipédia",
      "keywords": ["wiki"],
      "run": { "type": "openUrl", "url": "https://fr.wikipedia.org/w/index.php?search={query}" }
    }
  ]
}
```

## Référence du manifeste (`schema` 1)

| Champ | Obligatoire | Règle |
|---|---|---|
| `schema` | oui | `1`. Un format plus récent est refusé (« trop récent »). |
| `id` | oui | `auteur.nom` en minuscules, chiffres et tirets. `pley.` est réservé aux extensions intégrées. Égal au nom du dossier. |
| `name` | oui | 60 caractères au plus. |
| `version` | oui | `1.0.0`. |
| `description`, `author` | non | Affichés dans la fenêtre de gestion. |
| `icon` | non | Code Segoe Fluent Icons (`"E721"`), sinon une pièce de puzzle. |
| `minAppVersion` | non | Version minimale de PleyCompanion (`"0.13.0"`). Sinon l’extension est « incompatible ». |
| `permissions` | non | Liste ci-dessous. Une permission inconnue rend le manifeste invalide. |
| `settings` | non | 20 au plus : `{ "key", "label", "type": "toggle" \| "text" \| "choice", "default", "choices" }`. |
| `commands` | oui (≥ 1) | 50 au plus. |

Commande : `id` (minuscules et tirets), `title`, `subtitle`, `icon`, `keywords` (10 au plus, sans espace), `run`, `actions` (6 au plus, chacune `{ "title", "run" }`, montrées dans Ctrl + K).

`run` :

- `{ "type": "openUrl", "url": "https://site/…{query}…" }` : permission `web.open`.
- `{ "type": "copyText", "text": "…{query}…" }` : permission `clipboard.write`.
- `{ "type": "action", "action": "notes.create", "arguments": { "title": "…", "text": "{query}" } }` : la permission de l’action.

Modèles : `{query}` est le texte tapé après le mot-clé (« wiki **tour eiffel** »), `{setting:cle}` un réglage de l’extension. Taille maximale du fichier : 64 Ko.

### Permissions

| Nom | Ce qu’elle permet | Sensible |
|---|---|---|
| `clipboard.read` | Lire l’historique du presse-papiers | oui |
| `clipboard.write` | Copier du texte | |
| `notes.read`, `notes.write` | Lire, créer et modifier des notes | |
| `drawings.read` | Lire les dessins enregistrés | |
| `files.read` | Rechercher et ouvrir des fichiers | oui |
| `web.open` | Ouvrir des pages web | |
| `apps.launch` | Lancer des applications installées | |
| `system.audio` | Volume et sortie audio | |
| `system.session` | Verrouiller la session | oui |
| `system.settings` | Paramètres et outils de Windows | |
| `system.info` | Informations du système | |
| `windows.manage` | Agir sur les fenêtres des autres applications | oui |
| `text.insert` | Écrire dans la fenêtre active | oui |
| `pley.app` | Ouvrir les fenêtres de PleyCompanion | |

Les noms ne changent jamais de sens ; de nouvelles permissions peuvent s’ajouter.

### Actions du registre commun

| Id | Paramètres | Permission | Sensible |
|---|---|---|---|
| `apps.open` | `app` (nom dans le menu Démarrer) | `apps.launch` | |
| `web.open` | `url` (http/https) | `web.open` | |
| `folders.open` | `path` (dossier complet) | `files.read` | |
| `files.open` | `path` (document ; programmes et scripts refusés) | `files.read` | oui |
| `notes.create` | `title`, `text` | `notes.write` | |
| `clipboard.copy` | `text` | `clipboard.write` | |
| `routine.wait` | `seconds` (1 à 60) | `pley.app` | |
| `pley.notice` | `text` | `pley.app` | |
| `pley.settings`, `pley.dictation` | aucun | `pley.app` | |

Les commandes système et la gestion des fenêtres du lanceur (Mission 4) rejoignent l’extension intégrée `pley.systeme` sous les mêmes noms de permissions.

## Compatibilité et versions

- `schema` décrit le format du manifeste ; PleyCompanion lit le format 1 et refuse un format plus récent.
- `version` est celle de l’extension. Une nouvelle version garde ses réglages ; si elle demande de nouvelles permissions, elle attend ton accord.
- `minAppVersion` protège des fonctions apparues dans une version plus récente de PleyCompanion.

## Pour les développeurs de PleyCompanion (extensions intégrées)

- Un module garde son `ILauncherProvider` (contrat de `Core/Launcher/LauncherProviders.cs`) et s’enregistre comme avant dans `providers` (AppComposition). `ExtensionHost.Adopt` l’enveloppe dans son extension grâce à `BuiltInExtensions.ProviderOwners` (même id, même ordre, mêmes mots-clés : favoris, alias et raccourcis restent valables).
- Son manifeste est écrit dans `BuiltInExtensions.cs`, avec les permissions réellement utilisées. Ses actions réutilisables vont dans le registre (`ActionDefinition` : paramètres typés, permission, sensibilité, `Run` asynchrone qui ne lance jamais de ligne de commande).
- Tests : `windows/tests/OpenClicky.Core.Tests/Extensions/`. Sonde CI : `PleyCompanion.exe --pley-smoke-extensions <dossier>` (artefact `windows-x64-extensions`).
