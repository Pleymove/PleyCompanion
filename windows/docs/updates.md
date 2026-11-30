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
| `.github/workflows/windows-publish.yml` | Publication manuelle d’une version sur GitHub Releases. |

- **Source unique** : `https://github.com/Pleymove/PleyCompanion`, lue sans jeton. Aucun jeton n’est embarqué dans l’application. Les brouillons et les préversions (prerelease) sont invisibles pour l’application.
- **Intégrité** : Velopack compare la taille et le SHA-256 de chaque paquet téléchargé avec le flux `releases.pleycompanion-win-x64.json` de la publication. Un paquet non conforme est supprimé et rien n’est installé.
- **Différentiel** : si la version installée a gardé son paquet complet, Velopack télécharge d’abord le paquet delta, plus léger. En cas d’échec du delta, il bascule automatiquement sur le paquet complet.
- **Données conservées** : les réglages, clés API, modèles vocaux et raccourcis sont dans `%LOCALAPPDATA%\PleyCompanion`, hors du dossier de l’application que Velopack remplace. Ils ne sont jamais touchés.
- **Copie non installée** (exécution depuis `bin/` ou `publish/`) : les mises à jour sont désactivées et le panneau le dit.

## Limites actuelles, sans signature numérique

L’installateur et l’application ne sont pas signés (voir [code-signing.md](code-signing.md)).

- À la **première installation**, Windows SmartScreen peut afficher « Windows a protégé votre ordinateur ». Il faut cliquer sur « Informations complémentaires » puis « Exécuter quand même ». Les mises à jour suivantes passent par Velopack et ne déclenchent pas SmartScreen.
- Le SHA-256 protège contre un fichier abîmé ou tronqué, pas contre une publication malveillante : le flux et les paquets viennent de la même publication GitHub. La sécurité repose donc sur HTTPS et sur le contrôle du dépôt (compte GitHub de Pierre, double authentification, publication réservée au workflow manuel).
- Un antivirus peut examiner plus longuement un exécutable non signé après une mise à jour.
- Une signature (par exemple SignPath Foundation, gratuite pour les projets libres) supprimerait l’avertissement SmartScreen. Elle n’est pas activée et ne le sera pas sans l’accord de Pierre.

## Première publication sur GitHub Releases

À faire **une seule fois que la PR 0.12.8 est validée et fusionnée dans `main`, et seulement avec l’accord explicite de Pierre**.

1. Vérifier que `windows/Directory.Build.props` indique `0.12.8` sur `main` et que le dernier run « Windows x64 - build, tests and installer » de `main` est vert.
2. Relire les nouveautés : `windows/release-notes/0.12.8.md`. Elles s’affichent dans l’application et sur la page de la publication.
3. Ouvrir **Actions › Windows x64 - publish a GitHub release › Run workflow** ([lien direct](https://github.com/Pleymove/PleyCompanion/actions/workflows/windows-publish.yml)).
4. Choisir la branche `main`, puis remplir :
   - Version : `0.12.8`
   - Confirmation : `PUBLIER 0.12.8`
   - Publication : `brouillon` (recommandé la première fois)
5. Le workflow vérifie la demande, compile, lance les tests Core, construit les paquets Velopack, vérifie chaque SHA-256, crée le brouillon `v0.12.8`, le retélécharge depuis GitHub et revérifie `SHA256SUMS.txt`. Le résumé du run liste les fichiers et leurs empreintes.
6. Ouvrir [Releases](https://github.com/Pleymove/PleyCompanion/releases) : le brouillon « PleyCompanion 0.12.8 » contient `PleyCompanion-Setup.exe`, `PleyCompanion.Windows-0.12.8-…-full.nupkg`, `releases.pleycompanion-win-x64.json` et `SHA256SUMS.txt`. Tant qu’il reste un brouillon, aucune application ne le voit.
7. Pour publier : « Edit », cocher « Set as the latest release », puis « Publish release ». L’étiquette `v0.12.8` est alors créée sur le commit publié.
8. Installer une dernière fois à la main `PleyCompanion-Setup.exe` depuis la publication (ou garder la 0.12.8 installée depuis l’artefact de la PR). Les versions suivantes arriveront par l’application.

Pour une version suivante (0.12.9…) : même procédure. Le workflow récupère alors la publication précédente pour fabriquer le paquet différentiel.

Option recommandée : dans **Settings › Environments › publication-windows**, ajouter Pierre comme « Required reviewer ». Chaque publication attendra alors son approbation dans GitHub avant de démarrer.

Ce que le workflow refuse : un lancement depuis une autre branche que `main` ou sur un commit qui n’est plus le dernier de `main`, une version différente de `Directory.Build.props`, une version pas plus récente que la dernière publiée, une confirmation inexacte, une étiquette ou une publication (même brouillon) déjà existante. Rien n’est jamais remplacé : pour refaire une publication, il faut supprimer soi-même le brouillon.

## Validation automatique (CI)

Le job `windows-update` du workflow « Windows x64 - build, tests and installer » réalise une vraie mise à jour sur le runner Windows :

1. Il construit la 0.12.8 et une version de test `0.12.9-updatetest.1` (jamais publiée), avec son paquet différentiel.
2. Il installe la 0.12.8 avec `PleyCompanion-Setup.exe` et crée un profil avec réglages, fausses clés API, marqueurs de modèles Parakeet Ultra et Pocket Estelle et raccourcis.
3. `scripts/update-feed-server.py` sert le flux sur `127.0.0.1` dans plusieurs situations. La variable `PLEY_UPDATE_FEED`, acceptée uniquement pour une adresse locale, y redirige l’application installée.
4. Scénarios (`scripts/test-update.ps1`) : connexion impossible, paquets invalides, delta invalide avec repli sur le paquet complet, téléchargement coupé à mi-parcours puis « Réessayer », et enfin la vraie mise à jour : l’application est ouverte sur le panneau et `scripts/update-ui-driver.ps1` appuie par UI Automation sur « Rechercher les mises à jour », « Télécharger », puis « Installer et redémarrer ». Le test attend le redémarrage en 0.12.9 et vérifie que le profil est intact.
5. Rapports, journaux, flux et captures d’écran : artefact `windows-x64-update-test`.
