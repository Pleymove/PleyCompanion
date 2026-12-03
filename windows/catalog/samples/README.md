# Échantillons des voix

Chaque fichier dit la même phrase, « Bonjour, je suis la voix de PleyCompanion. Que puis-je faire pour toi ? », générée par le vrai moteur de la voix (sherpa-onnx 1.13.8, CPU, réglages de l’application), puis encodée en MP3 mono 24 kHz à 48 kbit/s. Le gestionnaire des modèles les lit avant le téléchargement ; le catalogue (`../voice-models.json`) donne pour chacun l’adresse, la taille et le SHA-256.

- Aucun échantillon pour une voix dont l’usage professionnel est interdit (Piper Miro, Piper Lessac).
- Les noms des voix Supertonic (Aurore … Émile) sont ceux de PleyCompanion ; le modèle les appelle F1 à F5 et M1 à M5.
- Méthode et mesures : [docs/etudes/synthese-vocale.md](../../../docs/etudes/synthese-vocale.md).
