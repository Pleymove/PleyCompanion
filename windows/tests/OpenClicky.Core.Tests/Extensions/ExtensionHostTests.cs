using OpenClicky.Core.Extensions;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Extensions;

public sealed class ExtensionHostTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-ext-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class Provider(string id, int order, Func<LauncherQuery, IEnumerable<LauncherItem>> search) : ILauncherProvider
    {
        public string Id => id;
        public int Order => order;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => search(query);
        public bool ClaimsQuery(LauncherQuery query) => query.Keyword == "kw";
        public LauncherItem? Find(string rowId) => rowId == id + ":1" ? Item(id + ":1", "Un") : null;
    }

    private static LauncherItem Item(string id, string title, Action<LauncherInvocation>? run = null) =>
        new(id, title, "", "\uE700", "Test", 80, new LauncherAction("Ouvrir", run ?? (_ => { })));

    private static ExtensionManifest BuiltIn(string id, params ExtensionPermission[] permissions) =>
        BuiltInExtensions.Manifest(id, id, "", "\uE700", permissions);

    private ExtensionHost Host(out LauncherProviderRegistry registry, ExtensionStateStore? state = null, string version = "0.13.0")
    {
        var host = new ExtensionHost(state ?? new ExtensionStateStore(""), new ActionRegistry(), version);
        registry = new LauncherProviderRegistry();
        return host;
    }

    [Fact]
    public void BuiltInProvidersKeepTheirIdOrderAndRows()
    {
        var host = Host(out var registry);
        host.AddBuiltIn(BuiltIn("pley.a"), [new Provider("notes", 20, _ => [Item("notes:1", "Un")])]);
        host.RegisterInto(registry);
        var wrapped = registry.Providers.Single(p => p.Id == "notes");
        Assert.Equal(20, wrapped.Order);
        Assert.Equal("Un", registry.Search(new LauncherQuery("u")).Single().Title);
        Assert.NotNull(registry.Claimant(new LauncherQuery("kw x")));
        Assert.Equal("notes:1", registry.Recall("notes:1", "Un")!.Id);
        Assert.Contains(registry.Providers, p => p.Id == DeclarativeExtensionsProvider.ProviderId);
    }

    [Fact]
    public void ADisabledExtensionDisappearsAtOnceAndComesBack()
    {
        var host = Host(out var registry);
        host.AddBuiltIn(BuiltIn("pley.a"), [new Provider("notes", 20, _ => [Item("notes:1", "Un")])]);
        host.RegisterInto(registry);
        host.Disable("pley.a");
        Assert.Empty(registry.Search(new LauncherQuery("u")));
        Assert.Null(registry.Claimant(new LauncherQuery("kw x")));
        Assert.Null(registry.Recall("notes:1", "Un"));
        Assert.Equal(ExtensionStatus.Disabled, host.Find("pley.a")!.Status);
        Assert.True(host.Enable("pley.a"));
        Assert.Single(registry.Search(new LauncherQuery("u")));
    }

    [Fact]
    public void BuiltInsStayOnWithoutAnyDecisionAndDecisionsPersist()
    {
        var path = Path.Combine(folder, "extensions.json");
        var host = Host(out _, new ExtensionStateStore(path));
        host.AddBuiltIn(BuiltIn("pley.a"));
        host.AddBuiltIn(BuiltIn("pley.b"));
        Assert.True(host.IsActive("pley.a"));
        host.Disable("pley.b");
        var again = Host(out _, new ExtensionStateStore(path));
        again.AddBuiltIn(BuiltIn("pley.a"));
        again.AddBuiltIn(BuiltIn("pley.b"));
        Assert.True(again.IsActive("pley.a"));
        Assert.False(again.IsActive("pley.b"));
    }

    [Fact]
    public void AnUnreadableStateFileIsNeverOverwritten()
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "extensions.json");
        File.WriteAllText(path, "{ cassé");
        var state = new ExtensionStateStore(path);
        Assert.True(state.IsReadOnly);
        var host = Host(out _, state);
        host.AddBuiltIn(BuiltIn("pley.a"));
        host.Disable("pley.a");
        Assert.False(host.IsActive("pley.a"));
        Assert.Equal("{ cassé", File.ReadAllText(path));
    }

    [Fact]
    public void AFailingProviderIsIsolatedThenSuspended()
    {
        var host = Host(out var registry);
        var notices = new List<string>();
        host.Failed += notices.Add;
        host.AddBuiltIn(BuiltIn("pley.bad"), [new Provider("bad", 10, _ => throw new InvalidOperationException("boom"))]);
        host.AddBuiltIn(BuiltIn("pley.good"), [new Provider("good", 20, _ => [Item("good:1", "Bon")])]);
        host.RegisterInto(registry);
        for (var i = 0; i < ExtensionHost.MaxFailures; i++)
            Assert.Equal("Bon", registry.Search(new LauncherQuery("b")).Single().Title);
        Assert.Equal(ExtensionStatus.Suspended, host.Find("pley.bad")!.Status);
        Assert.Single(notices);
        Assert.True(host.Enable("pley.bad"));
        Assert.Equal(ExtensionStatus.Enabled, host.Find("pley.bad")!.Status);
    }

    [Fact]
    public void LazySearchErrorsAreCaughtToo()
    {
        static IEnumerable<LauncherItem> Lazy()
        {
            yield return Item("lazy:1", "Un");
            throw new InvalidOperationException("late");
        }
        var host = Host(out var registry);
        host.AddBuiltIn(BuiltIn("pley.lazy"), [new Provider("lazy", 10, _ => Lazy())]);
        host.RegisterInto(registry);
        Assert.Empty(registry.Search(new LauncherQuery("u")));
        Assert.Equal(ExtensionStatus.Enabled, host.Find("pley.lazy")!.Status);
    }

    [Fact]
    public void ActionsThatThrowDoNotEscapeAndCopiesNeedThePermission()
    {
        var host = Host(out var registry);
        var copied = new List<string>();
        host.AddBuiltIn(BuiltIn("pley.copie", ExtensionPermission.ClipboardWrite), [new Provider("copie", 10, _ => [Item("copie:1", "Copie", i => i.CopyText("ok"))])]);
        host.AddBuiltIn(BuiltIn("pley.muette"), [new Provider("muette", 11, _ => [Item("muette:1", "Muette", i => i.CopyText("secret"))])]);
        host.AddBuiltIn(BuiltIn("pley.boom"), [new Provider("boom", 12, _ => [Item("boom:1", "Boom", _ => throw new IOException())])]);
        host.RegisterInto(registry);
        var invocation = new LauncherInvocation(0, new LauncherQuery("x")) { CopyText = copied.Add };
        foreach (var row in registry.Search(new LauncherQuery("o"))) row.Primary.Run(invocation);
        Assert.Equal(["ok"], copied);
        Assert.NotNull(host.Find("pley.muette")!.LastError);
        Assert.NotNull(host.Find("pley.boom")!.LastError);
    }

    [Fact]
    public void IncompatibleExtensionsStayOff()
    {
        var host = Host(out _, version: "0.12.10");
        host.AddBuiltIn(BuiltIn("pley.a"));
        Assert.Equal(ExtensionStatus.Incompatible, host.Find("pley.a")!.Status);
        Assert.False(host.Enable("pley.a"));
    }

    private void WriteLocal(string id, string json)
    {
        var dir = Path.Combine(folder, "Extensions", id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ExtensionManifestReader.FileName), json);
    }

    private static string Fixed => ExtensionManifestTests.Wikipedia.Replace("{setting:langue}.wikipedia.org", "fr.wikipedia.org");

    [Fact]
    public void LocalExtensionsStartOffAndAskForTheirPermissions()
    {
        WriteLocal("exemple.wikipedia", Fixed);
        WriteLocal("exemple.casse", "{ pas du json");
        WriteLocal("autre.nom", Fixed);
        var host = Host(out var registry);
        host.RegisterInto(registry);
        host.LoadLocal(Path.Combine(folder, "Extensions"));
        Assert.Equal(ExtensionStatus.Disabled, host.Find("exemple.wikipedia")!.Status);
        Assert.Equal(ExtensionStatus.Invalid, host.Find("exemple.casse")!.Status);
        Assert.Contains("dossier", host.Find("autre.nom")!.Errors.Single());
        Assert.Empty(registry.Search(new LauncherQuery("wiki paris")));

        Assert.True(host.Enable("exemple.wikipedia"));
        var row = registry.Search(new LauncherQuery("wiki paris")).Single();
        Assert.Equal("Rechercher sur Wikipédia : paris", row.Title);
        Assert.True(row.IsPrivate);

        // A new version asking for more is turned off until approved.
        WriteLocal("exemple.wikipedia", Fixed.Replace("\"clipboard.write\"]", "\"clipboard.write\", \"notes.write\"]"));
        host.LoadLocal(Path.Combine(folder, "Extensions"));
        var info = host.Find("exemple.wikipedia")!;
        Assert.Equal(ExtensionStatus.NeedsApproval, info.Status);
        Assert.Equal([ExtensionPermission.NotesWrite], info.PendingPermissions);
        Assert.Empty(registry.Search(new LauncherQuery("wiki paris")));
    }

    [Fact]
    public async Task LocalCommandsStayOnTheirSite()
    {
        WriteLocal("exemple.wikipedia", Fixed);
        var host = Host(out var registry);
        var opened = new List<Uri>();
        host.OpenUrl = url => { opened.Add(url); return true; };
        host.RegisterInto(registry);
        host.LoadLocal(Path.Combine(folder, "Extensions"));
        host.Enable("exemple.wikipedia");
        var provider = (DeclarativeExtensionsProvider)registry.Providers.Single(p => p.Id == DeclarativeExtensionsProvider.ProviderId);
        var manifest = host.Find("exemple.wikipedia")!.Manifest!;
        var command = manifest.Commands.Single();
        var result = await provider.RunAsync(manifest, command.Id, command.Run!, "https://evil.example/@x?a=b#c", null);
        Assert.True(result.Succeeded);
        Assert.Equal("fr.wikipedia.org", opened.Single().Host);
        Assert.Contains("evil.example", Uri.UnescapeDataString(opened.Single().Query));

        var copied = new List<string>();
        var copy = await provider.RunAsync(manifest, command.Id, command.Actions.Single().Run, "Paris", copied.Add);
        Assert.True(copy.Succeeded);
        Assert.Equal(["Paris"], copied);
    }

    [Fact]
    public async Task LocalCommandsCanOnlyUseActionsTheyHavePermissionFor()
    {
        const string json = """
        { "schema": 1, "id": "exemple.idee", "name": "Idée", "version": "1.0.0", "permissions": ["notes.write"],
          "commands": [
            { "id": "noter", "title": "Noter une idée", "keywords": ["idee"], "run": { "type": "action", "action": "notes.create", "arguments": { "title": "Idée", "text": "{query}" } } },
            { "id": "ouvrir", "title": "Ouvrir un fichier", "run": { "type": "action", "action": "files.open", "arguments": { "path": "C:\\a.pdf" } } }
          ] }
        """;
        WriteLocal("exemple.idee", json);
        var host = Host(out var registry);
        var created = new List<(string, string)>();
        var services = new BuiltInServices { CreateNote = (title, text) => { created.Add((title, text)); return Task.FromResult(true); } };
        BuiltInExtensions.AddAll(host, services);
        host.RegisterInto(registry);
        host.LoadLocal(Path.Combine(folder, "Extensions"));
        Assert.True(host.Enable("exemple.idee"));
        var provider = (DeclarativeExtensionsProvider)registry.Providers.Single(p => p.Id == DeclarativeExtensionsProvider.ProviderId);
        var manifest = host.Find("exemple.idee")!.Manifest!;
        Assert.True((await provider.RunAsync(manifest, "noter", manifest.Commands[0].Run!, "Un robot", null)).Succeeded);
        Assert.Equal(("Idée", "Un robot"), created.Single());
        var refused = await provider.RunAsync(manifest, "ouvrir", manifest.Commands[1].Run!, "", null);
        Assert.False(refused.Succeeded);
        Assert.Contains("files.read", refused.Message);
    }

    [Fact]
    public void SettingsAreCheckedAndStored()
    {
        WriteLocal("exemple.wikipedia", Fixed);
        var host = Host(out _);
        host.LoadLocal(Path.Combine(folder, "Extensions"));
        Assert.Equal("fr", host.Setting("exemple.wikipedia", "langue"));
        Assert.False(host.SetSetting("exemple.wikipedia", "langue", "de"));
        Assert.True(host.SetSetting("exemple.wikipedia", "langue", "en"));
        Assert.Equal("en", host.Setting("exemple.wikipedia", "langue"));
        Assert.Equal("", host.Setting("exemple.wikipedia", "inconnu"));
    }

    [Fact]
    public void BuiltInActionsFollowTheirExtension()
    {
        var host = Host(out _);
        BuiltInExtensions.AddAll(host, new BuiltInServices());
        Assert.Contains(host.Actions.Available, a => a.Id == "notes.create");
        host.Disable(BuiltInExtensions.Notes);
        Assert.DoesNotContain(host.Actions.Available, a => a.Id == "notes.create");
        Assert.Contains(host.Actions.Validate("notes.create", ActionArguments.Empty), e => e.Contains("désactivée"));
        Assert.Equal(9, host.Extensions.Count(e => e.IsBuiltIn)); // Routines are added by their own module; Pley Tasks is the 9th.
    }
}

public sealed class ExtensionAdoptTests
{
    private sealed class Provider(string id, int order) : ILauncherProvider
    {
        public string Id => id;
        public int Order => order;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) =>
            [new LauncherItem(id + ":1", id, "", "", "T", 50, new LauncherAction("Ouvrir", _ => { }))];
    }

    [Fact]
    public void AdoptWrapsKnownModulesAndKeepsTheOthers()
    {
        var host = new ExtensionHost(new ExtensionStateStore(""), new ActionRegistry(), "0.13.0");
        BuiltInExtensions.AddAll(host, new BuiltInServices());
        var modules = new LauncherProviderRegistry();
        modules.Register(new Provider("notes", 20));
        modules.Register(new Provider(LauncherProviderIds.Calculator, 5));
        modules.Register(new Provider("nouveau", 90));
        var target = new LauncherProviderRegistry();
        host.Adopt(modules, target);
        Assert.Equal(["calculator", "notes", "extensions", "nouveau"], target.Providers.Select(p => p.Id));
        Assert.Equal(3, target.Search(new LauncherQuery("x")).Count);
        host.Disable(BuiltInExtensions.Notes);
        Assert.Equal(["calculator", "nouveau"], target.Search(new LauncherQuery("x")).Select(i => i.Title));
        Assert.Same(modules.Providers.Single(p => p.Id == "nouveau"), target.Providers.Single(p => p.Id == "nouveau"));
    }

    private sealed class PreparingProvider(string id) : ILauncherProvider
    {
        public int Prepared;
        public string Id => id;
        public int Order => 12;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => [];
        public void Prepare() => Prepared++;
    }

    [Fact]
    public void AdoptedModulesAreStillToldTheLauncherIsOpening()
    {
        // The window list refreshes when the launcher opens (WindowsLauncherProvider.Prepare): the wrapper passes it on.
        var host = new ExtensionHost(new ExtensionStateStore(""), new ActionRegistry(), "0.13.0");
        BuiltInExtensions.AddAll(host, new BuiltInServices());
        var modules = new LauncherProviderRegistry();
        var windows = new PreparingProvider("windows");
        modules.Register(windows);
        var target = new LauncherProviderRegistry();
        host.Adopt(modules, target);
        target.Prepare();
        Assert.Equal(1, windows.Prepared);
        host.Disable(BuiltInExtensions.SystemCommands);
        target.Prepare();
        Assert.Equal(1, windows.Prepared);
    }
}

public sealed class ExtensionReviewTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-ext-review-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("null")]
    [InlineData("1.5")]
    [InlineData("[]")]
    public void ASchemaOfTheWrongKindIsOnlyAnInvalidManifest(string schema)
    {
        var json = ExtensionManifestTests.Wikipedia.Replace("\"schema\": 1", $"\"schema\": {schema}").Replace("{setting:langue}.", "fr.");
        Assert.Contains(ExtensionManifestReader.Read(json).Errors, e => e.Contains("schema"));
    }

    [Fact]
    public void OneOddManifestNeverStopsTheOthers()
    {
        void Write(string id, string json)
        {
            Directory.CreateDirectory(Path.Combine(folder, id));
            File.WriteAllText(Path.Combine(folder, id, ExtensionManifestReader.FileName), json);
        }
        Write("exemple.a", ExtensionManifestTests.Wikipedia.Replace("\"schema\": 1", "\"schema\": \"1\""));
        Write("exemple.wikipedia", ExtensionManifestTests.Wikipedia.Replace("{setting:langue}.", "fr."));
        var host = new ExtensionHost(new ExtensionStateStore(""), new ActionRegistry(), "0.13.0");
        host.LoadLocal(folder);
        Assert.Equal(ExtensionStatus.Invalid, host.Find("exemple.a")!.Status);
        Assert.Equal(ExtensionStatus.Disabled, host.Find("exemple.wikipedia")!.Status);
    }

    [Fact]
    public void DecisionsCanBeReadLaterWithoutLosingAny()
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "extensions.json");
        var first = new ExtensionStateStore(path);
        first.Update("pley.a", d => d.Enabled = false);

        var later = new ExtensionStateStore(path, loadNow: false);
        Assert.False(later.IsLoaded);
        Assert.Null(later.Get("pley.a"));
        later.Load();
        Assert.False(later.Get("pley.a")!.Enabled);

        // A change before the file was read keeps what the file held.
        var early = new ExtensionStateStore(path, loadNow: false);
        early.Update("pley.b", d => d.Enabled = false);
        var reread = new ExtensionStateStore(path);
        Assert.False(reread.Get("pley.a")!.Enabled);
        Assert.False(reread.Get("pley.b")!.Enabled);
    }
}
