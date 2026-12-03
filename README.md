# PleyCompanion

**Un assistant de bureau gratuit, en français, pour Windows 11.** Parlez à votre PC, dictez dans n’importe quelle application, lancez vos outils au clavier, et laissez un curseur animé vous montrer où cliquer.

PleyCompanion est gratuit, sans compte ni abonnement. La voix et la dictée tournent en local sur votre PC. L’intelligence passe par le fournisseur IA de votre choix, avec votre propre clé, ou par un modèle local.

<p align="center">
  <a href="https://github.com/Pleymove/PleyCompanion/releases/latest"><img alt="Télécharger pour Windows" src="https://img.shields.io/badge/T%C3%A9l%C3%A9charger_pour_Windows-7C5CFF?style=for-the-badge&logo=windows&logoColor=white"></a>
  <a href="docs/ROADMAP.md"><img alt="Feuille de route" src="https://img.shields.io/badge/Feuille_de_route-2B2B30?style=for-the-badge"></a>
  <a href="windows/README.md"><img alt="Guide Windows" src="https://img.shields.io/badge/Guide_Windows-2B2B30?style=for-the-badge"></a>
</p>
<p align="center">
  <a href="https://github.com/Pleymove/PleyCompanion/releases/latest"><img alt="Dernière version" src="https://img.shields.io/github/v/release/Pleymove/PleyCompanion?label=version&color=7C5CFF"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows_11-x64-2B2B30?logo=windows">
  <a href="LICENSE"><img alt="Licence MIT" src="https://img.shields.io/badge/licence-MIT-5E5A52"></a>
</p>

## Ce que fait PleyCompanion

| | |
|---|---|
| **Dictée partout** | Maintenez **Ctrl droit**, parlez, relâchez : le texte s’écrit là où se trouve votre curseur. Reconnaissance vocale locale avec Parakeet (V3 ou Ultra), sans envoi de l’audio. Modes de dictée, dictionnaire personnel et historique. |
| **Assistant vocal en français** | **Ctrl + Windows** ouvre l’assistant. Il voit votre écran si vous le demandez, répond à voix haute avec une voix française locale (Pocket TTS Estelle, Kokoro, Piper) et peut pointer, annoter ou dessiner pour expliquer. |
| **Lanceur** | **Alt + Espace** ouvre un lanceur façon Raycast : applications, fichiers, calculatrice, presse-papiers, commandes système, fenêtres, extraits, liens rapides et routines. **Ctrl + K** affiche les actions d’un résultat. |
| **Pley Notes et Pley Memory** | Des notes rapides toujours à portée de main, et une mémoire personnelle que l’assistant peut consulter, rangée si vous le souhaitez dans un coffre Obsidian. |
| **Curseur animé et encoche** | Un compagnon violet qui suit la souris, écoute, réfléchit et vole jusqu’à l’élément à montrer. L’encoche en haut de l’écran regroupe la musique, le calendrier, la météo, un minuteur et vos outils. |
| **Modèles vocaux au choix** | Un gestionnaire pour télécharger, écouter, utiliser ou supprimer chaque modèle. Chaque fichier est vérifié par SHA-256 avant usage. |
| **Fournisseurs IA interchangeables** | Claude, OpenAI, Gemini, Mistral, Groq, xAI, OpenRouter, ou un modèle local avec Ollama, LM Studio ou tout serveur compatible OpenAI. Aucun n’est obligatoire. |
| **Vos données chez vous** | « Mes données » montre la place occupée, sauvegarde, restaure et efface chaque catégorie. Pley Sync, facultatif, synchronise vos notes et réglages par un dossier que vous synchronisez déjà, chiffrés sur le PC. |
| **Mises à jour intégrées** | PleyCompanion se met à jour depuis l’application, sans réinstaller. Canal **Stable** par défaut, canal **Bêta** en option pour essayer les nouveautés en avant-première. |

Configuration recommandée : Parakeet Ultra pour la reconnaissance vocale, Pocket TTS Estelle pour la voix, l’API Claude pour l’intelligence et la vision.

## Installer

1. Téléchargez `PleyCompanion-Setup.exe` depuis la [dernière version](https://github.com/Pleymove/PleyCompanion/releases/latest) et lancez-le.
2. PleyCompanion s’installe pour votre compte Windows et démarre aussitôt. Il n’a pas de fenêtre principale : il vit dans l’encoche en haut de l’écran et dans la zone de notification.
3. Ouvrez les paramètres (survolez l’encoche, puis l’icône d’engrenage, ou cherchez « Paramètres » dans **Alt + Espace**). Téléchargez Parakeet depuis la page **Reconnaissance vocale** et une voix française depuis **Synthèse vocale**. Ajoutez ensuite, si vous le souhaitez, la clé de votre fournisseur IA dans **Clés API**.

Les mises à jour arrivent ensuite par l’application (**Paramètres › Général › Mises à jour**). Pour recevoir les préversions, activez « Recevoir les versions bêta ».

L’installateur n’est pas encore signé numériquement. Windows SmartScreen, Smart App Control ou un antivirus peuvent afficher un avertissement ou bloquer son exécution. Chaque version publie ses empreintes dans `SHA256SUMS.txt`. Voir [l’état de la signature](windows/docs/code-signing.md).

## Premiers pas

| Pour… | Faites… |
|---|---|
| Dicter un texte | Placez le curseur dans un champ, maintenez **Ctrl droit**, parlez, relâchez. |
| Poser une question à l’assistant | Maintenez **Ctrl + Windows**, parlez, relâchez. Il répond à voix haute. |
| Lancer une application ou un calcul | **Alt + Espace**, tapez quelques lettres, **Entrée**. |
| Revoir la visite guidée | **Paramètres › Général › Visites guidées**. |
| Quitter | Bouton d’alimentation de l’encoche, ou **Quitter PleyCompanion** dans le menu de la zone de notification. |

Tous les raccourcis se changent dans les paramètres.

## Confidentialité

- La dictée, la voix locale, l’historique, les réglages et les modèles restent sur votre PC, dans `%LOCALAPPDATA%\PleyCompanion`.
- Une capture d’écran, un texte ou un enregistrement ne quitte le PC que si vous choisissez un service distant, par exemple l’API Claude pour une question sur votre écran. Il part alors directement chez ce fournisseur, avec votre clé.
- Aucun compte PleyCompanion n’existe, et l’application n’appelle pas le service hébergé d’OpenClicky.
- Les mises à jour sont lues sans jeton depuis les [GitHub Releases](https://github.com/Pleymove/PleyCompanion/releases) de ce dépôt.

## Feuille de route

Versions stables : dictée et voix française (0.12.2), lanceur (0.12.3 et 0.12.6), gestionnaire de modèles vocaux (0.12.4), Pocket TTS Estelle (0.12.5), paramètres premium (0.12.7), mises à jour intégrées (0.12.8), stabilisation (0.12.9), canaux Stable et Bêta (0.12.10).

En bêta : curseur animé Éclat, encoche premium, Pley Notes, dessins explicatifs, guidage précis et annotations (0.13.0), puis dictée intelligente, assistant vocal avancé, sélection d’une zone de l’écran, lanceur système, routines, Mes données, Pley Memory et Pley Sync (0.14.0). Ces nouveautés arriveront sur le canal Stable dans la prochaine version stable. Le détail est dans la [feuille de route](docs/ROADMAP.md).

## Pour les développeurs

| Document | Contenu |
|---|---|
| [windows/README.md](windows/README.md) | Compiler, tester, récupérer l’installateur, fonctions livrées par version |
| [windows/PORTING.md](windows/PORTING.md) | Architecture Core / Windows |
| [windows/docs/updates.md](windows/docs/updates.md) | Mises à jour intégrées, canaux Stable et Bêta, publication |
| [AGENTS.md](AGENTS.md) | Vision, conventions et règles de travail du projet |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Feuille de route |
| [docs/etudes/](docs/etudes/) | Études préparatoires des prochaines versions |

Le client Windows est en C# / .NET 8 / WPF, dans [`windows/`](windows/). La compilation, les tests et l’installateur passent par GitHub Actions sur Windows. Les dossiers `macos/`, `linux/`, `agent/` et `backend/` contiennent le code hérité d’OpenClicky, conservé tel quel. Une version macOS de PleyCompanion viendra plus tard.

## Origine, crédits et licence

PleyCompanion est un fork d’[OpenClicky](https://github.com/prasanthsasikumar/openclicky), créé par Prasanth Sasikumar et ses contributeurs, sous licence MIT. Merci à toutes celles et ceux qui l’ont construit, en particulier :

- [Tan Wei Jie (Justin)](https://github.com/weijietan97), auteur du port Windows dont PleyCompanion est issu ;
- [darkworks](https://github.com/darkworks), pour le stage de dessin, les modèles 3D, les réponses par modèles locaux et le contrôle vocal des fenêtres ;
- [Maya Okonkwo](https://github.com/mayaokonkwo), pour le client Linux ;
- Farza, dont le projet [Clicky](https://github.com/farzaa/clicky), sous licence MIT, a fourni une partie de la première version de l’application macOS ;
- l’équipe Google DeepMind, dont l’[AI pointer](https://deepmind.google/blog/ai-pointer/) a inspiré OpenClicky, et l’équipe de [Sarvam AI](https://www.sarvam.ai), dont Kivi a inspiré la dictée.

PleyCompanion est un projet indépendant. Il n’est affilié ni à OpenClicky, ni à Google, ni à HeyClicky, qui est un produit distinct et propriétaire.

Licence MIT : voir [LICENSE](LICENSE). La licence de Clicky est dans [macos/OpenClicky/LICENSE](macos/OpenClicky/LICENSE). Les contributions suivent [CONTRIBUTING.md](CONTRIBUTING.md), et les signalements de sécurité [SECURITY.md](SECURITY.md).
