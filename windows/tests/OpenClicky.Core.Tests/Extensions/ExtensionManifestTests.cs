using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Tests.Extensions;

public sealed class ExtensionManifestTests
{
    internal const string Wikipedia = """
    {
      "schema": 1,
      "id": "exemple.wikipedia",
      "name": "Wikipédia",
      "description": "Cherche sur Wikipédia.",
      "version": "1.0.0",
      "icon": "E721",
      "minAppVersion": "0.13.0",
      "permissions": ["web.open", "clipboard.write"],
      "settings": [ { "key": "langue", "label": "Langue", "type": "choice", "default": "fr", "choices": ["fr", "en"] } ],
      "commands": [
        {
          "id": "rechercher",
          "title": "Rechercher sur Wikipédia",
          "keywords": ["wiki"],
          "run": { "type": "openUrl", "url": "https://{setting:langue}.wikipedia.org/w/index.php?search={query}" },
          "actions": [ { "title": "Copier la recherche", "run": { "type": "copyText", "text": "{query}" } } ]
        }
      ]
    }
    """;

    [Fact]
    public void ReadsACompleteManifest()
    {
        var result = ExtensionManifestReader.Read(Wikipedia.Replace("{setting:langue}.wikipedia.org", "fr.wikipedia.org"));
        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
        var manifest = result.Manifest!;
        Assert.Equal("exemple.wikipedia", manifest.Id);
        Assert.Equal("\uE721", manifest.Glyph);
        Assert.Equal([ExtensionPermission.WebOpen, ExtensionPermission.ClipboardWrite], manifest.Permissions);
        Assert.Equal("fr", manifest.Settings.Single().Default);
        var command = manifest.Commands.Single();
        Assert.Equal(["wiki"], command.Keywords);
        Assert.Equal(ExtensionRunKind.OpenUrl, command.Run!.Kind);
        Assert.Single(command.Actions);
    }

    [Fact]
    public void RefusesAPlaceholderInTheHost()
    {
        // The setting would choose the site: the host must be fixed by the manifest.
        var result = ExtensionManifestReader.Read(Wikipedia);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("adresse", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("https://{query}")]
    [InlineData("https://user:pw@exemple.fr/")]
    [InlineData("ms-settings:display")]
    [InlineData("https://exemple.fr/ a")]
    public void RefusesUnsafeAddresses(string url)
    {
        var json = Wikipedia.Replace("https://{setting:langue}.wikipedia.org/w/index.php?search={query}", url);
        Assert.False(ExtensionManifestReader.Read(json).IsValid);
    }

    [Fact]
    public void RefusesUnknownPermissionsAndReservedIds()
    {
        var unknown = ExtensionManifestReader.Read(Wikipedia.Replace("\"web.open\"", "\"shell.run\""));
        Assert.Contains(unknown.Errors, e => e.Contains("shell.run"));
        var reserved = ExtensionManifestReader.Read(Wikipedia.Replace("exemple.wikipedia", "pley.wikipedia"));
        Assert.Contains(reserved.Errors, e => e.Contains("réservés"));
        Assert.True(ExtensionManifestReader.Read(Wikipedia.Replace("exemple.wikipedia", "pley.wikipedia").Replace("{setting:langue}.", "fr."), builtIn: true).IsValid);
    }

    [Fact]
    public void RefusesARunWithoutItsPermission()
    {
        var json = Wikipedia.Replace("\"permissions\": [\"web.open\", \"clipboard.write\"]", "\"permissions\": [\"web.open\"]").Replace("{setting:langue}.", "fr.");
        var result = ExtensionManifestReader.Read(json);
        Assert.Contains(result.Errors, e => e.Contains("clipboard.write"));
    }

    [Fact]
    public void RefusesANewerSchemaAndBrokenJson()
    {
        Assert.Contains(ExtensionManifestReader.Read(Wikipedia.Replace("\"schema\": 1", "\"schema\": 2")).Errors, e => e.Contains("trop récent"));
        Assert.False(ExtensionManifestReader.Read("{ \"schema\": ").IsValid);
        Assert.False(ExtensionManifestReader.Read("[]").IsValid);
        Assert.False(ExtensionManifestReader.Read("").IsValid);
        Assert.False(ExtensionManifestReader.Read(new string(' ', 70 * 1024) + "{}").IsValid);
    }

    [Fact]
    public void RefusesUnknownSettingsInTemplates()
    {
        var json = Wikipedia.Replace("{setting:langue}.wikipedia.org", "fr.wikipedia.org").Replace("\"text\": \"{query}\"", "\"text\": \"{setting:inconnu}\"");
        Assert.Contains(ExtensionManifestReader.Read(json).Errors, e => e.Contains("inconnu"));
    }

    [Theory]
    [InlineData("0.13.0", "0.13.0", true)]
    [InlineData("0.13.0", "0.14.0", true)]
    [InlineData("0.14.0", "0.13.0", false)]
    [InlineData("1.0", "0.99.9", false)]
    [InlineData(null, "0.1.0", true)]
    [InlineData("0.13.0-beta.2", "0.13.0", true)]
    public void ComparesVersions(string? minimum, string app, bool compatible) =>
        Assert.Equal(compatible, ExtensionVersion.IsCompatible(minimum, app));

    [Fact]
    public void FillsTemplatesAndEncodesAddresses()
    {
        var url = ExtensionTemplate.Fill("https://exemple.fr/?q={query}&l={setting:langue}", "a&b=c d", _ => "fr", encode: true);
        Assert.Equal("https://exemple.fr/?q=a%26b%3Dc%20d&l=fr", url);
        Assert.Equal("exemple.fr", ExtensionTemplate.TemplateHost("https://Exemple.fr/{query}"));
        Assert.Equal("a&b", ExtensionTemplate.Fill("{query}", "a&b", _ => "", encode: false));
    }

    [Fact]
    public void BuiltInManifestsAreValid()
    {
        foreach (var manifest in new[]
        {
            BuiltInExtensions.CalculatorManifest, BuiltInExtensions.ClipboardManifest, BuiltInExtensions.NotesManifest,
            BuiltInExtensions.DrawingsManifest, BuiltInExtensions.QuicklinksManifest, BuiltInExtensions.SnippetsManifest,
            BuiltInExtensions.FilesManifest, BuiltInExtensions.SystemManifest, BuiltInExtensions.RoutinesManifest,
        })
        {
            Assert.StartsWith("pley.", manifest.Id);
            Assert.True(ExtensionVersion.TryParse(manifest.Version, out _));
            Assert.NotEmpty(manifest.Permissions);
        }
    }
}
