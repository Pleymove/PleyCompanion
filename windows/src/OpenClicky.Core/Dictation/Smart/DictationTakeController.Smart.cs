// Dictée intelligente, côté contrôleur de dictée : le mode actif, l'aperçu avant insertion, les
// applications « copier seulement », la durée de conservation de l'historique et les
// transformations du texte sélectionné (reformuler, corriger, traduire, structurer).
//
// Sans SmartDictation (null), tout se comporte comme avant la 0.14 : mode « Style de
// l'application », aucun aperçu, aucune application en copie seule, historique sans limite.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation.Smart;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Dictation;

public sealed partial class DictationTakeController
{
    /// <summary>Ce que l'orbe dit quand une dictée attend dans l'aperçu.</summary>
    public const string PreviewMessage = "aperçu · clique « paste » pour insérer";
    public const string CopyOnlyMessage = "copié pour cette application · colle avec Ctrl+V";
    /// <summary>L'aperçu reste plus longtemps que la boîte d'une dictée déjà insérée.</summary>
    public static readonly TimeSpan PreviewLingerTime = TimeSpan.FromSeconds(45);

    private SmartDictationStore? smartDictation;
    private DateTimeOffset lastHistoryPrune = DateTimeOffset.MinValue;
    private bool isTransformingSelection;

    /// <summary>Les réglages de la Dictée intelligente (AppComposition les branche ; null : comportement d'avant).</summary>
    public SmartDictationStore? SmartDictation
    {
        get => smartDictation;
        set
        {
            if (smartDictation is not null) smartDictation.Changed -= OnSmartDictationChanged;
            smartDictation = value;
            if (value is not null) value.Changed += OnSmartDictationChanged;
            OnPropertyChanged(nameof(SmartMode));
        }
    }

    public SmartDictationPreferences SmartPreferences => smartDictation?.Current ?? SmartDictationPreferences.Default;

    public DictationModeKind SmartMode => SmartPreferences.Mode;

    /// <summary>Une transformation de sélection est en cours (une seule à la fois).</summary>
    public bool IsTransformingSelection
    {
        get => isTransformingSelection;
        private set => SetProperty(ref isTransformingSelection, value);
    }

    private void OnSmartDictationChanged(SmartDictationPreferences preferences) =>
        mainThread.Post(() => OnPropertyChanged(nameof(SmartMode)));

    /// <summary>Choisit le mode de dictée (menu, raccourci, launcher) et le dit dans l'orbe quand aucune dictée n'est en cours.</summary>
    public void SetSmartMode(DictationModeKind mode)
    {
        if (smartDictation is null) return;
        smartDictation.Update(preferences => preferences with { ModeId = mode.Id() });
        AnnounceMode(mode);
    }

    /// <summary>Le raccourci « mode suivant ».</summary>
    public DictationModeKind CycleSmartMode()
    {
        var next = SmartMode.Next();
        SetSmartMode(next);
        return next;
    }

    private void AnnounceMode(DictationModeKind mode)
    {
        if (IsTakeInProgress) return;
        var needsAi = mode.NeedsModel() && !DictationEngineResolver.WantsModelPolish(Settings);
        Orb.Phase = DictationOrbPhase.Done(needsAi
            ? $"mode {mode.Label()} · active l’IA pour l’utiliser, sinon correction locale"
            : $"mode de dictée : {mode.Label()}");
        ScheduleIdle(TimeSpan.FromSeconds(2.5));
    }

    /// <summary>La dictée écrite dans le mode actif.</summary>
    private Task<FormattedTake> FormatInSmartModeAsync(string raw, TakeFormattingContext context, ITakePolisher? polisher)
    {
        var preferences = SmartPreferences;
        var mode = preferences.Mode;
        return SmartModeFormatter.FormatAsync(raw, context, mode, preferences.Prompt(mode.PromptKey()), polisher,
            DictationEngineResolver.WantsModelPolish(Settings));
    }

    /// <summary>Efface ce que la durée de conservation choisie ne garde plus (au plus une fois par heure, sauf <paramref name="force"/>).</summary>
    public int PruneHistory(bool force = false)
    {
        var removed = HistoryRetention.Prune(TakeStore, Settings.HistoryRetentionDays, Now, ref lastHistoryPrune, force);
        if (removed > 0) HistoryVersion += 1;
        return removed;
    }

    /// <summary>Au démarrage : le même ménage, hors du thread d'interface.</summary>
    public async Task PruneHistoryInBackgroundAsync()
    {
        if (TakeStore is not { } store) return;
        var days = Settings.HistoryRetentionDays;
        var now = Now;
        var removed = await Task.Run(() =>
        {
            var last = DateTimeOffset.MinValue;
            return HistoryRetention.Prune(store, days, now, ref last, force: true);
        });
        lastHistoryPrune = now;
        if (removed > 0) HistoryVersion += 1;
    }

    /// <summary>
    /// Reformule, corrige, traduit ou structure le texte sélectionné dans l'application au premier
    /// plan, puis le remplace (Ctrl+V, presse-papiers d'avant remis). Si l'application a changé
    /// entre-temps, ou si l'aperçu est activé, le résultat attend dans la boîte de l'orbe ; s'il
    /// n'a pas pu être collé, il est copié. L'historique garde l'original et le résultat (sauf
    /// incognito), pour les récupérer.
    /// </summary>
    public async Task<SelectionTransformResult> TransformSelectionAsync(SelectionTransformKind kind, CancellationToken cancellationToken = default)
    {
        if (IsTakeInProgress || IsTransformingSelection)
        {
            return new(SelectionTransformOutcome.Failed, "", "Une dictée ou une transformation est déjà en cours.");
        }
        IsTransformingSelection = true;
        try
        {
            var wantsModel = DictationEngineResolver.WantsModelPolish(Settings);
            var polisher = wantsModel ? host.MakePolisher() : null;
            // Rien n'est copié si la transformation ne peut de toute façon pas partir.
            if (SelectionTransformer.Precheck("x", polisher, wantsModel) is { } refused) return ShowTransformResult(refused);
            var appAtStart = host.FrontAppProcessName();
            if (appAtStart is not null && IsOwnProcessName(appAtStart))
            {
                return ShowTransformResult(new(SelectionTransformOutcome.NothingSelected, "", "Clique dans l’application qui contient le texte, sélectionne-le, puis relance."));
            }
            var field = await host.ReadFocusedFieldAsync(cancellationToken);
            var targetAtStart = await host.ReadFocusedTextTargetAsync(cancellationToken);
            if (field.IsSecure || targetAtStart is { IsSecure: true } || await host.IsSecureInputOnAsync(cancellationToken))
            {
                return ShowTransformResult(new(SelectionTransformOutcome.NothingSelected, "", "Un champ de mot de passe n’est jamais lu."));
            }
            var readByUiAutomation = field.SelectedText is { Length: > 0 };
            var selection = readByUiAutomation ? field.SelectedText : await host.CopySelectionAsync();
            if (SelectionTransformer.Precheck(selection, polisher, wantsModel) is { } empty) return ShowTransformResult(empty);

            Orb.Phase = DictationOrbPhase.Working(kind.WorkingLabel());
            var space = SpaceStore.Space;
            var result = await SelectionTransformer.TransformAsync(kind, selection, SmartPreferences, space.Dictionary, polisher, wantsModel, cancellationToken);
            if (!result.Succeeded) return ShowTransformResult(result);

            TakePasteOutcome outcome;
            string line;
            if (SmartPreferences.PreviewBeforeInsert)
            {
                outcome = TakePasteOutcome.LeftInOrb;
                line = PreviewMessage;
            }
            else if (SmartPreferences.IsCopyOnly(field.AppProcessName ?? appAtStart))
            {
                host.CopyToClipboard(result.Text);
                outcome = TakePasteOutcome.LeftOnPasteboard;
                line = CopyOnlyMessage;
            }
            else if (await SelectionTargetChangedReasonAsync(appAtStart, field, targetAtStart, readByUiAutomation ? selection : null) is { } changed)
            {
                // Le collage remplacerait une autre sélection (autre onglet, autre champ) : le résultat attend dans la bulle.
                outcome = TakePasteOutcome.LeftInOrb;
                line = $"{changed} · résultat gardé dans la bulle";
            }
            else if (host.Paste(result.Text) == TextInsertionOutcome.LeftOnClipboard)
            {
                outcome = TakePasteOutcome.LeftOnPasteboard;
                line = "résultat copié, colle avec Ctrl+V (l’application n’a pas accepté le collage)";
            }
            else
            {
                outcome = TakePasteOutcome.Posted;
                line = $"{kind.Label().ToLowerInvariant()} · fait";
            }

            var record = MakeRecord(Guid.NewGuid(), Now, Dictation.TakeMode.Edit, TakeStatus.Complete, selection!, result.Text,
                field.AppProcessName ?? appAtStart, field.AppName, 0, outcome);
            LastTake = record;
            if (!Settings.Incognito)
            {
                if (WriteToHistory("selection transform", record.Id, store => store.Insert(record)) is { } historyNote) line += $" · {historyNote}";
                PruneHistory();
                HistoryVersion += 1;
            }
            Orb.BoxText = result.Text;
            Orb.BoxReason = outcome == TakePasteOutcome.Posted ? kind.Label() : line;
            Orb.QuickRewrites = [];
            Orb.IsBoxOpen = outcome == TakePasteOutcome.LeftInOrb || Settings.OrbRestsExpanded;
            ScheduleBoxClose(outcome == TakePasteOutcome.LeftInOrb ? PreviewLingerTime : null);
            Play(outcome == TakePasteOutcome.Posted ? DictationEarcon.Complete : DictationEarcon.Notify);
            Orb.Phase = DictationOrbPhase.Done(line);
            ScheduleIdle(TimeSpan.FromSeconds(2.5));
            AppLog.Write($"selection transform {kind.Id()}: {selection!.Length} → {result.Text.Length} chars, outcome={outcome}");
            return result with { Message = line };
        }
        finally
        {
            IsTransformingSelection = false;
        }
    }

    /// <summary>
    /// Pourquoi le résultat ne doit pas remplacer la sélection maintenant (null : c'est toujours la même cible).
    /// Pendant la requête au modèle, la personne a pu changer d'application, d'onglet ou de champ :
    /// le collage remplacerait alors la sélection active, pas celle qui a été transformée. Quand
    /// l'élément avait un identifiant UI Automation au départ, il doit être relu à l'identique ; une
    /// lecture qui échoue compte comme un changement. Un champ de mot de passe ne reçoit jamais rien.
    /// </summary>
    private async Task<string?> SelectionTargetChangedReasonAsync(string? appAtStart, FocusedFieldSnapshot fieldAtStart,
                                                                  FocusedTextTarget? targetAtStart, string? selectionReadByUiAutomation)
    {
        var appNow = host.FrontAppProcessName();
        if (appAtStart is not null && appNow is not null && !string.Equals(appAtStart, appNow, StringComparison.OrdinalIgnoreCase)) return "l’application a changé";
        var targetNow = await host.ReadFocusedTextTargetAsync(CancellationToken.None);
        var fieldNow = await host.ReadFocusedFieldAsync(CancellationToken.None);
        if (targetNow is { IsSecure: true } || fieldNow.IsSecure || await host.IsSecureInputOnAsync(CancellationToken.None)) return "un champ de mot de passe a le focus";
        if (targetAtStart is { RuntimeId: not null } && (targetNow is null || !targetNow.IsSameElement(targetAtStart))) return "le champ a changé";
        if (fieldAtStart.ProcessId is { } pidAtStart && fieldNow.ProcessId is { } pidNow && pidAtStart != pidNow) return "l’application a changé";
        if (fieldAtStart.RuntimeId is not null && !string.Equals(fieldAtStart.RuntimeId, fieldNow.RuntimeId, StringComparison.Ordinal)) return "le champ a changé";
        if (selectionReadByUiAutomation is not null && !string.Equals(selectionReadByUiAutomation, fieldNow.SelectedText, StringComparison.Ordinal)) return "la sélection a changé";
        return null;
    }

    private SelectionTransformResult ShowTransformResult(SelectionTransformResult result)
    {
        if (!IsTakeInProgress)
        {
            Orb.Phase = result.Succeeded ? DictationOrbPhase.Done(result.Message) : DictationOrbPhase.Failed(result.Message);
            if (!result.Succeeded) Play(DictationEarcon.Notify);
            ScheduleIdle(TimeSpan.FromSeconds(result.Succeeded ? 2.5 : 4));
        }
        return result;
    }

    /// <summary>Copie la dernière dictée (récupération quand une insertion a échoué).</summary>
    public bool CopyLastTake()
    {
        var text = LastTake?.DisplayText;
        if (text is null)
        {
            try { text = TakeStore?.Recent(1).FirstOrDefault()?.DisplayText; }
            catch (Exception error) when (error is TakeStoreException or InvalidOperationException) { text = null; }
        }
        if (string.IsNullOrEmpty(text)) return false;
        host.CopyToClipboard(text);
        if (!IsTakeInProgress)
        {
            Orb.Phase = DictationOrbPhase.Done("dernière dictée copiée · colle avec Ctrl+V");
            ScheduleIdle(TimeSpan.FromSeconds(2.5));
        }
        return true;
    }
}
