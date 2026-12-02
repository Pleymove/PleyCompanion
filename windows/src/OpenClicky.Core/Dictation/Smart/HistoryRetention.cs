// Dictée intelligente : la durée de conservation de l'historique des dictées.
//
// 0 jour garde tout (le comportement d'avant). Sinon les dictées plus anciennes que la durée
// choisie sont effacées au démarrage puis au plus une fois par heure après une dictée ; les
// dictées épinglées restent. L'historique lui-même reste facultatif : « incognito » n'écrit rien.

namespace OpenClicky.Core.Dictation.Smart;

public static class HistoryRetention
{
    public static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

    /// <summary>Les durées proposées, en jours ; 0 garde tout (comportement d'avant).</summary>
    public static IReadOnlyList<int> Choices { get; } = [0, 1, 7, 30, 90, 365];

    /// <summary>La date avant laquelle une dictée est effacée ; null quand la conservation est sans limite.</summary>
    public static DateTimeOffset? Cutoff(DateTimeOffset now, int retentionDays) =>
        retentionDays <= 0 ? null : now - TimeSpan.FromDays(retentionDays);

    public static string Label(int retentionDays) => retentionDays switch
    {
        <= 0 => "Sans limite",
        1 => "24 heures",
        7 => "7 jours",
        30 => "30 jours",
        90 => "3 mois",
        365 => "1 an",
        _ => $"{retentionDays} jours",
    };

    /// <summary>
    /// Efface ce qui dépasse la durée choisie, si le dernier passage date de plus d'une heure (ou
    /// si <paramref name="force"/>). Renvoie le nombre de dictées effacées ; une erreur de la base
    /// est journalisée et ne remonte pas (la dictée continue).
    /// </summary>
    public static int Prune(TakeStore? store, int retentionDays, DateTimeOffset now, ref DateTimeOffset lastPrune, bool force = false)
    {
        if (store is null || Cutoff(now, retentionDays) is not { } cutoff) return 0;
        if (!force && now - lastPrune < PruneInterval) return 0;
        lastPrune = now;
        try
        {
            var removed = store.DeleteOlderThan(cutoff);
            if (removed > 0) Configuration.AppLog.Write($"dictation history: {removed} take(s) older than {retentionDays} day(s) removed");
            return removed;
        }
        catch (TakeStoreException error)
        {
            Configuration.AppLog.Write($"dictation history: pruning failed ({error.Message})");
            return 0;
        }
    }
}
