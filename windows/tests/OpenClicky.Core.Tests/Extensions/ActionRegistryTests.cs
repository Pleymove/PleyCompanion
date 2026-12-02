using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Tests.Extensions;

public sealed class ActionRegistryTests
{
    private static ActionDefinition Action(string id, ExtensionPermission permission = ExtensionPermission.PleyApp, bool sensitive = false,
        Func<ActionArguments, ActionContext, CancellationToken, Task<ActionResult>>? run = null, params ActionParameter[] parameters) =>
        new(id, "Titre " + id, "", "\uE700", permission, run ?? ((_, _, _) => Task.FromResult(ActionResult.Ok())))
        {
            Parameters = parameters,
            IsSensitive = sensitive,
        };

    [Theory]
    [InlineData(ActionParameterKind.Url, "https://exemple.fr", true)]
    [InlineData(ActionParameterKind.Url, "javascript:alert(1)", false)]
    [InlineData(ActionParameterKind.Url, "file:///C:/a.txt", false)]
    [InlineData(ActionParameterKind.Application, "Visual Studio Code", true)]
    [InlineData(ActionParameterKind.Application, "C:\\Windows\\System32\\cmd.exe", false)]
    [InlineData(ActionParameterKind.Application, "cmd & calc", false)]
    [InlineData(ActionParameterKind.Folder, "C:\\Users\\Moi\\Documents", true)]
    [InlineData(ActionParameterKind.Folder, "Documents", false)]
    [InlineData(ActionParameterKind.Folder, "\\\\?\\C:\\x", false)]
    [InlineData(ActionParameterKind.File, "C:\\Docs\\plan.pdf", true)]
    [InlineData(ActionParameterKind.File, "C:\\Docs\\plan.pdf.exe", false)]
    [InlineData(ActionParameterKind.File, "C:\\Docs\\script.PS1", false)]
    [InlineData(ActionParameterKind.File, "C:\\Docs\\raccourci.lnk", false)]
    [InlineData(ActionParameterKind.File, "C:\\Docs\\x.bat. ", false)]
    [InlineData(ActionParameterKind.Number, "5", true)]
    [InlineData(ActionParameterKind.Number, "500", false)]
    [InlineData(ActionParameterKind.Number, "cinq", false)]
    public void ChecksParameters(ActionParameterKind kind, string value, bool valid)
    {
        var parameter = new ActionParameter("p", "Valeur", kind) { Minimum = 1, Maximum = 60 };
        Assert.Equal(valid, ActionRegistry.CheckParameter(parameter, value) is null);
    }

    [Fact]
    public void RequiredParametersAndUnknownActions()
    {
        var registry = new ActionRegistry();
        registry.Register("ext", Action("a.b", parameters: new ActionParameter("x", "Nom", ActionParameterKind.Text)));
        Assert.Contains("obligatoire", registry.Validate("a.b", ActionArguments.Empty).Single());
        Assert.Empty(registry.Validate("a.b", new ActionArguments(new Dictionary<string, string> { ["x"] = "ok" })));
        Assert.Contains("inconnue", registry.Validate("nope.no", ActionArguments.Empty).Single());
        Assert.Throws<InvalidOperationException>(() => registry.Register("ext", Action("a.b")));
    }

    [Fact]
    public async Task SensitiveActionsNeedAConfirmation()
    {
        var ran = 0;
        var registry = new ActionRegistry();
        registry.Register("ext", Action("files.x", sensitive: true, run: (_, _, _) => { ran++; return Task.FromResult(ActionResult.Ok()); }));
        Assert.False((await registry.RunAsync("files.x", ActionArguments.Empty)).Succeeded);
        Assert.False((await registry.RunAsync("files.x", ActionArguments.Empty, confirm: (_, _) => Task.FromResult(false))).Succeeded);
        Assert.False((await registry.RunAsync("files.x", ActionArguments.Empty, confirm: (_, _) => throw new InvalidOperationException())).Succeeded);
        Assert.Equal(0, ran);
        Assert.True((await registry.RunAsync("files.x", ActionArguments.Empty, confirm: (_, _) => Task.FromResult(true))).Succeeded);
        Assert.Equal(1, ran);
    }

    [Fact]
    public async Task FailuresAndDisabledExtensionsNeverThrow()
    {
        var registry = new ActionRegistry();
        registry.Register("ext", Action("a.boom", run: (_, _, _) => throw new IOException("disque")));
        registry.Register("off", Action("a.off"));
        registry.SetAvailability(id => id != "off");
        var boom = await registry.RunAsync("a.boom", ActionArguments.Empty);
        Assert.False(boom.Succeeded);
        Assert.DoesNotContain("disque", boom.Message);
        Assert.False((await registry.RunAsync("a.off", ActionArguments.Empty)).Succeeded);
        Assert.DoesNotContain(registry.Available, a => a.Id == "a.off");
        Assert.Contains(registry.All, a => a.Id == "a.off");
    }

    [Fact]
    public async Task CancellationIsReported()
    {
        var registry = new ActionRegistry();
        registry.Register("ext", Action("a.wait", run: async (_, _, token) => { await Task.Delay(5000, token); return ActionResult.Ok(); }));
        using var cancel = new CancellationTokenSource(50);
        var result = await registry.RunAsync("a.wait", ActionArguments.Empty, cancellation: cancel.Token);
        Assert.False(result.Succeeded);
        Assert.Equal("Annulé.", result.Message);
    }

    [Fact]
    public void DescribesSteps()
    {
        var registry = new ActionRegistry();
        foreach (var action in BuiltInExtensions.SystemActions(new BuiltInServices())) registry.Register(BuiltInExtensions.SystemCommands, action);
        var arguments = new ActionArguments(new Dictionary<string, string> { ["app"] = "Figma" });
        Assert.Equal("Ouvrir l’application « Figma »", registry.Describe("apps.open", arguments));
        Assert.True(registry.Find("files.open")!.IsSensitive);
        Assert.Contains("inconnue", registry.Describe("x.y", arguments));
    }
}
