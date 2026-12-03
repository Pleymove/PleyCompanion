# Inventaire des paramètres (Mission 5, 0.14)

Audit demandé par Pierre le 3 décembre 2026 : une application uniquement en français, sans choix de langue, sans réglage hérité d’OpenClicky qui ne sert plus, et chaque réglage conservé vérifié dans le code.

Méthode : pour chaque ligne du catalogue (`Core/Settings/SettingsCatalog.cs`), on a cherché où sa valeur est lue en dehors de la page de paramètres. « Agit » veut dire qu’un code fonctionnel lit la valeur ; « partiel », qu’elle n’agit que dans certains cas ; « sans effet », qu’aucun code ne la lit sous Windows. Les tests `Settings/SettingsVisibilityTests.cs` tiennent les décisions dans la durée.

Décisions : **Conserver**, **Modifier** (texte ou comportement corrigé), **Déplacer**, **Masquer** (visible seulement si l’ancienne valeur est encore choisie), **Supprimer**. La colonne « Où » dit qui s’en charge : cette PR, ou une autre mission de la 0.14.

## Langue

| Réglage | Avant | Décision | Où |
|---|---|---|---|
| Langue de l’assistant (`clicky.language`, shell.json `language`) | 15 langues ; l’anglais ajoutait des voix (Piper Lessac, Sarvam), la ligne « Voix de ce PC » et les boutons « Utiliser » de Moonshine et des modèles anglais, et retirait Estelle | **Supprimer**. `ReplyLanguage.CurrentCode` vaut toujours `fr`. Un profil existant voit `language` réécrit une fois en `fr` (`OpenClickyConfiguration.MigrateToFixedLanguage`), sans toucher aux autres champs ; un fichier illisible n’est jamais écrit | Cette PR |
| Langue de l’interface | Pas de sélecteur : les textes suivaient la langue de l’assistant à quelques endroits (phrase de réponse vide, extrait d’écoute, visite) | **Supprimer** la dépendance : tout passe par le français fixe | Cette PR |
| Langue dictée (`dictation.language`) | « Langue » : détection automatique ou langue fixe, anglais (États-Unis) proposé en premier | **Modifier** : titre « Langue dictée », français proposé en premier et par défaut, noms des langues en français seulement. La transcription et la traduction dans d’autres langues restent | Cette PR |
| Écriture des langues indiennes (`dictation.script`) | Visible seulement avec une langue indienne fixée | **Masquer** (inchangé : la région est toujours « reste du monde ») | — |
| Région (`AppRegion`) | Déjà fixée à « reste du monde » depuis la 0.12 | **Conserver** fixé ; liste des langues indiennes de l’assistant retirée | Cette PR |

## Dictée

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| keyboard.dictationKey | Touche de dictée | Agit | Conserver | — |
| keyboard.tapKeepsListening | Appui court pour continuer l’écoute | Agit | Conserver | — |
| dictation.engine.parakeet | Parakeet, sur ce PC | Agit | Conserver (recommandé) | — |
| dictation.engine.offline | Reconnaissance vocale Windows | Agit | Conserver | — |
| dictation.engine.moonshine | Moonshine, intégré (anglais seulement) | Agit | Conserver ; le choix des moteurs locaux est revu par la Mission 1 (catalogue vocal) | Mission 1 |
| dictation.engine.openclicky | OpenAI, avec votre clé | Agit (clé de l’utilisateur) | Conserver ; l’identifiant interne `openclicky` reste pour la compatibilité | — |
| dictation.engine.sarvam | Sarvam | Agit avec une clé ; affiché seulement s’il est déjà choisi | Masquer (inchangé) | — |
| dictation.engine.assemblyai | AssemblyAI | Sans effet : passait par le serveur d’OpenClicky | Masquer : affiché seulement s’il est encore choisi, avec « ancien service, indisponible » et l’invitation à choisir Parakeet | Cette PR |
| dictation.cleanUp | Corriger mes mots avec l’IA | Agit | Conserver ; la logique de compte qui fixait sa valeur par défaut part avec le compte | Mission 4 |
| dictation.openWords / openWriting | Vos mots / Écriture | Navigation | Conserver | — |
| dictation.input | Entrée audio | Agit | Conserver | — |
| dictation.micTest | Diagnostics vocaux | Agit | Conserver ; doublon partiel du « Test de transcription » de la page Reconnaissance, à fusionner avec le nouveau gestionnaire | Mission 1 |
| dictation.inactivityTimeout | Terminer une dictée silencieuse après | Agit à chaque dictée | Modifier : le texte disait « lancée par appui court » | Cette PR |
| dictation.keepParakeetReady | Garder Parakeet prêt | Agit | Conserver | — |
| keyboard.edit | Modifier le texte sélectionné | Partiel : demande la correction par IA | Modifier : le texte le dit | Cette PR |
| keyboard.cancel | Annuler une dictée | Agit | Conserver | — |
| dictation.pasteLast | Recoller la dernière dictée | Agit | Conserver | — |
| dictation.sounds | Sons | Agit | Conserver | — |
| keyboard.where | Schéma du clavier | Jamais dessiné (aucune ligne du catalogue) | Supprimer le code mort | Cette PR |

## Orbe

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| orb.visible | Afficher l’orbe | Agit | Déplacer : en tête de la page Orbe (il était seul dans « Plus de réglages » de la Dictée) | Cette PR |
| orb.look, orb.theme, orb.size | Style, Thème, Taille | Agit | Conserver | — |
| orb.hidesWhenIdle, orb.restsExpanded, orb.opensBoxWhenPasteUnverified, orb.isDraggable, orb.tooltips | Quand elle apparaît | Agit | Conserver | — |

## Assistant

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| keyboard.talk, keyboard.mouseTalk, keyboard.type, keyboard.handsFree | Raccourcis | Agit | Conserver | — |
| clicky.assistantName | Son nom | Agit | Conserver | — |
| clicky.speechVoice | Voix | Agit | Conserver ; liste figée sur le français. Les voix Gemini s’affichent avec des traits en français | Cette PR (traits) ; Mission 3 (catalogue TTS) |
| clicky.transcriptionProvider | Reconnaissance de l’assistant | Partiel : AssemblyAI sans effet, Moonshine n’entend que l’anglais | Modifier : AssemblyAI et Moonshine ne sont plus proposés, sauf s’ils sont encore choisis | Cette PR |
| clicky.answerSource, clicky.model | Les réponses viennent de, Modèle Claude | Agit / à vérifier | Page Fournisseurs IA | Mission 4 |
| clicky.fastVoice, clicky.realtimeProvider, clicky.fastVoiceNeedsKey | Voix rapide | Agit | Modifier : un ancien jeton OpenClicky ne fait plus apparaître la voix rapide ni le choix OpenAI/Gemini | Cette PR |
| clicky.alwaysListening | Écoute continue | Agit pour la session | Conserver | — |
| clicky.handsFreeInterrupt | « Interrompre Estelle en parlant » | Partiel : voix standard seulement | Modifier : « Interrompre la réponse en parlant », le texte précise la voix standard | Cette PR |
| clicky.handsFreeIdle, clicky.handsFreeEndOfSpeech | Arrêter l’écoute après, Fin de parole | Agit | Conserver | — |
| clicky.answerMode, clicky.conversationHistory | Mode de réponse, Historique | Agit | Conserver | — |
| clicky.pointer, pointerColor, pointerStyle | Curseur | Agit | Conserver | — |
| plugins.teacher, clicky.drawingSource, drawingDetail, pieceMaker, drawingInstructions | Dessins | Agit | Conserver | — |
| drawings.video*, drawings.animationVoice | Vidéos et animations des dessins | Agit | Conserver | — |
| annotations.onScreen, annotations.follow, annotations.fingerprint | Annotations | Agit | Conserver | — |
| clicky.markerShortcut | Entourer l’écran avec | Agit | Modifier : « Ctrl+Alt+Maj+M » au lieu de « Shift » | Cette PR |
| screenRegion.shortcut | Sélectionner une zone avec | Agit | Conserver | — |
| models.ollama, models.lmStudio, models.custom | Vos modèles | Agit | Page Fournisseurs IA | Mission 4 |
| clicky.emailApp, clicky.emailNeverSent | Messagerie | Agit | Conserver | — |
| clicky.drawingScriptFont | Ourdou dans les dessins | Sans usage en français, jamais placé | Supprimer | Cette PR |
| clicky.agentMode | Mode agent | Sans effet : demandait l’agent Node d’OpenClicky ; déjà retiré du menu de la zone de notification | Supprimer (jamais placé) | Mission 4 (compte) |
| clicky.workspace | Espace de travail | Agit pour les actions rapides | Masquer (jamais placé, valeur conservée) | — |

## Mémoire

| Id | Libellé | Effet | Décision |
|---|---|---|---|
| clicky.memory, memory.memories, memory.obsidian, memory.sync | Pley Memory, souvenirs, coffre Obsidian, synchronisation | Agit | Conserver |

## Encoche

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| general.hudPlacement, island.openOnRest, island.restDelay | Emplacement, ouverture au survol, délai | Agit | Conserver | — |
| plugins.* (lecture, système, étagère, presse-papiers, notes, minuteur, agents de code), islandDefault, islandOrder | Composants | Agit | Conserver | — |
| calendar.enabled, weather.*, timer.* | Agenda, météo, minuteur | Agit | Conserver | — |
| appearance.style | Style | Agit | Conserver | — |
| calendar.quickAdd | — | Aucune ligne ne porte cet identifiant | Supprimer du placement | Cette PR |
| appearance.peekDirection | — | Sans effet depuis la 0.13.1 | Supprimer le code mort | Cette PR |
| Agendas (page) | « Les agendas affichés par l’Island » | — | Modifier : « par l’encoche » | Cette PR |

## Clés API et abonnements

| Id | Décision | Où |
|---|---|---|
| account.keys, keysNote, claudeCodePlan, codexPlan, plansNote, usage.sarvam | Page unique « Fournisseurs IA » | Mission 4 |
| account.profile, account.plan, account.usage.backend, account.backendHost, account.backendToken, fenêtre du compte, pied de page du compte | Supprimer : compte OpenClicky, sans effet (`HostedAccountsEnabled` est coupé au démarrage) | Mission 4 |
| Clés des services vocaux (Sarvam, ElevenLabs, Polly, Google Cloud) | Déplacer vers la page des voix | Mission 3 |

## Confidentialité

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| privacy.microphone | Microphone | Agit (état) | Conserver | — |
| calendar.access | « Agenda » | Agit | Modifier : « Accès à l’agenda » (même titre que la tuile de l’encoche) | Cette PR |
| screen.paused, screen.excludedApps, screen.hidePrivateBrowsing, screen.maskPasswordFields | Écran | Agit | Conserver | — |
| launcher.files.enabled, launcher.files.excluded | Recherche de fichiers | Agit | Conserver | — |
| privacy.readNearbyText | Lire le texte proche | Partiel : sert la correction par IA, et les mots lus partent avec elle | Modifier : le texte le dit | Cette PR |
| privacy.pauseBeforeSendingScreen | Pause avant d’envoyer mon écran | Partiel : questions posées avec les touches | Modifier : le texte le dit | Cette PR |
| privacy.myData, privacy.sync | Mes données, Pley Sync | Agit | Conserver | — |
| privacy.clipboardHistory | Historique du presse-papiers | Sans effet : rien n’enregistre ces dictées ; le vrai historique a son propre interrupteur dans sa fenêtre | Supprimer | Cette PR |
| privacy.retryFailedTakes | Garder les dictées échouées | Partiel : moteurs en ligne seulement | Modifier : le texte le dit | Cette PR |
| privacy.deleteTakes | Supprimer toutes les dictées | Agit | Conserver | — |
| privacy.summary | Résumé | Texte | Modifier : lien « documentation » au lieu de « README » | Cette PR |
| privacy.incognito | « Navigation privée » | Agit | Modifier : « Mode incognito », comme dans la barre latérale (et distinct de « Masquer la navigation privée ») | Cette PR |
| privacy.whereHistory, whereSpace, whereKeys | Emplacement des données | Agit (ouvre l’Explorateur) | Modifier : « Clés et réglages » au lieu de « Clés et compte » | Cette PR |
| privacy.memoryOnThisMac | Garder ma mémoire sur ce PC | Sans effet (jamais lu) | Supprimer | Cette PR |

## Général et À propos

| Id | Libellé | Effet | Décision | Où |
|---|---|---|---|---|
| general.openAtLogin, general.trayIcon, general.reduceMotion | Démarrage, zone de notification, animations | Agit | Conserver | — |
| general.appIcon | Icône de l’application | Agit | Modifier : couleurs en français (Crépuscule, Papier) | Cette PR |
| general.appearance | Apparence | Agit | Conserver en recherche ; « Automatique » partout | Cette PR |
| updates.panel, about.autoUpdate, updates.beta | Mises à jour | Agit | Conserver | — |
| general.walkthrough, general.settingsTour | Visites | Agit | Bouton « Relancer la visite guidée » et nouvel accueil | Mission 6 |
| about.app, about.source, about.reportBug | À propos | Agit | Conserver : crédits d’OpenClicky et licence MIT obligatoires | — |

## Textes et références à OpenClicky

Les mentions d’OpenClicky qui restent visibles sont les crédits (À propos, bouton « OpenClicky ↗ », licence). Les références commerciales (compte gratuit, quota, « 10 $ par mois ») vivent dans la fenêtre du compte, qui part avec la Mission 4. Les messages d’erreur visibles encore en anglais ou liés à l’ancien serveur sont traduits dans cette PR ; la liste est dans la description de la PR.
