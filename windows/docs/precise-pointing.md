# Compréhension de l'écran et guidage précis

> Mission « 0.13.2 · Guidage précis et écran privé », première étape (PR #24). Spécification d'origine : `missions/0.13.2-guidage-precis.md` du projet, issue de l'étude [Compréhension de l'écran](../../docs/etudes/comprehension-ecran.md).

## Principe

Claude voit une capture et donne un point approximatif (souvent à 30 à 150 px de l'élément). PleyCompanion lit lui-même l'écran, sur le PC, et retrouve l'élément que Claude a nommé. Le curseur ne montre **jamais plus de précision que ce qui a été mesuré** :

| Ce qui a trouvé l'élément | Source | Confiance | Ce que montre le curseur |
|---|---|---|---|
| Contrôle UI Automation (nom, rôle, ligne qui le contient) | `Accessibility` | Haute | Cadre autour du contrôle |
| Texte lu par l'OCR Windows | `Ocr` | Haute (texte entier) ou moyenne (un mot du texte) | Cadre autour du contrôle qui contient le texte, sinon autour du texte |
| Bouton de fenêtre, onglet du navigateur | `WindowControl`, `BrowserTab` | Haute | La pointe touche le point (pas de rectangle mesuré) |
| Claude sur la même capture (clic seulement) | `Grounding` | Moyenne | La pointe touche le point |
| Claude, recalé sur le texte qu'il a nommé | `GroundingSnappedToOcr` | Moyenne | Cadre autour du texte |
| Rien n'a confirmé l'estimation | `ModelGuess` | Basse | Zone « je pense que c'est ici », **jamais de clic** |

## Contrat partagé

`windows/src/OpenClicky.Core/ScreenUnderstanding/ScreenElementContracts.cs`, utilisé par la voie « question », la voie temps réel et les annotations contextuelles.

```csharp
IScreenElementSession session = companion.ScreenElements.Begin(capture);   // lance l'OCR et UI Automation, une fois
FoundElement? found = await session.FindAsync(new ElementQuery("Joindre un fichier", Near: estimate, Label: "joindre"));
// found.Target : PointingTarget pour le curseur (pixels écran globaux, précision réelle)
// found.BoundsInScreenshot : rectangle dans la capture, ou null
```

- `ElementQuery(Text, Role, Near, Within, Nth, Label, UserRequest, AllowGrounding, TargetsPicture)`. `Nth` compte à partir de 1 dans l'ordre de lecture. `AllowGrounding` (appel à Claude, payant) est faux par défaut.
- Résultat `null` : rien n'est confirmé et aucune estimation n'a été donnée. Avec une estimation et rien de trouvé : `FoundElement.Estimate`, une zone en confiance basse.
- La chaîne (`ElementLocator`) : bouton de fenêtre ou onglet, puis OCR, puis UI Automation, puis Claude si la requête l'autorise. Ce sont les étapes de la voie temps réel, sorties de `RealtimeVoiceClient` sans changer ses lignes de journal `point_at`.

## Voie « question » (Parakeet, Claude, Estelle)

1. Juste après la capture, PleyCompanion lit les écrans envoyés (deux au plus, celui du curseur d'abord) pendant que Claude écrit. `[POINT:none]` arrête la lecture.
2. Claude écrit `[POINT:x,y:libellé|texte visible:screenN]` : le libellé, dans la langue de la réponse, va dans la bulle ; le texte visible, copié de l'écran, sert à retrouver l'élément. L'ancien format reste lu.
3. Le curseur part tout de suite vers l'estimation, puis se pose sur l'élément trouvé, avec son cadre et sa confiance.
4. Clic : seulement sur un élément confirmé. Sans confirmation locale, Claude est consulté 4 s au plus ; sinon Pley pointe la zone et dit « Je ne suis pas sûr de l'endroit exact, je te laisse cliquer. »
5. Guide pas à pas : quand un rectangle a été mesuré, le clic qui termine l'étape est « sur la cible » s'il tombe dans ce rectangle agrandi de 12 points ; sinon la règle des 120 points reste.

## Confidentialité de l'écran

Avant chaque capture (voie question, voie temps réel, agent), `ScreenPrivacyPolicy.Decide` regarde les fenêtres visibles (celles de PleyCompanion exclues) et les réglages de `preferences.json` :

| Clé | Défaut | Effet |
|---|---|---|
| `screen.paused` | `false` | Aucune capture : la question part sans image et Claude commence par « Je ne regarde pas ton écran en ce moment. » |
| `screen.excludedApps` | 1Password, Bitwarden, KeePass, KeePassXC, Dashlane, LastPass, Proton Pass, Enpass | Au premier plan : aucune capture (« Je ne regarde pas cette application. »). Derrière : toute la fenêtre est peinte en graphite avant l'encodage. |
| `screen.hidePrivateBrowsing` | `true` | Même règle pour Edge InPrivate, Chrome et Brave en navigation privée, Firefox en navigation privée (reconnus au titre de la fenêtre). |
| `screen.maskPasswordFields` | `true` | Les champs de mot de passe (UI Automation `IsPassword`) de la fenêtre au premier plan, et le champ qui a le focus, sont peints en graphite. Recherche limitée à 0,4 s (0,3 s pour le champ actif) ; si UI Automation ne répond pas, la capture part sans ce masque (les champs n'affichent que des points) et le journal le dit. Pas encore de ligne dans les paramètres. |

Les masques sont peints sur l'image native, avant la mise à l'échelle et l'encodage JPEG : rien de non masqué n'est écrit nulle part. La sonde `--pley-smoke-pointing` vérifie sur le bureau du runner le masquage d'une fenêtre déclarée privée et celui d'un vrai champ de mot de passe WPF trouvé par UI Automation (code de sortie 2 ou 3 sinon).

Réglages : section « Écran » de Paramètres › Confidentialité et entrée « Ne pas regarder l'écran » de la zone de notification (intégrées avec la PR #26).

## Moteur de capture (Windows.Graphics.Capture et GDI)

`ScreenCapture` choisit le moteur à chaque écran capturé, selon `screen.captureEngine` dans `preferences.json` (non affiché dans les paramètres, pour le diagnostic) :

| Valeur | Effet |
|---|---|
| `auto` (défaut) | Windows.Graphics.Capture seulement s'il fonctionne **sans la bordure jaune** : Windows doit répondre « Allowed » à la demande d'accès « sans bordure », puis accepter `IsBorderRequired = false` ; sinon GDI. |
| `wgc` | Windows.Graphics.Capture, même avec la bordure (diagnostic). |
| `gdi` | GDI `BitBlt`, comme jusqu'à la 0.13.0. |

- `WgcScreenCapture` : une session par capture, curseur exclu, première image copiée vers le processeur, puis les mêmes masques, la même mise à l'échelle et le même encodage que GDI. Appareil Direct3D matériel, sinon WARP.
- Tout échec (pas d'appareil, session refusée, aucune image en 500 ms, taille inattendue) repasse en GDI pour cet écran, avec une ligne `capture: windows graphics capture failed (…)` dans le journal. Le moteur choisi est écrit une fois : `capture: windows graphics capture (matériel)` ou `capture: gdi, …`.
- La projection 19041 du projet ne contient ni `IsBorderRequired` ni `GraphicsCaptureAccess` : ils sont appelés par leurs interfaces COM, sans changer la cible du projet.
- La sonde `--pley-smoke-pointing` compare les deux moteurs (p50, p95), vérifie qu'une fenêtre `WDA_EXCLUDEFROMCAPTURE` reste absente d'une capture WGC (code 4 sinon) et cherche la bordure jaune sur une capture GDI prise pendant une session WGC, avec et sans bordure (code 5 si `auto` choisirait WGC alors que la bordure reste).

Mesure sur le runner (run [46647747736](https://github.com/Pleymove/PleyCompanion/actions/runs/46647747736)) : la demande d'accès répond « DeniedByUser » ; `IsBorderRequired = false` est accepté, mais la bordure reste (52 % du bord de l'écran en jaune, 0 % sans session). D'où la règle « Allowed » obligatoire : sur le runner, `auto` reste en GDI. WGC coûte 71 ms par écran (p50) contre 16 à 32 ms en GDI ; une fenêtre `WDA_EXCLUDEFROMCAPTURE` reste absente des deux.

## Mesures

### Banc synthétique (tests Core, déterministe, sans écran ni réseau)

`tests/OpenClicky.Core.Tests/ScreenUnderstanding/PointingBenchTests.cs` : cinq écrans (barre de commandes, liste de « Modifier » identiques, icônes nommées et sans nom, bannière de cookies, page de paramètres accentuée), estimation simulée à 30 à 150 px, graine fixe. Le test échoue sous 90 % de points dans l'élément pour les éléments à texte, ou au-dessus de 2 % de confiance haute hors de l'élément.

| Type | Avant (point brut de Claude) | Après | Confiance haute hors de l'élément |
|---|---|---|---|
| Texte | 11 % | 100 % | 0 % |
| Libellé répété | 0 % | 100 % | 0 % |
| Icône (dont 2 sans nom sur 5) | 0 % | 60 % (les icônes nommées) | 0 % |

Ce banc est optimiste : l'OCR y est presque parfait. La mesure qui compte est la suivante.

### Sur un vrai bureau Windows (CI)

`--pley-smoke-pointing <dossier>` affiche sa propre fenêtre de test, prend les rectangles réels dans WPF, puis mesure avec la vraie capture GDI, le vrai OCR Windows et le vrai arbre UI Automation : OCR seul, UI Automation seule, les deux. Il mesure aussi les latences (p50, p95). Rapport dans l'artefact `windows-x64-pointing` et dans le résumé du run.

Première mesure, run [46635459751](https://github.com/Pleymove/PleyCompanion/actions/runs/46635459751) (windows-2025, écran 1024×768, échelle 1, OCR en anglais du runner) :

| Type | Avant (point brut) | OCR seul | UI Automation seule | OCR + UI Automation | Confiance haute hors de l'élément |
|---|---|---|---|---|---|
| Texte (10 éléments × 5) | 2 % | 50 % | 68 % | **100 %** | 0 % |
| Libellé répété (« Modifier » × 4) | 0 % | 0 % | 100 % | **100 %** | 0 % |
| Icône nommée | 0 % | 0 % | 100 % | **100 %** | 0 % |
| Icône sans nom | 0 % | 0 % | 0 % | 0 % (zone, jamais confirmée) | 0 % |

| Latence | p50 | p95 |
|---|---|---|
| Capture GDI | 32 ms | 48 ms |
| OCR | 116 ms | 925 ms (premier passage à froid) |
| UI Automation | 154 ms | 265 ms |
| Recherche dans une lecture faite | 0,1 ms | 0,2 ms |

Constats : l'OCR seul ne lit pas les légendes des boutons WPF gris de la barre d'outils et confond parfois les accents (« Arriére-plan », « Thémes »), ce que la comparaison sans accents absorbe ; « Obtenir de l'aide » est lu « Obtenir de raide ». UI Automation rattrape ces cas. Le premier OCR est lent (chargement du moteur) : la lecture démarre dès la capture, pendant que Claude écrit, ce qui le cache en pratique.

## Reste à faire (suite de la mission)

- Capture Windows.Graphics.Capture (L4) : vérifier sur le PC de Pierre l'absence de bordure jaune et le moteur indiqué dans le journal ; ajouter la régression « 200 captures de la scène de dessin » si WGC devient le moteur par défaut.
- Confidentialité de l'écran, suite (L5) : l'indicateur de l'encoche (fichiers de l'encoche) et une ligne de paramètres pour `screen.maskPasswordFields` (fichiers du fil d'intégration).
- Compteur quotidien des recalages par Claude dans le journal (L8).
