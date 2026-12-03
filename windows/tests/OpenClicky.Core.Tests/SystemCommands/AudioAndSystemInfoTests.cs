using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.SystemCommands;
using Xunit;

namespace OpenClicky.Core.Tests.SystemCommands;

public sealed class AudioAndSystemInfoTests
{
    private readonly FakeSystemControl control = new();

    [Theory]
    [InlineData("sortie")]
    [InlineData("sortie audio")]
    [InlineData("casq")]
    [InlineData("haut-parleurs")]
    [InlineData("audio output")]
    public void ListingWordsShowEveryOutputCurrentFirst(string text)
    {
        var rows = new AudioOutputsLauncherProvider(control).SearchAsync(new LauncherQuery(text), CancellationToken.None).Result;
        Assert.Equal(2, rows.Count);
        Assert.Equal("Haut-parleurs (Realtek)", rows[0].Title);
        Assert.Equal("Sortie audio actuelle", rows[0].Subtitle);
        Assert.True(rows[0].Score > rows[1].Score);
    }

    [Fact]
    public async Task ADeviceNameIsFoundButScatteredLettersAreNot()
    {
        var provider = new AudioOutputsLauncherProvider(control);
        var rows = await provider.SearchAsync(new LauncherQuery("bluetooth"), CancellationToken.None);
        Assert.Equal("Casque Bluetooth", Assert.Single(rows).Title);
        Assert.Empty(await provider.SearchAsync(new LauncherQuery("crb"), CancellationToken.None));
        Assert.Equal(3, provider.MinimumQueryLength);
    }

    [Fact]
    public async Task ChoosingAnOutputMakesItTheDefaultAndSaysSo()
    {
        var notices = new List<string>();
        var provider = new AudioOutputsLauncherProvider(control);
        var row = (await provider.SearchAsync(new LauncherQuery("casque"), CancellationToken.None)).Single(item => item.Title == "Casque Bluetooth");
        Assert.Equal("audio:{0.0.0}.{headset}", row.Id);
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("")) { Notify = notices.Add });
        Assert.Contains("default-output {0.0.0}.{headset}", control.Calls);
        Assert.Equal("Sortie audio : Casque Bluetooth.", Assert.Single(notices));
        Assert.Equal(row.Id, (await provider.FindAsync(row.Id, CancellationToken.None))!.Id);
        Assert.Null(await provider.FindAsync("audio:gone", CancellationToken.None));
        control.Refuse = true;
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("")) { Notify = notices.Add });
        Assert.Equal("Windows n’a pas accepté ce changement de sortie.", notices[^1]);
    }

    [Theory]
    [InlineData(512L, "512 o")]
    [InlineData(1536L, "1,5 Ko")]
    [InlineData(5L * 1024 * 1024, "5 Mo")]
    [InlineData(34359738368L, "32 Go")]
    [InlineData(1099511627776L, "1 To")]
    public void SizesAreFrench(long bytes, string expected) => Assert.Equal(expected, SystemInfoText.Size(bytes));

    [Fact]
    public void DurationsAndMissingFacts()
    {
        Assert.Equal("1 j 3 h", SystemInfoText.Duration(TimeSpan.FromHours(27.5)));
        Assert.Equal("2 h 5 min", SystemInfoText.Duration(TimeSpan.FromMinutes(125)));
        Assert.Equal("7 min", SystemInfoText.Duration(TimeSpan.FromMinutes(7.9)));
        var facts = SystemInfoText.Facts(new SystemInfoSnapshot { ComputerName = "PC" });
        Assert.Equal("Nom du PC", Assert.Single(facts).Label);
        Assert.Equal("", SystemInfoText.Text(new SystemInfoSnapshot()));
    }

    [Fact]
    public void TheCopiedTextHasOneLinePerFact()
    {
        var text = SystemInfoText.Text(control.Info);
        Assert.Contains("Disque C: : 200 Go libres sur 1 To", text);
        Assert.Contains("Processeur : Processeur de test · 16 processeurs logiques", text);
        Assert.Contains("PleyCompanion : 0.14.0-beta.1", text);
        Assert.Equal(8, text.Split(Environment.NewLine).Length);
    }
}
