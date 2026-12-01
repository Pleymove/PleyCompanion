using OpenClicky.Core.Quicklinks;
using Xunit;

namespace OpenClicky.Core.Tests.Quicklinks;

public class QuicklinkUrlTests
{
    [Theory]
    [InlineData("https://www.youtube.com/results?search_query={query}", "https://www.youtube.com/results?search_query={query}")]
    [InlineData("  github.com/Pleymove  ", "https://github.com/Pleymove")]
    [InlineData("HTTP://exemple.fr", "http://exemple.fr")]
    [InlineData("localhost:8080/tableau", "https://localhost:8080/tableau")]
    [InlineData("https://google.com/search?q={QUERY}", "https://google.com/search?q={query}")]
    [InlineData("https://www.deepl.com/translator#auto/fr/{query}", "https://www.deepl.com/translator#auto/fr/{query}")]
    [InlineData("https://www.google.com/maps/search/{query}", "https://www.google.com/maps/search/{query}")]
    public void AcceptsWebAddresses(string input, string saved)
    {
        var check = QuicklinkUrl.Check(input);
        Assert.Null(check.Error);
        Assert.Equal(saved, check.Template);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript://%0Aalert(1)")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("ms-settings:privacy")]
    [InlineData("shell:startup")]
    [InlineData("search-ms:query=secret")]
    [InlineData("vbscript:msgbox")]
    [InlineData("mailto:quelquun@exemple.fr")]
    [InlineData("ftp://exemple.fr")]
    [InlineData(@"\\serveur\partage\outil.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("calc.exe && whoami")]
    [InlineData("https://exemple.fr/a b")]
    [InlineData("https://exemple.fr/\nautre")]
    [InlineData("https:exemple.fr")]
    [InlineData("https://")]
    [InlineData("https://moi:motdepasse@exemple.fr")]
    [InlineData("https://{query}.exemple.fr")]
    [InlineData("https://exemple.fr:{query}/")]
    [InlineData("https://{query}/")]
    [InlineData("{query}")]
    public void RefusesEverythingThatIsNotAPlainWebPage(string input)
    {
        var check = QuicklinkUrl.Check(input);
        Assert.False(check.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(check.Error));
    }

    [Fact]
    public void RefusesAddressesThatAreTooLong()
    {
        Assert.False(QuicklinkUrl.Check("https://exemple.fr/" + new string('a', QuicklinkUrl.MaxLength)).IsValid);
    }

    [Fact]
    public void SearchTextIsEncodedAndCannotChangeTheSite()
    {
        const string template = "https://www.google.com/search?q={query}";
        Assert.Equal("https://www.google.com/search?q=m%C3%A9t%C3%A9o%20%C3%A0%20Paris", QuicklinkUrl.Resolve(template, "météo à Paris")!.AbsoluteUri);
        var hostile = QuicklinkUrl.Resolve(template, "x&y=1#frag/../@evil.com:80");
        Assert.NotNull(hostile);
        Assert.Equal("www.google.com", hostile!.Host);
        Assert.Equal("x&y=1#frag/../@evil.com:80", Uri.UnescapeDataString(hostile.Query["?q=".Length..]));
        Assert.Equal("", hostile.Fragment);
    }

    [Fact]
    public void PathPlaceholderStaysInThePath()
    {
        var uri = QuicklinkUrl.Resolve("https://www.google.com/maps/search/{query}", "../../evil.com/x?y");
        Assert.NotNull(uri);
        Assert.Equal("www.google.com", uri!.Host);
        Assert.StartsWith("/maps/search/", uri.AbsolutePath);
    }

    [Fact]
    public void EmptySearchTextOpensTheBarePage()
    {
        Assert.Equal("https://www.youtube.com/results?search_query=", QuicklinkUrl.Resolve("https://www.youtube.com/results?search_query={query}", null)!.AbsoluteUri);
        Assert.Equal("https://github.com/", QuicklinkUrl.Resolve("github.com", "ignored")!.AbsoluteUri);
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://moi:secret@exemple.fr")]
    public void ResolveRefusesWhatCheckRefuses(string template) => Assert.Null(QuicklinkUrl.Resolve(template, "x"));

    [Theory]
    [InlineData("https://www.youtube.com/results?search_query={query}", "youtube.com")]
    [InlineData("fr.wikipedia.org/wiki/Paris", "fr.wikipedia.org")]
    [InlineData("javascript:alert(1)", "")]
    public void DisplayHost(string template, string host) => Assert.Equal(host, QuicklinkUrl.DisplayHost(template));

    [Theory]
    [InlineData("github.com", true)]
    [InlineData("https://claude.ai/new", true)]
    [InlineData("exemple.fr/page", true)]
    [InlineData("rapport.pdf", false)]
    [InlineData("notes.txt", false)]
    [InlineData("3.5", false)]
    [InlineData("v1.2", false)]
    [InlineData("bloc notes", false)]
    [InlineData("notepad", false)]
    [InlineData("javascript:alert(1)", false)]
    public void LooksLikeAddress(string text, bool expected) => Assert.Equal(expected, QuicklinkUrl.LooksLikeAddress(text));
}
