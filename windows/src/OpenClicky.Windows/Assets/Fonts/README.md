# Polices embarquées

- **Inter 4.1** (Rasmus Andersson et The Inter Project Authors), licence SIL Open Font License 1.1 : [OFL.txt](OFL.txt). Source : https://github.com/rsms/inter, version 4.1.
- Fichiers `Inter-Regular`, `Inter-Italic`, `Inter-Medium`, `Inter-SemiBold` et `Inter-Bold`, réduits aux caractères latins (latin de base, Latin-1, Latin étendu A, ponctuation, flèches, symboles courants) avec `pyftsubset` de fontTools, pour peser environ 90 Ko chacun au lieu de 410 Ko. Le nom de la police est inchangé, ce que la licence permet (pas de nom réservé).
- Elles sont compilées comme ressources WPF (`Theme/PleyFonts.cs`) et ne sont pas installées dans Windows.
