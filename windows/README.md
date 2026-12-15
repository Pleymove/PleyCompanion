# PleyCompanion pour Windows

PleyCompanion est issu du port Windows d’OpenClicky, écrit et maintenu en amont par Tan Wei Jie (Justin). Le stage de dessin et les modèles 3D ont notamment été apportés par darkworks. Le fork conserve la [licence MIT](../LICENSE) et les attributions d’origine. [Tan Wei Jie (Justin)](https://github.com/weijietan97) · [darkworks](https://github.com/darkworks) · [OpenClicky](https://github.com/prasanthsasikumar/openclicky)

## Audit de l’architecture héritée

| Composant | Rôle |
|---|---|
| `OpenClicky.Windows.sln` | Solution C# qui regroupe le client, Core et les tests. |
| `src/OpenClicky.Core` | Bibliothèque .NET 8. Logique de dictée, voix, règles d’interface, fournisseurs et contrats de plateforme. |
| `src/OpenClicky.Windows` | Exécutable WPF .NET 8. `Program.cs` traite les hooks Velopack, les processus auxiliaires Sherpa et l’instance unique. `AppComposition.cs` relie Core aux adaptateurs Win32, UI Automation, NAudio et à l’interface. WebView2 héberge le stage de dessin. |
| `tests/OpenClicky.Core.Tests` | Suite xUnit. Certains tests couvrent des comportements Windows, dont PATH, PATHEXT et les shims npm. |
| `installer/build-release.ps1` | Publication autonome .NET `win-x64` et packaging par Velopack. Le script télécharge le modèle Moonshine public, vérifie son SHA-256 et conserve sa licence. |

La chaîne héritée conditionnait le job au dépôt amont et savait publier sur ses GitHub Releases. Le client utilisait ce même dépôt pour les mises à jour, et partageait avec OpenClicky les chemins de configuration et de données, la clé de démarrage et le verrou d’instance. Le workflow du fork compile la révision choisie sur un runner Windows et conserve l’installateur dans le run Actions. Le [guide de portage](PORTING.md) documente les correspondances entre les sources Windows et macOS.

## Compiler et tester en local

Prérequis sur Windows 11 x64. PowerShell 7.4 ou ultérieur et le SDK .NET indiqué dans [global.json](global.json). WebView2 Runtime est requis pour le stage de dessin.

Depuis la racine du dépôt, dans PowerShell.

```powershell
Set-Location windows
dotnet build OpenClicky.Windows.sln -c Release -p:RestoreLockedMode=true
dotnet test tests/OpenClicky.Core.Tests -c Release --no-build --logger 'trx;LogFileName=windows-x64.trx'
dotnet run --project src/OpenClicky.Windows
```

Le build CI et le script de packaging utilisent les fichiers de verrouillage NuGet en mode verrouillé. Pour une mise à jour volontaire des dépendances, lancer `dotnet restore OpenClicky.Windows.sln --force-evaluate` puis vérifier et versionner les changements des fichiers `packages.lock.json`.

Le client s’ouvre dans la zone de notification. Lancez-le une seconde fois ou choisissez **Open PleyCompanion** pour afficher sa fenêtre.

## Identité et cohabitation

| Élément | PleyCompanion |
|---|---|
| Exécutable et raccourcis | `PleyCompanion.exe`, **PleyCompanion** |
| Package et installation par utilisateur | `PleyCompanion.Windows`, sous `%LOCALAPPDATA%\PleyCompanion.Windows` |
| Données | `%LOCALAPPDATA%\PleyCompanion` contient `shell.json`, préférences, historique, modèles téléchargés, profils WebView2, skills et journaux. |
| Espace agent par défaut | `%USERPROFILE%\PleyCompanion` |
| Démarrage à la connexion | Valeur `PleyCompanion` dans `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` |
| Instance unique | Mutex et canal IPC sous le nom `PleyCompanion`. |
| Flux Velopack | Canal `pleycompanion-win-x64`, lu sans jeton depuis les GitHub Releases de Pleymove/PleyCompanion (depuis 0.12.8). Vérification manuelle et automatique, installation seulement sur demande. Voir [docs/updates.md](docs/updates.md). |

La désinstallation Velopack cible le dossier du package. Les données sont stockées à côté dans leur propre dossier. Le fork démarre avec ses propres réglages, sans migration des données OpenClicky. Les raccourcis globaux hérités peuvent se chevaucher quand les deux applications tournent. Le backend et les intégrations hérités gardent leur configuration et se règlent indépendamment du flux de mise à jour.

### Vérifier la cohabitation sur Windows 11 x64

1. Avec OpenClicky déjà installé, installer PleyCompanion et vérifier les deux entrées dans **Paramètres → Applications → Applications installées** et dans le menu Démarrer.
2. Lancer chaque application et vérifier qu’un second lancement de PleyCompanion ouvre sa propre fenêtre. Vérifier que les réglages et journaux sont dans les dossiers respectifs. Effectuer le test depuis le menu Démarrer pour éviter les raccourcis globaux communs.
3. Vérifier que **Check Now** et la recherche quotidienne sont désactivés dans PleyCompanion. Désinstaller PleyCompanion puis relancer OpenClicky et vérifier ses réglages.

## Debug flags

| Flag | What |
|---|---|
| `--openclicky-capturable-windows` (or `OPENCLICKY_CAPTURABLE_WINDOWS=1`) | let screenshots see the island, overlay and orb (normally excluded from every capture) |
| `--openclicky-ui-demo [--shots <folder>]` | walks the floating UI through its states, saving screenshots |
| `--openclicky-window-demo [--shots <folder>] [--page <page>] [--tour]` | the window over a seeded throwaway data folder |
| `--openclicky-platform-smoke` | exercises the OS layer on this PC and prints the results |
| `--openclicky-smoke-run "<text>"` | the agent gate + a Codex run through the `openclicky` CLI |
| `--openclicky-smoke-transcribe <wav> [moonshine\|offline\|parakeet\|sarvam\|openclicky\|assemblyai]` | one dictation engine on a recording |
| `--openclicky-voice-smoke <voice>` | renders two sentences in one voice (`openai`, `kokoro`, `mac`…) |
| `--openclicky-check-source <source>` | Settings' Test button for one answer source (`anthropic`, `openai`…) |
| `--openclicky-answer-smoke` | one real question (a red square) through the answer route |
| `--pley-smoke-cursor <folder>` | the pointer overlay alone through every state: PNG at four DPI, idle and moving CPU, UI-thread work in flight, memory after 50 flights (0.13.0, [docs/pley-cursor.md](docs/pley-cursor.md)) |
| `--openclicky-drawstage-smoke [program.js \| reply:<file> \| lesson:<question>] [--speech] [--voice] [--shot <png>]` | streams a drawing program, or a whole drawing answer, onto the drawing stage on the cursor's screen ([docs/draw-stage.md](../docs/draw-stage.md)) |

The smoke flags write to the console they were started from and exit with 0 on success. The
`--openclicky-kokoro-helper` / `--openclicky-parakeet-helper` / `--openclicky-moonshine-helper` flags are the app's own helper processes.

## Générer et récupérer un installateur x64

Le workflow [Windows x64 - build, tests and installer](https://github.com/Pleymove/PleyCompanion/actions/workflows/windows-release.yml) s’exécute sur `windows-2025`. Il compile la solution et exécute la suite Core sur un runner Windows x64. Les pull requests qui touchent le client ou le workflow produisent aussi l’installateur pour revue. Le résumé du run et l’artefact `windows-x64-test-results` donnent le résultat des tests, au format TRX.

1. Depuis **Actions → Windows x64 - build, tests and installer**, sélectionner **Run workflow** puis la branche ou le tag à compiler. GitHub affiche la commande de lancement manuel une fois le déclencheur présent sur la branche par défaut.
2. Laisser `version` vide pour utiliser la version de `windows/Directory.Build.props`, ou saisir `X.Y.Z` ou `X.Y.Z-tag.N` sans préfixe `v`. Sélectionner **Run workflow**.
3. Après réussite, ouvrir **Summary → Artifacts → PleyCompanion-windows-x64**, puis extraire le ZIP. Il contient `PleyCompanion-Setup.exe` et `SHA256SUMS.txt`.

Avec GitHub CLI authentifié, les commandes équivalentes sont les suivantes. Remplacer `<id-du-run>` par le numéro du run affiché par GitHub.

```powershell
gh workflow run windows-release.yml --repo Pleymove/PleyCompanion --ref main
gh run list --repo Pleymove/PleyCompanion --workflow windows-release.yml --event workflow_dispatch
gh run watch <id-du-run> --repo Pleymove/PleyCompanion --exit-status
gh run download <id-du-run> --repo Pleymove/PleyCompanion --name PleyCompanion-windows-x64
```

Le même script crée l’installateur localement, depuis la racine du dépôt.

```powershell
./windows/installer/build-release.ps1
# Avec une version explicite
./windows/installer/build-release.ps1 -Version 0.12.1-dev.1
```

Le résultat se trouve dans `windows/Releases/win-x64/`. Pour vérifier le fichier extrait, comparer la sortie de `Get-FileHash .\PleyCompanion-Setup.exe -Algorithm SHA256` à `SHA256SUMS.txt`. L’installateur de phase 1 est non signé et destiné à la revue. Respecter les décisions de SmartScreen et les politiques du poste. [Statut de la signature](docs/code-signing.md)

Les tests CI exercent Core. La validation interactive de l’installation côte à côte, du microphone et de l’affichage se fait sur Windows 11 x64.

## Voix française et dictée sur Windows 11 x64

Au premier lancement, PleyCompanion démarre dans la zone de notification. L’assistant vocal, la dictée et les fournisseurs IA se règlent depuis les paramètres. Le tutoriel reste accessible à la demande. Windows gère l’autorisation du microphone dans **Confidentialité et sécurité → Microphone**. Une prise démarre avec le raccourci, le bouton de dictée ou un test demandé. L’écoute continue s’active explicitement pour la session.

- **Reconnaissance vocale** propose Parakeet V3 et Ultra pour 25 langues européennes et Moonshine Tiny pour l’anglais. **Utiliser** sélectionne le modèle pour la dictée et l’assistant standard. Dans le profil neuf, Parakeet V3 est présélectionné. Maintenir **Ctrl droit** pour dicter, puis relâcher pour insérer. **Ctrl + Windows** ouvre l’assistant vocal. Les réglages propres à chaque usage restent dans **Dictation** et **Clicky**.
- **Synthèse vocale** propose Kokoro multilingue, dont le profil neuf conserve la voix Siwis, et Piper Siwis pour le français. **Écouter** joue un extrait du modèle installé. Les réponses standard sont synthétisées par morceaux et une nouvelle prise peut interrompre la lecture. Le mode mains libres standard reprend l’écoute après la réponse. Le mode vocal rapide utilise le service configuré dans **Clicky**.
- **Test de transcription** capture cinq secondes à partir du microphone sélectionné et affiche le texte produit par le moteur local de dictée. Le test garde l’audio sur le PC et le résultat dans les paramètres. **Diagnostics vocaux** dans **Dictation** permet aussi de vérifier le niveau du microphone.
- La restauration du presse-papiers après collage couvre les formats Win32 copiables et tient compte du numéro de séquence. En cas de changement de cible ou d’échec d’insertion dû à une protection Windows, les mots peuvent rester disponibles pour un collage manuel. L’insertion respecte les champs sécurisés et l’isolation des fenêtres élevées.

Les modèles téléchargés résident dans `%LOCALAPPDATA%\PleyCompanion\Models`. L’application vérifie la taille et la somme SHA-256 de chaque archive avant extraction, puis vérifie les fichiers du modèle avant de le rendre utilisable. L’assistant standard, la dictée et le test réutilisent le même processus pour un modèle STT donné. Les processus inactifs s’arrêtent après trois minutes. Les profils existants gardent leurs réglages, voix, modèles et identifiants.

Parakeet Ultra est un affinement de NVIDIA Parakeet TDT 0.6B V3 par Moondream, sous CC BY 4.0. L’archive ONNX int8 de sherpa-onnx contient les trois graphes séparés et le vocabulaire du moteur `nemo_transducer`. Piper Siwis utilise le corpus SIWIS sous CC BY 4.0. [Poids NVIDIA](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) · [Poids Moondream](https://huggingface.co/moondream/parakeet-ultra) · [Export Ultra](https://github.com/k2-fsa/sherpa-onnx/pull/4163) · [Piper Siwis](https://k2-fsa.github.io/sherpa/onnx/tts/all/French/vits-piper-fr_FR-siwis-medium.html)

### Validation Windows x64

Le workflow **Windows x64 - build, tests and installer** compile la solution en Release, exécute les tests Core, produit l’installateur et exerce les moteurs sur signal synthétique. Il vérifie l’annulation et la relance d’un téléchargement, la synthèse française avec Kokoro et Piper, la transcription avec V3 et Ultra, la sélection partagée, puis le retour aux modèles installés après suppression. L’essai de mise à niveau part du lanceur 0.12.3 et vérifie les préférences, des données de modèles et les identifiants factices. La sonde Win32 vérifie le presse-papiers Unicode et sa restauration conditionnelle.

Sur un poste Windows 11 x64, utiliser un micro physique, écouter les deux aperçus français et dicter une phrase accentuée dans le Bloc-notes. Vérifier le rendu des voix, l’insertion, le presse-papiers et l’interruption d’une réponse par une nouvelle prise.

### Pocket TTS

Kyutai propose des poids français, une lecture audio par morceaux et un moteur prévu pour le CPU. Son implémentation de référence utilise Python et PyTorch. Sherpa publie un port ONNX int8 avec un exemple fondé sur un extrait vocal de référence. Le paquet ONNX officiel documenté contient les poids anglais. Une demande de compatibilité signale des phrases françaises tronquées avec des exports communautaires sur sherpa-onnx 1.13.4. Un prochain essai devra charger un export français compatible avec la version embarquée, vérifier la licence de la voix de référence et comparer sur Windows x64 le délai du premier audio, la mémoire et le rendu avec Piper et Kokoro. Pocket TTS reste à l’étude. [Kyutai Pocket TTS](https://github.com/kyutai-labs/pocket-tts) · [Port PocketTTS de sherpa-onnx](https://k2-fsa.github.io/sherpa/onnx/tts/pocket.html) · [Suivi des exports français](https://github.com/k2-fsa/sherpa-onnx/issues/3755)

### Lanceur Windows · 0.12.3

Alt + Espace ouvre le lanceur sur le moniteur de la fenêtre active. Utilisez ↑ et ↓, puis Entrée pour lancer le résultat. Ctrl + Entrée sélectionne un fichier dans l’Explorateur. Échap ferme la fenêtre. Le bouton **Raccourci** propose également Ctrl + Espace et Ctrl + Maj + P. Si Windows, Raycast ou un autre logiciel occupe la combinaison, ouvrez **Ouvrir le lanceur** dans le menu de notification pour en choisir une autre.

Le catalogue est chargé en arrière-plan au démarrage depuis le menu Démarrer et AppsFolder. Redémarrez le compagnon après une installation pour actualiser le catalogue. Les icônes proviennent du Shell, avec un pictogramme de secours. Les 32 dernières applications lancées sont conservées dans les préférences locales. La calculatrice accepte les quatre opérations, les parenthèses et la virgule décimale. Entrée copie le résultat.

La recherche de fichiers commence après deux caractères et utilise SYSTEMINDEX. Si le fournisseur est indisponible, le secours examine au plus 300 entrées directement dans chacun des dossiers Bureau, Documents et Téléchargements et garde cette liste une minute. La couverture dépend des emplacements indexés. Aucune requête IA pendant la saisie.

Le workflow Windows produit le ZIP de l’installateur et un artefact windows-x64-launcher contenant le rendu PNG et deux mesures ponctuelles sur le runner. La latence du raccourci physique, le focus de dictée, les icônes Store et le placement entre écrans à DPI différents demandent une vérification interactive sous Windows 11.

## Pocket TTS · Estelle (0.12.5)

Dans **Paramètres → Synthèse vocale**, télécharger **Pocket TTS · Estelle**, puis choisir **Utiliser**. Le bouton **Écouter** génère un aperçu français ; **Supprimer** retire le moteur et ses poids. Le téléchargement seul ne change pas la voix sélectionnée. La sélection est conservée dans `shell.json` (`speechVoice: pocket-estelle`). Piper, Kokoro et les modèles Parakeet restent disponibles.

Cette voix nécessite Windows x64 et AVX2. Le moteur Rust officiel Kyutai (release v4.0.1, CLI 3.3.0), les poids français sans clonage et l'embedding Estelle sont téléchargés à la demande et vérifiés par SHA-256. L'installation inclut les attributions : runtime MIT, poids CC BY 4.0, enregistrement source Estelle CC0. Aucun compte Hugging Face, abonnement ou GPU n'est nécessaire pour ces fichiers publics.

Limitation de cette livraison : les réponses utilisent les morceaux déjà préparés par l'assistant. Chaque morceau démarre un processus natif et charge les poids, puis son WAV complet est lu. Il n'y a pas encore de streaming natif ni de moteur conservé en mémoire ; cela ajoute un délai entre les morceaux. L'annulation termine le processus de génération ; la lecture conserve son mécanisme d'arrêt existant. Le préchargement Pocket est désactivé pour éviter une synthèse supplémentaire inutile.

Le test Windows du client publié vérifie le téléchargement, l'aperçu, l'activation persistée, la génération via `CloudVoiceSpeaker`, l'annulation et la suppression. Les WAV Pocket, Kokoro et Piper sont conservés dans `windows-x64-voice-measurements`. Le test d'installation exige une mise à niveau de 0.12.4 vers **0.12.5.0** et la conservation des paramètres et des fichiers de modèles témoins. Il ne remplace pas un essai manuel complet de conversation et d'écoute sur le PC de l'utilisateur.

### Launcher premium · 0.12.6

Le launcher adopte un thème graphite et violet, des catégories, des repères clavier contextuels et des états de chargement et de recherche vide. Les ressources WPF partagées sont disponibles pour les prochaines interfaces. Les raccourcis globaux, les commandes et les moteurs vocaux restent compatibles avec la 0.12.5.

Le [dossier de validation graphique](docs/premium-launcher.md) décrit les captures PNG à 100/125/150/200 %, la comparaison de performances, le test de mise à niveau 0.12.5 → 0.12.6 et les vérifications sur poste Windows 11. Les captures et mesures comparatives sont conservées dans l’artefact Actions `windows-x64-launcher` ; l’installateur est dans `PleyCompanion-windows-x64`.

### Paramètres premium · 0.12.7

La fenêtre des paramètres adopte la palette graphite et violette du launcher et une organisation inspirée de Handy : barre latérale aux icônes monochromes et titres en français, sections réunies dans des conteneurs arrondis, recherche insensible aux accents. Le gestionnaire de modèles vocaux présente chaque modèle dans une carte avec ses badges, ses langues, sa taille, des repères de précision et de vitesse, la progression du téléchargement, l’aperçu de la voix et une confirmation avant suppression. Les réglages, les moteurs et les données restent compatibles avec la 0.12.6.

Le [dossier de validation](docs/premium-settings.md) décrit les captures avant/après conservées dans l’artefact Actions `windows-x64-settings`, le test de mise à niveau 0.12.6 → 0.12.7 et les vérifications à faire sur poste Windows 11.

### Mises à jour intégrées · 0.12.8

PleyCompanion se met à jour depuis les GitHub Releases du dépôt, sans téléchargement manuel de ZIP. Paramètres › Général › Mises à jour affiche la version installée, la version disponible et ses nouveautés, télécharge avec progression (paquet différentiel si possible, repli sur le paquet complet), vérifie le SHA-256 et propose « Installer et redémarrer ». La vérification automatique (une fois par jour, sans bloquer le démarrage) annonce chaque nouvelle version par une notification discrète ; le menu de l’icône de notification permet aussi de lancer une recherche. Réglages, clés API, modèles vocaux et raccourcis restent dans `%LOCALAPPDATA%\PleyCompanion` et ne sont pas touchés.

Chaque version arrivée sur `main` reçoit automatiquement un brouillon de GitHub Release, invisible pour les applications ; la publication se fait uniquement à la main, avec l’accord de Pierre (`windows-publish.yml`, aucune version remplacée), puis `windows-verify-release.yml` vérifie une vraie mise à jour à travers GitHub. Seules les versions de test de la CI (`build-release.ps1 -UpdateTestFeed`) lisent `PLEY_UPDATE_FEED`. Le [guide des mises à jour](docs/updates.md) décrit le fonctionnement, les limites liées à l’absence de signature, la procédure de première publication et le test CI `windows-update` : une vraie mise à jour 0.12.8 → 0.12.9-updatetest.1 déclenchée depuis le panneau de l’application, la mise à niveau par l’installateur depuis 0.12.6 et 0.12.7, avec erreurs réseau, téléchargement interrompu, paquets invalides et conservation du profil. Les rapports sont dans l’artefact Actions `windows-x64-update-test`.

### Stabilisation et nettoyage · 0.12.9

Première version distribuée par la mise à jour intégrée ([notes](release-notes/0.12.9.md)).

- **Menu figé (0.12.8).** Le journal de Pierre montrait une `ArgumentNullException` (`defaultDestinationValue`) levée par une animation WPF-UI pendant le remplacement de la page, avalée par le gestionnaire global : `DictationWindow` gardait alors l’ancienne clé de page et ignorait les clics suivants. `MainWindow/PageSwap.cs` arrête les animations de la page quittée, lui garde l’accès aux ressources du thème, puis réessaie le remplacement en cas d’erreur ; `Render` remet son état à zéro si le remplacement échoue. Les rafraîchissements de lignes sont regroupés (priorité Background), la progression des téléchargements de modèles est fusionnée (un envoi par pourcentage) et le fichier de réglages n’est relu que s’il a vraiment changé.
- **Détecteur de blocages.** `Platform/UiThreadWatchdog.cs` envoie un battement au fil d’interface quatre fois par seconde et écrit dans `app.log` toute attente de plus de 0,7 s, avec la méthode ou l’événement en cours et la méthode la plus postée (`Core/Diagnostics/UiStallLog.cs`).
- **Test de navigation rapide.** `--openclicky-window-demo --pley-navigation-stress <rapport> [--without-fix]` parcourt toutes les pages et sections, survole les barres de défilement et déclenche les animations de survol des modèles, enchaîne 300 navigations rapides avec recherche, puis simule un téléchargement qui signale 20 000 progressions. La CI le lance sans puis avec la protection ; l’artefact est `windows-x64-navigation-stress`.
- **Encoche.** `Core/Companion/IslandHoverIntent.cs` : rien pendant 150 ms, puis une jauge linéaire jusqu’à l’ouverture (0,35 / 0,6 / 1 s), annulée en sortant de la zone, au clic ou en glissant de plus de 24 DIP ; jamais armée avec un bouton enfoncé ni devant une application plein écran. Préférences `pley.island.openOnRest` et `pley.island.restDelay`.
- **Alt + Espace.** `Core/Launcher/ShortcutRetrySchedule.cs` : nouvelles tentatives de 0,5 s à 60 s et au déverrouillage de session ; la notification attend 30 s.
- **Sans compte.** `OpenClickyConfiguration.HostedAccountsEnabled` est désactivé au démarrage de l’application : aucun appel au service d’OpenClicky (connexion, invité, `/billing/me`, préchauffage, recherche musicale) et un jeton laissé par une ancienne version est ignoré. Les tests Core le laissent activé pour couvrir le code hérité.
- **Paramètres.** Page « Clés API », groupe « Fournisseurs avancés » (Claude Code, Codex, Sarvam), lignes sans effet sous Windows retirées, crédits OpenClicky et licence MIT dans À propos.

### Canaux Stable et Bêta · 0.12.10

Version dédiée aux canaux de mise à jour ([notes](release-notes/0.12.10.md), [guide](docs/updates.md#canaux-stable-et-bêta-01210)).

- **Un seul canal Velopack, deux lectures de GitHub.** Les bêtas (`X.Y.Z-beta.N`) sont publiées comme préversions GitHub. `Core/Updates/UpdateChannel.cs` : préférence `pley.updates.channel` (absente = Stable). `VelopackUpdateEngine` crée un `UpdateManager` par canal : `GithubSource(prerelease: true)` en Bêta, `false` en Stable, `AllowVersionDowngrade` toujours désactivé.
- **Trois barrières pour le canal Stable** : Velopack ignore les préversions, `UpdateController` refuse toute version SemVer avec étiquette (`IgnoredVersion`, journalisé), et `windows-publish.yml` ne publie une bêta que comme préversion, jamais comme « Latest ».
- **Changer de canal** (Paramètres › Général › Mises à jour › « Recevoir les versions bêta », désactivé pendant une vérification ou un téléchargement) oublie la version trouvée sur l’autre canal et vérifie à nouveau ; une bêta déjà téléchargée n’est jamais installée en Stable. Revenir en Stable ne rétrograde rien.
- **Publication** : `preparer-beta` depuis la branche d’une PR (brouillon de préversion, mêmes vérifications SHA-256), puis `publier-beta` depuis `main` avec `PUBLIER BETA X.Y.Z-beta.N`. Au plus 8 bêtas après une stable, car Velopack ne lit que les 10 dernières publications.
- **Tests.** Core : `UpdateChannelTests`. CI : job `windows-update-channels` (artefact `windows-x64-update-channels`). Les versions de test lisent une fausse API GitHub locale (`scripts/github-api-server.py`, `PLEY_UPDATE_FEED=github:http://127.0.0.1:…`) à travers le vrai `GithubSource` : Stable ignore une préversion sans même télécharger son flux, une bêta publiée par erreur comme version normale est refusée, la bêta est installée depuis la fenêtre des paramètres par UI Automation, le retour en Stable ne rétrograde pas, puis la stable suivante est installée ; le profil est conservé. `windows-verify-release.yml -channel beta` vérifie le vrai flux après la publication d’une bêta.

### Curseur animé Éclat · 0.13.0

Version dédiée au curseur ([notes](release-notes/0.13.0.md), notes des bêtas [1](release-notes/0.13.0-beta.1.md) et [2](release-notes/0.13.0-beta.2.md), [dossier du curseur](docs/pley-cursor.md), [étude](../docs/etudes/curseur-anime.md)).

- **L’Éclat** (`Overlay/PleyCursorView.cs`, refait en beta.2 d’après la maquette) : flèche à encoche aux angles arrondis, dégradé `Pley.Cursor.Light` → `Pley.Cursor.Deep`, contour graphite, liseré fin, lueur légère, étincelle ; la pointe touche la cible. Il reste visible dans tous les états : halo d’écoute, orbite de réflexion, lueur qui respire pendant la réponse. Ligne de vol continue (`CursorTrail.cs`), léger étirement, arrivée posée sans rebond, une respiration quand la souris s’arrête. Les quatre formes héritées gardent leur rendu (`PointerTriangleView`, barres et spinner).
- **Cible** (`Core/Pointing/PointingTarget.cs`, `TargetPresentation.cs`, `Overlay/TargetHighlight.cs`) : `PointingTarget` dit ce qui est connu (`Point`, `Element` ou `Zone`) et le curseur n’en montre pas plus. Point (cas réel de toute la 0.13.0) : petit anneau. Élément : contour tracé progressivement. Zone : pointillés et « Je pense que c’est ici », jamais de contour. État « Je ne le trouve pas ».
- **Bulles et textes** : bulles graphite `Pley.Bubble.*` pour toutes les formes, textes français dans `Core/Companion/OverlayTexts.cs` (clés stables pour la traduction), annonce au Narrateur.
- **Préférences** : nouveau profil → Éclat violet (`PointerLookDefaults.ApplyToNewProfile`) ; profil existant → le triangle rouge d’origine passe à l’Éclat violet, toute autre apparence est conservée, décidé une fois (marqueur `pointer.lookDecided`, la beta.1 est décidée à nouveau). Aperçu à côté de « Forme du curseur ». « Réduire les animations » (ou les animations Windows désactivées) applique `CursorChoreography.Reduced` : fondu de 120 ms au lieu du vol. Contraste élevé : couleurs système, ni lueur ni traînée, suivi en direct.
- **Performance** : la boucle `CompositionTarget.Rendering` de l’overlay s’arrête quand rien ne bouge et que la souris est immobile depuis 0,5 s (après la respiration de l’Éclat) ; un minuteur de 100 ms ou un changement du modèle la relance. Interface `ICursorRenderer` pour comparer plus tard un rendu Composition.
- **Tests.** Core : `PointerLookDefaultsTests`, `CursorChoreographyTests`, `TargetPresentationTests`, `OverlayTextsTests`, `PointerLookTests`, `OverlayModelTests`. CI : sonde `--pley-smoke-cursor` sur la 0.12.10 et la 0.13.0 (artefact `windows-x64-cursor`, `scripts/compare-cursor.ps1` vérifie les budgets), démonstrations animées du rendu réel (`scripts/cursor-demos.py`, artefact `windows-x64-cursor-demos`), mise à niveau 0.12.10 → 0.13.0 avec un profil sans choix (Éclat violet), un profil Bleu/Anneau (conservé) et une installation neuve (Éclat violet).

### Encoche premium · 0.13.1 (en cours, prochaine bêta)

Refonte de l’encoche, sans changement de numéro de version ([dossier](docs/premium-island.md)).

- **Graphite** par défaut, avec migration unique du style Noir hérité ; Verre et Fondu conservés avec une teinte graphite. Jetons `Pley.Island.*` ajoutés à `PleyPremium.xaml`, contraste élevé en couleurs système.
- **Survol** : plus d’aperçu « click to open ». La poignée porte une jauge violette pendant le délai de la 0.12.9 (inchangé) ; un panneau fermé sous un pointeur immobile ne se rouvre pas tout seul. Avec l’ouverture au survol désactivée, seul un clic ouvre l’encoche.
- **Pastille d’état** sur la poignée : violette pour un résultat d’agent non vu, ambre pour une action demandée.
- **Écran en pause** : un œil barré à côté de l’état du panneau ouvert quand Pley ne regarde pas l’écran (préférence `screen.paused`).
- **Finitions** : ombre portée, marque Éclat avec orbite pendant la réflexion, onde vocale violette, ressort sans rebond, textes en français. La boucle de rendu s’arrête au repos.
- **Tests.** Core : `IslandAppearanceTests` (style, migration, pastille), `IslandHoverIntentTests`, `IslandTextsTests`, `IslandHomeLayoutTests`. CI : sonde `--pley-smoke-island` sur la 0.12.10 et cette version (artefact `windows-x64-island`, captures à 100, 125, 150 et 200 %, images et CPU au repos, temps d’ouverture, mémoire).

### Pley Notes · en cours (prochaine bêta)

Mission « Pley Notes », sans changement de numéro de version ([dossier](docs/pley-notes.md)).

- **Notes multiples** dans `Core/Notes` : `PleyNotesStore` (`Notes\notes.json`, sauvegarde différée, corbeille 30 jours, fichier illisible copié à part, fichier plus récent jamais réécrit). Le bloc-notes de l’encoche (`notes.txt`) est importé une fois dans la note « Bloc-notes » et laissé intact.
- **Fenêtres flottantes** dans `Windows/Notes` : déplacer, redimensionner, épingler, fond opaque, semi-transparent ou transparent, police et taille, réouverture au démarrage, fermeture distincte de la suppression.
- **Launcher** : contrat commun `Core/Launcher/LauncherProviders.cs` pour les modules (notes, liens rapides, extraits), placement des lignes autour des applications (`LauncherArrangement`), capture rapide `note …`, recherche sans accents, `corbeille`.
- **Voix et réponses** : commandes de note reconnues sur le PC (`NoteVoiceCommands`), réponses longues dans une note temporaire, interface `AnswerNotes.Current` pour les autres composants. Une note personnelle n’est jamais remplacée par l’assistant.
- **Tests.** Core : `tests/OpenClicky.Core.Tests/Notes`, `Launcher/LauncherProvidersTests.cs`. CI : sonde `--pley-smoke-notes` (artefact `windows-x64-pley-notes`, captures à 100, 125, 150 et 200 %).
- **Réponses écrites** ([dossier](docs/reponses-ecrites.md)) : réponses de l’assistant dans une note flottante temporaire mise en forme en Markdown (titres, listes, cases, tableaux, code), sans prendre le clavier, outil `show_written_answer`, police Inter embarquée (SIL OFL 1.1), copie du texte propre et de sa mise en forme. Remplace l’écriture manuscrite du Professeur quand la personne ne peut pas entendre.

### Missions de la 0.14.0 · en bêta

Branche `integration/0.14`, version `0.14.0` (notes des [beta.1](release-notes/0.14.0-beta.1.md), [beta.2](release-notes/0.14.0-beta.2.md), [beta.3](release-notes/0.14.0-beta.3.md), [beta.4](release-notes/0.14.0-beta.4.md), [beta.5](release-notes/0.14.0-beta.5.md), [beta.6](release-notes/0.14.0-beta.6.md), [beta.7](release-notes/0.14.0-beta.7.md), [beta.8](release-notes/0.14.0-beta.8.md), [beta.9](release-notes/0.14.0-beta.9.md), [beta.10](release-notes/0.14.0-beta.10.md), [beta.11](release-notes/0.14.0-beta.11.md), [beta.12](release-notes/0.14.0-beta.12.md), [beta.13](release-notes/0.14.0-beta.13.md), et de la [stable](release-notes/0.14.0.md)). Chaque mission a son dossier : [import Raycast](docs/import-raycast.md), [Pley Memory](docs/pley-memory.md), [Pley Sync](docs/pley-sync.md), [catalogue vocal dynamique](docs/voice-catalog.md), [Pley Tasks](docs/pley-tasks.md), [dictée en temps réel et insertion progressive](docs/dictee-progressive.md), [réseau d’entreprise : passerelle IA et proxy](docs/reseau-entreprise.md), [Pley Local (expérimental)](docs/pley-local.md) et les autres dans `windows/docs/`. Le job `windows-upgrade-from-beta` installe la dernière bêta publiée (0.14.0-beta.12), puis l’installateur de la branche par-dessus, avec les mêmes contrôles de conservation du profil que la mise à niveau depuis la stable.
