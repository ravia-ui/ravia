using System.Text.Json;
using Ravia.Cli.Platforms.Linux;
using Ravia.Cli.Platforms.MacOS;
using Ravia.Cli.Platforms.Windows;
using Ravia.Cli.Plugins;
using Ravia.Host.Linux;
using Ravia.Host.MacOS;
using Ravia.Host.Windows;
using Ravia.Tools.Tests.Fixtures;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class PreWaveM9PluginSchemaTests
{
    [Fact]
    public void MF5_D5_SourceGeneratedSchemaRoundTripStringOrObjectAndDiagnostics()
    {
        // 1. Native and portable manifests deserialize cleanly with zero reflection via RaviaPluginSchemaJsonContext.
        RaviaPluginManifestV1 nativeManifest = JsonSerializer.Deserialize(
            M9PluginSchemaFixtures.NativeScannerManifestJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        Assert.NotNull(nativeManifest);
        Assert.True(RaviaPluginManifestValidator.ValidateManifest(nativeManifest).IsValid);
        Assert.True(nativeManifest.TryParseKind(out RaviaPluginKind parsedNativeKind));
        Assert.Equal(RaviaPluginKind.Native, parsedNativeKind);
        Assert.Equal("Acme.BarcodeScanner", nativeManifest.Id);
        Assert.Equal("dll", nativeManifest.Platforms!["windows"].NativeAssetKinds![0]);
        Assert.Equal("scanner.service", nativeManifest.Platforms["windows"].RequiredCapabilities![0]);
        Assert.Equal("scanner.preview", nativeManifest.Platforms["windows"].OptionalCapabilities![0]);

        RaviaPluginManifestV1 portableManifest = JsonSerializer.Deserialize(
            M9PluginSchemaFixtures.PortableChartManifestJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        Assert.True(RaviaPluginManifestValidator.ValidateManifest(portableManifest).IsValid);
        Assert.True(portableManifest.TryParseKind(out RaviaPluginKind parsedPortableKind));
        Assert.Equal(RaviaPluginKind.Portable, parsedPortableKind);

        var unknownKindManifest = new RaviaPluginManifestV1 { Kind = "hybrid" };
        Assert.False(unknownKindManifest.TryParseKind(out _));

        // 2. ravia.plugins.json round-trips BOTH bare string and detailed object entries and passes ValidateAppConfig.
        RaviaPluginsAppConfigV1 appConfig = JsonSerializer.Deserialize(
            M9PluginSchemaFixtures.AppConfigMixedJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.True(RaviaPluginManifestValidator.ValidateAppConfig(appConfig).IsValid);
        Assert.True(appConfig.Plugins["Acme.BarcodeScanner"].IsBareVersion);
        Assert.Equal("2.4.0", appConfig.Plugins["Acme.BarcodeScanner"].Version);

        RaviaPluginSelectionV1 sensor = appConfig.Plugins["Acme.OptionalSensor"];
        Assert.False(sensor.IsBareVersion);
        Assert.True(sensor.Optional);
        Assert.True(sensor.ManualRegistration);
        Assert.Equal("Community.Acme.Sensor.Linux", sensor.Adapters!["linux"].Package);

        string reserialized = JsonSerializer.Serialize(
            appConfig,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1);
        Assert.Contains("\"Acme.BarcodeScanner\": \"2.4.0\"", reserialized, StringComparison.Ordinal);
        Assert.Contains("\"manualRegistration\": true", reserialized, StringComparison.Ordinal);

        // 3. Target coverage: missing Linux fails RAVPLG004; optional passes; simulator NEVER inferred from ios-arm64.
        RaviaPluginValidationResult missingLinux = RaviaPluginManifestValidator.ValidateTargetCoverage(
            nativeManifest,
            appConfig.Plugins["Acme.BarcodeScanner"],
            [("windows", "win-arm64"), ("linux", "linux-arm64")]);
        Assert.Contains(missingLinux.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);

        RaviaPluginValidationResult missingSimulator = RaviaPluginManifestValidator.ValidateTargetCoverage(
            nativeManifest,
            appConfig.Plugins["Acme.BarcodeScanner"],
            [("ios", "iossimulator-arm64")]);
        Assert.Contains(missingSimulator.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);

        RaviaPluginValidationResult optionalLinux = RaviaPluginManifestValidator.ValidateTargetCoverage(
            nativeManifest,
            new RaviaPluginSelectionV1 { Version = "2.4.0", Optional = true },
            [("linux", "linux-arm64")]);
        Assert.True(optionalLinux.IsValid);

        // Override without verified exact RID fails RAVPLG004 (cannot bypass simulator/device RID check);
        // override declaring exact RID passes.
        RaviaPluginValidationResult unverifiedIosOverride = RaviaPluginManifestValidator.ValidateTargetCoverage(
            nativeManifest,
            new RaviaPluginSelectionV1
            {
                Version = "2.4.0",
                Adapters = new Dictionary<string, RaviaPluginAdapterOverrideV1>
                {
                    ["ios"] = new()
                    {
                        Package = "Acme.BarcodeScanner.Apple",
                        Version = "2.4.0",
                    },
                },
            },
            [("ios", "iossimulator-arm64")]);
        Assert.Contains(unverifiedIosOverride.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);

        RaviaPluginValidationResult communityOverride = RaviaPluginManifestValidator.ValidateTargetCoverage(
            nativeManifest,
            new RaviaPluginSelectionV1
            {
                Version = "2.4.0",
                Adapters = new Dictionary<string, RaviaPluginAdapterOverrideV1>
                {
                    ["linux"] = new()
                    {
                        Package = "Community.Acme.Scanner.Linux",
                        Version = "1.1.0",
                        Rids = ["linux-arm64"],
                        EntryPoint = "Community.Acme.LinuxScannerPlugin",
                    },
                },
            },
            [("windows", "win-arm64"), ("linux", "linux-arm64")]);
        Assert.True(communityOverride.IsValid);

        // 4. Negative manifest validations: schemaVersion=2, invalid ID (RAVPLG001), empty native platforms,
        //    forbidden installScript, unknown permission, invalid entryPoint (RAVPLG006).
        const string badManifestJson = """
            {
              "schemaVersion": 2,
              "id": "../bad id",
              "version": "",
              "kind": "native",
              "installScript": "rm -rf /",
              "platforms": {
                "solaris": {
                  "package": "Bad Package",
                  "version": "",
                  "rids": ["NOT A RID"],
                  "entryPoint": "NotQualified",
                  "permissions": ["MadeUpPermission"],
                  "command": "curl evil"
                }
              }
            }
            """;
        RaviaPluginManifestV1 badManifest = JsonSerializer.Deserialize(
            badManifestJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        RaviaPluginValidationResult badResult = RaviaPluginManifestValidator.ValidateManifest(badManifest);
        Assert.Contains(badResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.UnknownOrAmbiguousId);
        Assert.Contains(badResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "schemaVersion");
        Assert.Contains(badResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "$.installScript");
        Assert.Contains(badResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath.Contains("permissions", StringComparison.Ordinal));
        Assert.Contains(badResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

        RaviaPluginValidationResult emptyNative = RaviaPluginManifestValidator.ValidateManifest(new RaviaPluginManifestV1
        {
            SchemaVersion = 1,
            Id = "Acme.Empty",
            Version = "1.0.0",
            Kind = "native",
        });
        Assert.Contains(emptyNative.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms");

        // 5. Lock validation: valid passes; stale digest emits RAVPLG005; duplicate emits RAVPLG003; local path/timestamp fails RAVPLG002.
        RaviaPluginsLockV1 validLock = JsonSerializer.Deserialize(
            M9PluginSchemaFixtures.ValidLockJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        Assert.True(RaviaPluginManifestValidator.ValidateLock(validLock, M9PluginSchemaFixtures.ValidLockInputDigest).IsValid);

        RaviaPluginValidationResult staleLock = RaviaPluginManifestValidator.ValidateLock(
            validLock,
            "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        Assert.Contains(staleLock.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);

        const string dirtyLockJson = """
            {
              "schemaVersion": 1,
              "resolverVersion": "1.0.0",
              "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "timestamp": "2026-12-23T00:00:00Z",
              "plugins": [
                {
                  "id": "Acme.Dup",
                  "version": "1.0.0",
                  "contentHash": "/Users/dev/.nuget/packages/acme",
                  "adapters": [
                    { "os": "windows", "rids": ["win-arm64"], "package": "Bearer secret", "version": "1.0.0", "entryPoint": "BadIdent" }
                  ]
                },
                {
                  "id": "Acme.Dup",
                  "version": "1.0.0",
                  "contentHash": "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
                  "adapters": []
                }
              ]
            }
            """;
        RaviaPluginsLockV1 dirtyLock = JsonSerializer.Deserialize(
            dirtyLockJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        RaviaPluginValidationResult dirtyResult = RaviaPluginManifestValidator.ValidateLock(dirtyLock, M9PluginSchemaFixtures.ValidLockInputDigest);
        Assert.Contains(dirtyResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.DependencyConflict);
        Assert.Contains(dirtyResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "$.timestamp");
        Assert.Contains(dirtyResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath.Contains("contentHash", StringComparison.Ordinal));
        Assert.Contains(dirtyResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);
    }

    [Fact]
    public void MF5_D5_NullSafetyConverterHardeningNestedLockAndCapabilityValidation()
    {
        // 1. Converter HandleNull rejects `"Acme.Foo": null`, rejects exact/case-insensitive duplicate plugin keys,
        //    rejects duplicate selection properties and duplicate adapter OS keys, and accepts nullable fields.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.Null":null}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.First":"1.0.0"},"plugins":{"Acme.Second":"2.0.0"}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.Scanner":"1.0.0","Acme.Scanner":"2.0.0"}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.Scanner":"1.0.0","acme.scanner":"2.0.0"}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.DupProp":{"version":"1.0.0","manualRegistration":true,"manualRegistration":false}}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"plugins":{"Acme.DupAdapter":{"version":"1.0.0","adapters":{"linux":{"package":"A.B","version":"1.0.0"},"linux":{"package":"C.D","version":"1.0.0"}}}}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));

        // Explicit empty platforms allowlist is preserved on serialization (not silently collapsed to bare version),
        // rejected by ValidateAppConfig, and never broadened to all platforms in ValidateTargetCoverage.
        RaviaPluginsAppConfigV1 emptyAllowlistCfg = JsonSerializer.Deserialize(
            """{"plugins":{"Acme.EmptyAllow":{"version":"1.0.0","platforms":[]}}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.False(emptyAllowlistCfg.Plugins["Acme.EmptyAllow"].IsBareVersion);
        string emptyAllowlistJson = JsonSerializer.Serialize(
            emptyAllowlistCfg,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1);
        Assert.Contains("\"platforms\": []", emptyAllowlistJson, StringComparison.Ordinal);
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateAppConfig(emptyAllowlistCfg).Diagnostics,
            d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "plugins.Acme.EmptyAllow.platforms");

        RaviaPluginsAppConfigV1 nullableFieldsConfig = JsonSerializer.Deserialize(
            """{"plugins":{"Acme.Nullable":{"version":"1.0.0","optional":true,"platforms":null,"adapters":null},"Acme.NullEntry":{"version":"1.0.0","adapters":{"linux":{"package":"A.B","version":"1.0.0","entryPoint":null}}}}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.True(RaviaPluginManifestValidator.ValidateAppConfig(nullableFieldsConfig).IsValid);

        // 2. ValidateAppConfig catches root extension data, floating versions, programmatic case-insensitive duplicates, null plugins, and bad overrides.
        var badAppConfig = new RaviaPluginsAppConfigV1
        {
            ExtensionData = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"installScript":"echo pwn"}"""),
            Plugins = new Dictionary<string, RaviaPluginSelectionV1>(StringComparer.Ordinal)
            {
                ["Acme.App"] = new() { Version = "2.*" },
                ["acme.app"] = new()
                {
                    Version = "",
                    Platforms = ["solaris"],
                    Adapters = new Dictionary<string, RaviaPluginAdapterOverrideV1>
                    {
                        ["plan9"] = new() { Package = "bad pkg", Version = "2.*", EntryPoint = "Acme.class" },
                    },
                },
            },
        };
        RaviaPluginValidationResult badAppResult = RaviaPluginManifestValidator.ValidateAppConfig(badAppConfig);
        Assert.Contains(badAppResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "$.installScript");
        Assert.Contains(badAppResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "plugins.Acme.App.version");
        Assert.Contains(badAppResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.DependencyConflict);
        Assert.Contains(badAppResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath.Contains("platforms[0]", StringComparison.Ordinal));
        Assert.Contains(badAppResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

        RaviaPluginsAppConfigV1 nullPluginsConfig = JsonSerializer.Deserialize(
            """{"plugins":null}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateAppConfig(nullPluginsConfig).Diagnostics,
            d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "plugins");

        // 3. Explicit JSON nulls, floating versions, C# reserved keyword entry points, and invalid nativeAssetKinds/capabilities emit structured diagnostics.
        RaviaPluginManifestV1 floatingAndKeywordManifest = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.Keyword",
              "version": "2.*",
              "kind": "native",
              "platforms": {
                "windows": {
                  "package": "Acme.Keyword.Win",
                  "version": "1.0.*",
                  "rids": ["win-arm64"],
                  "entryPoint": "Acme.class"
                }
              }
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        RaviaPluginValidationResult kwResult = RaviaPluginManifestValidator.ValidateManifest(floatingAndKeywordManifest);
        Assert.Contains(kwResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "version");
        Assert.Contains(kwResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms.windows.version");
        Assert.Contains(kwResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider && d.FieldPath == "platforms.windows.entryPoint");

        RaviaPluginManifestV1 nullManifest = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": null,
              "version": null,
              "kind": null,
              "platforms": {
                "windows": null,
                "linux": {
                  "package": null,
                  "version": null,
                  "rids": null,
                  "nativeAssetKinds": ["exe", ""],
                  "requiredCapabilities": ["Bad Cap!"],
                  "optionalCapabilities": ["123bad"],
                  "entryPoint": null,
                  "permissions": [null]
                }
              }
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        RaviaPluginValidationResult nullManifestResult = RaviaPluginManifestValidator.ValidateManifest(nullManifest);
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.UnknownOrAmbiguousId && d.FieldPath == "id");
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms.windows");
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms.linux.nativeAssetKinds[0]");
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms.linux.requiredCapabilities[0]");
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "platforms.linux.optionalCapabilities[0]");
        Assert.Contains(nullManifestResult.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider && d.FieldPath == "platforms.linux.entryPoint");

        // 4. Explicit JSON nulls, nested extensionData, conflicting (os, rid) adapters, invalid digests, relative ./ paths,
        //    and credential redaction from diagnostic messages in lock files.
        RaviaPluginsLockV1 hostileLock = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "resolverVersion": "1.0.0",
              "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "plugins": [
                null,
                {
                  "id": "Acme.One",
                  "version": "1.0.0",
                  "contentHash": "~/cache/acme",
                  "timestamp": "2026-12-23",
                  "adapters": [
                    null,
                    {
                      "os": "freebsd",
                      "rids": ["BAD RID"],
                      "package": "file:///tmp/pkg",
                      "version": "Basic dXNlcjpwYXNz",
                      "entryPoint": "Acme.One.Plugin",
                      "permissions": ["MadeUpPerm"],
                      "localCachePath": "C:/Users/dev/.nuget"
                    }
                  ]
                },
                {
                  "id": "Acme.Two",
                  "version": " /Users/dev/local-ver",
                  "contentHash": "apiKey=topsecret",
                  "adapters": null
                },
                {
                  "id": "Acme.Conflict",
                  "version": "1.0.0",
                  "contentHash": "./local/cache",
                  "adapters": [
                    { "os": "windows", "rids": ["win-arm64"], "package": "Acme.WinA", "version": "1.0.0", "entryPoint": "Acme.WinA.Plugin" },
                    { "os": "windows", "rids": ["win-arm64"], "package": "Acme.WinB", "version": "1.0.0", "entryPoint": "Acme.WinB.Plugin" }
                  ]
                }
              ]
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        hostileLock.ResolverVersion = " ~/local-resolver";
        RaviaPluginValidationResult hostileLockResult = RaviaPluginManifestValidator.ValidateLock(hostileLock, M9PluginSchemaFixtures.ValidLockInputDigest);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "resolverVersion" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[0]" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].timestamp" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].contentHash" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[0]" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].localCachePath" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].os" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].rids[0]" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].package" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].version" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[1].adapters[1].permissions[0]" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[2].version" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[2].contentHash" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[2].adapters" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[3].contentHash" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(hostileLockResult.Diagnostics, d => d.FieldPath == "plugins[3].adapters[1].rids[0]" && d.Code == RaviaPluginDiagnosticCode.DependencyConflict);
        // Credential redaction: no rejected secret token may leak into human-readable diagnostic messages.
        Assert.DoesNotContain(hostileLockResult.Diagnostics, d => d.Message.Contains("topsecret", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hostileLockResult.Diagnostics, d => d.Message.Contains("dXNlcjpwYXNz", StringComparison.Ordinal));

        // Leading-zero numeric prerelease identifiers are rejected (matching SemVer 2.0.0 / NuGet).
        RaviaPluginManifestV1 leadingZeroPre = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.Pre",
              "version": "1.0.0-01",
              "kind": "portable"
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateManifest(leadingZeroPre).Diagnostics,
            d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "version");

        RaviaPluginManifestV1 leadingZeroPreSeg = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.Pre",
              "version": "1.0.0-rc.001",
              "kind": "portable"
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateManifest(leadingZeroPreSeg).Diagnostics,
            d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema && d.FieldPath == "version");

        // Incomplete lock document (only inputDigest present) fails validation on schemaVersion, resolverVersion, and plugins.
        RaviaPluginsLockV1 incompleteLock = JsonSerializer.Deserialize(
            """{"inputDigest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        RaviaPluginValidationResult incompleteLockResult = RaviaPluginManifestValidator.ValidateLock(incompleteLock, M9PluginSchemaFixtures.ValidLockInputDigest);
        Assert.Contains(incompleteLockResult.Diagnostics, d => d.FieldPath == "schemaVersion" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(incompleteLockResult.Diagnostics, d => d.FieldPath == "resolverVersion" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(incompleteLockResult.Diagnostics, d => d.FieldPath == "plugins" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

        // Complete credential redaction across FieldPath AND Message for lock, app config, and manifest diagnostics.
        RaviaPluginsLockV1 leakyLock = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "resolverVersion": "1.0.0",
              "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "plugins": [
                {
                  "id": "Bearer SAMPLE_TOKEN_ID",
                  "version": "bad",
                  "contentHash": "bad",
                  "adapters": [
                    {
                      "os": "windows",
                      "rids": ["Bearer SAMPLE_RID"],
                      "package": "Acme.Win",
                      "version": "1.0.0",
                      "entryPoint": "Acme.Win.Plugin",
                      "permissions": ["Bearer SAMPLE_PERM"]
                    }
                  ]
                }
              ]
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        RaviaPluginValidationResult leakyLockResult = RaviaPluginManifestValidator.ValidateLock(leakyLock, M9PluginSchemaFixtures.ValidLockInputDigest);
        Assert.NotEmpty(leakyLockResult.Diagnostics);
        Assert.DoesNotContain(leakyLockResult.Diagnostics, d => d.Message.Contains("SAMPLE_", StringComparison.Ordinal) || d.FieldPath.Contains("SAMPLE_", StringComparison.Ordinal));
        Assert.Contains(leakyLockResult.Diagnostics, d => d.Message.Contains("<redacted>", StringComparison.Ordinal));

        RaviaPluginsAppConfigV1 leakyAppConfig = JsonSerializer.Deserialize(
            """{"Bearer SAMPLE_EXT":1,"plugins":{"Bearer SAMPLE_ID":"1.0.0"}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        RaviaPluginValidationResult leakyAppResult = RaviaPluginManifestValidator.ValidateAppConfig(leakyAppConfig);
        Assert.NotEmpty(leakyAppResult.Diagnostics);
        Assert.DoesNotContain(leakyAppResult.Diagnostics, d => d.Message.Contains("SAMPLE_", StringComparison.Ordinal) || d.FieldPath.Contains("SAMPLE_", StringComparison.Ordinal));
        Assert.Contains(leakyAppResult.Diagnostics, d => d.FieldPath.Contains("<redacted>", StringComparison.Ordinal));

        RaviaPluginManifestV1 leakyManifest = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.Leaky",
              "version": "1.0.0",
              "kind": "native",
              "platforms": {
                "Bearer SAMPLE_OS": {
                  "package": "Acme.Leaky.Adapter",
                  "version": "bad",
                  "rids": ["Bearer SAMPLE_RID"],
                  "entryPoint": "Acme.Leaky.Plugin"
                }
              }
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        RaviaPluginValidationResult leakyManifestResult = RaviaPluginManifestValidator.ValidateManifest(leakyManifest);
        Assert.NotEmpty(leakyManifestResult.Diagnostics);
        Assert.DoesNotContain(leakyManifestResult.Diagnostics, d => d.Message.Contains("SAMPLE_", StringComparison.Ordinal) || d.FieldPath.Contains("SAMPLE_", StringComparison.Ordinal));
        Assert.Contains(leakyManifestResult.Diagnostics, d => d.FieldPath.Contains("<redacted>", StringComparison.Ordinal));

        // Duplicate JSON properties are rejected across manifests and lock files (root and nested objects).
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"schemaVersion":2,"schemaVersion":1,"id":"Acme.Dup","version":"1.0.0","kind":"portable"}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.Dup",
              "version": "1.0.0",
              "kind": "native",
              "platforms": {
                "windows": {
                  "package": "Acme.Win",
                  "version": "1.0.0",
                  "version": "2.0.0",
                  "rids": ["win-arm64"],
                  "entryPoint": "Acme.Win.Plugin"
                }
              }
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "resolverVersion": "1.0.0",
              "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "plugins": [{"id":"Acme.One","version":"1.0.0","contentHash":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","adapters":[]}],
              "plugins": []
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1));

        RaviaPluginsLockV1 nullLockPlugins = JsonSerializer.Deserialize(
            """{"schemaVersion":1,"resolverVersion":"1.0.0","inputDigest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","plugins":null}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateLock(nullLockPlugins, M9PluginSchemaFixtures.ValidLockInputDigest).Diagnostics,
            d => d.FieldPath == "plugins" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

        // Optional manifest metadata (raviaVersionRange, minOsVersion, optionsSchema) is validated when supplied.
        RaviaPluginManifestV1 badOptionalMetaManifest = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "id": "Acme.BadMeta",
              "version": "1.0.0",
              "kind": "native",
              "raviaVersionRange": "/tmp/local",
              "platforms": {
                "ios": {
                  "package": "Acme.BadMeta.Apple",
                  "version": "1.0.0",
                  "rids": ["ios-arm64"],
                  "minOsVersion": "invalid",
                  "optionsSchema": "file:///tmp/schema.json",
                  "entryPoint": "Acme.BadMeta.ApplePlugin"
                }
              }
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        RaviaPluginValidationResult badOptionalMetaResult = RaviaPluginManifestValidator.ValidateManifest(badOptionalMetaManifest);
        Assert.Contains(badOptionalMetaResult.Diagnostics, d => d.FieldPath == "raviaVersionRange" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(badOptionalMetaResult.Diagnostics, d => d.FieldPath == "platforms.ios.minOsVersion" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.Contains(badOptionalMetaResult.Diagnostics, d => d.FieldPath == "platforms.ios.optionsSchema" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.DoesNotContain(badOptionalMetaResult.Diagnostics, d => d.Message.Contains("/tmp/", StringComparison.Ordinal));

        // Strict end-of-string matching (\z): trailing newline must be rejected in version and plugin IDs.
        RaviaPluginManifestV1 newlineVersionManifest = JsonSerializer.Deserialize(
            """{"schemaVersion":1,"id":"Acme.Newline","version":"1.0.0\n","kind":"portable"}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateManifest(newlineVersionManifest).Diagnostics,
            d => d.FieldPath == "version" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);

        RaviaPluginsAppConfigV1 newlineIdAppConfig = JsonSerializer.Deserialize(
            """{"plugins":{"Acme.A":"1.0.0","Acme.A\n":"1.0.0"}}""",
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1)!;
        Assert.Contains(
            RaviaPluginManifestValidator.ValidateAppConfig(newlineIdAppConfig).Diagnostics,
            d => d.Code == RaviaPluginDiagnosticCode.UnknownOrAmbiguousId);

        // Invalid lock adapter OS must not leak unredacted paths into duplicate-target conflict diagnostics.
        RaviaPluginsLockV1 badOsDupRidLock = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "resolverVersion": "1.0.0",
              "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "plugins": [
                {
                  "id": "Acme.BadOs",
                  "version": "1.0.0",
                  "contentHash": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                  "adapters": [
                    {
                      "os": "/tmp/Example",
                      "rids": ["linux-arm64", "linux-arm64"],
                      "package": "Acme.BadOs.Linux",
                      "version": "1.0.0",
                      "entryPoint": "Acme.BadOs.Plugin"
                    }
                  ]
                }
              ]
            }
            """,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1)!;
        RaviaPluginValidationResult badOsDupRidResult = RaviaPluginManifestValidator.ValidateLock(badOsDupRidLock, M9PluginSchemaFixtures.ValidLockInputDigest);
        Assert.Contains(badOsDupRidResult.Diagnostics, d => d.FieldPath == "plugins[0].adapters[0].os" && d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema);
        Assert.DoesNotContain(badOsDupRidResult.Diagnostics, d => d.Message.Contains("/tmp/", StringComparison.OrdinalIgnoreCase) || d.FieldPath.Contains("/tmp/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MF8_ReservedHostStubsAndCliPlatformConstantsMatchM9Matrix()
    {
        Assert.Equal("macos", MacOsDesktopHostInfo.PlatformId);
        Assert.Equal("Ravia.Host.MacOS", MacOsDesktopHostInfo.PackageId);
        Assert.Equal("osx-arm64", MacOsDesktopHostInfo.PrimaryRid);

        Assert.Equal("windows", WindowsDesktopHostInfo.PlatformId);
        Assert.Equal("Ravia.Host.Windows", WindowsDesktopHostInfo.PackageId);
        Assert.Equal("win-arm64", WindowsDesktopHostInfo.PrimaryRid);
        Assert.Equal("win-x64", WindowsDesktopHostInfo.SecondaryRid);

        Assert.Equal("linux", LinuxDesktopHostInfo.PlatformId);
        Assert.Equal("Ravia.Host.Linux", LinuxDesktopHostInfo.PackageId);
        Assert.Equal("linux-arm64", LinuxDesktopHostInfo.PrimaryRid);
        Assert.Equal("linux-x64", LinuxDesktopHostInfo.SecondaryRid);

        Assert.Equal(MacOsDesktopHostInfo.PackageId, MacOsCliPlatform.HostPackageId);
        Assert.Equal(MacOsDesktopHostInfo.PrimaryRid, MacOsCliPlatform.PrimaryRid);
        Assert.Equal(WindowsDesktopHostInfo.PackageId, WindowsCliPlatform.HostPackageId);
        Assert.Equal(WindowsDesktopHostInfo.PrimaryRid, WindowsCliPlatform.PrimaryRid);
        Assert.Equal(WindowsDesktopHostInfo.SecondaryRid, WindowsCliPlatform.SecondaryRid);
        Assert.Equal(LinuxDesktopHostInfo.PackageId, LinuxCliPlatform.HostPackageId);
        Assert.Equal(LinuxDesktopHostInfo.PrimaryRid, LinuxCliPlatform.PrimaryRid);
        Assert.Equal(LinuxDesktopHostInfo.SecondaryRid, LinuxCliPlatform.SecondaryRid);
    }
}
