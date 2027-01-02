using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli.Commands;
using Ravia.Cli.Platforms.MacOS;
using Ravia.Diagnostics;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Trait("Group", "msbuild")]
public sealed class LaneEM9IsolatedBuildsAndNativeModesTests
{
    [Fact]
    public void MF1_PreRestoreRaviaTargetsSubsetsTfmsRejectsInvalidTokensAndPreservesTestScoping()
    {
        string repoRoot = LocateRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string templateCsproj = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "RaviaStarterApp.csproj"));

        // Strip template-engine #if comments to simulate default multi-TFM instantiation.
        string renderedCsproj = StripTemplateDirectivesForMultiTfm(templateCsproj, repoRoot);

        string tempDir = CreateTempDir("mf1-targets");
        try
        {
            string appDir = Path.Combine(tempDir, "TestApp");
            Directory.CreateDirectory(appDir);
            string projPath = Path.Combine(appDir, "TestApp.csproj");
            File.WriteAllText(projPath, renderedCsproj);

            // 1. Default (unset RaviaTargets): preserves all 3 TFMs.
            (int rcAll, string outAll) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-getProperty:TargetFrameworks"],
                appDir);
            Assert.True(rcAll == 0, outAll);
            Assert.Equal("net11.0;net11.0-ios;net11.0-android", outAll.Trim());

            // 2. Canonical RaviaTargets=desktop: selects only net11.0 before restore.
            (int rcDesktop, string outDesktop) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-p:RaviaTargets=desktop", "-getProperty:TargetFrameworks"],
                appDir);
            Assert.True(rcDesktop == 0, outDesktop);
            Assert.Equal("net11.0", outDesktop.Trim());

            // 3. RaviaTargetFilter alias + whitespace/comma trimming: selects net11.0;net11.0-ios.
            (int rcAlias, string outAlias) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-p:RaviaTargetFilter= desktop %2C ios ", "-getProperty:TargetFrameworks"],
                appDir);
            Assert.True(rcAlias == 0, outAlias);
            Assert.Equal("net11.0;net11.0-ios", outAlias.Trim());

            // 4. Invalid token fails fast with RAVIA_TARGETS (on both _ValidateRaviaTargets and Restore/BeforeBuild).
            (int rcBad, string outBad) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaTargets", "-p:RaviaTargets=bogus"],
                appDir);
            Assert.NotEqual(0, rcBad);
            Assert.Contains("RAVIA_TARGETS", outBad, StringComparison.Ordinal);

            (int rcMixedBad, string outMixedBad) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaTargets", "-p:RaviaTargets=desktop%3Bbogus"],
                appDir);
            Assert.NotEqual(0, rcMixedBad);
            Assert.Contains("RAVIA_TARGETS", outMixedBad, StringComparison.Ordinal);

            // 5. Template test project passes AdditionalProperties="RaviaTargets=desktop" and guards Ravia.Testing.targets on Source.
            string singleTestsCsproj = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp.Tests", "RaviaStarterApp.Tests.csproj"));
            Assert.Contains("AdditionalProperties=\"RaviaTargets=desktop\"", singleTestsCsproj, StringComparison.Ordinal);
            Assert.Contains("SetTargetFramework=\"TargetFramework=net11.0\"", singleTestsCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("GlobalPropertiesToRemove=\"TargetFrameworks;RaviaTargets", singleTestsCsproj, StringComparison.Ordinal);
            Assert.Contains("'$(RaviaNativeMode)' == 'Source'", singleTestsCsproj, StringComparison.Ordinal);

            string splitTestsCsproj = File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Tests.csproj"));
            Assert.Contains("'$(RaviaNativeMode)' == 'Source'", splitTestsCsproj, StringComparison.Ordinal);

            // 6. Real dotnet restore of a minimal multi-TFM app + test project pair using AdditionalProperties="RaviaTargets=desktop"
            //    produces zero -ios/-android targets in both project.assets.json files.
            string pairDir = Path.Combine(tempDir, "RestorePair");
            string pairAppDir = Path.Combine(pairDir, "SampleApp");
            string pairTestsDir = Path.Combine(pairDir, "SampleApp.Tests");
            Directory.CreateDirectory(pairAppDir);
            Directory.CreateDirectory(pairTestsDir);
            File.WriteAllText(Path.Combine(pairAppDir, "SampleApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <_RaviaTargetSpecRaw Condition="'$(RaviaTargets)' != ''">$(RaviaTargets)</_RaviaTargetSpecRaw>
                    <_RaviaTargetSpecNorm Condition="'$(_RaviaTargetSpecRaw)' != ''">;$([System.String]::Copy('$(_RaviaTargetSpecRaw)').ToLowerInvariant().Replace(',', ';').Replace(' ', ''));</_RaviaTargetSpecNorm>
                    <TargetFrameworks Condition="'$(_RaviaTargetSpecNorm)' == '' or $(_RaviaTargetSpecNorm.Contains(';all;'))">net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                    <TargetFrameworks Condition="'$(_RaviaTargetSpecNorm)' != '' and !$(_RaviaTargetSpecNorm.Contains(';all;')) and $(_RaviaTargetSpecNorm.Contains(';desktop;'))">net11.0</TargetFrameworks>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(pairTestsDir, "SampleApp.Tests.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../SampleApp/SampleApp.csproj"
                                      SetTargetFramework="TargetFramework=net11.0"
                                      AdditionalProperties="RaviaTargets=desktop" />
                  </ItemGroup>
                </Project>
                """);

            (int rcPairRestore, string outPairRestore) = RunDotNet(
                ["restore", Path.Combine(pairTestsDir, "SampleApp.Tests.csproj"), "-nr:false", "-p:NuGetAudit=false", "-p:RaviaTargets=desktop"],
                pairDir);
            Assert.True(rcPairRestore == 0, outPairRestore);
            foreach (string assetsPath in new[]
            {
                Path.Combine(pairAppDir, "obj", "project.assets.json"),
                Path.Combine(pairTestsDir, "obj", "project.assets.json"),
            })
            {
                Assert.True(File.Exists(assetsPath), $"Missing {assetsPath}");
                using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
                List<string> targetKeys = assets.RootElement.GetProperty("targets").EnumerateObject().Select(p => p.Name).ToList();
                Assert.NotEmpty(targetKeys);
                Assert.All(targetKeys, t =>
                {
                    Assert.DoesNotContain("-ios", t, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("-android", t, StringComparison.OrdinalIgnoreCase);
                });
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void MF2_ManagedOnlyModeValidationSourceBuildIsolationAndAppPropsGuard()
    {
        string repoRoot = LocateRepoRoot();
        string nativePropsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.props");
        string nativeTargetsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.targets");
        string sourceBuildProjPath = Path.Combine(repoRoot, "src", "Ravia.App", "msbuild", "Ravia.Native.SourceBuild.proj");

        Assert.True(File.Exists(nativePropsPath));
        Assert.True(File.Exists(nativeTargetsPath));
        Assert.True(File.Exists(sourceBuildProjPath));

        // Verify Windows path in coalescer invokes cargo directly without Bash and supports --target + CARGO_TARGET_DIR.
        string sourceBuildXml = File.ReadAllText(sourceBuildProjPath);
        Assert.Contains("aarch64-pc-windows-msvc", sourceBuildXml, StringComparison.Ordinal);
        Assert.Contains("x86_64-pc-windows-msvc", sourceBuildXml, StringComparison.Ordinal);
        Assert.Contains("CARGO_TARGET_DIR=$(_RaviaCargoTargetRoot)", sourceBuildXml, StringComparison.Ordinal);
        Assert.Contains("cargo build --manifest-path", sourceBuildXml, StringComparison.Ordinal);

        // Verify Ravia.App.props skips PublishAot=true default when RaviaNativeMode=ManagedOnly.
        string appProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains("'$(RaviaNativeMode)' != 'ManagedOnly'", appProps, StringComparison.Ordinal);

        string tempDir = CreateTempDir("mf2-modes");
        try
        {
            string projPath = WriteMinimalNativeTargetsHarnessProj(tempDir, "ModeValidationApp", nativePropsPath, nativeTargetsPath);

            // Unknown mode -> RAVIA_NATIVE_MODE.
            (int rcUnknown, string outUnknown) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", "-p:RaviaNativeMode=UnknownMode"],
                tempDir);
            Assert.NotEqual(0, rcUnknown);
            Assert.Contains("RAVIA_NATIVE_MODE", outUnknown, StringComparison.Ordinal);

            // ManagedOnly + explicit PublishAot=true -> RAVIA_NATIVE_MODE.
            (int rcAot, string outAot) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", "-p:RaviaNativeMode=ManagedOnly", "-p:PublishAot=true"],
                tempDir);
            Assert.NotEqual(0, rcAot);
            Assert.Contains("RAVIA_NATIVE_MODE", outAot, StringComparison.Ordinal);

            // ManagedOnly + Publish target -> RAVIA_NATIVE_MODE.
            (int rcPub, string outPub) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaManagedOnlyPublish", "-p:RaviaNativeMode=ManagedOnly"],
                tempDir);
            Assert.NotEqual(0, rcPub);
            Assert.Contains("RAVIA_NATIVE_MODE", outPub, StringComparison.Ordinal);

            // Pure NuGet (empty RaviaRepoRoot / _RaviaSourceRepoRoot) + Source -> RAVIA_NATIVE_MODE.
            (int rcNoRepoSource, string outNoRepoSource) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", "-p:RaviaNativeMode=Source"],
                tempDir);
            Assert.NotEqual(0, rcNoRepoSource);
            Assert.Contains("RAVIA_NATIVE_MODE", outNoRepoSource, StringComparison.Ordinal);

            // External RaviaRepoRoot + Prebuilt -> RAVIA_NATIVE_MODE.
            (int rcRepoPrebuilt, string outRepoPrebuilt) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", $"-p:RaviaRepoRoot={repoRoot}", "-p:RaviaNativeMode=Prebuilt"],
                tempDir);
            Assert.NotEqual(0, rcRepoPrebuilt);
            Assert.Contains("RAVIA_NATIVE_MODE", outRepoPrebuilt, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void MF3_PrebuiltMissingAssetFailClosedAndDesktopHostRidValidation()
    {
        string repoRoot = LocateRepoRoot();
        string nativePropsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.props");
        string nativeTargetsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.targets");

        // Verify _ValidateRaviaDesktopHost is NOT hooked on Restore (allows SplitPerOs.slnx IDE load).
        XDocument targetsDoc = XDocument.Load(nativeTargetsPath);
        XElement validateHostTarget = targetsDoc.Descendants("Target")
            .Single(t => t.Attribute("Name")?.Value == "_ValidateRaviaDesktopHost");
        string beforeTargets = validateHostTarget.Attribute("BeforeTargets")?.Value ?? string.Empty;
        Assert.DoesNotContain("Restore", beforeTargets, StringComparison.Ordinal);
        Assert.Contains("BeforeBuild", beforeTargets, StringComparison.Ordinal);
        Assert.Contains("Publish", beforeTargets, StringComparison.Ordinal);

        string tempDir = CreateTempDir("mf3-rid-prebuilt");
        try
        {
            string projPath = WriteMinimalNativeTargetsHarnessProj(tempDir, "HostRidApp", nativePropsPath, nativeTargetsPath, addDummyRaviaHostRef: true);

            // Incompatible RIDs fail fast with RAVIA_DESKTOP_HOST.
            foreach ((string host, string rid) in new[]
            {
                ("MacOS", "win-arm64"),
                ("MacOS", "osx-x64"),
                ("Windows", "osx-arm64"),
                ("Linux", "win-x64"),
            })
            {
                (int rc, string output) = RunDotNet(
                    ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaDesktopHost", $"-p:RaviaDesktopHost={host}", $"-p:RuntimeIdentifier={rid}", "-p:RaviaNativeMode=Prebuilt"],
                    tempDir);
                Assert.NotEqual(0, rc);
                Assert.Contains("RAVIA_DESKTOP_HOST", output, StringComparison.Ordinal);
            }

            // Matching host + RID passes _ValidateRaviaDesktopHost.
            (int rcOk, string outOk) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_ValidateRaviaDesktopHost", "-p:RaviaDesktopHost=MacOS", "-p:RuntimeIdentifier=osx-arm64", "-p:RaviaNativeMode=Prebuilt"],
                tempDir);
            Assert.True(rcOk == 0, outOk);

            // Negative control #1: missing RID native package in local-only feed fails restore fast with NU1101 (zero Cargo).
            string missingFeedDir = Path.Combine(tempDir, "empty-feed");
            string missingPkgDir = Path.Combine(tempDir, "missing-pkg-app");
            Directory.CreateDirectory(missingFeedDir);
            Directory.CreateDirectory(missingPkgDir);
            File.WriteAllText(Path.Combine(missingPkgDir, "NuGet.Config"), $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="empty-local" value="{missingFeedDir}" />
                  </packageSources>
                </configuration>
                """);
            string missingPkgCsproj = Path.Combine(missingPkgDir, "MissingPkgApp.csproj");
            File.WriteAllText(missingPkgCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaNativeMode>Prebuilt</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Ravia.Native.osx-arm64" Version="99.99.99-missing" />
                  </ItemGroup>
                </Project>
                """);
            (int rcNu1101, string outNu1101) = RunDotNet(
                ["restore", missingPkgCsproj, "-nr:false", "-p:NuGetAudit=false"],
                missingPkgDir,
                stripRustFromPath: true);
            Assert.NotEqual(0, rcNu1101);
            Assert.Contains("NU1101", outNu1101, StringComparison.Ordinal);
            Assert.DoesNotContain("cargo", outNu1101, StringComparison.OrdinalIgnoreCase);

            // Negative control #2a: Prebuilt consumer with direct Ravia.Host PackageReference but zero resolved libravia_native.* fails with RAVIA_NATIVE_MODE.
            (int rcMissingAsset, string outMissingAsset) = RunDotNet(
                ["msbuild", projPath, "-nologo", "-nr:false", "-t:_VerifyRaviaPrebuiltNativeAssets", "-p:RaviaNativeMode=Prebuilt", "-p:RuntimeIdentifier=osx-arm64"],
                tempDir);
            Assert.NotEqual(0, rcMissingAsset);
            Assert.Contains("RAVIA_NATIVE_MODE", outMissingAsset, StringComparison.Ordinal);
            Assert.Contains("Ravia.Native.osx-arm64", outMissingAsset, StringComparison.Ordinal);

            // Negative control #2b: Transitive consumer (only ReferencePath=Ravia.Gpu.dll, no direct PackageReference/ProjectReference) fails with RAVIA_NATIVE_MODE.
            string transitiveProj = Path.Combine(tempDir, "TransitivePrebuiltApp.proj");
            File.WriteAllText(transitiveProj, $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <Configuration>Debug</Configuration>
                  </PropertyGroup>
                  <Import Project="{nativePropsPath}" />
                  <ItemGroup>
                    <ReferencePath Include="Ravia.Gpu.dll" />
                  </ItemGroup>
                  <Import Project="{nativeTargetsPath}" />
                </Project>
                """);
            (int rcTransitive, string outTransitive) = RunDotNet(
                ["msbuild", transitiveProj, "-nologo", "-nr:false", "-t:_VerifyRaviaPrebuiltNativeAssets", "-p:RaviaNativeMode=Prebuilt", "-p:RuntimeIdentifier=osx-arm64"],
                tempDir);
            Assert.NotEqual(0, rcTransitive);
            Assert.Contains("RAVIA_NATIVE_MODE", outTransitive, StringComparison.Ordinal);
            Assert.Contains("Ravia.Native.osx-arm64", outTransitive, StringComparison.Ordinal);

            // Positive control #2c (W5.1 unified engine): legacy Prebuilt + RaviaNativeFlavor=three accepts unified Ravia.Native.osx-arm64 (both JIT and AOT).
            string threeUnifiedProj = Path.Combine(tempDir, "ThreePrebuiltUnified.proj");
            File.WriteAllText(threeUnifiedProj, $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <Configuration>Debug</Configuration>
                  </PropertyGroup>
                  <Import Project="{nativePropsPath}" />
                  <ItemGroup>
                    <ReferencePath Include="Ravia.Gpu.dll" />
                    <RuntimeTargetsCopyLocalItems Include="/packages/ravia.native.osx-arm64/0.1.0/runtimes/osx-arm64/native/libravia_native.dylib">
                      <NuGetPackageId>Ravia.Native.osx-arm64</NuGetPackageId>
                    </RuntimeTargetsCopyLocalItems>
                    <NativeLibrary Include="/packages/ravia.native.osx-arm64/0.1.0/native/osx-arm64/libravia_native.a" />
                  </ItemGroup>
                  <Import Project="{nativeTargetsPath}" />
                </Project>
                """);
            (int rcThreeJit, string outThreeJit) = RunDotNet(
                ["msbuild", threeUnifiedProj, "-nologo", "-nr:false", "-t:_VerifyRaviaPrebuiltNativeAssets", "-p:RaviaNativeMode=Prebuilt", "-p:RaviaNativeFlavor=three", "-p:RuntimeIdentifier=osx-arm64"],
                tempDir);
            Assert.True(rcThreeJit == 0, outThreeJit);

            (int rcThreeAot, string outThreeAot) = RunDotNet(
                ["msbuild", threeUnifiedProj, "-nologo", "-nr:false", "-t:_VerifyRaviaPrebuiltNativeAssets", "-p:RaviaNativeMode=Prebuilt", "-p:RaviaNativeFlavor=three", "-p:PublishAot=true", "-p:RuntimeIdentifier=osx-arm64"],
                tempDir);
            Assert.True(rcThreeAot == 0, outThreeAot);

            // Negative control #2d: Prebuilt + RaviaNativeFlavor=three with missing native assets fails closed naming unified Ravia.Native.osx-arm64.
            (int rcThreeMissing, string outThreeMissing) = RunDotNet(
                ["msbuild", transitiveProj, "-nologo", "-nr:false", "-t:_VerifyRaviaPrebuiltNativeAssets", "-p:RaviaNativeMode=Prebuilt", "-p:RaviaNativeFlavor=three", "-p:RuntimeIdentifier=osx-arm64"],
                tempDir);
            Assert.NotEqual(0, rcThreeMissing);
            Assert.Contains("RAVIA_NATIVE_MODE", outThreeMissing, StringComparison.Ordinal);
            Assert.Contains("Ravia.Native.osx-arm64", outThreeMissing, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Native.Three.osx-arm64", outThreeMissing, StringComparison.Ordinal);

            // Negative control #2e: Mixed old payload-bearing Ravia.Native.Three.* alongside unified Ravia.Native.* fails closed with RAVIA_NATIVE_PACKAGE
            // BEFORE legacy _RaviaNativeThreeOsxDropBaseRuntimeAsset can drop the base dylib (macOS, iOS, and Android).
            foreach ((string pkgTargetsRel, string guardTarget, string flagProp, string extraTargetXml) in new[]
            {
                (
                    Path.Combine("src", "Ravia.Native.osx-arm64", "buildTransitive", "Ravia.Native.osx-arm64.targets"),
                    "_RaviaNativeThreeOsxDropBaseRuntimeAsset",
                    "_RaviaNativeThreeOsxPropsImported",
                    """
                    <Target Name="_RaviaNativeThreeOsxDropBaseRuntimeAsset">
                      <Message Text="LEGACY_DROP_TARGET_RAN" Importance="high" />
                    </Target>
                    """
                ),
                (
                    Path.Combine("src", "Ravia.Native.ios", "buildTransitive", "Ravia.Native.ios.targets"),
                    "_VerifyNoLegacyNativeThreeIosPayload",
                    "_RaviaNativeThreeIosPropsImported",
                    string.Empty
                ),
                (
                    Path.Combine("src", "Ravia.Native.android-arm64", "buildTransitive", "Ravia.Native.android-arm64.targets"),
                    "_VerifyNoLegacyNativeThreeAndroidPayload",
                    "_RaviaNativeThreeAndroidPropsImported",
                    string.Empty
                ),
            })
            {
                string mixedProj = Path.Combine(tempDir, $"Mixed_{flagProp}.proj");
                string pkgTargetsAbs = Path.Combine(repoRoot, pkgTargetsRel);
                File.WriteAllText(mixedProj, $"""
                    <Project>
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                        <OutputType>Exe</OutputType>
                        <{flagProp}>true</{flagProp}>
                      </PropertyGroup>
                      <Import Project="{pkgTargetsAbs}" />
                      {extraTargetXml}
                    </Project>
                    """);
                (int rcMixed, string outMixed) = RunDotNet(["msbuild", mixedProj, "-nologo", "-nr:false", $"-t:{guardTarget}"], tempDir);
                Assert.NotEqual(0, rcMixed);
                Assert.Contains("RAVIA_NATIVE_PACKAGE", outMixed, StringComparison.Ordinal);
                Assert.DoesNotContain("LEGACY_DROP_TARGET_RAN", outMixed, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }

        // DesktopTargetResolver & MacOsCliPlatform unit assertions.
        Assert.True(MacOsCliPlatform.IsSupportedRid("osx-arm64"));
        Assert.False(MacOsCliPlatform.IsSupportedRid("osx-x64"));
        Assert.Single(MacOsCliPlatform.SupportedRids);

        var macArmEnv = new FakeDoctorEnv(isMacOs: true, Architecture.Arm64);
        Assert.Equal("osx-arm64", DesktopTargetResolver.InferLocalDesktopRid(macArmEnv));
        Assert.True(DesktopTargetResolver.TryValidateDesktopRid("osx-arm64", "MacOS", macArmEnv, out string? effRid, out _));
        Assert.Equal("osx-arm64", effRid);
        Assert.False(DesktopTargetResolver.TryValidateDesktopRid("osx-x64", "MacOS", macArmEnv, out _, out string? x64Err));
        Assert.Contains("osx-x64", x64Err, StringComparison.Ordinal);
        Assert.False(DesktopTargetResolver.TryValidateDesktopRid("android-x64", null, macArmEnv, out _, out string? andErr));
        Assert.Contains("android-x64", andErr, StringComparison.Ordinal);
        Assert.False(DesktopTargetResolver.TryValidateDesktopRid("win-arm64", "MacOS", macArmEnv, out _, out string? mismatchErr));
        Assert.Contains("incompatible", mismatchErr, StringComparison.OrdinalIgnoreCase);

        Assert.True(DesktopTargetResolver.TryNormalizeNativeMode("managed-only", out string? msbManaged, out string? cliManaged, out _));
        Assert.Equal("ManagedOnly", msbManaged);
        Assert.Equal("managed-only", cliManaged);
        Assert.False(DesktopTargetResolver.TryNormalizeNativeMode("invalid", out _, out _, out _));
    }

    [Fact]
    public async Task MF4_NativeHeadlessRaviaTestHostProducesRealLayoutAndFailsClosedWhenNativeMissing()
    {
        // 1. Positive Source-mode proof: real RaviaTestHost headless native layout & rendered PNG capture.
        string sourcePngSha;
        using (var host = RaviaTestHost.Create(
            new SimpleNativeHeadlessBox(),
            new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 96f }))
        {
            _ = host.StepFrame();
            UiElementRef? box = await host.FindByKeyAsync("m9-headless-box");
            Assert.NotNull(box);
            Assert.True(box!.Bounds.Width >= 119f && box.Bounds.Width <= 121f, $"Expected ~120px width, got {box.Bounds.Width}");
            Assert.True(box.Bounds.Height >= 47f && box.Bounds.Height <= 49f, $"Expected ~48px height, got {box.Bounds.Height}");
            byte[] png = await host.CapturePngAsync();
            Assert.True(png.Length > 100, $"Expected non-empty PNG capture, got {png.Length} bytes");
            sourcePngSha = Convert.ToHexString(SHA256.HashData(png));
        }

        // 2. Build an isolated ManagedOnly child probe referencing Ravia.Testing (0 native dylibs in bin/).
        string repoRoot = LocateRepoRoot();
        string tempDir = CreateTempDir("mf4-headless-probe");
        try
        {
            string probeCsproj = Path.Combine(tempDir, "HeadlessProbe.csproj");
            string testingProj = Path.Combine(repoRoot, "src", "Ravia.Testing", "Ravia.Testing.csproj");
            File.WriteAllText(probeCsproj, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15.0</LangVersion>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{testingProj}" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(tempDir, "Program.cs"), """
                using System.Security.Cryptography;
                using Ravia;
                using Ravia.Testing;

                using var host = RaviaTestHost.Create(
                    new ProbeBox(),
                    new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 96f });
                _ = host.StepFrame();
                UiElementRef? box = await host.FindByKeyAsync("m9-headless-box");
                if (box is null)
                {
                    Console.Error.WriteLine("MISSING_BOX");
                    return 2;
                }

                byte[] png = await host.CapturePngAsync();
                string sha = Convert.ToHexString(SHA256.HashData(png));
                Console.WriteLine($"BOUNDS={(int)MathF.Round(box.Bounds.Width)}x{(int)MathF.Round(box.Bounds.Height)} SHA256={sha}");
                return 0;

                sealed class ProbeBox : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b)
                    {
                        Style s = Style.Default with
                        {
                            Width = Dimension.Px(120f),
                            Height = Dimension.Px(48f),
                            Background = ColorToken.FromHexRgba(0x3B82F6FFu),
                        };
                        uint node = b.OpenBox(in s);
                        b.SetTestId(node, b.OwnerId.Value, 1u, "m9-headless-box");
                        b.CloseBox();
                    }
                }
                """);

            (int rcBuild, string outBuild) = RunDotNet(
                ["build", probeCsproj, "-nr:false", "-p:RaviaNativeMode=ManagedOnly", "-p:NuGetAudit=false"],
                tempDir,
                stripRustFromPath: true,
                timeoutMs: 60_000);
            Assert.True(rcBuild == 0, outBuild);

            string probeOutDir = Path.Combine(tempDir, "bin", "Debug", "net11.0");
            string probeDll = Path.Combine(probeOutDir, "HeadlessProbe.dll");
            Assert.True(File.Exists(probeDll));
            Assert.Empty(Directory.GetFiles(probeOutDir, "*ravia_native*", SearchOption.AllDirectories));

            // 2a. Fail-closed negative control: running real RaviaTestHost with libravia_native.* absent MUST throw DllNotFoundException (never fall back to fake layout).
            (int rcMissing, string outMissing) = RunDotNet([probeDll], probeOutDir, stripRustFromPath: true);
            Assert.NotEqual(0, rcMissing);
            Assert.Contains("DllNotFoundException", outMissing, StringComparison.Ordinal);

            // 2b. Real Prebuilt NuGet RID-package pixel & layout equivalence:
            //     pack a local Ravia.Native.<rid> .nupkg (zero Rust on PATH), build HeadlessProbe in RaviaNativeMode=Prebuilt,
            //     verify runtimes/<rid>/native/<libName> staging (0 root OutDir copy), and assert identical BOUNDS + CapturePngAsync SHA-256.
            string libName = OperatingSystem.IsMacOS() ? "libravia_native.dylib"
                : OperatingSystem.IsLinux() ? "libravia_native.so"
                : "ravia_native.dll";
            string rid = RuntimeInformation.RuntimeIdentifier;
            string sourceNativePath = TestEngineLibrary.Resolve(AppContext.BaseDirectory);
            Assert.True(File.Exists(sourceNativePath), $"Expected the engine this test project was built with at {sourceNativePath}");
            string localFeedDir = Path.Combine(tempDir, "prebuilt-feed");
            string localPackagesCache = Path.Combine(tempDir, "prebuilt-pkgs");
            Directory.CreateDirectory(localFeedDir);
            Directory.CreateDirectory(localPackagesCache);
            string nativePkgId = $"Ravia.Native.{rid}";
            const string nativePkgVersion = "0.0.1-mf4test";
            string nupkgPath = Path.Combine(localFeedDir, $"{nativePkgId}.{nativePkgVersion}.nupkg");
            using (ZipArchive zip = ZipFile.Open(nupkgPath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry nuspecEntry = zip.CreateEntry($"{nativePkgId}.nuspec");
                using (var sw = new StreamWriter(nuspecEntry.Open(), new UTF8Encoding(false)))
                {
                    sw.Write($"""
                        <?xml version="1.0" encoding="utf-8"?>
                        <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                          <metadata>
                            <id>{nativePkgId}</id>
                            <version>{nativePkgVersion}</version>
                            <authors>Ravia</authors>
                            <description>MF4 Prebuilt equivalence test package</description>
                          </metadata>
                        </package>
                        """);
                }

                zip.CreateEntryFromFile(sourceNativePath, $"runtimes/{rid}/native/{libName}", CompressionLevel.NoCompression);
            }

            string prebuiltDir = Path.Combine(tempDir, "prebuilt-probe");
            Directory.CreateDirectory(prebuiltDir);
            File.WriteAllText(Path.Combine(prebuiltDir, "NuGet.Config"), $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <add key="mf4-local" value="{localFeedDir}" />
                  </packageSources>
                  <config>
                    <add key="globalPackagesFolder" value="{localPackagesCache}" />
                  </config>
                </configuration>
                """);
            string prebuiltCsproj = Path.Combine(prebuiltDir, "PrebuiltHeadlessProbe.csproj");
            File.WriteAllText(prebuiltCsproj, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15.0</LangVersion>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <RaviaNativeMode>Prebuilt</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{testingProj}" />
                    <PackageReference Include="{nativePkgId}" Version="{nativePkgVersion}" />
                  </ItemGroup>
                </Project>
                """);
            File.Copy(Path.Combine(tempDir, "Program.cs"), Path.Combine(prebuiltDir, "Program.cs"));

            (int rcPreBuild, string outPreBuild) = RunDotNet(
                ["build", prebuiltCsproj, "-nr:false", "-p:RaviaNativeMode=Prebuilt", "-p:NuGetAudit=false"],
                prebuiltDir,
                stripRustFromPath: true,
                timeoutMs: 60_000);
            Assert.True(rcPreBuild == 0, outPreBuild);

            string prebuiltOutDir = Path.Combine(prebuiltDir, "bin", "Debug", "net11.0");
            Assert.False(File.Exists(Path.Combine(prebuiltOutDir, libName)), "Prebuilt mode should not stage a root OutDir dylib.");
            Assert.True(File.Exists(Path.Combine(prebuiltOutDir, "runtimes", rid, "native", libName)), "Prebuilt mode must stage runtimes/<rid>/native/<libName>.");

            string prebuiltDll = Path.Combine(prebuiltOutDir, "PrebuiltHeadlessProbe.dll");
            (int rcPrebuilt, string outPrebuilt) = RunDotNet([prebuiltDll], prebuiltOutDir, stripRustFromPath: true);
            Assert.True(rcPrebuilt == 0, outPrebuilt);
            Assert.Contains($"BOUNDS=120x48 SHA256={sourcePngSha}", outPrebuilt, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void MF5_DirtyOutputIdentityStampInvalidatesAcrossFlavorSoftwareAndModeSwitches()
    {
        string repoRoot = LocateRepoRoot();
        string nativePropsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.props");
        string nativeTargetsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.targets");

        string tempDir = CreateTempDir("mf5-dirty-cache");
        try
        {
            // Create synthetic fake repo layout with the single unified engine directory (native/target/debug).
            // Sentinel files in retired native/target/three and native/target/no-software prove neither is ever selected.
            string fakeRepo = Path.Combine(tempDir, "fakerepo");
            string defaultDir = Path.Combine(fakeRepo, "native", "target", "debug");
            string threeDir = Path.Combine(fakeRepo, "native", "target", "three", "debug");
            string noSwDir = Path.Combine(fakeRepo, "native", "target", "no-software", "debug");
            Directory.CreateDirectory(defaultDir);
            Directory.CreateDirectory(threeDir);
            Directory.CreateDirectory(noSwDir);

            string libName = OperatingSystem.IsMacOS() ? "libravia_native.dylib"
                : OperatingSystem.IsLinux() ? "libravia_native.so"
                : "ravia_native.dll";

            string defaultLib = Path.Combine(defaultDir, libName);
            File.WriteAllText(defaultLib, "PAYLOAD_UNIFIED_ENGINE");
            File.WriteAllText(Path.Combine(threeDir, libName), "RETIRED_THREE_SENTINEL");
            File.WriteAllText(Path.Combine(noSwDir, libName), "RETIRED_NOSW_SENTINEL");

            string outDir = Path.Combine(tempDir, "bin", "Debug", "net11.0") + Path.DirectorySeparatorChar;
            string objDir = Path.Combine(tempDir, "obj", "Debug", "net11.0") + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(objDir);

            string harnessProj = Path.Combine(tempDir, "DirtyCacheHarness.proj");
            File.WriteAllText(harnessProj, $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <Configuration>Debug</Configuration>
                    <OutDir>{outDir}</OutDir>
                    <IntermediateOutputPath>{objDir}</IntermediateOutputPath>
                    <_RaviaSourceRepoRoot>{fakeRepo}</_RaviaSourceRepoRoot>
                  </PropertyGroup>
                  <Import Project="{nativePropsPath}" />
                  <Import Project="{nativeTargetsPath}" />
                  <ItemGroup>
                    <ReferencePath Include="Ravia.Gpu.dll" />
                  </ItemGroup>
                  <Target Name="SimulateCopy" DependsOnTargets="IncludeDesktopRaviaNativeDynamicLib;_RaviaInvalidateStaleDesktopNativeAsset;_RaviaManagedOnlyStripPackageNativeAssets;_RaviaManagedOnlyStripOutputNativeAssets">
                    <Copy SourceFiles="@(ContentWithTargetPath)"
                          DestinationFiles="@(ContentWithTargetPath->'$(OutDir)%(TargetPath)')"
                          SkipUnchangedFiles="true"
                          Condition="'@(ContentWithTargetPath)' != '' and '%(ContentWithTargetPath.CopyToOutputDirectory)' != 'Always'" />
                    <Copy SourceFiles="@(ContentWithTargetPath)"
                          DestinationFiles="@(ContentWithTargetPath->'$(OutDir)%(TargetPath)')"
                          SkipUnchangedFiles="false"
                          Condition="'@(ContentWithTargetPath)' != '' and '%(ContentWithTargetPath.CopyToOutputDirectory)' == 'Always'" />
                  </Target>
                </Project>
                """);

            string stagedPath = Path.Combine(outDir, libName);
            string prebuiltRidDir = Path.Combine(outDir, "runtimes", "osx-arm64", "native");
            string prebuiltStagedPath = Path.Combine(prebuiltRidDir, libName);

            // 1. Validate flavor & software property validation rules:
            //    - Unknown RaviaNativeFlavor=foo fails with RAVIA_FLAVOR.
            //    - Legacy RaviaNativeFlavor=three + RaviaEnableSoftwareRenderer=false is ALLOWED (explicit false wins).
            //    - Unknown RaviaEnableSoftwareRenderer=maybe fails with RAVIA_NATIVE_MODE.
            (int rcBadFlavor, string outBadFlavor) = RunDotNet(
                ["msbuild", harnessProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeFlavor", "-p:RaviaNativeFlavor=foo"],
                tempDir);
            Assert.NotEqual(0, rcBadFlavor);
            Assert.Contains("RAVIA_FLAVOR", outBadFlavor, StringComparison.Ordinal);

            (int rcThreeNoSw, string outThreeNoSw) = RunDotNet(
                ["msbuild", harnessProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeFlavor;_ValidateRaviaNativeMode", "-p:RaviaNativeFlavor=three", "-p:RaviaEnableSoftwareRenderer=false"],
                tempDir);
            Assert.True(rcThreeNoSw == 0, outThreeNoSw);

            (int rcBadSw, string outBadSw) = RunDotNet(
                ["msbuild", harnessProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", "-p:RaviaEnableSoftwareRenderer=maybe"],
                tempDir);
            Assert.NotEqual(0, rcBadSw);
            Assert.Contains("RAVIA_NATIVE_MODE", outBadSw, StringComparison.Ordinal);

            // 1b. Unset RaviaEnableSoftwareRenderer MUST stay empty and emit NO RuntimeHostConfigurationOption;
            //     explicit true/false emits Ravia.EnableSoftwareRenderer in Source, Prebuilt, desktop, and mobile.
            (int rcSwUnset, string outSwUnset) = RunDotNet(
                ["msbuild", harnessProj, "-nologo", "-nr:false", "-getProperty:RaviaEnableSoftwareRenderer", "-getItem:RuntimeHostConfigurationOption"],
                tempDir);
            Assert.True(rcSwUnset == 0, outSwUnset);
            using (JsonDocument doc = JsonDocument.Parse(outSwUnset))
            {
                Assert.Equal(string.Empty, doc.RootElement.GetProperty("Properties").GetProperty("RaviaEnableSoftwareRenderer").GetString());
                JsonElement opts = doc.RootElement.GetProperty("Items").GetProperty("RuntimeHostConfigurationOption");
                Assert.DoesNotContain(opts.EnumerateArray(), e => e.GetProperty("Identity").GetString() == "Ravia.EnableSoftwareRenderer");
            }

            foreach ((string mode, string tfm, string rawVal, string expectedVal) in new[]
            {
                ("Source", "net11.0", "true", "true"),
                ("Source", "net11.0", "FALSE", "false"),
                ("Prebuilt", "net11.0", "false", "false"),
                ("Prebuilt", "net11.0-ios", "true", "true"),
                ("Source", "net11.0-android", "false", "false"),
            })
            {
                (int rcOpt, string outOpt) = RunDotNet(
                    ["msbuild", harnessProj, "-nologo", "-nr:false", $"-p:RaviaNativeMode={mode}", $"-p:TargetFramework={tfm}", $"-p:RaviaEnableSoftwareRenderer={rawVal}", "-p:RaviaNativeFlavor=three", "-getItem:RuntimeHostConfigurationOption"],
                    tempDir);
                Assert.True(rcOpt == 0, outOpt);
                using JsonDocument doc = JsonDocument.Parse(outOpt);
                JsonElement opts = doc.RootElement.GetProperty("Items").GetProperty("RuntimeHostConfigurationOption");
                JsonElement swOpt = Assert.Single(opts.EnumerateArray(), e => e.GetProperty("Identity").GetString() == "Ravia.EnableSoftwareRenderer");
                Assert.Equal(expectedVal, swOpt.GetProperty("Value").GetString());
            }

            // 2. Unified producer: '', 'default', 'three', and RaviaEnableSoftwareRenderer unset/true/false all stage the EXACT same unified engine.
            foreach (string[] combo in new[]
            {
                new[] { "-p:RaviaNativeMode=Source", "-p:RaviaNativeFlavor=default" },
                new[] { "-p:RaviaNativeMode=Source", "-p:RaviaNativeFlavor=three" },
                new[] { "-p:RaviaNativeMode=Source", "-p:RaviaEnableSoftwareRenderer=false" },
                new[] { "-p:RaviaNativeMode=Source", "-p:RaviaEnableSoftwareRenderer=true" },
                new[] { "-p:RaviaNativeMode=Source", "-p:RaviaNativeFlavor=three", "-p:RaviaEnableSoftwareRenderer=false" },
            })
            {
                RunSimulateCopy(harnessProj, tempDir, combo);
                Assert.Equal("PAYLOAD_UNIFIED_ENGINE", File.ReadAllText(stagedPath));
            }

            // 4. Switch Source -> Prebuilt: stale $(OutDir) Source dylib MUST be deleted so it cannot shadow runtimes/<rid>/native/.
            Directory.CreateDirectory(prebuiltRidDir);
            File.WriteAllText(prebuiltStagedPath, "PAYLOAD_PREBUILT_RID");
            RunSimulateCopy(harnessProj, tempDir, ["-p:RaviaNativeMode=Prebuilt", "-p:RuntimeIdentifier=osx-arm64"]);
            Assert.False(File.Exists(stagedPath), "Stale Source dylib in $(OutDir) was not deleted on switch to Prebuilt.");
            Assert.False(File.Exists(prebuiltStagedPath), "Previous Prebuilt dylib was cleanly invalidated before Prebuilt copy.");

            // 5. Switch to ManagedOnly: leftover dylibs in both $(OutDir) and runtimes/<rid>/native/ are deleted.
            File.WriteAllText(stagedPath, "LEFTOVER_ROOT");
            Directory.CreateDirectory(prebuiltRidDir);
            File.WriteAllText(prebuiltStagedPath, "LEFTOVER_RID");
            RunSimulateCopy(harnessProj, tempDir, ["-p:RaviaNativeMode=ManagedOnly"]);
            Assert.False(File.Exists(stagedPath));
            Assert.False(File.Exists(prebuiltStagedPath));

            // 6. Stamp lives strictly in $(IntermediateOutputPath), zero .stamp files in $(OutDir).
            Assert.True(File.Exists(Path.Combine(objDir, "ravia-native-asset.stamp")));
            Assert.Empty(Directory.GetFiles(outDir, "*.stamp", SearchOption.AllDirectories));

            // 7. Real binary SHA-256 identity check across unset / sw=true / sw=false / flavor=three on macOS/Linux (single unified engine, zero no-software/three dirs).
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                string realSwLib = Path.Combine(repoRoot, "native", "target", "debug", libName);
                string coalescerProj = Path.Combine(repoRoot, "src", "Ravia.App", "msbuild", "Ravia.Native.SourceBuild.proj");
                (int rcBuild, string outBuild) = RunDotNet(
                    ["msbuild", coalescerProj, "-nologo", "-nr:false", "-t:BuildRaviaNativeDesktop", "-p:RaviaNativeProfile=debug"],
                    repoRoot,
                    timeoutMs: 180_000);
                Assert.True(rcBuild == 0, outBuild);
                Assert.True(File.Exists(realSwLib), $"Missing real unified native library at {realSwLib}");

                string realOutDir = Path.Combine(tempDir, "real-nm-bin") + Path.DirectorySeparatorChar;
                string realObjDir = Path.Combine(tempDir, "real-nm-obj") + Path.DirectorySeparatorChar;
                Directory.CreateDirectory(realOutDir);
                Directory.CreateDirectory(realObjDir);
                string realHarness = Path.Combine(tempDir, "RealUnifiedDirtyCache.proj");
                File.WriteAllText(realHarness, $"""
                    <Project>
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                        <OutputType>Exe</OutputType>
                        <Configuration>Debug</Configuration>
                        <OutDir>{realOutDir}</OutDir>
                        <IntermediateOutputPath>{realObjDir}</IntermediateOutputPath>
                        <_RaviaSourceRepoRoot>{repoRoot}</_RaviaSourceRepoRoot>
                      </PropertyGroup>
                      <Import Project="{nativePropsPath}" />
                      <Import Project="{nativeTargetsPath}" />
                      <ItemGroup>
                        <ReferencePath Include="Ravia.Gpu.dll" />
                      </ItemGroup>
                      <Target Name="StageReal" DependsOnTargets="IncludeDesktopRaviaNativeDynamicLib;_RaviaInvalidateStaleDesktopNativeAsset">
                        <Copy SourceFiles="@(ContentWithTargetPath)"
                              DestinationFiles="@(ContentWithTargetPath->'$(OutDir)%(TargetPath)')"
                              SkipUnchangedFiles="true"
                              Condition="'@(ContentWithTargetPath)' != '' and '%(ContentWithTargetPath.CopyToOutputDirectory)' != 'Always'" />
                        <Copy SourceFiles="@(ContentWithTargetPath)"
                              DestinationFiles="@(ContentWithTargetPath->'$(OutDir)%(TargetPath)')"
                              SkipUnchangedFiles="false"
                              Condition="'@(ContentWithTargetPath)' != '' and '%(ContentWithTargetPath.CopyToOutputDirectory)' == 'Always'" />
                      </Target>
                    </Project>
                    """);

                string realStaged = Path.Combine(realOutDir, libName);
                string expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(realSwLib)));
                foreach (string[] extraArgs in new[]
                {
                    new[] { "-p:RaviaNativeMode=Source" },
                    new[] { "-p:RaviaNativeMode=Source", "-p:RaviaEnableSoftwareRenderer=true" },
                    new[] { "-p:RaviaNativeMode=Source", "-p:RaviaEnableSoftwareRenderer=false" },
                    new[] { "-p:RaviaNativeMode=Source", "-p:RaviaNativeFlavor=three", "-p:RaviaEnableSoftwareRenderer=false" },
                })
                {
                    var cmd = new List<string> { "msbuild", realHarness, "-nologo", "-nr:false", "-t:StageReal" };
                    cmd.AddRange(extraArgs);
                    (int rc, string o) = RunDotNet(cmd, tempDir);
                    Assert.True(rc == 0, o);
                    Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(realStaged))));
                }
                Assert.True(HasSoftwareRendererSymbols(realStaged), "Expected unified staged dylib to contain ravia_software:: symbols.");
                Assert.Single(Directory.GetFiles(realOutDir, libName, SearchOption.AllDirectories));

                // Retain symbol parser unit checks (exported C-ABI stub vs implementation symbols).
                Assert.False(ContainsSoftwareRendererSymbols("0000000000001000 T _ravia_software_create\n"));
                Assert.True(ContainsSoftwareRendererSymbols("0000000000002000 t __ZN14ravia_software13RaviaSoftware6create17h0000000000000000E\n"));
                Assert.True(ContainsSoftwareRendererSymbols("0000000000002000 t ravia_software::RaviaSoftware::create\n"));
                Assert.True(ContainsSoftwareRendererSymbols("0000000000002000 t __ZN12ravia_native8software13RaviaSoftware6createE\n"));
                Assert.True(ContainsSoftwareRendererSymbols("0000000000002000 t ravia_native::software::RaviaSoftware::create\n"));
            }

            // 8. Ravia.Three & Ravia.Samples.M10 Prebuilt evaluation guard: sets RaviaExcludeDesktopNativeLib=true (zero Cargo) & zero Source NativeLibrary duplicates.
            string threeProj = Path.Combine(repoRoot, "src", "Ravia.Three", "Ravia.Three.csproj");
            (int rcThreeEval, string outThreeEval) = RunDotNet(
                ["msbuild", threeProj, "-nologo", "-nr:false", "-p:TargetFramework=net11.0", "-p:RaviaNativeMode=Prebuilt", "-getProperty:RaviaExcludeDesktopNativeLib"],
                repoRoot);
            Assert.True(rcThreeEval == 0, outThreeEval);
            Assert.Equal("true", outThreeEval.Trim());

            string m10Proj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M10", "Ravia.Samples.M10.csproj");
            (int rcM10Eval, string outM10Eval) = RunDotNet(
                ["msbuild", m10Proj, "-nologo", "-nr:false", "-p:RaviaNativeMode=Prebuilt", "-p:PublishAot=true", "-getProperty:RaviaExcludeDesktopNativeLib", "-getItem:NativeLibrary"],
                repoRoot);
            Assert.True(rcM10Eval == 0, outM10Eval);
            using (JsonDocument m10Json = JsonDocument.Parse(outM10Eval))
            {
                Assert.Equal("true", m10Json.RootElement.GetProperty("Properties").GetProperty("RaviaExcludeDesktopNativeLib").GetString());
                JsonElement nativeLibs = m10Json.RootElement.GetProperty("Items").GetProperty("NativeLibrary");
                Assert.True(nativeLibs.GetArrayLength() <= 1, $"Expected <= 1 NativeLibrary item in M10 Prebuilt evaluation, got {nativeLibs.GetArrayLength()}");
            }

            // 9. Mobile (iOS/Android) & Web (browser-wasm) targets strip desktop libravia_native.* via RemoveDesktopRaviaNativeLibForMobile.
            foreach ((string tfm, string ridProp) in new[]
            {
                ("net11.0-ios", string.Empty),
                ("net11.0-android", string.Empty),
                ("net11.0", "<RuntimeIdentifier>browser-wasm</RuntimeIdentifier>"),
            })
            {
                string stripProj = Path.Combine(tempDir, $"Strip_{tfm.Replace('-', '_')}_{ridProp.Length}.proj");
                File.WriteAllText(stripProj, $"""
                    <Project>
                      <PropertyGroup>
                        <TargetFramework>{tfm}</TargetFramework>
                        <OutputType>Exe</OutputType>
                        {ridProp}
                      </PropertyGroup>
                      <Import Project="{nativePropsPath}" />
                      <Import Project="{nativeTargetsPath}" />
                      <ItemGroup>
                        <ContentWithTargetPath Include="fake/libravia_native.dylib" />
                        <_SourceItemsToCopyToOutputDirectory Include="fake/libravia_native.dylib" />
                        <ResolvedFileToPublish Include="fake/libravia_native.dylib" />
                      </ItemGroup>
                      <Target Name="VerifyStripped" DependsOnTargets="RemoveDesktopRaviaNativeLibForMobile">
                        <Error Condition="'@(ContentWithTargetPath)' != '' or '@(_SourceItemsToCopyToOutputDirectory)' != '' or '@(ResolvedFileToPublish)' != ''"
                               Text="Desktop dylib was not stripped for {tfm}" />
                      </Target>
                    </Project>
                    """);
                (int rcStrip, string outStrip) = RunDotNet(["msbuild", stripProj, "-nologo", "-nr:false", "-t:VerifyStripped"], tempDir);
                Assert.True(rcStrip == 0, outStrip);
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task MF6_CliDoctorRunWorkspaceDiscoveryAndD5PreRestorePropsImportOrder()
    {
        // 1. ravia doctor --target portable --native-mode managed-only --strict --json exits 0 with zero Rust/Xcode/Android SDK.
        var emptyEnv = new FakeDoctorEnv(isMacOs: false, Architecture.Arm64, isLinux: true, nativeCapsOk: false);
        var runner = new StubDoctorRunner(dotnetVersion: "11.0.100", listSdks: "11.0.100 [/usr/share/dotnet/sdk]");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int rcPortable = await DoctorCommand.RunAsync(
            ["--target", "portable", "--native-mode", "managed-only", "--strict", "--json"],
            stdout,
            stderr,
            runner,
            emptyEnv);
        Assert.Equal(0, rcPortable);
        Assert.Equal(string.Empty, stderr.ToString());

        using JsonDocument docJson = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("1.0", docJson.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal("portable", docJson.RootElement.GetProperty("target").GetString());
        Assert.Equal("managed-only", docJson.RootElement.GetProperty("nativeMode").GetString());
        Assert.Equal("pass", docJson.RootElement.GetProperty("overallStatus").GetString());

        // 2. ravia doctor --target desktop --native-mode source --strict fails when Cargo is missing.
        using var stdoutSrc = new StringWriter();
        using var stderrSrc = new StringWriter();
        int rcSource = await DoctorCommand.RunAsync(
            ["--target", "desktop", "--native-mode", "source", "--strict", "--json"],
            stdoutSrc,
            stderrSrc,
            runner,
            emptyEnv);
        Assert.Equal(1, rcSource);

        // 2b. ravia doctor --target desktop --native-mode source succeeds without mobile Rust targets or uniffi-bindgen-cs,
        //     and --target linux --native-mode source --strict exits 0 when Cargo/rustc exist.
        var desktopSourceEnv = new FakeDoctorEnv(isMacOs: false, Architecture.Arm64, isLinux: true, nativeCapsOk: true);
        var desktopRustRunner = new StubDoctorRunner(
            dotnetVersion: "11.0.100",
            listSdks: "11.0.100 [/usr/share/dotnet/sdk]",
            cargoVersion: "cargo 1.88.0",
            rustcVersion: "rustc 1.88.0");
        using var stdoutDesktopSrc = new StringWriter();
        using var stderrDesktopSrc = new StringWriter();
        int rcDesktopSource = await DoctorCommand.RunAsync(
            ["--target", "desktop", "--native-mode", "source", "--json"],
            stdoutDesktopSrc,
            stderrDesktopSrc,
            desktopRustRunner,
            desktopSourceEnv);
        Assert.Equal(0, rcDesktopSource);
        using (JsonDocument dsJson = JsonDocument.Parse(stdoutDesktopSrc.ToString()))
        {
            JsonElement checks = dsJson.RootElement.GetProperty("checks");
            Assert.Contains(checks.EnumerateArray(), c => c.GetProperty("id").GetString() == "rust.cargo" && c.GetProperty("status").GetString() == "pass");
            Assert.Contains(checks.EnumerateArray(), c => c.GetProperty("id").GetString() == "rust.targets" && c.GetProperty("status").GetString() == "skipped");
            Assert.Contains(checks.EnumerateArray(), c => c.GetProperty("id").GetString() == "rust.uniffi" && c.GetProperty("status").GetString() == "skipped");
        }

        using var stdoutLinuxSrc = new StringWriter();
        using var stderrLinuxSrc = new StringWriter();
        int rcLinuxSource = await DoctorCommand.RunAsync(
            ["--target", "linux", "--native-mode", "source", "--strict", "--json"],
            stdoutLinuxSrc,
            stderrLinuxSrc,
            desktopRustRunner,
            desktopSourceEnv);
        Assert.Equal(0, rcLinuxSource);

        // 2c. ravia run --help documents --native-mode and --rid.
        using var helpOut = new StringWriter();
        using var helpErr = new StringWriter();
        int rcHelp = await RunCommand.RunAsync(["--help"], helpOut, helpErr, runner);
        Assert.Equal(0, rcHelp);
        Assert.Contains("--native-mode", helpOut.ToString(), StringComparison.Ordinal);
        Assert.Contains("--rid", helpOut.ToString(), StringComparison.Ordinal);

        // 3. ravia run --target macos --native-mode prebuilt --rid osx-arm64 --dry-run --json forwards -p:RaviaTargets=desktop & -p:RaviaNativeMode=Prebuilt.
        string repoRoot = LocateRepoRoot();
        string tempDir = CreateTempDir("mf6-cli-d5");
        try
        {
            string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
            string singleDir = Path.Combine(tempDir, "SingleCliApp");
            Directory.CreateDirectory(singleDir);
            string singleProj = Path.Combine(singleDir, "SingleCliApp.csproj");
            File.WriteAllText(singleProj, StripTemplateDirectivesForMultiTfm(
                File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "RaviaStarterApp.csproj")),
                repoRoot));

            var macEnv = new FakeDoctorEnv(isMacOs: true, Architecture.Arm64);
            Assert.True(RunOptionsParser.TryParse(
                [singleProj, "-t", "macos", "--native-mode", "prebuilt", "--rid", "osx-arm64", "--dry-run", "--json"],
                out RunCommandOptions? runOpts,
                out string? parseErr), parseErr);
            Assert.True(RunProjectResolver.TryResolve(runOpts!.ProjectPath, runOpts.Target, macEnv, tempDir, out ResolvedRunProject? resolved, out string? resErr), resErr);
            Assert.True(resolved!.IsMultiTargetSingleProject);

            var device = new SelectedRunDevice(RunTarget.MacOs, "local", "macOS", IosLaunchKind.None, false, false);
            Assert.True(RunTargetAdapters.TryBuildPlan(resolved, device, runOpts, macEnv, new AlwaysFreePortProbe(), out RunTargetPlan? plan, out string? planErr, out _), planErr);
            IReadOnlyList<string> cmdArgs = plan!.Commands[0].Arguments;
            Assert.Contains("-p:RaviaTargets=desktop", cmdArgs);
            Assert.Contains("-p:RaviaNativeMode=Prebuilt", cmdArgs);
            Assert.Contains("-r", cmdArgs);
            Assert.Contains("osx-arm64", cmdArgs);

            // 4. D5 pre-restore ravia.plugins.generated.props import-order proof (role/target/RID available before import).
            string d5PropsPath = Path.Combine(tempDir, "ravia.plugins.generated.props");
            File.WriteAllText(d5PropsPath, """
                <Project>
                  <PropertyGroup>
                    <_D5ObservedRoleAndRid>$(RaviaAppRole)|$(TargetFramework)|$(_RaviaDesktopRid)</_D5ObservedRoleAndRid>
                  </PropertyGroup>
                </Project>
                """);

            (int rcD5, string outD5) = RunDotNet(
                ["msbuild", singleProj, "-nologo", "-nr:false", "-p:RaviaTargets=desktop", "-p:TargetFramework=net11.0", "-p:RuntimeIdentifier=osx-arm64", "-getProperty:_D5ObservedRoleAndRid"],
                singleDir);
            Assert.True(rcD5 == 0, outD5);
            Assert.Equal("App|net11.0|osx-arm64", outD5.Trim());

            // 5. Per-OS split heads (.Shared + .Linux + .MacOS + .Windows without .slnx):
            //    RunProjectResolver discovers .MacOS (even though .Linux sorts alphabetically before .MacOS) and rejects -r win-arm64.
            string perOsDir = Path.Combine(tempDir, "PerOsApp");
            string sharedDir = Path.Combine(perOsDir, "PerOsApp.Shared");
            string linuxHeadDir = Path.Combine(perOsDir, "PerOsApp.Linux");
            string macHeadDir = Path.Combine(perOsDir, "PerOsApp.MacOS");
            string winHeadDir = Path.Combine(perOsDir, "PerOsApp.Windows");
            Directory.CreateDirectory(sharedDir);
            Directory.CreateDirectory(linuxHeadDir);
            Directory.CreateDirectory(macHeadDir);
            Directory.CreateDirectory(winHeadDir);

            string sharedProj = Path.Combine(sharedDir, "PerOsApp.Shared.csproj");
            string linuxHeadProj = Path.Combine(linuxHeadDir, "PerOsApp.Linux.csproj");
            string macHeadProj = Path.Combine(macHeadDir, "PerOsApp.MacOS.csproj");
            string winHeadProj = Path.Combine(winHeadDir, "PerOsApp.Windows.csproj");
            File.WriteAllText(sharedProj, File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared", "RaviaStarterApp.Shared.csproj"))
                .Replace("RaviaStarterApp", "PerOsApp", StringComparison.Ordinal)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal));
            File.WriteAllText(linuxHeadProj, File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Linux", "RaviaStarterApp.Linux.csproj"))
                .Replace("RaviaStarterApp", "PerOsApp", StringComparison.Ordinal)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal));
            File.WriteAllText(macHeadProj, File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.MacOS", "RaviaStarterApp.MacOS.csproj"))
                .Replace("RaviaStarterApp", "PerOsApp", StringComparison.Ordinal)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal));
            File.WriteAllText(winHeadProj, File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Windows", "RaviaStarterApp.Windows.csproj"))
                .Replace("RaviaStarterApp", "PerOsApp", StringComparison.Ordinal)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal));

            Assert.True(RunProjectResolver.TryResolve(perOsDir, RunTarget.MacOs, macEnv, perOsDir, out ResolvedRunProject? perOsResolved, out string? perOsErr), perOsErr);
            Assert.Equal(Path.GetFullPath(macHeadProj), Path.GetFullPath(perOsResolved!.ProjectPath));
            Assert.Equal("MacOS", perOsResolved.DeclaredDesktopHost);

            Assert.True(RunOptionsParser.TryParse([macHeadProj, "-t", "macos", "--rid", "win-arm64", "--dry-run"], out RunCommandOptions? badRidOpts, out _));
            Assert.False(RunTargetAdapters.TryBuildPlan(perOsResolved, device, badRidOpts!, macEnv, new AlwaysFreePortProbe(), out _, out string? badRidPlanErr, out int badRidRc));
            Assert.Equal(2, badRidRc);
            Assert.Contains("incompatible", badRidPlanErr, StringComparison.OrdinalIgnoreCase);

            // Explicit .Windows.csproj and .Linux.csproj passed to -t macos fail fast naming the head & host mismatch instead of silently substituting .MacOS.csproj.
            Assert.False(RunProjectResolver.TryResolve(winHeadProj, RunTarget.MacOs, macEnv, perOsDir, out _, out string? winExplicitErr));
            Assert.Contains("PerOsApp.Windows.csproj", winExplicitErr, StringComparison.Ordinal);
            Assert.Contains("Windows", winExplicitErr, StringComparison.Ordinal);

            Assert.False(RunProjectResolver.TryResolve(linuxHeadProj, RunTarget.MacOs, macEnv, perOsDir, out _, out string? linuxExplicitErr));
            Assert.Contains("PerOsApp.Linux.csproj", linuxExplicitErr, StringComparison.Ordinal);
            Assert.Contains("Linux", linuxExplicitErr, StringComparison.Ordinal);

            // Custom-named desktop head declaring <RaviaDesktopHost>Linux</RaviaDesktopHost> is also filtered/rejected on -t macos.
            string customLinuxDir = Path.Combine(tempDir, "CustomLinuxApp");
            Directory.CreateDirectory(customLinuxDir);
            string customLinuxProj = Path.Combine(customLinuxDir, "CustomHead.csproj");
            File.WriteAllText(customLinuxProj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Linux</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);
            Assert.False(RunProjectResolver.TryResolve(customLinuxDir, RunTarget.MacOs, macEnv, customLinuxDir, out _, out string? customLinuxErr));
            Assert.Contains("CustomHead.csproj", customLinuxErr, StringComparison.Ordinal);
            Assert.Contains("Linux", customLinuxErr, StringComparison.Ordinal);

            // Workspace containing only .Shared + .Windows fails fast for -t macos naming the Windows head & host mismatch,
            // while AddCommand discovers it and never injects Apple-only packages (Ravia.Camera.Apple) into WinOnlyApp.Windows.csproj.
            string winOnlyDir = Path.Combine(tempDir, "WinOnlyApp");
            string winOnlySharedDir = Path.Combine(winOnlyDir, "WinOnlyApp.Shared");
            string winOnlyHeadDir = Path.Combine(winOnlyDir, "WinOnlyApp.Windows");
            Directory.CreateDirectory(winOnlySharedDir);
            Directory.CreateDirectory(winOnlyHeadDir);
            File.WriteAllText(Path.Combine(winOnlySharedDir, "WinOnlyApp.Shared.csproj"), File.ReadAllText(sharedProj).Replace("PerOsApp", "WinOnlyApp", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(winOnlyHeadDir, "WinOnlyApp.Windows.csproj"), File.ReadAllText(winHeadProj).Replace("PerOsApp", "WinOnlyApp", StringComparison.Ordinal));
            Assert.False(RunProjectResolver.TryResolve(winOnlyDir, RunTarget.MacOs, macEnv, winOnlyDir, out _, out string? winOnlyErr));
            Assert.Contains("WinOnlyApp.Windows.csproj", winOnlyErr, StringComparison.Ordinal);
            Assert.Contains("Windows", winOnlyErr, StringComparison.Ordinal);
            using (var addOut = new StringWriter())
            using (var addErr = new StringWriter())
            {
                int rcAdd = await AddCommand.RunAsync(["fx", "--project", winOnlyDir, "--dry-run", "--json"], addOut, addErr);
                Assert.True(rcAdd == 0, addErr.ToString());
                Assert.Contains("WinOnlyApp.Shared.csproj", addOut.ToString(), StringComparison.Ordinal);
            }

            using (var camOut = new StringWriter())
            using (var camErr = new StringWriter())
            {
                int rcCam = await AddCommand.RunAsync(["camera", "--project", winOnlyDir, "--dry-run", "--json"], camOut, camErr);
                Assert.True(rcCam == 0, camErr.ToString());
                using JsonDocument camDoc = JsonDocument.Parse(camOut.ToString());
                JsonElement edits = camDoc.RootElement.GetProperty("edits");
                string editsJson = edits.GetRawText();
                Assert.Contains("Ravia.Camera", editsJson, StringComparison.Ordinal);
                Assert.DoesNotContain("Ravia.Camera.Apple", editsJson, StringComparison.Ordinal);
            }

            // Verify GlobalPropertiesToRemove is present on per-OS split head's .Shared ProjectReference.
            string macHeadXml = File.ReadAllText(macHeadProj);
            Assert.Contains("GlobalPropertiesToRemove=\"RaviaDesktopHost;RaviaNativeFlavor;RaviaNativeMode;PublishAot;RuntimeIdentifier;SelfContained\"", macHeadXml, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private static void RunSimulateCopy(string projPath, string workDir, string[] extraArgs)
    {
        var args = new List<string> { "msbuild", projPath, "-nologo", "-nr:false", "-t:SimulateCopy" };
        args.AddRange(extraArgs);
        (int rc, string output) = RunDotNet(args, workDir);
        Assert.True(rc == 0, output);
    }

    private static string WriteMinimalNativeTargetsHarnessProj(
        string tempDir,
        string name,
        string nativePropsPath,
        string nativeTargetsPath,
        bool addDummyRaviaHostRef = false)
    {
        string projPath = Path.Combine(tempDir, name + ".proj");
        string refGroup = addDummyRaviaHostRef
            ? "<ItemGroup><PackageReference Include=\"Ravia.Host\" Version=\"0.1.0-alpha.6\" /></ItemGroup>"
            : string.Empty;
        File.WriteAllText(projPath, $"""
            <Project>
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <Configuration>Debug</Configuration>
              </PropertyGroup>
              <Import Project="{nativePropsPath}" />
              {refGroup}
              <Import Project="{nativeTargetsPath}" />
            </Project>
            """);
        return projPath;
    }

    private static string StripTemplateDirectivesForMultiTfm(string raw, string repoRoot)
    {
        var sb = new StringBuilder(raw.Length);
        bool skipDesktopOnly = false;
        foreach (string line in raw.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed == "<!--#if (desktop-only)-->")
            {
                skipDesktopOnly = true;
                continue;
            }

            if (trimmed == "<!--#else-->")
            {
                skipDesktopOnly = false;
                continue;
            }

            if (trimmed is "<!--#endif-->" or "<!--#if (!desktop-only)-->")
            {
                continue;
            }

            if (skipDesktopOnly)
            {
                continue;
            }

            sb.AppendLine(line
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal)
                .TrimEnd('\r'));
        }

        return sb.ToString();
    }

    private static (int ExitCode, string Output) RunDotNet(
        IReadOnlyList<string> args,
        string workingDir,
        bool stripRustFromPath = false,
        int timeoutMs = 30_000)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (stripRustFromPath)
        {
            psi.Environment["PATH"] = "/usr/local/share/dotnet:/usr/bin:/bin";
        }

        for (int i = 0; i < args.Count; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        using Process proc = Process.Start(psi)!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(timeoutMs);
        return (proc.ExitCode, string.IsNullOrEmpty(stderr) ? stdout : stdout + "\n" + stderr);
    }

    private static bool ContainsSoftwareRendererSymbols(string nmOutput)
        => nmOutput.Contains("14ravia_software", StringComparison.Ordinal) ||
            nmOutput.Contains("ravia_software::", StringComparison.Ordinal) ||
            nmOutput.Contains("12ravia_native8software", StringComparison.Ordinal) ||
            nmOutput.Contains("ravia_native::software::", StringComparison.Ordinal);

    private static bool HasSoftwareRendererSymbols(string nativeLibPath)
    {
        var psi = new ProcessStartInfo("nm")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(nativeLibPath);
        using Process proc = Process.Start(psi)!;
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30_000);
        return ContainsSoftwareRendererSymbols(output);
    }

    private static string CreateTempDir(string suffix)
    {
        string tempRoot = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && tempRoot.StartsWith("/var/", StringComparison.Ordinal))
        {
            tempRoot = "/private" + tempRoot;
        }

        string path = Path.Combine(tempRoot, $"ravia-m9-1e-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of temp test directory.
        }
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class SimpleNativeHeadlessBox : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(48f),
                Background = ColorToken.FromHexRgba(0x3B82F6FFu),
            };
            uint node = b.OpenBox(in s);
            b.SetTestId(node, b.OwnerId.Value, 1u, "m9-headless-box");
            b.CloseBox();
        }
    }

    private sealed class FakeDoctorEnv(
        bool isMacOs,
        Architecture arch,
        bool isLinux = false,
        bool isWindows = false,
        bool nativeCapsOk = true) : IDoctorEnvironment
    {
        public bool IsMacOS => isMacOs;
        public bool IsLinux => isLinux;
        public bool IsWindows => isWindows;
        public string OsDisplayName => isMacOs ? "macOS" : isLinux ? "Linux" : "Windows";
        public Architecture ProcessArchitecture => arch;
        public string HomeDirectory => "/nonexistent-home";
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => false;
        public bool DirectoryExists(string path) => false;
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => null;
        public string? FindExecutableOnPath(string toolName) => null;

        public bool TryQueryNativeRendererCapabilities(out Ravia.Gpu.RaviaNativeRendererCapabilities capabilities, out string? error)
        {
            capabilities = nativeCapsOk
                ? Ravia.Gpu.RaviaSoftwareRenderer.QueryNativeCapabilities()
                : default;
            error = nativeCapsOk ? null : "native unavailable";
            return nativeCapsOk;
        }
    }

    private sealed class StubDoctorRunner(
        string dotnetVersion,
        string listSdks,
        string? cargoVersion = null,
        string? rustcVersion = null) : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        {
            if (string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                if (arguments.Count > 0 && arguments[0] == "--list-sdks")
                {
                    return Task.FromResult(new ProcessCommandResult(0, listSdks, string.Empty));
                }

                if (arguments.Count > 0 && arguments[0] == "--version")
                {
                    return Task.FromResult(new ProcessCommandResult(0, dotnetVersion, string.Empty));
                }
            }

            if (string.Equals(fileName, "cargo", StringComparison.OrdinalIgnoreCase) && cargoVersion is not null)
            {
                return Task.FromResult(new ProcessCommandResult(0, cargoVersion, string.Empty));
            }

            if (string.Equals(fileName, "rustc", StringComparison.OrdinalIgnoreCase) && rustcVersion is not null)
            {
                return Task.FromResult(new ProcessCommandResult(0, rustcVersion, string.Empty));
            }

            throw new System.ComponentModel.Win32Exception("not found");
        }
    }

    [Fact]
    public void ReviewFixes_UnifiedMacOsRid_WinExeManagedOnly_SplitTestSourceBuild_WindowsThree_LinuxCrossArch_And_Sigpipe()
    {
        string repoRoot = LocateRepoRoot();
        string nativePropsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.props");
        string nativeTargetsPath = Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.targets");
        string sourceBuildProj = Path.Combine(repoRoot, "src", "Ravia.App", "msbuild", "Ravia.Native.SourceBuild.proj");

        // P2-6 & R2-P2-5: Split, ravia-lib, and ravia-plugin test templates import Ravia.App.Native.{props,targets}
        // in RaviaRepoRoot Source mode so standalone `dotnet test` triggers coalesced Source Cargo build cleanly.
        foreach (string relTemplate in new[]
        {
            Path.Combine("Split", "RaviaStarterApp.Tests.csproj"),
            Path.Combine("..", "ravia-lib", "RaviaComponentLib.Tests", "RaviaComponentLib.Tests.csproj"),
            Path.Combine("..", "ravia-plugin", "RaviaNativePlugin.Tests", "RaviaNativePlugin.Tests.csproj"),
        })
        {
            string tplPath = Path.GetFullPath(Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", relTemplate));
            string tplText = File.ReadAllText(tplPath);
            Assert.Contains("Ravia.App.Native.props", tplText, StringComparison.Ordinal);
            Assert.Contains("Ravia.App.Native.targets", tplText, StringComparison.Ordinal);
            Assert.Contains("'$(RaviaNativeMode)' == 'Source'", tplText, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Testing.targets", tplText, StringComparison.Ordinal);
        }

        // P2-7: Unified desktop project (DeclaredDesktopHost == null) rejects incompatible RIDs when RunTarget == MacOs.
        string tempDir = CreateTempDir("ravia-m9-review-fixes");
        try
        {
            string unifiedProj = Path.Combine(tempDir, "UnifiedApp.csproj");
            File.WriteAllText(unifiedProj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
            var macEnv = new FakeDoctorEnv(isMacOs: true, Architecture.Arm64);
            Assert.True(RunProjectResolver.TryResolve(unifiedProj, RunTarget.MacOs, macEnv, tempDir, out ResolvedRunProject? unifiedMacProject, out string? resErr), resErr);
            Assert.Null(unifiedMacProject!.DeclaredDesktopHost);

            var macDevice = new SelectedRunDevice(RunTarget.MacOs, "local", "macOS", IosLaunchKind.None, false, false);
            foreach (string badRid in new[] { "win-arm64", "win-x64", "linux-x64", "osx-x64" })
            {
                Assert.True(RunOptionsParser.TryParse([unifiedProj, "-t", "macos", "--rid", badRid, "--dry-run"], out RunCommandOptions? opts, out string? parseErr), parseErr);
                bool ok = RunTargetAdapters.TryBuildPlan(
                    unifiedMacProject,
                    macDevice,
                    opts!,
                    macEnv,
                    new AlwaysFreePortProbe(),
                    out _,
                    out string? err,
                    out int rc);
                Assert.False(ok, $"Expected unified macOS run with --rid {badRid} to be rejected.");
                Assert.Equal(2, rc);
                Assert.False(string.IsNullOrWhiteSpace(err));
            }

            // P2-8: WinExe desktop applications fail closed under ManagedOnly publish with RAVIA_NATIVE_MODE.
            string winExeProj = Path.Combine(tempDir, "WinExeGuard.proj");
            File.WriteAllText(winExeProj, $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>WinExe</OutputType>
                    <RaviaNativeMode>ManagedOnly</RaviaNativeMode>
                    <IsPublishing>true</IsPublishing>
                  </PropertyGroup>
                  <Import Project="{nativePropsPath}" />
                  <Import Project="{nativeTargetsPath}" />
                </Project>
                """);
            (int rcWinExe, string outWinExe) = RunDotNet(["msbuild", winExeProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode"], tempDir);
            Assert.NotEqual(0, rcWinExe);
            Assert.Contains("RAVIA_NATIVE_MODE", outWinExe, StringComparison.Ordinal);

            (int rcWinExePub, string outWinExePub) = RunDotNet(["msbuild", winExeProj, "-nologo", "-nr:false", "-t:_ValidateRaviaManagedOnlyPublish"], tempDir);
            Assert.NotEqual(0, rcWinExePub);
            Assert.Contains("RAVIA_NATIVE_MODE", outWinExePub, StringComparison.Ordinal);

            // P2-10 & R2-P2-6: Both SourceBuild.proj and shared Ravia.App.Native.targets reject cross-architecture
            // Linux Source builds (including RaviaNativeFlavor=three which dispatches to Ravia.Three's Cargo build).
            (int rcCrossLinux, string outCrossLinux) = RunDotNet(
                ["msbuild", sourceBuildProj, "-nologo", "-nr:false", "-t:_ValidateRaviaSourceBuildTargetArch", "-p:_RaviaLinuxCrossArchUnsupported=true", "-p:RaviaTargetRid=linux-arm64"],
                tempDir);
            Assert.NotEqual(0, rcCrossLinux);
            Assert.Contains("RAVIA_NATIVE_MODE", outCrossLinux, StringComparison.Ordinal);

            string linuxThreeCrossProj = Path.Combine(tempDir, "LinuxThreeCrossArch.proj");
            string linuxOppositeRid = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-x64" : "linux-arm64";
            string matchingHostRid = OperatingSystem.IsMacOS()
                ? "osx-arm64"
                : OperatingSystem.IsLinux()
                    ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64")
                    : (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64");
            File.WriteAllText(linuxThreeCrossProj, $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <RaviaNativeMode>Source</RaviaNativeMode>
                    <RaviaNativeFlavor>three</RaviaNativeFlavor>
                    <RaviaRepoRoot>{repoRoot}</RaviaRepoRoot>
                  </PropertyGroup>
                  <Import Project="{nativePropsPath}" />
                  <Import Project="{nativeTargetsPath}" />
                </Project>
                """);

            // Positive control: matching architecture with valid RaviaRepoRoot + RaviaNativeFlavor=three passes _ValidateRaviaNativeMode.
            (int rcThreeMatch, string outThreeMatch) = RunDotNet(
                ["msbuild", linuxThreeCrossProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", $"-p:RuntimeIdentifier={matchingHostRid}"],
                tempDir);
            Assert.True(rcThreeMatch == 0, $"Expected matching-architecture Three Source validation to pass, got:\n{outThreeMatch}");

            // Negative case: on Linux exercise genuine MSBuild cross-architecture detection without forcing properties;
            // on macOS/Windows supply valid RaviaRepoRoot + explicit cross-arch trigger and verify the specific diagnostic text.
            string[] crossArchArgs = OperatingSystem.IsLinux()
                ? ["msbuild", linuxThreeCrossProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", $"-p:RuntimeIdentifier={linuxOppositeRid}"]
                : ["msbuild", linuxThreeCrossProj, "-nologo", "-nr:false", "-t:_ValidateRaviaNativeMode", "-p:RuntimeIdentifier=linux-arm64", "-p:_RaviaLinuxCrossArchSourceUnsupported=true"];
            (int rcThreeCross, string outThreeCross) = RunDotNet(crossArchArgs, tempDir);
            Assert.NotEqual(0, rcThreeCross);
            Assert.Contains("RAVIA_NATIVE_MODE", outThreeCross, StringComparison.Ordinal);
            Assert.Contains("Cross-architecture Linux Source build", outThreeCross, StringComparison.Ordinal);
            Assert.DoesNotContain("requires a local RaviaUi repository checkout", outThreeCross, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }

        // W5.1: Ravia.App.Native.targets uses one unified native/target/<profile> directory, emits Ravia.EnableSoftwareRenderer, and links -lc++ on macOS AOT.
        string nativeTargetsText = File.ReadAllText(nativeTargetsPath);
        Assert.DoesNotContain("native/target/three/", nativeTargetsText, StringComparison.Ordinal);
        Assert.DoesNotContain("native/target/no-software/", nativeTargetsText, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.EnableSoftwareRenderer\"", nativeTargetsText, StringComparison.Ordinal);
        Assert.Contains("<LinkerArg Include=\"-lc++\" />", nativeTargetsText, StringComparison.Ordinal);

        // P3-1: verify-nuget-m9-modes.sh avoids `strings ... | grep -q` SIGPIPE under set -o pipefail.
        string modesScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-m9-modes.sh"));
        Assert.DoesNotContain("strings \"${PUB_PER_OS}/SplitPerOs.MacOS\" | grep -q", modesScript, StringComparison.Ordinal);
        Assert.Contains("strings \"${PUB_PER_OS}/SplitPerOs.MacOS\" | grep -F \"RaviaDiagnosticsAgent\" >/dev/null", modesScript, StringComparison.Ordinal);
    }

    private sealed class AlwaysFreePortProbe : ILoopbackPortProbe
    {
        public bool IsPortAvailable(int port) => true;
        public int? FindAvailablePort(int startPort, int endPort) => startPort;
    }
}
