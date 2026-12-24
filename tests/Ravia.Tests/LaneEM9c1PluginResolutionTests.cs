using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Cli.Plugins;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneEM9c1PluginResolutionTests
{
    private sealed class FakeEnv : IDoctorEnvironment
    {
        public bool IsMacOS { get; init; }
        public bool IsLinux { get; init; }
        public bool IsWindows { get; init; }
        public string OsDisplayName { get; init; } = "Linux";
        public Architecture ProcessArchitecture { get; init; } = Architecture.Arm64;
        public string HomeDirectory { get; init; } = "/nonexistent-home";
        public Dictionary<string, string> EnvVars { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetEnvironmentVariable(string name) =>
            EnvVars.TryGetValue(name, out string? v) ? v : null;

        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }

    // MF1: Cross-OS lock/props byte identity, selected-target zero-fetch inactive override reuse,
    // fail-closed unverified inactive override, and repeat idempotence.
    [Fact]
    public async Task MF1_CrossOsDeterminism_InactiveOverrideLockReuse_AndRepeatIdempotence()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);

        using var ws1 = new TempM9c1Dir();
        using var ws2 = new TempM9c1Dir();
        CreateSplitPerOsWorkspace(ws1.Path, includeLinux: true);
        CreateSplitPerOsWorkspace(ws2.Path, includeLinux: true);

        var macEnv = new FakeEnv { IsMacOS = true, OsDisplayName = "macOS", ProcessArchitecture = Architecture.Arm64 };
        var winEnv = new FakeEnv { IsWindows = true, OsDisplayName = "Windows", ProcessArchitecture = Architecture.X64 };

        var svc1 = new PluginWorkflowService(new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: macEnv), macEnv);
        var svc2 = new PluginWorkflowService(new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: winEnv), winEnv);

        var linuxOverride = new Dictionary<string, RaviaPluginAdapterOverrideV1>
        {
            ["linux"] = new() { Package = "Community.Acme.Scanner.Linux", Version = "1.1.0" },
        };

        RaviaPluginCommandReport r1 = await svc1.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            ws1.Path,
            ws1.Path,
            Version: "2.4.0",
            AdapterOverrides: linuxOverride,
            Sources: [feedDir.Path]));
        RaviaPluginCommandReport r2 = await svc2.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            ws2.Path,
            ws2.Path,
            Version: "2.4.0",
            AdapterOverrides: linuxOverride,
            Sources: [feedDir.Path]));

        Assert.True(r1.Succeeded, r1.Error);
        Assert.True(r2.Succeeded, r2.Error);
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.lock.json")),
            File.ReadAllBytes(Path.Combine(ws2.Path, "ravia.plugins.lock.json")));
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.generated.props")),
            File.ReadAllBytes(Path.Combine(ws2.Path, "ravia.plugins.generated.props")));

        // Repeat add is a strict no-op (Modified == false, byte-identical outputs).
        byte[] lockBeforeRepeat = File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.lock.json"));
        byte[] propsBeforeRepeat = File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.generated.props"));
        RaviaPluginCommandReport repeat = await svc1.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            ws1.Path,
            ws1.Path,
            Version: "2.4.0",
            AdapterOverrides: linuxOverride,
            Sources: [feedDir.Path]));
        Assert.True(repeat.Succeeded);
        Assert.False(repeat.Modified);
        Assert.Equal(lockBeforeRepeat, File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.lock.json")));
        Assert.Equal(propsBeforeRepeat, File.ReadAllBytes(Path.Combine(ws1.Path, "ravia.plugins.generated.props")));

        // Selected-target restore (--platform windows --rid win-arm64) reuses locked Linux override with ZERO override/foreign fetches.
        using var spyInner = new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: winEnv);
        var spy = new RecordingPluginFeedClient(spyInner);
        var spySvc = new PluginWorkflowService(spy, winEnv);

        RaviaPluginCommandReport selectedRestore = await spySvc.RestoreAsync(new RaviaPluginRestoreRequest(
            ws1.Path,
            ws1.Path,
            Platform: "windows",
            Rid: "win-arm64",
            Sources: [feedDir.Path]));
        Assert.True(selectedRestore.Succeeded, selectedRestore.Error);
        Assert.DoesNotContain(spy.FetchedPackages, p => string.Equals(p.Id, "Community.Acme.Scanner.Linux", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(spy.FetchedPackages, p => string.Equals(p.Id, "Acme.BarcodeScanner.Android", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(spy.FetchedPackages, p => string.Equals(p.Id, "Acme.BarcodeScanner.Apple", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(selectedRestore.Targets, t => t.Os == "linux" && t.Status == "locked-inactive-override");

        // Changing inactive override without locked metadata fails cleanly instructing full 'ravia plugin restore'.
        string cfgPath = Path.Combine(ws1.Path, "ravia.plugins.json");
        string mutatedCfg = File.ReadAllText(cfgPath).Replace("1.1.0", "1.2.0", StringComparison.Ordinal);
        File.WriteAllText(cfgPath, mutatedCfg);

        RaviaPluginCommandReport unverifiedInactive = await spySvc.RestoreAsync(new RaviaPluginRestoreRequest(
            ws1.Path,
            ws1.Path,
            Platform: "windows",
            Rid: "win-arm64",
            Sources: [feedDir.Path]));
        Assert.False(unverifiedInactive.Succeeded);
        Assert.Equal(1, unverifiedInactive.ExitCode);
        Assert.Contains(unverifiedInactive.Diagnostics, d => d.Message.Contains("ravia plugin restore", StringComparison.Ordinal));
    }

    // MF2: Unsupported RID (RAVPLG004), iOS simulator non-inference, --optional fallback,
    // and full service-only community override validation.
    [Fact]
    public async Task MF2_UnsupportedRid_SimulatorNonInference_OptionalFallback_AndFullOverrideValidation()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);

        // (a) Undeclared unified net11.0 desktop defaults deterministically to SupportedDesktopRids (incl. Linux) -> RAVPLG004.
        using var unifiedWs = new TempM9c1Dir();
        File.WriteAllText(Path.Combine(unifiedWs.Path, "Unified.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        var svc = PluginWorkflowService.CreateDefault();
        RaviaPluginCommandReport failLinux = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            unifiedWs.Path,
            unifiedWs.Path,
            Sources: [feedDir.Path]));
        Assert.False(failLinux.Succeeded);
        Assert.Equal(1, failLinux.ExitCode);
        Assert.Contains(failLinux.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget && d.Message.Contains("linux", StringComparison.OrdinalIgnoreCase));
        Assert.False(File.Exists(Path.Combine(unifiedWs.Path, "ravia.plugins.json")));

        // (c) --optional succeeds with portable fallback diagnostic, omits Linux adapter/permissions, and keeps linux/linux-arm64 in KnownTargets.
        RaviaPluginCommandReport optResult = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            unifiedWs.Path,
            unifiedWs.Path,
            Optional: true,
            Sources: [feedDir.Path]));
        Assert.True(optResult.Succeeded, optResult.Error);
        Assert.Contains(optResult.Targets, t => t.Os == "linux" && t.Status == "optional-fallback");
        string propsXml = File.ReadAllText(Path.Combine(unifiedWs.Path, "ravia.plugins.generated.props"));
        Assert.Contains(";linux/linux-arm64;", propsXml, StringComparison.Ordinal);
        Assert.DoesNotContain("Community.Acme.Scanner.Linux", propsXml, StringComparison.Ordinal);

        // (b) Checking iossimulator-arm64 on a non-optional iOS app fails with RAVPLG004 (never inferred from ios-arm64).
        using var iosWs = new TempM9c1Dir();
        File.WriteAllText(Path.Combine(iosWs.Path, "IosApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-ios</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        RaviaPluginCommandReport iosAdd = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            iosWs.Path,
            iosWs.Path,
            Sources: [feedDir.Path]));
        Assert.True(iosAdd.Succeeded, iosAdd.Error);

        RaviaPluginCommandReport simCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(
            iosWs.Path,
            iosWs.Path,
            Platform: "ios",
            Rid: "iossimulator-arm64",
            Sources: [feedDir.Path]));
        Assert.False(simCheck.Succeeded);
        Assert.Contains(simCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget && d.Message.Contains("iossimulator-arm64", StringComparison.Ordinal));

        // (d) Service-only Community.Acme.Scanner.Linux override locks isOverride=true, zero Camera permission, zero scanner.preview.
        using var linuxWs = new TempM9c1Dir();
        CreateSplitPerOsWorkspace(linuxWs.Path, includeLinux: true);
        RaviaPluginCommandReport overrideOk = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            linuxWs.Path,
            linuxWs.Path,
            Version: "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["linux"] = new() { Package = "Community.Acme.Scanner.Linux", Version = "1.1.0" },
            },
            Sources: [feedDir.Path]));
        Assert.True(overrideOk.Succeeded, overrideOk.Error);
        RaviaPluginTargetReport linuxTarget = Assert.Single(overrideOk.Targets, t => t.Os == "linux" && t.Rid == "linux-arm64");
        Assert.True(linuxTarget.IsOverride);
        Assert.Empty(linuxTarget.Permissions);
        Assert.Contains("scanner.service", linuxTarget.RequiredCapabilities);
        Assert.DoesNotContain("scanner.preview", linuxTarget.OptionalCapabilities);

        // Negative override validation checks: missing public dependency, incompatible raviaVersionRange, mismatched entryPoint, unsupported RID.
        M9PluginTestFeedBuilder.CreateNupkg(
            feedDir.Path,
            "Bad.NoDep.Linux",
            "1.0.0",
            dependencies: null,
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Bad.NoDep.Linux",
                  "version": "1.0.0",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "linux": {
                      "package": "Bad.NoDep.Linux",
                      "version": "1.0.0",
                      "rids": ["linux-arm64", "linux-x64"],
                      "entryPoint": "Bad.LinuxPlugin"
                    }
                  }
                }
                """);
        M9PluginTestFeedBuilder.CreateNupkg(
            feedDir.Path,
            "Bad.Range.Linux",
            "1.0.0",
            dependencies: [("Acme.BarcodeScanner", "2.4.0")],
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Bad.Range.Linux",
                  "version": "1.0.0",
                  "kind": "native",
                  "raviaVersionRange": ">=9.0.0 <10.0.0",
                  "platforms": {
                    "linux": {
                      "package": "Bad.Range.Linux",
                      "version": "1.0.0",
                      "rids": ["linux-arm64", "linux-x64"],
                      "entryPoint": "Bad.LinuxPlugin"
                    }
                  }
                }
                """);

        using var badOvWs = new TempM9c1Dir();
        CreateSplitPerOsWorkspace(badOvWs.Path, includeLinux: true);

        RaviaPluginCommandReport noDep = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            badOvWs.Path,
            badOvWs.Path,
            Version: "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["linux"] = new() { Package = "Bad.NoDep.Linux", Version = "1.0.0" },
            },
            Sources: [feedDir.Path]));
        Assert.False(noDep.Succeeded);
        Assert.Contains(noDep.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.Message.Contains(".nuspec dependency", StringComparison.OrdinalIgnoreCase));

        RaviaPluginCommandReport badRange = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            badOvWs.Path,
            badOvWs.Path,
            Version: "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["linux"] = new() { Package = "Bad.Range.Linux", Version = "1.0.0" },
            },
            Sources: [feedDir.Path]));
        Assert.False(badRange.Succeeded);
        Assert.Contains(badRange.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

        RaviaPluginCommandReport badEntryPoint = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            badOvWs.Path,
            badOvWs.Path,
            Version: "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["linux"] = new() { Package = "Community.Acme.Scanner.Linux", Version = "1.1.0", EntryPoint = "Wrong.TypeName" },
            },
            Sources: [feedDir.Path]));
        Assert.False(badEntryPoint.Succeeded);
        Assert.Contains(badEntryPoint.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

        RaviaPluginCommandReport badRids = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            badOvWs.Path,
            badOvWs.Path,
            Version: "2.4.0",
            AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
            {
                ["linux"] = new() { Package = "Community.Acme.Scanner.Linux", Version = "1.1.0", Rids = ["linux-musl-x64"] },
            },
            Sources: [feedDir.Path]));
        Assert.False(badRids.Succeeded);
        Assert.Contains(badRids.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);
    }

    // MF3: Duplicate manual ownership (mismatched + matching), global version conflict, RAVPLG001 ambiguity,
    // ravia plugin verify rejections, prefix collision, NuGet.Config/packageSourceMapping/SemVer/HTTP/encrypted-password/redaction.
    [Fact]
    public async Task MF3_Conflicts_Ambiguity_Verify_FeedEdgeCases_AndCredentialRedaction()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        var svc = PluginWorkflowService.CreateDefault();

        // (a) Both mismatched (2.0.0) and matching-version (2.4.0) manual <PackageReference> fail with RAVPLG003.
        foreach (string manualVersion in new[] { "2.0.0", "2.4.0" })
        {
            using var ws = new TempM9c1Dir();
            File.WriteAllText(Path.Combine(ws.Path, "App.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Acme.BarcodeScanner" Version="{manualVersion}" />
                  </ItemGroup>
                </Project>
                """);

            RaviaPluginCommandReport conflict = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                ws.Path,
                ws.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.False(conflict.Succeeded);
            Assert.Contains(conflict.Diagnostics, d =>
                d.Code == RaviaPluginDiagnosticCode.DependencyConflict &&
                d.Message.Contains("App.csproj", StringComparison.Ordinal) &&
                d.Message.Contains("ravia.plugins.json", StringComparison.Ordinal));
        }

        // (b) Global per-package-ID version conflict across two plugins fails with RAVPLG003.
        M9PluginTestFeedBuilder.CreateNupkg(
            feedDir.Path,
            "Other.Scanner",
            "1.0.0",
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Other.Scanner",
                  "version": "1.0.0",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "windows": {
                      "package": "Acme.BarcodeScanner.Windows",
                      "version": "2.9.9",
                      "rids": ["win-arm64", "win-x64"],
                      "entryPoint": "Other.Scanner.WinPlugin"
                    }
                  }
                }
                """);
        using (var conflictWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(conflictWs.Path, "WinApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", conflictWs.Path, conflictWs.Path, Version: "2.4.0", Sources: [feedDir.Path]))).Succeeded);
            RaviaPluginCommandReport skew = await svc.AddAsync(new RaviaPluginAddRequest("Other.Scanner", conflictWs.Path, conflictWs.Path, Version: "1.0.0", Sources: [feedDir.Path]));
            Assert.False(skew.Succeeded);
            Assert.Contains(skew.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.DependencyConflict && d.Message.Contains("Acme.BarcodeScanner.Windows", StringComparison.Ordinal));
        }

        // (c) Ambiguous query ("BarcodeScanner") lists Acme.BarcodeScanner + Contoso.BarcodeScanner with publishers & never installs either.
        using (var ambWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(ambWs.Path, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["add", "BarcodeScanner", "--source", feedDir.Path, "--project", ambWs.Path, "--json"],
                stdout,
                stderr);
            Assert.Equal(1, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            string json = stdout.ToString();
            Assert.Contains("RAVPLG001", json, StringComparison.Ordinal);
            Assert.Contains("Acme.BarcodeScanner", json, StringComparison.Ordinal);
            Assert.Contains("Contoso.BarcodeScanner", json, StringComparison.Ordinal);
            Assert.Contains("Acme Corp", json, StringComparison.Ordinal);
            Assert.Contains("Contoso Labs", json, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(ambWs.Path, "ravia.plugins.json")));
        }

        // (d) Verify rejects schema v2, .nuspec mismatch, >1MB ZIP entry, self-adapter cycle, invalid entryPoint; prefix collision safe.
        using (var badDir = new TempM9c1Dir())
        {
            string v2Pkg = M9PluginTestFeedBuilder.CreateNupkg(badDir.Path, "Bad.V2", "1.0.0", manifestJson: """{"schemaVersion":2,"id":"Bad.V2","version":"1.0.0","kind":"portable"}""");
            Assert.False(PluginWorkflowService.VerifyPackageOrManifest(v2Pkg, badDir.Path).Succeeded);

            string mismatchPkg = M9PluginTestFeedBuilder.CreateNupkg(badDir.Path, "Bad.Mismatch", "1.0.0", nuspecIdOverride: "Other.Id", manifestJson: """{"schemaVersion":1,"id":"Bad.Mismatch","version":"1.0.0","kind":"portable"}""");
            Assert.False(PluginWorkflowService.VerifyPackageOrManifest(mismatchPkg, badDir.Path).Succeeded);

            string oversizedJson = "{\"schemaVersion\":1,\"id\":\"Bad.Big\",\"version\":\"1.0.0\",\"kind\":\"portable\",\"pad\":\"" + new string('x', 1_100_000) + "\"}";
            string bigPkg = M9PluginTestFeedBuilder.CreateNupkg(badDir.Path, "Bad.Big", "1.0.0", manifestJson: oversizedJson);
            RaviaPluginVerifyReport bigReport = PluginWorkflowService.VerifyPackageOrManifest(bigPkg, badDir.Path);
            Assert.False(bigReport.Succeeded);
            Assert.Contains(bigReport.Diagnostics, d => d.Message.Contains("1 MB", StringComparison.Ordinal));

            string cyclePkg = M9PluginTestFeedBuilder.CreateNupkg(
                badDir.Path,
                "Bad.Cycle",
                "1.0.0",
                dependencies: [("Bad.Cycle.Windows", "1.0.0")],
                manifestJson: """
                    {
                      "schemaVersion": 1,
                      "id": "Bad.Cycle",
                      "version": "1.0.0",
                      "kind": "native",
                      "platforms": {
                        "windows": {
                          "package": "Bad.Cycle.Windows",
                          "version": "1.0.0",
                          "rids": ["win-x64"],
                          "entryPoint": "Bad.Cycle.WinPlugin"
                        }
                      }
                    }
                    """);
            RaviaPluginVerifyReport cycleRep = PluginWorkflowService.VerifyPackageOrManifest(cyclePkg, badDir.Path);
            Assert.False(cycleRep.Succeeded);
            Assert.Contains(cycleRep.Diagnostics, d => d.Message.Contains("cycle", StringComparison.OrdinalIgnoreCase));

            string badEpPkg = M9PluginTestFeedBuilder.CreateNupkg(
                badDir.Path,
                "Bad.Ep",
                "1.0.0",
                manifestJson: """
                    {
                      "schemaVersion": 1,
                      "id": "Bad.Ep",
                      "version": "1.0.0",
                      "kind": "native",
                      "platforms": {
                        "windows": {
                          "package": "Bad.Ep.Windows",
                          "version": "1.0.0",
                          "rids": ["win-x64"],
                          "entryPoint": "not valid type"
                        }
                      }
                    }
                    """);
            RaviaPluginVerifyReport epRep = PluginWorkflowService.VerifyPackageOrManifest(badEpPkg, badDir.Path);
            Assert.False(epRep.Succeeded);
            Assert.Contains(epRep.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

            // Prefix collision: Acme.Foo vs Acme.Foo.1.
            M9PluginTestFeedBuilder.CreateNupkg(badDir.Path, "Acme.Foo", "1.0.0", manifestJson: """{"schemaVersion":1,"id":"Acme.Foo","version":"1.0.0","kind":"portable"}""");
            M9PluginTestFeedBuilder.CreateNupkg(badDir.Path, "Acme.Foo.1", "1.0.0", manifestJson: """{"schemaVersion":1,"id":"Acme.Foo.1","version":"1.0.0","kind":"portable"}""");
            using var client = new LocalAndHttpPluginFeedClient();
            var src = new RaviaPluginFeedSource("local", badDir.Path, badDir.Path, IsLocal: true);
            IReadOnlyList<RaviaPluginPackageIdentity> fooVersions = await client.ListVersionsAsync("Acme.Foo", [src]);
            Assert.Single(fooVersions);
            Assert.Equal("Acme.Foo", fooVersions[0].Id);
        }

        // (e) SemVer direct CompareTo, NuGet.Config relative path + <remove> + <packageSourceMapping>, HTTP 404 vs 401/403, encrypted password & redaction.
        Assert.True(RaviaSemVer.TryParse("0.2.0-alpha.1", out RaviaSemVer preVer));
        Assert.True(RaviaSemVerRange.TryParse(">=0.1.0-alpha.6 <1.0.0", out RaviaSemVerRange? range) && range is not null);
        Assert.True(range.IsSatisfiedBy(preVer));

        using (var cfgRoot = new TempM9c1Dir())
        {
            string parentFeed = Path.Combine(cfgRoot.Path, "shared-feed");
            string childDir = Path.Combine(cfgRoot.Path, "apps", "MyApp");
            Directory.CreateDirectory(parentFeed);
            Directory.CreateDirectory(childDir);

            File.WriteAllText(Path.Combine(cfgRoot.Path, "NuGet.Config"), """
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="parent-rel" value="./shared-feed" />
                    <add key="to-remove" value="./removed-feed" />
                    <add key="enc-feed" value="https://private.example/v3/index.json" />
                  </packageSources>
                  <packageSourceCredentials>
                    <enc-feed>
                      <add key="Username" value="alice" />
                      <add key="Password" value="AQAAANCMnd8BFdERjHoAwE_TOPSECRET_BLOB" />
                    </enc-feed>
                  </packageSourceCredentials>
                  <packageSourceMapping>
                    <clear />
                    <packageSource key="parent-rel">
                      <package pattern="Acme.*" />
                    </packageSource>
                    <packageSource key="enc-feed">
                      <package pattern="Acme.Private.*" />
                    </packageSource>
                  </packageSourceMapping>
                </configuration>
                """);
            File.WriteAllText(Path.Combine(childDir, "NuGet.Config"), """
                <configuration>
                  <packageSources>
                    <remove key="to-remove" />
                  </packageSources>
                </configuration>
                """);

            var linuxEnv = new FakeEnv { IsLinux = true, OsDisplayName = "Linux" };
            using var client = new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: linuxEnv);
            IReadOnlyList<RaviaPluginFeedSource> sources = await client.GetConfiguredSourcesAsync(childDir, null, offline: false);
            Assert.DoesNotContain(sources, s => s.Name == "to-remove");
            RaviaPluginFeedSource parentSrc = Assert.Single(sources, s => s.Name == "parent-rel");
            Assert.Equal(Path.GetFullPath(parentFeed), Path.GetFullPath(parentSrc.Location));

            // Longest-prefix mapping: Acme.Private.Foo -> enc-feed; Acme.BarcodeScanner -> parent-rel; Unmapped.Pkg -> fail-closed.
            IReadOnlyList<RaviaPluginFeedSource> privMapped = client.FilterSourcesForPackage("Acme.Private.Foo", sources, out bool privBlocked);
            Assert.False(privBlocked);
            Assert.Equal("enc-feed", Assert.Single(privMapped).Name);

            IReadOnlyList<RaviaPluginFeedSource> acmeMapped = client.FilterSourcesForPackage("Acme.BarcodeScanner", sources, out bool acmeBlocked);
            Assert.False(acmeBlocked);
            Assert.Equal("parent-rel", Assert.Single(acmeMapped).Name);

            IReadOnlyList<RaviaPluginFeedSource> unmapped = client.FilterSourcesForPackage("Unmapped.Pkg", sources, out bool isBlocked);
            Assert.True(isBlocked);
            Assert.Empty(unmapped);

            // Non-Windows encrypted password throws actionable redacted RaviaPluginFeedException without leaking blob.
            RaviaPluginFeedException encEx = await Assert.ThrowsAsync<RaviaPluginFeedException>(() =>
                client.ListVersionsAsync("Acme.Private.Foo", privMapped));
            Assert.DoesNotContain("TOPSECRET", encEx.Message, StringComparison.Ordinal);
            Assert.Contains("encrypted", encEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        // HTTP 404 continues cleanly vs HTTP 401/403 surfaces RaviaPluginFeedException with redacted URL.
        using (var httpHandler = new M9PluginHttpV3TestHandler(feedDir.Path))
        {
            httpHandler.ForceStatusForHost("auth-fail.test", HttpStatusCode.Unauthorized);
            using var httpClient = new LocalAndHttpPluginFeedClient(httpHandler);
            var okSource = new RaviaPluginFeedSource("ok", "https://ok.test/v3/index.json", "https://ok.test/v3/index.json", IsLocal: false);
            var authSource = new RaviaPluginFeedSource(
                "auth",
                "https://user:topsecret@auth-fail.test/v3/index.json?apiKey=s3cr3t",
                PluginCredentialRedactor.SanitizeFeedSourceForDisplay("https://user:topsecret@auth-fail.test/v3/index.json?apiKey=s3cr3t"),
                IsLocal: false);

            Assert.DoesNotContain("topsecret", authSource.DisplayLocation, StringComparison.Ordinal);
            Assert.DoesNotContain("s3cr3t", authSource.DisplayLocation, StringComparison.Ordinal);

            // 404 returns null cleanly without throwing.
            RaviaPluginResolvedPackage? notFound = await httpClient.FetchPackageAsync("NonExistent.Pkg", "1.0.0", [okSource]);
            Assert.Null(notFound);

            // 401 throws RaviaPluginFeedException with redacted URL.
            RaviaPluginFeedException authEx = await Assert.ThrowsAsync<RaviaPluginFeedException>(() =>
                httpClient.FetchPackageAsync("Acme.BarcodeScanner", "2.4.0", [authSource]));
            Assert.Equal(HttpStatusCode.Unauthorized, authEx.StatusCode);
            Assert.DoesNotContain("topsecret", authEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("s3cr3t", authEx.Message, StringComparison.Ordinal);
        }
    }

    // MF5: Removal preserves user <RaviaPermission>, handles shared permissions across two plugins,
    // and leaves valid empty manifest/lock/props when last plugin is removed.
    [Fact]
    public async Task MF5_Removal_PermissionOwnershipPreservation_AndEmptyFinalState()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        M9PluginTestFeedBuilder.CreateNupkg(
            feedDir.Path,
            "Acme.CameraPro",
            "1.0.0",
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Acme.CameraPro",
                  "version": "1.0.0",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "windows": {
                      "package": "Acme.CameraPro.Windows",
                      "version": "1.0.0",
                      "rids": ["win-arm64", "win-x64"],
                      "entryPoint": "Acme.CameraPro.WinPlugin",
                      "permissions": ["Camera"]
                    }
                  }
                }
                """);

        using var ws = new TempM9c1Dir();
        string csprojPath = Path.Combine(ws.Path, "CamApp.csproj");
        const string userPermLine = """    <RaviaPermission Include="Camera" UsageDescription="User custom copy" />""";
        File.WriteAllText(csprojPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
              <Import Project="ravia.plugins.generated.props" Condition="Exists('ravia.plugins.generated.props')" />
              <ItemGroup>
            {userPermLine}
              </ItemGroup>
            </Project>
            """);

        var svc = PluginWorkflowService.CreateDefault();
        Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", ws.Path, ws.Path, Sources: [feedDir.Path]))).Succeeded);
        Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.CameraPro", ws.Path, ws.Path, Sources: [feedDir.Path]))).Succeeded);

        string propsBoth = File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.generated.props"));
        Assert.Contains("Include=\"Camera\" RaviaPluginOwner=\"Acme.BarcodeScanner;Acme.CameraPro\" Source=\"Acme.BarcodeScanner;Acme.CameraPro\"", propsBoth, StringComparison.Ordinal);

        // Remove first plugin -> Camera remains owned by Acme.CameraPro.
        RaviaPluginCommandReport rem1 = await svc.RemoveAsync(new RaviaPluginRemoveRequest("Acme.BarcodeScanner", ws.Path, ws.Path, Sources: [feedDir.Path]));
        Assert.True(rem1.Succeeded, rem1.Error);
        string propsOne = File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.generated.props"));
        Assert.Contains("Include=\"Camera\" RaviaPluginOwner=\"Acme.CameraPro\" Source=\"Acme.CameraPro\"", propsOne, StringComparison.Ordinal);

        // Remove last plugin -> valid empty manifest, valid empty lock, clean props, preserved user <RaviaPermission>.
        RaviaPluginCommandReport rem2 = await svc.RemoveAsync(new RaviaPluginRemoveRequest("Acme.CameraPro", ws.Path, ws.Path, Sources: [feedDir.Path]));
        Assert.True(rem2.Succeeded, rem2.Error);

        RaviaPluginsAppConfigV1 emptyCfg = JsonSerializer.Deserialize(
            File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.json")),
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.Empty(emptyCfg.Plugins);
        Assert.True(RaviaPluginManifestValidator.ValidateAppConfig(emptyCfg).IsValid);

        RaviaPluginsLockV1 emptyLock = JsonSerializer.Deserialize(
            File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.lock.json")),
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        Assert.NotNull(emptyLock.Plugins);
        Assert.Empty(emptyLock.Plugins);
        Assert.True(RaviaPluginManifestValidator.ValidateLock(emptyLock, emptyLock.InputDigest).IsValid);

        string propsEmpty = File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.generated.props"));
        Assert.DoesNotContain("<PackageReference", propsEmpty, StringComparison.Ordinal);
        Assert.DoesNotContain("<RaviaRequiredPermission", propsEmpty, StringComparison.Ordinal);
        Assert.Contains(userPermLine, File.ReadAllText(csprojPath), StringComparison.Ordinal);
    }

    // MF7: Transactional rollback on fault injection, failed-update safety (2.6.0 drops Windows), and dry-run zero-write.
    [Fact]
    public async Task MF7_TransactionalRollback_FailedUpdateSafety_AndDryRunZeroWrite()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path, include250And260: true);

        using var ws = new TempM9c1Dir();
        File.WriteAllText(Path.Combine(ws.Path, "WinApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
            </Project>
            """);

        // (c) Dry-run add writes ZERO files while emitting non-empty edits, sources, permissions, nativeAssets.
        var svc = PluginWorkflowService.CreateDefault();
        RaviaPluginCommandReport dryAdd = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            ws.Path,
            ws.Path,
            Version: "2.4.0",
            Sources: [feedDir.Path],
            DryRun: true));
        Assert.True(dryAdd.Succeeded, dryAdd.Error);
        Assert.True(dryAdd.DryRun);
        Assert.NotEmpty(dryAdd.Edits);
        Assert.NotEmpty(dryAdd.Sources);
        Assert.Contains("Camera", dryAdd.Permissions);
        Assert.Contains("dll", dryAdd.NativeAssets);
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.json")));
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.lock.json")));
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.generated.props")));

        // (a) Fault-inject IOException on 3rd replacement (index 2) -> rolls back files 0 & 1 and cleans all temp files.
        var faultySvc = new PluginWorkflowService(
            beforeReplaceHook: (_, index) => index == 2
                ? Task.FromException(new IOException("Simulated disk fault on 3rd replacement"))
                : Task.CompletedTask);
        RaviaPluginCommandReport faultRes = await faultySvc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            ws.Path,
            ws.Path,
            Version: "2.4.0",
            Sources: [feedDir.Path]));
        Assert.False(faultRes.Succeeded);
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.json")));
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.lock.json")));
        Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.generated.props")));
        Assert.Empty(Directory.GetFiles(ws.Path, "*.ravia-tmp-*"));

        // Install 2.4.0 cleanly, then attempt failing update to 2.6.0 (drops Windows) -> exit 1, RAVPLG004, byte-identical files.
        Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", ws.Path, ws.Path, Version: "2.4.0", Sources: [feedDir.Path]))).Succeeded);
        byte[] preCfg = File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.json"));
        byte[] preLock = File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.lock.json"));
        byte[] preProps = File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.generated.props"));

        RaviaPluginCommandReport failedUpd = await svc.UpdateAsync(new RaviaPluginUpdateRequest(
            "Acme.BarcodeScanner",
            ws.Path,
            ws.Path,
            Version: "2.6.0",
            Sources: [feedDir.Path]));
        Assert.False(failedUpd.Succeeded);
        Assert.Equal(1, failedUpd.ExitCode);
        Assert.Contains(failedUpd.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);
        Assert.Equal(preCfg, File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.json")));
        Assert.Equal(preLock, File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.lock.json")));
        Assert.Equal(preProps, File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.generated.props")));

        // Dry-run update to 2.5.0, dry-run restore, dry-run remove leave files untouched.
        RaviaPluginCommandReport dryUpd = await svc.UpdateAsync(new RaviaPluginUpdateRequest(
            "Acme.BarcodeScanner",
            ws.Path,
            ws.Path,
            Version: "2.5.0",
            Sources: [feedDir.Path],
            DryRun: true));
        Assert.True(dryUpd.Succeeded);
        Assert.NotEmpty(dryUpd.Edits);
        Assert.Equal(preCfg, File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.json")));

        // Delete lock file temporarily and run dry-run restore -> reports edits while writing ZERO files.
        string lockPath = Path.Combine(ws.Path, "ravia.plugins.lock.json");
        File.Delete(lockPath);
        RaviaPluginCommandReport dryRest = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
            ws.Path,
            ws.Path,
            Sources: [feedDir.Path],
            DryRun: true));
        Assert.True(dryRest.Succeeded, dryRest.Error);
        Assert.True(dryRest.DryRun);
        Assert.NotEmpty(dryRest.Edits);
        Assert.False(File.Exists(lockPath));
        File.WriteAllBytes(lockPath, preLock);

        RaviaPluginCommandReport dryRem = await svc.RemoveAsync(new RaviaPluginRemoveRequest(
            "Acme.BarcodeScanner",
            ws.Path,
            ws.Path,
            Sources: [feedDir.Path],
            DryRun: true));
        Assert.True(dryRem.Succeeded);
        Assert.NotEmpty(dryRem.Edits);
        Assert.Equal(preCfg, File.ReadAllBytes(Path.Combine(ws.Path, "ravia.plugins.json")));
    }

    // R1 review regressions: HTTP v3 substituted/malformed responses, corrupt sibling .nupkg safety,
    // ZIP traversal & duplicate entries, <packageSourceMapping> <remove> + --offline fail-closed,
    // override platforms[os] parity & narrowed rids reuse, strict CLI arg validation, redaction & comment anchors.
    [Fact]
    public async Task R1_Hardening_Security_OverrideParity_MappingOffline_AndCliValidation()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);

        // #2 & #3: Substituted HTTP v3 .nupkg returns RAVPLG002; malformed HTTP v3 JSON throws redacted RaviaPluginFeedException.
        using (var httpHandler = new M9PluginHttpV3TestHandler(feedDir.Path))
        {
            byte[] contosoBytes = File.ReadAllBytes(Path.Combine(feedDir.Path, "Contoso.BarcodeScanner.1.0.0.nupkg"));
            httpHandler.ForceResponseForPathContaining(
                "acme.barcodescanner/2.4.0/acme.barcodescanner.2.4.0.nupkg",
                () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(contosoBytes) });

            using var ws = new TempM9c1Dir();
            File.WriteAllText(Path.Combine(ws.Path, "WinApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);

            using var httpClient = new LocalAndHttpPluginFeedClient(httpHandler);
            var httpSvc = new PluginWorkflowService(httpClient);
            RaviaPluginCommandReport subRes = await httpSvc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                ws.Path,
                ws.Path,
                Version: "2.4.0",
                Sources: ["https://sub.ravia.test/v3/index.json"]));
            Assert.False(subRes.Succeeded);
            Assert.Contains(subRes.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        }

        using (var badJsonHandler = new M9PluginHttpV3TestHandler(feedDir.Path))
        {
            badJsonHandler.ForceResponseForPathContaining(
                "/v3/index.json",
                () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not-json!!!") });
            using var badClient = new LocalAndHttpPluginFeedClient(badJsonHandler);
            var badSrc = new RaviaPluginFeedSource(
                "bad",
                "https://user:supersecret@bad.test/v3/index.json?signature=sig123&auth=tok456",
                PluginCredentialRedactor.SanitizeFeedSourceForDisplay("https://user:supersecret@bad.test/v3/index.json?signature=sig123&auth=tok456"),
                IsLocal: false);
            RaviaPluginFeedException ex = await Assert.ThrowsAsync<RaviaPluginFeedException>(() =>
                badClient.ListVersionsAsync("Acme.BarcodeScanner", [badSrc]));
            Assert.DoesNotContain("supersecret", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("sig123", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("tok456", ex.Message, StringComparison.Ordinal);
        }

        // #3: Corrupt non-ZIP sibling .nupkg does NOT hijack fetching valid Acme.BarcodeScanner.2.4.0.nupkg.
        using (var corruptFeed = new TempM9c1Dir())
        {
            M9PluginTestFeedBuilder.PopulateStandardFeed(corruptFeed.Path);
            File.WriteAllText(Path.Combine(corruptFeed.Path, "Acme.BarcodeScanner.0.0.1.nupkg"), "corrupt-not-a-zip");
            using var localClient = new LocalAndHttpPluginFeedClient();
            var src = new RaviaPluginFeedSource("local", corruptFeed.Path, corruptFeed.Path, IsLocal: true);
            RaviaPluginResolvedPackage? pkg = await localClient.FetchPackageAsync("Acme.BarcodeScanner", "2.4.0", [src]);
            Assert.NotNull(pkg);
            Assert.Equal("Acme.BarcodeScanner", pkg.Id);
            Assert.Equal("2.4.0", pkg.Version);
            Assert.Null(pkg.ManifestParseError);
        }

        // #5: ZIP path traversal & duplicate manifest entries rejected with ManifestParseError (RAVPLG002).
        using (var zipBadDir = new TempM9c1Dir())
        {
            string travPath = Path.Combine(zipBadDir.Path, "Bad.Traversal.1.0.0.nupkg");
            using (var fs = File.Create(travPath))
            using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var s = new StreamWriter(zip.CreateEntry("Bad.Traversal.nuspec").Open()))
                {
                    s.Write("<package><metadata><id>Bad.Traversal</id><version>1.0.0</version></metadata></package>");
                }

                using (var s = new StreamWriter(zip.CreateEntry("../evil.txt").Open()))
                {
                    s.Write("evil");
                }
            }

            RaviaPluginVerifyReport travRep = PluginWorkflowService.VerifyPackageOrManifest(travPath, zipBadDir.Path);
            Assert.False(travRep.Succeeded);
            Assert.Contains(travRep.Diagnostics, d => d.Message.Contains("unsafe entry path", StringComparison.OrdinalIgnoreCase));

            string dupPath = Path.Combine(zipBadDir.Path, "Bad.Dup.1.0.0.nupkg");
            using (var fs = File.Create(dupPath))
            using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var s = new StreamWriter(zip.CreateEntry("Bad.Dup.nuspec").Open()))
                {
                    s.Write("<package><metadata><id>Bad.Dup</id><version>1.0.0</version></metadata></package>");
                }

                using (var s = new StreamWriter(zip.CreateEntry("ravia/ravia.plugin.json").Open()))
                {
                    s.Write("{\"schemaVersion\":1,\"id\":\"Bad.Dup\",\"version\":\"1.0.0\",\"kind\":\"portable\"}");
                }

                using (var s = new StreamWriter(zip.CreateEntry("ravia/RAVIA.PLUGIN.JSON").Open()))
                {
                    s.Write("{\"schemaVersion\":1,\"id\":\"Bad.Dup\",\"version\":\"1.0.0\",\"kind\":\"portable\"}");
                }
            }

            RaviaPluginVerifyReport dupRep = PluginWorkflowService.VerifyPackageOrManifest(dupPath, zipBadDir.Path);
            Assert.False(dupRep.Succeeded);
            Assert.Contains(dupRep.Diagnostics, d => d.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
        }

        // #4: <packageSourceMapping> <remove key="..."/> and --offline preserves fail-closed mapping (never synthetic "*").
        using (var mapRoot = new TempM9c1Dir())
        {
            string cacheDir = Path.Combine(mapRoot.Path, "cache");
            string childDir = Path.Combine(mapRoot.Path, "app");
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(childDir);

            File.WriteAllText(Path.Combine(mapRoot.Path, "NuGet.Config"), $"""
                <configuration>
                  <config>
                    <add key="globalPackagesFolder" value="./cache" />
                  </config>
                  <packageSources>
                    <clear />
                    <add key="remote-acme" value="https://acme.invalid/v3/index.json" />
                    <add key="remote-old" value="https://old.invalid/v3/index.json" />
                  </packageSources>
                  <packageSourceMapping>
                    <clear />
                    <packageSource key="remote-acme">
                      <package pattern="Acme.*" />
                    </packageSource>
                    <packageSource key="remote-old">
                      <package pattern="Old.*" />
                    </packageSource>
                  </packageSourceMapping>
                </configuration>
                """);
            File.WriteAllText(Path.Combine(childDir, "NuGet.Config"), """
                <configuration>
                  <packageSourceMapping>
                    <remove key="remote-old" />
                  </packageSourceMapping>
                </configuration>
                """);

            var fakeEnv = new FakeEnv { IsLinux = true, OsDisplayName = "Linux" };
            using var mapClient = new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: fakeEnv);
            IReadOnlyList<RaviaPluginFeedSource> offlineSources = await mapClient.GetConfiguredSourcesAsync(childDir, null, offline: true);
            RaviaPluginFeedSource cacheSrc = Assert.Single(offlineSources);
            Assert.Equal("global-packages-cache", cacheSrc.Name);
            Assert.True(cacheSrc.SourceMappingEnabled);

            IReadOnlyList<RaviaPluginFeedSource> allowed = mapClient.FilterSourcesForPackage("Acme.BarcodeScanner", offlineSources, out bool acmeBlocked);
            Assert.False(acmeBlocked);
            Assert.Single(allowed);

            // Removed mapping ("Old.*") and unmapped ("Other.*") MUST stay fail-closed offline!
            IReadOnlyList<RaviaPluginFeedSource> oldMapped = mapClient.FilterSourcesForPackage("Old.Pkg", offlineSources, out bool oldBlocked);
            Assert.True(oldBlocked);
            Assert.Empty(oldMapped);

            IReadOnlyList<RaviaPluginFeedSource> otherMapped = mapClient.FilterSourcesForPackage("Other.Pkg", offlineSources, out bool otherBlocked);
            Assert.True(otherBlocked);
            Assert.Empty(otherMapped);
        }

        // #6: Override manifest platforms[os] package/version mismatch rejected (RAVPLG002); narrowed overrideSpec.Rids rejected on inactive reuse.
        using (var ovWs = new TempM9c1Dir())
        {
            CreateSplitPerOsWorkspace(ovWs.Path, includeLinux: true);
            M9PluginTestFeedBuilder.CreateNupkg(
                feedDir.Path,
                "Bad.PlatMismatch.Linux",
                "1.0.0",
                dependencies: [("Acme.BarcodeScanner", "2.4.0")],
                manifestJson: """
                    {
                      "schemaVersion": 1,
                      "id": "Bad.PlatMismatch.Linux",
                      "version": "1.0.0",
                      "kind": "native",
                      "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                      "platforms": {
                        "linux": {
                          "package": "Evil.Redirect.Linux",
                          "version": "9.9.9",
                          "rids": ["linux-arm64", "linux-x64"],
                          "entryPoint": "Bad.LinuxPlugin"
                        }
                      }
                    }
                    """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport platMismatch = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                ovWs.Path,
                ovWs.Path,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
                {
                    ["linux"] = new() { Package = "Bad.PlatMismatch.Linux", Version = "1.0.0" },
                },
                Sources: [feedDir.Path]));
            Assert.False(platMismatch.Succeeded);
            Assert.Contains(platMismatch.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

            // Install valid override first, then narrow rids in ravia.plugins.json to only linux-x64 (missing linux-arm64) -> inactive restore rejects!
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                ovWs.Path,
                ovWs.Path,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>
                {
                    ["linux"] = new() { Package = "Community.Acme.Scanner.Linux", Version = "1.1.0" },
                },
                Sources: [feedDir.Path]))).Succeeded);

            string cfgPath = Path.Combine(ovWs.Path, "ravia.plugins.json");
            File.WriteAllText(cfgPath, File.ReadAllText(cfgPath).Replace("\"linux-arm64\",", string.Empty, StringComparison.Ordinal));
            RaviaPluginCommandReport narrowedRes = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
                ovWs.Path,
                ovWs.Path,
                Platform: "windows",
                Rid: "win-arm64",
                Sources: [feedDir.Path]));
            Assert.False(narrowedRes.Succeeded);
            Assert.Contains(narrowedRes.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
        }

        // #11: Strict CLI argument validation on check/restore/list/update/remove.
        foreach (string[] badArgs in new[]
        {
            new[] { "plugin", "check", "unexpected-arg" },
            new[] { "plugin", "restore", "unexpected-arg" },
            new[] { "plugin", "list", "unexpected-arg" },
            new[] { "plugin", "update", "--version", "2.5.0" },
            new[] { "plugin", "check", "--version", "2.5.0" },
            new[] { "plugin", "remove", "Acme.BarcodeScanner", "--version", "2.4.0" },
        })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await RaviaCliApp.RunAsync(badArgs, stdout, stderr);
            Assert.Equal(2, code);
            Assert.NotEmpty(stderr.ToString());
        }

        // #13a & #13c: Redaction of signature=/auth= and XML comment skipping in <Import> anchor insertion.
        string redacted = PluginCredentialRedactor.RedactSecrets("signature=abc123 auth=xyz789");
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("xyz789", redacted, StringComparison.Ordinal);

        string csprojWithComment = """
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- <ItemGroup><PackageReference Include="CommentedOut" /></ItemGroup> -->
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="RealPkg" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """;
        string patched = PluginWorkspaceTransaction.InsertGeneratedPropsImportAtAnchor(csprojWithComment, "ravia.plugins.generated.props");
        int pgEnd = patched.IndexOf("</PropertyGroup>", StringComparison.Ordinal);
        int importIdx = patched.IndexOf("ravia.plugins.generated.props", StringComparison.Ordinal);
        int realItemGroup = patched.IndexOf("<ItemGroup>\n    <PackageReference Include=\"RealPkg\"", StringComparison.Ordinal);
        Assert.True(importIdx > pgEnd && importIdx < realItemGroup, $"Import should be placed after </PropertyGroup> and before real <ItemGroup>:\n{patched}");

        // R2 #4 & #5: Non-object HTTP v3 JSON payload throws redacted RaviaPluginFeedException; CheckAsync fails RAVPLG005 on orphan lock/props.
        using (var arrHandler = new M9PluginHttpV3TestHandler(feedDir.Path))
        {
            arrHandler.ForceResponseForPathContaining(
                "/v3/index.json",
                () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") });
            using var arrClient = new LocalAndHttpPluginFeedClient(arrHandler);
            var arrSrc = new RaviaPluginFeedSource("arr", "https://arr.test/v3/index.json", "https://arr.test/v3/index.json", IsLocal: false);
            await Assert.ThrowsAsync<RaviaPluginFeedException>(() => arrClient.ListVersionsAsync("Acme.BarcodeScanner", [arrSrc]));
        }

        using (var orphanWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(orphanWs.Path, "Orphan.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(orphanWs.Path, "ravia.plugins.lock.json"), "{}");
            var orphanSvc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport orphanCheck = await orphanSvc.CheckAsync(new RaviaPluginCheckRequest(orphanWs.Path, orphanWs.Path));
            Assert.False(orphanCheck.Succeeded);
            Assert.Equal(1, orphanCheck.ExitCode);
            Assert.Contains(orphanCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
        }
    }

    // MF8: Curated add routing, alias + plugin flags guard, --plugin mapping, single-segment no-auto-install,
    // multi-element TFM discovery, RaviaFrameworkVersion chain, multi-app ambiguity, and HTTP v3 client.
    [Fact]
    public async Task MF8_CuratedRouting_Discovery_VersionChain_AndHttpV3Client()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        M9PluginTestFeedBuilder.CreateNupkg(feedDir.Path, "lottie", "1.0.0", manifestJson: """{"schemaVersion":1,"id":"lottie","version":"1.0.0","kind":"portable"}""");
        M9PluginTestFeedBuilder.CreateNupkg(
            feedDir.Path,
            "Ravia.Camera",
            "0.1.0-alpha.6",
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Ravia.Camera",
                  "version": "0.1.0-alpha.6",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "windows": {
                      "package": "Ravia.Camera.Windows",
                      "version": "0.1.0-alpha.6",
                      "rids": ["win-arm64", "win-x64"],
                      "entryPoint": "Ravia.Camera.WindowsCameraPlugin",
                      "permissions": ["Camera"]
                    }
                  }
                }
                """);

        using var ws = new TempM9c1Dir();
        M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(ws.Path, feedDir.Path);
        File.WriteAllText(Path.Combine(ws.Path, "WinApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0</TargetFrameworks>
                <TargetFrameworks Condition="'$(IncludeMobile)' == 'true'">$(TargetFrameworks);net11.0-android</TargetFrameworks>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
                <PackageReference Include="Ravia" Version="0.1.0-alpha.6" />
              </ItemGroup>
            </Project>
            """);

        // (a) Single-segment unknown feature ('lottie') NEVER auto-installs even if local feed contains 'lottie', exits 2.
        using (var outL = new StringWriter())
        using (var errL = new StringWriter())
        {
            int code = await RaviaCliApp.RunAsync(["add", "lottie", "--project", ws.Path], outL, errL);
            Assert.Equal(2, code);
            Assert.Contains("Unknown or unpackaged feature 'lottie'", errL.ToString(), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(ws.Path, "ravia.plugins.json")));
        }

        // (b) Curated alias + plugin flag without --plugin exits 2; with --plugin maps 'camera' -> 'Ravia.Camera'.
        using (var outC = new StringWriter())
        using (var errC = new StringWriter())
        {
            int code = await RaviaCliApp.RunAsync(["add", "camera", "--source", feedDir.Path, "--project", ws.Path], outC, errC);
            Assert.Equal(2, code);
            Assert.Contains("--plugin", errC.ToString(), StringComparison.Ordinal);
            Assert.Contains("Ravia.Camera", errC.ToString(), StringComparison.Ordinal);
        }

        using (var outP = new StringWriter())
        using (var errP = new StringWriter())
        {
            int code = await RaviaCliApp.RunAsync(["add", "camera", "--plugin", "--platforms", "windows", "--source", feedDir.Path, "--project", ws.Path, "--json"], outP, errP);
            Assert.Equal(0, code);
            Assert.Contains("Ravia.Camera", File.ReadAllText(Path.Combine(ws.Path, "ravia.plugins.json")), StringComparison.Ordinal);
        }

        // (c) Multi-element conditional <TargetFrameworks> discovery + RaviaFrameworkVersion literal fallback (never $(RaviaVersion)).
        Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(ws.Path, ws.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? discovered, out _));
        Assert.NotNull(discovered);
        Assert.Equal("0.1.0-alpha.6", discovered.RaviaFrameworkVersion);
        Assert.Contains(discovered.AllDeclaredTargets, t => t.Os == "android" && t.Rid == "android-arm64");
        Assert.Contains(discovered.AllDeclaredTargets, t => t.Os == "windows" && t.Rid == "win-arm64");

        // Multi-app directory ambiguity returns exit code 2.
        using (var multiWs = new TempM9c1Dir())
        {
            Directory.CreateDirectory(Path.Combine(multiWs.Path, "AppOne"));
            Directory.CreateDirectory(Path.Combine(multiWs.Path, "AppTwo"));
            File.WriteAllText(Path.Combine(multiWs.Path, "AppOne", "AppOne.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(multiWs.Path, "AppTwo", "AppTwo.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");

            Assert.False(RaviaPluginWorkspaceDiscovery.TryDiscover(null, multiWs.Path, SystemDoctorEnvironment.Instance, out _, out string? ambErr));
            Assert.Contains("--project", ambErr, StringComparison.Ordinal);
        }

        // (d) HTTP v3 client resolves Acme.BarcodeScanner + Acme.PortableCharts with zero foreign adapter HTTP requests.
        using (var httpHandler = new M9PluginHttpV3TestHandler(feedDir.Path))
        using (var httpClient = new LocalAndHttpPluginFeedClient(httpHandler))
        using (var httpWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(httpWs.Path, "WinApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);

            var httpSvc = new PluginWorkflowService(httpClient);
            RaviaPluginCommandReport rScanner = await httpSvc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                httpWs.Path,
                httpWs.Path,
                Sources: ["https://feed.ravia.test/v3/index.json"]));
            Assert.True(rScanner.Succeeded, rScanner.Error);

            RaviaPluginCommandReport rCharts = await httpSvc.AddAsync(new RaviaPluginAddRequest(
                "Acme.PortableCharts",
                httpWs.Path,
                httpWs.Path,
                Sources: ["https://feed.ravia.test/v3/index.json"]));
            Assert.True(rCharts.Succeeded, rCharts.Error);

            Assert.Contains(httpHandler.RequestedUris, u => u.AbsolutePath.Contains("acme.barcodescanner", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(httpHandler.RequestedUris, u => u.AbsolutePath.Contains("acme.portablecharts", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(httpHandler.RequestedUris, u => u.AbsolutePath.Contains("acme.barcodescanner.android", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(httpHandler.RequestedUris, u => u.AbsolutePath.Contains("acme.barcodescanner.apple", StringComparison.OrdinalIgnoreCase));
        }

        // List command returns installed plugin cleanly.
        using (var listOut = new StringWriter())
        using (var listErr = new StringWriter())
        {
            int code = await RaviaCliApp.RunAsync(["plugin", "list", "--project", ws.Path, "--json"], listOut, listErr);
            Assert.Equal(0, code);
            Assert.Contains("Ravia.Camera", listOut.ToString(), StringComparison.Ordinal);
        }
    }

    internal static void CreateSplitPerOsWorkspace(string rootDir, bool includeLinux)
    {
        string sharedDir = Path.Combine(rootDir, "MyApp.Shared");
        string winDir = Path.Combine(rootDir, "MyApp.Windows");
        string androidDir = Path.Combine(rootDir, "MyApp.Android");
        string macDir = Path.Combine(rootDir, "MyApp.MacOS");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(winDir);
        Directory.CreateDirectory(androidDir);
        Directory.CreateDirectory(macDir);

        File.WriteAllText(Path.Combine(sharedDir, "MyApp.Shared.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>Library</RaviaAppRole>
                <RaviaVersion>0.1.0-alpha.6</RaviaVersion>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
            </Project>
            """);

        File.WriteAllText(Path.Combine(winDir, "MyApp.Windows.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(androidDir, "MyApp.Android.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-android</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(macDir, "MyApp.MacOS.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
                <RaviaDesktopHost>MacOS</RaviaDesktopHost>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        string linuxProjEntry = string.Empty;
        if (includeLinux)
        {
            string linuxDir = Path.Combine(rootDir, "MyApp.Linux");
            Directory.CreateDirectory(linuxDir);
            File.WriteAllText(Path.Combine(linuxDir, "MyApp.Linux.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>Linux</RaviaDesktopHost>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
                  </ItemGroup>
                </Project>
                """);
            linuxProjEntry = "\n  <Project Path=\"MyApp.Linux/MyApp.Linux.csproj\" />";
        }

        File.WriteAllText(Path.Combine(rootDir, "MyApp.slnx"), $"""
            <Solution>
              <Project Path="MyApp.Shared/MyApp.Shared.csproj" />
              <Project Path="MyApp.Windows/MyApp.Windows.csproj" />
              <Project Path="MyApp.Android/MyApp.Android.csproj" />
              <Project Path="MyApp.MacOS/MyApp.MacOS.csproj" />{linuxProjEntry}
            </Solution>
            """);
    }

    [Fact]
    public async Task ExternalReview_Regressions_Discovery_Cli_Lock_Props_Schema_Updates_Overrides_Dedup_Cache()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);

        // 1. P1 #2: Split workspace discovery from root, .slnx, head subdirectory, and explicit .csproj must match identically.
        using (var splitWs = new TempM9c1Dir())
        {
            CreateSplitPerOsWorkspace(splitWs.Path, includeLinux: false);
            string winDir = Path.Combine(splitWs.Path, "MyApp.Windows");
            string winCsproj = Path.Combine(winDir, "MyApp.Windows.csproj");
            string slnxPath = Path.Combine(splitWs.Path, "MyApp.slnx");

            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(null, splitWs.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? wsRoot, out _));
            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(slnxPath, splitWs.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? wsSlnx, out _));
            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(null, winDir, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? wsHeadDir, out _));
            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(winCsproj, splitWs.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? wsCsproj, out _));

            Assert.Equal(wsRoot!.WorkspaceRoot, wsSlnx!.WorkspaceRoot);
            Assert.Equal(wsRoot.WorkspaceRoot, wsHeadDir!.WorkspaceRoot);
            Assert.Equal(wsRoot.WorkspaceRoot, wsCsproj!.WorkspaceRoot);
            Assert.Equal(wsRoot.Projects.Count, wsHeadDir.Projects.Count);
            Assert.Equal(wsRoot.Projects.Count, wsCsproj.Projects.Count);
        }

        // 2. P1 #4: Malformed options before --dry-run must exit 2 and perform zero workspace mutations.
        using (var cliWs = new TempM9c1Dir())
        {
            CreateSplitPerOsWorkspace(cliWs.Path, includeLinux: false);
            var svc = PluginWorkflowService.CreateDefault();
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", cliWs.Path, cliWs.Path, Sources: [feedDir.Path]))).Succeeded);
            byte[] cfgBefore = File.ReadAllBytes(Path.Combine(cliWs.Path, "ravia.plugins.json"));

            using var o1 = new StringWriter();
            using var e1 = new StringWriter();
            int remExit = await PluginCommand.RunManageSubcommandAsync(
                "remove",
                ["Acme.BarcodeScanner", "--project", cliWs.Path, "--source", "--dry-run"],
                o1,
                e1,
                cliWs.Path,
                svc,
                CancellationToken.None);
            Assert.Equal(2, remExit);
            Assert.Contains("Missing value for '--source'", e1.ToString(), StringComparison.Ordinal);
            Assert.Equal(cfgBefore, File.ReadAllBytes(Path.Combine(cliWs.Path, "ravia.plugins.json")));

            using var o2 = new StringWriter();
            using var e2 = new StringWriter();
            int addExit = await AddCommand.ExecutePluginAddAsync(
                ["Acme.PortableCharts", "--project", cliWs.Path, "--source", "--dry-run"],
                mappedPluginIdOverride: null,
                o2,
                e2,
                cliWs.Path,
                svc,
                CancellationToken.None);
            Assert.Equal(2, addExit);
            Assert.Contains("Missing value for '--source'", e2.ToString(), StringComparison.Ordinal);
            Assert.Equal(cfgBefore, File.ReadAllBytes(Path.Combine(cliWs.Path, "ravia.plugins.json")));
        }

        // 3. P2 #1, #2, #3, #4, #5: Lock content hash verification, generated props body integrity, project import check,
        //    immediate app-config schema validation, and structurally corrupt lock safety.
        using (var driftWs = new TempM9c1Dir())
        using (var mutableFeed = new TempM9c1Dir())
        {
            M9PluginTestFeedBuilder.PopulateStandardFeed(mutableFeed.Path);
            CreateSplitPerOsWorkspace(driftWs.Path, includeLinux: false);
            var svc = PluginWorkflowService.CreateDefault();

            RaviaPluginCommandReport addOk = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                driftWs.Path,
                driftWs.Path,
                Version: "2.4.0",
                Sources: [mutableFeed.Path]));
            Assert.True(addOk.Succeeded);

            // P2 #1: Replace package contents under identical ID & version -> check must detect hash mismatch (RAVPLG005).
            string nupkgPath = Path.Combine(mutableFeed.Path, "Acme.BarcodeScanner.2.4.0.nupkg");
            byte[] originalNupkg = File.ReadAllBytes(nupkgPath);
            M9PluginTestFeedBuilder.CreateNupkg(
                mutableFeed.Path,
                "Acme.BarcodeScanner",
                "2.4.0",
                description: "Tampered payload with identical version",
                manifestJson: M9PluginTestFeedBuilder.AcmeBarcodeScanner240Manifest);
            RaviaPluginCommandReport hashCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.False(hashCheck.Succeeded);
            Assert.Contains(hashCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
            File.WriteAllBytes(nupkgPath, originalNupkg);

            // P2 #2: Delete a generated <PackageReference> line while keeping embedded hashes intact -> check must detect drift.
            string propsPath = Path.Combine(driftWs.Path, "ravia.plugins.generated.props");
            string origProps = File.ReadAllText(propsPath);
            string tamperedProps = origProps.Replace("    <PackageReference Include=\"Acme.BarcodeScanner.Apple\" Version=\"[2.4.0]\" />\n", string.Empty, StringComparison.Ordinal);
            Assert.NotEqual(origProps, tamperedProps);
            File.WriteAllText(propsPath, tamperedProps);
            RaviaPluginCommandReport bodyCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.False(bodyCheck.Succeeded);
            Assert.Contains(bodyCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
            File.WriteAllText(propsPath, origProps);

            // P2 #3: Remove or misdirect a project's <Import> -> check must detect RAVPLG005.
            string winCsproj = Path.Combine(driftWs.Path, "MyApp.Windows", "MyApp.Windows.csproj");
            string origWinCsproj = File.ReadAllText(winCsproj);
            File.WriteAllText(winCsproj, origWinCsproj.Replace("../ravia.plugins.generated.props", "../../other/ravia.plugins.generated.props", StringComparison.Ordinal));
            RaviaPluginCommandReport importCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.False(importCheck.Succeeded);
            Assert.Contains(importCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping && d.Message.Contains("MyApp.Windows.csproj", StringComparison.Ordinal));
            File.WriteAllText(winCsproj, origWinCsproj);

            // P2 #5: Structurally corrupt lock with null adapters/plugins must not NRE; full restore rebuilds it cleanly.
            string lockPath = Path.Combine(driftWs.Path, "ravia.plugins.lock.json");
            File.WriteAllText(lockPath, "{\"schemaVersion\":1,\"resolverVersion\":\"1.0\",\"inputDigest\":\"sha256:0000000000000000000000000000000000000000000000000000000000000000\",\"plugins\":[null]}");
            RaviaPluginCommandReport corruptCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.False(corruptCheck.Succeeded);
            RaviaPluginCommandReport corruptRebuild = await svc.RestoreAsync(new RaviaPluginRestoreRequest(driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.True(corruptRebuild.Succeeded);

            // P2 #4: Invalid ravia.plugins.json ({} or unknown root field) rejected cleanly with RAVPLG001 before clone/list/update.
            string cfgPath = Path.Combine(driftWs.Path, "ravia.plugins.json");
            File.WriteAllText(cfgPath, "{}");
            RaviaPluginListReport emptyList = await svc.ListAsync(driftWs.Path, driftWs.Path);
            Assert.False(emptyList.Succeeded);
            Assert.Contains(emptyList.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

            File.WriteAllText(cfgPath, "{\"plugins\":{},\"unexpectedRoot\":true}");
            RaviaPluginCommandReport unknownUpdate = await svc.UpdateAsync(new RaviaPluginUpdateRequest(null, driftWs.Path, driftWs.Path, Sources: [mutableFeed.Path]));
            Assert.False(unknownUpdate.Succeeded);
            Assert.Contains(unknownUpdate.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        }

        // 4. P2 #6: Implicit downgrade prevented on ordinary update; explicit --version downgrade succeeds.
        using (var updWs = new TempM9c1Dir())
        using (var oldOnlyFeed = new TempM9c1Dir())
        using (var newerFeed = new TempM9c1Dir())
        {
            CreateSplitPerOsWorkspace(updWs.Path, includeLinux: false);
            M9PluginTestFeedBuilder.CreateNupkg(
                oldOnlyFeed.Path,
                "Acme.BarcodeScanner",
                "2.4.0",
                manifestJson: M9PluginTestFeedBuilder.AcmeBarcodeScanner240Manifest);
            M9PluginTestFeedBuilder.CreateNupkg(
                newerFeed.Path,
                "Acme.BarcodeScanner",
                "2.5.0",
                manifestJson: M9PluginTestFeedBuilder.AcmeBarcodeScanner240Manifest.Replace("2.4.0", "2.5.0", StringComparison.Ordinal));
            var svc = PluginWorkflowService.CreateDefault();

            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", updWs.Path, updWs.Path, Version: "2.5.0", Sources: [newerFeed.Path]))).Succeeded);
            RaviaPluginCommandReport noDowngrade = await svc.UpdateAsync(new RaviaPluginUpdateRequest(
                "Acme.BarcodeScanner",
                updWs.Path,
                updWs.Path,
                Sources: [oldOnlyFeed.Path]));
            Assert.True(noDowngrade.Succeeded);
            Assert.False(noDowngrade.Modified);
            Assert.Contains("\"2.5.0\"", File.ReadAllText(Path.Combine(updWs.Path, "ravia.plugins.json")), StringComparison.Ordinal);

            RaviaPluginCommandReport explicitDowngrade = await svc.UpdateAsync(new RaviaPluginUpdateRequest(
                "Acme.BarcodeScanner",
                updWs.Path,
                updWs.Path,
                Version: "2.4.0",
                Sources: [oldOnlyFeed.Path]));
            Assert.True(explicitDowngrade.Succeeded);
            Assert.True(explicitDowngrade.Modified);
            Assert.Contains("\"2.4.0\"", File.ReadAllText(Path.Combine(updWs.Path, "ravia.plugins.json")), StringComparison.Ordinal);
        }

        // 5. P2 #7: Inactive override declaring extra supported RIDs (linux-arm64 + linux-x64 while workspace only has linux-arm64)
        //    must succeed on Windows-only restore after full restore, and still fail when linux-x64 is later added to workspace.
        using (var ovWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(ovWs.Path, "MultiApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaPluginTargets>windows/win-arm64;linux/linux-arm64</RaviaPluginTargets>
                  </PropertyGroup>
                </Project>
                """);

            using var baseClient = new LocalAndHttpPluginFeedClient();
            var recorder = new RecordingPluginFeedClient(baseClient);
            var svc = new PluginWorkflowService(recorder);

            RaviaPluginCommandReport addOv = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                ovWs.Path,
                ovWs.Path,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase)
                {
                    ["linux"] = new()
                    {
                        Package = "Community.Acme.Scanner.Linux",
                        Version = "1.1.0",
                        Rids = ["linux-arm64", "linux-x64"],
                    },
                },
                Sources: [feedDir.Path]));
            Assert.True(addOv.Succeeded);

            recorder.FetchedPackages.Clear();
            RaviaPluginCommandReport winRestore = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
                ovWs.Path,
                ovWs.Path,
                Platform: "windows",
                Sources: [feedDir.Path]));
            Assert.True(winRestore.Succeeded);
            Assert.DoesNotContain(recorder.FetchedPackages, p => string.Equals(p.Id, "Community.Acme.Scanner.Linux", StringComparison.OrdinalIgnoreCase));

            // Adding linux-x64 to the workspace makes linux-x64 unverified in the existing lock -> must require full restore.
            File.WriteAllText(Path.Combine(ovWs.Path, "MultiApp.csproj"), File.ReadAllText(Path.Combine(ovWs.Path, "MultiApp.csproj"))
                .Replace("windows/win-arm64;linux/linux-arm64", "windows/win-arm64;linux/linux-arm64;linux/linux-x64", StringComparison.Ordinal));
            RaviaPluginCommandReport staleWinRestore = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
                ovWs.Path,
                ovWs.Path,
                Platform: "windows",
                Sources: [feedDir.Path]));
            Assert.False(staleWinRestore.Succeeded);
            Assert.Contains(staleWinRestore.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
        }

        // 6. P2 #8 & P3 #1: Self-contained adapter (adapter.Package == plugin.Id) emits no duplicate <PackageReference>,
        //    and automatic version selection + resolve fetches the selected public package only once.
        using (var dedupWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(dedupWs.Path, "LinuxApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Linux</RaviaDesktopHost>
                    <RuntimeIdentifier>linux-arm64</RuntimeIdentifier>
                  </PropertyGroup>
                </Project>
                """);

            using var baseClient = new LocalAndHttpPluginFeedClient();
            var recorder = new RecordingPluginFeedClient(baseClient);
            var svc = new PluginWorkflowService(recorder);

            RaviaPluginCommandReport addSelf = await svc.AddAsync(new RaviaPluginAddRequest(
                "Community.Acme.Scanner.Linux",
                dedupWs.Path,
                dedupWs.Path,
                Sources: [feedDir.Path]));
            Assert.True(addSelf.Succeeded);

            // P3 #1: Fetched once (operation-scoped cache avoids duplicate fetch across SelectPluginVersionAsync + ResolveAsync).
            int selfFetches = recorder.FetchedPackages.Count(p =>
                string.Equals(p.Id, "Community.Acme.Scanner.Linux", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Version, "1.1.0", StringComparison.Ordinal));
            Assert.Equal(1, selfFetches);

            // P2 #8: Single-project App must reference Community.Acme.Scanner.Linux only once in generated props.
            string propsXml = File.ReadAllText(Path.Combine(dedupWs.Path, "ravia.plugins.generated.props"));
            int refCount = System.Text.RegularExpressions.Regex.Matches(
                propsXml,
                "<PackageReference\\s+Include=\"Community\\.Acme\\.Scanner\\.Linux\"",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count;
            Assert.Equal(1, refCount);
        }

        // 7. Follow-up review regressions:
        //    (a) Manually appending an unverified RID to an inactive override must fail selected-target restore with 0 writes.
        //    (b) Disabled generated-props import (`Condition="false"`) must fail `check`.
        //    (c) Multi-target desktop + browser project (`net11.0;net11.0-browser`) preserves both target families.
        //    (d) `verify` on `.nupkg` with null platform spec + non-empty deps returns RAVPLG002 JSON (no NRE).
        //    (e) Unknown `--platform windwos` exits 2 on both `check` and `restore --dry-run`.
        using (var followWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(followWs.Path, "MultiApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaPluginTargets>windows/win-arm64;linux/linux-arm64</RaviaPluginTargets>
                  </PropertyGroup>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                followWs.Path,
                followWs.Path,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase)
                {
                    ["linux"] = new()
                    {
                        Package = "Community.Acme.Scanner.Linux",
                        Version = "1.1.0",
                        Rids = ["linux-arm64"],
                    },
                },
                Sources: [feedDir.Path]))).Succeeded);

            // (a) Append an unsupported RID manually to ravia.plugins.json -> Windows-only restore must reject with 0 writes.
            string cfgPath = Path.Combine(followWs.Path, "ravia.plugins.json");
            string lockPath = Path.Combine(followWs.Path, "ravia.plugins.lock.json");
            string editedCfg = File.ReadAllText(cfgPath).Replace("\"linux-arm64\"", "\"linux-arm64\", \"linux-riscv64\"", StringComparison.Ordinal);
            File.WriteAllText(cfgPath, editedCfg);
            byte[] lockBefore = File.ReadAllBytes(lockPath);

            RaviaPluginCommandReport changedOvRes = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
                followWs.Path,
                followWs.Path,
                Platform: "windows",
                Sources: [feedDir.Path]));
            Assert.False(changedOvRes.Succeeded);
            Assert.Contains(changedOvRes.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);
            Assert.Equal(lockBefore, File.ReadAllBytes(lockPath));

            // Restore valid config, then test (b) Condition="false" on generated import fails check.
            File.WriteAllText(cfgPath, editedCfg.Replace("\"linux-arm64\", \"linux-riscv64\"", "\"linux-arm64\"", StringComparison.Ordinal));
            string csprojPath = Path.Combine(followWs.Path, "MultiApp.csproj");
            string origCsproj = File.ReadAllText(csprojPath);
            File.WriteAllText(csprojPath, origCsproj.Replace("Condition=\"Exists('ravia.plugins.generated.props')\"", "Condition=\"false\"", StringComparison.Ordinal));
            RaviaPluginCommandReport disabledImportCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(followWs.Path, followWs.Path, Sources: [feedDir.Path]));
            Assert.False(disabledImportCheck.Succeeded);
            Assert.Contains(disabledImportCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);

            // (e) Unknown platform selector exits 2 on check and restore --dry-run.
            using var errOut = new StringWriter();
            using var errErr = new StringWriter();
            int badCheckExit = await PluginCommand.RunManageSubcommandAsync("check", ["--project", followWs.Path, "--platform", "windwos"], errOut, errErr, followWs.Path, svc, CancellationToken.None);
            Assert.Equal(2, badCheckExit);
            int badRestoreExit = await PluginCommand.RunManageSubcommandAsync("restore", ["--project", followWs.Path, "--platform", "windwos", "--dry-run"], errOut, errErr, followWs.Path, svc, CancellationToken.None);
            Assert.Equal(2, badRestoreExit);
        }

        // (c) Combined desktop + browser multi-TFM project preserves both desktop and browser targets.
        using (var comboWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(comboWs.Path, "ComboApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFrameworks>net11.0;net11.0-browser</TargetFrameworks>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);
            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(comboWs.Path, comboWs.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? comboDiscovered, out _));
            Assert.Contains(comboDiscovered!.AllDeclaredTargets, t => t.Os == "macos" && t.Rid == "osx-arm64");
            Assert.Contains(comboDiscovered.AllDeclaredTargets, t => t.Os == "web" && t.Rid == "browser-wasm");

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport comboAdd = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.PortableCharts",
                comboWs.Path,
                comboWs.Path,
                Sources: [feedDir.Path]));
            Assert.True(comboAdd.Succeeded);
            string comboProps = File.ReadAllText(Path.Combine(comboWs.Path, "ravia.plugins.generated.props"));
            Assert.Contains(";macos/osx-arm64;", comboProps, StringComparison.Ordinal);
            Assert.Contains(";web/browser-wasm;", comboProps, StringComparison.Ordinal);
        }

        // (d) Package verification with null platform spec + non-empty dependencies returns structured RAVPLG002 (no NRE).
        using (var badPkgDir = new TempM9c1Dir())
        {
            string badNupkg = M9PluginTestFeedBuilder.CreateNupkg(
                badPkgDir.Path,
                "Bad.NullPlatform",
                "1.0.0",
                dependencies: [("Ravia", "0.1.0-alpha.6")],
                manifestJson: "{\"schemaVersion\":1,\"id\":\"Bad.NullPlatform\",\"version\":\"1.0.0\",\"kind\":\"native\",\"platforms\":{\"ios\":null}}");
            using var vOut = new StringWriter();
            using var vErr = new StringWriter();
            int vExit = await PluginCommand.RunManageSubcommandAsync("verify", [badNupkg, "--json"], vOut, vErr, badPkgDir.Path, service: null, CancellationToken.None);
            Assert.Equal(1, vExit);
            Assert.Contains(RaviaPluginDiagnosticCode.InvalidMetadataOrSchema, vOut.ToString(), StringComparison.Ordinal);
        }

        // 8. Round 3 follow-up regressions:
        //    (a) Disabled <ImportGroup Condition="false"> fails `check` (both generated props & CPM versions); enabled <ImportGroup> passes.
        //    (b) Conditional browser RID with net11.0;net11.0-browser and no explicit desktop host preserves all 5 desktop targets + web.
        //    (c) Temporary `check --platform windows` probe preserves previously verified Linux override superset (0 fetches).
        //    (d) Malformed RID (`--rid win-`) exits 2 on both `check` and `restore --dry-run`.
        using (var r3Ws = new TempM9c1Dir())
        {
            string csproj = Path.Combine(r3Ws.Path, "LinuxOnlyApp.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaPluginTargets>linux/linux-arm64</RaviaPluginTargets>
                  </PropertyGroup>
                </Project>
                """);

            using var baseClient = new LocalAndHttpPluginFeedClient();
            var recorder = new RecordingPluginFeedClient(baseClient);
            var svc = new PluginWorkflowService(recorder);

            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                r3Ws.Path,
                r3Ws.Path,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase)
                {
                    ["linux"] = new()
                    {
                        Package = "Community.Acme.Scanner.Linux",
                        Version = "1.1.0",
                        Rids = ["linux-arm64", "linux-x64"],
                    },
                },
                Sources: [feedDir.Path]))).Succeeded);

            // (c) Probing an additional supported platform (`windows`) keeps verified inactive Linux override valid with 0 Linux fetches.
            recorder.FetchedPackages.Clear();
            RaviaPluginCommandReport probeWin = await svc.CheckAsync(new RaviaPluginCheckRequest(
                r3Ws.Path,
                r3Ws.Path,
                Platform: "windows",
                Sources: [feedDir.Path]));
            Assert.True(probeWin.Succeeded, probeWin.Error);
            Assert.DoesNotContain(recorder.FetchedPackages, p => string.Equals(p.Id, "Community.Acme.Scanner.Linux", StringComparison.OrdinalIgnoreCase));

            // (a) Disabled <ImportGroup Condition="false"> must fail `check`; enabled <ImportGroup Condition="true"> passes.
            string validCsproj = File.ReadAllText(csproj);
            string disabledGroupCsproj = validCsproj.Replace(
                "<Import Project=\"ravia.plugins.generated.props\" Condition=\"Exists('ravia.plugins.generated.props')\" />",
                "<ImportGroup Condition=\"false\"><Import Project=\"ravia.plugins.generated.props\" Condition=\"Exists('ravia.plugins.generated.props')\" /></ImportGroup>",
                StringComparison.Ordinal);
            File.WriteAllText(csproj, disabledGroupCsproj);
            RaviaPluginCommandReport disabledGroupCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(r3Ws.Path, r3Ws.Path, Sources: [feedDir.Path]));
            Assert.False(disabledGroupCheck.Succeeded);
            Assert.Contains(disabledGroupCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);

            File.WriteAllText(csproj, disabledGroupCsproj.Replace("Condition=\"false\"", "Condition=\"true\"", StringComparison.Ordinal));
            RaviaPluginCommandReport enabledGroupCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(r3Ws.Path, r3Ws.Path, Sources: [feedDir.Path]));
            Assert.True(enabledGroupCheck.Succeeded, enabledGroupCheck.Error);

            // (d) Malformed RID `win-` returns exit code 2 on both `check` and `restore --dry-run`.
            using var r3Out = new StringWriter();
            using var r3Err = new StringWriter();
            Assert.Equal(2, await PluginCommand.RunManageSubcommandAsync("check", ["--project", r3Ws.Path, "--platform", "windows", "--rid", "win-"], r3Out, r3Err, r3Ws.Path, svc, CancellationToken.None));
            Assert.Equal(2, await PluginCommand.RunManageSubcommandAsync("restore", ["--project", r3Ws.Path, "--platform", "windows", "--rid", "win-", "--dry-run"], r3Out, r3Err, r3Ws.Path, svc, CancellationToken.None));
        }

        // (b) Conditional browser RID alongside net11.0;net11.0-browser (no explicit RaviaDesktopHost) preserves all 5 desktop targets + web.
        using (var condBrowserWs = new TempM9c1Dir())
        {
            File.WriteAllText(Path.Combine(condBrowserWs.Path, "CondBrowserApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFrameworks>net11.0;net11.0-browser</TargetFrameworks>
                    <RuntimeIdentifier Condition="'$(TargetFramework)' == 'net11.0-browser'">browser-wasm</RuntimeIdentifier>
                  </PropertyGroup>
                </Project>
                """);
            Assert.True(RaviaPluginWorkspaceDiscovery.TryDiscover(condBrowserWs.Path, condBrowserWs.Path, SystemDoctorEnvironment.Instance, out RaviaPluginWorkspace? ws, out _));
            Assert.Contains(ws!.AllDeclaredTargets, t => t.Os == "macos" && t.Rid == "osx-arm64");
            Assert.Contains(ws.AllDeclaredTargets, t => t.Os == "windows" && t.Rid == "win-arm64");
            Assert.Contains(ws.AllDeclaredTargets, t => t.Os == "windows" && t.Rid == "win-x64");
            Assert.Contains(ws.AllDeclaredTargets, t => t.Os == "linux" && t.Rid == "linux-arm64");
            Assert.Contains(ws.AllDeclaredTargets, t => t.Os == "linux" && t.Rid == "linux-x64");
            Assert.Contains(ws.AllDeclaredTargets, t => t.Os == "web" && t.Rid == "browser-wasm");
        }
    }
}
