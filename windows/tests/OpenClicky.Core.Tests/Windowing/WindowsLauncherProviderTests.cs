using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Windowing;

namespace OpenClicky.Core.Tests.Windowing;

public sealed class WindowsLauncherProviderTests
{
    private sealed class FakeWindows : IWindowManager
    {
        public List<SwitchableWindow> Open { get; } = [];
        public int Listings;
        public bool Fail;
        public bool Refuse;
        public List<string> Calls { get; } = [];

        public IReadOnlyList<SwitchableWindow> SwitchableWindows()
        {
            Listings++;
            if (Fail) throw new InvalidOperationException("EnumWindows failed");
            return Open.ToList();
        }

        public bool Activate(nint window) { Calls.Add($"activate {window}"); return !Refuse; }
        public bool Place(nint window, WindowPlacement placement) { Calls.Add($"place {window} {placement}"); return !Refuse; }
        public bool MoveToScreen(nint window, int direction) { Calls.Add($"screen {window} {direction}"); return !Refuse; }
        public bool Close(nint window) { Calls.Add($"close {window}"); return !Refuse; }
    }

    private static SwitchableWindow Window(nint handle, string title, string app, bool minimized = false, int screen = 0) =>
        new(handle, title, app, $@"C:\Apps\{app}.exe", 100 + (int)handle, minimized, false, screen, new PixelRect(0, 0, 1280, 720));

    private static (WindowsLauncherProvider Provider, FakeWindows Windows, Func<DateTimeOffset> Clock, Action<TimeSpan> Advance) Create()
    {
        var windows = new FakeWindows();
        windows.Open.Add(Window(0x10, "Rapport trimestriel.docx - Word", "Microsoft Word"));
        windows.Open.Add(Window(0x20, "Mission 4 - Visual Studio Code", "Visual Studio Code"));
        windows.Open.Add(Window(0x30, "README.md - Visual Studio Code", "Visual Studio Code", minimized: true, screen: 1));
        windows.Open.Add(Window(0x40, "Boîte de réception - Outlook", "Outlook"));
        var time = new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
        Func<DateTimeOffset> clock = () => time;
        var provider = new WindowsLauncherProvider(windows, clock, background: Inline);
        return (provider, windows, clock, step => time += step);
    }

    /// <summary>Runs the window-list read at once, so tests see its result in the same call.</summary>
    private static Task Inline(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    [Fact]
    public void SearchNeverReadsTheWindowListOnTheCallingThread()
    {
        var windows = new FakeWindows();
        windows.Open.Add(Window(0x10, "Rapport.docx - Word", "Microsoft Word"));
        var queued = new List<Action>();
        var provider = new WindowsLauncherProvider(windows, background: work => { queued.Add(work); return Task.CompletedTask; });

        provider.Prepare();
        Assert.Equal(0, windows.Listings);
        Assert.Empty(provider.Search(new LauncherQuery("fen")));
        Assert.Single(queued); // one read at a time

        queued[0]();
        Assert.Equal(1, windows.Listings);
        Assert.Single(provider.Search(new LauncherQuery("fen")));
    }

    private static List<LauncherItem> Search(WindowsLauncherProvider provider, string text) =>
        provider.Search(new LauncherQuery(text)).ToList();

    private static List<LauncherItem> WindowRows(IEnumerable<LauncherItem> rows) =>
        rows.Where(row => !row.Id.StartsWith(WindowsLauncherProvider.CommandPrefix, StringComparison.Ordinal)).ToList();

    [Theory]
    [InlineData("fen")]
    [InlineData("fen code")]
    [InlineData("FENÊTRES")]
    [InlineData("fenetre word")]
    [InlineData("win code")]
    public void ItsKeywordsClaimTheLauncher(string text)
    {
        var (provider, _, _, _) = Create();
        Assert.True(provider.ClaimsQuery(new LauncherQuery(text)));
    }

    [Theory]
    [InlineData("win")]
    [InlineData("winrar")]
    [InlineData("code")]
    [InlineData("")]
    public void OtherQueriesAreNotClaimed(string text)
    {
        var (provider, _, _, _) = Create();
        Assert.False(provider.ClaimsQuery(new LauncherQuery(text)));
    }

    [Fact]
    public void TheKeywordAloneListsEveryWindowFrontToBack()
    {
        var (provider, _, _, _) = Create();
        var rows = Search(provider, "fen").OrderByDescending(row => row.Score).ToList();
        Assert.Equal(["Rapport trimestriel.docx - Word", "Mission 4 - Visual Studio Code", "README.md - Visual Studio Code", "Boîte de réception - Outlook"],
            rows.Select(row => row.Title));
        Assert.All(rows, row => Assert.Equal(WindowsLauncherProvider.CategoryName, row.Category));
    }

    [Fact]
    public void TheKeywordFiltersByTitleOrApplication()
    {
        var (provider, _, _, _) = Create();
        var code = WindowRows(Search(provider, "fen visual studio"));
        Assert.Equal(2, code.Count);
        Assert.All(code, row => Assert.Contains("Visual Studio Code", row.Subtitle));

        var inbox = WindowRows(Search(provider, "fen boite"));
        Assert.Equal("Boîte de réception - Outlook", Assert.Single(inbox).Title);
    }

    [Fact]
    public void WindowsFoundWithoutTheKeywordNeverOutrankAnExactApplication()
    {
        var (provider, windows, _, _) = Create();
        windows.Open.Add(Window(0x50, "Outlook", "Outlook"));
        var rows = WindowRows(Search(provider, "outlook"));
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.InRange(row.Score, 1, WindowsLauncherProvider.MaxUnscopedScore));
    }

    [Fact]
    public void AnEmptyQueryShowsNothingAndDoesNotListWindows()
    {
        var (provider, windows, _, _) = Create();
        Assert.Empty(Search(provider, ""));
        Assert.Empty(Search(provider, "o"));
        Assert.Equal(0, windows.Listings);
    }

    [Fact]
    public void WindowRowsArePrivateAndDescribeTheWindow()
    {
        var (provider, _, _, _) = Create();
        var readme = Search(provider, "fen readme").Single(row => row.Title.StartsWith("README", StringComparison.Ordinal));
        Assert.True(readme.IsPrivate);
        Assert.Equal("windows:30", readme.Id);
        Assert.Equal("Visual Studio Code · écran 2 · réduite", readme.Subtitle);
        Assert.Equal(@"C:\Apps\Visual Studio Code.exe", readme.IconPath);
        Assert.Contains(readme.Preview!.Facts, fact => fact.Label == "État" && fact.Value == "Réduite");
        Assert.Contains(readme.Preview!.Facts, fact => fact.Label == "Application" && fact.Value == "Visual Studio Code");
    }

    [Fact]
    public void EnterSwitchesAndTheSecondaryActionNarrowsToTheApplication()
    {
        var (provider, windows, _, _) = Create();
        var row = Search(provider, "fen mission").First(item => item.Title.StartsWith("Mission", StringComparison.Ordinal));
        row.Primary.Run(new LauncherInvocation(0x99, new LauncherQuery("fen mission")));
        Assert.Equal(["activate 32"], windows.Calls);

        string? typed = null;
        Assert.True(row.Secondary!.KeepOpen);
        row.Secondary.Run(new LauncherInvocation(0x99, new LauncherQuery("fen mission")) { SetQuery = text => typed = text });
        Assert.Equal("fen Visual Studio Code", typed);
    }

    [Fact]
    public void ClosingAWindowIsConfirmedAndOtherActionsMoveIt()
    {
        var (provider, windows, _, _) = Create();
        var row = Search(provider, "fen word").First(item => item.Id == "windows:10");
        var close = row.Actions.Single(action => action.Hint == "Fermer la fenêtre");
        Assert.True(close.IsDestructive);
        Assert.Equal("Fermer", close.Confirm!.Accept);
        Assert.Contains("Rapport trimestriel.docx - Word", close.Confirm.Question);
        var menu = LauncherActions.Menu(row);
        Assert.Equal("Fermer la fenêtre", menu[^1].Title);
        Assert.NotNull(menu[^1].Confirm);

        row.Actions.Single(action => action.Hint == "Placer à gauche").Run(new LauncherInvocation(0, new LauncherQuery("")));
        row.Actions.Single(action => action.Hint == "Déplacer vers l’écran suivant").Run(new LauncherInvocation(0, new LauncherQuery("")));
        Assert.Equal(["place 16 LeftHalf", "screen 16 1"], windows.Calls);
    }

    [Fact]
    public void ARefusedMoveSaysWhyInsteadOfFailingSilently()
    {
        var (provider, windows, _, _) = Create();
        windows.Refuse = true;
        var row = Search(provider, "fen word").First(item => item.Id == "windows:10");
        var error = Assert.Throws<InvalidOperationException>(() => row.Primary.Run(new LauncherInvocation(0, new LauncherQuery(""))));
        Assert.Contains("administrateur", error.Message);
    }

    [Theory]
    [InlineData("gauche", "windows:cmd:left-half")]
    [InlineData("moitie gauche", "windows:cmd:left-half")]
    [InlineData("moitié droite", "windows:cmd:right-half")]
    [InlineData("left half", "windows:cmd:left-half")]
    [InlineData("quart", "windows:cmd:top-left")]
    [InlineData("centrer", "windows:cmd:center")]
    [InlineData("maximiser", "windows:cmd:maximize")]
    [InlineData("restaurer", "windows:cmd:restore")]
    [InlineData("écran suivant", "windows:cmd:next-screen")]
    [InlineData("monitor", "windows:cmd:next-screen")]
    [InlineData("tiers", "windows:cmd:left-third")]
    public void LayoutCommandsAreFoundInFrenchAndEnglish(string text, string expected)
    {
        var (provider, _, _, _) = Create();
        var rows = Search(provider, text).Where(row => row.Id.StartsWith(WindowsLauncherProvider.CommandPrefix, StringComparison.Ordinal)).ToList();
        Assert.Contains(rows, row => row.Id == expected);
        Assert.All(rows, row => Assert.False(row.IsPrivate));
        Assert.All(rows, row => Assert.InRange(row.Score, 1, WindowsLauncherProvider.MaxCommandScore));
    }

    [Fact]
    public void UnrelatedWordsShowNoCommand()
    {
        var (provider, _, _, _) = Create();
        Assert.DoesNotContain(Search(provider, "calculatrice"), row => row.Id.StartsWith(WindowsLauncherProvider.CommandPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void CommandsActOnTheWindowThatWasInFront()
    {
        var (provider, windows, _, _) = Create();
        var left = Search(provider, "moitie gauche").Single(row => row.Id == "windows:cmd:left-half");
        left.Primary.Run(new LauncherInvocation(0x77, new LauncherQuery("moitie gauche")));
        var next = provider.Find("windows:cmd:previous-screen")!;
        next.Primary.Run(new LauncherInvocation(0x77, new LauncherQuery("")));
        Assert.Equal(["place 119 LeftHalf", "screen 119 -1"], windows.Calls);
    }

    [Fact]
    public void WithoutAWindowInFrontACommandDoesNothing()
    {
        var (provider, windows, _, _) = Create();
        var command = provider.Find("windows:cmd:maximize")!;
        Assert.Throws<InvalidOperationException>(() => command.Primary.Run(new LauncherInvocation(0, new LauncherQuery(""))));
        Assert.Empty(windows.Calls);
    }

    [Fact]
    public void CommandIdsAreStableAndFound()
    {
        var (provider, _, _, _) = Create();
        Assert.Equal(WindowsLauncherProvider.Commands.Count, WindowsLauncherProvider.Commands.Select(command => command.Id).Distinct().Count());
        foreach (var command in WindowsLauncherProvider.Commands)
        {
            var found = provider.Find(command.Id);
            Assert.NotNull(found);
            Assert.Equal(command.Title, found!.Title);
        }
        Assert.Null(provider.Find("windows:cmd:nowhere"));
        Assert.Null(provider.Find("notes:abc"));
        Assert.Equal("windows:20", provider.Find("windows:20")!.Id);
    }

    [Fact]
    public void TheWindowListIsReadAtMostOnceASecond()
    {
        var (provider, windows, _, advance) = Create();
        Search(provider, "fen");
        Search(provider, "fen c");
        Search(provider, "fen co");
        Assert.Equal(1, windows.Listings);

        windows.Open.Add(Window(0x60, "Nouvelle fenêtre", "Bloc-notes"));
        Assert.DoesNotContain(Search(provider, "fen nouvelle"), row => row.Id == "windows:60");
        advance(TimeSpan.FromMilliseconds(1100));
        Assert.Contains(Search(provider, "fen nouvelle"), row => row.Id == "windows:60");
        Assert.Equal(2, windows.Listings);
    }

    [Fact]
    public void AFailingListingGivesNoRowsWithoutThrowing()
    {
        var windows = new FakeWindows { Fail = true };
        var logged = new List<string>();
        var provider = new WindowsLauncherProvider(windows, log: logged.Add, background: Inline);
        Assert.Empty(provider.Search(new LauncherQuery("fen")));
        Assert.Empty(WindowRows(provider.Search(new LauncherQuery("code"))));
        Assert.Single(logged);
    }
}
