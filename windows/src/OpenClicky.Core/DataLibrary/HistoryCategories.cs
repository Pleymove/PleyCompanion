//
//  HistoryCategories.cs
//  PleyCompanion (Mes données)
//
//  What PleyCompanion keeps along the way: the clipboard history, the dictation history and the audio of failed
//  takes. Never exported (they are private by nature and the clipboard's is encrypted for this PC only), each can be
//  erased, and the histories are kept for a time the person chooses:
//
//  - the clipboard history keeps its own setting (clipboardHistory.retentionDays, 30 days by default), the same one
//    its window shows;
//  - the dictation history is kept until erased by hand by default, as before this page existed
//    (dictation.history.retentionDays = 0); a shorter time is the person's choice.
//

using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Dictation;

namespace OpenClicky.Core.DataLibrary;

/// <summary>Shared parts of a history: measured, erased, never backed up.</summary>
public abstract class HistoryCategory : IRetainedDataCategory
{
    public abstract string Id { get; }
    public abstract string Title { get; }
    public abstract string Description { get; }
    public abstract string Glyph { get; }
    public DataCategoryKind Kind => DataCategoryKind.History;
    public bool CanBackUp => false;
    public bool CanClear => true;
    public abstract string ClearWarning { get; }
    public abstract string RetentionKey { get; }
    public virtual IReadOnlyList<int> RetentionChoices => [1, 7, 30, 90, 365, 0];
    public abstract int DefaultRetentionDays { get; }
    public abstract DataUsage Measure(CancellationToken cancellationToken);
    public abstract DataClearResult Clear();
    public abstract int Prune(int days, DateTimeOffset now);

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken) => new(0, []);
    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken) =>
        CategoryPreview.Failed(Id, Title, "Un historique n’est jamais sauvegardé ni restauré.");
    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) => new(Id, Title, 0, 0, 0, []);
}

/// <summary>The clipboard history (encrypted on this PC); pinned copies survive the retention, not an erase.</summary>
public sealed class ClipboardHistoryDataCategory(ClipHistoryStore store, string directory, Preferences preferences, StoreThread storeThread) : HistoryCategory
{
    public override string Id => "clipboard";
    public override string Title => "Historique du presse-papiers";
    public override string Description => "Les textes et images copiés, chiffrés pour cet utilisateur Windows. Jamais exportés.";
    public override string Glyph => "";
    public override string ClearWarning => "Effacer tout l’historique du presse-papiers, éléments épinglés compris ?";
    public override string RetentionKey => ClipHistorySettings.RetentionDaysKey;
    public override IReadOnlyList<int> RetentionChoices => ClipHistorySettings.RetentionChoices;
    public override int DefaultRetentionDays => ClipHistorySettings.DefaultRetentionDays;

    public override DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, _, complete) = DiskUsage.Measure([directory], cancellationToken);
        return new DataUsage(bytes, storeThread.Run(() => store.Count), complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public override DataClearResult Clear() => new(storeThread.Run(() =>
    {
        var removed = store.Clear(keepPinned: false);
        store.RemoveOrphanImages();
        return removed;
    }));

    public override int Prune(int days, DateTimeOffset now) =>
        storeThread.Run(() => store.Prune(ClipHistorySettings.Load(preferences) with { RetentionDays = days }));
}

/// <summary>The dictation history (dictation.sqlite): every take's text, kept until erased unless a time is chosen.</summary>
public sealed class DictationHistoryDataCategory(Func<TakeStore?> store, string databasePath) : HistoryCategory
{
    public const string RetentionPreferenceKey = "dictation.history.retentionDays";

    public override string Id => "dictation-history";
    public override string Title => "Historique des dictées";
    public override string Description => "Le texte de chaque dictée, pour le retrouver ou le recoller. Épinglées gardées par la durée de conservation.";
    public override string Glyph => "";
    public override string ClearWarning => "Effacer tout l’historique des dictées, dictées épinglées comprises ? Cette action est définitive.";
    public override string RetentionKey => RetentionPreferenceKey;
    public override int DefaultRetentionDays => 0;

    public override DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, _, _) = DiskUsage.Measure([databasePath, databasePath + "-wal", databasePath + "-shm"], cancellationToken);
        int? count = null;
        try { count = store()?.Stats().AllTimeTakes; }
        catch (Exception error) when (error is not OperationCanceledException) { AppLog.Write($"data: counting takes failed: {error.GetType().Name}"); }
        return new DataUsage(bytes, count);
    }

    public override DataClearResult Clear()
    {
        if (store() is not { } takes) return new DataClearResult(0, "L’historique des dictées n’est pas disponible.");
        var count = takes.Stats().AllTimeTakes;
        takes.DeleteAll();
        return new DataClearResult(count);
    }

    public override int Prune(int days, DateTimeOffset now)
    {
        if (days <= 0 || store() is not { } takes) return 0;
        // One statement, pinned takes kept (the Dictée intelligente's own pruning uses the same call and preference).
        return takes.DeleteOlderThan(now - TimeSpan.FromDays(days), keepPinned: true);
    }
}

/// <summary>The audio kept of takes that failed, to try them again (Paramètres › Confidentialité).</summary>
public sealed class FailedTakesDataCategory(TakeAudioStore store) : IDataCategory
{
    public string Id => "failed-takes";
    public string Title => "Audio des dictées échouées";
    public string Description => "Le son des dictées qui n’ont pas abouti, gardé pour réessayer (100 au plus).";
    public string Glyph => "";
    public DataCategoryKind Kind => DataCategoryKind.History;
    public bool CanBackUp => false;
    public bool CanClear => true;
    public string ClearWarning => "Effacer l’audio des dictées échouées ? Elles ne pourront plus être réessayées.";

    public DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, files, complete) = DiskUsage.Measure([store.DirectoryPath], cancellationToken);
        return new DataUsage(bytes, files, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken) => new(0, []);
    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken) =>
        CategoryPreview.Failed(Id, Title, "Cette catégorie n’est pas restaurée.");
    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) => new(Id, Title, 0, 0, 0, []);

    public DataClearResult Clear()
    {
        var (_, files, _) = DiskUsage.Measure([store.DirectoryPath]);
        store.DiscardAll();
        return new DataClearResult(files);
    }
}

/// <summary>
/// The voice assistant's saved conversations (Core/Conversations, conversations.json, only while the person turned the
/// history on). Never exported; erased through the live store so the assistant forgets them at once. How long they are
/// kept is the assistant's own setting (Paramètres › Assistant vocal), which it applies itself.
/// </summary>
public sealed class ConversationsDataCategory(Func<ConversationStore?> store, string filePath, StoreThread storeThread) : IDataCategory
{
    public string Id => "conversations";
    public string Title => "Conversations";
    public string Description => "Les échanges gardés avec l’assistant vocal, si l’historique est activé. Durée réglée dans les paramètres de l’assistant. Jamais exportés.";
    public string Glyph => "";
    public DataCategoryKind Kind => DataCategoryKind.History;
    public bool CanBackUp => false;
    public bool CanClear => true;
    public string ClearWarning => "Effacer toutes les conversations gardées ? L’assistant les oubliera aussitôt.";

    public DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, _, complete) = DiskUsage.Measure([filePath], cancellationToken);
        int? count = store() is { } conversations ? storeThread.Run(() => conversations.Conversations.Count) : null;
        return new DataUsage(bytes, count, complete ? null : "Le fichier n’a pas pu être mesuré");
    }

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken) => new(0, []);
    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken) =>
        CategoryPreview.Failed(Id, Title, "Un historique n’est jamais sauvegardé ni restauré.");
    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) => new(Id, Title, 0, 0, 0, []);

    public DataClearResult Clear()
    {
        if (store() is not { } conversations)
        {
            // No live history (turned off): the file alone goes, if there is one.
            if (!File.Exists(filePath)) return DataClearResult.Nothing;
            try { File.Delete(filePath); return new DataClearResult(1); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return new DataClearResult(0, "Le fichier des conversations n’a pas pu être effacé."); }
        }
        var count = storeThread.Run(() => conversations.Conversations.Count);
        storeThread(conversations.DeleteAll);
        return new DataClearResult(count);
    }
}
