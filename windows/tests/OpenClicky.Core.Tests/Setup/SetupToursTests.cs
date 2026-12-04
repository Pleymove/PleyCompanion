// Mission G : la visite d’une fonction configurée après l’accueil. La visite inscrite par la mission qui la possède passe
// avant le repli de l’application ; sans aucune visite, le bouton ouvre la configuration.

using OpenClicky.Core.Setup;

namespace OpenClicky.Core.Tests.Setup;

public sealed class SetupToursTests
{
    [Fact]
    public void ARegisteredTourReplacesTheFallbackUntilDisposed()
    {
        var registry = new SetupTourRegistry();
        var started = new List<string>();
        Assert.False(registry.Has(SetupFeature.AiProvider));
        Assert.False(registry.Start(SetupFeature.AiProvider));

        registry.SetFallback(SetupFeature.AiProvider, () => started.Add("repli"));
        Assert.True(registry.Has(SetupFeature.AiProvider));
        var registration = registry.Register(SetupFeature.AiProvider, () => started.Add("visite IA"));
        Assert.True(registry.Start(SetupFeature.AiProvider));
        registration.Dispose();
        registration.Dispose();
        Assert.True(registry.Start(SetupFeature.AiProvider));
        Assert.Equal(["visite IA", "repli"], started);
    }

    [Fact]
    public void DisposingAnOlderRegistrationKeepsTheNewerOne()
    {
        var registry = new SetupTourRegistry();
        var started = new List<string>();
        var first = registry.Register(SetupFeature.Obsidian, () => started.Add("première"));
        using var second = registry.Register(SetupFeature.Obsidian, () => started.Add("seconde"));
        first.Dispose();
        registry.Start(SetupFeature.Obsidian);
        Assert.Equal(["seconde"], started);
    }

    [Fact]
    public void WithoutAnyTourTheButtonOpensTheConfiguration()
    {
        var registry = new SetupTourRegistry();
        var configured = new List<SetupFeature>();
        var actions = new DelegateSetupActions(configured.Add, registry);
        Assert.False(actions.HasTour(SetupFeature.Sync));
        actions.StartTour(SetupFeature.Sync);
        Assert.Equal([SetupFeature.Sync], configured);
    }
}
