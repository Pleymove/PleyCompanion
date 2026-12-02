using OpenClicky.Core.Launcher;
using OpenClicky.Core.Sync;
using Xunit;

namespace OpenClicky.Core.Tests.Sync;

public sealed class SyncLauncherProviderTests
{
    private int opened;
    private int synced;
    private bool on;

    private SyncLauncherProvider Provider() => new(() => opened++, () => synced++, () => on);

    private List<LauncherItem> Search(string text) => Provider().Search(new LauncherQuery(text)).ToList();

    [Fact]
    public void SyncOpensTheWindowAndSynchronisesOnlyWhenOn()
    {
        Assert.Equal(["sync:open"], Search("synchro").Select(item => item.Id));
        on = true;
        var items = Search("synchroniser");
        Assert.Contains(items, item => item.Id == "sync:now");
        items.Single(item => item.Id == "sync:now").Primary.Run(new LauncherInvocation(0, new LauncherQuery("synchroniser")));
        Assert.Equal(1, synced);
        Search("pley sync").Single(item => item.Id == "sync:open").Primary.Run(new LauncherInvocation(0, new LauncherQuery("pley sync")));
        Assert.Equal(1, opened);
    }

    [Fact]
    public void NothingForShortOrUnrelatedText()
    {
        on = true;
        Assert.Empty(Search(""));
        Assert.Empty(Search("sy"));
        Assert.Empty(Search("calculatrice"));
        Assert.Null(new SyncLauncherProvider(() => { }, () => { }, () => false).Find("sync:now"));
    }
}
