using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.Tests.ClipHistory;

public sealed class ClipLauncherAndDeliveryTests
{
    private DateTimeOffset clock = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));
    private readonly ClipHistoryStore store;
    private readonly List<ClipItem> onClipboard = [];
    private int pastes;
    private nint foreground = 42;
    private FocusedFieldSnapshot focus = new() { IsEditable = true, Role = "Edit", ProcessId = 7 };
    private Guid? opened;
    private bool openedAny;

    public ClipLauncherAndDeliveryTests() => store = new ClipHistoryStore(new MemoryClipHistoryStorage(), () => clock);

    private Action? whilePutting;
    private int foregroundReads;
    private int? frontChangesAfterReads;

    private ClipDelivery Delivery(bool clipboardWorks = true) => new(new ClipDeliveryHost
    {
        ForegroundWindow = () => ++foregroundReads > frontChangesAfterReads ? 99 : foreground,
        ProcessIdOfWindow = window => window == 42 ? 7 : 1,
        ReadFocusedFieldAsync = _ => Task.FromResult(focus),
        PutOnClipboard = item => { whilePutting?.Invoke(); if (clipboardWorks) onClipboard.Add(item); return clipboardWorks; },
        SendPaste = () => { pastes++; return TextInsertionOutcome.Typed; },
        OwnProcessId = 1,
        Delay = (_, _) => Task.CompletedTask,
    });

    private ClipLauncherProvider Provider() => new(store, Delivery(), id => { openedAny = true; opened = id; }, () => clock);

    private void Fill()
    {
        store.Add(ClipCapture.FromText("Facture n° 42 pour Éloïse", "WINWORD.EXE", "Microsoft Word"), ClipHistorySettings.Default);
        clock = clock.AddMinutes(1);
        store.Add(ClipCapture.FromText("https://exemple.fr"), ClipHistorySettings.Default);
        clock = clock.AddMinutes(1);
        store.Add(ClipCapture.FromText("dernière copie"), ClipHistorySettings.Default);
        clock = clock.AddMinutes(5);
    }

    [Fact]
    public void OrdinarySearchNeverShowsCopiedContent()
    {
        Fill();
        var rows = Provider().Search(new LauncherQuery("facture")).ToList();
        Assert.Empty(rows);
        var commands = Provider().Search(new LauncherQuery("historique")).ToList();
        Assert.Contains(commands, row => row.Title == "Historique du presse-papiers");
        Assert.All(commands, row => Assert.DoesNotContain("Facture", row.Title));
        Assert.Empty(Provider().Search(new LauncherQuery("")));
    }

    [Fact]
    public void KeywordListsCopiesNewestFirstWithPinnedOnTop()
    {
        Fill();
        var first = store.Items.Last();
        store.SetPinned(first.Id, true);
        var rows = Provider().Search(new LauncherQuery("pp")).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(first.Id.ToString("N"), rows[0].Id.Split(':')[1]);
        Assert.Equal("dernière copie", rows[1].Title);
        Assert.Contains("épinglé", rows[0].Subtitle);
        Assert.Contains("Microsoft Word", rows[0].Subtitle);
        Assert.All(rows, row => Assert.True(row.IsPrivate));
        Assert.True(ClipLauncherProvider.IsScoped(new LauncherQuery("presse-papiers facture")));
    }

    [Fact]
    public void KeywordSearchIgnoresAccentsAndCase()
    {
        Fill();
        var rows = Provider().Search(new LauncherQuery("pp eloise")).ToList();
        Assert.Equal("Facture n° 42 pour Éloïse", Assert.Single(rows).Title);
        Assert.Single(Provider().Search(new LauncherQuery("clip word")));
        var none = Assert.Single(Provider().Search(new LauncherQuery("pp zzz")));
        Assert.Equal("Aucune copie ne correspond", none.Title);
        // Scattered letters do not match a long copy.
        Assert.Equal(0, ClipSearch.Match("ABCDEF", "ABCDEF GHIJ", "AEJ"));
    }

    [Fact]
    public void RowsCarryTheLauncherShortcuts()
    {
        Fill();
        var row = Provider().Search(new LauncherQuery("pp")).First();
        var menu = LauncherActions.Menu(row);
        Assert.Equal("Coller", menu[0].Title);
        Assert.Equal("Copier", menu[1].Title);
        Assert.Equal("Épingler", LauncherActions.Find(menu, LauncherShortcut.Pin)!.Title);
        var delete = LauncherActions.Find(menu, LauncherShortcut.Delete)!;
        Assert.True(delete.IsDestructive);
        Assert.NotNull(delete.Confirm);
        delete.Action.Run(new LauncherInvocation(0, new LauncherQuery("pp")));
        Assert.Equal(2, store.Count);
        LauncherActions.Find(menu, LauncherShortcut.Preview)!.Action.Run(new LauncherInvocation(0, new LauncherQuery("pp")));
        Assert.True(openedAny);
        Assert.NotNull(opened);
    }

    [Fact]
    public void ClearCommandIsConfirmedAndClearsEverything()
    {
        Fill();
        var clear = Provider().Search(new LauncherQuery("effacer le presse-papiers")).Single(row => row.Id == "clipboard:clear");
        var entry = LauncherActions.Menu(clear)[0];
        Assert.True(entry.IsDestructive);
        Assert.Equal("Tout effacer", entry.Confirm!.Accept);
        entry.Action.Run(new LauncherInvocation(0, new LauncherQuery("")));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task PasteGoesOnlyToTheTargetStillInFront()
    {
        var item = store.Add(ClipCapture.FromText("bonjour"), ClipHistorySettings.Default);
        var pasted = await Delivery().DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.Pasted, pasted.Outcome);
        Assert.Equal(1, pastes);

        foreground = 99;
        var moved = await Delivery().DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.CopiedInstead, moved.Outcome);
        Assert.Equal(1, pastes);
        Assert.Equal(2, onClipboard.Count);
    }

    [Fact]
    public async Task AWindowThatComesInFrontWhileTheCopyIsPreparedGetsNoPaste()
    {
        // Revue Codex: an image is read, decrypted and decoded before the paste; the target is checked after that.
        var item = store.Add(ClipCapture.FromText("bonjour"), ClipHistorySettings.Default);
        whilePutting = () => foreground = 99;
        var result = await Delivery().DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Equal(0, pastes);
        Assert.Single(onClipboard);
    }

    [Fact]
    public async Task TheTargetIsCheckedOnceMoreRightBeforeCtrlV()
    {
        // The focus check passes (two reads of the window in front), then another window comes in front.
        var item = store.Add(ClipCapture.FromText("bonjour"), ClipHistorySettings.Default);
        frontChangesAfterReads = 2;
        var result = await Delivery().DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Contains("n’est plus au premier plan", result.Message);
        Assert.Equal(0, pastes);
    }

    [Fact]
    public async Task NeverPastesIntoAPasswordField()
    {
        var item = store.Add(ClipCapture.FromText("bonjour"), ClipHistorySettings.Default);
        focus = new FocusedFieldSnapshot { IsSecure = true, Role = "Edit", ProcessId = 7 };
        var result = await Delivery().DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Contains("mot de passe", result.Message);
        Assert.Equal(0, pastes);
    }

    [Fact]
    public void FilesAndImagesDoNotNeedATextBox()
    {
        var noBox = new FocusedFieldSnapshot { IsEditable = false, Role = "List", ProcessId = 7 };
        Assert.Equal(SnippetInsertionRefusal.None, ClipDelivery.Decide(ClipKind.Files, 42, 7, 42, noBox, 1));
        Assert.Equal(SnippetInsertionRefusal.None, ClipDelivery.Decide(ClipKind.Image, 42, 7, 42, noBox, 1));
        Assert.Equal(SnippetInsertionRefusal.NoTextBox, ClipDelivery.Decide(ClipKind.Text, 42, 7, 42, noBox, 1));
        Assert.Equal(SnippetInsertionRefusal.OwnWindow, ClipDelivery.Decide(ClipKind.Image, 42, 1, 42, noBox, 1));
    }

    [Fact]
    public async Task BusyClipboardFailsWithoutPasting()
    {
        var item = store.Add(ClipCapture.FromText("bonjour"), ClipHistorySettings.Default);
        var result = await Delivery(clipboardWorks: false).DeliverAsync(item, 42, ClipDeliveryMode.Paste);
        Assert.Equal(ClipDeliveryOutcome.Failed, result.Outcome);
        Assert.Equal(0, pastes);
    }

    [Fact]
    public void WhenIsWrittenInFrench()
    {
        var now = new DateTimeOffset(2026, 12, 3, 15, 0, 0, TimeSpan.FromHours(1));
        Assert.Equal("à l’instant", ClipLauncherProvider.When(now.AddSeconds(-20), now));
        Assert.Equal("il y a 5 min", ClipLauncherProvider.When(now.AddMinutes(-5), now));
        Assert.Equal("il y a 2 h", ClipLauncherProvider.When(now.AddHours(-2), now));
        Assert.Equal("hier", ClipLauncherProvider.When(now.AddDays(-1), now));
        Assert.StartsWith("28 nov", ClipLauncherProvider.When(now.AddDays(-5), now));
    }
}

public sealed class ClipHistorySettingsTests
{
    [Fact]
    public void DefaultsAreSafeAndValuesAreKept()
    {
        var preferences = OpenClicky.Core.Configuration.Preferences.InMemory();
        var loaded = ClipHistorySettings.Load(preferences);
        Assert.Equal(ClipHistorySettings.Default with { ExcludedApps = loaded.ExcludedApps }, loaded);
        Assert.Empty(loaded.ExcludedApps);
        Assert.True(loaded.SkipSecrets);

        (loaded with { RetentionDays = 0, MaxItems = 5000, ExcludedApps = [" banque ", "Banque.exe", ""] }).Save(preferences);
        var back = ClipHistorySettings.Load(preferences);
        Assert.Equal(0, back.RetentionDays);
        Assert.Equal(ClipHistorySettings.MaxItemsLimit, back.MaxItems);
        Assert.Equal(["banque.exe"], back.ExcludedApps);
    }

    [Fact]
    public void PasswordManagersAreInTheFixedList()
    {
        Assert.Contains("KeePassXC.exe", ClipHistorySettings.AlwaysExcludedApps);
        Assert.Contains("lastpass.exe", ClipHistorySettings.AlwaysExcludedApps);
        Assert.Equal("Sans limite de durée", ClipHistorySettings.RetentionLabel(0));
        Assert.Equal("1 mois", ClipHistorySettings.RetentionLabel(30));
    }
}
