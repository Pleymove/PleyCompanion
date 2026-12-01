using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Snippets;
using Xunit;

namespace OpenClicky.Core.Tests.Snippets;

/// <summary>A fake desktop: one target window (pid 200) and PleyCompanion (pid 100).</summary>
internal sealed class FakeDesktop
{
    public const int OwnPid = 100;
    public const nint Target = 0x1234;
    public const nint Other = 0x5678;
    public const nint OwnWindow = 0x9999;

    public nint Foreground = Target;
    public FocusedFieldSnapshot Focus = new() { Role = "Edit", IsEditable = true, ProcessId = 200, AppProcessName = "notepad.exe" };
    public TextInsertionOutcome PasteOutcome = TextInsertionOutcome.Typed;
    public readonly List<string> Pasted = [];
    public readonly List<string> Copied = [];
    /// <summary>Polls before the target comes back in front (the launcher is still hiding).</summary>
    public int PollsBeforeTargetReturns;

    public SnippetDeliveryHost Host => new()
    {
        ForegroundWindow = () => PollsBeforeTargetReturns-- > 0 ? OwnWindow : Foreground,
        ProcessIdOfWindow = window => window == OwnWindow ? OwnPid : 200,
        ReadFocusedFieldAsync = _ => Task.FromResult(Focus),
        Paste = text => { Pasted.Add(text); return PasteOutcome; },
        CopyToClipboard = Copied.Add,
        OwnProcessId = OwnPid,
        Delay = (_, _) => Task.CompletedTask,
        Now = () => new DateTimeOffset(2026, 12, 1, 8, 5, 0, TimeSpan.FromHours(1)),
    };
}

public sealed class SnippetDeliveryTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "pley-snippets-" + Guid.NewGuid().ToString("N"));
    private readonly SnippetStore store;
    private readonly FakeDesktop desktop = new();
    private readonly Snippet snippet;

    public SnippetDeliveryTests()
    {
        store = new SnippetStore(Path.Combine(directory, "snippets.json"));
        snippet = store.Add(new SnippetDraft("Lettre", "Le {date}\nBonjour")).Snippet!;
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private Task<SnippetDeliveryResult> Deliver(SnippetDeliveryMode mode = SnippetDeliveryMode.Insert, nint target = FakeDesktop.Target) =>
        new SnippetDelivery(store, desktop.Host).DeliverAsync(snippet, target, mode);

    [Fact]
    public async Task InsertsIntoTheTargetWithPlaceholdersAndWindowsLineBreaks()
    {
        var result = await Deliver();
        Assert.Equal(SnippetDeliveryOutcome.Inserted, result.Outcome);
        Assert.Equal(["Le 01/12/2026\r\nBonjour"], desktop.Pasted);
        Assert.Empty(desktop.Copied);
        Assert.Equal(1, store.Get(snippet.Id)!.UseCount);
    }

    [Fact]
    public async Task CopyNeverPastes()
    {
        var result = await Deliver(SnippetDeliveryMode.Copy);
        Assert.Equal(SnippetDeliveryOutcome.Copied, result.Outcome);
        Assert.Empty(desktop.Pasted);
        Assert.Single(desktop.Copied);
    }

    [Fact]
    public async Task WaitsForTheTargetToComeBackInFront()
    {
        desktop.PollsBeforeTargetReturns = 3;
        Assert.Equal(SnippetDeliveryOutcome.Inserted, (await Deliver()).Outcome);
    }

    [Fact]
    public async Task AnotherWindowInFrontGetsNothing()
    {
        desktop.Foreground = FakeDesktop.Other;
        var result = await Deliver();
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Empty(desktop.Pasted);
        Assert.Single(desktop.Copied);
        Assert.Contains("n’est plus au premier plan", result.Message);
    }

    [Fact]
    public async Task NoTargetOrOurOwnWindowGetsNothing()
    {
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, (await Deliver(target: 0)).Outcome);
        desktop.Foreground = FakeDesktop.OwnWindow;
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, (await Deliver(target: FakeDesktop.OwnWindow)).Outcome);
        Assert.Empty(desktop.Pasted);
    }

    [Fact]
    public async Task APasswordFieldGetsNothing()
    {
        desktop.Focus = desktop.Focus with { IsSecure = true, IsEditable = false };
        var result = await Deliver();
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Contains("mot de passe", result.Message);
        Assert.Empty(desktop.Pasted);
    }

    [Fact]
    public async Task SomethingThatIsNotATextBoxGetsNothing()
    {
        desktop.Focus = desktop.Focus with { Role = "Button", IsEditable = false };
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, (await Deliver()).Outcome);
        Assert.Empty(desktop.Pasted);
    }

    [Fact]
    public async Task AnAppThatSaysNothingAboutItsFocusIsPastedInLikeDictation()
    {
        desktop.Focus = FocusedFieldSnapshot.Unknown;
        Assert.Equal(SnippetDeliveryOutcome.Inserted, (await Deliver()).Outcome);
    }

    [Fact]
    public async Task AnElevatedAppLeavesTheTextOnTheClipboard()
    {
        desktop.PasteOutcome = TextInsertionOutcome.LeftOnClipboard;
        var result = await Deliver();
        Assert.Equal(SnippetDeliveryOutcome.CopiedInstead, result.Outcome);
        Assert.Contains("administrateur", result.Message);
    }

    [Fact]
    public void LauncherProviderListsSnippetsAndCommands()
    {
        store.Add(new SnippetDraft("Signature", "Cordialement", Abbreviation: ";sig", IsFavorite: true));
        var provider = new SnippetLauncherProvider(store, new SnippetDelivery(store, desktop.Host), _ => { }, () => { });
        Assert.Equal("snippets", provider.Id);
        Assert.Equal(40, provider.Order);

        var exact = provider.Search(new LauncherQuery(";sig")).First();
        Assert.Equal(100, exact.Score);
        Assert.Equal("Extraits", exact.Category);
        Assert.StartsWith("snippets:", exact.Id);
        Assert.Equal("Insérer", exact.Primary.Hint);
        Assert.Equal("Copier", exact.Secondary!.Hint);

        // Nothing typed: the favourite only, and no command.
        Assert.Equal(["Signature"], provider.Search(new LauncherQuery("")).Select(item => item.Title));
        // "extrait": every snippet, plus the two commands.
        var scoped = provider.Search(new LauncherQuery("extrait")).Select(item => item.Title).ToArray();
        Assert.Contains("Lettre", scoped);
        Assert.Contains("Signature", scoped);
        Assert.Contains("Gérer les extraits", scoped);
        Assert.Contains("Nouvel extrait", scoped);
        // A stray letter does not bring the commands up.
        Assert.DoesNotContain(provider.Search(new LauncherQuery("e")), item => item.Id == "snippets:manage");
        Assert.Contains(provider.Search(new LauncherQuery("gerer les")), item => item.Id == "snippets:manage");
    }

    [Fact]
    public async Task LauncherProviderInsertsIntoTheInvocationTarget()
    {
        var provider = new SnippetLauncherProvider(store, new SnippetDelivery(store, desktop.Host), _ => { }, () => { });
        var delivered = new TaskCompletionSource<SnippetDeliveryResult>();
        provider.Delivered += result => delivered.TrySetResult(result);
        var item = provider.Search(new LauncherQuery("lettre")).First();
        item.Primary.Run(new LauncherInvocation(FakeDesktop.Target, new LauncherQuery("lettre")));
        Assert.Equal(SnippetDeliveryOutcome.Inserted, (await delivered.Task).Outcome);
        Assert.Single(desktop.Pasted);
    }

    [Fact]
    public void TheLauncherFindsARenamedSnippetAgainByItsId()
    {
        var provider = new SnippetLauncherProvider(store, new SnippetDelivery(store, desktop.Host), _ => { }, () => { });
        var item = provider.Search(new LauncherQuery("lettre")).First();
        var id = Guid.Parse(item.Id["snippets:".Length..]);
        store.Update(id, new SnippetDraft("Courrier type", "Madame, Monsieur"));
        Assert.Equal("Courrier type", provider.Find(item.Id)!.Title);
        store.Delete(id);
        Assert.Null(provider.Find(item.Id));
        Assert.Null(provider.Find("snippets:manage"));
        Assert.Null(provider.Find("notes:1"));
    }

    [Fact]
    public void TheIndexFollowsTheStore()
    {
        var provider = new SnippetLauncherProvider(store, new SnippetDelivery(store, desktop.Host), _ => { }, () => { });
        Assert.Empty(provider.Search(new LauncherQuery("adresse")));
        store.Add(new SnippetDraft("Adresse", "1 rue de la Paix"));
        Assert.Single(provider.Search(new LauncherQuery("adresse")));
    }

    [Fact]
    public void TheActionMenuEditsStarsAndDeletesTheSnippet()
    {
        var opened = new List<Guid?>();
        var provider = new SnippetLauncherProvider(store, new SnippetDelivery(store, desktop.Host), opened.Add, () => { });
        var item = provider.Search(new LauncherQuery("lettre")).First();
        var id = Guid.Parse(item.Id["snippets:".Length..]);
        var menu = LauncherActions.Menu(item);
        Assert.Equal(["Insérer", "Copier", "Modifier", "Ajouter aux favoris", "Supprimer l’extrait"], menu.Select(entry => entry.Title));
        var invocation = new LauncherInvocation(FakeDesktop.Target, new LauncherQuery("lettre"));

        LauncherActions.Find(menu, LauncherShortcut.Edit)!.Action.Run(invocation);
        Assert.Equal([id], opened);
        LauncherActions.Find(menu, LauncherShortcut.Favorite)!.Action.Run(invocation);
        Assert.True(store.Get(id)!.IsFavorite);
        var delete = LauncherActions.Find(LauncherActions.Menu(provider.Search(new LauncherQuery("lettre")).First()), LauncherShortcut.Delete)!;
        Assert.True(delete.IsDestructive);
        Assert.StartsWith("Supprimer l’extrait « ", delete.Confirm!.Question);
        delete.Action.Run(invocation);
        Assert.Null(store.Get(id));
        Assert.Empty(desktop.Pasted);
    }
}

public class AbbreviationMatcherTests
{
    private static Snippet Make(string abbreviation) => new() { Id = Guid.NewGuid(), Title = abbreviation, Content = "x", Abbreviation = abbreviation };

    private static AbbreviationMatcher Matcher(params string[] abbreviations)
    {
        var matcher = new AbbreviationMatcher();
        matcher.SetSnippets(abbreviations.Select(Make));
        return matcher;
    }

    private static SnippetExpansionCandidate? Type(AbbreviationMatcher matcher, string text)
    {
        SnippetExpansionCandidate? last = null;
        foreach (var character in text) last = matcher.OnCharacters(character.ToString()) ?? last;
        return last;
    }

    [Fact]
    public void ExpandsAtTheStartAndAfterASpace()
    {
        var matcher = Matcher(";sig");
        Assert.Equal(4, Type(matcher, ";sig")!.CharactersToErase);
        Assert.NotNull(Type(matcher, "Merci ;sig"));
        Assert.NotNull(Type(matcher, "fin.\n;sig"));
    }

    [Fact]
    public void DoesNotExpandInsideAWord()
    {
        Assert.Null(Type(Matcher("adr"), "cadre"));
        Assert.Null(Type(Matcher("adr"), "padr"));
    }

    [Fact]
    public void ALongerAbbreviationWinsOverItsEnding()
    {
        var candidate = Type(Matcher("sig", ";sig"), " ;sig");
        Assert.Equal(";sig", candidate!.Abbreviation);
    }

    [Fact]
    public void BackspaceCorrectsWhatWasTyped()
    {
        var matcher = Matcher("adr");
        Assert.Null(Type(matcher, " adx"));
        matcher.OnBackspace();
        Assert.NotNull(matcher.OnCharacters("r"));
    }

    [Fact]
    public void AfterBackspacingPastTheStartTheBoundaryIsUnknown()
    {
        var matcher = Matcher("adr");
        matcher.OnBackspace();
        Assert.Null(Type(matcher, "adr"));
    }

    [Fact]
    public void ABreakForgetsWhatWasTyped()
    {
        var matcher = Matcher("adr");
        Type(matcher, " ad");
        matcher.Break();
        Assert.Null(Type(matcher, "r"));
        Assert.NotNull(Type(matcher, " adr"));
    }

    [Fact]
    public void LoseDoesNotCountTheStartAsABoundary()
    {
        var matcher = Matcher("adr");
        matcher.Lose();
        Assert.Null(Type(matcher, "adr"));
        Assert.NotNull(Type(matcher, " adr"));
    }

    [Fact]
    public void LongTypingKeepsOnlyWhatMatters()
    {
        var matcher = Matcher("adr");
        Type(matcher, new string('x', 500));
        Assert.True(matcher.Typed.Length <= 4);
        Assert.Null(Type(matcher, "adr"));
        Assert.NotNull(Type(matcher, " adr"));
    }

    [Fact]
    public void AfterAnExpansionItStartsOver()
    {
        var matcher = Matcher("ab");
        Assert.NotNull(Type(matcher, "ab"));
        Assert.Equal("", matcher.Typed);
    }

    [Fact]
    public void AccentedAbbreviationsCountTextElements()
    {
        var candidate = Type(Matcher("é1"), " é1");
        Assert.Equal(2, candidate!.CharactersToErase);
    }

    [Fact]
    public void WithoutAbbreviationsNothingIsFollowed()
    {
        var matcher = new AbbreviationMatcher();
        matcher.SetSnippets([new Snippet { Title = "t", Content = "c" }]);
        Assert.False(matcher.HasAbbreviations);
        Assert.Null(Type(matcher, "anything"));
        Assert.Equal("", matcher.Typed);
    }
}

public class SnippetExpansionGuardTests
{
    private static readonly FocusedFieldSnapshot Field = new()
    {
        Role = "Edit", IsEditable = true, ProcessId = 200, AppProcessName = "notepad.exe", Value = "Merci ;sig", SelectionStart = 10, SelectionLength = 0,
    };

    private static SnippetExpansionRefusal Decide(FocusedFieldSnapshot focus, bool enabled = true, string? processWhenTyped = null) =>
        SnippetExpansionGuard.Decide(enabled, focus, ";sig", ownProcessId: 100, processWhenTyped);

    [Fact]
    public void ANormalTextBoxExpands() => Assert.Equal(SnippetExpansionRefusal.None, Decide(Field));

    [Fact]
    public void OffByDefault()
    {
        Assert.False(SnippetPreferences.ExpansionEnabledDefault);
        Assert.Equal(SnippetExpansionRefusal.Disabled, Decide(Field, enabled: false));
    }

    [Fact]
    public void Refusals()
    {
        Assert.Equal(SnippetExpansionRefusal.OwnApp, Decide(Field with { ProcessId = 100 }));
        Assert.Equal(SnippetExpansionRefusal.ExcludedApp, Decide(Field with { AppProcessName = "KeePassXC.exe" }));
        Assert.Equal(SnippetExpansionRefusal.PasswordField, Decide(Field with { IsSecure = true }));
        Assert.Equal(SnippetExpansionRefusal.NotATextBox, Decide(Field with { Role = "Button", IsEditable = false }));
        Assert.Equal(SnippetExpansionRefusal.NotATextBox, Decide(FocusedFieldSnapshot.Unknown));
        Assert.Equal(SnippetExpansionRefusal.AppChanged, Decide(Field, processWhenTyped: "winword.exe"));
    }

    [Fact]
    public void TheTextBeforeTheCaretMustBeTheAbbreviationWhenItCanBeRead()
    {
        Assert.Equal(SnippetExpansionRefusal.TextBeforeCaretDiffers, Decide(Field with { SelectionStart = 3 }));
        Assert.Equal(SnippetExpansionRefusal.TextBeforeCaretDiffers, Decide(Field with { SelectionLength = 2 }));
        Assert.Equal(SnippetExpansionRefusal.None, Decide(Field with { Value = null, SelectionStart = null }));
    }
}
