using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.SystemCommands;
using Xunit;

namespace OpenClicky.Core.Tests.SystemCommands;

public sealed class SystemCommandsLauncherTests
{
    private readonly FakeSystemControl control = new();
    private readonly SystemCommandsLauncherProvider provider;
    private readonly List<string> notices = [];
    private readonly List<string> queries = [];
    private readonly List<string> copied = [];

    public SystemCommandsLauncherTests() => provider = new SystemCommandsLauncherProvider(control);

    private LauncherInvocation Invocation => new(0, new LauncherQuery(""))
    {
        Notify = notices.Add,
        SetQuery = queries.Add,
        CopyText = copied.Add,
    };

    private List<LauncherItem> Search(string text) => provider.Search(new LauncherQuery(text)).ToList();

    [Fact]
    public void CatalogIdsAreUniqueStableAndPrefixed()
    {
        var ids = SystemCommandCatalog.All.Select(command => command.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.StartsWith("system:", id));
        Assert.Contains("system:lock", ids);
        Assert.All(SystemCommandCatalog.All.Where(command => command.Kind == SystemCommandKind.SettingsPage),
            command => Assert.StartsWith("ms-settings:", command.SettingsAddress));
        Assert.All(SystemCommandCatalog.All, command => Assert.All(command.Keywords, keyword => Assert.Equal(LauncherSearch.Fold(keyword).ToLowerInvariant(), keyword)));
    }

    [Fact]
    public void PermissionsUseTheExtensionRegistryNames()
    {
        string[] known = ["system.session", "system.settings", "system.audio", "system.info", "files.read"];
        Assert.All(SystemCommandCatalog.All, command => Assert.Contains(command.Permission, known));
    }

    [Theory]
    [InlineData("verrouiller", "system:lock")]
    [InlineData("lock", "system:lock")]
    [InlineData("gestionnaire", "system:task-manager")]
    [InlineData("taskmgr", "system:task-manager")]
    [InlineData("parametres reseau", "system:settings-network")]
    [InlineData("wifi", "system:settings-wifi")]
    [InlineData("telechargements", "system:folder-downloads")]
    [InlineData("Téléchargements", "system:folder-downloads")]
    [InlineData("muet", "system:mute")]
    [InlineData("infos", "system:info")]
    [InlineData("casque", "system:audio-output")]
    [InlineData("redemarrer", "system:restart")]
    public void FindsCommandsByTitleOrWordIgnoringAccents(string text, string id) =>
        Assert.Contains(Search(text), item => item.Id == id);

    [Fact]
    public void NothingForAnEmptyQueryAndNoShutdownForShortOnes()
    {
        Assert.Empty(Search(""));
        Assert.DoesNotContain(Search("ar"), item => item.Id is "system:shutdown" or "system:restart" or "system:sign-out" or "system:sleep");
        Assert.DoesNotContain(Search("zzzz"), item => true);
    }

    [Fact]
    public void ScopeKeywordListsEveryCommandOrSearchesAmongThem()
    {
        Assert.True(provider.ClaimsQuery(new LauncherQuery("sys")));
        Assert.True(provider.ClaimsQuery(new LauncherQuery("Système son")));
        Assert.False(provider.ClaimsQuery(new LauncherQuery("syst")));
        Assert.Equal(SystemCommandCatalog.All.Count, Search("sys").Count);
        var scoped = Search("sys wifi");
        Assert.Contains(scoped, item => item.Id == "system:settings-wifi");
        Assert.DoesNotContain(scoped, item => item.Id == "system:lock");
    }

    [Fact]
    public void SensitiveCommandsAreAskedFirstAndTheRecycleBinIsDestructive()
    {
        foreach (var id in new[] { "system:sleep", "system:sign-out", "system:restart", "system:shutdown", "system:empty-recycle-bin" })
        {
            var item = provider.Find(id)!;
            var entry = LauncherActions.Menu(item)[0];
            Assert.NotNull(entry.Confirm);
        }
        Assert.True(LauncherActions.Menu(provider.Find("system:empty-recycle-bin")!)[0].IsDestructive);
        Assert.Null(LauncherActions.Menu(provider.Find("system:lock")!)[0].Confirm);
        Assert.Equal("Redémarrer", LauncherActions.Menu(provider.Find("system:restart")!)[0].Confirm!.Accept);
    }

    [Fact]
    public void RunningACommandCallsWindowsOnce()
    {
        provider.Find("system:lock")!.Primary.Run(Invocation);
        provider.Find("system:settings-network")!.Primary.Run(Invocation);
        provider.Find("system:folder-documents")!.Primary.Run(Invocation);
        provider.Find("system:task-manager")!.Primary.Run(Invocation);
        Assert.Equal(["lock", "settings ms-settings:network-status", "folder Documents", "task-manager"], control.Calls);
    }

    [Fact]
    public void SlowCommandsRunOffTheCallingThread()
    {
        var queued = new List<Action>();
        var slow = new SystemCommandsLauncherProvider(control, background: work => { queued.Add(work); return Task.CompletedTask; });
        slow.Find("system:empty-recycle-bin")!.Primary.Run(Invocation);
        slow.Find("system:sleep")!.Primary.Run(Invocation);
        Assert.Empty(control.Calls);
        Assert.Equal(2, queued.Count);
        foreach (var work in queued) work();
        Assert.Equal(["empty-bin", "sleep"], control.Calls);

        // A failure on the worker is logged, never thrown into the pool.
        var logged = new List<string>();
        control.Throw = true;
        var failing = new SystemCommandsLauncherProvider(control, logged.Add, work => { work(); return Task.CompletedTask; });
        failing.Find("system:empty-recycle-bin")!.Primary.Run(Invocation);
        Assert.Single(logged);
    }

    [Theory]
    [InlineData("vol 40", 40)]
    [InlineData("volume 100", 100)]
    [InlineData("Volume 5 %", 5)]
    [InlineData("son 0", 0)]
    [InlineData("vol 101", null)]
    [InlineData("vol", null)]
    [InlineData("volume fort", null)]
    public void ParsesAVolumeLevel(string text, int? expected) => Assert.Equal(expected, SystemCommandsLauncherProvider.ParseVolume(text));

    [Fact]
    public void TypedVolumeSetsItAndSaysSo()
    {
        var row = Search("vol 40").First();
        Assert.Equal("Régler le volume à 40 %", row.Title);
        Assert.True(row.IsPrivate);
        Assert.True(row.Primary.KeepOpen);
        row.Primary.Run(Invocation);
        Assert.Equal(40, control.Volume);
        Assert.Equal("Volume : 40 %.", Assert.Single(notices));
    }

    [Theory]
    [InlineData(37, 10, 40)]
    [InlineData(40, 10, 50)]
    [InlineData(37, -10, 30)]
    [InlineData(40, -10, 30)]
    [InlineData(95, 10, 100)]
    [InlineData(3, -10, 0)]
    public void VolumeStepsSnapToTheGrid(int current, int step, int expected) =>
        Assert.Equal(expected, SystemCommandsLauncherProvider.NextVolume(current, step));

    [Fact]
    public void VolumeStepsAndMuteKeepTheLauncherOpenAndReport()
    {
        var up = provider.Find("system:volume-up")!;
        Assert.True(up.Primary.KeepOpen);
        up.Primary.Run(Invocation);
        Assert.Equal(40, control.Volume);
        provider.Find("system:mute")!.Primary.Run(Invocation);
        Assert.True(control.Muted);
        provider.Find("system:mute")!.Primary.Run(Invocation);
        Assert.False(control.Muted);
        Assert.Equal(["Volume : 40 %.", "Son coupé.", "Son réactivé."], notices);
    }

    [Fact]
    public void NoOutputOrAFailureIsSaidNotThrown()
    {
        control.Volume = null;
        provider.Find("system:volume-down")!.Primary.Run(Invocation);
        Assert.Equal("Aucune sortie audio n’a été trouvée.", Assert.Single(notices));
        control.Throw = true;
        var logged = new List<string>();
        new SystemCommandsLauncherProvider(control, logged.Add).Find("system:mute")!.Primary.Run(Invocation);
        Assert.Equal("La commande n’a pas pu aboutir.", notices[^1]);
        Assert.Single(logged);
    }

    [Fact]
    public void ChoosingAnOutputListsTheOutputs()
    {
        provider.Find("system:audio-output")!.Primary.Run(Invocation);
        Assert.Equal(AudioOutputsLauncherProvider.ListQuery, Assert.Single(queries));
    }

    [Fact]
    public async Task SystemInformationIsCopiedAndPreviewedOffTheUiThread()
    {
        var info = provider.Find("system:info")!;
        Assert.NotNull(info.LoadPreview);
        var preview = await info.LoadPreview!(CancellationToken.None);
        Assert.Contains(preview!.Facts, fact => fact.Label == "Windows" && fact.Value == "Windows 11 Pro 24H2 (build 26100.2314)");
        info.Primary.Run(Invocation);
        Assert.Contains("Mémoire : 32 Go · 20 Go disponibles", Assert.Single(copied));
        info.Secondary!.Run(Invocation);
        Assert.Contains("settings ms-settings:about", control.Calls);
    }

    [Fact]
    public void FindReturnsCatalogRowsOnly()
    {
        Assert.Equal("Verrouiller la session", provider.Find("system:lock")!.Title);
        Assert.Null(provider.Find("system:nope"));
        Assert.Null(provider.Find("system:volume-set"));
    }
}
