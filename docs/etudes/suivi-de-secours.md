# Suivi de secours des annotations hors UI Automation

Étude du lot A2b (1er décembre 2026). L’option A recommandée est livrée avec elle (`windows/src/OpenClicky.Windows/Annotations/BlindInputWatch.cs`), ainsi que la correction des listes virtualisées décrite dans l’existant. L’option B, validée par Pierre le 2 décembre 2026, est livrée désactivée par défaut (section 5 bis).

## 1. Objectif

Une annotation gardée à l’écran doit suivre son élément, ou se masquer. Ce document traite le cas d’une application qui n’expose pas l’élément à UI Automation : une partie de jeu, une session de bureau à distance, une image, un PDF dans certaines visionneuses, certains canevas web. Dans ce cas, l’annotation ne doit jamais rester affichée au mauvais endroit en laissant croire qu’elle est précise.

## 2. Existant (lot A2, PR #32)

- `UiaAnchorTracker` garde le plus petit élément UI Automation qui couvre l’ancre. S’il n’y en a pas, il garde la fenêtre entière : c’est une ancre « grossière », traitée par `AnchorFollow.Next`.
- Une ancre grossière suit les déplacements de sa fenêtre et se masque quand la fenêtre change de taille. Si un conteneur qui défile a été trouvé (`ScrollPattern`), elle se masque aussi quand son contenu défile.
- **Le trou** : une fenêtre qui n’expose ni élément ni `ScrollPattern`. Son contenu peut défiler ou changer sans que le suivi le voie, et le tracé reste en place.
- Correction livrée avec cette étude : dans une grille ou une liste virtualisée (Excel, longues pages web, listes WinUI), l’élément d’une cellule sortie de la vue est libéré, ce qui provoque `ElementNotAvailableException`. Tant que la fenêtre existe, les tracés sont désormais **masqués** au lieu d’être retirés. Ils ne sont tenus pour perdus qu’après 20 s sans élément (`UiaAnchorTracker.UnavailableFor`).

## 3. Options étudiées

| Option | Principe | Coût | Confidentialité | Limites |
|---|---|---|---|---|
| A. Masquer par prudence | Une ancre sur une fenêtre sans élément ni défilement connu se masque dès qu’une entrée (molette, touches de défilement, clic glissé) vise cette fenêtre. Elle revient seulement si la fenêtre n’a pas reçu d’entrée depuis. | Faible. Les crochets bas niveau existent déjà (`GuidedStepInputSource` pour les clics, pendant une étape guidée seulement ; `MouseTalkMonitor` ; `GlobalKeyboardMonitor`). Il faut en étendre un à la molette, et seulement pendant qu’une explication est gardée. Le contenu n’est jamais lu. | Aucune donnée lue, seulement le fait qu’une entrée a eu lieu. | Masque parfois à tort, par exemple sur un clic qui ne fait pas défiler. Ne voit pas un contenu qui change seul (vidéo, animation). |
| B. Empreinte locale à la demande | Après une entrée sur la fenêtre, une seule capture locale de la petite zone de l’ancre (quelques dizaines de pixels de côté), réduite en empreinte perceptuelle (dHash sur 64 bits), comparée à l’empreinte prise au dessin. Si l’empreinte diffère, les tracés se masquent. | Une capture WGC d’une petite zone par entrée, au plus 2 par seconde : environ 1 à 3 ms. | L’image ne quitte jamais la mémoire. Seuls 64 bits sont gardés, rien n’est écrit ni envoyé. Applications exclues, navigation privée et pause respectées. | C’est une nouvelle capture, même ponctuelle et locale. Pierre a demandé de ne pas capturer « en continu » : il faut son accord pour une capture déclenchée par les entrées. |
| C. Recherche OCR locale à la demande | Comme B, puis l’OCR Windows sur une bande autour de l’ancienne position pour retrouver le texte annoté et déplacer les tracés. | 30 à 120 ms par recherche, sur le processeur. | Le texte lu reste local et n’est pas journalisé. | Lourd. Ne marche que pour du texte. Risque de recaler les tracés sur un autre texte identique. |
| D. Flux optique continu | Suivre la zone image par image. | Élevé : captures continues. | Contraire à la consigne. | Écarté. |

## 4. Recommandation

1. **Livrer A maintenant.** C’est le comportement honnête par défaut : sans information sur le contenu, une entrée qui peut l’avoir changé masque les tracés. Cela respecte « Ne jamais simuler une précision qui n’existe pas » et « Masquer une annotation lorsque sa cible n’est plus identifiable ».
2. **Proposer B à Pierre comme option**, désactivée par défaut, avec un réglage explicite. Elle permet de faire revenir les tracés quand la zone n’a pas changé (une molette sans effet, par exemple). Elle reste une capture locale ponctuelle, déclenchée par une entrée, jamais continue et jamais envoyée.
3. Ne pas faire C, sauf si les mesures montrent que A et B masquent trop souvent dans les usages réels.

## 5. Spécification (option A, livrée)

Réalisation : tout se passe côté Windows, sans changement du contrat de Core. `UiaAnchorTracker` marque l’ancre comme aveugle (`Entry.Blind` : grand bloc au sens de `AnchorFollow.IsCoarse`, et aucune zone de défilement trouvée). `BlindInputWatch` installe un crochet souris et un crochet clavier bas niveau, seulement tant qu’une ancre aveugle est suivie. Une molette ou un clic gauche dans la fenêtre, ou une touche de navigation (espace, Page préc./suiv., Début, Fin, flèches) quand elle est au premier plan, la marquent comme touchée. Ses ancres aveugles sont alors lues « hors de la vue » jusqu’à la fin de l’explication. La sonde a un cas « fenêtre sans éléments » : déplacement suivi, molette, masquage, fermeture.

Spécification d’origine :

- **Core** : `AnchorHold` gagne `Blind` (vrai quand l’élément gardé est la fenêtre racine et qu’aucune zone de défilement n’a été trouvée). `AnnotationTracking` reçoit les entrées par une nouvelle méthode `InputSeen(nint rootWindow)`. Une ancre `Blind` dont la fenêtre a reçu une entrée passe à l’état `Hidden` et y reste jusqu’à la fin de l’explication. Tests xUnit : entrée sur la bonne fenêtre, sur une autre fenêtre, ancre non aveugle ignorée.
- **Windows** : `UiaAnchorTracker` remplit `Blind`. Un crochet souris bas niveau (sur le modèle de `GuidedStepInputSource`, qui ne capte aujourd’hui que les clics pendant une étape guidée) écoute aussi la molette, et seulement tant qu’une explication est gardée. Les touches de défilement viennent de `GlobalKeyboardMonitor`. Il publie un évènement « entrée sur la fenêtre X », sans coordonnées ni touches. Cet évènement passe par `CompanionManager` (fichier commun du fil d’intégration).
- **Sonde** : `--pley-smoke-annotation-follow` gagne un cas. Une fenêtre WPF peinte sans pairs d’automatisation reçoit une molette, et le tracé doit se masquer.
- **PR** : une seule, après l’intégration de #32.

## 5 bis. Option B (livrée le 2 décembre 2026, désactivée par défaut)

Validée par Pierre le 2 décembre 2026 avec ces conditions : capture locale ponctuelle après une interaction, aucun flux continu, aucune image gardée ni envoyée, exclusions de confidentialité respectées, masquage immédiat si le contenu ne correspond plus.

- **Core** : `ContentFingerprint` (luminance moyenne et sens des écarts entre cases voisines sur une grille de 17 × 17, soit 512 comparaisons, avec une marge contre le bruit du rendu ; une zone presque unie n’est pas fiable) et `BlindContentCheck` (masqué dès l’entrée, relecture une seule fois 150 ms après la dernière entrée, au plus une toutes les 500 ms, jamais sans entrée). L’empreinte est plus fine que les 64 bits prévus, pour qu’un texte défilé d’une seule ligne ne ressemble pas au texte de départ (vérifié par un test xUnit). Tests xUnit dans `ContentFingerprintTests.cs`.
- **Windows** : `ZoneSample` copie la zone par GDI (au plus 128 pixels de côté, `StretchBlt` en demi-teinte), calcule l’empreinte et efface les pixels. `UiaAnchorTracker` prend l’empreinte de départ à l’attache, puis relit après les entrées vues par `BlindInputWatch`, qui note désormais l’heure de la dernière entrée. La zone n’est lue que si aucune autre fenêtre ni aucun champ de mot de passe ne la touche, et jamais pendant une pause ; la scène de dessin et le curseur sont exclus des captures (`WDA_EXCLUDEFROMCAPTURE`) et ne gênent pas.
- **Réglage** : `annotations.fingerprint`, désactivé par défaut, dans Paramètres > Assistant > Dessins.
- **Sonde** : `--pley-smoke-annotation-follow` gagne le cas 1c : une molette qui ne change rien (une relecture, le tracé reste), un contenu décalé puis une molette (le tracé se masque et reste masqué 1,5 s sans aucune relecture), le contenu revenu puis une molette (le tracé revient), la fermeture.
- **Limites** : un contenu qui change seul (vidéo, animation) n’est toujours pas vu ; une animation lancée par un clic et plus longue que 150 ms peut masquer à tort jusqu’à l’entrée suivante ; une fenêtre d’une autre application qui chevauche la zone (même transparente) empêche la relecture.

## 6. Critères d’acceptation

- Sonde Windows : le nouveau cas est masqué en moins de 100 ms. Aucun changement sur les 31 vérifications actuelles.
- Processeur au repos inchangé (0,5 % mesuré sur le runner pour le processus entier).
- À vérifier sur le PC de Pierre : une annotation gardée sur une image dans un visionneur, puis un défilement, doit masquer le tracé.

## 7. Risques et questions ouvertes

- Option B acceptée par Pierre le 2 décembre 2026, désactivée par défaut.
- Un crochet souris de plus, actif seulement pendant une explication gardée, peut ajouter une très petite latence à la molette. Il faut la mesurer.
- Excel : le comportement réel des cellules après défilement (élément libéré ou rectangle mis à jour) n’a pas pu être mesuré, car Excel n’est pas installé sur le runner. Vérification manuelle à faire par Pierre.

## 8. Sources

- Code : `windows/src/OpenClicky.Core/Annotations/AnchorTracking.cs` et `windows/src/OpenClicky.Windows/Annotations/UiaAnchorTracker.cs` (PR #32, commit 2e59d62).
- Mesures : run Actions 46690571504, job `annotation-follow` (1er décembre 2026).
- Documentation Microsoft UI Automation : `ElementNotAvailableException`, `ScrollPattern`, virtualisation (`VirtualizedItemPattern`), lue en connaissance générale ; non revérifiée en ligne pour cette étude.
