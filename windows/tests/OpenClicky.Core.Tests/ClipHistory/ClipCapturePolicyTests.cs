using OpenClicky.Core.ClipHistory;

namespace OpenClicky.Core.Tests.ClipHistory;

public sealed class ClipCapturePolicyTests
{
    private static readonly ClipCaptureContext Plain = new(false, "notepad.exe", "notepad.exe", "Sans titre - Bloc-notes", TimeSpan.FromMinutes(5));

    private static ClipSkipReason Decide(ClipCapture capture, ClipCaptureContext? context = null, ClipHistorySettings? settings = null, IReadOnlyList<string>? screen = null) =>
        ClipCapturePolicy.Decide(capture, context ?? Plain, settings ?? ClipHistorySettings.Default, screen);

    [Fact]
    public void KeepsOrdinaryText() => Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText("Bonjour à tous")));

    [Fact]
    public void DisabledKeepsNothing() =>
        Assert.Equal(ClipSkipReason.Disabled, Decide(ClipCapture.FromText("x"), settings: ClipHistorySettings.Default with { Enabled = false }));

    [Fact]
    public void WindowsPrivateMarkersWin() =>
        Assert.Equal(ClipSkipReason.MarkedPrivate, Decide(ClipCapture.FromText("motdepasse"), Plain with { IsMarkedPrivate = true }));

    [Fact]
    public void OwnPasteAndRestoreAreIgnoredForAMoment()
    {
        Assert.Equal(ClipSkipReason.OwnPaste, Decide(ClipCapture.FromText("dicté"), Plain with { SinceOwnPaste = TimeSpan.FromMilliseconds(600) }));
        Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText("dicté"), Plain with { SinceOwnPaste = TimeSpan.FromSeconds(2) }));
    }

    [Theory]
    [InlineData("KeePassXC.exe")]
    [InlineData("1password.exe")]
    [InlineData("Bitwarden")]
    [InlineData(@"C:\Program Files\Bitwarden\Bitwarden.exe")]
    public void PasswordManagersAreAlwaysIgnored(string app)
    {
        Assert.Equal(ClipSkipReason.ExcludedApp, Decide(ClipCapture.FromText("x"), Plain with { SourceApp = app }));
        Assert.Equal(ClipSkipReason.ExcludedApp, Decide(ClipCapture.FromText("x"), Plain with { SourceApp = null, ForegroundApp = app }));
    }

    [Fact]
    public void PersonalAndScreenListsAreHonoured()
    {
        var settings = ClipHistorySettings.Default with { ExcludedApps = ["Banque.exe"] };
        Assert.Equal(ClipSkipReason.ExcludedApp, Decide(ClipCapture.FromText("x"), Plain with { SourceApp = "banque.EXE" }, settings));
        Assert.Equal(ClipSkipReason.ExcludedApp, Decide(ClipCapture.FromText("x"), Plain with { SourceApp = "compta.exe" }, screen: ["Compta"]));
        Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText("x"), Plain with { SourceApp = "word.exe" }, settings, ["Compta"]));
    }

    [Fact]
    public void PrivateBrowsingIsIgnoredUnlessTurnedOff()
    {
        var context = Plain with { SourceApp = "msedge.exe", ForegroundApp = "msedge.exe", ForegroundTitle = "Page - [InPrivate] - Microsoft Edge" };
        Assert.Equal(ClipSkipReason.PrivateBrowsing, Decide(ClipCapture.FromText("x"), context));
        Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText("x"), context, ClipHistorySettings.Default with { SkipPrivateBrowsing = false }));
        Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText("x"), context with { ForegroundTitle = "Accueil - Microsoft Edge" }));
    }

    [Fact]
    public void EmptyTooLargeAndImagesOff()
    {
        Assert.Equal(ClipSkipReason.Empty, Decide(ClipCapture.FromText("   \n ")));
        Assert.Equal(ClipSkipReason.TooLarge, Decide(ClipCapture.FromText(new string('a', ClipCapturePolicy.MaxTextLength + 1))));
        var image = new ClipCapture { Kind = ClipKind.Image, Png = [1, 2, 3], ImageWidth = 1, ImageHeight = 1 };
        Assert.Equal(ClipSkipReason.None, Decide(image));
        Assert.Equal(ClipSkipReason.ImagesOff, Decide(image, settings: ClipHistorySettings.Default with { KeepImages = false }));
        Assert.Equal(ClipSkipReason.Empty, Decide(new ClipCapture { Kind = ClipKind.Files, Paths = [] }));
    }

    [Theory]
    [InlineData("ghp_" + "abcdefghijklmnopqrstuvwxyz0123456789AB")]
    [InlineData("sk-ant-api03-abcdefghijklmnopqrstuvwxyz")]
    [InlineData("OPENAI_API_KEY=sk-proj-abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAA\n-----END OPENSSH PRIVATE KEY-----")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    public void SecretsAreSkipped(string text)
    {
        // The shape alone, with no clock in the way (a busy runner once spent the whole limit compiling the search).
        Assert.True(ClipSecrets.LooksLikeSecret(text, ShapeOnly));
        Assert.True(ClipSecrets.LooksLikeSecret(text));
        Assert.Equal(ClipSkipReason.LooksLikeSecret, Decide(ClipCapture.FromText(text)));
        Assert.Equal(ClipSkipReason.None, Decide(ClipCapture.FromText(text), settings: ClipHistorySettings.Default with { SkipSecrets = false }));
    }

    [Theory]
    [InlineData("Le risque est faible, voir sk-12 dans le dossier.")]
    [InlineData("https://github.com/Pleymove/PleyCompanion/pull/21")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("BEGIN PUBLIC KEY")]
    [InlineData("desk-chair-catalogue-2026-blue-edition")]
    public void OrdinaryTextIsNotASecret(string text) => Assert.False(ClipSecrets.LooksLikeSecret(text, ShapeOnly));

    /// <summary>Long enough that the search never runs out of time, so these tests check the shapes only.</summary>
    private static readonly TimeSpan ShapeOnly = TimeSpan.FromMinutes(1);

    [Fact]
    public void ASearchThatRunsOutOfTimeCountsAsASecret()
    {
        // Ordinary text, but far too long to search within one tick: the copy must be refused, never kept unchecked.
        var text = string.Concat(Enumerable.Repeat("compte rendu de la réunion, aucune clé ici. ", 40_000));
        Assert.False(ClipSecrets.LooksLikeSecret(text, ShapeOnly));
        Assert.True(ClipSecrets.LooksLikeSecret(text, TimeSpan.FromTicks(1)));
    }

    [Fact]
    public void EveryReasonHasAFrenchExplanation()
    {
        foreach (var reason in Enum.GetValues<ClipSkipReason>().Where(r => r != ClipSkipReason.None))
            Assert.NotEqual("gardé", ClipCapturePolicy.Explain(reason));
        Assert.Contains("relu", ClipCapturePolicy.Explain(ClipSkipReason.ChangedWhileReading));
    }
}
