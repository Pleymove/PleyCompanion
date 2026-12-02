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

Les ancres sont cherchées par la chaîne de la compréhension de l’écran (`CompanionManager.ScreenElements` :
fenêtres, UI Automation, OCR), à travers `ScreenElementsAdapter`, sans appel à Claude (`AllowGrounding` reste faux).
Une estimation sans élément mesuré n’est pas reprise : l’annotation dessine alors sa propre zone autour du point de
Claude, ou rien.

## Curseur, effacement et Pley Notes

- Le curseur se pose sur ce dont parle chaque phrase (`cursorTo`, ou automatiquement sur la première marque de la
  phrase, au plus une fois toutes les 1,2 s), juste après l’élément pour ne pas le cacher.
- Les annotations s’effacent 8 s après la fin de l’explication. Le bouton **Garder** les laisse affichées ; le bouton
  de fermeture ou « efface les annotations » les retire.
- Le bouton **Notes** ou « enregistre l’explication » crée une note Pley Notes : la question, la date, les phrases dites
  et la liste des éléments annotés. Aucune image de l’écran n’est enregistrée.
- Les boutons Image, Vidéo et Réduire sont masqués : une image des seules annotations, sans l’écran, n’aurait pas de sens.

## Annotations attachées à leur élément (lot A2)

Une explication gardée à l’écran suit ce qu’elle annote : si la page défile, si la fenêtre bouge ou change de taille,
les tracés suivent l’élément ; s’il disparaît, ils se masquent, et ils reviennent quand il revient.

- **Sans capture ni appel distant.** Le suivi ne relit que des rectangles : UI Automation (`BoundingRectangle`,
  `IsOffscreen`, position de défilement du conteneur) et l’état des fenêtres Win32 (réduite, fermée, couverte). Aucun
  texte n’est lu, aucune image n’est prise, rien ne part sur le réseau.
- **Attache.** Quand une ancre est trouvée (`AnnotationSession`), `UiaAnchorTracker` garde le plus petit élément
  UI Automation qui la couvre (le mot d’une page web, la cellule, le bouton), sa fenêtre et la zone qui défile. La scène
  de dessin et les autres fenêtres de PleyCompanion sont traversées : l’élément est cherché dans la fenêtre au-dessous.
- **Géométrie relative.** Une ancre sur un élément précis garde sa place proportionnelle dans l’élément ; au-delà
  d’un facteur 2 de taille, elle est masquée. Une ancre posée sur un grand conteneur, ou sur une liste qui défile
  elle-même, suit seulement les déplacements d’un seul tenant, et se masque quand le contenu défile ou que le
  conteneur change de taille (`AnchorFollow` dans `Core/Annotations/AnchorTracking.cs`).
- **Masquée** quand l’élément est hors de la vue, sa fenêtre réduite ou couverte à plus de moitié par une autre
  application, ou quand l’élément part sur un autre écran que celui de la scène. **Retirée** quand sa fenêtre est fermée.
- **Rythme.** `AnnotationTracking` lit environ 15 fois par seconde pendant un mouvement (puis 1,5 s encore), 3 fois par
  seconde au repos, et n’envoie à la page que ce qui a changé (`anchorsMoved`). Une application figée ne bloque qu’un fil
  dédié (lecture abandonnée après 800 ms). Le suivi s’arrête avec l’explication, après 15 minutes, ou dès que
  le regard sur l’écran est mis en pause (`screen.paused`). Les règles sont celles de la capture
  (`ScreenPrivacyPolicy`) : rien n’est suivi dans les « Applications jamais regardées » ni dans une fenêtre de navigation
  privée, et les tracés se masquent tant qu’une telle fenêtre est au premier plan.
- **Page.** `annotate.js` applique à chaque groupe de tracés une transformation (translation et échelle ; rotation et
  étirement pour une flèche entre deux ancres), avec une transition de 90 ms. Les légendes et numéros se déplacent sans
  changer de taille.

- **Sans élément à suivre** (lot A2b) : sur une fenêtre qui n’expose ni élément précis ni zone de défilement (jeu,
  bureau à distance, canevas), les tracés suivent la fenêtre entière, et la première molette, clic ou touche de
  navigation dans cette fenêtre les masque jusqu’à la fin de l’explication, car son contenu a pu bouger
  (`BlindInputWatch`, crochets actifs seulement dans ce cas, aucun contenu lu). Une cellule d’une grille virtualisée
  (Excel, longue page web) qui sort de la vue masque ses tracés au lieu de les retirer. Étude :
  [suivi-de-secours.md](../../docs/etudes/suivi-de-secours.md).
- **Empreinte du contenu** (option B, réglage « Relire la zone après un défilement », désactivé par défaut) : à
  l’attache, la petite zone autour d’une ancre aveugle (l’ancre et 24 pixels autour, au moins 64 pixels de côté) est
  copiée une fois et réduite aussitôt en empreinte (`ContentFingerprint` : luminance moyenne et sens de 512 écarts entre
  cases voisines sur une grille de 17 × 17). Après une série d’entrées dans la fenêtre, les tracés sont masqués, puis la
  zone est relue une seule fois, 150 ms après la dernière entrée (`BlindContentCheck`, au plus une relecture toutes les
  500 ms) : les tracés reviennent si l’empreinte est la même, et restent masqués sinon, jusqu’à une nouvelle entrée qui
  retrouverait le contenu du départ. Aucune relecture sans entrée, aucune image gardée (les pixels sont effacés dès
  l’empreinte calculée), rien d’écrit ni d’envoyé. Pas de relecture d’une fenêtre exclue, privée ou en pause (règles de
  la capture), ni d’une zone que touche une autre fenêtre (`ZoneSample.IsClear`) ou un champ de mot de passe (celui qui a le focus ou
  un champ de la fenêtre, quel que soit le réglage de masquage) : les tracés restent alors masqués. Aucune empreinte de
  départ pendant une pause.
  Une zone presque unie n’a pas d’empreinte fiable et garde le comportement de l’option A.

Limites connues : un élément qui change d’écran est masqué au lieu d’être suivi ; dans Excel, la précision dépend de ce
que la feuille expose (cellule ou grille entière), à vérifier sur un vrai classeur.

## Réglage

Préférence `annotations.onScreen` (activée par défaut, nécessite la scène de dessin). Préférence
`annotations.follow` (activée par défaut) : désactivée, les tracés restent là où ils ont été dessinés. La ligne de réglage
« Annoter l’écran pendant les explications » est demandée au fil d’intégration de la bêta.

## Rendu des traits

Les tracés imitent une personne qui dessine à côté de vous, en violet sur un halo graphite :

- **Épaisseur vivante** : chaque trait plein est un contour rempli (`stage.js`, `inkStroke`), plus fin à l’attaque et à
  la levée, avec une pression qui varie doucement. Les irrégularités sont déterministes (graine tirée des points du
  trait) : la même explication se dessine toujours de la même façon.
- **Formes** : soulignement légèrement ondulé, plus long après les mots qu’avant, avec une petite levée finale ; boucle
  un peu inclinée, en œuf, qui dépasse son départ et se chevauche au lieu de se refermer net ; flèche à tige courbe,
  plus cintrée au départ, pointe tracée en deux gestes ; surlignage aux bords légèrement ondulés et aux extrémités en
  biseau, comme un feutre ; trait de la note légèrement creusé. La bulle de note reprend les valeurs des réponses
  écrites : Inter puis Segoe UI Variable, 13 px SemiBold, #F5F2FC sur #17161E à 90 %, rayon 8, contour #454050.
- **Vitesse du crayon** : départ lent, accélération en ligne droite, ralenti dans les virages, fin adoucie, sans
  à-coup (images clés Web Animations calculées sur la courbure). Une boucle est découverte en deux morceaux pour que sa
  fin ne se montre pas en avance là où elle croise son départ.
- **Légèreté** : environ un point tous les 1,5 à 5 px du trait, aucun filtre SVG ; le masque du tracé est retiré dès que le
  trait est fini. Le suivi des éléments (lot A2) déplace les groupes comme avant.

## Accessibilité

« Réduire les animations » et la préférence Windows : les tracés apparaissent en fondu, sans animation de tracé.
Contraste élevé : couleurs du système (`Highlight`, `Canvas`, `CanvasText`), y compris pour les traits remplis
(`.a-ink`, `.a-ink-halo`).

## Vérifier sans Windows

```sh
node windows/scripts/drawstage-probe.mjs windows/src/OpenClicky.Windows/Assets/DrawStage <dossier> annotate
```

Joue `samples/annotation-ventes-fr.js` sur un faux tableau de ventes (clair puis sombre) avec une application simulée
qui trouve les ancres, enregistre captures et vidéo, et vérifie le bouton Notes et l’effacement. Le mode `probe` vérifie
en plus que les ancres ne permettent aucune sortie du bac à sable. Le mode `follow` garde une explication, fait défiler
le faux écran et vérifie que chaque tracé reste à sa place sur son élément, se masque et revient. Le mode `traits`
enregistre, sur l’horloge virtuelle, des planches du crayon au travail et la fin des tracés (galerie de traits du dessin,
puis cet exemple en clair, sombre, contraste élevé et sans animation), pour comparer avant et après un changement du rendu.

Sur Windows, `PleyCompanion.exe --pley-smoke-annotation-follow <dossier>` fait suivre de vrais éléments (une fenêtre
WPF, le Bloc-notes, une page locale dans Edge) : défilement, redimensionnement, déplacement, fenêtre devant, réduction,
fermeture, avec le processeur au repos et en mouvement, et des images pour la vidéo de démonstration (job
`annotation-follow` du workflow Windows).
