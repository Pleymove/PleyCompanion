# Feuille de route PleyCompanion

Mise à jour : 4 décembre 2026, 15 h 30 (0.14.0-beta.6 et beta.7 publiées, bêtas plus anciennes retirées des Releases par Pierre sur le canal Bêta ; bêtas 1 à 3 de la 0.13.0 retirées des Releases par Pierre, tags et historique conservés). Plateforme prioritaire : Windows 11 x64, puis macOS.

## Cap

PleyCompanion doit devenir un vrai concurrent de HeyClicky, Handy et Raycast, autonome et semi-local :

- **Parakeet Ultra en local** pour la reconnaissance vocale.
- **Pocket TTS Estelle en local** pour la synthèse vocale.
- **API Claude** pour l’intelligence et la vision.
- **Compréhension de l’écran et guidage visuel.**
- **Curseur IA animé.**
- **Launcher et outils locaux.**

Tous les composants partagent une identité visuelle commune, construite sur les ressources `Pley.*` : launcher, paramètres, curseur, encoche, menus, bulles et notifications. Chaque version préserve les acquis et ne doit introduire aucune régression.

PleyCompanion est entièrement gratuit, sans compte ni abonnement. Hermes devient une extension facultative à long terme. Son intégration est reportée jusqu’à ce que le produit principal soit mature.

Ce document dit ce qui est livré, ce qui est en cours et ce qui vient ensuite. Il est mis à jour dans chaque PR qui livre une version ou termine une étude. Les règles de travail sont dans [AGENTS.md](../AGENTS.md).

Légende : ✅ livré et validé par Pierre · 🚧 en cours · 🔎 étude · 📝 spécification rendue · 📋 prévu · 💤 plus tard

## Versions livrées

| Version | Contenu | PR |
|---|---|---|
| ✅ Phase 1 | Chaîne de compilation, tests et installateur Windows x64, identité PleyCompanion distincte d’OpenClicky | [#1](https://github.com/Pleymove/PleyCompanion/pull/1) |
| ✅ 0.12.2 | Voix française et dictée Windows x64 (Parakeet V3 et Ultra, Kokoro, Piper Siwis) | [#2](https://github.com/Pleymove/PleyCompanion/pull/2) |
| ✅ 0.12.3 | Lanceur clavier Alt + Espace : applications, fichiers, calculatrice | [#3](https://github.com/Pleymove/PleyCompanion/pull/3) |
| ✅ 0.12.4 | Gestionnaire de modèles vocaux : télécharger, utiliser, écouter, supprimer | [#4](https://github.com/Pleymove/PleyCompanion/pull/4) |
| ✅ 0.12.5 | Pocket TTS Estelle dans le catalogue et les réponses vocales | [#5](https://github.com/Pleymove/PleyCompanion/pull/5) |
| ✅ 0.12.6 | Launcher premium graphite et violet, ressources WPF `Pley.*` réutilisables | [#6](https://github.com/Pleymove/PleyCompanion/pull/6) |
| ✅ 0.12.7 | Paramètres premium et gestionnaire de modèles vocaux façon Handy | [#8](https://github.com/Pleymove/PleyCompanion/pull/8) |
| ✅ 0.12.8 | Mises à jour intégrées par Velopack et GitHub Releases, première release publique | [#10](https://github.com/Pleymove/PleyCompanion/pull/10) |
| ✅ 0.12.9 | Stabilisation et nettoyage, première mise à jour distribuée depuis l’application | [#11](https://github.com/Pleymove/PleyCompanion/pull/11) |
| ✅ 0.12.10 | Canaux de mise à jour Stable et Bêta | [#14](https://github.com/Pleymove/PleyCompanion/pull/14) |

Le détail de chaque version est dans [windows/README.md](../windows/README.md).

## ✅ 0.12.7 et 0.12.8 · Paramètres premium et mises à jour intégrées

Pierre a validé la 0.12.7 et la 0.12.8 sur son PC le 30 novembre 2026, la 0.12.8 malgré un gel intermittent du menu à corriger en priorité dans la 0.12.9. Avec son accord, la [PR #8](https://github.com/Pleymove/PleyCompanion/pull/8) (0.12.7) et la [PR #10](https://github.com/Pleymove/PleyCompanion/pull/10) (0.12.8) ont été fusionnées. Avec son autorisation, la [release v0.12.8](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.12.8) a été publiée le 30 novembre 2026, puis vérifiée sur le vrai flux GitHub Releases.

- **0.12.7 · Paramètres premium et gestionnaire de modèles vocaux** (dossier [windows/docs/premium-settings.md](../windows/docs/premium-settings.md)). Paramètres dans la palette graphite et violet, sections groupées façon Handy, titres en français, recherche insensible aux accents, une carte par modèle vocal avec progression, aperçu et confirmation avant suppression.
- **0.12.8 · Mises à jour intégrées** (guide `windows/docs/updates.md`). Vérification manuelle et automatique, nouveautés affichées, téléchargement avec progression, « Installer et redémarrer », données conservées. Publication par les GitHub Releases de ce dépôt uniquement, canal `pleycompanion-win-x64`, sans jeton dans l’application.

**Publication de la 0.12.8**, première release publique : brouillon préparé par `windows-publish.yml` depuis `main`, relu par Pierre, publié à la main avec son autorisation (action `publier-brouillon`), puis vérification réussie du vrai flux GitHub Releases ([run](https://github.com/Pleymove/PleyCompanion/actions/runs/46444823734)). Les versions suivantes suivent la même procédure, décrite dans [AGENTS.md](../AGENTS.md).

Règles retenues pendant la validation : mise à niveau vérifiée depuis la 0.12.6 et la 0.12.7 ; `PLEY_UPDATE_FEED` réservé aux versions de test de la CI ; aucune promesse sur la disparition des avertissements SmartScreen sans signature numérique ; un brouillon de GitHub Release pour chaque version validée, jamais publié sans son accord.

**Défauts signalés pendant les tests** : gel intermittent du menu et des paramètres, apparition trop rapide de l’encoche en haut de l’écran, qui gêne les onglets du navigateur. Les deux sont corrigés en priorité par la 0.12.9.

## 📋 Versions suivantes

Feuille de route décidée par Pierre le 30 novembre 2026 :

| Version | Objectif | Base |
|---|---|---|
| 🚧 0.13.0 | Curseur Éclat (beta.2), Pley Notes, liens rapides, extraits et dessins explicatifs (beta.3), guidage précis, annotations, confidentialité de l’écran et curseur affiné (beta.4), encoche premium, menu d’actions Ctrl + K et export vidéo et HTML des dessins (beta.5), annotations qui suivent les éléments et réponses écrites en Markdown (beta.6), lanceur complet, calculatrice, presse-papiers, recherche de fichiers, bibliothèque des dessins, Pley Notes v2 et Estelle plus rapide (beta.7), retour des dessins à l’écran (correctif P1), Parakeet gardé prêt et interruption d’Estelle (beta.8), sur le canal Bêta | [PR #21](https://github.com/Pleymove/PleyCompanion/pull/21) (intégration), [étude curseur](etudes/curseur-anime.md) |
| 🚧 0.14.0 | Dictée intelligente, assistant vocal avancé, sélection d’une zone de l’écran et OCR, launcher système et fenêtres, routines et extensions, Mes données, refonte visuelle, import Raycast (beta.1) ; Pley Memory et Pley Sync (beta.2 à 4) ; paramètres en français, accueil, catalogue vocal, Voxtral, fournisseurs IA (beta.5) ; Pley Tasks et Pley Local (beta.6) ; refonte UX, Voxtral recommandé, dictée progressive, nouvel accueil, retrait de Pley Local (beta.7) | branche `integration/0.14`, section ci-dessous |
| ✅ 0.13.1 | Encoche premium et interactions, publiée dans la beta.5 | [dossier](../windows/docs/premium-island.md), [PR #25](https://github.com/Pleymove/PleyCompanion/pull/25) |
| 📋 0.13.2 | Compréhension de l’écran et guidage visuel | [étude écran](etudes/comprehension-ecran.md) |
| 📋 0.13.3 | Simplification complète des paramètres et traduction française | à étudier |
| 📋 0.13.4 | Optimisation | à étudier |
| 🔎 En parallèle | Annotation contextuelle synchronisée avec la voix | étude en cours, section ci-dessous |
| 🚧 En continu | Backlog design : voix, déplacements, pointage | section « Backlog design » ci-dessous |
| 💤 Ensuite | Autres fonctions de productivité façon Raycast | à étudier |
| 💤 Reporté | Intégration de Hermes | [étude Hermes](etudes/hermes.md), conservée |

**Méthode de travail (décision de Pierre du 1er décembre 2026).** Priorité aux fonctionnalités opérationnelles et aux itérations rapides, livrées en bêta pour que Pierre les teste directement dans PleyCompanion et fasse ses retours au fur et à mesure. Le design, les animations, la fluidité et la cohérence graphique s’améliorent progressivement, sans bloquer les livraisons fonctionnelles. Les développements indépendants restent parallélisés. Aucune version stable n’est publiée sans la validation de Pierre.

Après l’intégration de la beta.3, l’ordre reprend : compréhension de l’écran et précision du guidage visuel (0.13.2), refonte de l’encoche (0.13.1). Les numéros de version de ces deux missions seront confirmés à leur démarrage.

Les versions numérotées démarrent après la fusion de la précédente, car elles partagent des fichiers (paramètres, overlay, encoche, workflow Windows). Depuis le 1er décembre 2026, quatre missions indépendantes avancent en parallèle de la 0.13.0, avec une propriété des fichiers fixée à l’avance (voir plus bas). À partir de la 0.12.9, chaque version validée est distribuée par les GitHub Releases du dépôt : brouillon préparé automatiquement, publication seulement avec l’accord de Pierre.

PleyCompanion reste entièrement gratuit, sans compte ni abonnement obligatoire. Les fournisseurs IA externes restent facultatifs. Les crédits d’OpenClicky et la licence MIT restent dans la documentation et dans la fenêtre « À propos ».

### ✅ 0.12.9 · Stabilisation et nettoyage

Demandes de Pierre du 30 novembre 2026. [PR #11](https://github.com/Pleymove/PleyCompanion/pull/11) fusionnée, puis [release v0.12.9](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.12.9) publiée le 30 novembre 2026 avec l’accord de Pierre. C’est la première vraie mise à jour distribuée depuis l’application : la mise à jour 0.12.8 → 0.12.9 par GitHub Releases a été vérifiée ([run](https://github.com/Pleymove/PleyCompanion/actions/runs/46459063337)). Pierre l’a testée sur son PC avec la 0.12.10, qui la contient.

- **Blocages.** Corriger les blocages des menus et des paramètres. Instrumenter le thread d’interface (temps passé sur le dispatcher WPF, opérations longues signalées dans les journaux) pour trouver et prévenir les gels.
- **Encoche trop rapide.** L’encoche en haut de l’écran apparaît dès que la souris passe et gêne les onglets du navigateur. Ajouter un délai de survol et l’annulation si la souris s’éloigne, sans attendre la refonte de la 0.13.1.
- **Références commerciales d’OpenClicky.** Retirer « Try for free », les offres, les essais et les abonnements. PleyCompanion est gratuit, sans compte ni abonnement obligatoire.
- **Options.** Nettoyer et simplifier les options : retirer celles qui ne fonctionnent pas dans la version Windows.
- **Crédits.** Conserver les crédits d’OpenClicky et la licence MIT dans la documentation et dans « À propos ».
- **Voix.** Mettre en avant les modèles vocaux locaux. Les fournisseurs secondaires passent dans une section avancée, sans perdre les réglages existants.
- **Mises à jour.** Améliorer le panneau des mises à jour de la 0.12.8.
- **Distribution.** Première vraie mise à jour distribuée depuis l’application : brouillon de GitHub Release `v0.12.9`, publié seulement avec l’accord de Pierre, puis installé depuis la 0.12.8 par le bouton de mise à jour. Mise à jour intégrée vérifiée en CI depuis la 0.12.8, puis sur le vrai flux GitHub Releases.

**Critères d’acceptation.** Aucun gel perceptible en ouvrant les menus et les paramètres, mesuré par l’instrumentation. L’encoche ne s’ouvre plus au simple passage de la souris vers les onglets. Aucune mention commerciale restante dans l’interface. Tous les réglages utiles restent accessibles et gardent leur effet. Suite Core complète, mise à niveau et mise à jour intégrée au vert sur le runner Windows x64. Vérification manuelle par Pierre.

### ✅ 0.12.10 · Canaux de mise à jour Stable et Bêta

Demande de Pierre du 30 novembre 2026 : tester une version depuis l’application avant sa publication stable, sans télécharger d’installateur. [PR #14](https://github.com/Pleymove/PleyCompanion/pull/14) fusionnée, puis [release v0.12.10](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.12.10) publiée le 30 novembre 2026. **Validée entièrement par Pierre** le même jour : 7 vérifications sur 7 réussies sur son PC, canal Bêta activé. Démarrage après la fusion de la 0.12.9 (mêmes fichiers de paramètres, d’icône de notification et de workflow). Gratuité, vérifications d’intégrité et publication manuelle inchangées.

- **Deux canaux.** Stable, activé par défaut, reçoit uniquement les versions `X.Y.Z`. Bêta, activé par le réglage « Recevoir les versions bêta » dans Paramètres › Général › Mises à jour, reçoit les versions `X.Y.Z-beta.N` et les stables, la plus récente l’emportant.
- **Un seul canal Velopack.** `pleycompanion-win-x64` reste le même. Les bêtas sont publiées comme préversions GitHub, jamais « Latest ». L’application lit les préversions seulement en canal Bêta.
- **Stable ne reçoit jamais de bêta**, grâce à trois barrières indépendantes : Velopack écarte les préversions GitHub, un filtre testé dans Core écarte toute version avec suffixe de préversion, et le workflow refuse de publier une bêta comme release normale ou une stable comme préversion.
- **Retour au canal Stable** sans perte de données ni rétrogradation : l’application garde la bêta installée jusqu’à la stable suivante et l’explique dans le panneau des mises à jour.
- **Publication.** Deux actions manuelles dans `windows-publish.yml` : `preparer-beta` crée un brouillon de préversion avec les mêmes contrôles d’intégrité qu’une stable, puis `publier-beta` publie après confirmation `PUBLIER BETA X.Y.Z-beta.N` et l’accord de Pierre. Les actions stables refusent toute version avec suffixe. Au plus 8 bêtas publiées depuis la dernière stable (le workflow refuse la 9e), car Velopack ne lit que les 10 dernières releases. Procédure complète dans [AGENTS.md](../AGENTS.md), section « Publier une bêta ».
- **Vérification.** Tests Core (canal par défaut, filtre, ordre SemVer, changement de canal à chaque étape d’une mise à jour). Le job `windows-update` simule l’API GitHub avec une stable et une préversion : Stable ignore la bêta, Bêta l’installe, le retour à Stable ne rétrograde rien, une stable plus récente est installée et une bêta publiée par erreur comme stable est ignorée. Le profil reste intact à chaque étape. `windows-verify-release.yml` refait ces contrôles sur le vrai flux après une bêta.

**Conséquence.** La 0.12.9 et la 0.12.10 arrivent par le canal Stable. Les premières bêtas utilisables seront celles de la 0.13.0.

**Vérifications manuelles pour Pierre.** Le réglage bêta est désactivé et le panneau affiche « Stable ». Une fois activé, la bêta publiée est proposée, installée, et l’application redémarre en `X.Y.Z-beta.N`. Une fois désactivé, rien n’est rétrogradé. Réglages, clés, modèles et raccourcis sont intacts.

### 🚧 0.13.0 · Curseur animé Éclat

Mission « Curseur Pley 1 » de l’[étude curseur](etudes/curseur-anime.md), lancée officiellement par Pierre le 30 novembre 2026 après la validation de la 0.12.10. En cours dans la [PR #17](https://github.com/Pleymove/PleyCompanion/pull/17), guide `windows/docs/pley-cursor.md`. Captures et mesures dans l’artefact `windows-x64-cursor`, référence 0.12.10.

**Curseur validé fonctionnellement par Pierre (1er décembre 2026, 10 h 40)**, après les démonstrations animées de la refonte. La mission ne bloque plus les autres développements. Ses retours esthétiques passent dans le backlog design (section « Backlog design » ci-dessous).

**Livraison de la 0.13.0 en bêtas successives.** État au 2 décembre 2026, 1 h 46 : sept bêtas publiées sur le canal Bêta depuis la 0.12.10 (préversions GitHub, jamais « Latest »).

- [`v0.13.0-beta.2`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.2) (10 h 40) : refonte du curseur.
- [`v0.13.0-beta.3`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.3) (12 h 02) : Pley Notes, liens rapides, extraits et dessins explicatifs.
- [`v0.13.0-beta.4`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.4) (16 h 11) : corrections de Pley Notes, guidage plus précis (PR #24), annotations au rythme de la voix (PR #23), confidentialité de l’écran (PR #26 et #27), curseur affiné (PR #17 et #28).
- [`v0.13.0-beta.5`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.5) (23 h 35) : encoche premium (PR #25), menu d’actions Ctrl + K (PR #29), vidéos de dessins image par image avec réglage 30/60 i/s et export HTML autonome (PR #20), couleur automatique des notes sans fond.

- [`v0.13.0-beta.6`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.6) (00 h 25, 2 décembre) : annotations qui suivent les éléments (PR #32), réponses écrites en Markdown dans des notes flottantes (PR #33), CI Windows découpée (PR #34).
- [`v0.13.0-beta.7`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.7) (1 h 46, 2 décembre) : lanceur complet (favoris, fréquents, alias, raccourcis globaux, aperçu Ctrl + Y, mots-clés, PR #35 et #43), calculatrice (PR #37), historique du presse-papiers (PR #40), recherche de fichiers avec dossiers exclus (PR #39), bibliothèque des dessins et réouverture des `.pleydessin` (PR #38), Pley Notes v2 (PR #42), Estelle plus rapide (PR #36, premier son 820 → 527 ms), assistant visuel plus naturel (PR #41).
- [`v0.13.0-beta.8`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.13.0-beta.8) (10 h 56, 2 décembre) : correctif P1 de la bêta 7, les demandes de dessin ou d’animation dessinent de nouveau à l’écran au lieu d’afficher du HTML brut (PR #57, outil `draw_on_stage`, revue Codex traitée), Parakeet gardé prêt et interruption d’Estelle par la voix (PR #45, désactivés par défaut), qualité choisie à l’export d’un dessin (PR #44). Vraie mise à jour bêta 7 → bêta 8 vérifiée par GitHub Releases, canal Stable non concerné.

Toutes ces PR sont intégrées dans la branche commune de la [PR #21](https://github.com/Pleymove/PleyCompanion/pull/21), qui seule vise `main`.

La bêta 8 atteignait la limite de 8 bêtas après une stable (Velopack ne lit que les 10 dernières publications). Le 2 décembre à 11 h 23, Pierre a choisi de retirer des Releases les bêtas 1 à 3 de la 0.13.0 (tags et commits conservés) pour livrer la 0.14 en bêta, et a autorisé à l’avenir le retrait d’anciennes préversions devenues inutiles si cette limite bloque, en préservant les mises à jour des utilisateurs. La stable 0.13.0 attend toujours sa validation. Le correctif de la PR #57 est reporté dans `integration/0.14`. Option B du suivi de secours des annotations validée par Pierre et livrée dans la 0.14.0-beta.1, désactivée par défaut ([étude](etudes/suivi-de-secours.md)).

Plan d’origine :

1. `0.13.0-beta.2` (refonte du curseur) : publication sur le canal Bêta autorisée par Pierre après les contrôles habituels.
2. `0.13.0-beta.3` : intégration de Pley Notes, Quicklinks, Snippets et Draw & Explain dans une branche commune, avec les dernières corrections de chaque PR et sans doublons. CI Windows complète sur le code intégré et vérification de la mise à jour depuis la beta.2. Si tous les contrôles Windows sont concluants, publication sur le canal Bêta sans nouvelle autorisation (accord donné à l’avance par Pierre).
3. Aucune publication stable de la 0.13.0 sans la validation de Pierre.

**Retour de Pierre sur la 0.13.0-beta.1 (1er décembre 2026, 9 h) : design non validé.** Le pointeur et ses animations ne sont pas assez élégants et ne correspondent pas à la maquette présentée dans le projet Claude PleyCompanion. Priorité absolue de livraison : la refonte, dans la même PR #17.

- Retrouver la maquette d’origine et en faire la référence graphique. Si elle est introuvable, le signaler et proposer captures ou démonstration animée avant de figer un nouveau design.
- Revoir le pointeur (rendu, proportions), les mouvements, transitions, trajectoires et effets, ainsi que les états d’écoute, de réflexion, de recherche, de déplacement, de pointage et de cible introuvable.
- Tracés progressifs propres et contours élégants autour des éléments. Distinguer une cible réellement localisée d’une zone approximative, sans simuler une précision inexistante.
- Pas d’effets lumineux excessifs, de rebonds artificiels ni d’animations saccadées.
- Vérifier le curseur réellement sélectionné après la migration depuis la 0.12.10.
- Budgets CPU, mémoire et fluidité, contraste élevé et mouvement réduit préservés.
- Captures et démonstrations animées du rendu réel, puis `0.13.0-beta.2` sur le canal Bêta pour validation visuelle par Pierre. Une CI verte ne vaut pas validation esthétique.

**Consignes de Pierre.**

- Respecter l’identité graphite et violet, les budgets de performance de l’étude et les préférences existantes des utilisateurs.
- Ne pas modifier les moteurs vocaux, le launcher ni le fonctionnement actuel de Claude sans nécessité démontrée.
- Hermes et les connecteurs personnalisés restent hors périmètre.

**Livraison par le canal Bêta.**

1. Première préversion `0.13.0-beta.1`, avec captures avant/après, mesures de performances et CI Windows complète.
2. Distribution par le canal Bêta, seulement après l’autorisation de Pierre (`preparer-beta`, puis `publier-beta`). Vérification que les utilisateurs du canal Stable ne la reçoivent pas.
3. Aucune publication stable de la 0.13.0 avant les tests et la validation de Pierre.

**Contenu.**

- Nouvelle apparence originale « l’Éclat » : flèche violet Pley, étincelle, un rendu propre à chaque état (suivi, veille, écoute, réflexion, parole, vol, pointage, clic, rangement).
- Éclat par défaut pour les nouveaux profils seulement. Les profils existants gardent leur apparence, et les autres formes et couleurs restent disponibles.
- Textes du curseur en français, regroupés dans Core pour la traduction complète.
- Bulles graphite aux couleurs Pley, communes avec l’encoche, les menus et les notifications.
- Respect de « Réduire les animations », du contraste élevé et de Narrateur.
- Boucle d’animation arrêtée au repos, sonde CPU et captures avant/après dans la CI.

**Dépendances.** Le curseur passe avant la compréhension de l’écran. Il réutilise le système de pointage actuel (balise `[POINT]`, `OverlayModel.PointAt`, vols existants) sans le modifier. Pour préparer la 0.13.2, il ajoute lui-même à `OverlayModel` deux entrées facultatives, `TargetBounds` (rectangle) et `TargetConfidence` (niveau de confiance), vides par défaut. Tant qu’elles sont vides, le curseur pointe comme aujourd’hui avec l’onde d’arrivée. Le cadre autour de la cible et l’anneau « je pense que c’est ici » sont dessinés et testés avec des valeurs de démonstration, puis alimentés pour de vrai par la 0.13.2.

### 🚧 0.14.0 · Missions du 2 décembre

Missions lancées par Pierre le 2 décembre 2026 à 7 h 32, chacune sur sa branche et sa PR vers `integration/0.14` (créée depuis la bêta 7), intégrées après CI Windows verte et revue. Cette branche ne vise pas encore `main` ; la PR #21 (0.13.0) n’est pas fusionnée.

- [`v0.14.0-beta.1`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.1) (12 h 14, 2 décembre, commit 754e4b3) : dictée intelligente (PR #53), assistant vocal avancé (PR #51), sélection d’une zone de l’écran, OCR et guidage pas à pas (PR #52), launcher système, fenêtres et filtres (PR #49), routines et extensions intégrées (PR #50), Mes données et Diagnostic (PR #54), refonte visuelle commune (PR #48), mesure et fiabilisation (PR #46, #47, #55, #56), option B du suivi de secours des annotations, import des Snippets et Quicklinks Raycast (PR #58), plus tout le contenu de la 0.13.0-beta.8. CI complète verte (run 46865619715), vraie mise à jour bêta 8 → 0.14.0-beta.1 et 0.12.10 → 0.14.0-beta.1 vérifiées par GitHub Releases, canal Stable resté sur la 0.12.10 (runs 46869178439 et 46869439532).
- [`v0.14.0-beta.2`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.2) (14 h 51, 2 décembre, commit e212727) : Pley Memory avec le coffre Obsidian (PR #59) et Pley Sync, synchronisation chiffrée entre PC par un dossier déjà synchronisé (PR #60), désactivés par défaut, revues Codex traitées. CI complète verte (run 46873172645), vraie mise à jour beta.1 → beta.2 vérifiée par GitHub Releases, canal Stable resté sur la 0.12.10 (runs 46895996838 et 46896256409). Publiée avec l’accord de Pierre, qui autorise désormais la publication des bêtas suivantes après les contrôles habituels (aucune stable).
- [`v0.14.0-beta.3`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.3) (16 h 06, 2 décembre, commit e8b3fcf) : Pley Memory série 2 (PR #62 : synchronisation des souvenirs, outil `pley_memory` en voix rapide, recherche BM25 avec racines françaises, fenêtre des souvenirs, assistant Obsidian), Pley Sync ne propage plus de suppression après un fichier abîmé mis de côté (PR #61, étendu aux souvenirs à l’intégration avec un test). Revues Codex traitées. CI complète verte (run 46906007392), vraie mise à jour beta.2 → beta.3 vérifiée par GitHub Releases, canal Stable resté sur la 0.12.10 (runs 46910427103 et 46910774531).
- [`v0.14.0-beta.4`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.4) (19 h 48, 2 décembre, commit 1976b4c) : page Mémoire et Pley Memory dans Alt + Espace (PR #64), choix élargi des modèles vocaux locaux avec leurs licences (PR #65, #68), toute l’interface en français, fermeture immédiate et visite d’accueil au premier lancement (PR #66), mesure robuste du CPU du curseur (PR #67). CI complète verte (run 46934528868). Ce jour-là, l’API de GitHub listait les releases avec plusieurs minutes de retard : la préparation et la publication se sont arrêtées sur leurs contrôles de liste, alors que le brouillon puis la préversion existaient bien. La vérification par GitHub Releases a été relancée une fois la liste à jour.
- Stable 0.14.0 : PR #63 fusionnée dans `main` le 3 décembre avec l’accord de Pierre (87ec202), revue Codex traitée (2 remarques P1 corrigées). Pierre a ensuite demandé de finir la 0.14 avant de la partager : le brouillon `v0.14.0` a été supprimé, et la stable sera refaite depuis `main` après les missions du 3 décembre. Notes de la stable : [`0.14.0.md`](../windows/release-notes/0.14.0.md), à compléter.
- [`v0.14.0-beta.5`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.5) (15 h 42, 3 décembre, commit c71d577) : missions du 3 décembre. Paramètres entièrement en français (PR #71), nouvel accueil avec un vrai test de connexion (PR #72, #76), catalogue vocal dynamique façon Handy (PR #75), Supertonic 3 et fiches des voix (PR #73), Voxtral Mini 4B en temps réel et Voxtral Small 24B en expérimental par transcribe.cpp (PR #70), page Fournisseurs IA avec l’abonnement ChatGPT par Codex App Server, et Claude Code masqué faute de conformité établie (PR #74). Revues Codex traitées. CI complète verte (run 47122545174), vraie mise à jour 0.12.10 → beta.5 vérifiée par GitHub Releases, canal Stable resté sur la 0.12.10 (run 47129689063). Il reste une place de bêta avant la limite de Velopack.
- [`v0.14.0-beta.6`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.6) (6 h 19, 4 décembre, commit 2d89521) : Pley Tasks, mission du 4 décembre en quatre lots parallèles, désactivé par défaut : moteur de tâches sur Obsidian Bases avec les fichiers Markdown comme seule source de vérité, coffre de Pley Memory réutilisé et aucun second moteur de synchronisation (PR #78), gestionnaire de tâches en liste, tableau et Kanban (PR #77), module Tâches de l’encoche et widget flottant passif (PR #79), commandes vocales et écrites, launcher `taches`, extension `pley.taches` et rappels locaux (PR #80). Pley Local ([PR #81](https://github.com/Pleymove/PleyCompanion/pull/81), [étude](etudes/pley-local.md)) : assistant 100 % local par llama.cpp géré par l’application, sans Ollama, Python ni Docker, catalogue de 7 modèles mesurés par le banc (Qwen3.5 4B recommandé au PC de bureau, Gemma 4 E2B pour 8 Go, Qwen3.5 9B avec carte graphique ou 24 Go), bouton d’accueil « Installer mon assistant gratuit » ; gains Vulkan et CUDA non mesurés (pas de GPU loué) ; à venir : partager la lecture de l’écran avec le recalage du pointeur, préparation en conversation continue. Revues Codex traitées. CI complète verte (run 47266696906 pour les quatre lots, 47267641157 pour Pley Local, contenu identique à la branche), vraie mise à jour 0.12.10 → beta.6 vérifiée par GitHub Releases, canal Stable resté sur la 0.12.10 (run 47272933674), vraie mise à jour beta.5 → beta.6 vérifiée par GitHub Releases, Stable n’a pas proposé la beta.6 (run 47276263641). **Limite de Velopack atteinte** : 8 bêtas depuis la 0.12.10. Une bêta de plus demande que Pierre retire à la main d’anciennes préversions (par exemple 0.13.0-beta.7 et beta.8, tags conservés) ou qu’une stable soit publiée.
- [`v0.14.0-beta.7`](https://github.com/Pleymove/PleyCompanion/releases/tag/v0.14.0-beta.7) (15 h 28, 4 décembre, commit 7715847) : refonte UX demandée par Pierre le 4 décembre, sept missions parallèles. Retrait de l’infrastructure LLM locale intégrée, avec migration et suppression des fichiers à la demande ; Ollama, LM Studio et serveurs compatibles regroupés dans « Fournisseurs avancés » (PR #82). Voxtral Mini 4B Realtime Q4_K_M recommandé et par défaut pour les nouveaux profils, insertion progressive de la dictée par segments validés (PR #88). Nouvel accueil interactif en 7 étapes : cadre, défi Alt + Espace et première note (PR #85), essai vocal (PR #86), configuration de l’IA (PR #83), espace personnel et visite Obsidian (PR #87). Réglages suggérés et cohérence selon les capacités (PR #84). Test de dessin intermittent corrigé (famine du contexte de synchronisation de xUnit, 0e7fd06). CI complète verte (run 47350125733), préparation verte (run 47350164576), publication (run 47354308961). Revues Codex des PR #86 et #87 à traiter après coup. Le 4 décembre vers 13 h, Pierre a retiré des Releases toutes les bêtas sauf la beta.6 : 7 places de bêta libres avant la beta.7.
- Réseau d’entreprise (demande de Pierre du 7 décembre 2026, branche `claude/project-thread-j7ctn2` vers `integration/0.14`) : passerelle IA facultative (les demandes aux fournisseurs d’IA en ligne passent par le serveur de la personne, qui peut garder les clés) et proxy au choix (Windows, aucun, personnalisé avec identifiant chiffré par DPAPI ou session Windows), vides par défaut, dans « Fournisseurs avancés ». Guide serveur générique nginx, Tailscale ou WireGuard, Squid : [windows/docs/reseau-entreprise.md](../windows/docs/reseau-entreprise.md). Limite : l’abonnement ChatGPT par Codex suit ses propres réglages réseau.
- Pley Local retiré le 4 décembre 2026 à la demande de Pierre (mission A de la refonte UX, branche `claude/project-thread-vebqek` vers `integration/0.14`) : code, moteur llama.cpp, catalogue, banc et étape d’accueil supprimés ; Ollama, LM Studio et le serveur compatible OpenAI gardés dans un pli « Fournisseurs avancés » fermé par défaut. Un profil de la beta.6 qui l’utilisait n’est jamais basculé en silence : « pleyLocal » reste une source retirée (seul le secours choisi répond), une notification unique et une carte de Fournisseurs IA proposent de supprimer ses fichiers. Modèles et moteurs vocaux jamais touchés. Détails dans la PR #82 (document retiré le 11 décembre avec le retour de Pley Local).
- Pley Local réintroduit en **expérimental** le 11 décembre 2026 à la demande de Pierre, après l’étude du 10 décembre : code de la beta.6 remis (annule la PR #82), llama.cpp b13146 avec paquets CUDA 12.4 et 13.5, profil Pro NVIDIA avec Qwen4 35B-A3B (complet, experts en mémoire vive et cache sur la carte, ou compact sur une carte de 16 Go), groupe « Pley Local (expérimental) » dans Fournisseurs IA. Prévu pour la 0.14.0-beta.8 avec le réseau d’entreprise (PR #90) et le correctif de l’accueil (PR #89). Guide : [windows/docs/pley-local.md](../windows/docs/pley-local.md).
- Le 2 décembre à 15 h, Pierre a retiré des Releases les bêtas 4 à 6 de la 0.13.0 (tags conservés). Restent publiées : 0.13.0-beta.7 et beta.8, 0.14.0-beta.1 et beta.2, soit quatre bêtas depuis la 0.12.10 et quatre places avant la limite (trois après la beta.3). Le flux contient toujours le paquet complet de la dernière bêta : une application en 0.13.0-beta.4 à beta.6 se met donc à jour par ce paquet complet. Le saut de plusieurs versions a été vérifié par GitHub Releases depuis la 0.13.0-beta.7 (run 46897791178). Les installateurs retirés ne permettent plus de rejouer ce test depuis la beta.4, 5 ou 6.
- Suites demandées par Pierre le 2 décembre (14 h 50) : assistant de configuration Obsidian (installation officielle facultative, détection et création d’un coffre), synchronisation de Pley Memory entre appareils, souvenirs cohérents dans tous les modes vocaux, recherche progressive dans les connaissances personnelles, interface de consultation et de modification des souvenirs, correction du risque de propagation de suppressions de routines après récupération d’un fichier local corrompu.

### 📋 0.13.1 · Encoche premium et interactions

Refonte complète de l’îlot en haut de l’écran (`Windows/Island/`) avec l’identité graphite et violet, cohérente avec le curseur et les paramètres. Une étude courte précède la mission.

- **Survol.** La 0.12.9 corrige d’abord l’apparition trop rapide. La 0.13.1 complète l’interaction : indicateur de progression pendant le délai de survol, annulation si la souris s’éloigne avant la fin, animation fluide, sur le modèle de HeyClicky.
- **Apparence.** États, cartes, réponses et consentements redessinés avec les ressources `Pley.*`.
- **Accessibilité.** Respect de « Réduire les animations », du contraste élevé et de Narrateur.
- **État (1er décembre).** Mission en cours, PR en brouillon : style Graphite par défaut avec migration, aperçu « click to open » retiré, jauge violette dans la poignée, pastille d’état, ombre, textes en français. Échap, pression et navigation au clavier restent à faire.

### 📋 0.13.2 · Compréhension de l’écran et guidage visuel

Mission « Guidage précis et écran privé » de l’[étude écran](etudes/comprehension-ecran.md).

- La voie « question » (Parakeet, Claude, Estelle) utilise la chaîne de recalage (OCR, UI Automation, recalage par Claude) au lieu de la coordonnée brute.
- La chaîne remplit `TargetBounds` et `TargetConfidence` créés par la 0.13.0. Pas de clic automatique en confiance basse.
- Capture Windows.Graphics.Capture, avec repli sur GDI.
- Confidentialité de l’écran : pause, applications exclues, champs mot de passe masqués.
- Banc d’essai du pointage en CI, sans appel payant.

### 📋 0.13.3 · Simplification complète des paramètres

Réorganisation des paramètres autour des usages (voix, dictée, launcher, curseur, écran, mises à jour), réglages avancés regroupés à part, traduction française complète de l’application, nettoyage des menus de la zone de notification et des menus contextuels. Une étude courte précède la mission.

### 📋 0.13.4 · Optimisation

Stabilité, latence de bout en bout (voix → réponse → voix), consommation au repos et en conversation, qualité des interactions vocales. Pistes déjà connues : moteur Pocket TTS gardé en mémoire et lecture au fil de l’eau ([étude](../windows/docs/natural-voice-investigation.md)), profil vocal préféré en un geste. Une étude courte précède la mission.

### 🚧 Missions parallèles (1er décembre 2026)

Les branches portent les noms imposés par l’outil de développement (`claude/project-thread-…`) plutôt que `feat/…`. Pierre a autorisé leur intégration dans une branche commune pour la `0.13.0-beta.3` (10 h 40). État au 1er décembre 2026, 16 h 30 (heure de Paris) dans le tableau.

Décision de Pierre : exploiter le quota Claude disponible pour mener plusieurs missions indépendantes en parallèle, sans consommation d’API payante supplémentaire. La refonte du curseur reste prioritaire. Aucune mission secondaire ne change un numéro de version ni ne publie de release ; chacune est intégrée puis distribuée par le canal Bêta, avec l’accord de Pierre.

| Mission | Branche | Avancement | Dépendances | Résultat attendu |
|---|---|---|---|---|
| 1 · Refonte du curseur | `claude/project-thread-6lhwdd` ([PR #17](https://github.com/Pleymove/PleyCompanion/pull/17)) | ✅ beta.2 publiée ; améliorations esthétiques (PR #17, #28) dans la beta.4 | Maquette d’origine `curseur-anime.html`, conservée dans les fichiers du projet Claude | `0.13.0-beta.2`, captures et démonstrations animées |
| 2 · Draw & Explain | `claude/project-thread-tmvc8g` ([PR #20](https://github.com/Pleymove/PleyCompanion/pull/20), brouillon) | ✅ dessins dans la beta.3 ; 🚧 suite (vidéo, export, projet) ouverte vers la branche commune | Interfaces partagées avec le curseur et les notes flottantes | Dessins explicatifs réactivés et confinés |
| 3 · Pley Notes | `claude/project-thread-6zo4d3` ([PR #21](https://github.com/Pleymove/PleyCompanion/pull/21), brouillon) | ✅ beta.3 et beta.4 publiées ; branche commune de la 0.13.0 vers `main` | Coordonne les fichiers communs ; intègre le contrat commun du launcher et les Quicklinks | Notes rapides flottantes, réponses IA conservables |
| 4 · Quicklinks | `claude/project-thread-28re71` ([PR #19](https://github.com/Pleymove/PleyCompanion/pull/19), intégrée dans la PR #21) | ✅ beta.3 publiée | Intégration au launcher par Pley Notes | Liens rapides depuis Alt + Espace |
| 5 · Snippets | `claude/project-thread-g5578l` ([PR #22](https://github.com/Pleymove/PleyCompanion/pull/22), intégrée dans la PR #21) | ✅ beta.3 publiée | Intégration au launcher par Pley Notes ; collage existant | Extraits de texte depuis le launcher |

**Propriété des fichiers.** La mission Pley Notes est la seule à modifier les fichiers communs : launcher, paramètres, `AppComposition.cs`, ressources graphiques `Pley.*` et workflows. Les autres missions livrent leurs composants séparément et lui confient leur branchement. Le curseur garde ses fichiers dans la PR #17. Le curseur, les dessins et les notes flottantes partagent des interfaces définies à l’avance.

**Mission 2 · Draw & Explain.** Auditer les fonctions héritées d’OpenClicky (`docs/draw-stage.md`, `Core/Plugins/DrawStage`, `Core/Plugins/Teacher`, `CompanionManager.DrawStage.cs`, `Windows/Plugins/DrawStage`, `Assets/DrawStage`) et comprendre pourquoi elles ne sont pas visibles dans PleyCompanion. Les rendre fonctionnelles avec Claude et Pocket Estelle :

- dessins explicatifs, flèches, cercles, soulignements et annotations à l’écran ;
- schémas animés synchronisés avec la voix ;
- illustrations et modèles 3D existants ;
- dessins déplaçables, redimensionnables, fermables et sauvegardables, avec explications complémentaires sur un dessin existant.

Le dessin pédagogique reste distinct du guidage précis (0.13.2). Les programmes de dessin générés par l’IA restent confinés : aucun accès au système, aux fichiers, au réseau ni aux secrets. Les crédits MIT des contributeurs d’origine sont conservés, et le compte OpenClicky n’est pas réintroduit.

**Mission 3 · Pley Notes.** Notes rapides façon Raycast, à partir du `NotesStore` existant, sans perte des anciennes notes :

- plusieurs notes avec titre et contenu, création depuis Alt + Espace, recherche instantanée ;
- fenêtres flottantes déplaçables et redimensionnables, épinglage au premier plan, fond opaque, semi-transparent ou transparent ;
- typographie moderne et taille réglable, texte sélectionnable, modifiable et copiable ;
- sauvegarde locale automatique, réouverture après redémarrage, fermeture distincte de la suppression.

Côté IA, une réponse courte s’affiche brièvement près du curseur. Une réponse longue s’ouvre dans une note flottante modifiable et conservable. L’utilisateur peut demander à voix haute de créer une note ou de compléter une note existante. Une note personnelle n’est jamais écrasée sans autorisation.

**Mission 4 · Quicklinks.** Liens rapides façon Raycast :

- nom, URL, icône, mots-clés ;
- création, modification, suppression, favoris ;
- recherche depuis Alt + Espace, ouverture dans le navigateur par défaut ;
- URL avec paramètre de recherche (par exemple Google ou YouTube).

Stockage local. Les URL et les protocoles autorisés sont validés : aucune commande système ne peut être lancée par une URL.

**Mission 5 · Snippets.** Extraits de texte façon Raycast :

- titre, contenu multiligne, mots-clés, abréviation facultative, catégories, favoris ;
- recherche depuis le launcher, copie dans le presse-papiers ou insertion dans l’application active ;
- import et export locaux.

L’expansion automatique des abréviations est facultative et désactivée par défaut. Les mécanismes de dictée et de collage existants sont réutilisés quand c’est pertinent. Les interactions avec les raccourcis vocaux sont vérifiées, et aucun texte n’est jamais injecté dans une application non ciblée.

**Règles communes.**

- Interface française premium, graphite et violet.
- PleyCompanion reste public, open source et gratuit, et fonctionne sans Hermes.
- Aucun secret ni serveur personnel dans le dépôt ou les releases.
- Ne pas casser la voix, le launcher ni les mises à jour validées, et ne supprimer aucune donnée utilisateur.
- Aucune fusion ni publication sans l’accord de Pierre. Les validations passent par le canal Bêta.

### 🔎 Annotation contextuelle synchronisée avec la voix

Demande de Pierre du 1er décembre 2026, à partir d’une vidéo de référence. Étude et première livraison (tracés ancrés) dans la [PR #23](https://github.com/Pleymove/PleyCompanion/pull/23), intégrée dans la branche commune et publiée dans la `0.13.0-beta.4`. Les lots suivants restent à planifier.

**But.** L’assistant ne se contente plus de dessins indépendants : il annote directement les éléments réels de l’écran pendant qu’il explique.

- Souligner du texte, entourer des éléments, tracer des flèches, suivre des formes, ajouter des légendes.
- Déplacer le curseur au fil de l’explication orale.
- Faire apparaître chaque tracé progressivement, au moment où Estelle prononce la phrase correspondante.

**À étudier.** Réutiliser DrawStage, TeacherSketch, le moteur de pointage, l’OCR et UI Automation avec la configuration actuelle (Parakeet, Claude, Pocket Estelle). L’étude doit aussi couvrir :

- la précision spatiale ;
- la gestion des changements du contenu à l’écran (défilement, fenêtre déplacée, page modifiée) ;
- l’identité visuelle graphite et violet et des animations fluides.

**Usage.** Effacer les annotations, les conserver quand c’est utile, et enregistrer l’explication dans Pley Notes.

**Liens avec les autres missions.**

- Draw & Explain : moteur de dessin et confinement des programmes générés.
- Compréhension de l’écran (0.13.2) : localisation précise des éléments.
- Pley Notes : enregistrement des explications.
- Backlog design : tracés progressifs élégants.

### 🔁 Backlog design (amélioration continue)

Retours esthétiques de Pierre du 1er décembre 2026, non bloquants, à traiter au fil des versions :

- **Animation vocale** : reprendre le principe des petites barres d’OpenClicky qui réagissent à la voix, adapté à l’identité violette de PleyCompanion.
- **Déplacements du curseur** : plus naturels et plus fluides.
- **Pointage et encadrement des éléments** : moins secs, plus élégants, avec des tracés progressifs et de belles transitions.

Chaque amélioration respecte les budgets CPU et mémoire, le contraste élevé et « Réduire les animations », et passe par le canal Bêta.

### 💤 Ensuite

- Autres fonctions de productivité façon Raycast : presse-papiers, gestion des fenêtres, extensions.
- **Curseur Pley 2** : prototype de rendu GPU (Windows.UI.Composition), adopté seulement si les mesures montrent un gain net.
- Signature numérique de l’installateur et des packages, sans service payant si possible.
- Version macOS de PleyCompanion à partir du code macOS hérité.

### 💤 Hermes, reporté

Décision de Pierre du 30 novembre 2026, confirmée avec la nouvelle feuille de route : Hermes reste une extension facultative, à intégrer quand le produit principal sera mature. Les missions H1 et H2 sont suspendues. Aucun développement et aucune configuration de serveur ne sont demandés pour le moment. L’[étude Hermes](etudes/hermes.md) est conservée avec les décisions déjà prises (Claude assistant rapide, Hermes orchestrateur, réseau privé, profil dédié limité, clé chiffrée, captures désactivées par défaut, appel par la voix et le launcher).

## Bases déjà présentes dans le code

- **Curseur** : overlay transparent par moniteur, vols en arc de Bézier, bulle de texte, styles de pointeur (`Windows/Overlay/OverlayWindow.cs`, `Core/Pointing/CursorFlightPlanner.cs`, `Core/Pointing/PointerLook.cs`).
- **Écran** : capture GDI par moniteur avec exclusion des fenêtres du compagnon, OCR `Windows.Media.Ocr`, UI Automation, onglets de navigateur, balises `[POINT:x,y:label:screenN]` et ancrage par modèle de vision (`Windows/Platform/ScreenCapture.cs`, `Core/Pointing/*`, `Core/Answers/ScreenElementGrounding.cs`).
- **Encoche** : îlot en haut de chaque écran, hérité d’OpenClicky (`Windows/Island/`).
- **Fournisseurs** : Claude, OpenAI, OpenRouter, Gemini, Groq, Mistral, xAI, Ollama, LM Studio, serveur compatible OpenAI, Claude Code, Codex (`Core/Providers/AnswerSource.cs`).

## Comment cette feuille de route évolue

- Une version passe à ✅ quand Pierre l’a validée sur son PC et que la PR est fusionnée avec son accord.
- Une version passe de 📋 à 🚧 quand sa mission démarre, après la fusion de la précédente.
- Toute nouvelle demande de Pierre est ajoutée ici avant d’être développée.
