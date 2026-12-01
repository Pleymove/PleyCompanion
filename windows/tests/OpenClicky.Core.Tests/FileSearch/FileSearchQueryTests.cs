using OpenClicky.Core.FileSearch;

namespace OpenClicky.Core.Tests.FileSearch;

public sealed class FileSearchQueryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    public void TooShortQueriesAreNotSearched(string? text) => Assert.Null(FileSearchQuery.Parse(text));

    [Fact]
    public void WordsAndExtensionsAreSeparated()
    {
        var query = FileSearchQuery.Parse("  rapport  .PDF annuel *.docx ext:xlsx rapport ")!;
        Assert.Equal(["rapport", "annuel"], query.Terms);
        Assert.Equal([".pdf", ".docx", ".xlsx"], query.Extensions);
    }

    [Fact]
    public void AnExtensionAloneIsASearch()
    {
        var query = FileSearchQuery.Parse(".pdf")!;
        Assert.Empty(query.Terms);
        Assert.Equal([".pdf"], query.Extensions);
        Assert.True(query.Matches("Facture.PDF"));
        Assert.False(query.Matches("Facture.docx"));
    }

    [Fact]
    public void ANameWithADotIsAWordNotAnExtension()
    {
        var query = FileSearchQuery.Parse("rapport.pdf")!;
        Assert.Equal(["rapport.pdf"], query.Terms);
        Assert.Empty(query.Extensions);
    }

    [Fact]
    public void MatchingIgnoresCaseAndAccentsAndNeedsEveryWord()
    {
        var query = FileSearchQuery.Parse("ecrit ÉTÉ")!;
        Assert.True(query.Matches("Notes écrites de l'été.txt"));
        Assert.False(query.Matches("Notes écrites.txt"));
    }

    [Fact]
    public void ControlCharactersAreDroppedAndWordsBounded()
    {
        var query = FileSearchQuery.Parse("a\u0001b " + new string('x', 200) + " 1 2 3 4 5 6 7")!;
        Assert.Equal("ab", query.Terms[0]);
        Assert.Equal(FileSearchQuery.MaxTermLength, query.Terms[1].Length);
        Assert.Equal(FileSearchQuery.MaxTerms, query.Terms.Count);
    }
}

public sealed class FileSearchSqlTests
{
    [Fact]
    public void TheQueryAsksForEveryWordAndExtensionNewestFirst()
    {
        var sql = FileSearchSql.Build(FileSearchQuery.Parse("rapport annuel .pdf")!, FileExclusions.None, 40);
        Assert.StartsWith("SELECT TOP 40 System.ItemPathDisplay, System.ItemTypeText, System.Size, System.DateModified, System.FileAttributes FROM SYSTEMINDEX WHERE ", sql);
        Assert.Contains("System.FileName LIKE '%rapport%'", sql);
        Assert.Contains("System.FileName LIKE '%annuel%'", sql);
        Assert.Contains("(System.FileExtension = '.pdf')", sql);
        Assert.EndsWith(" ORDER BY System.DateModified DESC", sql);
    }

    [Fact]
    public void TypedTextCannotEscapeItsLiteral()
    {
        var sql = FileSearchSql.Build(FileSearchQuery.Parse("x' OR 1=1 -- 50%_[a]")!, FileExclusions.None);
        Assert.Contains("LIKE '%x''%'", sql);
        Assert.Contains("LIKE '%50[%][_][[]a]%'", sql);
        // Every quote the person typed is doubled: the number of quotes stays even.
        Assert.Equal(0, sql.Count(c => c == '\'') % 2);
    }

    [Fact]
    public void ExcludedFoldersAndNamesAreFilteredByTheIndex()
    {
        var exclusions = new FileExclusions([@"C:\Users\Léa\Archives", "node_modules"], path => path);
        var sql = FileSearchSql.Build(FileSearchQuery.Parse("plan")!, exclusions);
        Assert.Contains(@"AND NOT System.ItemPathDisplay LIKE 'C:\Users\Léa\Archives\%'", sql);
        Assert.Contains(@"AND System.ItemPathDisplay <> 'C:\Users\Léa\Archives'", sql);
        Assert.Contains(@"AND NOT System.ItemPathDisplay LIKE '%\node[_]modules\%'", sql);
        Assert.Contains("AND System.FileName <> 'node_modules'", sql);
    }
}

public sealed class FileExclusionsTests
{
    [Fact]
    public void NothingSavedMeansTheDefaultsAndAnEmptyListMeansNothing()
    {
        Assert.Equal(FileExclusions.Defaults, FileExclusions.FromPreferences(null).Entries);
        Assert.Empty(FileExclusions.FromPreferences([]).Entries);
    }

    [Fact]
    public void PathsHoldTheirContentButNotTheirNeighbours()
    {
        var exclusions = new FileExclusions([@"C:\Projets\Vieux\"], path => path);
        Assert.True(exclusions.Excludes(@"C:\Projets\Vieux"));
        Assert.True(exclusions.Excludes(@"c:\projets\vieux\a\b.txt"));
        Assert.True(exclusions.Excludes("C:/Projets/Vieux/a.txt"));
        Assert.False(exclusions.Excludes(@"C:\Projets\Vieux2\a.txt"));
        Assert.False(exclusions.Excludes(@"C:\Projets\a.txt"));
    }

    [Fact]
    public void NamesMatchAnyFolderOfThePath()
    {
        var exclusions = FileExclusions.FromPreferences(null);
        Assert.True(exclusions.Excludes(@"C:\Users\x\AppData\Local\a.txt"));
        Assert.True(exclusions.Excludes(@"D:\code\site\node_modules\react\index.js"));
        Assert.True(exclusions.Excludes(@"D:\code\.git"));
        Assert.False(exclusions.Excludes(@"D:\code\site\src\gitignore.txt"));
    }

    [Fact]
    public void EntriesAreCleanedAndExpanded()
    {
        var exclusions = new FileExclusions(["  \"%HOME%\\Perso\"  ", "", "x", @"relative\path", "node_modules", "NODE_MODULES", @"D:\"],
            path => path.Replace("%HOME%", @"C:\Users\Léa"));
        Assert.Equal([@"C:\Users\Léa\Perso", "node_modules", @"D:\"], exclusions.Entries);
        Assert.True(exclusions.Excludes(@"D:\film.mkv"));
    }

    [Fact]
    public void RestoringAFolderRemovesOnlyThatEntry()
    {
        Assert.Equal(["AppData", ".git", "$Recycle.Bin"], FileExclusions.Without(null, "NODE_MODULES"));
        Assert.Equal(["node_modules"], FileExclusions.Without(["node_modules", @"C:\Archives\"], @"c:\archives"));
        Assert.Equal(["node_modules"], FileExclusions.Without(["node_modules"], @"C:\Autre"));
    }

    [Fact]
    public void TheSettingsTextIsOneEntryPerLine()
    {
        var exclusions = FileExclusions.FromText("node_modules\r\nC:\\Temp\\\n\n.git;AppData");
        Assert.Equal(["node_modules", @"C:\Temp", ".git", "AppData"], exclusions.Entries);
        Assert.Equal(exclusions.Entries, FileExclusions.FromText(exclusions.ToText()).Entries);
    }

    [Fact]
    public void AddingAFolderKeepsTheDefaultsAndAvoidsDuplicates()
    {
        var once = FileExclusions.With(null, @"C:\Users\Léa\Archives\");
        Assert.Equal([.. FileExclusions.Defaults, @"C:\Users\Léa\Archives"], once);
        Assert.Equal(once, FileExclusions.With(once, @"c:\users\léa\archives"));
    }
}
