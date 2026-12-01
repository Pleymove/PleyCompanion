# Calculatrice du launcher

La calculatrice répond directement dans Alt + Espace : on tape un calcul ou une conversion, le résultat apparaît en tête des résultats, et Entrée le copie. Tout est local et instantané.

## Ce qu’on peut taper

| Exemple | Résultat |
|---|---|
| `2 * (3,5 + 4)` | 15 |
| `1 234,5 × 2` | 2 469 |
| `10 / 4` | 2,5 |
| `2^10`, `2**10` | 1 024 |
| `200 + 10 %` | 220 |
| `200 - 10 %` | 180 |
| `10 % de 200`, `20% of 150` | 20, 30 |
| `5!`, `3²`, `√16` | 120, 9, 4 |
| `17 mod 5` | 2 |
| `racine(2)`, `arrondi(2,345; 2)` | 1,41421356237, 2,35 |
| `sin(30°)`, `cos(pi)` | 0,5, -1 |
| `5 km en miles` | 3,10686 mi |
| `100 °C en °F` | 212 °F |
| `3,5 Go en Mo` | 3 500 Mo |
| `1,5 h en min` | 90 min |
| `100 km/h en m/s` | 27,7778 m/s |

- **Nombres** : virgule ou point décimal (`3,5` ou `3.5`), espaces entre les milliers (`1 000 000`), notation scientifique (`1,5e-3`).
- **Opérateurs** : `+ - * × · / ÷ ^ **`, parenthèses, multiplication implicite devant une parenthèse (`2(3 + 4)`), `x` entre deux nombres, `mod`, `!`, `²`, `³`, `√`, `%`.
- **Pourcentages** : `a + b %` et `a - b %` appliquent le pourcentage à `a`, `a * b %` en prend la part, `b % de a` aussi.
- **Fonctions** (français ou anglais) : `racine`/`sqrt`, `cbrt`, `abs`, `arrondi`/`round` (avec un nombre de décimales facultatif), `plancher`/`floor`, `plafond`/`ceil`, `tronque`/`trunc`, `ln`, `log`, `log2`, `exp`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `min`, `max`, `somme`/`sum`, `moyenne`/`avg`. Les arguments sont séparés par `;` ou par `, ` (virgule suivie d’un espace). La trigonométrie est en radians, `30°` donne des degrés.
- **Constantes** : `pi`, `π`, `e`.
- **Conversions** : `<valeur> <unité> en|in|to|vers|->|→ <unité>`. Longueur, masse, volume, surface, durée, vitesse, données, température, énergie et angle. Les unités s’écrivent en symbole (`km`, `Go`, `°C`), en français ou en anglais, au singulier ou au pluriel, avec ou sans accents (`kilomètres`, `pieds`, `mètres carrés`). `Ko`, `Mo`, `Go` valent 1 000, 1 000 000… ; `Kio`, `Mio`, `Gio` valent 1 024, 1 048 576…
- `calc 2 + 2` ou `= 2 + 2` montre seulement la calculatrice.

Un nombre seul (`2024`), un mot (`notepad`), une erreur (`1/0`, `racine(-1)`) ou une unité inconnue ne donnent aucune ligne : la calculatrice ne gêne jamais la recherche d’applications.

## Copier

| Touche | Copie | Exemple |
|---|---|---|
| Entrée | le résultat en notation française, sans espaces, avec l’unité | `1234,5`, `3,10686 mi` |
| Ctrl + Entrée | le nombre seul avec un point décimal | `1234.5` |
| Ctrl + Maj + C | le calcul complet | `5 km = 3,10686 mi` |

Le titre de la ligne sépare les milliers par une espace fine (`1 234,5`) ; la copie n’en a pas, pour se coller comme un nombre dans Excel ou LibreOffice en français. Le volet d’aperçu (Ctrl + Y) affiche le calcul et les deux écritures du résultat. Un résultat ne dure que le temps de la saisie : il n’entre jamais dans les favoris, les éléments fréquents, les alias ni les raccourcis.

## Précision

Les calculs se font en double précision. Le résultat est arrondi à 12 chiffres significatifs (ce qui écrit `0,1 + 0,2 = 0,3`), une conversion à 6 chiffres significatifs, sauf si son résultat exact est court (`123456789 m en km` donne `123456,789 km`). La partie entière n’est jamais arrondie. Au-delà de 10^15 ou en dessous de 10^-9, le résultat s’écrit avec un exposant (`1,5E+20`). L’écriture ne dépend jamais de la langue de Windows.

## Sécurité et performances

- Analyseur écrit à la main sur une grammaire fixe (`Core/Calculation/CalculatorEngine.cs`) : aucun moteur de script, aucune compilation dynamique, aucun `DataTable.Compute`, aucun processus, aucun accès réseau ni fichier. Les fonctions sont une liste fermée d’appels `System.Math`. Un mot inconnu arrête l’analyse.
- Entrée limitée à 200 caractères et à 32 niveaux de parenthèses ou de fonctions, factorielle limitée à 170 : une évaluation reste de l’ordre de la microseconde et peut tourner à chaque frappe sur le fil d’interface.
- Pas de conversion de devises : elle demanderait un service réseau.

## Fichiers

- `windows/src/OpenClicky.Core/Calculation/` : moteur (`CalculatorEngine`), fonctions, unités, écriture des nombres, fournisseur du launcher (`CalculatorLauncherProvider`, id `calculator`).
- `windows/tests/OpenClicky.Core.Tests/Calculation/` : tests xUnit.
- Intégration : `providers.Register(new Calculation.CalculatorLauncherProvider());` dans `AppComposition.cs`. Enregistré sous `LauncherProviderIds.Calculator`, il remplace la ligne de calculatrice intégrée du launcher.
