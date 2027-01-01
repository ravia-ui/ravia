using System.Text.Json;
using Ravia.Cli.Commands;
using Ravia.Cli.Plugins;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Checks what the plugin commands print and return, for people and for scripts.</summary>
public sealed class PluginCommandLineTests
{
    [Theory]
    [InlineData("plugin check --project", "Missing value for '--project'")]
    [InlineData("plugin check -p --json", "Missing value for '-p'")]
    [InlineData("plugin check --platform", "Missing value for '--platform'")]
    [InlineData("plugin check --rid", "Missing value for '--rid'")]
    [InlineData("plugin update --version", "Missing value for '--version'")]
    [InlineData("plugin restore --source --offline", "Missing value for '--source'")]
    [InlineData("plugin check --nope", "Unknown option '--nope'")]
    [InlineData("plugin remove One Two", "Unexpected extra argument 'Two'")]
    [InlineData("plugin check --platform beos", "Unknown platform 'beos'")]
    [InlineData("plugin check --rid osx", "Unsupported runtime identifier 'osx'")]
    [InlineData("plugin check --platform linux --rid osx-arm64", "does not match runtime identifier 'osx-arm64'")]
    [InlineData("plugin remove", "Specify a plugin package ID to remove")]
    [InlineData("plugin verify", "Specify a .nupkg or ravia.plugin.json")]
    [InlineData("plugin nonsense", "Unknown plugin subcommand 'nonsense'")]
    [InlineData("plugin codegen --project", "Missing value for '--project'")]
    [InlineData("plugin codegen --output", "Missing value for '--output'")]
    [InlineData("plugin codegen --nope", "Unknown option '--nope'")]
    [InlineData("plugin codegen one two", "Unexpected extra argument 'two'")]
    [InlineData("add Acme.Tool --project --json", "Missing value for '--project'")]
    [InlineData("add Acme.Tool --version", "Missing value for '--version'")]
    [InlineData("add Acme.Tool --platforms", "Missing value for '--platforms'")]
    [InlineData("add Acme.Tool --adapter", "Missing value for '--adapter'")]
    [InlineData("add Acme.Tool --source", "Missing value for '--source'")]
    [InlineData("add Acme.Tool --adapter linux", "Expected format '<os>=<PackageId>@<Version>'")]
    [InlineData("add Acme.Tool --adapter linux=Acme.Linux", "Expected exact version")]
    [InlineData("add Acme.Tool --adapter linux=Acme.Linux@1.x", "version must be exact SemVer 2.0.0")]
    [InlineData("add Acme.Tool --plugin --nope", "Unknown option '--nope'")]
    [InlineData("add Acme.Tool Acme.Other", "Unexpected extra argument 'Acme.Other'")]
    [InlineData("add --plugin", "Specify a NuGet plugin package ID")]
    public async Task AMistakeIsExplainedAndReturnsTwo(string commandLine, string expected)
    {
        using var workspace = new TempM9c1Dir();

        (int code, string output, string error) = await RunAsync(workspace.Path, commandLine.Split(' '));

        Assert.Equal(2, code);
        Assert.Contains(expected, error, StringComparison.Ordinal);
        Assert.Empty(output);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace.Path));
    }

    [Theory]
    [InlineData("plugin --help", "Usage: ravia plugin <subcommand>")]
    [InlineData("plugin update --help", "Usage: ravia plugin update")]
    [InlineData("plugin codegen --help", "Usage: ravia plugin codegen")]
    [InlineData("add --plugin --help", "Usage: ravia add <PackageId>")]
    public async Task HelpIsPrintedWithoutAnError(string commandLine, string expected)
    {
        using var workspace = new TempM9c1Dir();

        (int code, string output, string error) = await RunAsync(workspace.Path, commandLine.Split(' '));

        Assert.Equal(0, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.Empty(error);
    }

    [Fact]
    public async Task APluginIsAddedListedUpdatedAndRemoved()
    {
        using var feed = new TempM9c1Dir();
        using var workspace = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feed.Path, include250And260: true);
        WriteApp(workspace.Path);
        string config = Path.Combine(workspace.Path, "ravia.plugins.json");

        (int code, string output, string error) = await RunAsync(workspace.Path, "plugin", "list");
        Assert.True(code == 0, error);
        Assert.Contains("No plugins declared in workspace.", output, StringComparison.Ordinal);

        string[] add = ["add", "Acme.BarcodeScanner", "--version", "2.4.0", "--manual", "--optional", "--source", feed.Path];
        (code, output, error) = await RunAsync(workspace.Path, [.. add, "--dry-run"]);
        Assert.True(code == 0, error);
        Assert.StartsWith("[dry-run] ravia plugin add: ok", output, StringComparison.Ordinal);
        Assert.False(File.Exists(config));

        (code, output, error) = await RunAsync(workspace.Path, add);
        Assert.True(code == 0, error);
        Assert.Contains("modified=True", output, StringComparison.Ordinal);
        Assert.Contains("Permissions: Camera", output, StringComparison.Ordinal);
        Assert.Contains("Native assets: dll", output, StringComparison.Ordinal);
        Assert.Contains("ravia.plugins.json", output, StringComparison.Ordinal);
        Assert.Contains(feed.Path, output, StringComparison.Ordinal);

        (code, output, error) = await RunAsync(workspace.Path, "plugin", "list");
        Assert.True(code == 0, error);
        Assert.Contains("Acme.BarcodeScanner 2.4.0 [optional, manual]", output, StringComparison.Ordinal);

        (code, _, error) = await RunAsync(workspace.Path, "plugin", "check", "--source", feed.Path, "--platform", "windows", "--rid", "win-x64");
        Assert.True(code == 0, error);

        string lockFile = Path.Combine(workspace.Path, "ravia.plugins.lock.json");
        string props = Path.Combine(workspace.Path, "ravia.plugins.generated.props");
        string lockBefore = File.ReadAllText(lockFile);
        string propsBefore = File.ReadAllText(props);
        File.Delete(lockFile);
        File.Delete(props);
        (code, _, error) = await RunAsync(workspace.Path, "plugin", "restore", "--source", feed.Path, "--offline");
        Assert.True(code == 0, error);
        Assert.Equal(lockBefore, File.ReadAllText(lockFile));
        Assert.Equal(propsBefore, File.ReadAllText(props));

        (code, _, error) = await RunAsync(workspace.Path, "plugin", "update", "Acme.BarcodeScanner", "--version", "2.5.0", "--source", feed.Path);
        Assert.True(code == 0, error);
        (_, output, _) = await RunAsync(workspace.Path, "plugin", "list", "--json");
        using (JsonDocument list = JsonDocument.Parse(output))
        {
            JsonElement plugin = Assert.Single(list.RootElement.GetProperty("plugins").EnumerateArray());
            Assert.Equal("Acme.BarcodeScanner", plugin.GetProperty("id").GetString());
            Assert.Equal("2.5.0", plugin.GetProperty("version").GetString());
        }

        (code, output, error) = await RunAsync(workspace.Path, "plugin", "remove", "Acme.BarcodeScanner", "--source", feed.Path, "--json");
        Assert.True(code == 0, error);
        using (JsonDocument removed = JsonDocument.Parse(output))
        {
            Assert.True(removed.RootElement.GetProperty("succeeded").GetBoolean());
        }

        (_, output, _) = await RunAsync(workspace.Path, "plugin", "list");
        Assert.Contains("No plugins declared in workspace.", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownPluginSuggestsSimilarPackages()
    {
        using var feed = new TempM9c1Dir();
        using var workspace = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feed.Path);
        WriteApp(workspace.Path);

        (int code, string output, string error) = await RunAsync(
            workspace.Path, "add", "BarcodeScanner", "--plugin", "--source", feed.Path);

        Assert.NotEqual(0, code);
        Assert.Contains("error RAVPLG001", error, StringComparison.Ordinal);
        Assert.Contains("Candidate packages:", error, StringComparison.Ordinal);
        Assert.Contains("- Acme.BarcodeScanner 2.4.0 by Acme Corp [", error, StringComparison.Ordinal);
        Assert.Contains("- Contoso.BarcodeScanner 1.0.0 by Contoso Labs [", error, StringComparison.Ordinal);
        Assert.DoesNotContain(": ok", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(workspace.Path, "ravia.plugins.json")));
    }

    [Fact]
    public async Task VerifyReportsAGoodAndABrokenPlugin()
    {
        using var workspace = new TempM9c1Dir();
        string manifest = Path.Combine(workspace.Path, "ravia.plugin.json");
        File.WriteAllText(manifest, M9PluginTestFeedBuilder.PortableCharts100Manifest);

        (int code, string output, string error) = await RunAsync(workspace.Path, "plugin", "verify", manifest);
        Assert.True(code == 0, error);
        Assert.Contains("ravia plugin verify: ok (Acme.PortableCharts 1.0.0, kind=", output, StringComparison.Ordinal);

        File.WriteAllText(manifest, M9PluginTestFeedBuilder.PortableCharts100Manifest.Replace("\"version\": \"1.0.0\"", "\"version\": \"1.x\"", StringComparison.Ordinal));
        (code, output, error) = await RunAsync(workspace.Path, "plugin", "verify", manifest);
        Assert.NotEqual(0, code);
        Assert.Contains("error RAVPLG002 (version)", error, StringComparison.Ordinal);
        Assert.Empty(output);

        (code, output, _) = await RunAsync(workspace.Path, "plugin", "verify", manifest, "--json");
        Assert.NotEqual(0, code);
        using JsonDocument report = JsonDocument.Parse(output);
        Assert.False(report.RootElement.GetProperty("succeeded").GetBoolean());
        Assert.NotEmpty(report.RootElement.GetProperty("diagnostics").EnumerateArray());
    }

    [Fact]
    public async Task OnlyTheRealCallIsUpgraded()
    {
        using var workspace = new TempM9c1Dir();
        File.WriteAllText(Path.Combine(workspace.Path, "VideoApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <RaviaVersion>0.1.0-alpha.6</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.Video" Version="0.1.0-alpha.6" />
              </ItemGroup>
            </Project>
            """);
        string[] mentions =
        [
            "// builder.UseVideo();",
            "/* builder.UseVideo(); } */",
            "string plain = \"\\\" builder.UseVideo(); }\";",
            "string verbatim = @\"builder.UseVideo(); }\\\";",
            "string raw = \"\"\"\" builder.UseVideo(); \"\"\" } \"\"\"\";",
            "char quote = '\\'', brace = '}', doubleQuote = '\"';",
        ];
        string app = Path.Combine(workspace.Path, "App.cs");
        File.WriteAllText(app, $$"""
            using Ravia;
            using Ravia.Video;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    {{string.Join("\n        ", mentions)}}
                    builder.UseVideo();
                }
            }
            """);

        (int code, string output, string error) = await RunAsync(workspace.Path, "add", "video", "--json");

        Assert.True(code == 0, error);
        string upgraded = File.ReadAllText(app);
        Assert.Contains("builder.UseAppleVideo();", upgraded, StringComparison.Ordinal);
        Assert.All(mentions, mention => Assert.Contains(mention, upgraded, StringComparison.Ordinal));

        // The new call must stand where the old one stood, not be added at the start of the method.
        Assert.True(upgraded.IndexOf("builder.UseAppleVideo();", StringComparison.Ordinal) > upgraded.IndexOf(mentions[^1], StringComparison.Ordinal), upgraded);
        Assert.Contains("Upgraded UseVideo() to platform-conditional", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData(" /local/feed ", "/local/feed")]
    [InlineData("https://user:hunter2@feed.test:8443/v3/index.json", "https://feed.test:8443/v3/index.json")]
    [InlineData("HTTPS://feed.test/v3?flag&page=2&api_key=hunter2", "https://feed.test/v3?flag&page=2&api_key=<redacted>")]
    [InlineData("https://feed.test/v3?key=hunter2", "https://feed.test/v3?key=<redacted>")]
    public void AFeedAddressIsShownWithoutItsSecrets(string? source, string expected) =>
        Assert.Equal(expected, PluginCredentialRedactor.SanitizeFeedSourceForDisplay(source));

    [Theory]
    [InlineData(null, "")]
    [InlineData("GET https://user:hunter2@feed.test/v3 failed", "GET https://<redacted>@feed.test/v3 failed")]
    [InlineData("Authorization: Bearer hunter2.abc", "Authorization: Bearer <redacted>")]
    [InlineData("Authorization: basic aHVudGVyMg==", "Authorization: basic <redacted>")]
    [InlineData("password = hunter2; retry", "password=<redacted>; retry")]
    [InlineData("The tokens were counted", "The tokens were counted")]
    public void MessagesLoseTheirSecrets(string? text, string expected) =>
        Assert.Equal(expected, PluginCredentialRedactor.RedactSecrets(text));

    private static async Task<(int Code, string Output, string Error)> RunAsync(string directory, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] rest = args[1..];
        int code = args[0] == "plugin"
            ? await PluginCommand.RunAsync(rest, output, error, directory)
            : await AddCommand.RunAsync(rest, output, error, directory);
        return (code, output.ToString(), error.ToString());
    }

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
