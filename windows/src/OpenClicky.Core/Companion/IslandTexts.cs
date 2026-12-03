//
//  IslandTexts.cs
//  OpenClicky (Windows port of the words in NotchHUD.swift and NotchHUDPanels.swift)
//
//  What the island says, as pure functions so the views and the sizing agree and the tests can
//  pin them: the busy strip's status and caption line, the band's pointer status, the dock
//  button, the shortcut grid (Windows keys, PORTING.md), the engine warning, the explanation (i).
//

using OpenClicky.Core.Pointing;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Companion;

/// <summary>One cell of the panel's 2 × 2 shortcut grid.</summary>
public sealed record IslandShortcut(string Title, IReadOnlyList<string> Keys, string Gesture, bool IsLive)
{
    public bool Equals(IslandShortcut? other) =>
        other is not null && Title == other.Title && Gesture == other.Gesture && IsLive == other.IsLive && Keys.SequenceEqual(other.Keys);

    public override int GetHashCode() => HashCode.Combine(Title, Gesture, IsLive);
}

/// <summary>Shown in place of the shortcut grid when the dictation engine can't run (NotchEngineWarning).</summary>
public sealed record IslandEngineWarning(string Heading, string Message, string ButtonTitle)
{
    /// <summary>Null when the engine can run. Otherwise the resolver's own reason ("needs …" is said of the engine, any
    /// other reason is a whole sentence) and a button named for the page it opens.</summary>
    public static IslandEngineWarning? Make(string engineDisplayName, string? unavailableReason, string buttonTitle)
    {
        if (unavailableReason is null) return null;
        var heading = $"{engineDisplayName.ToUpperInvariant()} NE VOUS ENTEND PAS ENCORE";
        var saysWhatTheEngineNeeds = unavailableReason.StartsWith("needs", StringComparison.Ordinal)
            || unavailableReason.StartsWith("nécessite", StringComparison.Ordinal)
            || unavailableReason.StartsWith("a besoin", StringComparison.Ordinal);
        var message = saysWhatTheEngineNeeds
            ? $"{engineDisplayName} {unavailableReason}. {DictationStaysOff}"
            : $"{Capitalized(unavailableReason)}. {DictationStaysOff}";
        return new IslandEngineWarning(heading, message, buttonTitle);
    }

    private const string DictationStaysOff = "La dictée reste désactivée en attendant.";

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

public static class IslandTexts
{
    // 0.13.1: everything the island says by itself is French, one stable key per fixed text (as OverlayTexts), so the
    // full French/English translation planned for 0.13.3 can take them over without touching the views. Engine reasons
    // and plugin lines keep their own words.

    public const string ProductNameKey = "island.name";
    public const string ComposerPlaceholderKey = "island.composer.placeholder";
    public const string ComposerSendHintKey = "island.composer.send";
    public const string ComposerEscapeHintKey = "island.composer.escape";
    public const string StopSpeakingKey = "island.strip.stopSpeaking";
    public const string StopAskKey = "island.strip.stopAsk";
    public const string InfoKey = "island.panel.info";
    public const string SettingsKey = "island.panel.settings";
    public const string QuitKey = "island.panel.quit";
    public const string HidePointerKey = "island.panel.hidePointer";
    public const string ShowPointerKey = "island.panel.showPointer";
    public const string MarkAreaKey = "island.panel.markArea";
    public const string HandsFreeOnKey = "island.panel.handsFreeOn";
    public const string PinnedKey = "island.panel.pinned";
    public const string ScreenPausedKey = "island.panel.screenPaused";
    public const string PermissionLaterKey = "island.card.later";
    public const string PermissionLaterToolTipKey = "island.card.laterToolTip";
    public const string ConnectKey = "island.card.connect";
    public const string NotNowKey = "island.card.notNow";
    public const string OpenShellJsonKey = "island.card.openShellJson";
    public const string OkKey = "island.card.ok";
    public const string ChangeKey = "island.card.change";
    public const string AccessibleNameKey = "island.accessibleName";
    public const string UnreadBadgeKey = "island.badge.unread";
    public const string AttentionBadgeKey = "island.badge.attention";
    public const string HandleKey = "island.handle";

    /// <summary>The product's name while the assistant keeps its default name.</summary>
    public const string ProductName = "Pley";

    private static readonly IReadOnlyDictionary<string, string> French = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ProductNameKey] = ProductName,
        [ComposerPlaceholderKey] = "Demandez à Pley ce qui est à l’écran…",
        [ComposerSendHintKey] = "↵ envoyer",
        [ComposerEscapeHintKey] = "Échap",
        [StopSpeakingKey] = "Cliquer pour arrêter",
        [StopAskKey] = "Cliquer pour annuler",
        [InfoKey] = "Ce que Pley sait faire",
        [SettingsKey] = "Paramètres",
        [QuitKey] = "Quitter PleyCompanion",
        [HidePointerKey] = "Masquer le pointeur",
        [ShowPointerKey] = "Afficher le pointeur",
        [MarkAreaKey] = "Entourer une partie de l’écran pour poser une question",
        [HandsFreeOnKey] = "Écoute continue activée",
        [PinnedKey] = "Encoche épinglée : cliquez ailleurs ou sur la poignée pour la fermer",
        [ScreenPausedKey] = "Pley ne regarde pas l’écran",
        [PermissionLaterKey] = "Plus tard",
        [PermissionLaterToolTipKey] = "Masquer ces cartes jusqu’au prochain démarrage de PleyCompanion",
        [ConnectKey] = "Connecter",
        [NotNowKey] = "Pas maintenant",
        [OpenShellJsonKey] = "Ouvrir shell.json",
        [OkKey] = "OK",
        [ChangeKey] = "changer",
        [AccessibleNameKey] = "Encoche PleyCompanion",
        [UnreadBadgeKey] = "Un résultat de l’agent vous attend",
        [AttentionBadgeKey] = "Une action est nécessaire",
        [HandleKey] = "Ouvrir l’encoche",
    };

    /// <summary>Every key, for the translation to come and the tests.</summary>
    public static IReadOnlyCollection<string> Keys => (IReadOnlyCollection<string>)French.Keys;

    public static string Text(string key) => French.TryGetValue(key, out var text) ? text : key;

    /// <summary>The busy strip's status (NotchCompactStatusView.statusText).</summary>
    public static string CompactStatus(CompanionVoiceState voiceState, bool isDictatingToFrontApp, bool isAlwaysListening,
        string? agentActivityText, string? answeringSourceName)
    {
        switch (voiceState)
        {
            case CompanionVoiceState.Idle:
                if (agentActivityText is not null) return "Un agent travaille";
                return isAlwaysListening ? "Écoute continue · parlez" : ProductName;
            case CompanionVoiceState.Listening:
                if (isDictatingToFrontApp) return "Dictée en cours";
                return isAlwaysListening ? "Écoute continue" : "Je vous écoute";
            case CompanionVoiceState.Processing:
                if (isDictatingToFrontApp) return "Je l’écris";
                return agentActivityText is null ? "Je regarde votre écran" : "Au travail";
            default:
                return answeringSourceName is null ? "Pley répond" : $"Pley répond · {answeringSourceName}";
        }
    }

    /// <summary>The strip's caption line, or null for a strip with only its status (NotchCompactStatusView.detailLine).</summary>
    public static string? DetailLine(CompanionVoiceState voiceState, string? agentActivityText, string? lastTranscript)
    {
        if (voiceState == CompanionVoiceState.Idle) return null;
        if (!string.IsNullOrEmpty(agentActivityText)) return agentActivityText;
        if (voiceState == CompanionVoiceState.Responding && !string.IsNullOrEmpty(lastTranscript)) return $"« {lastTranscript} »";
        return null;
    }

    /// <summary>One line saying what the pointer is doing (NotchPointerStatus).</summary>
    public static string PointerStatus(bool isClickyCursorEnabled, PointerPresence presence, bool isPointerAwake)
    {
        if (!isClickyCursorEnabled) return "Le pointeur apparaît quand vous parlez";
        return presence switch
        {
            PointerPresence.Always => "Le pointeur suit votre souris",
            PointerPresence.WhileMoving => "Le pointeur suit vos mouvements",
            _ => isPointerAwake ? "Le pointeur suit votre souris" : "Secouez la souris pour le pointeur",
        };
    }

    /// <summary>A plugin's one line (a live coding session, then the playing track, each when its plugin is on) outranks
    /// <paramref name="status"/> (NotchPeekLine.peekText).</summary>
    public static string PeekText(string status, string? agentLine, string? mediaLine = null) => agentLine ?? mediaLine ?? status;

    /// <summary>The four shortcuts CompanionShortcutRecognizer knows, with the Windows keys (PORTING.md). The keycaps keep
    /// the labels Settings shows ("R Ctrl"); the full translation of key names is 0.13.3's.</summary>
    public static IReadOnlyList<IslandShortcut> ShortcutGrid(DictationHotkey dictationKey, bool isAlwaysListening)
    {
        var dictationKeyLabel = ShortKeycapLabel(dictationKey);
        return new[]
        {
            new IslandShortcut("parler", dictationKey.TalkKeycapLabels(), "maintenir", false),
            new IslandShortcut("écrire", new[] { "Ctrl" }, "×2", false),
            new IslandShortcut("dicter", new[] { dictationKeyLabel }, "maintenir", false),
            new IslandShortcut("mains libres", new[] { dictationKeyLabel, "Ctrl" }, "×2", isAlwaysListening),
        };
    }

    /// <summary>The dictation key on a keycap, where the Mac drew one glyph (fn) and the full name ("right Ctrl")
    /// would not fit: the panel's grid and the tour's keycaps.</summary>
    public static string ShortKeycapLabel(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Ctrl D",
        DictationHotkey.LeftControl => "Ctrl G",
        DictationHotkey.RightAlt => "Alt Gr",
        DictationHotkey.RightShift => "Maj D",
        DictationHotkey.CapsLock => "Verr. Maj",
        _ => "Ctrl D",
    };

    /// <summary>The dictation key in a sentence.</summary>
    public static string KeyName(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Ctrl droit",
        DictationHotkey.LeftControl => "Ctrl gauche",
        DictationHotkey.RightAlt => "Alt droit",
        DictationHotkey.RightShift => "Maj droite",
        DictationHotkey.CapsLock => "Verr. Maj",
        _ => "Ctrl droit",
    };

    /// <summary>The talk keys in a sentence.</summary>
    public static string TalkKeysName(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Ctrl droit + Windows",
        DictationHotkey.LeftControl => "Ctrl gauche + Windows",
        _ => "Ctrl + Windows",
    };

    /// <summary>The (i): what Pley does, typed out beside the pointer (CompanionManager.explainWhatOpenClickyDoes, with the
    /// Windows keys), under the name the person gave the assistant.</summary>
    public static string ExplainMessage(DictationHotkey dictationKey, string? assistantName = null)
    {
        var name = Configuration.AssistantName.Cleaned(assistantName);
        if (name is null || string.Equals(name, Configuration.AssistantName.Default, StringComparison.OrdinalIgnoreCase)) name = ProductName;
        return $"Bonjour, je suis {name}. Maintenez {TalkKeysName(dictationKey)} et posez votre question sur ce qui est à l’écran : "
            + "je réponds à voix haute et je vous montre où cliquer. Appuyez deux fois sur Ctrl pour écrire, "
            + $"maintenez {KeyName(dictationKey)} pour dicter dans n’importe quelle application, et les vraies tâches partent à l’agent.";
    }

    public static string ComposerPlaceholder => Text(ComposerPlaceholderKey);
    public static string ComposerSendHint => Text(ComposerSendHintKey);
    public static string ComposerEscapeHint => Text(ComposerEscapeHintKey);
    public static string StopSpeakingToolTip => Text(StopSpeakingKey);
    /// <summary>The strip's hover text while a question is on its way (it stops it, as esc does).</summary>
    public static string StopAskToolTip => Text(StopAskKey);

    public static string InfoToolTip => Text(InfoKey);
    public static string SettingsToolTip => Text(SettingsKey);
    public static string QuitToolTip => Text(QuitKey);
    public static string PermissionLaterToolTip => Text(PermissionLaterToolTipKey);

    /// <summary>The voice pill's hover text while the engine can run.</summary>
    public static string VoicePillToolTip(string engineDisplayName) =>
        $"Dictée entendue par {engineDisplayName}. Cliquer pour changer.";

    /// <summary>The voice pill's name for screen readers while the engine can run.</summary>
    public static string VoicePillName(string engineDisplayName) => $"Dictée entendue par {engineDisplayName}";

    /// <summary>The tour's microphone line, before "changer".</summary>
    public static string MicrophoneLine(string microphoneName) => $"J’écoute avec {microphoneName} · ";
}
