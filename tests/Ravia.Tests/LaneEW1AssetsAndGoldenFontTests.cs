using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEW1AssetsAndGoldenFontTests
{
    private const string SampleSquareSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
          <circle cx="128" cy="128" r="108" fill="#34D399" />
          <rect x="88" y="88" width="80" height="80" rx="16" fill="#FFFFFF" />
        </svg>
        """;

    private const string SampleWideSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 80" width="240" height="80">
          <rect x="8" y="8" width="224" height="64" rx="20" fill="#5EEAD4" />
        </svg>
        """;

    // ── Must-Fail #1: iOS RGB24 AppIcon, Splash.imageset, LaunchScreen.storyboard, Info.plist ──────

    [Fact]
    public async Task AssetsCommand_GeneratesValidIosAppIconRgb24SplashImagesetAndStoryboard()
    {
        string tempDir = CreateTempDir("ios");
        try
        {
            string svgPath = Path.Combine(tempDir, "brand.svg");
            File.WriteAllText(svgPath, SampleSquareSvg);

            string iosDir = Path.Combine(tempDir, "out", "Platforms", "iOS");
            Directory.CreateDirectory(iosDir);
            string plistPath = Path.Combine(iosDir, "Info.plist");
            File.WriteAllText(plistPath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>CFBundleDisplayName</key>
                  <string>DemoIos</string>
                  <key>UILaunchStoryboardName</key>
                  <string>OldDanglingScreen</string>
                </dict>
                </plist>
                """);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "assets", "generate",
                    "--icon", svgPath,
                    "--background", "#123456",
                    "--splash-background", "#0A0D12",
                    "--targets", "ios",
                    "--out", Path.Combine(tempDir, "out"),
                ],
                stdout,
                stderr);

            Assert.Equal(0, exitCode);
            Assert.Empty(stderr.ToString());

            string appIconPath = Path.Combine(iosDir, "Assets.xcassets", "AppIcon.appiconset", "AppIcon-1024.png");
            Assert.True(File.Exists(appIconPath));
            byte[] appIconBytes = File.ReadAllBytes(appIconPath);
            Assert.True(IcnsWriter.TryInspectPngHeader(
                appIconBytes,
                out int w,
                out int h,
                out byte bitDepth,
                out byte colorType,
                out bool hasTrns,
                out string? hdrErr), hdrErr);
            Assert.Equal(1024, w);
            Assert.Equal(1024, h);
            Assert.Equal(8, bitDepth);
            Assert.Equal(2, colorType); // 24-bit Truecolor RGB (no alpha channel)
            Assert.False(hasTrns);

            RgbaImage decodedIcon = PngCodec.Decode(appIconBytes);
            (byte cr, byte cg, byte cb, byte ca) = ReadPixel(decodedIcon, 2, 2);
            Assert.Equal(255, ca);
            Assert.InRange(cr, 0x10, 0x14);
            Assert.InRange(cg, 0x32, 0x36);
            Assert.InRange(cb, 0x54, 0x58);

            (byte mr, byte mg, byte mb, _) = ReadPixel(decodedIcon, 512, 512);
            Assert.True(mr > 230 && mg > 230 && mb > 230, "Center of icon should render white inner SVG glyph.");

            // Splash.imageset: 200 (1x), 400 (2x), 600 (3x) RGBA8 with transparent corners
            (string Name, int Size)[] splashSpecs = [("splash.png", 200), ("splash@2x.png", 400), ("splash@3x.png", 600)];
            foreach ((string fileName, int expectedSize) in splashSpecs)
            {
                string spPath = Path.Combine(iosDir, "Assets.xcassets", "Splash.imageset", fileName);
                Assert.True(File.Exists(spPath));
                byte[] spBytes = File.ReadAllBytes(spPath);
                Assert.True(IcnsWriter.TryInspectPngHeader(spBytes, out int sw, out int sh, out _, out byte sct, out _, out _));
                Assert.Equal(expectedSize, sw);
                Assert.Equal(expectedSize, sh);
                Assert.Equal(6, sct);
                RgbaImage spImg = PngCodec.Decode(spBytes);
                Assert.Equal(0, ReadPixel(spImg, 0, 0).A);
                Assert.Equal(255, ReadPixel(spImg, expectedSize / 2, expectedSize / 2).A);
            }

            string splashContentsJsonPath = Path.Combine(iosDir, "Assets.xcassets", "Splash.imageset", "Contents.json");
            Assert.True(File.Exists(splashContentsJsonPath));
            using (JsonDocument splashJsonDoc = JsonDocument.Parse(File.ReadAllText(splashContentsJsonPath)))
            {
                string rawSplashJson = splashJsonDoc.RootElement.GetRawText();
                Assert.Contains("splash.png", rawSplashJson, StringComparison.Ordinal);
                Assert.Contains("splash@2x.png", rawSplashJson, StringComparison.Ordinal);
                Assert.Contains("splash@3x.png", rawSplashJson, StringComparison.Ordinal);
            }

            // LaunchScreen.storyboard XML & Info.plist keys (verifying mixed update of existing stale key + insertion of missing key)
            string storyboardPath = Path.Combine(iosDir, "Resources", "LaunchScreen.storyboard");
            Assert.True(File.Exists(storyboardPath));
            XDocument storyboard = XDocument.Load(storyboardPath);
            Assert.Contains(
                storyboard.Descendants("imageView"),
                el => string.Equals((string?)el.Attribute("image"), "Splash", StringComparison.Ordinal));
            XElement bgColor = Assert.Single(
                storyboard.Descendants("color"),
                el => string.Equals((string?)el.Attribute("key"), "backgroundColor", StringComparison.Ordinal));
            Assert.Equal("0.039216", (string?)bgColor.Attribute("red"));
            Assert.Equal("0.050980", (string?)bgColor.Attribute("green"));
            Assert.Equal("0.070588", (string?)bgColor.Attribute("blue"));

            string updatedPlist = File.ReadAllText(plistPath);
            Assert.DoesNotContain("OldDanglingScreen", updatedPlist, StringComparison.Ordinal);
            Assert.Contains("XSAppIconAssets", updatedPlist, StringComparison.Ordinal);
            Assert.Contains("Assets.xcassets/AppIcon.appiconset", updatedPlist, StringComparison.Ordinal);
            Assert.Contains("UILaunchStoryboardName", updatedPlist, StringComparison.Ordinal);
            Assert.Contains("<string>LaunchScreen</string>", updatedPlist, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    // ── Must-Fail #2: Android adaptive icons, API 31 & legacy splash, idempotent manifest patch ────

    [Fact]
    public async Task AssetsCommand_GeneratesAndroidAdaptiveIconsApi31SplashAndPatchesManifestIdempotently()
    {
        string tempDir = CreateTempDir("android");
        try
        {
            string svgPath = Path.Combine(tempDir, "icon.svg");
            File.WriteAllText(svgPath, SampleSquareSvg);

            string outDir = Path.Combine(tempDir, "out");
            string androidDir = Path.Combine(outDir, "Platforms", "Android");
            Directory.CreateDirectory(androidDir);
            string manifestPath = Path.Combine(androidDir, "AndroidManifest.xml");
            File.WriteAllText(manifestPath, """
                <?xml version="1.0" encoding="utf-8"?>
                <manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.example.demo">
                  <application android:label="Demo" />
                </manifest>
                """);

            for (int run = 0; run < 2; run++)
            {
                var stdout = new StringWriter();
                var stderr = new StringWriter();
                int rc = await RaviaCliApp.RunAsync(
                    [
                        "assets",
                        "--icon", svgPath,
                        "--background", "#0A0D12",
                        "--targets", "android",
                        "--out", outDir,
                    ],
                    stdout,
                    stderr);
                Assert.Equal(0, rc);
                Assert.Empty(stderr.ToString());
            }

            (string Density, int Legacy, int AdaptiveFg, int Splash)[] expected =
            [
                ("mdpi", 48, 108, 288),
                ("hdpi", 72, 162, 432),
                ("xhdpi", 96, 216, 576),
                ("xxhdpi", 144, 324, 864),
                ("xxxhdpi", 192, 432, 1152),
            ];

            string resDir = Path.Combine(androidDir, "Resources");
            foreach ((string density, int legacyPx, int fgPx, int splashPx) in expected)
            {
                RgbaImage legacy = PngCodec.Decode(File.ReadAllBytes(Path.Combine(resDir, "mipmap-" + density, "ic_launcher.png")));
                Assert.Equal(legacyPx, legacy.Width);
                Assert.Equal(legacyPx, legacy.Height);

                RgbaImage round = PngCodec.Decode(File.ReadAllBytes(Path.Combine(resDir, "mipmap-" + density, "ic_launcher_round.png")));
                Assert.Equal(legacyPx, round.Width);
                Assert.Equal(0, ReadPixel(round, 0, 0).A);
                Assert.Equal(255, ReadPixel(round, legacyPx / 2, legacyPx / 2).A);

                RgbaImage fg = PngCodec.Decode(File.ReadAllBytes(Path.Combine(resDir, "mipmap-" + density, "ic_launcher_foreground.png")));
                Assert.Equal(fgPx, fg.Width);
                Assert.Equal(fgPx, fg.Height);
                // Outer 18/108dp parallax margin must remain transparent.
                Assert.Equal(0, ReadPixel(fg, 2, fgPx / 2).A);
                Assert.Equal(0, ReadPixel(fg, fgPx - 3, fgPx / 2).A);
                Assert.Equal(255, ReadPixel(fg, fgPx / 2, fgPx / 2).A);

                RgbaImage splash = PngCodec.Decode(File.ReadAllBytes(Path.Combine(resDir, "drawable-" + density, "ravia_splash_icon.png")));
                Assert.Equal(splashPx, splash.Width);
                Assert.Equal(splashPx, splash.Height);
                Assert.Equal(0, ReadPixel(splash, 4, 4).A);
                Assert.Equal(255, ReadPixel(splash, splashPx / 2, splashPx / 2).A);
            }

            string baseStyles = File.ReadAllText(Path.Combine(resDir, "values", "styles.xml"));
            Assert.DoesNotContain("AppCompat", baseStyles, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("@android:style/Theme.DeviceDefault.NoActionBar", baseStyles, StringComparison.Ordinal);
            Assert.Contains("@drawable/ravia_splash_legacy", baseStyles, StringComparison.Ordinal);

            string v31Styles = File.ReadAllText(Path.Combine(resDir, "values-v31", "styles.xml"));
            Assert.DoesNotContain("AppCompat", v31Styles, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@drawable/ravia_splash_legacy", v31Styles, StringComparison.Ordinal);
            Assert.Contains("<item name=\"android:windowBackground\">@color/ravia_splash_background</item>", v31Styles, StringComparison.Ordinal);
            Assert.Contains("android:windowSplashScreenBackground", v31Styles, StringComparison.Ordinal);
            Assert.Contains("android:windowSplashScreenAnimatedIcon", v31Styles, StringComparison.Ordinal);

            XDocument manifest = XDocument.Load(manifestPath);
            XNamespace androidNs = "http://schemas.android.com/apk/res/android";
            XElement appEl = Assert.Single(manifest.Root!.Elements("application"));
            Assert.Equal("@mipmap/ic_launcher", (string?)appEl.Attribute(androidNs + "icon"));
            Assert.Equal("@mipmap/ic_launcher_round", (string?)appEl.Attribute(androidNs + "roundIcon"));
            Assert.Equal("@style/Theme.Ravia.Splash", (string?)appEl.Attribute(androidNs + "theme"));
            _ = Assert.Single(appEl.Attributes(androidNs + "icon"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    // ── Must-Fail #3: Pure-C# macOS .icns chunk packer, verifier, and Apple HIG squircle ───────────

    [Fact]
    public async Task IcnsWriter_AndAssetsCommand_PackValidCrossPlatformMacOsIcnsAndIconset()
    {
        string tempDir = CreateTempDir("macos");
        try
        {
            string svgPath = Path.Combine(tempDir, "wide.svg");
            File.WriteAllText(svgPath, SampleWideSvg);

            string outDir = Path.Combine(tempDir, "out");
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            int rc = await RaviaCliApp.RunAsync(
                [
                    "assets", "generate",
                    "--icon", svgPath,
                    "--background", "#0A0D12",
                    "--targets", "macos",
                    "--layout", "desktop",
                    "--emit-iconset",
                    "--out", outDir,
                ],
                stdout,
                stderr);

            Assert.Equal(0, rc);
            Assert.Empty(stderr.ToString());

            string icnsPath = Path.Combine(outDir, "AppIcon.icns");
            Assert.True(File.Exists(icnsPath));
            byte[] icnsBytes = File.ReadAllBytes(icnsPath);
            Assert.True(IcnsWriter.ValidateStandardMacOsIcns(icnsBytes, out string? icnsErr), icnsErr);
            Assert.True(IcnsWriter.TryInspectIcns(
                icnsBytes,
                out Dictionary<string, (int Width, int Height, byte ColorType)> chunks,
                out _));
            Assert.Equal(10, chunks.Count);

            string iconsetDir = Path.Combine(outDir, "AppIcon.iconset");
            Assert.True(Directory.Exists(iconsetDir));
            foreach (IcnsChunkSpec spec in IcnsWriter.StandardChunks)
            {
                string pngPath = Path.Combine(iconsetDir, spec.IconsetFileName);
                Assert.True(File.Exists(pngPath));
                RgbaImage img = PngCodec.Decode(File.ReadAllBytes(pngPath));
                Assert.Equal(spec.PixelSize, img.Width);
                Assert.Equal(spec.PixelSize, img.Height);
            }

            // Verify 1024x1024 Apple HIG 824/1024 squircle leaves outer margin transparent and preserves wide aspect ratio.
            RgbaImage icon1024 = PngCodec.Decode(File.ReadAllBytes(Path.Combine(iconsetDir, "icon_512x512@2x.png")));
            Assert.Equal(0, ReadPixel(icon1024, 0, 0).A);
            Assert.Equal(0, ReadPixel(icon1024, 1023, 0).A);
            Assert.Equal(0, ReadPixel(icon1024, 0, 1023).A);
            Assert.Equal(0, ReadPixel(icon1024, 1023, 1023).A);
            Assert.Equal(0, ReadPixel(icon1024, 50, 512).A); // Outside 824/1024 squircle margin (100px per side)
            Assert.Equal(255, ReadPixel(icon1024, 512, 512).A); // Center inside wide bar
            // Above the wide 3:1 bar (y=240 inside the 100..924 plate) should show the dark #0A0D12 plate, not stretched teal!
            (byte plateR, byte plateG, byte plateB, byte plateA) = ReadPixel(icon1024, 512, 240);
            Assert.Equal(255, plateA);
            Assert.True(plateR < 30 && plateG < 30 && plateB < 35, "Wide SVG must be aspect-fitted (Contain), not stretched vertically.");

            // Corruption detection on IcnsWriter
            byte[] corrupted = (byte[])icnsBytes.Clone();
            corrupted[0] = (byte)'X';
            Assert.False(IcnsWriter.ValidateStandardMacOsIcns(corrupted, out _));

            byte[] badLen = (byte[])icnsBytes.Clone();
            badLen[7] ^= 0xFF;
            Assert.False(IcnsWriter.ValidateStandardMacOsIcns(badLen, out _));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    // ── Must-Fail #4: .csproj/.slnx metadata parsing, --split, M3a, and CPU-only --check gate ─────

    [Fact]
    public async Task AssetsCommand_DiscoversCsprojMetadataSupportsSplitAndM3aAndCheckGateDetectsDrift()
    {
        string tempDir = CreateTempDir("metadata");
        try
        {
            // 1. Child-element metadata in single-project .csproj
            string singleDir = Path.Combine(tempDir, "SingleApp");
            Directory.CreateDirectory(Path.Combine(singleDir, "Assets"));
            Directory.CreateDirectory(Path.Combine(singleDir, "Platforms"));
            File.WriteAllText(Path.Combine(singleDir, "Assets", "brand.svg"), SampleSquareSvg);
            string singleCsproj = Path.Combine(singleDir, "SingleApp.csproj");
            File.WriteAllText(singleCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon>
                      <Include>Assets/brand.svg</Include>
                      <Background>#1A2B3C</Background>
                      <Padding>0.10</Padding>
                    </RaviaIcon>
                    <RaviaSplashScreen>
                      <Include>Assets/brand.svg</Include>
                      <Background>#0A0D12</Background>
                      <Scale>0.60</Scale>
                    </RaviaSplashScreen>
                  </ItemGroup>
                </Project>
                """);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "--project", singleCsproj, "--json"], stdout, stderr));
            using (JsonDocument genDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.True(genDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal("#1A2B3C", genDoc.RootElement.GetProperty("iconBackgroundHex").GetString());
            }

            // Prove --check never invokes GPU rasterizer (0 GPU calls)
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int checkOk = await AssetsCommand.RunAsync(
                ["--check", "--project", singleCsproj, "--json"],
                stdout,
                stderr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("GPU rasterizer must NEVER run during --check."));
            Assert.Equal(0, checkOk);

            // Corrupt iOS AppIcon-1024.png with an RGBA8 PNG (alpha channel) and assert --check catches it (exit 1 + JSON failures)
            string singleIosIcon = Path.Combine(singleDir, "Platforms", "iOS", "Assets.xcassets", "AppIcon.appiconset", "AppIcon-1024.png");
            RgbaImage illegalRgbaIcon = new(1024, 1024, new byte[1024 * 1024 * 4]);
            File.WriteAllBytes(singleIosIcon, PngCodec.EncodeRgba8(illegalRgbaIcon));

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int checkDrift = await AssetsCommand.RunAsync(
                ["--check", "--project", singleCsproj, "--json"],
                stdout,
                stderr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("GPU rasterizer must NEVER run during --check."));
            Assert.Equal(1, checkDrift);
            using (JsonDocument failDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(failDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Contains("colorType=2", failDoc.RootElement.GetProperty("failures").GetRawText(), StringComparison.Ordinal);
            }

            // Human-mode --check (without --json) must also exit 1 and emit failure diagnostic to stderr.
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int checkDriftHuman = await AssetsCommand.RunAsync(
                ["--check", "--project", singleCsproj],
                stdout,
                stderr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("GPU rasterizer must NEVER run during --check."));
            Assert.Equal(1, checkDriftHuman);
            Assert.Contains("colorType=2", stderr.ToString(), StringComparison.Ordinal);

            // --json on missing SVG source must still write valid JSON with success=false to stdout.
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int missingSvgJsonCode = await RaviaCliApp.RunAsync(
                ["assets", "--icon", Path.Combine(tempDir, "does-not-exist.svg"), "--out", Path.Combine(tempDir, "missing-out"), "--json"],
                stdout,
                stderr);
            Assert.Equal(1, missingSvgJsonCode);
            using (JsonDocument errJsonDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(errJsonDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.True(errJsonDoc.RootElement.GetProperty("failures").GetArrayLength() >= 1);
            }

            // 2. --split .slnx discovery
            string splitRoot = Path.Combine(tempDir, "SplitWorkspace");
            Directory.CreateDirectory(Path.Combine(splitRoot, "Demo.Shared", "Assets"));
            Directory.CreateDirectory(Path.Combine(splitRoot, "Demo.Desktop"));
            Directory.CreateDirectory(Path.Combine(splitRoot, "Demo.iOS"));
            Directory.CreateDirectory(Path.Combine(splitRoot, "Demo.Android"));
            File.WriteAllText(Path.Combine(splitRoot, "Demo.Shared", "Assets", "app-icon.svg"), SampleSquareSvg);
            File.WriteAllText(Path.Combine(splitRoot, "Demo.Shared", "Demo.Shared.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>Library</RaviaAppRole>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(splitRoot, "Demo.Desktop", "Demo.Desktop.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework><RaviaSingleProject>false</RaviaSingleProject></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(splitRoot, "Demo.iOS", "Demo.iOS.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0-ios</TargetFramework><RaviaSingleProject>false</RaviaSingleProject></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(splitRoot, "Demo.Android", "Demo.Android.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0-android</TargetFramework><RaviaSingleProject>false</RaviaSingleProject></PropertyGroup>
                </Project>
                """);
            string slnxPath = Path.Combine(splitRoot, "Demo.slnx");
            File.WriteAllText(slnxPath, """
                <Solution>
                  <Project Path="Demo.Shared/Demo.Shared.csproj" />
                  <Project Path="Demo.Desktop/Demo.Desktop.csproj" />
                  <Project Path="Demo.iOS/Demo.iOS.csproj" />
                  <Project Path="Demo.Android/Demo.Android.csproj" />
                </Solution>
                """);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "generate", "--project", slnxPath], stdout, stderr));
            Assert.True(File.Exists(Path.Combine(splitRoot, "Demo.Desktop", "AppIcon.icns")));
            Assert.True(File.Exists(Path.Combine(splitRoot, "Demo.iOS", "Resources", "LaunchScreen.storyboard")));
            Assert.True(File.Exists(Path.Combine(splitRoot, "Demo.Android", "Resources", "values-v31", "styles.xml")));
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "check", "--project", slnxPath], stdout, stderr));

            // 3. Reject unresolved $(...) MSBuild tokens & boundary traversal (exit code 2)
            string tokenCsproj = Path.Combine(tempDir, "BadToken.csproj");
            File.WriteAllText(tokenCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <RaviaIcon Include="$(MyIconDir)/icon.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", tokenCsproj], stdout, stderr));
            Assert.Contains("$(", stderr.ToString(), StringComparison.Ordinal);

            string traversalDir = Path.Combine(tempDir, "Nested", "SubProj");
            Directory.CreateDirectory(traversalDir);
            string traversalCsproj = Path.Combine(traversalDir, "Escape.csproj");
            File.WriteAllText(traversalCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <RaviaIcon Include="../../../outside.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", traversalCsproj], stdout, stderr));
            Assert.Contains("boundary", stderr.ToString(), StringComparison.OrdinalIgnoreCase);

            // 4. Single-project '../sibling.svg' (in parentDir outside projDir) must be rejected (BoundaryRootDir == projDir)
            File.WriteAllText(Path.Combine(tempDir, "sibling.svg"), SampleSquareSvg);
            string singleBoundaryDir = Path.Combine(tempDir, "SingleBoundaryApp");
            Directory.CreateDirectory(singleBoundaryDir);
            string singleBoundaryCsproj = Path.Combine(singleBoundaryDir, "SingleBoundaryApp.csproj");
            File.WriteAllText(singleBoundaryCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="../sibling.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", singleBoundaryCsproj, "--json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            using (JsonDocument singleBoundaryDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(singleBoundaryDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Contains("boundary", singleBoundaryDoc.RootElement.GetProperty("failures").GetRawText(), StringComparison.OrdinalIgnoreCase);
            }

            // 5. .slnx referencing '<Project Path="../Outside/Escape.csproj" />' outside slnDir must fail with exit code 2 (honoring --json)
            string slnEscapeDir = Path.Combine(tempDir, "EscapeSolution");
            Directory.CreateDirectory(slnEscapeDir);
            string escapeSlnx = Path.Combine(slnEscapeDir, "Escape.slnx");
            File.WriteAllText(escapeSlnx, """
                <Solution>
                  <Project Path="../Outside/Escape.csproj" />
                </Solution>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", escapeSlnx, "--json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            using (JsonDocument slnEscapeDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(slnEscapeDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Contains("boundary", slnEscapeDoc.RootElement.GetProperty("failures").GetRawText(), StringComparison.OrdinalIgnoreCase);
            }

            // 6. Missing option value with --json ('ravia assets --json --project' and 'ravia assets --project --json') must emit valid JSON on stdout with empty stderr
            foreach (string[] missingOptArgs in new[] { new[] { "assets", "--json", "--project" }, new[] { "assets", "--project", "--json" } })
            {
                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                Assert.Equal(2, await RaviaCliApp.RunAsync(missingOptArgs, stdout, stderr));
                Assert.Empty(stderr.ToString());
                using JsonDocument missingOptDoc = JsonDocument.Parse(stdout.ToString());
                Assert.False(missingOptDoc.RootElement.GetProperty("success").GetBoolean());
                JsonElement firstFailure = missingOptDoc.RootElement.GetProperty("failures")[0];
                Assert.Equal("cli", firstFailure.GetProperty("target").GetString());
                Assert.Equal("--project", firstFailure.GetProperty("relativePath").GetString());
                Assert.Contains("Option '--project' requires a value.", firstFailure.GetProperty("reason").GetString(), StringComparison.Ordinal);
            }

            // 6b. Explicit CLI --icon outside projDir is allowed even when <RaviaSplashScreen> comes from .csproj metadata
            string externalCliIcon = Path.Combine(tempDir, "sibling.svg");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int cliOverrideExit = await RaviaCliApp.RunAsync(
                ["assets", "generate", "--project", singleCsproj, "--icon", externalCliIcon, "--targets", "macos", "--json"],
                stdout,
                stderr);
            Assert.Equal(0, cliOverrideExit);
            Assert.Empty(stderr.ToString());

            // 7. Split workspace preserves earlier project's ParseError even when a subsequent project has valid <RaviaIcon>
            string badSplitDir = Path.Combine(tempDir, "BadSplitWorkspace");
            Directory.CreateDirectory(Path.Combine(badSplitDir, "Bad.Shared"));
            Directory.CreateDirectory(Path.Combine(badSplitDir, "Bad.Desktop", "Assets"));
            File.WriteAllText(Path.Combine(badSplitDir, "Bad.Desktop", "Assets", "app-icon.svg"), SampleSquareSvg);
            File.WriteAllText(Path.Combine(badSplitDir, "Bad.Shared", "Bad.Shared.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework><RaviaAppRole>Library</RaviaAppRole></PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="$(UnresolvedProp)/app-icon.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(badSplitDir, "Bad.Desktop", "Bad.Desktop.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework><RaviaSingleProject>false</RaviaSingleProject></PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            string badSplitSlnx = Path.Combine(badSplitDir, "BadSplit.slnx");
            File.WriteAllText(badSplitSlnx, """
                <Solution>
                  <Project Path="Bad.Shared/Bad.Shared.csproj" />
                  <Project Path="Bad.Desktop/Bad.Desktop.csproj" />
                </Solution>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", badSplitSlnx], stdout, stderr));
            Assert.Contains("$(", stderr.ToString(), StringComparison.Ordinal);

            // 8. Info.plist XML validation in --check rejects wrong <string> values (even with matching XML comments) and malformed XML
            string plistCheckDir = Path.Combine(splitRoot, "Demo.iOS");
            string splitIosPlist = Path.Combine(plistCheckDir, "Info.plist");
            File.WriteAllText(splitIosPlist, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <!-- XSAppIconAssets Assets.xcassets/AppIcon.appiconset UILaunchStoryboardName LaunchScreen -->
                  <key>XSAppIconAssets</key>
                  <string>Assets.xcassets/WrongCatalog.appiconset</string>
                  <key>UILaunchStoryboardName</key>
                  <string>LaunchScreen</string>
                </dict>
                </plist>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int wrongPlistExit = await AssetsCommand.RunAsync(
                ["--check", "--project", slnxPath, "--json"],
                stdout,
                stderr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("GPU rasterizer must NEVER run during --check."));
            Assert.Equal(1, wrongPlistExit);
            using (JsonDocument wrongPlistDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(wrongPlistDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Contains("XSAppIconAssets", wrongPlistDoc.RootElement.GetProperty("failures").GetRawText(), StringComparison.Ordinal);
            }

            File.WriteAllText(splitIosPlist, "<plist><dict><key>BrokenUnclosed");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int malformedPlistExit = await AssetsCommand.RunAsync(
                ["--check", "--project", slnxPath, "--json"],
                stdout,
                stderr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("GPU rasterizer must NEVER run during --check."));
            Assert.Equal(1, malformedPlistExit);
            using (JsonDocument malformedPlistDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(malformedPlistDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.Contains("Malformed Info.plist XML", malformedPlistDoc.RootElement.GetProperty("failures").GetRawText(), StringComparison.Ordinal);
            }

            // 9. Safe DTD prohibition rejects DTD declarations inside .csproj
            string dtdCsproj = Path.Combine(tempDir, "DtdProhibited.csproj");
            File.WriteAllText(dtdCsproj, """
                <?xml version="1.0" encoding="utf-8"?>
                <!DOCTYPE Project [ <!ENTITY foo "bar"> ]>
                <Project Sdk="Microsoft.NET.Sdk" />
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", dtdCsproj], stdout, stderr));
            Assert.Contains("DTD", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    // ── Must-Fail #5: Pre-generated Ravia.Templates & Ravia.Samples.M3a verification ──────────────

    [Fact]
    public async Task RaviaAppTemplate_AndM3aSample_ShipValidPreGeneratedAssetsWithoutMauiOrAppCompat()
    {
        string repoRoot = LocateRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string starterDir = Path.Combine(templateRoot, "RaviaStarterApp");
        string starterCsproj = Path.Combine(starterDir, "RaviaStarterApp.csproj");
        string m3aCsproj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "Ravia.Samples.M3a.csproj");

        var stdout = new StringWriter();
        var stderr = new StringWriter();

        // Default single-project RaviaStarterApp is zero-Platforms: --check must strictly fail with actionable guidance before generate.
        Assert.False(Directory.Exists(Path.Combine(starterDir, "Platforms")));
        int zeroPlatformsCheck = await AssetsCommand.RunAsync(
            ["--check", "--project", starterCsproj],
            stdout,
            stderr,
            CancellationToken.None,
            rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
        Assert.Equal(1, zeroPlatformsCheck);
        Assert.Contains("run 'ravia assets generate'", stderr.ToString() + stdout.ToString(), StringComparison.OrdinalIgnoreCase);

        // Zero-Platforms RaviaStarterApp generate -> --check round-trip using a CPU mock ISvgAssetRasterizer.
        string tempRoundTrip = Path.Combine(Path.GetTempPath(), "ravia_ew1_cng_rt_" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectoryRecursive(starterDir, tempRoundTrip);
            string tempStarterCsproj = Path.Combine(tempRoundTrip, "RaviaStarterApp.csproj");
            var genOut = new StringWriter();
            var genErr = new StringWriter();
            int genExit = await AssetsCommand.RunAsync(
                ["generate", "--project", tempStarterCsproj],
                genOut,
                genErr,
                CancellationToken.None,
                rasterizerFactory: static () => new CpuStubSvgAssetRasterizer());
            Assert.True(genExit == 0, genErr.ToString());

            var rtOut = new StringWriter();
            var rtErr = new StringWriter();
            int rtCheck = await AssetsCommand.RunAsync(
                ["--check", "--project", tempStarterCsproj],
                rtOut,
                rtErr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
            Assert.True(rtCheck == 0, rtErr.ToString());

            // Split/ pre-generated workspace passes CPU-only --check with 0 GPU invocations.
            string tempSplit = Path.Combine(tempRoundTrip, "split-ws");
            Directory.CreateDirectory(tempSplit);
            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.Split.slnx"),
                Path.Combine(tempSplit, "RaviaStarterApp.slnx"));
            CopyDirectoryRecursive(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared"), Path.Combine(tempSplit, "RaviaStarterApp.Shared"));
            CopyDirectoryRecursive(Path.Combine(starterDir, "Assets"), Path.Combine(tempSplit, "RaviaStarterApp.Shared", "Assets"));
            CopyDirectoryRecursive(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop"), Path.Combine(tempSplit, "RaviaStarterApp.Desktop"));
            CopyDirectoryRecursive(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS"), Path.Combine(tempSplit, "RaviaStarterApp.iOS"));
            CopyDirectoryRecursive(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android"), Path.Combine(tempSplit, "RaviaStarterApp.Android"));

            var splitOut = new StringWriter();
            var splitErr = new StringWriter();
            int splitCheck = await AssetsCommand.RunAsync(
                ["--check", "--project", Path.Combine(tempSplit, "RaviaStarterApp.slnx")],
                splitOut,
                splitErr,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
            Assert.True(splitCheck == 0, splitErr.ToString());
        }
        finally
        {
            if (Directory.Exists(tempRoundTrip))
            {
                Directory.Delete(tempRoundTrip, recursive: true);
            }
        }

        stdout.GetStringBuilder().Clear();
        stderr.GetStringBuilder().Clear();
        int m3aCheck = await AssetsCommand.RunAsync(
            ["--check", "--project", m3aCsproj],
            stdout,
            stderr,
            CancellationToken.None,
            rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
        Assert.True(m3aCheck == 0, stderr.ToString());

        // Centralized bare net11.0-ios Remove + Include & XSAppIconAssets contract live in Ravia.App.targets.
        string appTargetsXml = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("<ImageAsset Remove=\"Platforms/iOS/Assets.xcassets/**/*\"", appTargetsXml, StringComparison.Ordinal);
        Assert.Contains("<ImageAsset Include=\"Platforms/iOS/Assets.xcassets/**/*\"", appTargetsXml, StringComparison.Ordinal);
        Assert.Contains("Platforms/iOS/Assets.xcassets/**/.DS_Store", appTargetsXml, StringComparison.Ordinal);
        Assert.Contains("[MSBuild]::GetTargetPlatformIdentifier", appTargetsXml, StringComparison.Ordinal);
        Assert.DoesNotContain("<ImageAsset Update=\"Platforms/iOS/Assets.xcassets/**/*\"", appTargetsXml, StringComparison.Ordinal);
        Assert.Contains("LogicalName=\"Assets.xcassets/%(RecursiveDir)%(Filename)%(Extension)\"", appTargetsXml, StringComparison.Ordinal);
        Assert.Contains("LogicalName=\"Resources/LaunchScreen.storyboard\"", appTargetsXml, StringComparison.Ordinal);

        string starterCsprojXml = File.ReadAllText(starterCsproj);
        Assert.DoesNotContain("Microsoft.Maui.Controls", starterCsprojXml, StringComparison.OrdinalIgnoreCase);

        string splitPlist = File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "Info.plist"));
        Assert.Contains("XSAppIconAssets", splitPlist, StringComparison.Ordinal);

        string templateJson = File.ReadAllText(Path.Combine(templateRoot, ".template.config", "template.json"));
        Assert.Contains("\"copyOnly\"", templateJson, StringComparison.Ordinal);
        Assert.Contains("\"**/*.png\"", templateJson, StringComparison.Ordinal);
        Assert.Contains("\"**/*.icns\"", templateJson, StringComparison.Ordinal);

        foreach (string file in Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(file);
            if (ext is ".csproj" or ".xml" or ".plist" or ".storyboard" or ".cs" or ".ravia")
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("Microsoft.Maui.Controls", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("AppCompat", content, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            string name = Path.GetFileName(dir);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectoryRecursive(dir, Path.Combine(destDir, name));
        }
    }

    private sealed class CpuStubSvgAssetRasterizer : ISvgAssetRasterizer
    {
        public byte[] RenderPng(
            ReadOnlySpan<byte> svgUtf8Bytes,
            int canvasSizePx,
            int artworkBoxPx,
            AssetCompositionKind composition,
            byte bgR,
            byte bgG,
            byte bgB)
        {
            byte[] rgba = new byte[canvasSizePx * canvasSizePx * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = bgR;
                rgba[i + 1] = bgG;
                rgba[i + 2] = bgB;
                rgba[i + 3] = 255;
            }

            return IcnsWriter.EncodeOpaqueRgb24Png(new RgbaImage(canvasSizePx, canvasSizePx, rgba), bgR, bgG, bgB);
        }

        public void Dispose() { }
    }

    // ── Must-Fail #6: Deterministic RaviaGoldenFont (400 vs 700, multiline \n, custom/0xFFFF, opt-out)

    [Fact]
    public async Task RaviaGoldenFont_RendersDeterministicProportionalRegularAndBoldMetricsMultilineAndOptOut()
    {
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();
        Assert.NotEqual(RaviaFontRegistry.InheritFamilyId, goldenId);
        Assert.NotEqual(RaviaFontRegistry.DefaultSansFamilyId, goldenId);

        // Register an explicit custom test font (same bytes under a separate family name) to verify explicit FontFamilyId preservation.
        using Stream? regStream = typeof(RaviaGoldenFont).Assembly.GetManifestResourceStream(RaviaGoldenFont.RegularResourceName);
        Assert.NotNull(regStream);
        byte[] fontBytes;
        using (var ms = new MemoryStream())
        {
            regStream.CopyTo(ms);
            fontBytes = ms.ToArray();
        }

        Assert.True(RaviaFontRegistry.RegisterBytes("CustomExplicitTestFamily", fontBytes));
        ushort explicitCustomId = RaviaFontRegistry.TryGetId("CustomExplicitTestFamily");
        Assert.NotEqual(goldenId, explicitCustomId);

        // Verify proportional ("iiii" < "WWWW") and distinct Regular 400 vs Bold 700 advance widths.
        using var probeHost = RaviaTestHost.Create(new TypographyProbeComponent(explicitCustomId));
        probeHost.AssertNoVisualIssues();

        UiTreeSnapshot tree = probeHost.GetTree();
        UiTreeNode narrowNode = FindByTestId(tree, "probe-narrow");
        UiTreeNode wideNode = FindByTestId(tree, "probe-wide");
        UiTreeNode regNode = FindByTestId(tree, "probe-reg");
        UiTreeNode boldNode = FindByTestId(tree, "probe-bold");
        Assert.True(narrowNode.Bounds.Width < wideNode.Bounds.Width, $"Expected proportional 'iiii' ({narrowNode.Bounds.Width}) < 'WWWW' ({wideNode.Bounds.Width}).");
        Assert.True(regNode.Bounds.Width < boldNode.Bounds.Width, $"Expected Regular 400 ({regNode.Bounds.Width}) < Bold 700 ({boldNode.Bounds.Width}).");

        // Verify NodeExt FontFamilyId assignment: default -> goldenId, explicit custom -> explicitCustomId, 0xFFFF -> 0xFFFF.
        Assert.True(probeHost.Arena.TryGetNodeExt(regNode.NodeIndex, out NodeExt regExt));
        Assert.Equal(goldenId, regExt.FontFamilyId);

        UiTreeNode customNode = FindByTestId(tree, "probe-custom");
        Assert.True(probeHost.Arena.TryGetNodeExt(customNode.NodeIndex, out NodeExt customExt));
        Assert.Equal(explicitCustomId, customExt.FontFamilyId);

        UiTreeNode sysNode = FindByTestId(tree, "probe-system");
        Assert.True(probeHost.Arena.TryGetNodeExt(sysNode.NodeIndex, out NodeExt sysExt));
        Assert.Equal(RaviaFontRegistry.DefaultSansFamilyId, sysExt.FontFamilyId);

        // Verify <RichText> receives RaviaGoldenSans base FontFamilyId via TestFontOverrideScene
        UiTreeNode richNode = FindByTestId(tree, "probe-rich");
        Assert.Equal(ElementKind.RichText, richNode.Kind);
        Assert.True(probeHost.Arena.TryGetNodeExt(richNode.NodeIndex, out NodeExt richExt));
        Assert.Equal(goldenId, richExt.FontFamilyId);

        // Verify <TextInput isPassword: true> renders masked U+00B7 ('·') inner text node with RaviaGoldenSans and exercises host-wired _textMetrics
        UiTreeNode pwdInputNode = FindByTestId(tree, "probe-password");
        UiTreeNode pwdInnerText = FindFirstDescendant(pwdInputNode, static c => c.Kind == ElementKind.Text);
        Assert.Equal(new string('\u00B7', "secret123".Length), pwdInnerText.Text);
        Assert.True(probeHost.Arena.TryGetNodeExt(pwdInnerText.NodeIndex, out NodeExt pwdTextExt));
        Assert.Equal(goldenId, pwdTextExt.FontFamilyId);
        ClickAt(probeHost, pwdInputNode.Bounds);
        await probeHost.SendKeyAsync(KeyCode.Left, KeyModifiers.None, isRepeat: false);

        // Verify <TextArea> multiline ("\nAlpha\n\nBeta\n") inner text node + host-wired ComponentHost.TextMetrics
        UiTreeNode areaNode = FindByTestId(probeHost.GetTree(), "probe-textarea");
        UiTreeNode areaInnerText = FindFirstDescendant(areaNode, static c => c.Kind == ElementKind.Text);
        Assert.True(probeHost.Arena.TryGetNodeExt(areaInnerText.NodeIndex, out NodeExt areaTextExt));
        Assert.Equal(goldenId, areaTextExt.FontFamilyId);
        ClickAt(probeHost, areaNode.Bounds);
        await probeHost.SendKeyAsync(KeyCode.Down, KeyModifiers.None, isRepeat: false);

        ITextMetricsProvider metricsProvider = Assert.IsType<TestFontTextMetricsProvider>(probeHost.ComponentHost.TextMetrics);

        // Verify VisualLinter truncation parity uses host-wired TestFontTextMetricsProvider
        float exactRegWidth = regNode.Bounds.Width;
        using (var fitsHost = RaviaTestHost.Create(new TightSingleLineBoxComponent(exactRegWidth + 2f)))
        {
            Assert.False(fitsHost.RunVisualLint().HasViolations);
        }

        using (var truncatesHost = RaviaTestHost.Create(new TightSingleLineBoxComponent(MathF.Max(12f, exactRegWidth - 8f))))
        {
            VisualLintReport truncReport = truncatesHost.RunVisualLint();
            Assert.Contains(truncReport.Violations, static v => v.Rule == VisualLintRule.TextTruncation);
        }

        // Verify RaviaTestHost.Create(RaviaAppBuilder) deferred root mount + golden font application!
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("DeferredGoldenTest")
            .UseInitialSize(480f, 420f)
            .UseRoot(static _ => new TypographyProbeComponent(0));
        using (RaviaTestHost builderHost = RaviaTestHost.Create(builder))
        {
            UiTreeNode deferredReg = FindByTestId(builderHost.GetTree(), "probe-reg");
            Assert.True(builderHost.Arena.TryGetNodeExt(deferredReg.NodeIndex, out NodeExt deferredExt));
            Assert.Equal(goldenId, deferredExt.FontFamilyId);
        }

        // Verify multiline empty-line (\n\n + trailing \n), selection rects across empty lines, and >130-line ArrayPool overflow
        byte[] multiEmptyUtf8 = "\nAlpha\n\nBeta\n"u8.ToArray();
        MultilineCaretMetrics atEnd = metricsProvider.MeasureMultilineCaret(
            multiEmptyUtf8,
            multiEmptyUtf8.Length,
            maxWidthLogical: 300f,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 2f);
        Assert.Equal(5u, atEnd.LineCount);
        Assert.Equal(4u, atEnd.VisualLineIndex);
        Assert.Equal(0f, atEnd.X);
        Assert.Equal(80f, atEnd.Y, precision: 1);
        Assert.Equal(100f, atEnd.ContentHeight, precision: 1);

        // Interior empty line (index 7: right after "Alpha\n" and before second "\n")
        MultilineCaretMetrics atInteriorEmpty = metricsProvider.MeasureMultilineCaret(
            multiEmptyUtf8,
            byteIndex: 7,
            maxWidthLogical: 300f,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 2f);
        Assert.Equal(2u, atInteriorEmpty.VisualLineIndex);
        Assert.Equal(0f, atInteriorEmpty.X);
        Assert.Equal(40f, atInteriorEmpty.Y, precision: 1);

        // Selection rects across "\nAlpha\n\nBeta\n" must include leading & interior empty '\n' bands (4 rects at Y=0, 20, 40, 60).
        SelectionRect[] selRects = new SelectionRect[8];
        int selWritten = metricsProvider.MeasureMultilineSelectionRects(
            multiEmptyUtf8,
            startByte: 0,
            endByte: multiEmptyUtf8.Length,
            maxWidthLogical: 300f,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 2f,
            selRects);
        Assert.Equal(4, selWritten);
        Assert.Equal(0f, selRects[0].Y, precision: 1);
        Assert.Equal(20f, selRects[1].Y, precision: 1);
        Assert.Equal(40f, selRects[2].Y, precision: 1);
        Assert.Equal(60f, selRects[3].Y, precision: 1);

        // >130 visual lines (exercises ArrayPool<SelectionRect> overflow path cleanly)
        string longParagraph = string.Join('\n', Enumerable.Range(1, 145).Select(static n => $"Line {n} golden metrics"));
        byte[] longUtf8 = Encoding.UTF8.GetBytes(longParagraph);
        MultilineCaretMetrics longMetrics = metricsProvider.MeasureMultilineCaret(
            longUtf8,
            longUtf8.Length,
            maxWidthLogical: 400f,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 1f);
        Assert.Equal(145u, longMetrics.LineCount);
        Assert.Equal(144u, longMetrics.VisualLineIndex);
        Assert.True(longMetrics.X > 10f);

        // Verify UseDeterministicTestFont = false opt-out leaves default text nodes at FontFamilyId == 0 and wires raw RaviaGpuContext
        using var systemHost = RaviaTestHost.Create(
            new TypographyProbeComponent(explicitCustomId),
            new RaviaTestHostOptions { UseDeterministicTestFont = false });
        Assert.Same(systemHost.GpuContext, systemHost.ComponentHost.TextMetrics);
        UiTreeNode sysOptOutReg = FindByTestId(systemHost.GetTree(), "probe-reg");
        bool hasSysExt = systemHost.Arena.TryGetNodeExt(sysOptOutReg.NodeIndex, out NodeExt optOutExt);
        Assert.True(!hasSysExt || optOutExt.FontFamilyId == RaviaFontRegistry.InheritFamilyId);

        // Execute runtime preview runner & CLI `ravia preview --system-font` opt-out
        string previewTemp = CreateTempDir("preview_sysfont");
        try
        {
            var desc = new RaviaPreviewDescriptor(
                name: "GoldenVsSystemOptOutProbe",
                group: "Typography",
                sourceTypeName: nameof(TypographyProbeComponent),
                sourceMemberName: null,
                factory: static () => new TypographyProbeComponent(0),
                viewports: ["320x320@1"],
                themes: ["dark"]);

            PreviewRunManifest sysManifest = await RaviaPreviewRunner.RenderAllAsync(
                [desc],
                new PreviewRunOptions
                {
                    OutputDirectory = Path.Combine(previewTemp, "runner-sys"),
                    EmitRedlines = false,
                    UseDeterministicTestFont = false,
                });
            Assert.Equal(1, sysManifest.TotalArtifacts);
            Assert.Equal(0, sysManifest.TotalErrors);

            // Also execute CLI `ravia preview --assembly <dll> --system-font` end-to-end
            string cliAsmPath = typeof(M4cTestingSampleprobeAnchor).Assembly.Location;
            var cliOut = new StringWriter();
            var cliErr = new StringWriter();
            int cliPreviewExit = await RaviaCliApp.RunAsync(
                [
                    "preview",
                    "--assembly", cliAsmPath,
                    "--system-font",
                    "--no-redline",
                    "--no-lint",
                    "--filter", "__NonMatchingFilterStillValidatesSystemFontFlag__",
                    "--out", Path.Combine(previewTemp, "cli-sys"),
                ],
                cliOut,
                cliErr);
            Assert.Equal(0, cliPreviewExit);
            Assert.Empty(cliErr.ToString());
        }
        finally
        {
            TryDeleteDir(previewTemp);
        }
    }

    // ── Must-Fail #7: Collectible ALC unload survival & >2048 MaxNodeExts memoization safety ───────

    [Fact]
    public void RaviaGoldenFont_SurvivesCollectibleAlcUnloadAndDenseMaxNodeExtsWithoutDisablingMemoization()
    {
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();

        using Stream? regStream = typeof(RaviaGoldenFont).Assembly.GetManifestResourceStream(RaviaGoldenFont.RegularResourceName);
        Assert.NotNull(regStream);
        byte[] fontBytes;
        using (var ms = new MemoryStream())
        {
            regStream.CopyTo(ms);
            fontBytes = ms.ToArray();
        }

        // Measure baseline width before collectible ALC load/unload
        float baselineWidth;
        using (var beforeHost = RaviaTestHost.Create(new TypographyProbeComponent(0)))
        {
            baselineWidth = FindByTestId(beforeHost.GetTree(), "probe-bold").Bounds.Width;
        }

        long removalBefore = RaviaFontRegistry.RemovalEpoch;
        WeakReference alcWeak = RegisterAndUnloadCollectibleAlcFont(fontBytes);
        for (int g = 0; g < 6 && alcWeak.IsAlive; g++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(alcWeak.IsAlive, "Collectible ALC must unload cleanly without being rooted by RaviaGoldenFont.");
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBefore);

        // New and existing contexts must automatically resync RaviaGoldenSans after RemovalEpoch bump!
        using (var afterHost = RaviaTestHost.Create(new TypographyProbeComponent(0)))
        {
            float afterWidth = FindByTestId(afterHost.GetTree(), "probe-bold").Bounds.Width;
            Assert.Equal(baselineWidth, afterWidth, precision: 2);
        }

        // >2048 text nodes (> FrameArena.MaxNodeExts) must NOT trip FrameBuilder.Truncated or disable child memoization!
        var denseRoot = new DenseTextMemoRootComponent(textCount: 2150);
        using var denseHost = RaviaTestHost.Create(denseRoot);
        Assert.Equal(1, denseRoot.Child.RenderCount);
        Assert.Equal((uint)FrameArena.MaxNodeExts, denseHost.Arena.NodeExtCount);

        // Dirty ONLY the parent counter and step Frame 2: memoized child MUST NOT re-render (RenderCount stays 1)!
        denseRoot.BumpParentOnly();
        _ = denseHost.Pump();
        Assert.Equal(2, denseRoot.ParentRenderCount);
        Assert.Equal(1, denseRoot.Child.RenderCount);
        Assert.True(denseHost.Arena.TryGetNodeExt(denseRoot.Child.LastTextNodeIndex, out NodeExt memoChildExt));
        Assert.Equal(goldenId, memoChildExt.FontFamilyId);
    }

    // ── Must-Fail #8: 0 B steady-state GC allocation invariant with UseDeterministicTestFont = true ─

    [Fact]
    public void RaviaTestHost_WithDeterministicGoldenFont_AllocatesZeroBytesInSteadyStateFrames()
    {
        var root = new ZeroGcGoldenSceneComponent();
        using var host = RaviaTestHost.Create(root, new RaviaTestHostOptions
        {
            LogicalWidth = 640f,
            LogicalHeight = 480f,
            DpiScale = 2f,
            UseDeterministicTestFont = true,
        });

        host.AssertIdleZeroRenders();
        host.AssertSteadyStateZeroGc(warmupFrames: 4, measuredFrames: 30, label: "GoldenFont dirty re-render");

        bool dark = false;
        host.AssertZeroGc(
            h =>
            {
                dark = !dark;
                _ = h.SetTheme(dark ? ThemePalettes.Dark : ThemePalettes.Light);
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont O(1) theme swap");

        host.AssertZeroGc(
            h =>
            {
                root.BumpTick();
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont memoized child + interpolated UTF-8 + TextArea/TextInput render");

        // Focus <TextInput> (non-empty value) and measure live caret Left/Right movement under 0 B GC
        ClickAt(host, FindByTestId(host.GetTree(), "zerogc-input").Bounds);

        bool moveLeft = true;
        host.AssertZeroGc(
            h =>
            {
                KeyCode key = moveLeft ? KeyCode.Left : KeyCode.Right;
                moveLeft = !moveLeft;
                _ = h.Controller.HandleKeyDown(key, KeyModifiers.None, isRepeat: false);
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont focused <TextInput> caret Left/Right measurement");

        // Focus <TextArea> (multi-line with empty '\n\n' line) and measure live caret Up/Down updates under 0 B GC
        ClickAt(host, FindByTestId(host.GetTree(), "zerogc-textarea").Bounds);

        bool moveDown = true;
        host.AssertZeroGc(
            h =>
            {
                KeyCode key = moveDown ? KeyCode.Down : KeyCode.Up;
                moveDown = !moveDown;
                _ = h.Controller.HandleKeyDown(key, KeyModifiers.None, isRepeat: false);
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont focused <TextArea> multiline caret Up/Down measurement");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterAndUnloadCollectibleAlcFont(byte[] ttfBytes)
    {
        var alc = new AssemblyLoadContext("LaneEW1TempFontAlc", isCollectible: true);
        var weak = new WeakReference(alc, trackResurrection: true);
        _ = RaviaFontRegistry.RegisterBytes("TempCollectibleFontFamily", ttfBytes, ownerAlc: alc);
        alc.Unload();
        return weak;
    }

    private static void ClickAt(RaviaTestHost host, UiRect bounds)
    {
        float cx = bounds.X + MathF.Min(12f, bounds.Width * 0.5f);
        float cy = bounds.Y + MathF.Min(12f, bounds.Height * 0.5f);
        var down = new PointerInputEvent(PointerEventKind.Down, cx, cy, modality: InputModality.Pointer);
        var up = new PointerInputEvent(PointerEventKind.Up, cx, cy, modality: InputModality.Pointer);
        _ = host.Controller.HandlePointerEvent(in down);
        _ = host.Controller.HandlePointerEvent(in up);
        _ = host.Pump();
    }

    private static (byte R, byte G, byte B, byte A) ReadPixel(RgbaImage img, int x, int y)
    {
        int idx = ((y * img.Width) + x) * 4;
        return (img.Pixels[idx], img.Pixels[idx + 1], img.Pixels[idx + 2], img.Pixels[idx + 3]);
    }

    private static UiTreeNode FindFirstDescendant(UiTreeNode root, Func<UiTreeNode, bool> predicate)
    {
        for (int i = 0; i < root.Children.Count; i++)
        {
            UiTreeNode child = root.Children[i];
            if (predicate(child))
            {
                return child;
            }

            UiTreeNode? nested = FindFirstDescendantOrNull(child, predicate);
            if (nested is not null)
            {
                return nested;
            }
        }

        throw new InvalidOperationException($"No matching descendant found under node#{root.NodeIndex}.");
    }

    private static UiTreeNode? FindFirstDescendantOrNull(UiTreeNode root, Func<UiTreeNode, bool> predicate)
    {
        for (int i = 0; i < root.Children.Count; i++)
        {
            UiTreeNode child = root.Children[i];
            if (predicate(child))
            {
                return child;
            }

            UiTreeNode? nested = FindFirstDescendantOrNull(child, predicate);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static UiTreeNode FindByTestId(UiTreeSnapshot tree, string testId)
    {
        for (int i = 0; i < tree.Roots.Count; i++)
        {
            UiTreeNode? hit = FindByTestIdRecursive(tree.Roots[i], testId);
            if (hit is not null)
            {
                return hit;
            }
        }

        throw new InvalidOperationException($"TestId '{testId}' not found in UiTreeSnapshot.");
    }

    private static UiTreeNode? FindByTestIdRecursive(UiTreeNode node, string testId)
    {
        if (string.Equals(node.TestId, testId, StringComparison.Ordinal))
        {
            return node;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTreeNode? childHit = FindByTestIdRecursive(node.Children[i], testId);
            if (childHit is not null)
            {
                return childHit;
            }
        }

        return null;
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")) &&
                Directory.Exists(Path.Combine(dir, "templates", "Ravia.Templates")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root from test base directory.");
    }

    private static string CreateTempDir(string suffix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"ravia_lane_e_w1_{suffix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDir(string path)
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
            // Best-effort temp cleanup.
        }
    }

    private sealed class TypographyProbeComponent(ushort explicitCustomId) : RaviaComponent
    {
        private readonly ushort _explicitCustomId = explicitCustomId;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 8f,
                AlignItems = AlignItems.FlexStart,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style textBase = Style.Default with
            {
                FontSize = 16f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style textBold = textBase with { FontWeight = 700 };

            _ = b.OpenCol(in root, selfId.Value, 1u);

            uint nNarrow = b.Text(in textBase, "iiii"u8, selfId.Value, 2u);
            b.SetTestId(nNarrow, selfId.Value, 2u, "probe-narrow");

            uint nWide = b.Text(in textBase, "WWWW"u8, selfId.Value, 3u);
            b.SetTestId(nWide, selfId.Value, 3u, "probe-wide");

            uint nReg = b.Text(in textBase, "Ravia Golden 0123456789"u8, selfId.Value, 4u);
            b.SetTestId(nReg, selfId.Value, 4u, "probe-reg");

            uint nBold = b.Text(in textBold, "Ravia Golden 0123456789"u8, selfId.Value, 5u);
            b.SetTestId(nBold, selfId.Value, 5u, "probe-bold");

            NodeExt customExt = new() { FontFamilyId = _explicitCustomId };
            uint nCustom = b.Text(in textBase, in customExt, "Explicit Custom Font"u8, selfId.Value, 6u);
            b.SetTestId(nCustom, selfId.Value, 6u, "probe-custom");

            NodeExt sysExt = new() { FontFamilyId = RaviaFontRegistry.DefaultSansFamilyId };
            uint nSys = b.Text(in textBase, in sysExt, "Explicit System Font"u8, selfId.Value, 7u);
            b.SetTestId(nSys, selfId.Value, 7u, "probe-system");

            b.BeginRichText(in textBase, default, selfId.Value, 8u);
            _ = b.AddRichTextSpan("Rich "u8);
            RichTextSpan boldSpan = RichTextSpan.Inherit with { FontWeight = 700 };
            _ = b.AddRichTextSpan("Bold · …"u8, in boldSpan);
            uint nRich = b.EndRichText();
            b.SetTestId(nRich, selfId.Value, 8u, "probe-rich");

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(44f),
                Padding = Edges.Symmetric(10f, 12f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint nPwd = b.TextInput(in inputStyle, "secret123", hasControlledValue: true, "Password"u8, isPassword: true, componentId: selfId.Value, stableKey: 9u);
            b.SetTestId(nPwd, selfId.Value, 9u, "probe-password");

            Style areaStyle = inputStyle with { Height = Dimension.Px(96f) };
            uint nArea = b.TextAreaUtf8(in areaStyle, "\nAlpha\n\nBeta\n"u8, applySyncUtf8: true, rows: 4, componentId: selfId.Value, stableKey: 10u);
            b.SetTestId(nArea, selfId.Value, 10u, "probe-textarea");

            b.CloseCol();
        }
    }

    private static class M4cTestingSampleprobeAnchor;

    private sealed class TightSingleLineBoxComponent(float boxWidthPt) : RaviaComponent
    {
        private readonly float _boxWidthPt = boxWidthPt;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                AlignItems = AlignItems.FlexStart,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style txt = Style.Default with
            {
                Width = Dimension.Px(_boxWidthPt),
                Overflow = OverflowMode.Clip,
                Flags = StyleFlags.TextNoWrap,
                FontSize = 16f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            _ = b.Text(in txt, "Ravia Golden 0123456789"u8, selfId.Value, 2u);
            b.CloseCol();
        }
    }

    private sealed class MemoizedLeafChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint LastTextNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            LastTextNodeIndex = b.Text(in s, "Memoized golden child"u8, selfId.Value, 1u);
        }
    }

    private sealed class DenseTextMemoRootComponent(int textCount) : RaviaComponent
    {
        private readonly int _textCount = textCount;
        private int _tick;

        public MemoizedLeafChildComponent Child { get; } = new();
        public int ParentRenderCount { get; private set; }

        public void BumpParentOnly()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ParentRenderCount++;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            Style txt = Style.Default with
            {
                FontSize = 10f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, callSiteId: 2u, stableKey: 2u, out MemoizedLeafChildComponent? child, out ComponentId childId))
            {
                child = Child;
                childId = b.MountChild(selfId, callSiteId: 2u, stableKey: 2u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            _ = b.Text(in txt, $"Tick: {_tick}", selfId.Value, 3u);

            for (int i = 0; i < _textCount; i++)
            {
                _ = b.Text(in txt, "x"u8, selfId.Value, (uint)(100 + i));
            }

            b.CloseCol();
        }
    }

    private sealed class ZeroGcGoldenSceneComponent : RaviaComponent
    {
        private readonly MemoizedLeafChildComponent _memoChild = new();
        private int _tick;

        public void BumpTick()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style textStyle = Style.Default with
            {
                FontSize = 15f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style boldStyle = textStyle with { FontWeight = 700 };
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(44f),
                Padding = Edges.Symmetric(10f, 12f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style areaStyle = inputStyle with { Height = Dimension.Px(84f) };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            _ = b.Text(in boldStyle, $"Frame #{_tick} · RaviaGoldenSans", selfId.Value, 2u);
            _ = b.Text(in textStyle, "Zero-GC steady-state layout & glyph shaping"u8, selfId.Value, 3u);
            if (!b.TryGetChild(selfId, callSiteId: 4u, stableKey: 4u, out MemoizedLeafChildComponent? memo, out ComponentId memoId))
            {
                memo = _memoChild;
                memoId = b.MountChild(selfId, callSiteId: 4u, stableKey: 4u, memo);
            }

            b.RenderChild(memo, memoId, paramsChanged: false);
            uint nInput = b.TextInput(in inputStyle, value: "GoldenCaretTest", hasControlledValue: _tick == 0, placeholderUtf8: "Search..."u8, componentId: selfId.Value, stableKey: 5u);
            b.SetTestId(nInput, selfId.Value, 5u, "zerogc-input");
            uint nArea = b.TextAreaUtf8(in areaStyle, "Line 1\n\nLine 3\n"u8, applySyncUtf8: _tick == 0, rows: 3, componentId: selfId.Value, stableKey: 6u);
            b.SetTestId(nArea, selfId.Value, 6u, "zerogc-textarea");
            b.CloseCol();
        }
    }

    [Fact]
    public async Task AssetsCommand_IcnsWriter_Verify_And_TestFontOverrideScene_CoverCliErrorModesAndCorruptPayloads()
    {
        string tempDir = CreateTempDir("cli-edges");
        try
        {
            // 1. CLI --help, unknown options, missing values, invalid flags, and --json error envelopes
            var helpOut = new StringWriter();
            var helpErr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "--help"], helpOut, helpErr));
            Assert.Contains("Usage: ravia assets", helpOut.ToString(), StringComparison.Ordinal);

            string[][] invalidCliCases =
            [
                ["assets", "--unknown-flag"],
                ["assets", "--unknown-flag", "--json"],
                ["assets", "--splash"],
                ["assets", "--icon-padding"],
                ["assets", "--splash-scale"],
                ["assets", "--project", "--json"],
                ["assets", "--out", Path.Combine(tempDir, "no-icon")],
                ["assets", "--icon", Path.Combine(tempDir, "a.svg"), "--out", Path.Combine(tempDir, "o"), "--layout", "invalid"],
                ["assets", "--icon", Path.Combine(tempDir, "a.svg"), "--out", Path.Combine(tempDir, "o"), "--targets", "beos"],
                ["assets", "--icon", Path.Combine(tempDir, "a.svg"), "--out", Path.Combine(tempDir, "o"), "--icon-padding", "0.95"],
                ["assets", "--icon", Path.Combine(tempDir, "a.svg"), "--out", Path.Combine(tempDir, "o"), "--splash-scale", "0.05"],
                ["assets", "--icon", "$(Unresolved)/a.svg", "--out", Path.Combine(tempDir, "o")],
                ["assets", "--project", Path.Combine(tempDir, "nonexistent.csproj")],
            ];
            foreach (string[] cliArgs in invalidCliCases)
            {
                Assert.Equal(2, await RaviaCliApp.RunAsync(cliArgs, new StringWriter(), new StringWriter()));
            }

            // Missing source icon/splash SVG on generate + rasterizer exception handling (human & --json)
            string svgPath = Path.Combine(tempDir, "brand.svg");
            string outDir = Path.Combine(tempDir, "gen-out");
            Assert.Equal(1, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", svgPath, "--out", outDir], new StringWriter(), new StringWriter()));
            File.WriteAllText(svgPath, SampleSquareSvg);
            Assert.Equal(1, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", svgPath, "--splash", Path.Combine(tempDir, "missing-splash.svg"), "--out", outDir, "--json"], new StringWriter(), new StringWriter()));

            Assert.Equal(
                1,
                await AssetsCommand.RunAsync(
                    ["generate", "--icon", svgPath, "--out", outDir, "--json"],
                    new StringWriter(),
                    new StringWriter(),
                    CancellationToken.None,
                    rasterizerFactory: static () => throw new InvalidOperationException("Simulated GPU error")));

            // 2. Workspace directory/.slnx/.csproj discovery edge cases
            string emptyDir = Path.Combine(tempDir, "empty-ws");
            Directory.CreateDirectory(emptyDir);
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", emptyDir], new StringWriter(), new StringWriter()));

            string txtFile = Path.Combine(tempDir, "notes.txt");
            File.WriteAllText(txtFile, "not a csproj");
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", txtFile], new StringWriter(), new StringWriter()));

            string badSlnxDir = Path.Combine(tempDir, "bad-slnx");
            Directory.CreateDirectory(badSlnxDir);
            string badSlnx = Path.Combine(badSlnxDir, "Bad.slnx");
            File.WriteAllText(badSlnx, "<Solution><unclosed>");
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", badSlnxDir], new StringWriter(), new StringWriter()));

            File.WriteAllText(badSlnx, "<Solution><Project Path=\"MyApp.Tests.csproj\" /></Solution>");
            File.WriteAllText(Path.Combine(badSlnxDir, "MyApp.Tests.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", badSlnx], new StringWriter(), new StringWriter()));

            string noIconProjDir = Path.Combine(tempDir, "no-icon-proj");
            Directory.CreateDirectory(noIconProjDir);
            File.WriteAllText(Path.Combine(noIconProjDir, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", noIconProjDir], new StringWriter(), new StringWriter()));

            // Split-layout sibling discovery from MyApp.Shared.csproj, missing head target errors, and explicit --out override
            string splitRoot = Path.Combine(tempDir, "split-partial");
            string splitSharedDir = Path.Combine(splitRoot, "Demo.Shared");
            string splitIosDir = Path.Combine(splitRoot, "Demo.iOS");
            Directory.CreateDirectory(Path.Combine(splitSharedDir, "Assets"));
            Directory.CreateDirectory(splitIosDir);
            File.WriteAllText(Path.Combine(splitSharedDir, "Assets", "icon.svg"), SampleSquareSvg);
            string splitSharedProj = Path.Combine(splitSharedDir, "Demo.Shared.csproj");
            File.WriteAllText(splitSharedProj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>Library</RaviaAppRole>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="Assets/icon.svg" Background="#0A0D12" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(splitIosDir, "Demo.iOS.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0-ios</TargetFramework>
                    <RaviaSingleProject>false</RaviaSingleProject>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Demo.Shared/Demo.Shared.csproj" />
                  </ItemGroup>
                </Project>
                """);
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", splitSharedProj, "--targets", "android"], new StringWriter(), new StringWriter()));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["assets", "--project", splitSharedProj, "--targets", "macos"], new StringWriter(), new StringWriter()));
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "--project", splitSharedProj, "--targets", "macos", "--out", Path.Combine(tempDir, "split-out-override")], new StringWriter(), new StringWriter()));

            // 3. IcnsWriter & EncodeOpaqueRgb24Png (translucent alpha blending + corrupt ICNS/PNG detection)
            var semiImg = new RgbaImage(2, 2, [200, 100, 50, 128, 255, 255, 255, 255, 0, 0, 0, 0, 40, 80, 120, 64]);
            byte[] rgb24Png = IcnsWriter.EncodeOpaqueRgb24Png(semiImg, 10, 20, 30);
            Assert.True(IcnsWriter.TryInspectPngHeader(rgb24Png, out int rw, out int rh, out _, out byte rct, out bool rTrns, out _));
            Assert.Equal(2, rw);
            Assert.Equal(2, rh);
            Assert.Equal(2, rct);
            Assert.False(rTrns);

            Assert.Throws<ArgumentException>(() => IcnsWriter.WriteIcns([]));
            Assert.Throws<ArgumentException>(() => IcnsWriter.WriteIcns([("bad", rgb24Png)]));
            Assert.Throws<ArgumentException>(() => IcnsWriter.WriteIcns([("icp4", [1, 2, 3])]));

            Assert.False(IcnsWriter.TryInspectIcns([1, 2, 3], out _, out _));
            Assert.False(IcnsWriter.TryInspectIcns("bad!000011112222"u8, out _, out _));
            byte[] validSingleIcns = IcnsWriter.WriteIcns([("icp4", rgb24Png)]);
            Assert.False(IcnsWriter.ValidateStandardMacOsIcns(validSingleIcns, out string? dimMismatchErr));
            Assert.Contains("has dimensions 2x2, expected 16x16", dimMismatchErr, StringComparison.Ordinal);

            byte[] customChunkIcns = IcnsWriter.WriteIcns([("ic99", rgb24Png)]);
            Assert.False(IcnsWriter.ValidateStandardMacOsIcns(customChunkIcns, out string? missingChunkErr));
            Assert.Contains("Missing required macOS ICNS chunk", missingChunkErr, StringComparison.Ordinal);

            byte[] wrongLenIcns = (byte[])validSingleIcns.Clone();
            wrongLenIcns[7] ^= 0xFF;
            Assert.False(IcnsWriter.TryInspectIcns(wrongLenIcns, out _, out _));

            byte[] nonAsciiTypeIcns = (byte[])validSingleIcns.Clone();
            nonAsciiTypeIcns[8] = 0x01;
            Assert.False(IcnsWriter.TryInspectIcns(nonAsciiTypeIcns, out _, out _));

            byte[] dupIcns = new byte[validSingleIcns.Length + (validSingleIcns.Length - 8)];
            validSingleIcns.CopyTo(dupIcns, 0);
            validSingleIcns.AsSpan(8).CopyTo(dupIcns.AsSpan(validSingleIcns.Length));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(dupIcns.AsSpan(4, 4), (uint)dupIcns.Length);
            Assert.False(IcnsWriter.TryInspectIcns(dupIcns, out _, out string? dupErr));
            Assert.Contains("Duplicate ICNS chunk", dupErr, StringComparison.Ordinal);

            Assert.False(IcnsWriter.TryInspectPngHeader([1, 2, 3], out _, out _, out _, out _, out _, out _));
            byte[] badCrcPng = (byte[])rgb24Png.Clone();
            badCrcPng[29] ^= 0xFF;
            Assert.False(IcnsWriter.TryInspectPngHeader(badCrcPng, out _, out _, out _, out _, out _, out string? crcErr));
            Assert.Contains("CRC32", crcErr, StringComparison.Ordinal);

            // 4. AssetsGenerator.VerifyAssets corrupt / missing / --emit-iconset branches (zero GPU required)
            string verifyDir = Path.Combine(tempDir, "verify-corrupt");
            string vIos = Path.Combine(verifyDir, "Platforms", "iOS");
            string vAnd = Path.Combine(verifyDir, "Platforms", "Android");
            string vMacIcns = Path.Combine(verifyDir, "Platforms", "Desktop", "AppIcon.icns");
            Directory.CreateDirectory(Path.Combine(vIos, "Resources"));
            Directory.CreateDirectory(Path.Combine(vIos, "Assets.xcassets", "AppIcon.appiconset"));
            Directory.CreateDirectory(Path.Combine(vAnd, "Resources", "values"));

            File.WriteAllText(Path.Combine(vIos, "Assets.xcassets", "Contents.json"), "{ invalid json");
            File.WriteAllText(Path.Combine(vIos, "Assets.xcassets", "AppIcon.appiconset", "Contents.json"), "{\"info\":{}}");
            // Write RGBA (non-RGB24) 2x2 PNG as AppIcon-1024.png -> triggers size mismatch, then 1024 header check
            File.WriteAllBytes(Path.Combine(vIos, "Assets.xcassets", "AppIcon.appiconset", "AppIcon-1024.png"), rgb24Png);
            File.WriteAllText(Path.Combine(vIos, "Resources", "LaunchScreen.storyboard"), "<document><view><color key=\"backgroundColor\" red=\"0.9\" green=\"0.9\" blue=\"0.9\" /></view></document>");
            File.WriteAllText(Path.Combine(vIos, "Info.plist"), "<plist version=\"1.0\"><dict><key>XSAppIconAssets</key><integer>1</integer></dict></plist>");
            File.WriteAllText(Path.Combine(vAnd, "Resources", "values", "styles.xml"), "<resources><style name=\"Theme.Ravia.Splash\" parent=\"Theme.AppCompat\" /></resources>");
            File.WriteAllText(Path.Combine(vAnd, "AndroidManifest.xml"), "<manifest><unclosed>");
            Directory.CreateDirectory(Path.GetDirectoryName(vMacIcns)!);
            File.WriteAllBytes(vMacIcns, [1, 2, 3, 4]);

            var corruptPlan = new AssetsGenerationPlan(
                DisplayRootPath: verifyDir,
                LayoutName: "single",
                IconSvgPath: Path.Combine(verifyDir, "missing-icon.svg"),
                SplashSvgPath: Path.Combine(verifyDir, "missing-splash.svg"),
                IconBackgroundHex: "#0A0D12",
                IconBgR: 0x0A,
                IconBgG: 0x0D,
                IconBgB: 0x12,
                SplashBackgroundHex: "#0A0D12",
                SplashBgR: 0x0A,
                SplashBgG: 0x0D,
                SplashBgB: 0x12,
                IconPaddingRatio: 0.08f,
                SplashScaleRatio: 0.66f,
                IosRootDir: vIos,
                AndroidRootDir: vAnd,
                MacOsIcnsPath: vMacIcns,
                EmitIconset: true);
            (List<string> checkedFiles, List<AssetCheckFailure> failures) = AssetsGenerator.VerifyAssets(corruptPlan);
            Assert.NotEmpty(checkedFiles);
            Assert.True(failures.Count >= 12);

            // 4b. AssetsGenerator hex parsing (#RGB, #RRGGBBFF, invalid alpha/digits), bare AndroidManifest patch, pure-insert Info.plist, and empty/non-SVG guards
            Assert.True(AssetsGenerator.TryParseOpaqueHexColor("#0aF", out byte hr, out byte hg, out byte hb, out string hNorm, out _));
            Assert.Equal((byte)0x00, hr);
            Assert.Equal((byte)0xAA, hg);
            Assert.Equal((byte)0xFF, hb);
            Assert.Equal("#00AAFF", hNorm);
            Assert.True(AssetsGenerator.TryParseOpaqueHexColor("#112233FF", out _, out _, out _, out string hNorm8, out _));
            Assert.Equal("#112233", hNorm8);
            Assert.False(AssetsGenerator.TryParseOpaqueHexColor("#z12", out _, out _, out _, out _, out _));
            Assert.False(AssetsGenerator.TryParseOpaqueHexColor("#GGGGGG", out _, out _, out _, out _, out _));
            Assert.False(AssetsGenerator.TryParseOpaqueHexColor("#11223380", out _, out _, out _, out _, out _));
            Assert.False(AssetsGenerator.TryParseOpaqueHexColor("#112233GG", out _, out _, out _, out _, out _));
            Assert.False(AssetsGenerator.TryParseOpaqueHexColor("#1234", out _, out _, out _, out _, out _));

            string bareManifest = Path.Combine(tempDir, "BareManifest.xml");
            File.WriteAllText(bareManifest, "<manifest package=\"dev.ravia.bare\" />");
            AssetsGenerator.PatchAndroidManifestIdempotent(bareManifest);
            string patchedBare = File.ReadAllText(bareManifest);
            Assert.Contains("<application", patchedBare, StringComparison.Ordinal);
            Assert.Contains("@style/Theme.Ravia.Splash", patchedBare, StringComparison.Ordinal);

            string emptySvg = Path.Combine(tempDir, "empty.svg");
            File.WriteAllBytes(emptySvg, []);
            Assert.Equal(1, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", emptySvg, "--targets", "macos", "--out", Path.Combine(tempDir, "e1")], new StringWriter(), new StringWriter()));
            File.WriteAllText(emptySvg, "<html>not svg</html>");
            Assert.Equal(1, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", emptySvg, "--targets", "macos", "--out", Path.Combine(tempDir, "e2")], new StringWriter(), new StringWriter()));

            string pureInsertDir = Path.Combine(tempDir, "pure-plist");
            Directory.CreateDirectory(Path.Combine(pureInsertDir, "Platforms", "iOS"));
            string purePlist = Path.Combine(pureInsertDir, "Platforms", "iOS", "Info.plist");
            File.WriteAllText(purePlist, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<plist version=\"1.0\">\n<dict>\n  <key>CFBundleName</key>\n  <string>Pure</string>\n</dict>\n</plist>\n");
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", svgPath, "--targets", "ios", "--out", pureInsertDir], new StringWriter(), new StringWriter()));
            Assert.Equal(0, await RaviaCliApp.RunAsync(["assets", "generate", "--icon", svgPath, "--targets", "ios", "--out", pureInsertDir], new StringWriter(), new StringWriter()));
            Assert.Contains("XSAppIconAssets", File.ReadAllText(purePlist), StringComparison.Ordinal);

            // 5. TestFontTextMetricsProvider edge guards & TestFontOverrideScene forwarding methods
            using var host = RaviaTestHost.Create(new ZeroGcGoldenSceneComponent());
            ITextMetricsProvider metrics = host.ComponentHost.TextMetrics!;
            Assert.Equal(0f, metrics.MeasureCaretX(ReadOnlySpan<byte>.Empty, 0, 14f, 20f, 400, 2f));
            Assert.Equal(0f, metrics.MeasureCaretX("Hello"u8, -3, 14f, 20f, 400, 2f));
            Assert.Equal(0f, metrics.MeasureCaretX("Line1\n\r"u8, 7, 14f, 20f, 400, 2f));
            Assert.True(metrics.MeasureCaretX("Line1\nSecond"u8, 10, 14f, 20f, 400, 2f) > 0f);
            Assert.Equal(0, metrics.HitTestX(ReadOnlySpan<byte>.Empty, 10f, 14f, 20f, 400, 2f));
            Assert.Equal(0, metrics.HitTestX("Hello"u8, -5f, 14f, 20f, 400, 2f));
            MultilineCaretMetrics allEmptyCaret = metrics.MeasureMultilineCaret("\n\n"u8, 1, 300f, 14f, 20f, 400, 2f);
            Assert.Equal(3u, allEmptyCaret.LineCount);
            Assert.Equal(1u, allEmptyCaret.VisualLineIndex);

            _ = host.SetTheme(ThemePalettes.Light);
            _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(
                prefersReducedMotion: true,
                prefersReducedTransparency: false,
                prefersHighContrast: false,
                invertColors: false,
                systemColorScheme: SystemColorScheme.Light,
                osTextScale: 1f));
            _ = host.Controller.BuildAccessibilityTree();
            await host.SendKeyUpAsync(KeyCode.Left);
            await host.SetHeldModifiersAsync(KeyModifiers.Shift);
            await host.MovePointerAsync(12f, 12f);
            _ = host.Controller.HandlePointerCancel();
            host.Controller.HandleWindowResignKey();
            host.Controller.HandleLifecycleChanged(AppLifecycleState.Background);
            host.Controller.HandleMemoryPressure(MemoryPressureLevel.Critical);
            _ = host.Controller.GetImeFocusState();
            _ = host.Controller.TryGetImeCaretRect(out _, out _, out _, out _);
            _ = host.Controller.TryGetImeSelectionUtf16(out _, out _);
            _ = host.Controller.TryGetImeMarkedRangeUtf16(out _, out _);
            Span<byte> imeSub = stackalloc byte[32];
            _ = host.Controller.TryCopyImeSubstringUtf8(0, 2, imeSub, out _, out _, out _);

            // Mid-UTF8 continuation-byte clamping in TestFontTextMetricsProvider + TestFontOverrideScene pass-through surface
            _ = metrics.MeasureCaretX("🌍Hello"u8, 2, 14f, 20f, 400, 2f);
            _ = metrics.MeasureMultilineCaret("🌍\nWorld"u8, 2, 300f, 14f, 20f, 400, 2f);

            var passthrough = new TestFontOverrideScene(host.Scene, host.Arena, RaviaGoldenFont.EnsureRegistered());
            _ = passthrough.EnableThemeToggleKey;
            _ = passthrough.HasVideosNeedingPrepare;
            _ = passthrough.HasVisibleNativeHosts;
            _ = passthrough.HasAccessibilityPreferencesConsumer;
            _ = passthrough.ThemeFollowMode;
            passthrough.OnThemePaletteSwapped();
            passthrough.ApplyPostLayoutHero(host.Arena);
            passthrough.RestorePostLayoutHero(host.Arena);
            passthrough.ConfigureFocusRingMode(FocusRingMode.KeyboardOnly);
            SceneInvalidation inv = default;
            _ = passthrough.OnKeyDown(KeyCode.Escape, ref inv);
            _ = passthrough.OnKeyDown(KeyCode.Escape, KeyModifiers.None, ref inv, host.Arena);
            _ = passthrough.OnImeUnmarkText(ref inv);
            passthrough.SetDiscardImeHandler(null);
            passthrough.PurgeGpuViewports(aggressive: false);
            passthrough.NotifyGpuDeviceLost();
            passthrough.PrepareVideos(host.Arena);
            _ = passthrough.SubmitDirtyVideosOnly();
            passthrough.RestoreVideoDirtyAfterFailedRedraw();
            passthrough.NotifyVideoDeviceLost();
            passthrough.TrimImageCache(aggressive: false);
            passthrough.SetScrollPhysicsProfile(ScrollPhysicsProfile.AppleRubberBand);
            _ = passthrough.TryGetNativeTextInputOverlaySpec(ThemePalettes.Dark, out _);
            _ = passthrough.OnAccessibilityPress(0u, 0u, 0, host.Arena, ref inv);
            _ = passthrough.OnAccessibilityAdjust(0u, 0u, 0, increment: true, host.Arena, ref inv);
            _ = passthrough.OnAccessibilityFocus(0u, 0u, host.Arena, ref inv);
            _ = passthrough.OnAccessibilitySetValue(0u, 0u, "v", host.Arena, ref inv);
            _ = passthrough.OnAccessibilitySetSelectedTextRange(0u, 0u, 0, 0, host.Arena, ref inv);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }
}
