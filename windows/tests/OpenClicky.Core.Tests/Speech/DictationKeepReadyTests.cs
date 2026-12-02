using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class DictationKeepReadyTests
{
    [Theory]
    [InlineData(null, DictationKeepReady.OnTake)]
    [InlineData("", DictationKeepReady.OnTake)]
    [InlineData("take", DictationKeepReady.OnTake)]
    [InlineData("always", DictationKeepReady.Always)]
    [InlineData(" Always ", DictationKeepReady.Always)]
    [InlineData("sometimes", DictationKeepReady.OnTake)]
    public void LoadingOnTheTakeStaysTheDefault(string? stored, DictationKeepReady expected) =>
        Assert.Equal(expected, DictationKeepReadyChoices.FromStored(stored));

    [Fact]
    public void OnlyAlwaysIsStored()
    {
        Assert.Null(DictationKeepReadyChoices.StoredValue(DictationKeepReady.OnTake));
        Assert.Equal("always", DictationKeepReadyChoices.StoredValue(DictationKeepReady.Always));
    }

    [Fact]
    public void TheKeeperLooksAtNoModelUnlessAlwaysIsChosen()
    {
        var asked = 0;
        using var keeper = new DictationKeeper(() => DictationKeepReady.OnTake, () => { asked++; return null; });
        keeper.Tick();
        Assert.Equal(0, asked);
        using var always = new DictationKeeper(() => DictationKeepReady.Always, () => { asked++; return null; });
        always.Tick();
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheKeeperNeverThrows()
    {
        using var keeper = new DictationKeeper(() => throw new InvalidOperationException("settings"), () => null);
        keeper.Tick();
    }
}
