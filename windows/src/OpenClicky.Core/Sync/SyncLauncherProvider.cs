//
//  SyncLauncherProvider.cs
//  PleyCompanion (Pley Sync)
//
//  Alt + Espace: « Pley Sync » opens the window, « Synchroniser maintenant » runs a synchronisation (when it is on).
//  Shown only for a typed word that fits them well (« sync », « synchroniser », « autres PC »…), never on a fuzzy hit.
//

using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Sync;

public sealed class SyncLauncherProvider(Action open, Action syncNow, Func<bool> isOn) : ILauncherProvider
{
    public const string ProviderId = "sync";
    private const string Category = "Données";

    private static readonly string[] OpenNames = ["Pley Sync", "Synchronisation", "Synchroniser mes PC", "Autres PC", "Sync"];
    private static readonly string[] NowNames = ["Synchroniser maintenant", "Synchroniser", "Sync maintenant"];

    public string Id => ProviderId;
    public int Order => 91;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var term = DataLibraryLauncherProvider.Fold(query.Trimmed);
        if (term.Length < 3) yield break;
        var openScore = OpenNames.Max(name => LauncherSearch.Score(DataLibraryLauncherProvider.Fold(name), term));
        if (openScore >= 60) yield return OpenItem(Math.Min(openScore, 80));
        if (isOn())
        {
            var nowScore = NowNames.Max(name => LauncherSearch.Score(DataLibraryLauncherProvider.Fold(name), term));
            if (nowScore >= 60) yield return NowItem(Math.Min(nowScore, 80));
        }
    }

    public LauncherItem? Find(string id) => id switch
    {
        "sync:open" => OpenItem(50),
        "sync:now" when isOn() => NowItem(50),
        _ => null,
    };

    private LauncherItem OpenItem(int score) =>
        new("sync:open", "Pley Sync", isOn() ? "Synchronisation entre vos PC : état, appareils et réglages" : "Synchroniser notes, extraits et liens entre vos PC, chiffrés, sans compte",
            "", Category, score, new LauncherAction("Ouvrir", _ => open()) { Glyph = "", Shortcut = LauncherShortcut.Primary });

    private LauncherItem NowItem(int score) =>
        new("sync:now", "Synchroniser maintenant", "Envoyer vos changements et recevoir ceux de vos autres PC", "", Category, score,
            new LauncherAction("Synchroniser", _ => syncNow()) { Glyph = "", Shortcut = LauncherShortcut.Primary });
}
