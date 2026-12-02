using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Launcher;

public sealed class LauncherPersonalizationTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-launcher-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset now = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));

    private string FilePath => Path.Combine(folder, "launcher.json");

    private LauncherPersonalization Open() => new(FilePath, () => now, TimeSpan.Zero);

    private static LauncherSeen Seen(string key, string title = "", string category = "Applications") =>
        new(key, title.Length > 0 ? title : key, "", "", category);

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void FavouritesKeepTheirOrderAndSurviveARestart()
    {
        var memory = Open();
        Assert.True(memory.ToggleFavorite(Seen("apps:code", "Visual Studio Code")));
        now = now.AddMinutes(1);
        Assert.True(memory.ToggleFavorite(Seen("notes:1", "Courses", "Notes")));
        var reopened = Open();
        Assert.Equal(["apps:code", "notes:1"], reopened.Favorites.Select(memory => memory.Key));
        Assert.Equal("Visual Studio Code", reopened.Favorites[0].Title);
        Assert.False(reopened.ToggleFavorite(Seen("apps:code")));
        Assert.Equal(["notes:1"], Open().Favorites.Select(memory => memory.Key));
    }

    [Fact]
    public void RecentUseCountsMoreThanOldUse()
    {
        var memory = Open();
        for (int i = 0; i < 10; i++) memory.RecordUse(Seen("apps:old"));
        now = now.AddDays(60);
        for (int i = 0; i < 3; i++) memory.RecordUse(Seen("apps:new"));
        Assert.True(memory.Frecency("apps:new") > memory.Frecency("apps:old"));
        Assert.Equal(["apps:new", "apps:old"], memory.Frequent(5).Select(memory => memory.Key));
        Assert.Equal(0, memory.Frecency("apps:never"));
    }

    [Fact]
    public void FrequentsLeaveOutFavouritesAndForgettingKeepsTheChoices()
    {
        var memory = Open();
        memory.RecordUse(Seen("apps:a"));
        memory.RecordUse(Seen("apps:b"));
        memory.ToggleFavorite(Seen("apps:b"));
        Assert.Equal(["apps:a"], memory.Frequent(5).Select(memory => memory.Key));
        memory.SetAlias(Seen("apps:a"), "aa");
        memory.ForgetUse("apps:a");
        Assert.Empty(memory.Frequent(5));
        Assert.Equal("apps:a", memory.ByAlias("AA")!.Key);
        memory.ClearUses();
        Assert.True(memory.IsFavorite("apps:b"));
    }

    [Fact]
    public void AliasesAreOneWordFoldedAndUnique()
    {
        var memory = Open();
        Assert.Null(memory.SetAlias(Seen("apps:code", "Visual Studio Code"), "  VS "));
        Assert.Equal("vs", memory.Find("apps:code")!.Alias);
        Assert.Equal("apps:code", memory.ByAlias("vs")!.Key);
        Assert.Null(memory.SetAlias(Seen("notes:1", "Météo"), "Météo"));
        Assert.Equal("notes:1", memory.ByAlias("METEO")!.Key);
        Assert.Contains("Visual Studio Code", memory.SetAlias(Seen("apps:other"), "vs"));
        Assert.NotNull(memory.SetAlias(Seen("apps:other"), "deux mots"));
        Assert.NotNull(memory.SetAlias(Seen("apps:other"), new string('a', LauncherPersonalization.MaxAliasLength + 1)));
        Assert.NotNull(memory.SetAlias(Seen("apps:other"), "a/b"));
        // The same row may keep its own alias; an empty one removes it.
        Assert.Null(memory.SetAlias(Seen("apps:code"), "vs"));
        Assert.Null(memory.SetAlias(Seen("apps:code"), ""));
        Assert.Null(memory.ByAlias("vs"));
        Assert.Null(memory.ByAlias(""));
    }

    [Fact]
    public void KeywordsAreSharedFoldedFoundByTheirStartAndSurviveARestart()
    {
        var memory = Open();
        Assert.Null(memory.SetKeywords(Seen("notes:1", "Déclaration 2026", "Notes"), " Impôts, banque ; Banque  "));
        Assert.Equal(["impots", "banque"], memory.Find("notes:1")!.Keywords!);
        Assert.Null(memory.SetKeywords(Seen("apps:bank", "Ma banque"), "banque"));
        memory.RecordUse(Seen("apps:bank", "Ma banque"));
        // Several rows may share a keyword; the most used comes first, a keyword typed in full before a start.
        Assert.Equal(["apps:bank", "notes:1"], memory.ByKeyword("BAN").Select(memory => memory.Key));
        Assert.Equal(["notes:1"], memory.ByKeyword("impo").Select(memory => memory.Key));
        Assert.Equal(["notes:1"], memory.ByKeyword("imp ban").Select(memory => memory.Key));
        Assert.Empty(memory.ByKeyword("b"));
        Assert.Empty(memory.ByKeyword("nkq"));
        Assert.Equal(["impots", "banque"], Open().Find("notes:1")!.Keywords!);
        // Rules: one word each, the alias characters, at most eight; empty removes them and lets an unused row go.
        Assert.NotNull(memory.SetKeywords(Seen("notes:1"), "a/b"));
        Assert.NotNull(memory.SetKeywords(Seen("notes:1"), new string('a', LauncherPersonalization.MaxAliasLength + 1)));
        Assert.NotNull(memory.SetKeywords(Seen("notes:1"), string.Join(",", Enumerable.Range(1, LauncherPersonalization.MaxKeywords + 1).Select(i => $"m{i}"))));
        Assert.Null(memory.SetKeywords(Seen("notes:1"), ""));
        Assert.Null(memory.Find("notes:1"));
        Assert.Equal(["apps:bank"], memory.ByKeyword("banque").Select(memory => memory.Key));
    }

    [Fact]
    public void ShortcutsAreCheckedAgainstWindowsPleyCompanionAndOtherRows()
    {
        var memory = Open();
        var ctrlAltN = new LauncherHotkey(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x4E);
        Assert.Null(memory.SetHotkey(Seen("apps:notepad", "Bloc-notes"), ctrlAltN));
        Assert.Contains("Bloc-notes", memory.SetHotkey(Seen("apps:code"), ctrlAltN));
        Assert.Null(memory.SetHotkey(Seen("apps:notepad"), ctrlAltN));
        Assert.Contains("lanceur", memory.SetHotkey(Seen("apps:code"), new(LauncherHotkeyModifiers.Alt, 0x20)));
        Assert.Contains("marqueur", memory.SetHotkey(Seen("apps:code"), new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x4D)));
        Assert.Single(memory.WithHotkeys);
        Assert.Equal(ctrlAltN, Open().Find("apps:notepad")!.Hotkey);
        Assert.Null(memory.SetHotkey(Seen("apps:notepad"), null));
        Assert.Empty(memory.WithHotkeys);
    }

    [Theory]
    [InlineData(LauncherHotkeyModifiers.Control, 0x43, false)]                                   // Ctrl + C would leave every app
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x4E, true)]      // Ctrl + Alt + N
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x32, false)]     // AltGr + 2 types ~ on AZERTY
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x45, false)]     // AltGr + E types €
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt | LauncherHotkeyModifiers.Shift, 0x32, true)]
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Shift, 0x4C, true)]
    [InlineData(LauncherHotkeyModifiers.Alt, 0x4C, true)]
    [InlineData(LauncherHotkeyModifiers.Windows | LauncherHotkeyModifiers.Alt, 0x4C, false)]
    [InlineData(LauncherHotkeyModifiers.None, 0x78, false)]                                      // F9 alone
    [InlineData(LauncherHotkeyModifiers.Control, 0x78, true)]                                    // Ctrl + F9
    [InlineData(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0xBA, false)]     // punctuation keys are left alone
    public void ShortcutRulesProtectTypingAndOtherApps(LauncherHotkeyModifiers modifiers, int key, bool allowed)
    {
        Assert.Equal(allowed, LauncherHotkeys.Problem(new(modifiers, key)) is null);
    }

    [Fact]
    public void ShortcutsReadInFrench()
    {
        Assert.Equal("Ctrl + Alt + N", new LauncherHotkey(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x4E).Label);
        Assert.Equal("Ctrl + Maj + F9", new LauncherHotkey(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Shift, 0x78).Label);
        Assert.Equal("Alt + Espace", new LauncherHotkey(LauncherHotkeyModifiers.Alt, 0x20).Label);
        Assert.Contains("Windows", LauncherHotkeys.Conflict(new(LauncherHotkeyModifiers.Alt, 0x09), []));
        Assert.Contains("Ctrl + Alt + Q", LauncherHotkeys.RefusedByWindows(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x51)));
    }

    [Fact]
    public void RankingByUseMovesUsedRowsUpButKeepsExactMatchesAndTheCalculatorFirst()
    {
        var memory = Open();
        for (int i = 0; i < 5; i++) memory.RecordUse(Seen("notes:chrome-tips", "Astuces Chrome", "Notes"));
        memory.RecordUse(Seen("apps:calendar", "Calendrier"));
        var rows = new (string? Key, string Category, string Title)[]
        {
            ("apps:chrome", "Applications", "Chrome"),
            ("apps:calendar", "Applications", "Calendrier"),
            ("notes:chrome-tips", "Notes", "Astuces Chrome"),
            (null, "Calculatrice", "42"),
        };
        var arranged = LauncherRanking.Arrange(rows, row => row.Key, row => row.Category, row => row.Title, "chrome", memory);
        // The calculator stays first, then the group with the exact « Chrome », which stays ahead of the used Calendrier.
        Assert.Equal(["42", "Chrome", "Calendrier", "Astuces Chrome"], arranged.Select(row => row.Title));
        var typed = LauncherRanking.Arrange(rows, row => row.Key, row => row.Category, row => row.Title, "c", memory);
        Assert.Equal(["42", "Astuces Chrome", "Calendrier", "Chrome"], typed.Select(row => row.Title));
        memory.SetRankByUsage(false);
        Assert.Same(rows, LauncherRanking.Arrange(rows, row => row.Key, row => row.Category, row => row.Title, "c", memory));
        Assert.False(Open().RankByUsage);
        Assert.Same(rows, LauncherRanking.Arrange(rows, row => row.Key, row => row.Category, row => row.Title, "", Open()));
    }

    [Fact]
    public void AnUnreadableFileIsLeftUntouchedAndNothingIsSaved()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath, "{ pas du json");
        var memory = Open();
        Assert.NotNull(memory.LoadProblem);
        memory.ToggleFavorite(Seen("apps:a"));
        Assert.True(memory.IsFavorite("apps:a"));
        Assert.Equal("{ pas du json", File.ReadAllText(FilePath));
    }

    [Fact]
    public async Task ChangesApplyAtOnceAndAreWrittenLaterInOneGo()
    {
        var memory = new LauncherPersonalization(FilePath, () => now, TimeSpan.FromHours(1));
        memory.RecordUse(Seen("apps:a"));
        memory.ToggleFavorite(Seen("apps:b"));
        // In memory at once, nothing on disk yet: the launcher's thread never waits for the file.
        Assert.Equal(1, memory.Find("apps:a")!.Uses);
        Assert.True(memory.IsFavorite("apps:b"));
        Assert.False(File.Exists(FilePath));
        memory.Flush();
        Assert.True(Open().IsFavorite("apps:b"));
        Assert.Equal(1, Open().Find("apps:a")!.Uses);
        memory.Flush(); // nothing pending: no second write
        Assert.Equal(1, Open().Find("apps:a")!.Uses);

        // Without Flush, the worker writes both uses at once after the pause (the file is not opened while waiting).
        var written = File.GetLastWriteTimeUtc(FilePath);
        var quick = new LauncherPersonalization(FilePath, () => now, TimeSpan.FromMilliseconds(20));
        quick.RecordUse(Seen("apps:a"));
        quick.RecordUse(Seen("apps:a"));
        for (int i = 0; i < 200 && File.GetLastWriteTimeUtc(FilePath) == written; i++) await Task.Delay(25);
        await Task.Delay(100);
        Assert.Equal(3, Open().Find("apps:a")!.Uses);
        Assert.Null(quick.SaveProblem);
    }

    [Fact]
    public void OnlyUsedRowsArePrunedAndInMemoryStoresWriteNothing()
    {
        var memory = Open();
        memory.ToggleFavorite(Seen("apps:favourite"));
        for (int i = 0; i < LauncherPersonalization.MaxRemembered + 20; i++) memory.RecordUse(Seen($"files:{i}"));
        Assert.True(memory.IsFavorite("apps:favourite"));
        Assert.Equal(LauncherPersonalization.MaxRemembered + 1, memory.All.Count);

        var detached = new LauncherPersonalization(null);
        detached.RecordUse(Seen("apps:x"));
        Assert.Equal(1, detached.Find("apps:x")!.Uses);
        Assert.Null(new LauncherPersonalization(null).Find("apps:x"));
    }
}
