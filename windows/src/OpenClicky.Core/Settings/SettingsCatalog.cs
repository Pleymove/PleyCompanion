// Ports Dictation/UI/SettingsCatalog.swift and the `*Items()` halves of every Settings*Page.swift:
// every setting as a SettingsItem, in page order, then the search-only ways to your own pages.
// The rows themselves are drawn by the Windows window for each item id. Words that named a Mac
// thing say the Windows thing ("this PC", "the tray", "right Ctrl"); the fn rows, the Emoji guard,
// haptics and the three Mac-only permissions are gone (windows/PORTING.md).

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Plugins;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Settings;

/// <summary>Every setting on every page, built against the live settings so relevance follows them.</summary>
public sealed class SettingsCatalog
{
    private readonly DictationSettings settings;
    private readonly Func<OpenClickyShellSettings> shellSettings;
    private readonly Func<AccountCapabilities> capabilities;

    public SettingsCatalog(DictationSettings settings, Func<OpenClickyShellSettings>? shellSettings = null, Func<AccountCapabilities>? capabilities = null)
    {
        this.settings = settings;
        this.shellSettings = shellSettings ?? (() => OpenClickyConfiguration.Settings);
        this.capabilities = capabilities ?? (() => AccountCapabilities.Current());
    }

    /// <summary>Every row, placed and ordered by <see cref="SettingsLayout"/>, then the search-only ways to your own pages.</summary>
    public IReadOnlyList<SettingsItem> AllItems =>
        [.. SettingsLayout.Arrange(UnplacedItems()), .. YourPagesSearchItems()];

    /// <summary>Every row as its builder makes it, before the layout gives it a page and a place.</summary>
    private IReadOnlyList<SettingsItem> UnplacedItems() =>
    [
        .. DictationItems(), .. KeyboardItems(), .. OrbItems(), .. ClickyItems(), .. ModelsItems(), .. VoiceItems(), .. VoiceModelItems(), .. PluginsItems(), .. IslandItems(),
        .. AccountItems(), .. KeysItems(), .. PrivacyItems(), .. GeneralItems(), .. AboutItems(), .. NavigationItems(),
    ];

    /// <summary>The items that apply now.</summary>
    public IReadOnlyList<SettingsItem> RelevantItems => AllItems.Where(item => item.IsRelevant()).ToList();

    /// <summary>What a settings page shows: its relevant items, without the ones only search finds.</summary>
    public IReadOnlyList<SettingsItem> PageItems(DictationSettingsPage page) =>
        AllItems.Where(item => item.Page == page && item.ShowsOnPage && item.SearchOnlyGroup is null && item.IsRelevant()).ToList();

    /// <summary>The relevant items a (trimmed) query matches; none for an empty query.</summary>
    public IReadOnlyList<SettingsItem> SearchMatches(string query)
    {
        var trimmed = query.Trim();
        return trimmed.Length == 0 ? [] : RelevantItems.Where(item => item.Matches(trimmed)).ToList();
    }

    /// <summary>
    /// The rows that open a page of their own: Your words, How it writes and The orb from Dictation,
    /// Calendars from Island.
    /// </summary>
    public IReadOnlyList<SettingsItem> NavigationItems()
    {
        SettingsItem Item(string id, string title, string detail, string[] keywords, DictationDestination destination) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords, OpensDestination = destination,
        };
        return
        [
            Item("dictation.openWords", SettingsSectionTitles.Display(DictationSection.Words.SidebarTitle()), "Chaque dictée, avec recherche. Essayez la dictée ici.",
                ["history", "takes", "try"], DictationDestination.Of(DictationSection.Words)),
            Item("dictation.openWriting", SettingsSectionTitles.Display(DictationSection.Writing.SidebarTitle()), "Dictionnaire, extraits et styles par application.",
                ["dictionary", "snippets", "styles"], DictationDestination.Of(DictationSection.Writing)),
            Item("dictation.openOrb", "L’orbe", "Style, thème, taille et moment où elle apparaît.",
                ["orb", "pill", "look", "theme", "size"], DictationDestination.Of(DictationSettingsPage.Orb)),
            Item("island.openCalendars", "Agendas", "Les agendas que l’encoche affiche.",
                ["calendar", "calendars", "hide", "show", "account"], DictationDestination.Of(DictationSettingsPage.Calendars)),
        ];
    }

    /// <summary>What lives on Your words and How it writes, findable by search: each a row that opens its page.</summary>
    public IReadOnlyList<SettingsItem> YourPagesSearchItems()
    {
        SettingsItem Item(string id, DictationSection section, string title, string detail, string[] keywords) => new()
        {
            Id = id, Page = DictationSettingsPage.Dictation, Section = section.SidebarTitle(), Title = title, Detail = detail,
            Keywords = keywords, SearchOnlyGroup = section.SidebarTitle(), OpensSection = section, ShowsOnPage = false,
        };
        return
        [
            Item("words.takes", DictationSection.Words, "Vos dictées", "Chaque dictée, avec recherche et filtres.",
                ["history", "takes", "transcript", "past", "record", "recording", "retry", "dictated"]),
            Item("words.tryIt", DictationSection.Words, "Essayer ici", "Une zone où dicter pour voir ce que PleyCompanion écrit.",
                ["test", "practice", "try", "scratch"]),
            Item("writing.dictionary", DictationSection.Writing, "Dictionnaire", "Noms et termes écrits exactement comme vous l’attendez.",
                ["dictionary", "terms", "names", "spelling", "vocabulary", "words", "misheard"]),
            Item("writing.snippets", DictationSection.Writing, "Extraits", "Une courte phrase dite, un texte plus long écrit.",
                ["snippet", "shortcut", "text expansion", "template", "signature", "address", "email"]),
            Item("writing.styles", DictationSection.Writing, "Styles", "Votre ton, application par application : les règles que lit la correction par IA.",
                ["style", "tone", "formal", "casual", "per app", "rules", "apps"]),
        ];
    }

    // MARK: - General (SettingsGeneralPage.swift)

    public IReadOnlyList<SettingsItem> GeneralItems()
    {
        var dictationKeyName = settings.DictationKey.KeycapLabel();
        SettingsItem Item(string id, string title, string detail, string[] keywords) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("general.appearance", "Apparence", "Cette fenêtre, l’orbe et sa zone de transcription suivent ce choix. L’encoche garde son propre style.",
                ["light", "dark", "auto", "match windows", "theme", "mode", "colour", "color"]),
            Item("general.hudPlacement", "Emplacement", "En haut de l’écran, en tiroir sur le bord gauche ou droit, ou masquée jusqu’à l’usage d’un raccourci.",
                ["top", "notch", "island", "hud", "side", "edge", "drawer", "hide", "hidden", "position", "placement", "shortcuts only"]),
            Item("general.trayIcon", "Afficher dans la zone de notification", "Peut rester désactivé : l’encoche est la maison de PleyCompanion.",
                ["tray", "notification area", "system tray", "icon", "taskbar", "menu bar"]),
            Item("general.appIcon", "Icône de l’application", "Sa couleur sur cette fenêtre, la barre des tâches et la zone de notification. Le menu Démarrer garde l’icône d’origine.",
                ["icon", "colour", "color", "taskbar", "tray", "app icon", "signal", "ultraviolet", "sunset", "paper", "aqua", "purple", "blue", "pink", "red"]),
            Item("general.openAtLogin", "Ouvrir à l’ouverture de session", $"Pour que {dictationKeyName} fonctionne toujours.",
                ["startup", "launch", "restart", "login", "log in", "sign in", "boot"]),
            Item("general.walkthrough", "Visite d’accueil", "L’assistant montre depuis l’encoche comment dicter, poser une question et confier une tâche.",
                ["onboarding", "setup", "replay", "tour", "first run"]),
            Item("general.settingsTour", "Visite des paramètres", "Une minute pour découvrir cette fenêtre : l’assistant montre l’essentiel.",
                ["tour", "crash course", "show me around", "help", "guide", "replay", "walkthrough"]),
            Item("general.reduceMotion", "Réduire les animations", "L’orbe, l’îlot et le curseur apparaissent sans animation : le curseur ne vole plus, il s’efface et réapparaît sur la cible.",
                ["animation", "motion", "accessibility", "calm", "réduire", "animations", "mouvement", "accessibilité", "curseur"]),
            Item("updates.panel", "Mises à jour", "Version installée, version disponible, nouveautés, téléchargement et installation.",
                ["mise à jour", "mises à jour", "mettre à jour", "nouvelle version", "version", "nouveautés", "télécharger", "installer",
                 "redémarrer", "update", "updates", "velopack", "github", "release"]),
            Item("about.autoUpdate", "Rechercher automatiquement", "Une fois par jour, en arrière-plan, sans ralentir le démarrage. Une notification discrète annonce chaque nouvelle version.",
                ["mise à jour", "mises à jour", "automatique", "quotidien", "notification", "update", "updates", "automatic", "velopack", "version"]),
            Item("updates.beta", "Recevoir les versions bêta",
                "Les versions de test, avant leur publication stable. Elles peuvent contenir des défauts. En revenant au canal stable, vous gardez la version installée jusqu’à la prochaine version stable.",
                ["bêta", "beta", "canal", "stable", "préversion", "test", "tester", "mise à jour", "mises à jour", "channel", "prerelease", "update"]),
        ];
    }

    // MARK: - Dictation (SettingsDictationPage.swift, the key rows of SettingsKeyboardPage.swift)

    /// <summary>
    /// "Hold to talk anywhere…" plus what a right-hand key changes: the left twin keeps the
    /// companion's jobs, and a key typed while it is held makes the hold a shortcut, not a take.
    /// </summary>
    public static string DictationKeyDetail(DictationHotkey key)
    {
        var rightHandKeyNote = key switch
        {
            DictationHotkey.RightControl => " Les modifications, le mode mains libres et Ctrl deux fois utilisent le Ctrl gauche.",
            DictationHotkey.LeftControl => " Les modifications, le mode mains libres et Ctrl deux fois utilisent le Ctrl droit.",
            DictationHotkey.RightAlt => " Une touche tapée avec Alt droite maintenue (é, €) annule la dictée.",
            DictationHotkey.RightShift => " Une touche tapée avec Maj droite maintenue (une majuscule) annule la dictée.",
            _ => "",
        };
        return "Maintenir pour parler, partout." + rightHandKeyNote;
    }

    public IReadOnlyList<SettingsItem> DictationKeyItems() =>
    [
        new()
        {
            Id = "keyboard.dictationKey",
            Title = "Touche de dictée", Detail = DictationKeyDetail(settings.DictationKey),
            Keywords = ["hotkey", "push to talk", "right control", "right ctrl", "right alt", "altgr", "right shift", "caps lock", "dictate", "shortcut"],
        },
        new()
        {
            Id = "keyboard.tapKeepsListening",
            Title = "Appui court pour continuer l’écoute",
            Detail = "Désactivé : maintenez la touche pendant que vous parlez. Activé : un appui court commence la dictée, le suivant la termine.",
            Keywords = ["tap", "toggle", "hold", "push to talk", "latch", "keep listening"],
        },
    ];

    public IReadOnlyList<SettingsItem> DictationItems()
    {
        var engineItems = DictationEngineChoices.AllCases.Select(choice => new SettingsItem
        {
            Id = $"dictation.engine.{choice.Id()}",
            Title = choice.SettingsTitle(), Detail = choice.SettingsDetail(), Keywords = choice.SearchKeywords(),
            // Sarvam hears Indian languages: offered only where it is already chosen (AppRegion).
            // AssemblyAI ran on OpenClicky's account, which PleyCompanion does not use: shown only while it is still chosen.
            IsRelevant = () => (choice != DictationEngineChoice.Sarvam || settings.Region.OffersIndianOptions() || settings.Engine == DictationEngineChoice.Sarvam)
                && (choice != DictationEngineChoice.AssemblyAI || OpenClickyConfiguration.HostedAccountsEnabled || settings.Engine == DictationEngineChoice.AssemblyAI),
        });
        SettingsItem Item(string id, string title, string detail, string[] keywords, Func<bool>? isRelevant = null) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords,
            IsRelevant = isRelevant ?? (() => true),
        };
        return
        [
            .. DictationKeyItems(),
            .. engineItems,
            Item("dictation.language", "Langue", "Fixe la langue de tous les moteurs, ou la laisse détecter.",
                ["language", "english", "hindi", "tamil", "spanish", "french", "german", "pin", "auto-detect", "detect"]),
            // Only while the words are pinned to an Indian language (or, in India, could be one).
            Item("dictation.script", "Écriture des langues indiennes", "Les mêmes mots, écrits de deux façons.",
                ["script", "roman", "native", "devanagari", "hinglish", "transliteration"],
                () => settings.Language.IsIndian || (settings.Region.OffersIndianOptions() && settings.Language == DictationLanguage.Auto)),
            Item("dictation.cleanUp", "Corriger mes mots avec l’IA", "Ajoute la ponctuation et corrige les nombres.",
                ["polish", "clean up", "cleanup", "clean-up", "ai", "punctuation", "grammar", "model", "offline takes"]),
            Item("dictation.input", "Entrée audio", "Automatique suit le microphone par défaut de Windows. L’assistant écoute aussi par lui.",
                ["microphone", "mic", "device", "input", "headset", "headphones"]),
            Item("dictation.micTest", "Diagnostics vocaux", "Testez le microphone ou la transcription pendant cinq secondes.",
                ["microphone", "mic", "level", "test", "transcription", "diagnostic"]),
            Item("dictation.inactivityTimeout", "Terminer une dictée silencieuse après", "Une dictée lancée par appui court se termine seule après ce silence.",
                ["inactivity", "timeout", "silence", "minutes", "quiet"]),
            // 0.13.0-beta.8: off by default (shell.json "dictationKeepReady"), read on every keeper tick.
            Item("dictation.keepParakeetReady", "Garder Parakeet prêt",
                "Le texte arrive plus vite après une longue pause, mais le modèle garde environ 700 Mo de mémoire.",
                ["parakeet", "prêt", "rapide", "latence", "mémoire", "memory", "keep ready", "warm"]),
            Item("dictation.pasteLast", "Recoller la dernière dictée", "Insère de nouveau votre dernière dictée au curseur.",
                ["paste", "again", "re-insert", "last"]),
            Item("dictation.sounds", "Sons", "Sons au début, à l’arrêt et à la fin d’une dictée.",
                ["sound", "tone", "earcon", "audio", "beep", "mute", "quiet"]),
        ];
    }

    private static IEnumerable<SettingsItem> VoiceModelItems()
    {
        SettingsItem Model(string prefix, VoiceModelInfo model) => new()
        {
            Id = $"voiceModel.{prefix}.{model.Id}",
            Title = model.Name,
            Detail = $"{model.Detail} · {model.Languages}",
            Keywords = [model.Id, "modèles vocaux", "local", "hors ligne", "télécharger",
                prefix == "stt" ? "STT reconnaissance vocale transcription dictée" : "TTS synthèse vocale voix aperçu"],
        };

        // The dynamic catalog (SettingsVoiceCatalogPage): its header with the recommendations, then the built-in models,
        // then every model the public sources add, the test, and the models folder.
        yield return new SettingsItem
        {
            Id = "voiceModel.stt.catalog",
            Title = "Catalogue des modèles",
            Detail = "Mis à jour automatiquement. Les modèles recommandés pour le français, choisis sur des mesures publiées.",
            Keywords = ["catalogue", "actualiser", "recommandés", "nouveaux modèles", "Handy", "STT", "reconnaissance vocale"],
        };
        foreach (var model in VoiceModelCatalog.Recognition) yield return Model("stt", model.Info);
        // The row can explain that a developer build lacks the bundled asset.
        yield return Model("stt", VoiceModelCatalog.Moonshine);
        yield return new SettingsItem
        {
            Id = "voiceModel.stt.browse",
            Title = "Tous les modèles de reconnaissance",
            Detail = "Recherche et filtres dans le catalogue complet, avec le statut réel de chaque modèle sur ce PC.",
            Keywords = ["catalogue", "rechercher", "filtres", "expérimentaux", "Voxtral", "GGUF", "transcribe.cpp", "quantification"],
        };
        yield return new SettingsItem
        {
            Id = "voiceModel.stt.test",
            Title = "Test de transcription",
            Detail = "Enregistrez cinq secondes et lisez le résultat du moteur de dictée sélectionné.",
            Keywords = ["microphone", "diagnostic", "STT"],
        };
        yield return new SettingsItem
        {
            Id = "voiceModel.stt.storage",
            Title = "Dossier des modèles vocaux",
            Detail = "Emplacement, place occupée, ouverture du dossier et déplacement vers un autre disque.",
            Keywords = ["dossier", "stockage", "espace disque", "déplacer", "disque", "emplacement", "taille"],
        };
        yield return new SettingsItem
        {
            Id = "voiceModel.tts.catalog",
            Title = "Catalogue des voix",
            Detail = "Mis à jour automatiquement. Les voix recommandées et leurs mesures publiées.",
            Keywords = ["catalogue", "actualiser", "recommandées", "TTS", "synthèse vocale"],
        };
        foreach (var model in VoiceModelCatalog.Synthesis) yield return Model("tts", model.Info);
    }

    // MARK: - Clicky and Voice (SettingsClickyPage.swift)

    public IReadOnlyList<SettingsItem> ClickyItems()
    {
        SettingsItem Item(string id, string title, string detail, string[] keywords) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("clicky.assistantName", "Son nom", "Le nom de votre assistant, auquel il répond, comme Dyna ou Professeur Pip.",
                ["name", "rename", "call it", "assistant", "persona", "dyna", "nickname"]),
            Item("clicky.answerSource", "Les réponses viennent de", "Automatique utilise d’abord vos clés, puis les abonnements activés, puis vos propres modèles.",
                ["provider", "model", "openai", "anthropic", "claude", "openrouter", "gemini", "groq", "mistral", "grok", "codex", "subscription", "plan", "answers"]),
            Item("clicky.model", "Modèle Claude", "Quand Claude répond : Sonnet est plus rapide, Opus réfléchit davantage.",
                ["model", "claude", "sonnet", "opus", "smarter", "quicker"]),
            Item("clicky.pointerColor", "Couleur du curseur", "La couleur dans laquelle il vole et brille. Violet Pley par défaut avec l’Éclat.",
                ["pointer", "cursor", "colour", "color", "red", "blue", "green", "theme", "curseur", "couleur", "violet", "rouge", "bleu", "vert"]),
            Item("clicky.pointerStyle", "Forme du curseur", "L’Éclat, un triangle, une flèche, un point ou un anneau.",
                ["pointer", "cursor", "shape", "style", "arrow", "dot", "ring", "triangle", "design", "curseur", "forme", "éclat", "eclat", "flèche", "point", "anneau"]),
            Item("clicky.pointer", "Afficher le curseur", "Il vole vers ce dont parle l’assistant.",
                ["pointer", "cursor", "buddy", "orange", "visible", "hide", "always", "while the mouse moves", "after a shake", "shake", "while i talk"]),
            Item("clicky.agentMode", "Mode agent", "L’assistant peut confier du travail à Codex.",
                ["agent", "codex", "tasks", "automation"]),
            Item("clicky.workspace", "Espace de travail", "Où les agents rangent leurs fichiers.",
                ["workspace", "folder", "codex", "files", "directory"]),
        ];
    }

    /// <summary>"Always listening": instant on fast voice, else after the person stops talking.</summary>
    public static string HandsFreeDetail(bool usesRealtime) => usesRealtime
        ? "Mains libres : parlez, sans touche. Instantané avec la voix rapide."
        : "Mains libres : parlez, sans touche. L’assistant répond quand vous vous arrêtez.";

    public const string FastVoiceNeedsKeyDetail = "Les réponses instantanées demandent votre propre clé OpenAI ou Gemini. Sans clé, l’assistant répond avec la voix standard.";

    /// <summary>Models of the person's own (Ollama, LM Studio, any OpenAI-compatible server) and who writes drawings.</summary>
    public IReadOnlyList<SettingsItem> ModelsItems()
    {
        SettingsItem Item(string id, string title, string detail, string[] keywords) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("models.ollama", "Ollama", "Modèles exécutés sur ce PC avec Ollama. Gratuits, privés et hors ligne ; choisissez-en un qui voit les images (gemma3, llava, qwen2.5-vl).",
                ["ollama", "local", "offline", "private", "llama", "gemma", "qwen", "model", "free"]),
            Item("models.lmStudio", "LM Studio", "Modèles exécutés sur ce PC dans LM Studio (démarrez son serveur sur le port 1234).",
                ["lm studio", "lmstudio", "local", "offline", "private", "model", "free"]),
            Item("models.custom", "Votre propre serveur", "Tout service compatible OpenAI : vLLM, llama.cpp, LocalAI, DeepSeek, Together et d’autres, avec une clé si besoin.",
                ["openai compatible", "custom", "server", "endpoint", "vllm", "llama.cpp", "localai", "deepseek", "together", "self-hosted", "api"]),
            Item("clicky.drawingSource", "Dessins réalisés par", "Qui écrit les réponses dessinées à l’écran. Un modèle plus puissant dessine mieux ; les réponses peuvent rester rapides.",
                ["dessin", "dessiner", "schéma", "drawing", "draw", "diagram", "teacher", "3d", "model", "explain", "whiteboard"]),
            Item("clicky.drawingDetail", "Niveau de détail", "Plus de pièces et de détails demandent plus de temps de dessin. Le niveau très détaillé convient à un modèle puissant.",
                ["détail", "détaillé", "dessin", "drawing", "detail", "detailed", "parts", "realistic", "real", "quality", "3d", "simple", "complex"]),
            Item("clicky.pieceMaker", "Pièces 3D réalisées par", "Un objet complexe (un avion, une voiture, un animal) est construit pièce par pièce, et chaque pièce est cliquable.",
                ["pièces", "modèle 3d", "3d", "generator", "pieces", "model", "mesh", "hunyuan", "llama-mesh", "ollama", "lm studio", "gpu", "graphics card", "realistic"]),
            Item("clicky.drawingInstructions", "Vos consignes de dessin", "Ajoutées aux consignes de chaque dessin : un style, un niveau, ce qu’il faut montrer davantage.",
                ["consignes", "style", "dessin", "drawing", "prompt", "instructions", "style", "custom", "realistic", "kids", "colours", "language", "3d", "2d"]),
            Item("clicky.drawingScriptFont", "Ourdou dans les dessins", "La police des mots en ourdou. Noto Nastaliq Urdu est fournie ; une police Nastaliq installée (IndoPak Nastaleeq, Jameel Noori Nastaleeq) peut être utilisée par son nom.",
                ["urdu", "font", "nastaliq", "nastaleeq", "arabic", "script", "indopak", "jameel", "noori", "drawing", "language"]),
            Item(OpenClicky.Core.Plugins.DrawStage.DrawingVideoRate.PreferenceKey, "Vidéos des dessins",
                "Images par seconde des vidéos enregistrées. 60 est plus fluide, mais l’enregistrement prend deux fois plus de temps et le fichier est environ deux fois plus lourd.",
                ["vidéo", "images par seconde", "fps", "fluide", "60", "30", "dessin", "enregistrer", "video", "frame rate", "smooth", "export"]),
            Item(OpenClicky.Core.Plugins.DrawStage.DrawingVideoQuality.ResolutionKey, "Résolution des vidéos",
                "Hauteur maximale des vidéos enregistrées. Une résolution plus haute donne un fichier plus lourd et un enregistrement plus long.",
                ["résolution", "vidéo", "qualité", "720p", "1080p", "1440p", "dessin", "resolution", "quality", "video"]),
            Item(OpenClicky.Core.Plugins.DrawStage.DrawingVideoQuality.VideoVoiceKey, "Voix dans la vidéo",
                "La vidéo enregistrée d’un dessin contient la voix qui l’explique.",
                ["voix", "narration", "vidéo", "son", "audio", "dessin", "voice", "narration"]),
            Item(OpenClicky.Core.Plugins.DrawStage.DrawingVideoQuality.AnimationVoiceKey, "Voix dans l’animation",
                "L’animation HTML exportée contient la voix ; on peut toujours la couper pendant la lecture.",
                ["voix", "narration", "animation", "html", "export", "son", "audio", "voice"]),
            Item("annotations.onScreen", "Annoter l’écran pendant les explications",
                "Quand l’assistant explique ce qui est à l’écran, il entoure et souligne les éléments au moment où il en parle. Nécessite les réponses dessinées.",
                ["annoter", "annotations", "entourer", "souligner", "voix", "explication", "annotate", "highlight", "screen", "dessin"]),
            Item(OpenClicky.Core.Annotations.AnnotationIntent.FollowPreferenceKey, "Les annotations suivent les éléments",
                "Une annotation reste accrochée à son élément quand la fenêtre défile ou se déplace, et disparaît quand l’élément n’est plus identifiable. Utilise l’Automatisation de l’interface Windows, sur ce PC.",
                ["annotations", "suivre", "défilement", "accrocher", "élément", "follow", "scroll", "anchor", "track"]),
            Item(OpenClicky.Core.Annotations.AnnotationIntent.FingerprintPreferenceKey, "Relire la zone après un défilement",
                "Dans une fenêtre que Windows ne décrit pas (jeu, bureau à distance, image), une annotation se masque après un défilement ou un clic. Avec ce réglage, la petite zone de l’annotation est relue une fois sur ce PC, et l’annotation revient si rien n’a changé. Aucune image n’est gardée ni envoyée.",
                ["annotations", "empreinte", "relire", "défilement", "jeu", "bureau à distance", "image", "fingerprint", "scroll", "remote"]),
            Item("clicky.markerShortcut", "Entourer l’écran avec", "Touches pour entourer une partie de l’écran et poser une question dessus, quand les réponses dessinées sont activées. Word utilise Ctrl+Alt+M pour les commentaires.",
                ["entourer", "marquer", "raccourci", "marker", "mark", "circle", "highlight", "shortcut", "hotkey", "keys", "ctrl+alt+m", "screen", "ask about"]),
            Item(OpenClicky.Core.ScreenRegion.RegionShortcut.PreferenceKey, "Sélectionner une zone avec", "Touches pour sélectionner une partie de l’écran puis l’expliquer, en lire le texte (OCR sur ce PC), le copier, le traduire, le résumer, en faire une note ou l’enregistrer. Chaque action peut aussi recevoir son propre raccourci depuis le lanceur (Ctrl + K › Attribuer un raccourci global).",
                ["zone", "sélection", "sélectionner", "capture", "ocr", "texte", "traduire", "résumer", "raccourci", "région", "region", "screenshot", "alt+maj+s", "écran"]),
        ];
    }

    public IReadOnlyList<SettingsItem> VoiceItems()
    {
        var usesRealtime = capabilities().UsesRealtime;
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
        };
        List<SettingsItem> items =
        [
            Item("clicky.language", "Language", "Langue", "L’assistant parle et écoute dans cette langue.",
                ["language", "english", "hindi", "tamil", "spanish", "french", "speak", "reply", "listen"]),
            Item("clicky.transcriptionProvider", "Voice", "Reconnaissance de l’assistant",
                "Choisissez le moteur utilisé avec Ctrl + Windows en mode vocal standard.",
                ["voice", "speech", "transcription", "microphone", "parakeet", "local", "french", "français"]),
            Item("clicky.speechVoice", "Voice", "Voix", "Qui lit les réponses : une voix en ligne, ou la voix de ce PC, gratuite et hors ligne.",
                ["voice", "speech", "tts", "text to speech", "elevenlabs", "eleven labs", "kokoro", "offline", "on device",
                 "pc voice", "windows voice", "narrator", "credits", "allowance", "left"]),
        ];
        // Fast voice runs on OpenAI Realtime or Gemini Live, which need an own OpenAI or Gemini key; without one
        // its switch would do nothing, so the row shows the way to a key instead.
        if (usesRealtime)
        {
            items.Add(Item("clicky.fastVoice", "Fast voice", "Voix rapide", "Répond instantanément, par OpenAI Realtime ou Gemini Live.",
                ["realtime", "voice", "fast", "openai", "gemini", "live"]));
        }
        // Hands-free works on every lane that can answer: instantly with fast voice, otherwise the standard lane
        // hears each turn on this PC once the person stops talking.
        if (usesRealtime || OpenClickyConfiguration.IsConfiguredFor(shellSettings()))
        {
            items.Add(Item("clicky.alwaysListening", "Fast voice", "Écoute continue", HandsFreeDetail(usesRealtime),
                ["hands-free", "hands free", "always on", "listening"]));
            // 0.13.0-beta.8: off by default (shell.json "handsFreeInterrupt"); no echo cancellation, so a headset is advised.
            items.Add(Item("clicky.handsFreeInterrupt", "Fast voice", "Interrompre Estelle en parlant",
                "En mains libres, parler pendant la réponse l’arrête. Casque conseillé : avec des haut-parleurs, il faut parler plus fort que la voix.",
                ["interrompre", "interruption", "barge-in", "couper", "mains libres", "hands-free", "estelle", "casque"]));
            // Mission 2 (advanced voice assistant): continuous listening stops by itself, and how long a silence ends a turn.
            items.Add(Item("clicky.handsFreeIdle", "Fast voice", "Arrêter l’écoute après",
                "La conversation continue s’arrête seule après ce temps sans parole. Un indicateur reste affiché tant que le micro est ouvert.",
                ["inactivité", "délai", "temporisation", "arrêt", "mains libres", "conversation continue", "micro", "timeout"]));
            items.Add(Item("clicky.handsFreeEndOfSpeech", "Fast voice", "Fin de parole",
                "Le silence qui termine votre phrase en conversation continue. Patiente laisse le temps de réfléchir, rapide répond plus vite.",
                ["fin de parole", "silence", "pause", "détection", "mains libres", "conversation continue"]));
        }
        if (usesRealtime)
        {
            // Only worth a choice when both can run here.
            var credentials = ProviderCredentials.FromSettings(shellSettings());
            if (credentials.GeminiKey is not null && (credentials.OpenAIKey is not null || credentials.AccountToken is not null))
            {
                items.Add(Item("clicky.realtimeProvider", "Fast voice", "Voix rapide avec", RealtimeProviderDetail,
                    ["realtime", "gemini", "openai", "live", "provider", "fast voice", "hands-free"]));
            }
        }
        else
        {
            items.Add(Item("clicky.fastVoiceNeedsKey", "Fast voice", "Voix rapide", FastVoiceNeedsKeyDetail,
                ["realtime", "voice", "fast", "openai", "gemini", "key"]));
        }
        // Mission 2 (advanced voice assistant): how answers are given, and the local conversation history (off by default).
        items.Add(Item("clicky.answerMode", "Conversations", "Mode de réponse",
            "Automatique : à l’oral, et par écrit quand la réponse est longue. Vous pouvez aussi dire « réponds par écrit » ou « réponds à l’oral ».",
            ["réponse", "oral", "écrit", "mixte", "voix", "silence", "mode", "answer"]));
        items.Add(Item("clicky.conversationHistory", "Conversations", "Historique des conversations",
            "Garde vos échanges sur ce PC uniquement, pour les rechercher, les reprendre ou les garder dans Pley Notes. Désactivé par défaut.",
            ["historique", "conversations", "reprendre", "rechercher", "nouvelle conversation", "pley notes", "conservation", "history"]));
        // Pley Memory (0.14): what the assistant remembers, and the Obsidian vault (off by default).
        items.Add(Item("clicky.memory", "Conversations", "Pley Memory",
            "Ce que l’assistant retient pour vous (« retiens que… »), gardé sur ce PC et joint à vos questions quand c’est utile. Peut lire et écrire un coffre Obsidian. Désactivée par défaut.",
            ["mémoire", "memoire", "memory", "souvenir", "retiens", "retenir", "préférences", "obsidian", "coffre", "vault", "notes"]));
        items.Add(Item("memory.memories", "Conversations", "Vos souvenirs",
            "Les voir, les chercher, les corriger ou les oublier. Vous pouvez aussi dire « retiens que… » ou taper « mem » dans Alt + Espace.",
            ["souvenirs", "mémoire", "memoire", "memory", "oublier", "modifier", "liste", "mem"]));
        items.Add(Item("memory.obsidian", "Conversations", "Coffre Obsidian",
            "Écrit vos souvenirs en Markdown dans un coffre et y cherche vos notes. L’assistant trouve vos coffres ou en crée un ; Obsidian reste facultatif.",
            ["obsidian", "coffre", "vault", "markdown", "notes", "installer", "créer"]));
        items.Add(Item("memory.sync", "Conversations", "Synchroniser entre vos PC",
            "Avec Pley Sync, vos souvenirs passent d’un PC à l’autre par votre propre dossier synchronisé. Rien ne passe par un serveur de PleyCompanion.",
            ["sync", "synchroniser", "synchronisation", "appareils", "pc", "pley sync", "onedrive"]));
        // "Check my email" and "draft an email": which inbox they go to.
        items.Add(Item("clicky.emailApp", "Doing things", "Messagerie", EmailAppDetail,
            ["email", "mail", "gmail", "outlook", "inbox", "draft"]));
        items.Add(new SettingsItem
        {
            Id = "clicky.emailNeverSent", Section = "Doing things", Chrome = SettingsItemChrome.Footer,
            Title = EmailNeverSentText, Detail = EmailNeverSentText, Keywords = ["send", "email"],
        });
        return items;
    }

    public const string EmailAppDetail = "La messagerie qu’ouvrent « regarde mes e-mails » et « rédige un e-mail ». Automatique choisit Gmail.";
    public const string EmailNeverSentText = "Rien n’est jamais envoyé à la voix.";

    // MARK: - Plugins (SettingsPluginsPage.swift)

    /// <summary>A row with a switch per plugin, then how the island picks between its components.</summary>
    public IReadOnlyList<SettingsItem> PluginsItems()
    {
        var pluginRows = IslandPluginRegistry.All.Select(plugin => new SettingsItem
        {
            Id = $"plugins.{plugin.Id}", Section = "",
            Title = plugin.Title, Detail = plugin.SettingsDetail ?? "",
            Keywords = ["plugin", "plugins", "island", "extra", plugin.Title.ToLowerInvariant(), plugin.Id],
        });
        return
        [
            .. pluginRows,
            new SettingsItem
            {
                Id = "plugins.teacher", Section = "",
                Title = Plugins.Teacher.TeacherPlugin.Component.Title, Detail = Plugins.Teacher.TeacherPlugin.Component.SettingsDetail ?? "",
                Keywords = ["island", "teacher", "teach", "lesson", "draw", "drawing", "explain", "3d", "whiteboard"],
            },
            new SettingsItem
            {
                Id = "plugins.islandDefault", Section = "On the island",
                Title = "Composant par défaut", Detail = "Ce que l’encoche ouverte affiche quand il ne se passe rien d’autre.",
                Keywords = ["island", "component", "panel", "shortcuts", "default", "slot"],
            },
            new SettingsItem
            {
                Id = "plugins.islandOrder", Section = "On the island",
                Title = "Ordre des composants", Detail = "L’ordre des boutons de l’encoche quand il y en a plusieurs.",
                Keywords = ["island", "component", "order", "capsule", "arrange", "reorder"],
            },
        ];
    }

    // MARK: - Island (SettingsIslandPages.swift and the plugin folders' settings)

    /// <summary>The island's own rows: how it looks and opens, its home tiles, the timer's lengths, and its calendars.</summary>
    public IReadOnlyList<SettingsItem> IslandItems()
    {
        SettingsItem Item(string id, string title, string detail, string[] keywords) => new()
        {
            Id = id, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("island.openOnRest", "S’ouvre quand le pointeur s’y pose",
                "Une jauge violette se remplit dans la poignée, puis l’encoche s’ouvre. Passer, cliquer ou glisser le long du bord n’ouvre rien : les onglets du navigateur restent accessibles. Désactivé : seul un clic l’ouvre.",
                ["hover", "survol", "pointeur", "délai", "onglets", "navigateur", "tabs", "rest", "encoche", "island", "notch", "ouvrir"]),
            Item("island.restDelay", "Délai d’ouverture", "Le temps que le pointeur reste posé sur la poignée avant que l’encoche s’ouvre.",
                ["délai", "delay", "court", "long", "rapide", "lent", "survol", "encoche", "island", "notch"]),
            Item("appearance.style", "Style", "Graphite, verre, fondu ou noir.",
                ["style", "graphite", "verre", "fondu", "noir", "glass", "liquid", "blend", "black", "look", "island", "encoche", "transparent"]),
            Item("calendar.enabled", "Agenda", "Aujourd’hui et la semaine sur l’accueil de l’encoche.",
                ["calendar", "events", "meetings", "agenda", "outlook", "week", "today"]),
            Item("weather.enabled", "Météo", "Maintenant et les prochaines heures, par Open-Meteo.",
                ["weather", "temperature", "forecast", "rain", "open-meteo"]),
            Item("weather.unit", "Température", "Celsius ou Fahrenheit.", ["celsius", "fahrenheit", "unit", "temperature", "weather"]),
            Item("weather.location", "Lieu de la météo", "La position donnée par Windows, ou un lieu saisi.",
                ["location", "city", "place", "town", "weather", "gps"]),
            Item("timer.focusMinutes", "Concentration", "Durée d’une séance de concentration.", ["timer", "focus", "pomodoro", "minutes"]),
            Item("timer.breakMinutes", "Pause", "La courte pause entre deux séances.", ["timer", "break", "pomodoro", "minutes"]),
            Item("timer.longBreakMinutes", "Longue pause", "Après chaque quatrième séance.", ["timer", "long break", "pomodoro", "minutes"]),
            Item("calendar.access", "Agenda", "Permet à l’encoche de lire vos agendas. Rien n’est modifié ni envoyé.",
                ["calendar", "permission", "privacy", "access", "allow"]),
            Item("calendar.calendars", "Agendas", "Désactivez un agenda pour le retirer de l’encoche.",
                ["calendar", "calendars", "hide", "show", "account", "outlook"]),
        ];
    }

    public const string RealtimeProviderDetail = "Qui répond en voix rapide et en mains libres. Automatique choisit OpenAI, dont le pointage est le plus précis.";

    /// <summary>The fast voice picker's choices (RealtimeProviderRow on the Mac): automatic, then each vendor.</summary>
    public static IReadOnlyList<(string Id, string Title)> RealtimeProviderChoices { get; } =
        [("auto", "Automatique"), ("openai", "OpenAI Realtime"), ("gemini", "Gemini Live")];

    /// <summary>The picker's choice for a saved `realtimeProvider`; anything unknown shows as automatic.</summary>
    public static string RealtimeProviderChoice(string? setting) =>
        RawValues.FromRawValue<Speech.RealtimeVoiceProvider>(setting) is { } provider ? provider.RawValue() : "auto";

    // MARK: - The Orb (SettingsOrbPage.swift)

    public IReadOnlyList<SettingsItem> OrbItems()
    {
        var dictationKeyName = settings.DictationKey.KeycapLabel();
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("orb.visible", "", "Afficher l’orbe", $"Désactivé : {dictationKeyName} fonctionne toujours partout, simplement sans indication à l’écran.",
                ["orb", "pill", "hide", "visible"]),
            Item("orb.look", "Look", "Style", "Pilule, classique ou pixel.", ["pill", "classic", "pixel", "style", "shape", "look"]),
            Item("orb.theme", "Look", "Thème", "Noir, corail ou brume.", ["colour", "color", "black", "coral", "mist"]),
            Item("orb.size", "Look", "Taille", "Complète ou mini.", ["full", "mini", "small", "big"]),
            Item("orb.hidesWhenIdle", "When it appears", "Masquer au repos", "Apparaît au début d’une dictée, disparaît à la fin.",
                ["hide", "idle", "not in use"]),
            Item("orb.restsExpanded", "When it appears", "Garder la zone ouverte au repos", "Garde la zone de transcription visible entre deux dictées.",
                ["box", "transcript", "expanded"]),
            Item("orb.opensBoxWhenPasteUnverified", "When it appears", "Ouvrir la zone si un collage n’est pas confirmé",
                "Pour que les mots ne disparaissent jamais quand une application ignore le collage.", ["paste", "visibility", "box", "unverified", "confirm"]),
            Item("orb.isDraggable", "When it appears", "Déplacement libre", "Désactivé, l’orbe reste en bas au centre.",
                ["drag", "move", "pin", "position", "center", "centre", "bottom"]),
            Item("orb.tooltips", "When it appears", "Info-bulles", "Une courte indication sous l’orbe.", ["hint", "help"]),
        ];
    }

    // MARK: - Shortcuts (SettingsKeyboardPage.swift)

    /// <summary>One keycap per key and the gesture beside them, for a shortcut row.</summary>
    public sealed record ShortcutKeys(IReadOnlyList<string> Keys, string? Gesture);

    /// <summary>The keycaps each Shortcuts row shows (the Windows keys from windows/PORTING.md).</summary>
    public static ShortcutKeys KeysFor(string itemId, DictationHotkey dictationKey)
    {
        var key = dictationKey.KeycapLabel();
        return itemId switch
        {
            "keyboard.dictate" => new([key], "maintenir"),
            "keyboard.edit" => new([key, "Ctrl"], "maintenir"),
            "keyboard.cancel" => new(["Échap"], $"ou {key} deux fois"),
            "keyboard.talk" => new(dictationKey.TalkKeycapLabels(), "maintenir"),
            "keyboard.type" => new(["Ctrl"], "deux appuis"),
            "keyboard.handsFree" => new([key, "Ctrl"], "deux appuis"),
            _ => new([], null),
        };
    }

    public IReadOnlyList<SettingsItem> KeyboardItems()
    {
        var usesRealtime = capabilities().UsesRealtime;
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords, Func<bool>? isRelevant = null) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
            IsRelevant = isRelevant ?? (() => true),
        };
        return
        [
            Item("keyboard.edit", "Dictation", "Modifier le texte sélectionné", "Maintenez et dites la modification, comme « rends-le formel ».",
                ["hey clicky", "edit", "rewrite", "control", "ctrl", "selection"]),
            Item("keyboard.cancel", "Dictation", "Annuler une dictée", "Rien n’est collé.",
                ["esc", "escape", "discard", "stop", "double-tap"]),
            Item("keyboard.talk", "Clicky", "Parler à l’assistant", "Posez une question sur ce qui est à l’écran. Il répond à voix haute et montre.",
                ["ctrl", "win", "windows key", "control windows", "voice", "ask", "companion"]),
            Item("keyboard.mouseTalk", "Clicky", "Parler avec un bouton de souris", "Maintenez pour demander, relâchez pour envoyer, comme avec les touches. Pour une souris sans fil loin du clavier.",
                ["mouse", "button", "side button", "back button", "forward button", "middle", "wireless", "remote", "trigger"]),
            Item("keyboard.type", "Clicky", "Écrire à l’assistant", "Une ligne de saisie s’ouvre dans l’encoche.",
                ["ctrl", "composer", "island", "text", "control twice"]),
            // Hands-free runs on fast voice or, without a realtime key, on the standard lane; with nothing that
            // can answer the keys would do nothing, so it isn't listed.
            Item("keyboard.handsFree", "Clicky", "Mains libres", "Écoute continue. Les mêmes touches l’arrêtent.",
                ["always on", "realtime", "listening", "hands free"], () => usesRealtime || OpenClickyConfiguration.IsConfiguredFor(shellSettings())),
        ];
    }

    // MARK: - Clés API, Account (SettingsAccountPage.swift)

    public IReadOnlyList<SettingsItem> KeysItems() =>
    [
        new()
        {
            Id = "account.keys", Section = "Your keys",
            Title = "Vos clés", Detail = "Clés des fournisseurs d’IA (ils répondent, corrigent et parlent) et des services vocaux.",
            Keywords = ["api key", "byok", "own key", "provider", "add key", "openai", "openaiApiKey", "anthropic", "claude",
                        "anthropicApiKey", "openrouter", "llama", "deepseek", "gemini", "google", "ai studio", "groq",
                        "mistral", "xai", "grok", "sarvam", "saaras", "elevenlabs", "polly", "google cloud", "voice", "test"],
        },
        new()
        {
            Id = "account.keysNote", Section = "Your keys", Chrome = SettingsItemChrome.Footer,
            Title = "Où vont les clés", Detail = KeysNoteText, Keywords = ["shell.json", "byok"],
        },
        new()
        {
            Id = "account.claudeCodePlan", Section = "Subscriptions",
            Title = "Claude Code (votre abonnement Claude)", Detail = "Répondre par Claude Code, connecté à votre abonnement Claude.",
            Keywords = ["claude code", "claude plan", "pro", "max", "subscription", "anthropic"],
        },
        new()
        {
            Id = "account.codexPlan", Section = "Subscriptions",
            Title = "Codex (votre abonnement ChatGPT)", Detail = "Répondre par Codex, connecté avec ChatGPT.",
            Keywords = ["codex", "chatgpt", "plus", "pro", "subscription", "openai"],
        },
        new()
        {
            Id = "account.plansNote", Section = "Subscriptions", Chrome = SettingsItemChrome.Footer,
            Title = "Ce que permet un abonnement", Detail = PlansNoteText, Keywords = ["subscription", "plan"],
        },
    ];

    public const string KeysNoteText = "Vos clés vont directement au fournisseur choisi, nulle part ailleurs. PleyCompanion n’a ni compte ni abonnement : la dictée et la voix fonctionnent aussi avec les seuls modèles locaux. Enregistrées dans %LOCALAPPDATA%\\PleyCompanion\\shell.json.";

    public const string PlansNoteText = "Un abonnement que vous payez déjà ailleurs répond aux questions, montre à l’écran et fait des actions rapides comme ouvrir une application ou créer un dossier. Codex répond d’un bloc, quelques secondes après la question.";

    public IReadOnlyList<SettingsItem> AccountItems()
    {
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords, Func<bool>? isRelevant = null) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
            IsRelevant = isRelevant ?? (() => true),
        };
        return
        [
            Item("account.profile", "", "Compte", "Connexion et déconnexion au service hérité d’OpenClicky. PleyCompanion fonctionne sans compte ; la dictée sur ce PC n’en a jamais besoin.",
                ["account", "sign in", "sign up", "sign out", "log in", "log out", "create", "email", "code", "free"]),
            Item("account.plan", "Plan & usage", "Quota gratuit", "La part du quota gratuit de ce mois déjà utilisée.",
                ["billing", "allowance", "usage", "plan", "cost", "price", "limit"]),
            Item("account.usage.sarvam", "Plan & usage", "Sarvam", "Facturé par Sarvam sur votre clé.", ["sarvam", "billing", "engine", "dashboard"],
                () => !string.IsNullOrWhiteSpace(shellSettings().SarvamKey)),
            Item("account.usage.backend", "Plan & usage", "OpenAI et AssemblyAI", "Par le service hérité d’OpenClicky.",
                ["openai", "assemblyai", "allowance", "metered", "engine"]),
            Item("account.backendHost", "Backend", "Serveur", "L’adresse du service hérité d’OpenClicky. Modifiable dans shell.json.",
                ["backend", "server", "url", "host", "shell.json"]),
            Item("account.backendToken", "Backend", "Jeton de session", "Écrit lors de la connexion.", ["token", "bearer", "shell.json", "session"]),
        ];
    }

    // MARK: - Privacy & Security (SettingsPrivacyPage.swift)

    public const string PrivacySummaryText = "Avec un moteur local (Parakeet, Moonshine), ce que vous dictez reste sur ce PC, sauf si la correction par IA est activée (les modifications en ont aussi besoin). Les autres moteurs envoient l’audio au fournisseur choisi, avec votre clé. Les questions à l’assistant vont à l’IA choisie avec une image de votre écran, sauf si vous répondez avec votre propre modèle local. La voix rapide et le mode mains libres envoient votre voix au fournisseur choisi pour eux. PleyCompanion n’a ni compte ni serveur.";

    public const string MicrophonePermissionDetail = "N’écoute que pendant une dictée. Avec un moteur local, l’audio ne quitte jamais ce PC.";

    /// <summary>A path as the page shows it: the profile and local app data folders as their %VARIABLES%.</summary>
    public static string DisplayPath(string path)
    {
        string Replace(string text, string folder, string variable) =>
            folder.Length > 0 && text.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? variable + text[folder.Length..] : text;
        // Local app data sits inside the profile, so it is replaced first.
        var shown = Replace(path, OpenClickyPaths.LocalAppDataDirectory, "%LOCALAPPDATA%");
        return Replace(shown, OpenClickyPaths.HomeDirectory, "%USERPROFILE%");
    }

    public IReadOnlyList<SettingsItem> PrivacyItems()
    {
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("privacy.microphone", "Permissions", "Microphone", MicrophonePermissionDetail, ["permission", "mic", "audio", "grant", "allow"]),
            // 0.13.2: what PleyCompanion never looks at (ScreenPrivacySettings, applied before every capture).
            Item(ScreenPrivacySettings.PausedKey, "Écran", "Ne pas regarder l’écran",
                "Aucune capture n’est prise, même quand vous posez une question. Aussi dans le menu de la zone de notification.",
                ["écran", "ecran", "pause", "capture", "screenshot", "screen", "confidentialité", "privacy"]),
            Item(ScreenPrivacySettings.ExcludedAppsKey, "Écran", "Applications jamais regardées",
                "Au premier plan, rien n’est capturé ; derrière, elles sont masquées. Noms des programmes, séparés par des virgules.",
                ["applications", "apps", "exclure", "mots de passe", "password", "1password", "bitwarden", "keepass", "masquer"]),
            Item(ScreenPrivacySettings.HidePrivateBrowsingKey, "Écran", "Masquer la navigation privée",
                "Les fenêtres InPrivate et de navigation privée ne sont jamais envoyées.",
                ["inprivate", "incognito", "navigation privée", "private", "navigateur", "browser", "masquer"]),
            Item(ScreenPrivacySettings.MaskPasswordFieldsKey, "Écran", "Masquer les champs de mot de passe",
                "Un champ de mot de passe visible est recouvert avant l’envoi de l’écran.",
                ["mot de passe", "password", "masquer", "champ", "capture", "confidentialité"]),
            // 0.13.0-beta.7: what Alt + Espace searches among your files (FileSearchSettings, read on every search).
            Item(FileSearchSettings.Enabled, "Recherche de fichiers", "Fichiers dans Alt + Espace",
                "Les fichiers et dossiers apparaissent dans le lanceur, trouvés par l’index de Windows. Rien ne quitte le PC.",
                ["fichiers", "files", "dossiers", "recherche", "search", "index", "lanceur", "launcher"]),
            Item(FileSearchSettings.Excluded, "Recherche de fichiers", "Dossiers exclus",
                "Jamais montrés dans le lanceur. Un dossier ou un nom par ligne. Vide n’exclut rien.",
                ["exclure", "exclus", "dossiers", "folders", "masquer", "appdata", "node_modules", "confidentialité"]),
            Item("privacy.readNearbyText", "Permissions", "Lire le texte proche", "Aide à écrire correctement les noms et termes visibles à l’écran.",
                ["context", "screen", "spelling", "names", "ui automation", "accessibility"]),
            Item("privacy.pauseBeforeSendingScreen", "Permissions", "Pause avant d’envoyer mon écran", "Un instant pour appuyer sur Échap avant que l’assistant envoie votre écran.",
                ["screenshot", "screen", "cancel", "esc", "send", "wait", "consent"]),
            Item("privacy.memoryOnThisMac", "What it keeps", "Garder ma mémoire sur ce PC uniquement", "Historique, dictionnaire et styles restent ici. Les questions à l’assistant passent toujours en ligne.",
                ["local", "memory", "cloud", "sync", "data"]),
            Item("privacy.incognito", "What it keeps", "Navigation privée", "Les dictées sont collées, mais rien n’est enregistré dans l’historique.", ["private", "history", "don't save"]),
            Item("privacy.clipboardHistory", "What it keeps", "Historique du presse-papiers", "Retient ce que vous copiez, pour le retrouver aussi dans l’historique.",
                ["clipboard", "copy", "pasteboard"]),
            Item("privacy.retryFailedTakes", "What it keeps", "Garder les dictées échouées pour réessayer", "Jusqu’à 100 dictées ou 1 Go. Désactivé, elles sont supprimées tout de suite.",
                ["retry", "audio", "recording", "failed", "network"]),
            Item("privacy.myData", "Mes données", "Mes données", "Espace disque, sauvegarde et restauration, durée de conservation et effacement de chaque catégorie. Les clés API ne sont jamais sauvegardées.",
                ["données", "sauvegarde", "restaurer", "export", "import", "espace disque", "effacer", "conservation", "backup", "data"]),
            Item("privacy.sync", "Mes données", "Pley Sync", "Vos notes, extraits, liens, mots et routines sur tous vos PC, par un dossier que vous synchronisez déjà (OneDrive, Dropbox, NAS…), chiffrés sur ce PC. Sans compte. Désactivé par défaut.",
                ["sync", "synchronisation", "synchroniser", "autres pc", "onedrive", "dropbox", "nas", "syncthing", "plusieurs pc", "chiffrement"]),
            Item("privacy.deleteTakes", "What it keeps", "Supprimer toutes les dictées", "Votre dictionnaire et vos extraits sont conservés.", ["delete", "wipe", "history", "erase", "data"]),
            Item("privacy.whereHistory", "Where things live", "Historique", DisplayPath(OpenClickyPaths.DictationDatabaseFile),
                ["sqlite", "database", "file", "folder", "takes"]),
            Item("privacy.whereSpace", "Where things live", "Styles, dictionnaire, extraits", DisplayPath(OpenClickyPaths.DictationDirectory),
                ["json", "file", "folder", "shortcuts"]),
            Item("privacy.whereKeys", "Where things live", "Clés et compte", DisplayPath(OpenClickyPaths.ShellSettingsFile),
                ["shell.json", "token", "file", "key"]),
            new()
            {
                Id = "privacy.summary", Section = "Where things live", Chrome = SettingsItemChrome.Footer,
                Title = "Résumé de la confidentialité", Detail = PrivacySummaryText, Keywords = ["policy", "privacy", "what leaves", "readme"],
            },
        ];
    }

    // MARK: - About (SettingsAboutPage.swift)

    /// <summary>The version line, "Version 0.9.0 (312) · Open source, MIT".</summary>
    public static string VersionLine(string shortVersion, string buildNumber) =>
        string.IsNullOrEmpty(buildNumber) ? $"Version {shortVersion} · Logiciel libre, MIT" : $"Version {shortVersion} ({buildNumber}) · Logiciel libre, MIT";

    public IReadOnlyList<SettingsItem> AboutItems()
    {
        SettingsItem Item(string id, string section, string title, string detail, string[] keywords) => new()
        {
            Id = id, Section = section, Title = title, Detail = detail, Keywords = keywords,
        };
        return
        [
            Item("about.app", "", AppIdentity.Name, VersionLine(AppVersion.ShortVersion, AppVersion.BuildNumber),
                ["version", "about", "build", "mit", "license", "à propos", "licence"]),
            Item("about.source", "Help", "Code source et crédits", "PleyCompanion sur GitHub, et OpenClicky, le projet dont il est issu. Licence MIT.",
                ["github", "source", "license", "licence", "mit", "code", "openclicky", "crédits", "credits"]),
            Item("about.reportBug", "Help", "Signaler un problème", "Joignez le journal. Il décrit ce que chaque dictée a fait, pas ce que vous avez dit.",
                ["bug", "log", "issue", "problem", "feedback", "app.log"]),
        ];
    }
}

/// <summary>The app's version ("0.9.0") and build number, from the entry assembly.</summary>
public static class AppVersion
{
    public static string ShortVersion
    {
        get
        {
            var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
            return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }

    public static string BuildNumber
    {
        get
        {
            var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
            return version is null || version.Revision <= 0 ? "" : version.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public const string SourceUrl = AppIdentity.RepositoryUrl;
    public const string IssuesUrl = SourceUrl + "/issues";
    public const string ReadmeUrl = SourceUrl + "#readme";

    /// <summary>OpenClicky, which PleyCompanion is a fork of (MIT): credited in About and in the docs.</summary>
    public const string UpstreamUrl = "https://github.com/prasanthsasikumar/openclicky";

    /// <summary>The credit line under the version in About.</summary>
    public const string Credits = "Gratuit, sans compte ni abonnement. Logiciel libre sous licence MIT, issu d’OpenClicky "
        + "(© 2026 Prasanth Sasikumar et les contributeurs d’OpenClicky).";
}
