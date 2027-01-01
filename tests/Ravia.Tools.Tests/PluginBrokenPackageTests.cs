using Ravia.Cli.Plugins;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Checks that broken plugin packages and lock files are refused with a reason and change nothing.</summary>
public sealed class PluginBrokenPackageTests
{
    private const string Digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("missing", "1.0.0", "RAVPLG001", "version '1.0.0' was not found")]
    [InlineData("missing", null, "RAVPLG001", "No package versions found")]
    [InlineData("good", "1.x", "RAVPLG002", "not a valid exact SemVer")]
    [InlineData("no-manifest", "1.0.0", "RAVPLG002", "missing required 'ravia/ravia.plugin.json'")]
    [InlineData("bad-json", "1.0.0", "RAVPLG002", "Invalid package metadata")]
    [InlineData("other-id", "1.0.0", "RAVPLG002", "Package identity mismatch")]
    [InlineData("newer-ravia", "1.0.0", "RAVPLG002", "requires Ravia '>=9.0.0'")]
    [InlineData("newer-ravia", null, "RAVPLG002", "none compatible with workspace Ravia version")]
    [InlineData("cycle", "1.0.0", "RAVPLG002", "Dependency cycle detected")]
    public async Task ABrokenPluginIsNotAdded(string kind, string? version, string code, string message)
    {
        using var feed = new TempM9c1Dir();
        using var workspace = new TempM9c1Dir();
        WriteApp(workspace.Path);
        string manifest = Manifest("Bad.Plugin", "Bad.Plugin.Windows");
        switch (kind)
        {
            case "good":
                Pack(feed, "Bad.Plugin", manifest);
                break;
            case "no-manifest":
                Pack(feed, "Bad.Plugin", null);
                break;
            case "bad-json":
                Pack(feed, "Bad.Plugin", "{");
                break;
            case "other-id":
                Pack(feed, "Bad.Plugin", Manifest("Other.Plugin", "Bad.Plugin.Windows"));
                break;
            case "newer-ravia":
                Pack(feed, "Bad.Plugin", Manifest("Bad.Plugin", "Bad.Plugin.Windows", range: ">=9.0.0"));
                break;
            case "cycle":
                Pack(feed, "Bad.Plugin", manifest, "Bad.Plugin.Windows");
                break;
        }

        await AssertRefusedAsync(feed, workspace, new RaviaPluginAddRequest("Bad.Plugin", workspace.Path, workspace.Path, version), code, message);
    }

    [Theory]
    [InlineData("missing", "RAVPLG001", "was not found on configured feeds")]
    [InlineData("no-manifest", "RAVPLG002", "invalid or missing ravia/ravia.plugin.json")]
    [InlineData("other-id", "RAVPLG002", "does not match requested override")]
    [InlineData("newer-ravia", "RAVPLG002", "requires Ravia '>=9.0.0'")]
    [InlineData("unrelated", "RAVPLG002", "must declare a .nuspec dependency on public plugin 'Acme.BarcodeScanner'")]
    [InlineData("other-os", "RAVPLG004", "does not declare support for OS 'windows'")]
    [InlineData("other-rid", "RAVPLG004", "does not declare exact support for RID 'win-arm64'")]
    public async Task ABrokenReplacementAdapterIsNotAdded(string kind, string code, string message)
    {
        const string Plugin = "Acme.BarcodeScanner";
        const string Adapter = "Bad.Adapter";
        using var feed = new TempM9c1Dir();
        using var workspace = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feed.Path);
        WriteApp(workspace.Path);
        switch (kind)
        {
            case "no-manifest":
                Pack(feed, Adapter, null, Plugin);
                break;
            case "other-id":
                Pack(feed, Adapter, Manifest("Other.Adapter", Adapter), Plugin);
                break;
            case "newer-ravia":
                Pack(feed, Adapter, Manifest(Adapter, Adapter, range: ">=9.0.0"), Plugin);
                break;
            case "unrelated":
                Pack(feed, Adapter, Manifest(Adapter, Adapter));
                break;
            case "other-os":
                Pack(feed, Adapter, Manifest(Adapter, Adapter, os: "linux", rids: "\"linux-arm64\""), Plugin);
                break;
            case "other-rid":
                Pack(feed, Adapter, Manifest(Adapter, Adapter, rids: "\"win-x64\""), Plugin);
                break;
        }

        var request = new RaviaPluginAddRequest(
            Plugin,
            workspace.Path,
            workspace.Path,
            "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["windows"] = new() { Package = Adapter, Version = "1.0.0" },
            });
        await AssertRefusedAsync(feed, workspace, request, code, message);
    }

    [Fact]
    public void AGoodLockFileIsAccepted() =>
        Assert.True(RaviaPluginManifestValidator.ValidateLock(Lock(), Digest).IsValid);

    [Theory]
    [InlineData("schemaVersion", "RAVPLG002")]
    [InlineData("resolverVersion", "RAVPLG002")]
    [InlineData("inputDigest", "RAVPLG002")]
    [InlineData("inputDigest", "RAVPLG005")]
    [InlineData("plugins", "RAVPLG002")]
    [InlineData("plugins[0]", "RAVPLG002")]
    [InlineData("plugins[0].id", "RAVPLG001")]
    [InlineData("plugins[1].id", "RAVPLG003")]
    [InlineData("plugins[0].version", "RAVPLG002")]
    [InlineData("plugins[0].contentHash", "RAVPLG002")]
    [InlineData("plugins[0].adapters", "RAVPLG002")]
    [InlineData("plugins[0].adapters[0]", "RAVPLG002")]
    [InlineData("plugins[0].adapters[0].os", "RAVPLG002")]
    [InlineData("plugins[0].adapters[0].package", "RAVPLG002")]
    [InlineData("plugins[0].adapters[0].version", "RAVPLG002")]
    [InlineData("plugins[0].adapters[0].rids", "RAVPLG002")]
    [InlineData("plugins[0].adapters[1].rids[0]", "RAVPLG003")]
    [InlineData("plugins[0].adapters[0].entryPoint", "RAVPLG006")]
    public void ADamagedLockFileNamesTheBadField(string field, string code)
    {
        RaviaPluginsLockV1 file = Lock();
        RaviaPluginLockEntryV1 entry = file.Plugins![0];
        RaviaPluginLockAdapterV1 adapter = entry.Adapters[0];
        string expectedDigest = Digest;
        switch (field)
        {
            case "schemaVersion": file.SchemaVersion = 2; break;
            case "resolverVersion": file.ResolverVersion = "latest"; break;
            case "inputDigest" when code == "RAVPLG005": expectedDigest = Digest.Replace('0', '1'); break;
            case "inputDigest": file.InputDigest = "sha256:short"; break;
            case "plugins": file.Plugins = null; break;
            case "plugins[0]": file.Plugins[0] = null!; break;
            case "plugins[0].id": entry.Id = "not an id"; break;
            case "plugins[1].id": file.Plugins.Add(Lock().Plugins![0]); break;
            case "plugins[0].version": entry.Version = "1.x"; break;
            case "plugins[0].contentHash": entry.ContentHash = "/Users/someone/cache"; break;
            case "plugins[0].adapters": entry.Adapters = null!; break;
            case "plugins[0].adapters[0]": entry.Adapters[0] = null!; break;
            case "plugins[0].adapters[0].os": adapter.Os = "beos"; break;
            case "plugins[0].adapters[0].package": adapter.Package = "../elsewhere"; break;
            case "plugins[0].adapters[0].version": adapter.Version = "[1.0.0,)"; break;
            case "plugins[0].adapters[0].rids": adapter.Rids = []; break;
            case "plugins[0].adapters[1].rids[0]": entry.Adapters.Add(Lock().Plugins![0].Adapters[0]); break;
            case "plugins[0].adapters[0].entryPoint": adapter.EntryPoint = "not a type"; break;
        }

        RaviaPluginValidationResult result = RaviaPluginManifestValidator.ValidateLock(file, expectedDigest);

        RaviaPluginDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((field, code), (diagnostic.FieldPath, diagnostic.Code));
        if (field == "plugins[0].contentHash")
        {
            Assert.Contains("forbidden local path", diagnostic.Message, StringComparison.Ordinal);
        }
    }

    private static async Task AssertRefusedAsync(
        TempM9c1Dir feed,
        TempM9c1Dir workspace,
        RaviaPluginAddRequest request,
        string code,
        string message)
    {
        string[] before = Files(workspace.Path);

        RaviaPluginCommandReport report = await PluginWorkflowService.CreateDefault().AddAsync(request with { Sources = [feed.Path] });

        Assert.False(report.Succeeded);
        Assert.False(report.Modified);
        Assert.NotEqual(0, report.ExitCode);
        Assert.Contains(report.Diagnostics, d => d.Code == code && d.Message.Contains(message, StringComparison.Ordinal));
        Assert.Equal(before, Files(workspace.Path));
    }

    private static string[] Files(string directory) =>
        [.. Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(static f => $"{f}\n{File.ReadAllText(f)}")];

    private static void Pack(TempM9c1Dir feed, string id, string? manifest, string? dependency = null) =>
        M9PluginTestFeedBuilder.CreateNupkg(
            feed.Path,
            id,
            "1.0.0",
            dependencies: dependency is null ? null : [(dependency, "1.0.0")],
            manifestJson: manifest);

    private static string Manifest(
        string id,
        string package,
        string range = ">=0.1.0-alpha.6 <1.0.0",
        string os = "windows",
        string rids = "\"win-arm64\", \"win-x64\"") =>
        $$"""
        {
          "schemaVersion": 1,
          "id": "{{id}}",
          "version": "1.0.0",
          "kind": "native",
          "raviaVersionRange": "{{range}}",
          "platforms": {
            "{{os}}": {
              "package": "{{package}}",
              "version": "1.0.0",
              "rids": [{{rids}}],
              "entryPoint": "Bad.Plugin.Entry"
            }
          }
        }
        """;

    private static RaviaPluginsLockV1 Lock() => new()
    {
        SchemaVersion = 1,
        ResolverVersion = "1.0.0",
        InputDigest = Digest,
        Plugins =
        [
            new()
            {
                Id = "Acme.Tool",
                Version = "1.0.0",
                ContentHash = Digest,
                Adapters =
                [
                    new()
                    {
                        Os = "windows",
                        Package = "Acme.Tool.Windows",
                        Version = "1.0.0",
                        Rids = ["win-x64"],
                        EntryPoint = "Acme.Tool.Entry",
                    },
                ],
            },
        ],
    };

    private static void WriteApp(string directory) =>
        File.WriteAllText(Path.Combine(directory, "WinApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
            </Project>
            """);
}
