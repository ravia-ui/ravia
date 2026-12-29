using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Lane D (<c>M9c.2</c>) hermetic outside-framework end-to-end verification covering blocking matrix
/// <c>MF1</c>–<c>MF8</c>:
/// <list type="bullet">
/// <item>Packs 9 first-party Ravia packages (including <c>Ravia.Gpu</c> and single-TFM <c>Ravia.Video.Apple</c>) into a temp local feed.</item>
/// <item>Copies <c>tests/Ravia.M9c.ExternalFixtures/</c> outside the repository, packs all 7 external <c>Acme.*</c>/<c>Community.Acme.*</c> packages, and audits zero <c>RaviaRepoRoot</c> / zero <c>InternalsVisibleTo</c>.</item>
/// <item>Audits all 8 <c>ravia/ravia.plugin.json</c> manifests (4 first-party + 4 external), zero-manifest official adapter stubs, <c>&lt;Version&gt;</c> parity with <c>Directory.Build.props</c>, zero Objective-C/AVFoundation P/Invokes in <c>Ravia.Video.dll</c>, and public parameterless <c>AppleVideoPlugin</c> in <c>Ravia.Video.Apple.dll</c>.</item>
/// <item>Builds &amp; executes <c>Acme.ExternalConsumer</c> strictly from the local feed with <c>&lt;packageSourceMapping&gt;</c> in both Debug/CoreCLR and Release NativeAOT (<c>PublishAot=true</c>).</item>
/// </list>
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "packages")]
public sealed partial class LaneDM9c2ExternalFixtureTests
{
    private static readonly HashSet<string> AllowedManifestRootKeys = new(StringComparer.Ordinal)
    {
        "schemaVersion",
        "id",
        "version",
        "kind",
        "raviaVersionRange",
        "platforms",
    };

    private static readonly HashSet<string> AllowedPlatformSpecKeys = new(StringComparer.Ordinal)
    {
        "package",
        "version",
        "rids",
        "simulatorRids",
        "minOsVersion",
        "nativeAssetKinds",
        "entryPoint",
        "permissions",
        "requiredCapabilities",
        "optionalCapabilities",
        "optionsSchema",
    };

    private static readonly HashSet<string> AllowedOsKeys = new(StringComparer.Ordinal)
    {
        "windows",
        "linux",
        "macos",
        "ios",
        "android",
        "web",
    };

    private static readonly HashSet<string> AllowedNativeAssetKinds = new(StringComparer.Ordinal)
    {
        "dll",
        "so",
        "dylib",
        "xcframework",
        "framework",
        "aar",
        "jar",
        "a",
        "lib",
        "wasm",
        "js",
    };

    private static readonly HashSet<string> ForbiddenKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "installScript",
        "postInstall",
        "preInstall",
        "scripts",
        "command",
        "commands",
        "sourceFragment",
        "importPath",
        "msbuildImport",
        "generatedAt",
        "timestamp",
        "localCachePath",
        "cacheDir",
        "token",
        "apiKey",
        "password",
        "secret",
    };

    private static readonly HashSet<string> KnownRaviaPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Camera",
        "Microphone",
        "PhotoLibrary",
        "PhotoLibraryAdd",
        "LocationWhenInUse",
        "LocationAlways",
        "FaceId",
        "Biometrics",
        "Contacts",
        "Calendars",
        "Bluetooth",
        "Motion",
        "SpeechRecognition",
        "LocalNetwork",
        "Tracking",
        "Notifications",
        "Internet",
        "NetworkState",
        "Vibrate",
        "WakeLock",
        "BackgroundAudio",
        "BackgroundLocation",
        "BackgroundFetch",
        "BackgroundProcessing",
        "BackgroundRemoteNotifications",
    };

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex QualifiedTypeNameRegex();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageIdRegex();

    [GeneratedRegex(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExactSemVerRegex();

    [GeneratedRegex(@"\A(?:<=|>=|<|>|=)?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerRangeClauseRegex();

    [GeneratedRegex(@"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){0,3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MinOsVersionRegex();

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9.]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RidRegex();

    [GeneratedRegex(@"\A[a-z][a-z0-9_-]*(\.[a-z][a-z0-9_-]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CapabilityIdRegex();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._/-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OptionsSchemaRegex();

    [Fact]
    public void MF1_Through_MF8_HermeticExternalFixturesManifestAuditAndNativeAotConsumer()
    {
        string repoRoot = FindRepoRoot();
        string raviaVersion = ReadRepoPackageVersion(repoRoot);
        string fixturesSourceDir = Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures");
        Assert.True(Directory.Exists(fixturesSourceDir), $"External fixtures directory missing: {fixturesSourceDir}");

        // MF1 source audit: external fixtures must contain ZERO RaviaRepoRoot, InternalsVisibleTo, or repo ProjectReference.
        AuditExternalFixtureSources(fixturesSourceDir);

        string tempBase = OperatingSystem.IsMacOS() ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-m9c2-{Guid.NewGuid():N}");
        try
        {
            string feedDir = Path.Combine(tempRoot, "feed");
            string extDir = Path.Combine(tempRoot, "ext");
            string isolatedCacheDir = Path.Combine(tempRoot, "nuget-cache");
            Directory.CreateDirectory(feedDir);
            Directory.CreateDirectory(extDir);
            Directory.CreateDirectory(isolatedCacheDir);

            // 1. Pack 9 first-party Ravia packages (including Ravia.Gpu and single-TFM Ravia.Video.Apple) into local feed (D-EXT-2).
            string[] raviaProjects =
            [
                "src/Ravia.Bridge/Ravia.Bridge.csproj",
                "src/Ravia/Ravia.csproj",
                "src/Ravia.Gpu/Ravia.Gpu.csproj",
                "src/Ravia.Host/Ravia.Host.csproj",
                "src/Ravia.Video/Ravia.Video.csproj",
                "src/Ravia.Video.Apple/Ravia.Video.Apple.csproj",
                "src/Ravia.Camera/Ravia.Camera.csproj",
                "src/Ravia.Audio/Ravia.Audio.csproj",
                "src/Ravia.WebView/Ravia.WebView.csproj",
            ];

            foreach (string relProj in raviaProjects)
            {
                string fullProj = Path.Combine(repoRoot, relProj);
                (int exit, string output) = RunProcess(
                    "dotnet",
                    $"pack \"{fullProj}\" -c Release -o \"{feedDir}\" -nr:false -p:TreatWarningsAsErrors=true",
                    repoRoot);
                Assert.True(exit == 0, $"Failed to pack {relProj} ({exit}):\n{output}");
            }

            // 2. Audit Ravia.Video.dll IL (zero ObjC/AVFoundation/CoreVideo/CoreMedia/QuartzCore P/Invokes & zero Ravia.Video.Apple ref)
            //    and Ravia.Video.Apple.dll IL (public parameterless Ravia.Video.Apple.AppleVideoPlugin) (MF7).
            AuditVideoExtractionPackages(feedDir, raviaVersion);

            // 3. Audit all 4 first-party D5 manifests inside their packed .nupkg files + exact <Version> parity (MF8).
            AuditFirstPartyManifestsInFeed(feedDir, raviaVersion);

            // 4. Copy tests/Ravia.M9c.ExternalFixtures/ completely outside the Ravia repo and configure hermetic NuGet.Config (D-EXT-1, D-EXT-2).
            CopyDirectoryRecursive(fixturesSourceDir, extDir);
            string hostNuGetCache = ResolveHostNuGetGlobalPackagesFolder();
            WriteHermeticNuGetConfig(Path.Combine(extDir, "NuGet.Config"), feedDir, hostNuGetCache);

            var extEnv = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["NUGET_PACKAGES"] = isolatedCacheDir,
            };

            // 5. Pack all 7 external fixture packages in dependency order into the local feed.
            string[] externalPackages =
            [
                "Acme.BarcodeScanner/Acme.BarcodeScanner.csproj",
                "Acme.BarcodeScanner.Apple/Acme.BarcodeScanner.Apple.csproj",
                "Acme.BarcodeScanner.Windows/Acme.BarcodeScanner.Windows.csproj",
                "Acme.BarcodeScanner.Android/Acme.BarcodeScanner.Android.csproj",
                "Community.Acme.Scanner.Linux/Community.Acme.Scanner.Linux.csproj",
                "Acme.PortableCharts/Acme.PortableCharts.csproj",
                "Acme.ViewportProbe/Acme.ViewportProbe.csproj",
            ];

            foreach (string relProj in externalPackages)
            {
                string fullProj = Path.Combine(extDir, relProj);
                (int exit, string output) = RunProcess(
                    "dotnet",
                    $"pack \"{fullProj}\" -c Release -o \"{feedDir}\" -nr:false -p:RaviaPackageVersion={raviaVersion} -p:TreatWarningsAsErrors=true",
                    extDir,
                    extEnv);
                Assert.True(exit == 0, $"Failed to pack external fixture {relProj} ({exit}):\n{output}");
            }

            // 6. Audit all 7 external .nupkg files: 4 manifest-bearing packages pass D5 schema, 3 official adapter stubs pack ZERO manifest,
            //    and every manifest entryPoint resolves to a public parameterless type in its packed adapter DLL (MF1, MF8).
            AuditExternalFixturePackages(feedDir);

            // 7. Build & run Acme.ExternalConsumer in Debug/CoreCLR (MF1-MF5, MF7).
            string consumerProj = Path.Combine(extDir, "Acme.ExternalConsumer", "Acme.ExternalConsumer.csproj");
            (int dbgExit, string dbgOutput) = RunProcess(
                "dotnet",
                $"run --project \"{consumerProj}\" -c Debug -nr:false -p:RaviaPackageVersion={raviaVersion} -p:TreatWarningsAsErrors=true",
                extDir,
                extEnv);
            Assert.True(dbgExit == 0, $"Debug Acme.ExternalConsumer failed ({dbgExit}):\n{dbgOutput}");
            Assert.Contains("M9C2_EXTERNAL_CONSUMER_PASS", dbgOutput, StringComparison.Ordinal);

            // 8. Publish & execute Acme.ExternalConsumer under Release NativeAOT (PublishAot=true) with zero trim/AOT warnings (MF5, MF6, MF7).
            string rid = ResolveCurrentRid();
            string publishDir = Path.Combine(extDir, "Acme.ExternalConsumer", "publish-aot");
            (int pubExit, string pubOutput) = RunProcess(
                "dotnet",
                $"publish \"{consumerProj}\" -c Release -r {rid} -o \"{publishDir}\" -nr:false -p:PublishAot=true -p:DebugSymbols=false -p:StripSymbols=false -p:RaviaPackageVersion={raviaVersion} -p:TreatWarningsAsErrors=true",
                extDir,
                extEnv,
                timeoutMs: 240_000);
            Assert.True(pubExit == 0, $"Release NativeAOT publish failed ({pubExit}):\n{pubOutput}");
            Assert.DoesNotContain("IL2026", pubOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("IL3050", pubOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("IL2104", pubOutput, StringComparison.Ordinal);

            string binaryPath = Path.Combine(publishDir, OperatingSystem.IsWindows() ? "Acme.ExternalConsumer.exe" : "Acme.ExternalConsumer");
            Assert.True(File.Exists(binaryPath), $"Expected NativeAOT consumer binary at {binaryPath}");

            (int aotExit, string aotOutput) = RunProcess(binaryPath, string.Empty, publishDir);
            Assert.True(aotExit == 0, $"Release NativeAOT Acme.ExternalConsumer failed ({aotExit}):\n{aotOutput}");
            Assert.Contains("M9C2_EXTERNAL_CONSUMER_PASS", aotOutput, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void AuditExternalFixtureSources(string fixturesSourceDir)
    {
        foreach (string file in Directory.EnumerateFiles(fixturesSourceDir, "*", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.Ordinal) ||
                normalized.Contains("/obj/", StringComparison.Ordinal))
            {
                continue;
            }

            string ext = Path.GetExtension(file);
            if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".props", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".targets", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.DoesNotContain("RaviaRepoRoot", text, StringComparison.Ordinal);
            Assert.DoesNotContain("InternalsVisibleTo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("<ProjectReference", text, StringComparison.Ordinal);
        }
    }

    private static void AuditVideoExtractionPackages(string feedDir, string raviaVersion)
    {
        string videoNupkg = Path.Combine(feedDir, $"Ravia.Video.{raviaVersion}.nupkg");
        string appleVideoNupkg = Path.Combine(feedDir, $"Ravia.Video.Apple.{raviaVersion}.nupkg");
        Assert.True(File.Exists(videoNupkg), $"Missing {videoNupkg}");
        Assert.True(File.Exists(appleVideoNupkg), $"Missing {appleVideoNupkg}");

        byte[] videoDllBytes = ReadEntryBytes(videoNupkg, "lib/net11.0/Ravia.Video.dll");
        using (var pe = new PEReader(new MemoryStream(videoDllBytes, writable: false)))
        {
            MetadataReader md = pe.GetMetadataReader();

            // Zero Ravia.Video.Apple assembly reference in Ravia.Video.dll.
            foreach (AssemblyReferenceHandle asmRefHandle in md.AssemblyReferences)
            {
                string refName = md.GetString(md.GetAssemblyReference(asmRefHandle).Name);
                Assert.False(
                    string.Equals(refName, "Ravia.Video.Apple", StringComparison.OrdinalIgnoreCase),
                    "Ravia.Video.dll must not reference Ravia.Video.Apple.");
            }

            // Zero Objective-C / AVFoundation / CoreVideo / CoreMedia / QuartzCore P/Invoke modules.
            int modRefCount = md.GetTableRowCount(TableIndex.ModuleRef);
            for (int row = 1; row <= modRefCount; row++)
            {
                string modName = md.GetString(md.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name);
                Assert.DoesNotContain("libobjc", modName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("AVFoundation", modName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("CoreVideo", modName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("CoreMedia", modName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("QuartzCore", modName, StringComparison.OrdinalIgnoreCase);
            }

            foreach (MethodDefinitionHandle mHandle in md.MethodDefinitions)
            {
                MethodImport import = md.GetMethodDefinition(mHandle).GetImport();
                if (!import.Module.IsNil)
                {
                    string modName = md.GetString(md.GetModuleReference(import.Module).Name);
                    Assert.DoesNotContain("libobjc", modName, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("AVFoundation", modName, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("CoreVideo", modName, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("CoreMedia", modName, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("QuartzCore", modName, StringComparison.OrdinalIgnoreCase);
                }
            }

            // Verify Ravia.Video.RaviaVideoPlugin is public with an explicit 0-arg constructor.
            AssertPublicParameterlessType(md, "Ravia.Video.RaviaVideoPlugin");
        }

        byte[] appleVideoDllBytes = ReadEntryBytes(appleVideoNupkg, "lib/net11.0/Ravia.Video.Apple.dll");
        using (var pe = new PEReader(new MemoryStream(appleVideoDllBytes, writable: false)))
        {
            MetadataReader md = pe.GetMetadataReader();
            AssertPublicParameterlessType(md, "Ravia.Video.Apple.AppleVideoPlugin");
        }
    }

    private static void AuditFirstPartyManifestsInFeed(string feedDir, string raviaVersion)
    {
        string[] firstPartyPackages = ["Ravia.Video", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView"];
        foreach (string pkgId in firstPartyPackages)
        {
            string nupkgPath = Path.Combine(feedDir, $"{pkgId}.{raviaVersion}.nupkg");
            Assert.True(File.Exists(nupkgPath), $"Missing first-party package {nupkgPath}");
            string json = ReadEntryText(nupkgPath, "ravia/ravia.plugin.json");
            ValidateD5ManifestJson(json, expectedId: pkgId, expectedVersion: raviaVersion, expectedKind: "native");
        }

        // Verify Ravia.Camera declares Camera permission across all 4 platforms (including web).
        using (JsonDocument camDoc = JsonDocument.Parse(ReadEntryText(Path.Combine(feedDir, $"Ravia.Camera.{raviaVersion}.nupkg"), "ravia/ravia.plugin.json")))
        {
            JsonElement platforms = camDoc.RootElement.GetProperty("platforms");
            foreach (string os in new[] { "macos", "ios", "android", "web" })
            {
                JsonElement perms = platforms.GetProperty(os).GetProperty("permissions");
                Assert.Contains(perms.EnumerateArray().Select(static p => p.GetString()), static p => p == "Camera");
            }
        }

        // Verify Ravia.Audio omits unconditional Microphone / BackgroundAudio permissions.
        using (JsonDocument audioDoc = JsonDocument.Parse(ReadEntryText(Path.Combine(feedDir, $"Ravia.Audio.{raviaVersion}.nupkg"), "ravia/ravia.plugin.json")))
        {
            JsonElement platforms = audioDoc.RootElement.GetProperty("platforms");
            foreach (JsonProperty prop in platforms.EnumerateObject())
            {
                Assert.False(prop.Value.TryGetProperty("permissions", out _), $"Ravia.Audio platform '{prop.Name}' must omit unconditional permissions.");
            }
        }
    }

    private static void AuditExternalFixturePackages(string feedDir)
    {
        // 4 manifest-bearing external packages.
        (string Id, string Version, string Kind)[] manifestPackages =
        [
            ("Acme.BarcodeScanner", "2.4.0", "native"),
            ("Community.Acme.Scanner.Linux", "1.1.0", "native"),
            ("Acme.PortableCharts", "1.0.0", "portable"),
            ("Acme.ViewportProbe", "1.0.0", "portable"),
        ];

        foreach ((string id, string version, string kind) in manifestPackages)
        {
            string nupkgPath = Path.Combine(feedDir, $"{id}.{version}.nupkg");
            Assert.True(File.Exists(nupkgPath), $"Missing external package {nupkgPath}");
            string json = ReadEntryText(nupkgPath, "ravia/ravia.plugin.json");
            ValidateD5ManifestJson(json, expectedId: id, expectedVersion: version, expectedKind: kind);
        }

        // Official adapter stubs must pack ZERO ravia/ravia.plugin.json (D-EXT-3).
        (string Id, string Version, string EntryPoint)[] officialStubs =
        [
            ("Acme.BarcodeScanner.Apple", "2.4.0", "Acme.Scanner.AppleScannerPlugin"),
            ("Acme.BarcodeScanner.Windows", "2.4.0", "Acme.Scanner.WindowsScannerPlugin"),
            ("Acme.BarcodeScanner.Android", "2.4.0", "Acme.Scanner.AndroidScannerPlugin"),
        ];

        foreach ((string id, string version, string entryPoint) in officialStubs)
        {
            string nupkgPath = Path.Combine(feedDir, $"{id}.{version}.nupkg");
            Assert.True(File.Exists(nupkgPath), $"Missing official stub {nupkgPath}");
            Assert.False(HasZipEntry(nupkgPath, "ravia/ravia.plugin.json"), $"Official stub {id} must NOT pack ravia/ravia.plugin.json.");

            byte[] dllBytes = ReadEntryBytes(nupkgPath, $"lib/net11.0/{id}.dll");
            using var pe = new PEReader(new MemoryStream(dllBytes, writable: false));
            AssertPublicParameterlessType(pe.GetMetadataReader(), entryPoint);
        }

        // Community Linux replacement entryPoint check.
        string linuxNupkg = Path.Combine(feedDir, "Community.Acme.Scanner.Linux.1.1.0.nupkg");
        byte[] linuxDll = ReadEntryBytes(linuxNupkg, "lib/net11.0/Community.Acme.Scanner.Linux.dll");
        using (var pe = new PEReader(new MemoryStream(linuxDll, writable: false)))
        {
            AssertPublicParameterlessType(pe.GetMetadataReader(), "Community.Acme.LinuxScannerPlugin");
        }
    }

    private static void ValidateD5ManifestJson(string json, string expectedId, string expectedVersion, string expectedKind)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        AssertNoForbiddenOrUnknownKeys(root, AllowedManifestRootKeys, "$");

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        string? id = root.GetProperty("id").GetString();
        string? version = root.GetProperty("version").GetString();
        string? kind = root.GetProperty("kind").GetString();
        Assert.Equal(expectedId, id);
        Assert.Equal(expectedVersion, version);
        Assert.Equal(expectedKind, kind);
        Assert.True(PackageIdRegex().IsMatch(id!), $"Invalid package id: {id}");
        Assert.True(ExactSemVerRegex().IsMatch(version!), $"Invalid semver: {version}");

        if (root.TryGetProperty("raviaVersionRange", out JsonElement rangeEl))
        {
            string? range = rangeEl.GetString();
            Assert.False(string.IsNullOrWhiteSpace(range));
            foreach (string clause in range!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.True(SemVerRangeClauseRegex().IsMatch(clause), $"Invalid range clause '{clause}' in {id}");
            }
        }

        bool hasPlatforms = root.TryGetProperty("platforms", out JsonElement platforms);
        if (expectedKind == "native")
        {
            Assert.True(hasPlatforms && platforms.ValueKind == JsonValueKind.Object, $"Native manifest {id} requires platforms.");
            int count = 0;
            foreach (JsonProperty plat in platforms.EnumerateObject())
            {
                count++;
                Assert.True(AllowedOsKeys.Contains(plat.Name), $"Unknown OS key '{plat.Name}' in {id}");
                JsonElement spec = plat.Value;
                AssertNoForbiddenOrUnknownKeys(spec, AllowedPlatformSpecKeys, $"platforms.{plat.Name}");

                string pkg = spec.GetProperty("package").GetString()!;
                string ver = spec.GetProperty("version").GetString()!;
                string entryPoint = spec.GetProperty("entryPoint").GetString()!;
                Assert.True(PackageIdRegex().IsMatch(pkg), $"Invalid adapter package '{pkg}'");
                Assert.True(ExactSemVerRegex().IsMatch(ver), $"Invalid adapter version '{ver}'");
                Assert.True(QualifiedTypeNameRegex().IsMatch(entryPoint), $"Invalid entryPoint '{entryPoint}'");

                int ridTotal = 0;
                if (spec.TryGetProperty("rids", out JsonElement rids))
                {
                    foreach (JsonElement r in rids.EnumerateArray())
                    {
                        string rid = r.GetString()!;
                        Assert.True(RidRegex().IsMatch(rid), $"Invalid RID '{rid}'");
                        ridTotal++;
                    }
                }

                if (spec.TryGetProperty("simulatorRids", out JsonElement simRids))
                {
                    foreach (JsonElement r in simRids.EnumerateArray())
                    {
                        string rid = r.GetString()!;
                        Assert.True(RidRegex().IsMatch(rid), $"Invalid simulatorRid '{rid}'");
                        ridTotal++;
                    }
                }

                Assert.True(ridTotal > 0, $"Platform '{plat.Name}' in {id} must declare >= 1 RID.");

                if (spec.TryGetProperty("minOsVersion", out JsonElement minOs))
                {
                    Assert.True(MinOsVersionRegex().IsMatch(minOs.GetString()!), $"Invalid minOsVersion in {id}.{plat.Name}");
                }

                if (spec.TryGetProperty("optionsSchema", out JsonElement optSchema))
                {
                    Assert.True(OptionsSchemaRegex().IsMatch(optSchema.GetString()!), $"Invalid optionsSchema in {id}.{plat.Name}");
                }

                if (spec.TryGetProperty("nativeAssetKinds", out JsonElement assetKinds))
                {
                    foreach (JsonElement k in assetKinds.EnumerateArray())
                    {
                        Assert.True(AllowedNativeAssetKinds.Contains(k.GetString()!), $"Unknown nativeAssetKind '{k.GetString()}'");
                    }
                }

                if (spec.TryGetProperty("permissions", out JsonElement perms))
                {
                    foreach (JsonElement p in perms.EnumerateArray())
                    {
                        Assert.True(KnownRaviaPermissions.Contains(p.GetString()!), $"Unknown permission '{p.GetString()}'");
                    }
                }

                if (spec.TryGetProperty("requiredCapabilities", out JsonElement reqCaps))
                {
                    foreach (JsonElement c in reqCaps.EnumerateArray())
                    {
                        Assert.True(CapabilityIdRegex().IsMatch(c.GetString()!), $"Invalid capability '{c.GetString()}'");
                    }
                }

                if (spec.TryGetProperty("optionalCapabilities", out JsonElement optCaps))
                {
                    foreach (JsonElement c in optCaps.EnumerateArray())
                    {
                        Assert.True(CapabilityIdRegex().IsMatch(c.GetString()!), $"Invalid capability '{c.GetString()}'");
                    }
                }
            }

            Assert.True(count > 0, $"Native manifest {id} must declare at least one platform.");
        }
        else
        {
            Assert.False(hasPlatforms, $"Portable manifest {id} should not declare OS platform adapters.");
        }
    }

    private static void AssertNoForbiddenOrUnknownKeys(JsonElement obj, HashSet<string> allowedKeys, string path)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            Assert.False(ForbiddenKeys.Contains(prop.Name), $"Forbidden metadata key '{prop.Name}' at {path}.");
            Assert.True(allowedKeys.Contains(prop.Name), $"Unrecognized D5 schema key '{prop.Name}' at {path}.");
        }
    }

    private static void AssertPublicParameterlessType(MetadataReader md, string fullTypeName)
    {
        int lastDot = fullTypeName.LastIndexOf('.');
        string expectedNamespace = fullTypeName[..lastDot];
        string expectedName = fullTypeName[(lastDot + 1)..];

        foreach (TypeDefinitionHandle handle in md.TypeDefinitions)
        {
            TypeDefinition td = md.GetTypeDefinition(handle);
            string ns = md.GetString(td.Namespace);
            string name = md.GetString(td.Name);
            if (!string.Equals(ns, expectedNamespace, StringComparison.Ordinal) ||
                !string.Equals(name, expectedName, StringComparison.Ordinal))
            {
                continue;
            }

            bool isPublic = (td.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public;
            Assert.True(isPublic, $"Entry point '{fullTypeName}' must be top-level public.");

            bool hasPublicParameterlessCtor = false;
            foreach (MethodDefinitionHandle mHandle in td.GetMethods())
            {
                MethodDefinition m = md.GetMethodDefinition(mHandle);
                if (!string.Equals(md.GetString(m.Name), ".ctor", StringComparison.Ordinal))
                {
                    continue;
                }

                if ((m.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public)
                {
                    continue;
                }

                BlobReader sig = md.GetBlobReader(m.Signature);
                _ = sig.ReadSignatureHeader();
                int paramCount = sig.ReadCompressedInteger();
                if (paramCount == 0)
                {
                    hasPublicParameterlessCtor = true;
                    break;
                }
            }

            Assert.True(hasPublicParameterlessCtor, $"Entry point '{fullTypeName}' must expose an explicit public 0-arg constructor.");
            return;
        }

        Assert.Fail($"Entry point type '{fullTypeName}' was not found in assembly metadata.");
    }

    private static void WriteHermeticNuGetConfig(string configPath, string feedDir, string hostNuGetCache)
    {
        string xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="ravia-local" value="{EscapeXml(feedDir)}" />
                <add key="host-cache" value="{EscapeXml(hostNuGetCache)}" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="ravia-local">
                  <package pattern="Ravia" />
                  <package pattern="Ravia.*" />
                  <package pattern="Acme.*" />
                  <package pattern="Community.Acme.*" />
                </packageSource>
                <packageSource key="host-cache">
                  <package pattern="Microsoft.*" />
                  <package pattern="runtime.*" />
                  <package pattern="System.*" />
                </packageSource>
              </packageSourceMapping>
            </configuration>
            """;
        File.WriteAllText(configPath, xml);
    }

    private static string ResolveHostNuGetGlobalPackagesFolder()
    {
        string? env = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
        {
            return env;
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".nuget", "packages");
    }

    private static string ResolveCurrentRid()
    {
        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
        }

        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        }

        return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    private static string EscapeXml(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
             .Replace("<", "&lt;", StringComparison.Ordinal)
             .Replace(">", "&gt;", StringComparison.Ordinal)
             .Replace("\"", "&quot;", StringComparison.Ordinal);

    private static bool HasZipEntry(string nupkgPath, string entryPath)
    {
        using ZipArchive zip = ZipFile.OpenRead(nupkgPath);
        return zip.GetEntry(entryPath) is not null;
    }

    private static string ReadEntryText(string nupkgPath, string entryPath)
    {
        using ZipArchive zip = ZipFile.OpenRead(nupkgPath);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.NotNull(entry);
        using Stream stream = entry!.Open();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static byte[] ReadEntryBytes(string nupkgPath, string entryPath)
    {
        using ZipArchive zip = ZipFile.OpenRead(nupkgPath);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.NotNull(entry);
        using Stream stream = entry!.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string subDir in Directory.GetDirectories(sourceDir))
        {
            string name = Path.GetFileName(subDir);
            if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectoryRecursive(subDir, Path.Combine(destDir, name));
        }
    }

    private static string ReadRepoPackageVersion(string repoRoot)
    {
        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        XDocument doc = XDocument.Load(propsPath);
        string? version = doc.Descendants("Version").FirstOrDefault()?.Value?.Trim();
        Assert.False(string.IsNullOrWhiteSpace(version), "Could not read <Version> from Directory.Build.props.");
        return version!;
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Directory.Build.props")) &&
                File.Exists(Path.Combine(dir, "src", "Ravia.Video", "Ravia.Video.csproj")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Unable to locate RaviaUi repository root.");
    }

    private static (int ExitCode, string CombinedOutput) RunProcess(
        string fileName,
        string arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environmentOverrides = null,
        int timeoutMs = 120_000)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        if (environmentOverrides is not null)
        {
            foreach (KeyValuePair<string, string> kvp in environmentOverrides)
            {
                psi.Environment[kvp.Key] = kvp.Value;
            }
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort process cleanup on timeout.
            }

            throw new TimeoutException($"Process timed out after {timeoutMs} ms: {fileName} {arguments}");
        }

        string combined = stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult();
        return (proc.ExitCode, combined);
    }
}
