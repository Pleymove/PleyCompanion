# Recherche Pley Local (décembre 2026)

Dossier d’expérimentation isolé, sur la branche de recherche seulement. **Aucun code de l’application n’est modifié** et rien ici n’est destiné à `main` ni à `integration/0.14`.

- `banc/bench.py` : banc llama.cpp (llama-server en 127.0.0.1 avec clé aléatoire). Reprend les cas, outils, captures et vérité terrain de la PR #81 (Pley Local, retiré le 4 décembre 2026) et ajoute les modèles MoE récents, des mesures de service et des cas de rédaction, JSON et enchaînements d’outils **simulés** (aucune action système exécutée).
- `banc/concurrence.py` : le LLM seul, puis en parallèle avec Pocket TTS (Estelle) et Parakeet V3, sur un runner Windows.
- `.github/workflows/pley-local-research.yml` : lance tout sur des runners GitHub standard **sans GPU** (4 vCPU, 16 Go). Aucun secret, aucune publication.

Le rapport et le kit de mesure pour un PC avec carte graphique sont rangés hors du dépôt, dans les fichiers du projet.
