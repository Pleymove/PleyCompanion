using System.Text;
using OpenClicky.Core.FileSearch;

namespace OpenClicky.Core.Tests.FileSearch;

public sealed class FileSearchRankingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));

    private static FileHit File(string path, int daysOld = 100, uint attributes = 0x20, long size = 1000) =>
        new(path, "", size, Now.AddDays(-daysOld), attributes);

    [Fact]
    public void TheBestNameComesFirstWhateverTheIndexOrder()
    {
        var hits = new[]
        {
            File(@"C:\D\Mon rapport annuel.docx", daysOld: 0),
            File(@"C:\D\sousrapport.txt", daysOld: 0),
            File(@"C:\D\rapport.pdf", daysOld: 200),
            File(@"C:\D\Rapport 2026.xlsx", daysOld: 50),
        };
        var ranked = FileSearchRanking.Rank(hits, FileSearchQuery.Parse("rapport")!, FileExclusions.None, Now, 10);
        Assert.Equal(["rapport.pdf", "Rapport 2026.xlsx", "Mon rapport annuel.docx", "sousrapport.txt"],
            ranked.Select(r => r.Hit.Name));
        Assert.All(ranked, r => Assert.InRange(r.Score, 1, 100));
    }

    [Fact]
    public void RecentFilesWinBetweenEqualNames()
    {
        var hits = new[] { File(@"C:\A\plan.txt", daysOld: 60), File(@"C:\B\plan.txt", daysOld: 0) };
        var ranked = FileSearchRanking.Rank(hits, FileSearchQuery.Parse("plan")!, FileExclusions.None, Now, 10);
        Assert.Equal(@"C:\B\plan.txt", ranked[0].Hit.Path);
    }

    [Fact]
    public void HiddenSystemExcludedDuplicateAndWrongExtensionsAreDropped()
    {
        var hits = new[]
        {
            File(@"C:\A\devis.pdf"),
            File(@"C:\A\DEVIS.pdf"),
            File(@"C:\A\devis caché.pdf", attributes: FileHit.Hidden),
            File(@"C:\A\devis système.pdf", attributes: FileHit.System),
            File(@"C:\A\node_modules\devis.pdf"),
            File(@"C:\A\devis.docx"),
            File(@"C:\A\autre.pdf"),
        };
        var ranked = FileSearchRanking.Rank(hits, FileSearchQuery.Parse("devis .pdf")!, FileExclusions.FromPreferences(null), Now, 10);
        Assert.Equal([@"C:\A\devis.pdf"], ranked.Select(r => r.Hit.Path));
    }

    [Fact]
    public void TheLimitIsKept()
    {
        var hits = Enumerable.Range(0, 30).Select(i => File($@"C:\A\note {i}.txt"));
        Assert.Equal(5, FileSearchRanking.Rank(hits, FileSearchQuery.Parse("note")!, FileExclusions.None, Now, 5).Count);
    }
}

public sealed class FileFactsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));

    [Theory]
    [InlineData(0, "0 octet")]
    [InlineData(512, "512 octets")]
    [InlineData(12_698, "12,4 Ko")]
    [InlineData(3_250_000, "3,1 Mo")]
    [InlineData(150L * 1024 * 1024, "150 Mo")]
    [InlineData(1_288_490_189, "1,2 Go")]
    public void SizesAreFrench(long bytes, string expected) => Assert.Equal(expected, FileFacts.Size(bytes));

    [Fact]
    public void DatesAreRelativeThenCalendar()
    {
        Assert.Equal("à l’instant", FileFacts.Modified(Now.AddSeconds(-20), Now));
        Assert.Equal("il y a 5 min", FileFacts.Modified(Now.AddMinutes(-5), Now));
        Assert.Equal("aujourd’hui à 14:05", FileFacts.Modified(new DateTimeOffset(2026, 12, 1, 14, 5, 0, Now.Offset), Now));
        Assert.Equal("hier à 09:12", FileFacts.Modified(new DateTimeOffset(2026, 11, 30, 9, 12, 0, Now.Offset), Now));
        Assert.StartsWith("12 nov", FileFacts.Modified(new DateTimeOffset(2026, 11, 12, 9, 0, 0, Now.Offset), Now));
        Assert.EndsWith("2025", FileFacts.Modified(new DateTimeOffset(2025, 3, 2, 9, 0, 0, Now.Offset), Now));
        // UTC from the index is shown in local time.
        Assert.Equal("aujourd’hui à 14:05", FileFacts.Modified(new DateTimeOffset(2026, 12, 1, 13, 5, 0, TimeSpan.Zero), Now));
    }

    [Fact]
    public void TheLocationIsRelativeToThePersonalFolderAndShortened()
    {
        Assert.Equal(@"Documents\Factures", FileFacts.Location(@"C:\Users\Léa\Documents\Factures\a.pdf", @"C:\Users\Léa"));
        Assert.Equal("Dossier personnel", FileFacts.Location(@"C:\Users\Léa\a.pdf", @"C:\Users\Léa\"));
        Assert.Equal(@"D:\Films", FileFacts.Location(@"D:\Films\a.mkv", @"C:\Users\Léa"));
        var deep = FileFacts.Location(@"D:\" + string.Join('\\', Enumerable.Repeat("dossier", 20)) + @"\a.txt", null, 30);
        Assert.Equal(30, deep.Length);
        Assert.StartsWith("…", deep);
    }

    [Fact]
    public void TheSubtitleShowsKindPlaceSizeAndDate()
    {
        var hit = new FileHit(@"C:\Users\Léa\Documents\devis.pdf", "Document Adobe Acrobat", 2_200_000, Now.AddMinutes(-3), 0x20);
        Assert.Equal("PDF · Documents · 2,1 Mo · il y a 3 min", FileFacts.Subtitle(hit, @"C:\Users\Léa", Now));
        var folder = new FileHit(@"C:\Users\Léa\Documents\Factures", "Dossier de fichiers", null, null, FileHit.Directory);
        Assert.Equal("Dossier · Documents", FileFacts.Subtitle(folder, @"C:\Users\Léa", Now));
        Assert.Equal("\uE8B7", FileFacts.Glyph(folder));
        Assert.Equal(FilePreviewKind.Folder, FileFacts.PreviewKind(folder));
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("script.PS1", true)]
    [InlineData("lancer.bat", true)]
    [InlineData("rapport.pdf", false)]
    [InlineData("Word.lnk", false)]
    public void ProgramsAreRecognised(string name, bool program) => Assert.Equal(program, FileFacts.StartsProgram(name));

    [Theory]
    [InlineData("a.md", FilePreviewKind.Text)]
    [InlineData("a.PNG", FilePreviewKind.Image)]
    [InlineData("a.docx", FilePreviewKind.None)]
    public void PreviewKinds(string name, FilePreviewKind kind) =>
        Assert.Equal(kind, FileFacts.PreviewKind(new FileHit(@"C:\" + name, "", 1, null, 0x20)));
}

public sealed class FileTextPreviewTests
{
    [Fact]
    public void Utf8TextIsShownWithItsAccents()
    {
        var text = FileTextPreview.Read(new MemoryStream(Encoding.UTF8.GetBytes("Été\r\n\tindenté\n")));
        Assert.Equal("Été\n    indenté", text);
    }

    [Fact]
    public void BinaryFilesHaveNoTextPreview() =>
        Assert.Null(FileTextPreview.Read(new MemoryStream([0x4D, 0x5A, 0x00, 0x01, 0x02])));

    [Fact]
    public void Utf16WithABomIsRead() =>
        Assert.Equal("café", FileTextPreview.Read(new MemoryStream([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("café")])));

    [Fact]
    public void Latin1IsAFallback() =>
        Assert.Equal("café", FileTextPreview.Read(new MemoryStream(Encoding.Latin1.GetBytes("café"))));

    [Fact]
    public void LongFilesAreCutCleanlyAndMarked()
    {
        var lines = string.Join("\n", Enumerable.Range(0, 100).Select(i => $"ligne é {i}"));
        var bytes = Encoding.UTF8.GetBytes(lines);
        var text = FileTextPreview.Read(new MemoryStream(bytes), maxBytes: 37, maxLines: 40)!;
        Assert.EndsWith("…", text);
        Assert.DoesNotContain('\uFFFD', text);
        var many = FileTextPreview.Read(new MemoryStream(bytes))!;
        Assert.Equal(FileTextPreview.MaxLines + 1, many.Split('\n').Length);
    }

    [Fact]
    public void ControlCharactersAndLongLinesAreTamed()
    {
        var text = FileTextPreview.Read(new MemoryStream(Encoding.UTF8.GetBytes("\u001b[31mrouge " + new string('x', 500))))!;
        Assert.StartsWith("[31mrouge", text);
        Assert.Equal(FileTextPreview.MaxLineLength + 1, text.Length);
    }
}
