# Annotation contextuelle synchronisée avec la voix

Lot A1 « tracés ancrés » de l’[étude](../../docs/etudes/annotation-contextuelle.md). Quand la question porte sur ce qui
est à l’écran (« explique-moi ce tableau », « que veut dire cette page ? »), PleyCompanion répond en dessinant sur les
éléments réels pendant qu’Estelle parle : soulignements, boucles, surlignage, flèches, légendes et curseur, en violet.

## Comment ça marche

1. `AnnotationIntent.AsksToExplainTheScreen` reconnaît la demande sur le PC, avant d’appeler Claude. Une notion à
   dessiner (« comment fonctionne un moteur ») reste un dessin pédagogique, un geste à faire reste un guidage.
2. Claude reçoit `AnnotationPrompt` et écrit un programme de la scène de dessin : `step(n); say("…")`, puis des marques
   sur des ancres. Il ne donne jamais de coordonnées à souligner : il nomme le texte visible et l’endroit approximatif.
3. Le worker (`stage-worker.js`) transforme `find()` et `area()` en marques `anchor`. La page (`annotate.js`) demande
   chaque ancre à l’application (`anchorWanted`) dès que l’instruction a tourné, pendant que la phrase précédente est dite.
4. L’application cherche l’élément sur la capture de la question (`AnnotationSession`, `IScreenElementFinder`) et répond
   (`anchor`) avec sa précision réelle. Le texte cherché n’est jamais écrit dans le journal.
5. Chaque marque attend son ancre au plus 1 s après le début de sa phrase, puis elle est tracée à la main, ou laissée
   de côté si rien n’a été trouvé.

| Précision trouvée | Ce qui est dessiné |
|---|---|
| Élément (rectangle réel) | soulignement, boucle, surlignage, flèche, légende, numéro |
| Point | un petit cercle, une flèche, une légende ; jamais de soulignement |
| Zone (estimation) | une boucle en pointillés ; la légende dit « environ ici » |
| Introuvable | rien |

## Recherche des éléments

En attendant la chaîne de localisation de la 0.13.2 (OCR + UI Automation, fil « compréhension de l’écran »), la
recherche provisoire `InterimTextElementFinder` lit l’écran une fois par réponse avec l’OCR de Windows et retrouve le
texte mot à mot (`ScreenTextMatching`). Quand les deux branches seront intégrées, un adaptateur branchera
`CompanionManager.ScreenElements` sur `AnnotationElementFinder` et la recherche provisoire sera supprimée.

## Curseur, effacement et Pley Notes

- Le curseur se pose sur ce dont parle chaque phrase (`cursorTo`, ou automatiquement sur la première marque de la
  phrase, au plus une fois toutes les 1,2 s), juste après l’élément pour ne pas le cacher.
- Les annotations s’effacent 8 s après la fin de l’explication. Le bouton **Garder** les laisse affichées ; le bouton
  de fermeture ou « efface les annotations » les retire.
- Le bouton **Notes** ou « enregistre l’explication » crée une note Pley Notes : la question, la date, les phrases dites
  et la liste des éléments annotés. Aucune image de l’écran n’est enregistrée.
- Les boutons Image, Vidéo et Réduire sont masqués : une image des seules annotations, sans l’écran, n’aurait pas de sens.

## Réglage

Préférence `annotations.onScreen` (activée par défaut, nécessite la scène de dessin). La ligne de réglage
« Annoter l’écran pendant les explications » est demandée au fil d’intégration de la bêta.

## Accessibilité

« Réduire les animations » et la préférence Windows : les tracés apparaissent en fondu, sans animation de tracé.
Contraste élevé : couleurs du système (`Highlight`, `Canvas`, `CanvasText`).

## Vérifier sans Windows

```sh
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> annotate
```

Joue `samples/annotation-ventes-fr.js` sur un faux tableau de ventes (clair puis sombre) avec une application simulée
qui trouve les ancres, enregistre captures et vidéo, et vérifie le bouton Notes et l’effacement. Le mode `probe` vérifie
en plus que les ancres ne permettent aucune sortie du bac à sable.
