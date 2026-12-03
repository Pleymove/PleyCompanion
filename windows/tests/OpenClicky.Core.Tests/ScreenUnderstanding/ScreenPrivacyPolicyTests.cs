using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Tests.ScreenUnderstanding;

public class ScreenPrivacyPolicyTests
{
    private static OnScreenWindowInfo Window(int handle, string process, string title, PixelRect bounds, bool minimized = false) =>
        new(handle, handle, process, title, "Window", bounds, false, minimized, false, false, handle);

    private static readonly OnScreenWindowInfo Notepad = Window(1, "notepad.exe", "Sans titre - Bloc-notes", new PixelRect(0, 0, 800, 600));
    private static readonly OnScreenWindowInfo KeePass = Window(2, "KeePassXC.exe", "Coffre - KeePassXC", new PixelRect(900, 0, 700, 500));
    private static readonly OnScreenWindowInfo EdgePrivate = Window(3, "msedge.exe", "Nouvel onglet - [InPrivate] - Microsoft Edge", new PixelRect(2560, 0, 1200, 900));
    private static readonly OnScreenWindowInfo EdgeNormal = Window(4, "msedge.exe", "Nouvel onglet - Microsoft Edge", new PixelRect(100, 100, 1200, 900));

    private static ScreenDecision Decide(ScreenPrivacySettings settings, OnScreenWindowInfo? foreground, params OnScreenWindowInfo[] visible) =>
        ScreenPrivacyPolicy.Decide(settings, foreground, visible, []);

    [Fact]
    public void PausedWithholdsEverything()
    {
        Assert.Equal(new ScreenDecision.Withhold(ScreenWithheldReason.Paused), Decide(ScreenPrivacySettings.Default with { Paused = true }, Notepad, Notepad));
    }

    [Fact]
    public void AnExcludedAppInFrontWithholdsTheScreen()
    {
        Assert.Equal(new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp), Decide(ScreenPrivacySettings.Default, KeePass, KeePass, Notepad));
    }

    [Fact]
    public void AnExcludedAppBehindIsMaskedWhole()
    {
        var decision = Assert.IsType<ScreenDecision.Send>(Decide(ScreenPrivacySettings.Default, Notepad, Notepad, KeePass));
        Assert.Equal([KeePass.Bounds], decision.Masks);
    }

    [Fact]
    public void APrivateWindowInFrontIsWithheldAndBehindIsMasked()
    {
        Assert.Equal(new ScreenDecision.Withhold(ScreenWithheldReason.PrivateBrowsing), Decide(ScreenPrivacySettings.Default, EdgePrivate, EdgePrivate));
        var decision = Assert.IsType<ScreenDecision.Send>(Decide(ScreenPrivacySettings.Default, EdgeNormal, EdgeNormal, EdgePrivate, Notepad));
        // On another screen too: the rectangle is masked wherever it is.
        Assert.Equal([EdgePrivate.Bounds], decision.Masks);
    }

    [Fact]
    public void PrivateBrowsingCanBeLeftVisible()
    {
        var settings = ScreenPrivacySettings.Default with { HidePrivateBrowsing = false };
        Assert.IsType<ScreenDecision.Send>(Decide(settings, EdgePrivate, EdgePrivate));
    }

    [Fact]
    public void NamesAreComparedWithoutCaseOrExtension()
    {
        var settings = ScreenPrivacySettings.Default with { ExcludedApps = ["keepassxc"] };
        Assert.True(ScreenPrivacyPolicy.IsExcluded(KeePass, settings));
        Assert.False(ScreenPrivacyPolicy.IsExcluded(Notepad, settings));
        Assert.False(ScreenPrivacyPolicy.IsExcluded(KeePass, ScreenPrivacySettings.Default with { ExcludedApps = [] }));
    }

    [Fact]
    public void PasswordFieldsAreMaskedOnlyWhenAsked()
    {
        var field = new PixelRect(100, 200, 300, 30);
        var masked = Assert.IsType<ScreenDecision.Send>(ScreenPrivacyPolicy.Decide(ScreenPrivacySettings.Default, Notepad, [Notepad], [field, new PixelRect(0, 0, 0, 0)]));
        Assert.Equal([field], masked.Masks);
        var notMasked = Assert.IsType<ScreenDecision.Send>(ScreenPrivacyPolicy.Decide(ScreenPrivacySettings.Default with { MaskPasswordFields = false }, Notepad, [Notepad], [field]));
        Assert.Empty(notMasked.Masks);
    }

    [Fact]
    public async Task PasswordFieldsAreReadOnlyWhenTheScreenIsSentAndTheSettingIsOn()
    {
        var field = new PixelRect(120, 220, 260, 28);
        var reads = 0;
        Task<IReadOnlyList<PixelRect>> Read(CancellationToken _)
        {
            reads++;
            return Task.FromResult<IReadOnlyList<PixelRect>>([field]);
        }

        var sent = Assert.IsType<ScreenDecision.Send>(await ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default, Notepad, [Notepad, KeePass], Read));
        Assert.Equal([KeePass.Bounds, field], sent.Masks);
        Assert.Equal(1, reads);

        Assert.IsType<ScreenDecision.Withhold>(await ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default with { Paused = true }, Notepad, [Notepad], Read));
        Assert.IsType<ScreenDecision.Withhold>(await ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default, KeePass, [KeePass], Read));
        var off = Assert.IsType<ScreenDecision.Send>(await ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default with { MaskPasswordFields = false }, Notepad, [Notepad], Read));
        Assert.Empty(off.Masks);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task AFailedPasswordReadingStillSendsTheOtherMasksAndSaysSo()
    {
        var log = new List<string>();
        var decision = Assert.IsType<ScreenDecision.Send>(await ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default, Notepad, [Notepad, KeePass],
            _ => throw new InvalidOperationException("uia"), log.Add));
        Assert.Equal([KeePass.Bounds], decision.Masks);
        Assert.Contains("screen privacy: password fields unreadable (InvalidOperationException)", log);
    }

    [Fact]
    public async Task ACancelledQuestionStopsTheDecision()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScreenPrivacyPolicy.DecideAsync(ScreenPrivacySettings.Default, Notepad, [Notepad],
            token => Task.FromCanceled<IReadOnlyList<PixelRect>>(token), cancellationToken: cancelled.Token));
    }

    [Fact]
    public async Task AReaderWithoutPasswordSupportFindsNone()
    {
        IFocusedElementReader reader = new NoPasswordReader();
        Assert.Empty(await reader.PasswordFieldsInForegroundWindowAsync());
    }

    private sealed class NoPasswordReader : IFocusedElementReader
    {
        public Task<FocusedFieldSnapshot> SnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(FocusedFieldSnapshot.Unknown);
        public Task<FocusedTextTarget?> FocusedTextTargetAsync(CancellationToken cancellationToken = default) => Task.FromResult<FocusedTextTarget?>(null);
        public Task<bool> StillHasFocusAsync(FocusedTextTarget target, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> NearbyTermsAsync(int limit = 40, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> SelectedTextAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> FocusedBoxTextAsync(int maximumCharacters = 6_000, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<AccessibleControl>> CaptionedControlsInForegroundWindowAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccessibleControl>>([]);
    }

    [Fact]
    public void MinimisedWindowsNeedNoMask()
    {
        var minimised = KeePass with { IsMinimized = true };
        var decision = Assert.IsType<ScreenDecision.Send>(Decide(ScreenPrivacySettings.Default, Notepad, Notepad, minimised));
        Assert.Empty(decision.Masks);
    }

    [Fact]
    public void NoForegroundStillMasksWhatIsVisible()
    {
        var decision = Assert.IsType<ScreenDecision.Send>(Decide(ScreenPrivacySettings.Default, null, KeePass));
        Assert.Equal([KeePass.Bounds], decision.Masks);
    }

    [Fact]
    public void SettingsRoundTripThroughThePreferences()
    {
        var file = Path.Combine(Path.GetTempPath(), $"pley-privacy-{Guid.NewGuid():N}.json");
        try
        {
            var preferences = new Preferences(file);
            Assert.Equal(ScreenPrivacySettings.Default.ExcludedApps, ScreenPrivacySettings.Load(preferences).ExcludedApps);
            var changed = new ScreenPrivacySettings(true, ["Banque.exe"], false, false);
            changed.Save(preferences);
            var loaded = ScreenPrivacySettings.Load(new Preferences(file));
            Assert.True(loaded.Paused);
            Assert.Equal(["Banque.exe"], loaded.ExcludedApps);
            Assert.False(loaded.HidePrivateBrowsing);
            Assert.False(loaded.MaskPasswordFields);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void TheSentencesAreFrench()
    {
        Assert.Equal("Je ne regarde pas votre écran en ce moment.", ScreenPrivacyPolicy.SpokenSentence(ScreenWithheldReason.Paused));
        Assert.Equal("Je ne regarde pas cette application.", ScreenPrivacyPolicy.SpokenSentence(ScreenWithheldReason.ExcludedApp));
    }
}

public class NoScreenPromptTests
{
    [Fact]
    public async Task AWithheldScreenReadsNothingOfTheAppInFront()
    {
        var reads = new List<string>();
        Task<OpenClicky.Core.Answers.WritingTarget?> ReadTarget()
        {
            reads.Add("target");
            return Task.FromResult<OpenClicky.Core.Answers.WritingTarget?>(null);
        }
        Task<string?> ReadSelection()
        {
            reads.Add("selection");
            return Task.FromResult<string?>("mot de passe copié");
        }

        foreach (var reason in Enum.GetValues<ScreenWithheldReason>())
        {
            var (target, selection) = await OpenClicky.Core.Companion.CompanionManager.ReadFrontAppTextAsync(reason, ReadTarget, ReadSelection);
            Assert.Null(target);
            Assert.Null(selection);
        }
        Assert.Empty(reads);

        var (_, shared) = await OpenClicky.Core.Companion.CompanionManager.ReadFrontAppTextAsync(null, ReadTarget, ReadSelection);
        Assert.Equal("mot de passe copié", shared);
        Assert.Equal(["target", "selection"], reads);
    }

    [Fact]
    public void TheFastVoiceIsToldNotToUseEarlierScreenshots()
    {
        var notice = OpenClicky.Core.Companion.CompanionManager.RealtimeNoScreenNotice(ScreenWithheldReason.PrivateBrowsing);
        Assert.StartsWith("L'utilisateur n'a pas partagé son écran pour cette question.", notice);
        Assert.Contains("earlier screenshots no longer show what is on screen", notice);
        Assert.Contains("never click", notice);
        Assert.Contains("\"Je ne regarde pas cette application.\"", notice);
    }

    [Fact]
    public void TheQuestionSaysTheScreenWasNotSharedAndHowToStart()
    {
        var lines = OpenClicky.Core.Companion.CompanionManager.NoScreenPromptLines(ScreenWithheldReason.ExcludedApp);
        Assert.Contains("L'utilisateur n'a pas partagé son écran pour cette question.", lines);
        Assert.Contains("never point", lines);
        Assert.Contains("\"Je ne regarde pas cette application.\"", lines);
    }
}
