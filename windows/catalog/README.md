# Catalogue des modèles vocaux

- `voice-models.json` : les modèles intégrés à l’application (reconnaissance et synthèse vocale), relus en PR. Contrat : [voice-catalog.md](../docs/voice-catalog.md).
- `handy-models.json` : copie, sans modification, du fichier `catalog.json` du paquet npm [`@handy-computer/models`](https://www.npmjs.com/package/@handy-computer/models) version 0.3.0, publié par Handy ([handy-computer/models](https://github.com/handy-computer/models)) sous licence MIT. Elle sert au premier démarrage et hors ligne ; l’application lit ensuite les versions plus récentes directement depuis le registre npm, après vérification de leur signature. Les modèles qu’il décrit gardent chacun leur propre licence, affichée dans l’application.
