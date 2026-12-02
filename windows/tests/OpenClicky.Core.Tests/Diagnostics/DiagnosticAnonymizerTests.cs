using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Core.Tests.Diagnostics;

public class DiagnosticAnonymizerTests
{
    // A made-up profile: the tests never depend on the machine they run on.
    internal static readonly DiagnosticScrubContext Context = new(
        "jdupont",
        "PC-JDUPONT",
        @"C:\Users\jdupont",
        @"C:\Users\jdupont\AppData\Local",
        @"C:\Users\jdupont\AppData\Local\PleyCompanion");

    private static string Scrub(string text) => DiagnosticAnonymizer.Scrub(text, Context);

    [Fact]
    public void NullAndEmptyGiveEmpty()
    {
        Assert.Equal("", DiagnosticAnonymizer.Scrub(null, Context));
        Assert.Equal("", Scrub(""));
    }

    [Fact]
    public void PlainLogTextIsLeftAlone()
    {
        const string line = "launcher: RegisterHotKey failed with 1409, version 0.13.0 on .NET 8.0.428";
        Assert.Equal(line, Scrub(line));
    }

    [Fact]
    public void TheAppFolderBecomesPleyAndKeepsItsNames()
    {
        Assert.Equal(@"voice: loaded %PLEY%\Models\parakeet-tdt\model.onnx",
            Scrub(@"voice: loaded C:\Users\jdupont\AppData\Local\PleyCompanion\Models\parakeet-tdt\model.onnx"));
    }

    [Fact]
    public void FoldersMatchWhateverTheCaseOrSeparator()
    {
        Assert.Equal("log at %PLEY%/Logs/app.log", Scrub("log at c:/users/JDUPONT/appdata/local/pleycompanion/Logs/app.log"));
        // JSON escapes double the backslashes.
        Assert.Equal(@"{""dir"":""%PLEY%\\Logs""}", Scrub(@"{""dir"":""C:\\Users\\jdupont\\AppData\\Local\\PleyCompanion\\Logs""}"));
    }

    [Fact]
    public void ALiteralLocalAppDataAppFolderIsThePleyFolderToo()
    {
        Assert.Equal(@"settings in %PLEY%\shell.json", Scrub(@"settings in %LOCALAPPDATA%\PleyCompanion\shell.json"));
    }

    [Fact]
    public void ProfileSubpathsAreMasked()
    {
        Assert.Equal(@"opened %USERPROFILE%\<chemin>", Scrub(@"opened C:\Users\jdupont\Documents\Rapport secret.docx"));
        Assert.Equal(@"cache %LOCALAPPDATA%\<chemin>", Scrub(@"cache C:\Users\jdupont\AppData\Local\Temp\x.tmp"));
        Assert.Equal("home is %USERPROFILE%", Scrub(@"home is C:\Users\jdupont"));
    }

    [Fact]
    public void APathWithSpacesIsMaskedUpToItsDelimiter()
    {
        Assert.Equal(@"copy ""<chemin>"" done", Scrub(@"copy ""D:\Projets clients\Dupont SA\devis 2026.pdf"" done"));
        Assert.Equal("cannot read <chemin>: access denied", Scrub(@"cannot read D:\Mes documents\notes perso.txt: access denied"));
        Assert.Equal("files: <chemin>, <chemin>", Scrub(@"files: E:\a b\c.txt, F:\d\e f.txt"));
    }

    [Fact]
    public void OtherAbsolutePathsAreMasked()
    {
        Assert.Equal("share <chemin>", Scrub(@"share \\NAS-MAISON\photos\vacances 2026\img.jpg"));
        Assert.Equal("program <chemin>", Scrub(@"program C:\Users\Jean (perso)\Documents\x.exe"));
        Assert.Equal("user <chemin>", Scrub(@"user C:\Users\o'brien\Desktop\plan.txt"));
        Assert.Equal("at Foo() in <chemin>:line 42", Scrub(@"at Foo() in C:\src\PleyCompanion\Foo.cs:line 42"));
    }

    [Fact]
    public void UserAndMachineNamesAreMaskedAsWholeWords()
    {
        Assert.Equal("signed in as <utilisateur> on <machine>", Scrub("signed in as JDupont on pc-jdupont"));
        Assert.Equal("jdupontx stays, <utilisateur> goes", Scrub("jdupontx stays, jdupont goes"));
    }

    [Fact]
    public void ANameThatIsAPlaceholderWordDoesNotEatThePlaceholders()
    {
        var context = Context with { UserName = "chemin", MachineName = "PLEY" };
        var scrubbed = DiagnosticAnonymizer.Scrub(@"C:\Users\jdupont\AppData\Local\PleyCompanion\x and D:\y, by chemin on pley", context);
        Assert.Equal(@"%PLEY%\x and <chemin>, by <utilisateur> on <machine>", scrubbed);
        Assert.True(DiagnosticAnonymizer.LooksClean(scrubbed, context));
    }

    [Fact]
    public void EmailsAreMasked()
    {
        Assert.Equal("contact <e-mail>, cc <e-mail>", Scrub("contact jean.dupont+pley@exemple.fr, cc jdupont@mail.example.co.uk"));
    }

    [Theory]
    [InlineData("key sk-ant-api03-AbCdEf_0123456789-xyz", "key <secret>")]
    [InlineData("key sk-proj-abcdefghijklmnopqrstu", "key <secret>")]
    [InlineData("Authorization: Bearer abc.DEF-123_xyz", "Authorization: Bearer <secret>")]
    [InlineData("x-api-key: ABCDEF123", "x-api-key: <secret>")]
    [InlineData("url?api_key=Zx81&mode=1", "url?api_key=<secret>&mode=1")]
    [InlineData("password=hunter2 user", "password=<secret> user")]
    [InlineData("secret = s3cr3t;", "secret = <secret>;")]
    [InlineData(@"{""apiKey"":""abc123""}", @"{""apiKey"":""<secret>""}")]
    [InlineData("token ghp_0123456789abcdefghijABCDEFGHIJ", "token <secret>")]
    [InlineData("pat github_pat_11ABCDEFG0123456789_abcdefghijk", "pat <secret>")]
    public void SecretsAreMasked(string input, string expected)
    {
        Assert.Equal(expected, Scrub(input));
    }

    [Fact]
    public void JwtIsMasked()
    {
        Assert.Equal("jwt <secret> end",
            Scrub("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U end"));
    }

    [Fact]
    public void LongHexAndRandomBase64AreMasked()
    {
        Assert.Equal("sha <secret>", Scrub("sha da39a3ee5e6b4b0d3255bfef95601890afd80709"));
        Assert.Equal("blob <secret>", Scrub("blob QWxhZGRpbjpvcGVuIHNlc2FtZQ9876543210abcdXYZ=="));
        // Short hex and long plain identifiers are not secrets.
        Assert.Equal("id 0xDEADBEEF", Scrub("id 0xDEADBEEF"));
        Assert.Equal("busy in DownloadableVoiceModelApplyPendingState", Scrub("busy in DownloadableVoiceModelApplyPendingState"));
    }

    [Fact]
    public void PrivateIpv4IsMaskedButVersionsAndLoopbackAreNot()
    {
        Assert.Equal("peer <ip>:8080 failed", Scrub("peer 192.168.1.10:8080 failed"));
        Assert.Equal("dns <ip>.", Scrub("dns 10.0.0.1."));
        Assert.Equal("version 0.13.0 and 8.0.428 and 0.13.0-beta.7", Scrub("version 0.13.0 and 8.0.428 and 0.13.0-beta.7"));
        Assert.Equal("local 127.0.0.1 and 0.0.0.0", Scrub("local 127.0.0.1 and 0.0.0.0"));
        Assert.Equal("Version=8.0.0.0, build 10.0.26100.1", Scrub("Version=8.0.0.0, build 10.0.26100.1"));
        Assert.Equal("bad 300.1.1.1", Scrub("bad 300.1.1.1"));
    }

    [Fact]
    public void Ipv6IsMaskedButLoopbackAndTimesAreNot()
    {
        Assert.Equal("peer <ip> ok", Scrub("peer fe80::1ff:fe23:4567:890a ok"));
        Assert.Equal("peer <ip>", Scrub("peer 2001:0db8:85a3:0000:0000:8a2e:0370:7334"));
        Assert.Equal("loopback ::1", Scrub("loopback ::1"));
        Assert.Equal("2026-12-02 06:40:01.123 ui: ok", Scrub("2026-12-02 06:40:01.123 ui: ok"));
    }

    [Fact]
    public void WhitelistedUrlsKeepTheirHostOnly()
    {
        Assert.Equal("get https://github.com/… ok", Scrub("get https://github.com/Pleymove/PleyCompanion/releases?per_page=10 ok"));
        Assert.Equal("model https://huggingface.co/…", Scrub("model https://huggingface.co/x/y/resolve/main/model.onnx"));
        Assert.Equal("pocket http://127.0.0.1:8123/…", Scrub("pocket http://127.0.0.1:8123/tts"));
        Assert.Equal("host https://api.anthropic.com", Scrub("host https://api.anthropic.com"));
        Assert.Equal("auth https://api.github.com/…", Scrub("auth https://user:pass@api.github.com/repos"));
    }

    [Fact]
    public void PrivateUrlsAreMaskedWhole()
    {
        Assert.Equal("feed <url> failed", Scrub("feed http://192.168.1.10:8080/x failed"));
        Assert.Equal("hermes <url>.", Scrub("hermes https://monserveur.example.net/api."));
        var file = Scrub("file file:///C:/Users/jdupont/Desktop/a.txt");
        Assert.StartsWith("file <url>", file);
        Assert.DoesNotContain("Desktop", file);
    }

    [Fact]
    public void LongQuotesAreMaskedShortOnesKept()
    {
        Assert.Equal("dictated «<texte>» in 2 s", Scrub("dictated \"Bonjour, je voudrais réserver une table pour deux\" in 2 s"));
        Assert.Equal("screen «<texte>»", Scrub("screen « Votre commande numéro 4521 a été expédiée »"));
        Assert.Equal("read «<texte>» done", Scrub("read 'l'école est fermée demain matin à huit heures' done"));
        Assert.Equal("key \"Alt+Space\" and 'short'", Scrub("key \"Alt+Space\" and 'short'"));
        // Apostrophes inside words never open a quote.
        Assert.Equal("l'application n'a pas répondu parce que l'utilisateur l'a fermée",
            Scrub("l'application n'a pas répondu parce que l'utilisateur l'a fermée"));
        // A short pair is consumed and does not pair up with the next quote.
        Assert.Equal("\"a\" then a long sentence that is clearly not quoted \"b\"",
            Scrub("\"a\" then a long sentence that is clearly not quoted \"b\""));
    }

    [Fact]
    public void ScrubbingTwiceChangesNothingMore()
    {
        const string text = @"jdupont on PC-JDUPONT opened C:\Users\jdupont\Documents\x y.txt, mailed a@b.fr from 192.168.0.4 with sk-ant-abc";
        var once = Scrub(text);
        Assert.Equal(once, Scrub(once));
    }

    [Fact]
    public void LooksCleanSpotsWhatIsStillPersonal()
    {
        Assert.False(DiagnosticAnonymizer.LooksClean("hello jdupont", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean("on PC-JDUPONT", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean(@"in C:\Users\jdupont\Desktop", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean(@"in C:\Users\someone\Desktop", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean("mail a.b@example.com", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean("key sk-ant-api03-xyz", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean("Bearer abcdef", Context));
        Assert.False(DiagnosticAnonymizer.LooksClean("sha da39a3ee5e6b4b0d3255bfef95601890afd80709", Context));
        Assert.True(DiagnosticAnonymizer.LooksClean("version 0.13.0, launcher ok", Context));
        Assert.True(DiagnosticAnonymizer.LooksClean("", Context));
    }

    [Fact]
    public void APathStopsBeforeAUrl()
    {
        // The path swallows the words up to the URL (masking too much is the safe side), the URL is still masked.
        Assert.Equal("open <chemin> <url>", Scrub(@"open D:\a b\c.txt from https://monserveur.example.net/api"));
    }

    [Fact]
    public void WhatScrubGivesLooksClean()
    {
        const string text = @"2026-12-02 06:40:01.123 error: jdupont@PC-JDUPONT C:\Users\jdupont\Desktop\a b.txt" + "\n"
                            + "Bearer xyz sk-ant-api03-zz mail jean@exemple.fr eyJabcdef.eyJghijkl.sig "
                            + "https://monserveur.example.net/api 10.1.2.3 \"un très long texte dicté par la personne\"";
        var scrubbed = Scrub(text);
        Assert.True(DiagnosticAnonymizer.LooksClean(scrubbed, Context), scrubbed);
        Assert.DoesNotContain("jdupont", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exemple", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("10.1.2.3", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("monserveur", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("dicté", scrubbed, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyContextStillMasksGenericData()
    {
        var context = new DiagnosticScrubContext(null, null, null, null, null);
        Assert.Equal("<chemin>, by <e-mail>", DiagnosticAnonymizer.Scrub(@"C:\Users\x\y, by x@y.fr", context));
        Assert.True(DiagnosticAnonymizer.LooksClean("anything plain", context));
    }

    [Fact]
    public void TheCurrentContextReadsThisSession()
    {
        var context = DiagnosticScrubContext.Current();
        Assert.False(string.IsNullOrEmpty(context.AppDataDirectory));
    }

    [Theory]
    [InlineData(@"error: cannot open D:\Patients\(VIH).txt", "error: cannot open <chemin>")]
    [InlineData(@"error: cannot open D:\Dossiers\[2026] bilan;v2,final.docx", "error: cannot open <chemin>")]
    [InlineData(@"saved C:\Users\jdupont\Documents\Analyse (confidentiel).pdf", @"saved %USERPROFILE%\<chemin>")]
    [InlineData(@"failed (D:\notes\santé.txt)", "failed (<chemin>)")]
    public void NamesWithParenthesesBracketsAndCommasAreMaskedWhole(string line, string expected)
    {
        var scrubbed = Scrub(line);
        Assert.Equal(expected, scrubbed);
        Assert.True(DiagnosticAnonymizer.LooksClean(scrubbed, Context));
    }

    [Fact]
    public void APathCutShortIsNotClean()
    {
        Assert.False(DiagnosticAnonymizer.LooksClean("cannot open <chemin>(VIH).txt", Context));
        Assert.True(DiagnosticAnonymizer.LooksClean("cannot open <chemin> (2 tries)", Context));
    }

    [Fact]
    public void TheExportOfAPathWithParenthesesKeepsNoPartOfTheName()
    {
        var report = new DiagnosticReport(DateTimeOffset.Now, [],
            [new DiagnosticLogEntry(DateTimeOffset.Now, "notes", @"cannot open D:\Patients\(VIH).txt", 1)]);
        var text = DiagnosticExport.Build(report, Context);
        var json = DiagnosticExport.Build(report, Context, json: true);
        Assert.DoesNotContain("VIH", text);
        Assert.DoesNotContain("VIH", json);
    }
}
