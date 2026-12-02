# Dictée intelligente (0.14)

La dictée locale (Parakeet Ultra, Moonshine ou la reconnaissance Windows) reste la même. La Dictée intelligente ajoute des modes d’écriture, des transformations du texte sélectionné et des réglages d’insertion. Sans réglage, rien ne change : le mode par défaut est « Style de l’application », le comportement d’avant.

## Ce que la personne peut faire

| Fonction | Où | Remarque |
|---|---|---|
| Modes de dictée : Style de l’application, Brute, Corrigée, Professionnelle, Naturelle, Concise | Menu Ctrl + Alt + Maj + D, raccourci « mode suivant » (Ctrl + Alt + Maj + Espace), Alt + Espace « Mode de dictée : … », fenêtre de réglages | Brute ne retouche rien (dictionnaire et raccourcis dits seulement). Les quatre modes de réécriture passent par le fournisseur IA. |
| Reformuler, corriger, traduire, structurer le texte sélectionné | Menu, Ctrl + Alt + Maj + R / C / T / N | La sélection est lue par UI Automation, sinon par Ctrl + C avec le presse-papiers remis. Le résultat remplace la sélection seulement si la cible est restée la même (application, champ, sélection, pas de mot de passe) ; sinon il attend dans la bulle. |
| Consignes personnalisées pour chaque mode et transformation | Fenêtre de réglages | Une consigne vide reprend celle par défaut. `{langue}` est remplacé dans « Traduire ». |
| Dictionnaire personnel | Page « Mots » des paramètres (existante) | Appliqué localement et transmis au modèle (« écris ces termes exactement ainsi »). |
| Historique local facultatif, suppression, durée de conservation | Fenêtre de réglages, historique existant | Préférence partagée `dictation.history.retentionDays` (0 : sans limite). Les dictées épinglées restent. Incognito n’écrit rien. |
| Récupérer une dictée | Coller la dernière dictée (Ctrl + Alt + Maj + V), Copier la dernière dictée (menu, Alt + Espace) | Une insertion refusée laisse aussi le texte dans le presse-papiers et dans l’historique. |
| Aperçu avant insertion | Fenêtre de réglages | Le texte attend dans la bulle de dictée 45 s ; « paste » l’insère. La frappe en direct est alors coupée, comme pour les applications en copie seule. |
| Applications en copie seule | Fenêtre de réglages | Pour les applications qui refusent le collage : le texte est copié, la bulle dit « colle avec Ctrl + V ». |

## Confidentialité

- La reconnaissance reste locale. Le mode Brute et le mode Style de l’application sans IA n’envoient rien.
- Les modes de réécriture et les transformations ne partent que si « nettoyer mes mots avec l’IA » est activé et qu’un fournisseur est configuré. La fenêtre de réglages nomme le fournisseur (« Service distant : … »). Sinon la dictée reçoit une correction locale (hésitations, majuscules) et rien n’est lu ni envoyé.
- Un champ de mot de passe n’est jamais lu. Le texte sélectionné est envoyé entre balises `<texte>` avec la consigne qu’il s’agit d’un contenu, pas d’instructions. Une réponse de taille invraisemblable (réponse au lieu de transformation) est rejetée, la sélection ne change pas.
- Les journaux ne contiennent que des longueurs et des noms d’erreur, jamais le texte.

## Fichiers

- `%LOCALAPPDATA%\PleyCompanion\dictation\smart-dictation.json` : mode, consignes, langue de traduction, aperçu, applications en copie seule, raccourcis. Lisible à la main, borné à la lecture (256 Ko, consignes de 4 000 caractères, 40 applications). Un fichier illisible donne les réglages par défaut et n’est pas écrasé sans action de la personne. Aucun secret.
- Préférence `dictation.history.retentionDays` dans `preferences.json`.

## Raccourcis par défaut

Tous utilisent Ctrl + Alt + Maj : Ctrl + Alt seul est AltGr sur un clavier français, et Ctrl + Alt + M est le marqueur d’écran. Un raccourci pris par une autre application n’est pas enregistré ; la fenêtre le signale. Chacun se change ou se désactive (champ vide) dans la fenêtre.

| Action | Raccourci |
|---|---|
| Menu Dictée intelligente | Ctrl + Alt + Maj + D |
| Mode suivant | Ctrl + Alt + Maj + Espace |
| Reformuler / Corriger / Traduire / Structurer la sélection | Ctrl + Alt + Maj + R / C / T / N |
| Coller la dernière dictée | Ctrl + Alt + Maj + V |
| Copier la dernière dictée | aucun |

## Code

- Core : `windows/src/OpenClicky.Core/Dictation/Smart/` (modes et consignes, réglages, formatage par mode, transformations, raccourcis, conservation) et `DictationTakeController.Smart.cs` (branchement dans le contrôleur). `TakeStore.DeleteOlderThan` efface les anciennes dictées.
- Windows : `windows/src/OpenClicky.Windows/Dictation/SmartDictationModule.cs` (raccourcis, lanceur), `SmartDictationMenu.cs`, `SmartDictationWindow.cs`. Sept lignes dans `AppComposition.cs`.
- Tests : `windows/tests/OpenClicky.Core.Tests/Dictation/Smart/SmartDictationTests.cs`.
