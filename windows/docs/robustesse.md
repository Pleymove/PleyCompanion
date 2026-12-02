# Robustesse, mesures et diagnostic (missions 9 et 10, 0.14)

Ce dossier dit ce qui est mesuré automatiquement à chaque run Windows, ce que montre la page de diagnostic, et ce qui demande un vrai PC. Les chiffres réels du dernier run sont dans l’artefact `windows-x64-robustness` (`measurements.json` et `results.txt`) et dans le résumé du job `windows-robustness`.

## Page de diagnostic

Ouverture : menu de l’icône de notification › **Diagnostic…**, commande « Ouvrir le diagnostic » du lanceur, ou `PleyCompanion.exe --pley-diagnostics` (la première instance l’ouvre).

Elle affiche, sur ce PC uniquement :

- **Versions** : PleyCompanion, .NET, Windows, architecture, WebView2, nombre de processeurs, état des mises à jour.
- **Modèles vocaux locaux** : installé, incomplet ou absent, avec la taille sur le disque.
- **Raccourcis** : lanceur (enregistré ou erreur Windows) et touche de dictée.
- **Processus actifs** : mémoire, processeur, fils, handles, objets GDI et USER, blocages du fil d’interface, processus auxiliaires (voix et dictée Sherpa, Pocket TTS, WebView2).
- **Données locales** : taille des modèles, des journaux et du reste.
- **Erreurs récentes** : lignes d’erreur, d’échec, de blocage et d’exception d’`app.log`, regroupées (×N), sans pile d’appels.

« Copier le rapport anonymisé » et « Exporter… » ne donnent que la version anonymisée (`DiagnosticExport`, dans Core) : clés et jetons, e-mails, adresses IP, URL non publiques, nom d’utilisateur, nom du PC, chemins personnels et textes cités de plus de 24 caractères (dictées, contenus d’écran) sont remplacés. Si un reste de donnée personnelle est détecté après anonymisation, l’export est refusé et rien n’est copié. Aucune donnée n’est envoyée : il n’y a pas de télémétrie.

## Mesuré automatiquement (job `windows-robustness`)

Runner GitHub `windows-2025`, profil neuf, application publiée en `win-x64` autonome.

| Cas | Comment | Limite qui fait échouer le run |
|---|---|---|
| Premier démarrage | lancement jusqu’à « launch: ready » dans `app.log` | 20 s |
| Démarrage après un crash | idem, après `Stop-Process -Force` | 10 s |
| Repos | 30 s après 15 s de stabilisation, échantillon par seconde | processeur moyen < 1 %, mémoire privée + 10 Mo, handles + 50, GDI et USER + 10 |
| Fuites de fenêtres | page de diagnostic ouverte et fermée 40 fois, compteurs après GC tous les 4 cycles, 2 premiers points ignorés | croissance GDI ≤ 40, USER ≤ 40, handles ≤ 150, mémoire gérée ≤ 15 Mo |
| Lanceur | 5 000 et 20 000 lignes réparties sur 5 fournisseurs, 8 requêtes types, recherche puis classement | p95 ≤ 40 ms (5 000) et ≤ 150 ms (20 000) |
| Presse-papiers | 3 000 copies (1 000 gardées, la limite), puis « pp » et des mots | ajout p95 ≤ 5 ms, recherche p95 ≤ 30 ms |
| Instances multiples | deuxième lancement avec `--pley-diagnostics` | se termine (code 0), un seul processus, la page s’ouvre dans la première instance |
| Explorateur redémarré | `explorer.exe` tué puis relancé | l’application reste active et répond (WM_NULL en moins de 5 s) |
| Changement de résolution | 1280 × 720 puis retour, si l’écran virtuel l’accepte | active, réactive, aucune erreur journalisée |
| Crash | processus tué | aucun processus PleyCompanion restant, fichiers JSON du profil lisibles, redémarrage avec le verrou d’instance abandonné |
| Processus vocal | auxiliaire Parakeet lancé puis canal fermé | il se termine (code 0) |
| Export de diagnostic | journal semé d’une clé, d’un e-mail, d’une adresse privée, d’une dictée, du nom d’utilisateur, du PC et du profil | aucune de ces valeurs dans l’export texte ni JSON |

Le cas « Explorateur » et le cas « résolution » se déclarent eux-mêmes non applicables si le runner ne les permet pas, au lieu de passer en silence.

Tests xUnit associés (sans Windows) : `windows/tests/OpenClicky.Core.Tests/Diagnostics/` (anonymisation, résumé du journal, rapport, tendances de ressources, bancs du lanceur et du presse-papiers).

## Comportements existants vérifiés dans le code

- **Instance unique** : mutex de session et canal nommé (`Platform/SingleInstance.cs`) ; un verrou abandonné après un crash est repris.
- **Veille** : `SystemEvents.PowerModeChanged` (reprise) prévient le compagnon (`AppComposition.OnPowerModeChanged`).
- **Verrouillage** : à la reprise de session, le lanceur réenregistre son raccourci (`LauncherWindow.OnSessionSwitch`).
- **Raccourci indisponible** : nouvel essai planifié, puis notification après 30 s (`ShortcutRetrySchedule`) ; la sonde du lanceur vérifie déjà le conflit (erreur 1409).
- **Écrans** : `SystemEvents.DisplaySettingsChanged` (`Platform/Screens.cs`) recalcule les écrans.
- **Mémoire faible** : signal Windows lu toutes les 30 s, les modèles locaux rendent leur mémoire.
- **Processus vocaux** : les auxiliaires Sherpa s’arrêtent quand leur entrée se ferme ou après 180 s d’inactivité ; Pocket TTS gardé prêt est dans un job Windows « tuer à la fermeture ».
- **Crash** : exceptions non gérées journalisées, l’application continue (`Program.InstallExceptionHandlers`).

## À vérifier sur un vrai PC (pas automatisable sur un runner)

Ces cas demandent du matériel réel ou une session interactive que GitHub ne fournit pas. Chaque ligne dit quoi faire et ce qu’on doit observer ; noter le résultat dans la PR.

1. **Deux écrans avec des échelles différentes** (par exemple 100 % et 150 %) : ouvrir Alt + Espace, l’encoche et le curseur sur chaque écran. Ils apparaissent nets, à la bonne taille, sur l’écran de la souris.
2. **Débrancher puis rebrancher un écran** pendant que l’application tourne : aucune fenêtre ne reste hors écran ; le lanceur s’ouvre sur un écran visible.
3. **Changer la résolution ou l’échelle** dans Paramètres › Affichage : le curseur et les annotations restent alignés.
4. **Barre des tâches sur un autre écran ou sur un autre bord** : l’encoche et les bulles ne la recouvrent pas.
5. **Veille puis réveil** (menu Démarrer › Mettre en veille) : la dictée et Alt + Espace marchent dans la minute qui suit, sans redémarrer l’application.
6. **Verrouiller (Win + L) puis déverrouiller** : Alt + Espace marche aussitôt.
7. **Brancher ou débrancher un casque ou un micro** pendant et entre deux dictées : la dictée suivante utilise le périphérique par défaut, sans erreur affichée.
8. **Couper le Wi-Fi** pendant une question à Claude : message d’erreur clair en français ; la dictée locale continue de marcher ; la question suivante marche quand le réseau revient.
9. **Redémarrer l’Explorateur** (Gestionnaire des tâches › Explorateur Windows › Redémarrer) : l’icône de notification revient si elle était affichée.
10. **Plusieurs heures d’utilisation** : ouvrir la page de diagnostic le matin puis le soir ; mémoire, handles et objets GDI/USER doivent rester du même ordre.
11. **Après un plantage** (fin de tâche dans le Gestionnaire des tâches) : relancer ; réglages, notes, presse-papiers et modèles sont intacts.
12. **Deux lancements rapides** (double-clic deux fois sur le raccourci) : une seule icône, une seule instance.

## Pistes non traitées

- Mesure pendant une conversation, un dessin et un export vidéo : ces chemins demandent un fournisseur IA, des modèles vocaux téléchargés et WebView2 actifs ; les jobs `pocket-french-probe` et `drawstage-video` mesurent déjà la voix et la vidéo séparément. Les combiner avec un échantillonnage de ressources est la prochaine étape.
- Plusieurs notes ouvertes : la sonde de Pley Notes (`--pley-smoke-notes`) peut recevoir le même échantillonnage de compteurs.
- Les budgets du tableau sont volontairement larges pour un runner partagé ; ils serviront de référence pour les resserrer après quelques runs.
