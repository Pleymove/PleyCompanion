// Ports Dictation/UI/SettingsLayout.swift: where every setting lives, in one table. Six pages in the
// sidebar (Dictation, Clicky, Island, Fournisseurs IA, Privacy, General) and the pages they open (The
// orb, Calendars, Your words, How it writes). The rows are built in SettingsCatalog and drawn by the
// window's Settings*Page.cs files; this file only decides their page, their group and their order.
//
// Each page puts what people come for above the fold and folds what is rarely changed into one
// group at the bottom ("More"), which opens in place. Search ignores the fold. A page with sections
// (Clicky, PagesWithSections) shows one group at a time instead: the sidebar opens it into its groups,
// each a section with a line on what it holds, and "More" is shown open there. The Mac-only rows (the
// fn key, haptics, the macOS permissions, answering on this Mac) have no Windows twin and aren't
// listed; the Windows-only ones (tap to keep listening, the tray icon) sit where their Mac
// neighbours do.

namespace OpenClicky.Core.Settings;

public static class SettingsLayout
{
    /// <summary>One group of rows on a page, in the order they are drawn.</summary>
    public sealed record Group(DictationSettingsPage Page, string? Title, IReadOnlyList<string> ItemIds)
    {
        // Title: the label above the group; empty for a page's unlabelled first group. Null keeps
        // the section the row's builder gave it (one group per calendar account).

        /// <summary>The page's folded group at the bottom.</summary>
        public bool IsAdvanced { get; init; }

        /// <summary>False for rows only search finds.</summary>
        public bool ShowsOnPage { get; init; } = true;

        /// <summary>A section's line on what it holds (pages with sections), under its title.</summary>
        public string? Intro { get; init; }
    }

    private static readonly IReadOnlyList<Group> DictationGroups =
    [
        new(DictationSettingsPage.Dictation, "", ["keyboard.dictationKey", "keyboard.tapKeepsListening", "dictation.engine.*", "dictation.language", "dictation.cleanUp",
            "dictation.progressiveInsertion"]),
        new(DictationSettingsPage.Dictation, "Your writing", ["dictation.openWords", "dictation.openWriting"]),
        new(DictationSettingsPage.Dictation, "Microphone", ["dictation.input", "dictation.micTest"]),
        new(DictationSettingsPage.Dictation, "More",
            ["dictation.script", "dictation.inactivityTimeout", "dictation.keepParakeetReady", "keyboard.edit", "keyboard.cancel", "dictation.pasteLast",
             "dictation.sounds", "dictation.openOrb"]) { IsAdvanced = true },
        // Mission 5: the orb's own switch heads its page, above the rows it governs.
        new(DictationSettingsPage.Orb, "", ["orb.visible"]),
        new(DictationSettingsPage.Orb, "Look", ["orb.look", "orb.theme", "orb.size"]),
        new(DictationSettingsPage.Orb, "When it appears",
            ["orb.hidesWhenIdle", "orb.restsExpanded", "orb.opensBoxWhenPasteUnverified", "orb.isDraggable", "orb.tooltips"]),
    ];

    // Clicky's groups are its sections (PagesWithSections): each one shows on its own, under its own title.
    private static readonly IReadOnlyList<Group> ClickyGroups =
    [
        new(DictationSettingsPage.Clicky, "Talking", [Setup.SetupSettingsItems.NeedsAiTalkingId, "keyboard.talk", "keyboard.mouseTalk", "clicky.assistantName", "clicky.speechVoice", "clicky.transcriptionProvider", "clicky.answerSource"])
            { Intro = "Comment vous demandez, et qui répond avec quelle voix." },
        new(DictationSettingsPage.Clicky, "Hands-free", ["clicky.fastVoice", "clicky.realtimeProvider", "clicky.fastVoiceNeedsKey", "clicky.alwaysListening", "clicky.handsFreeInterrupt", "clicky.handsFreeIdle", "clicky.handsFreeEndOfSpeech",
            "clicky.answerMode", "clicky.conversationHistory"])
            { Intro = "Des réponses instantanées, et une écoute sans touche." },
        new(DictationSettingsPage.Clicky, "Pointer", ["clicky.pointer", "clicky.pointerColor", "clicky.pointerStyle"])
            { Intro = "Le curseur qui vole vers ce dont parle l’assistant." },
        new(DictationSettingsPage.Clicky, "Dessins",
            [Setup.SetupSettingsItems.NeedsAiDrawingsId, "plugins.teacher", "clicky.drawingSource", "clicky.drawingDetail", "clicky.pieceMaker", "clicky.drawingInstructions", "drawings.videoFramesPerSecond", "drawings.videoResolution", "drawings.videoVoice", "drawings.animationVoice", "annotations.onScreen", "annotations.follow", "annotations.fingerprint", "clicky.markerShortcut", "screenRegion.shortcut"])
            { Intro = "Des réponses dessinées à l’écran pendant les explications, en 2D et en 3D." },
        new(DictationSettingsPage.Clicky, "More",
            ["keyboard.type", "keyboard.handsFree", "clicky.model", "clicky.emailApp", "clicky.emailNeverSent"])
            { IsAdvanced = true, Intro = "Ce qui change rarement." },
    ];

    // Pley Memory (0.14): a page of its own, so the memory and the Obsidian vault are found without searching.
    private static readonly IReadOnlyList<Group> MemoryGroups =
    [
        // Espace personnel (mission F) : l’état de tout l’espace d’abord, puis la mémoire.
        new(DictationSettingsPage.Memory, "", ["personal.space"]),
        new(DictationSettingsPage.Memory, "Mémoire", ["clicky.memory", "memory.memories"]),
        new(DictationSettingsPage.Memory, "Coffre Obsidian", ["memory.obsidian"]),
        new(DictationSettingsPage.Memory, "Entre vos PC", ["memory.sync"]),
    ];

    private static readonly IReadOnlyList<Group> IslandGroups =
    [
        new(DictationSettingsPage.Island, "", ["general.hudPlacement", "island.openOnRest", "island.restDelay", "plugins.islandDefault"]),
        new(DictationSettingsPage.Island, "Tiles", ["plugins.media", "calendar.enabled", "weather.enabled", "plugins.system"]),
        new(DictationSettingsPage.Island, "Tools", ["plugins.shelf", "plugins.clipboard", "plugins.notes", "plugins.tasks", "plugins.timer", "plugins.agents"]),
        // Pley Tasks (lot 3): the base, the island's Tasks module, then the floating widget.
        new(DictationSettingsPage.Island, Plugins.Tasks.TasksSettingsItems.IslandGroup, [.. Plugins.Tasks.TasksSettingsItems.IslandIds]),
        new(DictationSettingsPage.Island, Plugins.Tasks.TasksSettingsItems.WidgetGroup, [.. Plugins.Tasks.TasksSettingsItems.WidgetIds]),
        new(DictationSettingsPage.Island, "More",
            ["appearance.style", "plugins.islandOrder", "island.openCalendars", "weather.unit", "weather.location",
             "timer.focusMinutes", "timer.breakMinutes", "timer.longBreakMinutes"]) { IsAdvanced = true },
        new(DictationSettingsPage.Calendars, null, ["calendar.calendars", "calendar.calendar.*"]),
    ];

    private static readonly IReadOnlyList<Group> AccountGroups =
    [
        // 0.15 « Fournisseurs IA »: who answers and who stands in, the providers set up with their real test, the ChatGPT
        // plan through Codex, the models the person runs (moved here from the assistant's page), then the voice keys.
        // The Claude Code plan's row only shows for an old shell.json that still switches it on (masqué, 3 December 2026).
        new(DictationSettingsPage.Account, "", ["providers.main"]),
        new(DictationSettingsPage.Account, "Vos fournisseurs", ["providers.list", "providers.claudeCode", "providers.add", "providers.note"]),
        new(DictationSettingsPage.Account, "Abonnement ChatGPT", ["providers.codex"]),
        // Pley Local, expérimental (11 December 2026, Pierre): the assistant PleyCompanion installs and runs on this PC.
        new(DictationSettingsPage.Account, "Pley Local (expérimental)", ["providers.local"]),
        // Ollama, LM Studio and the person's own OpenAI-compatible server, then the voice services' keys: one fold, closed by
        // default (Pierre, 4 December 2026; a page folds at most one group, last).
        // Réseau d'entreprise (7 December 2026): the AI gateway and the proxy, in the same fold.
        new(DictationSettingsPage.Account, "Fournisseurs avancés",
            ["models.ollama", "models.lmStudio", "models.custom", "account.keys", "account.keysNote", "account.usage.sarvam", "network.gateway", "network.proxy"])
            { IsAdvanced = true, Intro = "Vos propres modèles (Ollama, LM Studio, un serveur compatible OpenAI), les clés des services vocaux, et le réseau : passerelle IA et proxy." },
    ];

    private static readonly IReadOnlyList<Group> PrivacyGroups =
    [
        new(DictationSettingsPage.Privacy, "Permissions", ["privacy.microphone", "calendar.access"]),
        new(DictationSettingsPage.Privacy, "Écran", ["screen.paused", "screen.excludedApps", "screen.hidePrivateBrowsing", "screen.maskPasswordFields", "privacy.readNearbyText", "privacy.pauseBeforeSendingScreen"]),
        new(DictationSettingsPage.Privacy, "Recherche de fichiers", ["launcher.files.enabled", "launcher.files.excluded"]),
        new(DictationSettingsPage.Privacy, "Mes données", ["privacy.myData", "privacy.sync"]),
        new(DictationSettingsPage.Privacy, "What it keeps",
            ["privacy.retryFailedTakes", "privacy.deleteTakes", "privacy.summary"]),
        // Incognito's switch is in the sidebar's foot; search still finds it here.
        new(DictationSettingsPage.Privacy, "Sidebar", ["privacy.incognito"]) { ShowsOnPage = false },
        new(DictationSettingsPage.Privacy, "Where things live", ["privacy.whereHistory", "privacy.whereSpace", "privacy.whereKeys"]) { IsAdvanced = true },
    ];

    private static readonly IReadOnlyList<Group> GeneralGroups =
    [
        // Mission G : les cartes « Personnaliser votre expérience », seulement quand il y a quelque chose à proposer.
        new(DictationSettingsPage.General, Setup.SetupSettingsItems.Group, [Setup.SetupSettingsItems.SuggestionsId]),
        new(DictationSettingsPage.General, "", ["general.openAtLogin", "general.trayIcon", "general.reduceMotion", "general.appIcon"]),
        new(DictationSettingsPage.General, "Mises à jour", ["updates.panel", "about.autoUpdate", "updates.beta"]),
        // Appearance is the title bar's button; search still finds it here.
        new(DictationSettingsPage.General, "Window", ["general.appearance"]) { ShowsOnPage = false },
        new(DictationSettingsPage.General, "Tours", ["general.walkthrough", "general.settingsTour", Setup.SetupSettingsItems.ShowAgainId]),
        new(DictationSettingsPage.General, "Help", ["about.app", "about.source", "about.reportBug"]),
    ];

    public static IReadOnlyList<Group> Groups { get; } =
        [
            .. DictationGroups, .. ClickyGroups, .. MemoryGroups,
            new(DictationSettingsPage.Recognition, "", ["voiceModel.stt.*"]),
            new(DictationSettingsPage.Synthesis, "", ["voiceModel.tts.*"]),
            .. IslandGroups, .. AccountGroups, .. PrivacyGroups, .. GeneralGroups,
        ];

    /// <summary>The pages shown one section at a time: the sidebar opens them into their groups (Clicky had grown to some
    /// thirty rows on one page).</summary>
    public static IReadOnlyList<DictationSettingsPage> PagesWithSections { get; } = [DictationSettingsPage.Clicky];

    /// <summary>A page's sections, in order (its groups on the page, the folded one last); none for a page without.</summary>
    public static IReadOnlyList<Group> SectionsOf(DictationSettingsPage page) =>
        PagesWithSections.Contains(page)
            ? [.. Groups.Where(group => group.Page == page && group.ShowsOnPage && !string.IsNullOrEmpty(group.Title))]
            : [];

    /// <summary>Where the row <paramref name="itemId"/> shows: its section of a page with sections, else its page (the tour
    /// goes there before pointing at it).</summary>
    public static DictationDestination DestinationOf(string itemId)
    {
        var group = Groups.FirstOrDefault(group => group.ItemIds.Any(pattern => PatternMatches(pattern, itemId)));
        if (group is null) return DictationDestination.Of(DictationSettingsPage.Dictation);
        return PagesWithSections.Contains(group.Page) && !string.IsNullOrEmpty(group.Title)
            ? DictationDestination.Of(group.Page, group.Title)
            : DictationDestination.Of(group.Page);
    }

    /// <summary>Whether <paramref name="itemId"/> is one the pattern names ("dictation.engine.*" names every engine row).</summary>
    public static bool PatternMatches(string pattern, string itemId) =>
        pattern.EndsWith('*') ? itemId.StartsWith(pattern[..^1], StringComparison.Ordinal) : itemId == pattern;

    /// <summary>
    /// The rows in layout order, each given its page, group and fold. A row the table doesn't name
    /// is not drawn: a new row has to be placed here to appear.
    /// </summary>
    public static IReadOnlyList<SettingsItem> Arrange(IReadOnlyList<SettingsItem> unplacedItems)
    {
        var arrangedItems = new List<SettingsItem>();
        foreach (var group in Groups)
        {
            foreach (var itemPattern in group.ItemIds)
            {
                foreach (var item in unplacedItems.Where(item => PatternMatches(itemPattern, item.Id)))
                {
                    arrangedItems.Add(item with
                    {
                        Page = group.Page,
                        Section = group.Title ?? item.Section,
                        IsAdvanced = group.IsAdvanced,
                        ShowsOnPage = group.ShowsOnPage,
                    });
                }
            }
        }
#if DEBUG
        var forgottenIds = unplacedItems.Select(item => item.Id)
            .Where(itemId => !Groups.Any(group => group.ItemIds.Any(pattern => PatternMatches(pattern, itemId)))).ToList();
        if (forgottenIds.Count > 0) System.Diagnostics.Debug.WriteLine($"SettingsLayout: rows with no place, not drawn: {string.Join(", ", forgottenIds)}");
#endif
        return arrangedItems;
    }
}
