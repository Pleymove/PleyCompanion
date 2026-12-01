# Menu d’actions du lanceur (Ctrl + K)

Tout ce qu’on peut faire avec un résultat d’Alt + Espace, au clavier comme à la souris, sans ouvrir de fenêtre de gestion. Le menu est commun à tous les résultats : applications, fichiers, calculs, commandes, notes, liens rapides, extraits et les modules à venir.

## Utilisation

| Touche | Action |
|---|---|
| `Ctrl + K` | Ouvrir ou fermer le menu d’actions du résultat sélectionné |
| `↵` (Entrée) | Action principale (ouvrir, insérer, copier le résultat…) |
| `Ctrl + ↵` | Action secondaire, comme avant : copier (notes, extraits, liens rapides), afficher l’emplacement (fichiers) |
| `Ctrl + E` | Modifier l’élément |
| `Ctrl + D` | Ajouter aux favoris ou les retirer |
| `Ctrl + P` | Épingler une note au premier plan, ou ne plus l’épingler (comme `Ctrl + P` dans la note) |
| `Ctrl + Maj + C` | Seconde copie quand `Ctrl + ↵` fait déjà autre chose (chemin d’un fichier) |
| `Ctrl + Maj + Suppr` | Supprimer, toujours après confirmation |
| `Échap` | Fermer la confirmation, puis le menu, puis le mode fichiers, puis le lanceur |

Dans le menu : flèches pour choisir, Entrée pour lancer, et le champ « Rechercher une action… » filtre la liste (accents et majuscules ignorés). Chaque ligne affiche son raccourci.

À la souris : clic droit sur un résultat, ou bouton « Actions · Ctrl + K » en bas à droite, puis clic sur l’action. La confirmation a ses deux boutons « Annuler » et « Supprimer ».

| Module | Actions |
|---|---|
| Notes | Ouvrir, copier le texte, modifier (ouvre la note), épingler ou non au premier plan, mettre à la corbeille. Dans « corbeille » : restaurer et ouvrir, restaurer sans ouvrir, copier le texte |
| Liens rapides | Ouvrir, copier l’adresse (`Ctrl + ↵`, auparavant « Modifier »), modifier (`Ctrl + E`), favoris, supprimer |
| Extraits | Insérer, copier, modifier, favoris, supprimer |
| Fichiers | Ouvrir, afficher l’emplacement, copier le chemin |
| Applications, calculs, commandes | Leur action habituelle |

## Protections

- Toute action destructive passe par une confirmation, que la demande vienne du raccourci, du menu ou de la souris. Le lanceur l’impose même si un module oublie de la demander.
- Une Entrée arrivée moins de 350 ms après l’apparition de la question, ou répétée par une touche maintenue, est ignorée : un double appui ne supprime rien.
- `Ctrl + Maj + Suppr` n’est jamais pris pour une suppression quand du texte est sélectionné dans le champ de recherche ou de filtre. Aucune touche d’édition de texte n’est utilisée (`Suppr`, `Ctrl + Suppr`, `Maj + Suppr`, `Ctrl + C`, `Ctrl + A` restent au champ). Les raccourcis n’existent que dans le lanceur : rien n’est intercepté dans les autres applications ni dans les notes.
- Une note supprimée va dans la corbeille pendant 30 jours. Un lien rapide ou un extrait supprimé l’est définitivement, ce que la question dit.

## Pour les modules (développeurs)

Le contrat est dans `Core/Launcher/LauncherProviders.cs` : un `LauncherItem` garde `Primary` (Entrée) et `Secondary` (Ctrl + Entrée), et ajoute ses autres actions dans `Actions`. Chaque `LauncherAction` peut porter `Shortcut` (une valeur de `LauncherShortcut`, liste fixée par le lanceur), `Glyph`, `IsDestructive`, `Confirm` et `Done` (phrase affichée après une action qui garde le lanceur ouvert). `LauncherInvocation.CopyText` copie dans le presse-papiers sans dépendance supplémentaire.

`Core/Launcher/LauncherActions.cs` construit le menu (ordre, raccourcis, doublons écartés, destructives en dernier et toujours confirmées), traduit les touches et filtre. Un module ne dessine jamais son propre menu et ne lie jamais ses propres touches.

## Vérifications

- Tests Core : `LauncherActionsTests` et les tests launcher de Notes, Liens rapides et Extraits.
- Sonde Windows `--pley-smoke-launcher-actions <dossier>` (étape « Check the launcher's action menu with real keys and clicks », artefact `windows-x64-launcher-actions`) : vraies touches et vrais clics par SendInput sur un lanceur au premier plan, magasins jetables, captures du menu et de la confirmation à 100, 125, 150 et 200 %.
