# Mises à jour intégrées (0.12.8)

Depuis la version 0.12.8, PleyCompanion se met à jour tout seul à partir des [GitHub Releases du dépôt Pleymove/PleyCompanion](https://github.com/Pleymove/PleyCompanion/releases). Il n’est plus nécessaire de télécharger le ZIP d’un run GitHub Actions et de réinstaller.

## Ce que voit l’utilisateur

- **Paramètres › Général › Mises à jour** : un panneau avec la version installée, la version disponible, ses nouveautés, la taille du téléchargement (différentiel ou complet), une barre de progression et un seul bouton à la fois : « Rechercher les mises à jour », « Télécharger », « Annuler », « Installer et redémarrer » ou « Réessayer ».
- **Rechercher automatiquement** (activé par défaut) : une vérification par jour, lancée 45 secondes après le démarrage puis toutes les heures si la dernière date de plus de 20 heures. Elle ne bloque jamais le démarrage. Un échec automatique reste silencieux et sera retenté.
- **Notification discrète** : une notification Windows par nouvelle version, une seule fois. Un clic ouvre le panneau. Si l’icône de notification est masquée, elle apparaît le temps de la notification.
- **Menu de l’icône de notification** : « Rechercher les mises à jour… », remplacé par « Mise à jour disponible : X.Y.Z… » quand une version a été trouvée.
- Une mise à jour déjà téléchargée lors d’une session précédente est proposée directement (« Installer et redémarrer »).

Le téléchargement ne démarre que sur demande, et l’installation seulement après « Installer et redémarrer » : PleyCompanion ne redémarre jamais de lui-même pendant une dictée.

## Fonctionnement

| Élément | Rôle |
|---|---|
| `Core/Updates/UpdateController.cs` | États (vérification, disponible, téléchargement, prête, échec), planification automatique, notification, réessai. Testé dans `tests/…/Updates`. |
| `Core/Updates/UpdateErrors.cs` | Traduit les erreurs en messages français : réseau, téléchargement interrompu, limite GitHub, paquet invalide. |
| `Core/Updates/UpdateText.cs` | Textes du panneau, tailles, date de la dernière vérification, nouveautés Markdown en texte simple. |
| `Windows/Companion/VelopackUpdateEngine.cs` | Velopack `UpdateManager` + `GithubSource` anonyme, canal `pleycompanion-win-x64`. |
| `Windows/MainWindow/SettingsUpdatesPanel.cs` | Le panneau graphite et violet, mis à jour sur place. |
| `.github/workflows/windows-publish.yml` | Préparation automatique d’un brouillon pour chaque version arrivée sur `main`, publication manuelle. |
| `.github/workflows/windows-verify-release.yml` | Après une publication, vraie mise à jour à travers GitHub Releases. |

- **Source unique** : `https://github.com/Pleymove/PleyCompanion`, lue sans jeton. Aucun jeton n’est embarqué dans l’application. Les brouillons et les préversions (prerelease) sont invisibles pour l’application.
- **Aucune redirection possible dans une version publique** : la variable `PLEY_UPDATE_FEED` n’est lue que par une « version de test des mises à jour », compilée exprès pour la CI avec `build-release.ps1 -UpdateTestFeed` (constante `PLEY_UPDATE_TEST_FEED`), et seulement pour une adresse de ce PC. Dans les versions publiques, ce code n’est pas compilé : aucune variable d’environnement ni aucun argument ne change le flux. La CI le vérifie sur l’installateur public, et le workflow de publication le revérifie avant chaque brouillon.
- **Intégrité** : Velopack compare la taille et le SHA-256 de chaque paquet téléchargé avec le flux `releases.pleycompanion-win-x64.json` de la publication. Un paquet non conforme est supprimé et rien n’est installé.
- **Différentiel** : si la version installée a gardé son paquet complet, Velopack télécharge d’abord le paquet delta, plus léger. En cas d’échec du delta, il bascule automatiquement sur le paquet complet.
- **Données conservées** : les réglages, clés API, modèles vocaux et raccourcis sont dans `%LOCALAPPDATA%\PleyCompanion`, hors du dossier de l’application que Velopack remplace. Ils ne sont jamais touchés.
- **Copie non installée** (exécution depuis `bin/` ou `publish/`) : les mises à jour sont désactivées et le panneau le dit.

## Limites actuelles, sans signature numérique

L’installateur, les paquets et l’application ne sont pas signés numériquement (voir [code-signing.md](code-signing.md)).

- Windows SmartScreen, Smart App Control ou un antivirus peuvent afficher des avertissements ou bloquer l’exécution, à l’installation comme après une mise à jour. Rien ne garantit qu’ils disparaissent, et cette documentation ne donne aucun moyen de les contourner : chacun décide selon les règles de son poste.
- Le SHA-256 protège contre un fichier abîmé ou tronqué, pas contre une publication malveillante : le flux et les paquets viennent de la même publication GitHub. La sécurité repose donc sur HTTPS et sur le contrôle du dépôt (compte GitHub de Pierre, double authentification, publication réservée au workflow manuel ou à Pierre).
- Une signature (par exemple SignPath Foundation, gratuite pour les projets libres) améliorerait la confiance accordée par Windows, sans garantie non plus. Elle n’est pas activée et ne le sera pas sans l’accord de Pierre.

## Préparer et publier une version

Chaque version validée arrive sur `main` par une PR. Ensuite :

1. **Préparation automatique d’un brouillon.** Quand `windows/Directory.Build.props` change sur `main`, le workflow « Windows x64 - prepare and publish a GitHub release » compile, lance les tests Core, construit une version publique, fabrique les paquets Velopack (avec le paquet différentiel depuis la publication précédente), vérifie chaque SHA-256, crée le brouillon `vX.Y.Z`, le retélécharge et revérifie `SHA256SUMS.txt`. Un brouillon est invisible pour les applications installées. Si un brouillon ou une publication existe déjà pour cette version, rien n’est remplacé. Le brouillon peut aussi être demandé à la main : Run workflow › `preparer-brouillon`.
2. **Relecture par Pierre** sur la page [Releases](https://github.com/Pleymove/PleyCompanion/releases) : nouveautés (`windows/release-notes/X.Y.Z.md`), fichiers `PleyCompanion-Setup.exe`, `PleyCompanion.Windows-X.Y.Z-…-full.nupkg` (et `-delta.nupkg` à partir de la deuxième publication), `releases.pleycompanion-win-x64.json`, `SHA256SUMS.txt`.
3. **Publication, uniquement avec l’accord explicite de Pierre** : [Actions › Windows x64 - prepare and publish a GitHub release › Run workflow](https://github.com/Pleymove/PleyCompanion/actions/workflows/windows-publish.yml), branche `main`, action `publier-brouillon`, version `X.Y.Z`, confirmation `PUBLIER X.Y.Z`. Le workflow revérifie le brouillon (empreintes, flux, commit présent sur `main`), le publie comme dernière version et contrôle ce que voit l’API GitHub anonyme. Le texte de la publication est repris de `windows/release-notes/X.Y.Z.md` tel qu’il est sur `main` au moment de publier : une note corrigée après le brouillon (un problème connu, par exemple) passe donc sans refaire les paquets. Publier le brouillon directement depuis GitHub (« Edit », « Publish release ») est aussi possible.
4. **Vérification du vrai flux GitHub.** À chaque publication, le workflow « Windows x64 - verify the published update feed » installe la version publiée précédente depuis sa propre publication, laisse l’application vérifier GitHub sans jeton, télécharger, vérifier et appliquer la nouvelle version, puis contrôle le redémarrage. Pour la toute première publication, il n’y a pas de version précédente : il installe la 0.12.8 publiée et vérifie qu’elle lit le flux GitHub et se trouve à jour. La vraie mise à jour par GitHub sera contrôlée à la publication suivante. Il peut être relancé à la main (Run workflow, avec une version de départ au choix).

### Première publication (0.12.8)

Après la fusion de la PR 0.12.8 dans `main`, le brouillon `v0.12.8` est préparé automatiquement (étape 1). Ensuite, avec l’accord de Pierre seulement : étapes 2 à 4. Puis installer `PleyCompanion-Setup.exe` de la publication sur le PC de Pierre (ou garder la 0.12.8 déjà installée depuis l’artefact de la PR) ; les versions suivantes arriveront par l’application.

Option recommandée : dans **Settings › Environments › publication-windows**, ajouter Pierre comme « Required reviewer ». Chaque publication attendra alors aussi son approbation dans GitHub.

Ce que le workflow refuse : une autre branche que `main`, un brouillon préparé sur un commit qui n’est plus le dernier de `main`, une version différente de `Directory.Build.props` ou pas plus récente que la dernière publiée, une confirmation inexacte, une étiquette ou une publication déjà existante pour la préparation, l’absence d’un brouillon unique pour la publication. Rien n’est jamais remplacé : pour refaire un brouillon, il faut d’abord le supprimer soi-même.

## Validation automatique (CI)

Le job `windows-update` du workflow « Windows x64 - build, tests and installer » réalise une vraie mise à jour sur le runner Windows :

1. Il construit, en versions de test des mises à jour (`-UpdateTestFeed`), la 0.12.8 et une version `0.12.9-updatetest.1` jamais publiée, avec son paquet différentiel.
2. Il installe la 0.12.8 avec `PleyCompanion-Setup.exe` et crée un profil avec réglages, fausses clés API, marqueurs de modèles Parakeet Ultra et Pocket Estelle et raccourcis.
3. `scripts/update-feed-server.py` sert le flux sur `127.0.0.1` dans plusieurs situations. La variable `PLEY_UPDATE_FEED`, lue seulement par ces versions de test et seulement pour une adresse locale, y redirige l’application installée.
4. Scénarios (`scripts/test-update.ps1`) : connexion impossible, paquets invalides, delta invalide avec repli sur le paquet complet, téléchargement coupé à mi-parcours puis « Réessayer », et enfin la vraie mise à jour : l’application est ouverte sur le panneau et `scripts/update-ui-driver.ps1` appuie par UI Automation sur « Rechercher les mises à jour », « Télécharger », puis « Installer et redémarrer ». Le test attend le redémarrage en 0.12.9 et vérifie que le profil est intact.
5. Rapports, journaux, flux et captures d’écran : artefact `windows-x64-update-test`.

Les autres jobs vérifient aussi la mise à niveau par l’installateur depuis la 0.12.6 et depuis la 0.12.7 (préférences, clés, modèles conservés), et que l’installateur public ignore `PLEY_UPDATE_FEED` et interroge le vrai flux GitHub.
