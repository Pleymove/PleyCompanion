# Études préparatoires

Une étude prépare une future mission de développement sans modifier le code. Elle se termine par une spécification assez précise pour qu’un agent puisse développer la fonction sans redécouvrir le sujet. Voir aussi la [feuille de route](../ROADMAP.md).

## Études

| Étude | Document | État |
|---|---|---|
| Curseur animé façon HeyClicky | [curseur-anime.md](curseur-anime.md) | 🚧 mission 0.13.0 lancée le 30/11/2026, première préversion 0.13.0-beta.1 |
| Compréhension de l’écran et guidage visuel | [comprehension-ecran.md](comprehension-ecran.md) | 📝 spécification rendue, mission 0.13.2 |
| Rendu Markdown dans Pley Notes | [notes-markdown.md](notes-markdown.md) | 📝 spécification rendue, bêta suivante |
| Suivi de secours des annotations hors UI Automation | [suivi-de-secours.md](suivi-de-secours.md) | 📝 spécification rendue, option A recommandée |
| Fournisseurs IA : audit, conformité Claude Code, Codex App Server | [fournisseurs-ia.md](fournisseurs-ia.md) | ✅ livrée avec le code de la mission 4 (vers `integration/0.14`) |
| Pley Local : assistant gratuit sur le PC avec llama.cpp | [pley-local.md](pley-local.md) | 🗄️ abandonnée le 4 décembre 2026 à la demande de Pierre, code retiré (bêta 0.14.0-beta.6 seulement) |
| Intégration de l’orchestrateur Hermes | [hermes.md](hermes.md) | 💤 suspendue, conservée pour plus tard |

## Format d’une étude

Un fichier Markdown par étude, en français, dans ce dossier. Sections attendues :

1. **Objectif** : ce que Pierre doit pouvoir faire, en une ou deux phrases.
2. **Existant** : ce que le code fait déjà, avec les chemins des fichiers.
3. **Options étudiées** : chaque option avec ses avantages, ses limites, sa licence, son coût et son impact sur les performances et la confidentialité.
4. **Recommandation** : l’option retenue et pourquoi.
5. **Spécification** : architecture (Core d’un côté, Windows de l’autre), fichiers créés ou modifiés, réglages et données persistées, découpage en PR.
6. **Critères d’acceptation** : tests automatiques, captures, mesures et vérifications manuelles sur Windows 11.
7. **Risques et questions ouvertes** : ce qui reste à décider par Pierre.
8. **Sources** : liens consultés, avec la date ou le commit.

Une étude ne présente jamais une hypothèse non testée comme un fait. Elle distingue ce qui a été lu, ce qui a été mesuré et ce qui reste à vérifier.

## Confidentialité

Le dépôt est public. Une étude n’y mentionne ni l’infrastructure personnelle de Pierre (serveurs, adresses, noms de profils, abonnements), ni ses données professionnelles. Ces détails restent dans les notes privées du projet.
