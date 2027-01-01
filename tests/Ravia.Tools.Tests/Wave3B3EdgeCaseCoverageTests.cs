using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Testing.Devices;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Targeted Wave 3B.3 edge-case and fallback-contract tests covering:
/// <see cref="AnalyzeSizeCommand"/>, <see cref="AnalyzeSizeAnalyzer"/>,
/// <see cref="OsDialogAutomator"/>, <c>AppleBillingService</c>,
/// <c>ApplePushNotificationService</c>, <see cref="PrefixedReadStream"/>,
/// <see cref="RaviaDiagnosticsHttpRedactor"/>, and <see cref="RaviaDiagnosticsHttpHandler"/>.
/// </summary>
public sealed class Wave3B3EdgeCaseCoverageTests
{
    // =========================================================================
    // 1. AnalyzeSizeCommand & AnalyzeSizeAnalyzer
    // =========================================================================

    [Fact]
    public async Task AnalyzeSizeCommand_HelpAndArgumentValidationErrors_ReturnExpectedExitCodes()
    {
        var runner = new FakeProcessRunner(static (_, _) => new ProcessCommandResult(1, string.Empty, "unused"));

        // Empty args -> help, exit 0
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int code = await AnalyzeSizeCommand.RunAsync([], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(0, code);
            Assert.Contains("Usage: ravia analyze-size", stdout.ToString(), StringComparison.Ordinal);
            Assert.Equal(string.Empty, stderr.ToString());
        }

        // -h / --help in first position and after another option -> help, exit 0
        foreach (string[] helpArgs in new[] { new[] { "--help" }, new[] { "-h" }, new[] { "--json", "--help" }, new[] { "--json", "-h" } })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await AnalyzeSizeCommand.RunAsync(helpArgs, stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(0, code);
            Assert.Contains("Usage: ravia analyze-size", stdout.ToString(), StringComparison.Ordinal);
        }

        // Invalid --top values (0, negative, non-integer) -> exit 2
        foreach (string badTop in new[] { "0", "-5", "abc" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await AnalyzeSizeCommand.RunAsync(["--top", badTop, "somebin"], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.Contains("Invalid --top", stderr.ToString(), StringComparison.Ordinal);
        }

        // Unknown flag -> exit 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int code = await AnalyzeSizeCommand.RunAsync(["--bogus-flag", "somebin"], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.Contains("Unknown option '--bogus-flag'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Unexpected extra positional argument -> exit 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int code = await AnalyzeSizeCommand.RunAsync(["first", "second"], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.Contains("Unexpected extra argument 'second'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Missing target path -> exit 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int code = await AnalyzeSizeCommand.RunAsync(["--json", "-c", "Debug", "-r", "osx-arm64"], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.Contains("Missing target path", stderr.ToString(), StringComparison.Ordinal);
        }

        // Non-existent file -> exit 1
        string missingPath = Path.Combine(Path.GetTempPath(), "ravia-nonexistent-" + Guid.NewGuid().ToString("N"));
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int code = await AnalyzeSizeCommand.RunAsync([missingPath], stdout, stderr, runner, CancellationToken.None);
            Assert.Equal(1, code);
            Assert.Contains("Target path not found", stderr.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnalyzeSizeCommand_ResolvesDirectoriesAndCsprojLayouts_AndRendersHumanReport()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-w3b3-cmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // 1. Empty directory and .app with empty Contents/MacOS -> resolution fails
            string emptyDir = Path.Combine(tempDir, "EmptyApp.app");
            Directory.CreateDirectory(Path.Combine(emptyDir, "Contents", "MacOS"));
            await File.WriteAllBytesAsync(Path.Combine(emptyDir, "Contents", "MacOS", "only.dylib"), new byte[16]);
            Assert.False(AnalyzeSizeCommand.TryResolveTargetBinary(emptyDir, "Release", null, out _, out _, out string? emptyErr));
            Assert.Contains("No executable binary found", emptyErr, StringComparison.Ordinal);

            // 2. Direct publish directory (no Contents/MacOS) picks largest non-skipped executable
            string pubDir = Path.Combine(tempDir, "DirectPublish");
            Directory.CreateDirectory(pubDir);
            await File.WriteAllBytesAsync(Path.Combine(pubDir, "info.json"), new byte[4096]);
            await File.WriteAllBytesAsync(Path.Combine(pubDir, "small"), new byte[64]);
            await File.WriteAllBytesAsync(Path.Combine(pubDir, "MainBinary"), new byte[512]);
            Assert.True(AnalyzeSizeCommand.TryResolveTargetBinary(pubDir, "Release", null, out string directBin, out string? directRoot, out string? directErr));
            Assert.Null(directErr);
            Assert.Equal(Path.GetFullPath(Path.Combine(pubDir, "MainBinary")), directBin);
            Assert.Equal(Path.GetFullPath(pubDir), directRoot);

            // 3. .csproj resolution: missing publish dir -> error
            string projDir = Path.Combine(tempDir, "MyApp");
            Directory.CreateDirectory(projDir);
            string csprojPath = Path.Combine(projDir, "MyApp.csproj");
            await File.WriteAllTextAsync(csprojPath, "<Project />");
            Assert.False(AnalyzeSizeCommand.TryResolveTargetBinary(csprojPath, "Release", "osx-arm64", out _, out _, out string? noPubErr));
            Assert.Contains("No published NativeAOT binary found", noPubErr, StringComparison.Ordinal);

            // 3a. .csproj resolution via --rid subfolder finding exact <AsmName>
            string ridPub = Path.Combine(projDir, "bin", "Release", "net11.0", "osx-arm64", "publish");
            Directory.CreateDirectory(ridPub);
            string ridExe = Path.Combine(ridPub, "MyApp");
            await File.WriteAllBytesAsync(ridExe, new byte[128]);
            Assert.True(AnalyzeSizeCommand.TryResolveTargetBinary(csprojPath, "Release", "osx-arm64", out string resolvedRid, out string? resolvedRidRoot, out _));
            Assert.Equal(Path.GetFullPath(ridExe), resolvedRid);
            Assert.Equal(Path.GetFullPath(ridPub), resolvedRidRoot);

            // 3b. .csproj resolution via aot-publish finding <AsmName>.exe
            string aotPub = Path.Combine(projDir, "bin", "Debug", "aot-publish");
            Directory.CreateDirectory(aotPub);
            string aotExe = Path.Combine(aotPub, "MyApp.exe");
            await File.WriteAllBytesAsync(aotExe, new byte[128]);
            Assert.True(AnalyzeSizeCommand.TryResolveTargetBinary(csprojPath, "Debug", null, out string resolvedAot, out _, out _));
            Assert.Equal(Path.GetFullPath(aotExe), resolvedAot);

            // 3c. .csproj resolution via fallback executable name inside nested publish/ directory
            string fallbackProjDir = Path.Combine(tempDir, "FallbackApp");
            Directory.CreateDirectory(fallbackProjDir);
            string fallbackCsproj = Path.Combine(fallbackProjDir, "FallbackApp.csproj");
            await File.WriteAllTextAsync(fallbackCsproj, "<Project />");
            string nestedPub = Path.Combine(fallbackProjDir, "bin", "Release", "net11.0", "linux-x64", "publish");
            Directory.CreateDirectory(nestedPub);
            string renamedBin = Path.Combine(nestedPub, "RenamedEntrypoint");
            await File.WriteAllBytesAsync(renamedBin, new byte[256]);
            Assert.True(AnalyzeSizeCommand.TryResolveTargetBinary(fallbackCsproj, "Release", null, out string resolvedFallback, out _, out _));
            Assert.Equal(Path.GetFullPath(renamedBin), resolvedFallback);

            // 4. Full human-readable report output (sections in B/KiB/MiB, buckets, top symbols, bundle size, mstat, hints)
            string appBundle = Path.Combine(tempDir, "Human.app");
            string macOsDir = Path.Combine(appBundle, "Contents", "MacOS");
            string resDir = Path.Combine(appBundle, "Contents", "Resources");
            Directory.CreateDirectory(macOsDir);
            Directory.CreateDirectory(resDir);

            // Build a >= 512 KiB Mach-O with sections spanning B, KiB, and MiB to exercise all FormatBytes branches + StripSymbols hint
            byte[] richMachO = BuildRichMachO64(
                cpuType: 0x0100000Cu,
                minTotalBytes: 600 * 1024,
                includeLargeMiBSection: true,
                includeEdgeSymbols: true);
            string binPath = Path.Combine(macOsDir, "HumanApp");
            await File.WriteAllBytesAsync(binPath, richMachO);

            // Add sibling .mstat (valid ECMA-335 assembly copy), large image (>= 1 MiB), font, plist
            File.Copy(typeof(ComponentHost).Assembly.Location, binPath + ".mstat");
            await File.WriteAllBytesAsync(Path.Combine(resDir, "hero.png"), new byte[1_100_000]);
            await File.WriteAllBytesAsync(Path.Combine(resDir, "ui.ttf"), new byte[1024]);
            await File.WriteAllBytesAsync(Path.Combine(appBundle, "Contents", "Info.plist"), new byte[256]);

            var runner = new FakeProcessRunner(static (_, _) => new ProcessCommandResult(1, string.Empty, string.Empty));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await AnalyzeSizeCommand.RunAsync(
                [appBundle, "--configuration", "Release", "--rid", "osx-arm64", "--top", "5"],
                stdout,
                stderr,
                runner,
                CancellationToken.None);

            Assert.Equal(0, code);
            Assert.Equal(string.Empty, stderr.ToString());
            string text = stdout.ToString();
            Assert.Contains("Ravia Binary Size Analysis — HumanApp", text, StringComparison.Ordinal);
            Assert.Contains("Bundle Size:", text, StringComparison.Ordinal);
            Assert.Contains("Top Sections:", text, StringComparison.Ordinal);
            Assert.Contains("Attribution Buckets:", text, StringComparison.Ordinal);
            Assert.Contains("Top ", text, StringComparison.Ordinal);
            Assert.Contains("Managed .mstat:", text, StringComparison.Ordinal);
            Assert.Contains("Size-Reduction Hints:", text, StringComparison.Ordinal);
            Assert.Contains("<StripSymbols>true</StripSymbols>", text, StringComparison.Ordinal);
            Assert.Contains("Large bundled asset", text, StringComparison.Ordinal);
            Assert.Contains("MiB", text, StringComparison.Ordinal);
            Assert.Contains("KiB", text, StringComparison.Ordinal);
            Assert.Contains(" B", text, StringComparison.Ordinal);

            // 5. Stripped human report displays "[stripped]"
            string strippedBin = Path.Combine(tempDir, "TinyStripped");
            await File.WriteAllBytesAsync(strippedBin, new byte[12]); // < 32 bytes, truncated non-Mach-O
            using var strippedOut = new StringWriter();
            using var strippedErr = new StringWriter();
            int strippedCode = await AnalyzeSizeCommand.RunAsync([strippedBin], strippedOut, strippedErr, runner, CancellationToken.None);
            Assert.Equal(0, strippedCode);
            Assert.Contains("[stripped]", strippedOut.ToString(), StringComparison.Ordinal);
            Assert.Contains("Raw Binary", strippedOut.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AnalyzeSizeAnalyzer_HandlesUniversalFat_CorruptMachO_ElfAndPeNmEnrichment_AndMstatWarnings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-w3b3-ana-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // ClassifySymbolBucket edge cases
            Assert.Equal("System / C++ / Other", AnalyzeSizeAnalyzer.ClassifySymbolBucket(string.Empty));
            Assert.Equal("System / C++ / Other", AnalyzeSizeAnalyzer.ClassifySymbolBucket("_custom_c_helper"));
            Assert.Equal("Native Rust (ravia_native)", AnalyzeSizeAnalyzer.ClassifySymbolBucket("alloc::vec::Vec"));
            Assert.Equal("Ravia & App", AnalyzeSizeAnalyzer.ClassifySymbolBucket("MyRaviaComponent"));
            Assert.Equal(".NET NativeAOT Runtime & BCL", AnalyzeSizeAnalyzer.ClassifySymbolBucket("_RhpNewFast"));

            var unusedRunner = new FakeProcessRunner(static (_, _) => new ProcessCommandResult(1, string.Empty, string.Empty));

            // 1. Valid Universal Fat Mach-O containing x86_64 slice + arm64 slice + unknown CPU slice -> selects arm64
            byte[] x64Slice = BuildRichMachO64(cpuType: 0x01000007u, minTotalBytes: 2048, includeLargeMiBSection: false, includeEdgeSymbols: false);
            byte[] arm64Slice = BuildRichMachO64(cpuType: 0x0100000Cu, minTotalBytes: 2048, includeLargeMiBSection: false, includeEdgeSymbols: true);
            byte[] fatBin = BuildUniversalFatMachO(
            [
                (0x00000012u, x64Slice),       // unknown CPU priority 1
                (0x01000007u, x64Slice),       // x86_64 priority 2
                (0x0100000Cu, arm64Slice),     // arm64 priority 3 (wins)
            ]);
            string fatPath = Path.Combine(tempDir, "UniversalApp");
            await File.WriteAllBytesAsync(fatPath, fatBin);

            AnalyzeSizeReport fatReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(fatPath, fatPath, null, null, 20, unusedRunner, CancellationToken.None);
            Assert.Equal("Mach-O 64-bit (Universal slice) (arm64)", fatReport.Format);
            Assert.False(fatReport.IsStripped);
            Assert.NotEmpty(fatReport.TopSymbols);

            // 2. Fat Mach-O with CIGAM magic (little-endian 0xBEBAFECAu) and nfat == 0 -> falls back cleanly
            byte[] emptyFat = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(emptyFat.AsSpan(0, 4), 0xBEBAFECAu);
            BinaryPrimitives.WriteUInt32BigEndian(emptyFat.AsSpan(4, 4), 0u);
            string emptyFatPath = Path.Combine(tempDir, "EmptyFat");
            await File.WriteAllBytesAsync(emptyFatPath, emptyFat);
            AnalyzeSizeReport emptyFatReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(emptyFatPath, emptyFatPath, null, null, 10, unusedRunner, CancellationToken.None);
            Assert.Equal("Raw Binary", emptyFatReport.Format);
            Assert.True(emptyFatReport.IsStripped);

            // 3. Fat Mach-O pointing to a valid-range slice that is NOT Mach-O 64-bit magic -> rejected safely
            byte[] bogusSlice = new byte[64];
            byte[] bogusFat = BuildUniversalFatMachO([(0x0100000Cu, bogusSlice)]);
            string bogusFatPath = Path.Combine(tempDir, "BogusSliceFat");
            await File.WriteAllBytesAsync(bogusFatPath, bogusFat);
            AnalyzeSizeReport bogusFatReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(bogusFatPath, bogusFatPath, null, null, 10, unusedRunner, CancellationToken.None);
            Assert.Equal("Raw Binary", bogusFatReport.Format);

            // 4. Corrupt Mach-O with cmdsize < 8 breaks command loop cleanly without crashing
            byte[] corruptCmdMachO = new byte[64];
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(0, 4), 0xFEEDFACFu);
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(4, 4), 0x00000099u); // unknown CPU hex
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(16, 4), 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(20, 4), 32u);
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(32, 4), 0x19u);
            BinaryPrimitives.WriteUInt32LittleEndian(corruptCmdMachO.AsSpan(36, 4), 4u); // invalid cmdsize < 8
            string corruptPath = Path.Combine(tempDir, "CorruptCmd");
            await File.WriteAllBytesAsync(corruptPath, corruptCmdMachO);
            AnalyzeSizeReport corruptReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(corruptPath, corruptPath, null, null, 10, unusedRunner, CancellationToken.None);
            Assert.Contains("cpu=0x99", corruptReport.Format, StringComparison.Ordinal);
            Assert.Empty(corruptReport.Sections);

            // 5. Stripped Mach-O enriched via fake `nm` output (including malformed lines & multi-space lines & fallback section lookup)
            byte[] strippedMachO = BuildRichMachO64(cpuType: 0x01000007u, minTotalBytes: 2048, includeLargeMiBSection: false, includeEdgeSymbols: false, includeSymtab: false);
            string strippedMachOPath = Path.Combine(tempDir, "StrippedX64");
            await File.WriteAllBytesAsync(strippedMachOPath, strippedMachO);

            const string nmOutput =
                "\n" +
                "bad\n" +
                "nospace\n" +
                "ZZZZ T _bad_hex\n" +
                "0000000100000000 T\n" +
                "0000000100000000   T _ravia_native_entry\n" +
                "0000000100000200 T _Ravia_Screen_Build\n" +
                "0000000100000200 T _Ravia_Screen_Build_Alias\n" +
                "0000000900000000 T _out_of_section_sym\n";
            var nmRunner = new FakeProcessRunner(static (file, _) =>
                file == "nm"
                    ? new ProcessCommandResult(0, nmOutput, string.Empty)
                    : new ProcessCommandResult(1, string.Empty, "unexpected"));

            AnalyzeSizeReport nmMachOReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(strippedMachOPath, strippedMachOPath, null, null, 10, nmRunner, CancellationToken.None);
            Assert.Equal("Mach-O 64-bit (x86_64)", nmMachOReport.Format);
            Assert.False(nmMachOReport.IsStripped);
            Assert.Contains(nmMachOReport.TopSymbols, static s => s.Name == "_ravia_native_entry" && s.SizeBytes == 512L);
            Assert.Contains(nmMachOReport.TopSymbols, static s => s.Name == "_Ravia_Screen_Build");
            Assert.DoesNotContain(nmMachOReport.TopSymbols, static s => s.Name == "_out_of_section_sym");

            // 6. ELF binary with nm enrichment (without sections: dedupes aliases, drops >16 MiB inter-segment gap)
            byte[] elfBytes = new byte[4096];
            elfBytes[0] = 0x7F;
            elfBytes[1] = (byte)'E';
            elfBytes[2] = (byte)'L';
            elfBytes[3] = (byte)'F';
            string elfPath = Path.Combine(tempDir, "AppElf");
            await File.WriteAllBytesAsync(elfPath, elfBytes);

            const string elfNmOutput =
                "0000000000001000 T _ravia_native_init\n" +
                "0000000000001000 T _ravia_native_init_alias\n" +
                "0000000000001400 T _System_String_Concat\n" +
                "0000000000001800 T _plain_c_fn\n" +
                "0000000010001800 T _after_huge_gap\n";
            var elfNmRunner = new FakeProcessRunner(static (_, _) => new ProcessCommandResult(0, elfNmOutput, string.Empty));
            AnalyzeSizeReport elfReport = await AnalyzeSizeAnalyzer.AnalyzeAsync(elfPath, elfPath, null, null, 10, elfNmRunner, CancellationToken.None);
            Assert.Equal("ELF", elfReport.Format);
            Assert.False(elfReport.IsStripped);
            Assert.Contains(elfReport.TopSymbols, static s => s.Name == "_ravia_native_init" && s.SizeBytes == 1024L && s.SectionName == "(unknown)");
            Assert.Contains(elfReport.TopSymbols, static s => s.Name == "_System_String_Concat" && s.SizeBytes == 1024L);

            // 7. PE/COFF binary + missing explicit .mstat warning + corrupt .mstat BadImageFormatException warning
            byte[] peBytes = new byte[64];
            peBytes[0] = (byte)'M';
            peBytes[1] = (byte)'Z';
            string pePath = Path.Combine(tempDir, "AppPe.exe");
            await File.WriteAllBytesAsync(pePath, peBytes);

            string missingMstat = Path.Combine(tempDir, "does-not-exist.mstat");
            AnalyzeSizeReport peMissingMstat = await AnalyzeSizeAnalyzer.AnalyzeAsync(pePath, pePath, null, missingMstat, 10, unusedRunner, CancellationToken.None);
            Assert.Equal("PE/COFF", peMissingMstat.Format);
            Assert.Null(peMissingMstat.Mstat);
            Assert.Contains(peMissingMstat.Warnings, static w => w.Contains("not found", StringComparison.OrdinalIgnoreCase));

            string badMstat = Path.Combine(tempDir, "corrupt.mstat");
            await File.WriteAllBytesAsync(badMstat, Encoding.ASCII.GetBytes("NOT_A_PE_FILE"));
            AnalyzeSizeReport peCorruptMstat = await AnalyzeSizeAnalyzer.AnalyzeAsync(pePath, pePath, null, badMstat, 10, unusedRunner, CancellationToken.None);
            Assert.Null(peCorruptMstat.Mstat);
            Assert.Contains(peCorruptMstat.Warnings, static w => w.Contains("Failed to read .mstat", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // =========================================================================
    // 2. OsDialogAutomator
    // =========================================================================

    [Fact]
    public async Task OsDialogAutomator_ValidationBoundsAndXmlParsingEdgeCases_WorkDeterministically()
    {
        var runner = new FakeOsDialogRunner(static (_, _, _) => new OsDialogCommandOutput(0, string.Empty, string.Empty));
        var automator = new OsDialogAutomator(runner);

        // Null request & invalid identifier/path guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => automator.HandlePermissionDialogAsync(null!));
        Assert.Throws<ArgumentException>(() => OsDialogAutomator.ValidateSafeIdentifier(null, "id"));
        Assert.Throws<ArgumentException>(() => OsDialogAutomator.ValidateSafeIdentifier("   ", "id"));
        Assert.Throws<ArgumentException>(() => OsDialogAutomator.ValidateSafeIdentifier("-flag", "id"));
        Assert.Throws<ArgumentException>(() => OsDialogAutomator.ValidateSafeIdentifier("bad$char", "id"));

        await Assert.ThrowsAsync<ArgumentException>(() => automator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Allow,
            XcTestRunPath = "   ",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => automator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Allow,
            XcTestRunPath = " -malicious.xctestrun",
        }));

        // TryParseBoundsCenter edge cases
        Assert.False(OsDialogAutomator.TryParseBoundsCenter(null, out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[1,2]", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[10,20][30,40", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[10,20|30,40]", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[10][30,40]", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[10,20][30]", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[50,50][50,100]", out _, out _));
        Assert.False(OsDialogAutomator.TryParseBoundsCenter("[50,100][100,50]", out _, out _));
        Assert.True(OsDialogAutomator.TryParseBoundsCenter("[10,20][30,60]", out int cx, out int cy));
        Assert.Equal(20, cx);
        Assert.Equal(40, cy);

        // TryFindAndroidDialogButton: empty, no XML, malformed XML without closing tag
        Assert.False(OsDialogAutomator.TryFindAndroidDialogButton(string.Empty, OsDialogAction.Allow, null, out _, out _, out _));
        Assert.False(OsDialogAutomator.TryFindAndroidDialogButton("plain text output", OsDialogAction.Allow, null, out _, out _, out _));
        Assert.False(OsDialogAutomator.TryFindAndroidDialogButton("<hierarchy><node broken", OsDialogAction.Allow, null, out _, out _, out _));

        // Direct <hierarchy> without <?xml header: test explicit label tiers (substring clickable, non-clickable exact, non-clickable substring, miss)
        const string tierXml =
            "<hierarchy>" +
            "<node class=\"android.widget.TextView\" clickable=\"false\" text=\"Continue anyway\" content-desc=\"\" bounds=\"[0,0][100,100]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"\" content-desc=\"Grant Full Access\" bounds=\"[100,200][300,400]\" />" +
            "<node class=\"android.widget.TextView\" clickable=\"false\" text=\"\" content-desc=\"ExactDescOnly\" bounds=\"[400,500][600,700]\" />" +
            "</hierarchy>";

        // Clickable substring via content-desc
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(tierXml, OsDialogAction.Allow, "Full Access", out string m1, out int x1, out int y1));
        Assert.Equal("Grant Full Access", m1);
        Assert.Equal(200, x1);
        Assert.Equal(300, y1);

        // Non-clickable exact via content-desc
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(tierXml, OsDialogAction.Allow, "ExactDescOnly", out string m2, out int x2, out int y2));
        Assert.Equal("ExactDescOnly", m2);
        Assert.Equal(500, x2);
        Assert.Equal(600, y2);

        // Non-clickable substring via text
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(tierXml, OsDialogAction.Allow, "anyway", out string m3, out _, out _));
        Assert.Equal("Continue anyway", m3);

        // Explicit label not found -> returns false immediately
        Assert.False(OsDialogAutomator.TryFindAndroidDialogButton(tierXml, OsDialogAction.Allow, "NonExistentButton", out _, out _, out _));

        // Resource-ID matches for Allow, AllowOnce, Deny (including content-desc / resId label fallbacks)
        const string resIdXml =
            "<hierarchy>" +
            "<node resource-id=\"com.android.permissioncontroller:id/permission_allow_one_time_button\" text=\"\" content-desc=\"Once\" bounds=\"[0,0][100,100]\" />" +
            "<node resource-id=\"com.android.permissioncontroller:id/permission_deny_button\" text=\"\" content-desc=\"\" bounds=\"[0,100][100,200]\" />" +
            "<node resource-id=\"android:id/button1\" text=\"OK\" bounds=\"[0,200][100,300]\" />" +
            "</hierarchy>";

        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(resIdXml, OsDialogAction.AllowOnce, null, out string onceLbl, out _, out _));
        Assert.Equal("Once", onceLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(resIdXml, OsDialogAction.Deny, null, out string denyLbl, out _, out _));
        Assert.Equal("com.android.permissioncontroller:id/permission_deny_button", denyLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(resIdXml, OsDialogAction.Allow, null, out string allowLbl, out _, out _));
        Assert.Equal("OK", allowLbl);

        // Label fallback (no resource-id): Allow, WhileUsing, AllowOnce, Deny, Dismiss (pass 0 clickable & pass 1 non-clickable) and no-match
        const string labelFallbackXml =
            "<hierarchy>" +
            "<node class=\"android.widget.TextView\" clickable=\"false\" text=\"Cancel\" bounds=\"[10,10][90,90]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"Only this time\" bounds=\"[10,100][90,190]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"While using the app\" bounds=\"[10,200][90,290]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"Deny\" bounds=\"[10,300][90,390]\" />" +
            "</hierarchy>";

        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(labelFallbackXml, OsDialogAction.Dismiss, null, out string dismissLbl, out _, out _));
        Assert.Equal("Cancel", dismissLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(labelFallbackXml, OsDialogAction.AllowOnce, null, out string aoLbl, out _, out _));
        Assert.Equal("Only this time", aoLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(labelFallbackXml, OsDialogAction.WhileUsing, null, out string wuLbl, out _, out _));
        Assert.Equal("While using the app", wuLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(labelFallbackXml, OsDialogAction.Deny, null, out string dnLbl, out _, out _));
        Assert.Equal("Deny", dnLbl);
        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(labelFallbackXml, OsDialogAction.Allow, null, out string alLbl, out _, out _));
        Assert.Equal("While using the app", alLbl);

        const string noMatchXml = "<hierarchy><node class=\"android.widget.TextView\" text=\"Unrelated\" bounds=\"[0,0][100,100]\" /></hierarchy>";
        Assert.False(OsDialogAutomator.TryFindAndroidDialogButton(noMatchXml, OsDialogAction.Allow, null, out _, out _, out _));
    }

    [Fact]
    public async Task OsDialogAutomator_AndroidAndIosFlows_CoverPmSdcardKeyeventSimctlXctestAndRunner()
    {
        // 1. Android pm grant (success) and pm revoke (non-zero exit with stdout/empty fallback)
        var pmRunner = new FakeOsDialogRunner((_, args, _) =>
        {
            if (args.Contains("grant"))
            {
                return new OsDialogCommandOutput(0, string.Empty, string.Empty);
            }

            return new OsDialogCommandOutput(1, "SecurityException: unknown permission", string.Empty);
        });
        var pmAutomator = new OsDialogAutomator(pmRunner);

        OsDialogResult granted = await pmAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Allow,
            DeviceId = "emulator-5554",
            AppIdentifier = "dev.raviaui.demo",
            PermissionOrService = "android.permission.CAMERA",
        });
        Assert.True(granted.Handled);
        Assert.Equal("adb-pm-grant", granted.Strategy);
        Assert.Contains("-s emulator-5554 shell pm grant", granted.ExecutedCommand, StringComparison.Ordinal);

        OsDialogResult revoked = await pmAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Deny,
            AppIdentifier = "dev.raviaui.demo",
            PermissionOrService = "android.permission.CAMERA",
        });
        Assert.False(revoked.Handled);
        Assert.Equal("adb-pm-revoke", revoked.Strategy);
        Assert.Contains("SecurityException", revoked.DiagnosticMessage, StringComparison.Ordinal);

        // 2. Android /dev/tty fails -> /sdcard/ravia_uidump.xml dump + cat + rm fallback + tap failure
        const string sdcardXml = "<hierarchy><node class=\"android.widget.Button\" clickable=\"true\" text=\"Allow\" bounds=\"[0,0][200,100]\" /></hierarchy>";
        var sdcardRunner = new FakeOsDialogRunner((_, args, _) =>
        {
            if (args.Contains("/dev/tty")) return new OsDialogCommandOutput(1, string.Empty, "no tty");
            if (args.Contains("/sdcard/ravia_uidump.xml") && args.Contains("dump")) return new OsDialogCommandOutput(0, "dumped", string.Empty);
            if (args.Contains("cat")) return new OsDialogCommandOutput(0, sdcardXml, string.Empty);
            if (args.Contains("rm")) return new OsDialogCommandOutput(0, string.Empty, string.Empty);
            if (args.Contains("tap")) return new OsDialogCommandOutput(1, string.Empty, string.Empty);
            return new OsDialogCommandOutput(1, string.Empty, "unexpected");
        });
        var sdcardAutomator = new OsDialogAutomator(sdcardRunner);
        OsDialogResult tapFailed = await sdcardAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Allow,
        });
        Assert.False(tapFailed.Handled);
        Assert.Equal("uiautomator-tap", tapFailed.Strategy);
        Assert.Equal("adb input tap failed.", tapFailed.DiagnosticMessage);
        Assert.Equal(100, tapFailed.TapX);
        Assert.Equal(50, tapFailed.TapY);

        // 3. Android /sdcard dump failure -> empty XML -> Dismiss falls back to KEYCODE_BACK (success & fail) and Allow returns not-found
        bool keyeventSucceeds = true;
        var emptyDumpRunner = new FakeOsDialogRunner((_, args, _) =>
        {
            if (args.Contains("keyevent"))
            {
                return keyeventSucceeds
                    ? new OsDialogCommandOutput(0, string.Empty, string.Empty)
                    : new OsDialogCommandOutput(1, string.Empty, "device offline");
            }

            return new OsDialogCommandOutput(1, string.Empty, "dump failed");
        });
        var emptyAutomator = new OsDialogAutomator(emptyDumpRunner);

        OsDialogResult backOk = await emptyAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Dismiss,
        });
        Assert.True(backOk.Handled);
        Assert.Equal("adb-keyevent-back", backOk.Strategy);
        Assert.Equal("KEYCODE_BACK", backOk.MatchedButtonLabel);

        keyeventSucceeds = false;
        OsDialogResult backFail = await emptyAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Dismiss,
        });
        Assert.False(backFail.Handled);
        Assert.Equal("device offline", backFail.DiagnosticMessage);

        OsDialogResult noXmlRes = await emptyAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Allow,
        });
        Assert.False(noXmlRes.Handled);
        Assert.Equal("uiautomator-not-found", noXmlRes.Strategy);
        Assert.Contains("no XML hierarchy", noXmlRes.DiagnosticMessage, StringComparison.Ordinal);

        // Non-empty XML with no matching button -> different diagnostic message
        var unmatchedXmlRunner = new FakeOsDialogRunner(static (_, _, _) =>
            new OsDialogCommandOutput(0, "<hierarchy><node text=\"Other\" bounds=\"[0,0][10,10]\" /></hierarchy>", string.Empty));
        OsDialogResult noMatchRes = await new OsDialogAutomator(unmatchedXmlRunner).HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Android,
            Action = OsDialogAction.Allow,
        });
        Assert.False(noMatchRes.Handled);
        Assert.Contains("No matching permission-dialog button", noMatchRes.DiagnosticMessage, StringComparison.Ordinal);

        // 4. iOS simctl privacy revoke & reset + failure fallback + xcodebuild without ButtonLabel/DeviceId
        var iosRunner = new FakeOsDialogRunner((file, args, env) =>
        {
            if (file == "xcrun" && args.Contains("revoke"))
            {
                return new OsDialogCommandOutput(0, string.Empty, string.Empty);
            }

            if (file == "xcrun" && args.Contains("reset"))
            {
                return new OsDialogCommandOutput(1, string.Empty, string.Empty);
            }

            if (file == "xcodebuild" && env is not null && !env.ContainsKey("TEST_RUNNER_RAVIA_DIALOG_LABEL"))
            {
                return new OsDialogCommandOutput(1, string.Empty, "xctest failed");
            }

            return new OsDialogCommandOutput(1, string.Empty, "err");
        });
        var iosAutomator = new OsDialogAutomator(iosRunner);

        OsDialogResult iosRevoke = await iosAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Deny,
            AppIdentifier = "dev.raviaui.demo",
            PermissionOrService = "photos",
        });
        Assert.True(iosRevoke.Handled);
        Assert.Equal("simctl-privacy-revoke", iosRevoke.Strategy);

        OsDialogResult iosResetFail = await iosAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Dismiss,
            AppIdentifier = "dev.raviaui.demo",
            PermissionOrService = "photos",
        });
        Assert.False(iosResetFail.Handled);
        Assert.Equal("simctl-privacy-reset", iosResetFail.Strategy);
        Assert.Equal("xcrun simctl privacy failed.", iosResetFail.DiagnosticMessage);

        OsDialogResult xcFail = await iosAutomator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Deny,
            XcTestRunPath = "/tmp/Dialog.xctestrun",
        });
        Assert.False(xcFail.Handled);
        Assert.Equal("xcuitest-springboard", xcFail.Strategy);
        Assert.Equal("Deny", xcFail.MatchedButtonLabel);
        Assert.Equal("xctest failed", xcFail.DiagnosticMessage);

        // 5. Real ProcessOsDialogCommandRunner: fast echo with env vars + missing executable Win32Exception (127)
        var realRunner = new OsDialogAutomator.ProcessOsDialogCommandRunner();
        OsDialogCommandOutput echoRes = await realRunner.RunAsync(
            "/bin/echo",
            ["ravia-ok"],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["RAVIA_TEST_ENV"] = "1" });
        Assert.Equal(0, echoRes.ExitCode);
        Assert.Contains("ravia-ok", echoRes.StdOut, StringComparison.Ordinal);

        OsDialogCommandOutput missingExe = await realRunner.RunAsync(
            "/nonexistent/ravia-missing-tool-" + Guid.NewGuid().ToString("N"),
            []);
        Assert.Equal(127, missingExe.ExitCode);
        Assert.NotEmpty(missingExe.StdErr);
    }

    // =========================================================================
    // 5. PrefixedReadStream, PrefixedStreamContent, RaviaDiagnosticsHttpRedactor & HttpHandler
    // =========================================================================

    [Fact]
    public async Task PrefixedReadStream_AndPrefixedStreamContent_CoverAllSyncAsyncAndDisposePaths()
    {
        // 1. Sync Read(byte[], int, int), properties, unsupported members, Flush, idempotent Dispose
        byte[] prefix = Encoding.UTF8.GetBytes("HELLO-");
        var trackingInner1 = new TrackingMemoryStream(Encoding.UTF8.GetBytes("WORLD!"));
        var origContent1 = new StringContent("orig");
        var stream1 = new PrefixedReadStream(prefix, prefix.Length, trackingInner1, origContent1);

        Assert.True(stream1.CanRead);
        Assert.False(stream1.CanSeek);
        Assert.False(stream1.CanWrite);
        Assert.Throws<NotSupportedException>(() => _ = stream1.Length);
        Assert.Throws<NotSupportedException>(() => _ = stream1.Position);
        Assert.Throws<NotSupportedException>(() => stream1.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream1.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream1.SetLength(10));
        Assert.Throws<NotSupportedException>(() => stream1.Write([1], 0, 1));

        stream1.Flush();
        Assert.Equal(1, trackingInner1.FlushCount);

        var acc1 = new MemoryStream();
        byte[] chunk = new byte[4];
        int read;
        while ((read = stream1.Read(chunk, 0, chunk.Length)) > 0)
        {
            acc1.Write(chunk, 0, read);
        }

        Assert.Equal("HELLO-WORLD!", Encoding.UTF8.GetString(acc1.ToArray()));
        stream1.Dispose();
        stream1.Dispose();
        Assert.Equal(1, trackingInner1.DisposeCount);

        // 2. Sync Read(Span<byte>) across prefix + inner + DisposeAsync idempotency
        var trackingInner2 = new TrackingMemoryStream(Encoding.UTF8.GetBytes("SPAN-TAIL"));
        var origContent2 = new StringContent("orig2");
        var stream2 = new PrefixedReadStream(prefix, prefix.Length, trackingInner2, origContent2);

        var acc2 = new MemoryStream();
        Span<byte> spanBuf = new byte[3];
        while ((read = stream2.Read(spanBuf)) > 0)
        {
            acc2.Write(spanBuf[..read]);
        }

        Assert.Equal("HELLO-SPAN-TAIL", Encoding.UTF8.GetString(acc2.ToArray()));
        await stream2.DisposeAsync();
        await stream2.DisposeAsync();
        Assert.Equal(1, trackingInner2.DisposeAsyncCount);

        // 3. Async ReadAsync(byte[], int, int, ct) across prefix + inner
        var trackingInner3 = new TrackingMemoryStream(Encoding.UTF8.GetBytes("ASYNC"));
        var origContent3 = new StringContent("orig3");
        await using (var stream3 = new PrefixedReadStream(prefix, prefix.Length, trackingInner3, origContent3))
        {
            var acc3 = new MemoryStream();
            byte[] buf3 = new byte[4];
            while ((read = await stream3.ReadAsync(buf3, 0, buf3.Length, CancellationToken.None)) > 0)
            {
                acc3.Write(buf3, 0, read);
            }

            Assert.Equal("HELLO-ASYNC", Encoding.UTF8.GetString(acc3.ToArray()));
        }

        // 4. PrefixedStreamContent with ContentLength: TryComputeLength, CopyToAsync (sync/async), ReadAsStream, ReadAsStreamAsync (both overloads)
        var baseContent = new StringContent("HELLO-CONTENT", Encoding.UTF8, "application/json");
        baseContent.Headers.ContentLength = 13;

        using (var contentCopy = new PrefixedStreamContent(
            new PrefixedReadStream(prefix, prefix.Length, new MemoryStream(Encoding.UTF8.GetBytes("CONTENT")), new StringContent("a")),
            baseContent.Headers))
        {
            Assert.Equal(13L, contentCopy.Headers.ContentLength);
            var dst = new MemoryStream();
            await contentCopy.CopyToAsync(dst);
            Assert.Equal("HELLO-CONTENT", Encoding.UTF8.GetString(dst.ToArray()));
        }

        using (var contentSync = new PrefixedStreamContent(
            new PrefixedReadStream(prefix, prefix.Length, new MemoryStream(Encoding.UTF8.GetBytes("SYNC")), new StringContent("b")),
            baseContent.Headers))
        {
            using Stream s = contentSync.ReadAsStream();
            using var sr = new StreamReader(s, Encoding.UTF8);
            Assert.Equal("HELLO-SYNC", sr.ReadToEnd());
        }

        using (var contentAsyncNoCt = new PrefixedStreamContent(
            new PrefixedReadStream(prefix, prefix.Length, new MemoryStream(Encoding.UTF8.GetBytes("A1")), new StringContent("c")),
            baseContent.Headers))
        {
            using Stream s = await contentAsyncNoCt.ReadAsStreamAsync();
            using var sr = new StreamReader(s, Encoding.UTF8);
            Assert.Equal("HELLO-A1", await sr.ReadToEndAsync());
        }

        using (var contentAsyncCt = new PrefixedStreamContent(
            new PrefixedReadStream(prefix, prefix.Length, new MemoryStream(Encoding.UTF8.GetBytes("A2")), new StringContent("d")),
            baseContent.Headers))
        {
            using Stream s = await contentAsyncCt.ReadAsStreamAsync(CancellationToken.None);
            using var sr = new StreamReader(s, Encoding.UTF8);
            Assert.Equal("HELLO-A2", await sr.ReadToEndAsync());
        }

        baseContent.Dispose();
    }

    [Fact]
    public async Task RaviaDiagnosticsHttpRedactor_AndHttpHandler_CoverRelativeUrisPortsHeadersAndSeekableStreams()
    {
        // 1. Null URI
        RaviaDiagnosticsHttpRedactor.SanitizeUri(null, redactQueryAndFragment: true, out string nullUrl, out string nullPath);
        Assert.Equal(string.Empty, nullUrl);
        Assert.Equal("/", nullPath);

        // 2. Relative URIs: with query + fragment, unredacted, empty string, bare sensitive/non-sensitive/empty fragments
        RaviaDiagnosticsHttpRedactor.SanitizeUri(
            new Uri("/v1/items?access_token=t1&api%5Fkey=k2&my+secret=s3&flag&=emptykey&--..=dots&page=5#id_token=jwt1&ok=1", UriKind.Relative),
            redactQueryAndFragment: true,
            out string relUrl,
            out string relPath);
        Assert.DoesNotContain("t1", relUrl);
        Assert.DoesNotContain("k2", relUrl);
        Assert.DoesNotContain("s3", relUrl);
        Assert.DoesNotContain("jwt1", relUrl);
        Assert.Contains("flag", relUrl);
        Assert.Contains("=emptykey", relUrl);
        Assert.Contains("--..=dots", relUrl);
        Assert.Contains("page=5", relUrl);
        Assert.Contains("ok=1", relUrl);
        Assert.EndsWith("…", relPath, StringComparison.Ordinal);

        RaviaDiagnosticsHttpRedactor.SanitizeUri(
            new Uri("/v1/raw?token=visible#secret_token", UriKind.Relative),
            redactQueryAndFragment: false,
            out string relRawUrl,
            out _);
        Assert.Equal("/v1/raw?token=visible#secret_token", relRawUrl);

        RaviaDiagnosticsHttpRedactor.SanitizeUri(new Uri(string.Empty, UriKind.Relative), true, out string emptyRelUrl, out string emptyRelPath);
        Assert.Equal(string.Empty, emptyRelUrl);
        Assert.Equal("/", emptyRelPath);

        RaviaDiagnosticsHttpRedactor.SanitizeUri(new Uri("/p#jwt_token", UriKind.Relative), true, out string bareSecretFrag, out _);
        Assert.Equal("/p#[REDACTED]", bareSecretFrag);
        RaviaDiagnosticsHttpRedactor.SanitizeUri(new Uri("/p#section-2", UriKind.Relative), true, out string bareSafeFrag, out _);
        Assert.Equal("/p#section-2", bareSafeFrag);
        RaviaDiagnosticsHttpRedactor.SanitizeUri(new Uri("/p#", UriKind.Relative), true, out string emptyFrag, out _);
        Assert.Equal("/p#", emptyFrag);

        // 3. Absolute URI with non-default port, userinfo, and unredacted mode
        RaviaDiagnosticsHttpRedactor.SanitizeUri(
            new Uri("https://bob:pw@example.com:8443/api?token=raw#frag=raw"),
            redactQueryAndFragment: false,
            out string portUrl,
            out string portPath);
        Assert.Equal("https://[REDACTED]@example.com:8443/api?token=raw#frag=raw", portUrl);
        Assert.Equal("/api?token=raw", portPath);

        // RedactKeyValuePairs empty span
        Assert.Equal(string.Empty, RaviaDiagnosticsHttpRedactor.RedactKeyValuePairs(ReadOnlySpan<char>.Empty));

        // 4. CollectHeaders with RedactSensitiveHeaders = false leaves Proxy-Authorization & Authorization intact
        using var reqMsg = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
        reqMsg.Headers.TryAddWithoutValidation("Authorization", "Bearer visible");
        reqMsg.Headers.TryAddWithoutValidation("Proxy-Authorization", "Basic visible-proxy");
        DiagnosticsHttpHeader[] unredactedHeaders = RaviaDiagnosticsHttpRedactor.CollectHeaders(
            reqMsg.Headers,
            null,
            new NetworkInspectorOptions { RedactSensitiveHeaders = false });
        Assert.Contains(unredactedHeaders, static h => h.Name == "Proxy-Authorization" && h.Value == "Basic visible-proxy");

        // 5. IsTextualContentType & IsFormUrlEncoded edge cases
        Assert.False(RaviaDiagnosticsHttpRedactor.IsTextualContentType(null));
        Assert.False(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("application/octet-stream")));
        Assert.False(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("image/png")));
        Assert.False(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("application/ndjson")));
        Assert.True(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("text/plain")));
        Assert.True(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("application/xml")));
        Assert.True(RaviaDiagnosticsHttpRedactor.IsTextualContentType(new MediaTypeHeaderValue("application/javascript")));
        Assert.True(RaviaDiagnosticsHttpRedactor.IsFormUrlEncoded(new MediaTypeHeaderValue("application/x-www-form-urlencoded")));
        Assert.False(RaviaDiagnosticsHttpRedactor.IsFormUrlEncoded(new MediaTypeHeaderValue("application/json")));

        // 6. RaviaDiagnosticsNetworkStore: SetCapacity same/shrink-wrapped, GetSnapshot sinceSequence & skip, CopyLatestZeroGc empty/non-empty
        var store = new RaviaDiagnosticsNetworkStore(capacity: 4);
        Assert.Equal(0, store.CopyLatestZeroGc(Span<DiagnosticsHttpRecord?>.Empty));
        DiagnosticsHttpRecord?[] scratch = new DiagnosticsHttpRecord?[4];
        Assert.Equal(0, store.CopyLatestZeroGc(scratch));

        store.SetCapacity(4); // same capacity no-op
        using var handler = (RaviaDiagnosticsHttpHandler)RaviaDiagnosticsHttpHandler.WrapIfSupported(
            new StubHttpMessageHandler(async (req, ct) =>
            {
                if (req.Content is not null)
                {
                    _ = await req.Content.ReadAsByteArrayAsync(ct);
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            new NetworkInspectorOptions { CaptureBodyPreview = true, MaxBodyPreviewBytes = 64 },
            store);

        using var client = new HttpClient(handler);

        // Seekable StreamContent with JSON -> peeked and rewound cleanly so server reads full body
        using (var seekableReq = new HttpRequestMessage(HttpMethod.Post, "https://example.com/seekable")
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"hello\":\"seekable\"}"))),
        })
        {
            seekableReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using HttpResponseMessage _ = await client.SendAsync(seekableReq);
        }

        // Binary request content -> skipped by TryPeekRewindableRequestBodyAsync
        using (var binReq = new HttpRequestMessage(HttpMethod.Post, "https://example.com/bin")
        {
            Content = new ByteArrayContent([0x01, 0x02, 0x03]),
        })
        {
            binReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using HttpResponseMessage _ = await client.SendAsync(binReq);
        }

        // Throwing request ReadAsStreamAsync -> swallowed cleanly inside TryPeekRewindableRequestBodyAsync catch
        using (var badPeekReq = new HttpRequestMessage(HttpMethod.Post, "https://example.com/badpeek")
        {
            Content = new ThrowingReadStreamContent(),
        })
        {
            using HttpResponseMessage _ = await client.SendAsync(badPeekReq);
        }

        // Fill past wraparound, test CopyLatestZeroGc, GetSnapshot with high sinceSequence & smaller limit, and SetCapacity shrink
        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage _ = await client.GetAsync($"https://example.com/extra/{i}");
        }

        int copied = store.CopyLatestZeroGc(scratch);
        Assert.Equal(4, copied);
        Assert.NotNull(scratch[0]);
        Assert.EndsWith("/extra/2", scratch[0]!.Url);

        DiagnosticsNetworkSnapshot futureSnap = store.GetSnapshot(limit: 10, sinceSequence: 9999);
        Assert.Empty(futureSnap.Requests);

        DiagnosticsNetworkSnapshot limitedSnap = store.GetSnapshot(limit: 2, sinceSequence: 0);
        Assert.Equal(2, limitedSnap.Requests.Length);

        store.SetCapacity(2);
        Assert.Equal(2, store.Capacity);
        DiagnosticsNetworkSnapshot shrunkSnap = store.GetSnapshot(limit: 10);
        Assert.Equal(2, shrunkSnap.Requests.Length);
        Assert.EndsWith("/extra/2", shrunkSnap.Requests[^1].Url);
    }

    // =========================================================================
    // Helpers & Stubs
    // =========================================================================

    private static byte[] BuildRichMachO64(
        uint cpuType,
        int minTotalBytes,
        bool includeLargeMiBSection,
        bool includeEdgeSymbols,
        bool includeSymtab = true)
    {
        int nsects = includeLargeMiBSection ? 3 : 2;
        int segCmdSize = 72 + (nsects * 80);
        int symCmdSize = includeSymtab ? 24 : 0;
        int cmdsSize = segCmdSize + symCmdSize;
        int symTableOff = 512;
        int strTableOff = 1024;

        var strBuf = new List<byte> { 0 };
        uint AddString(string s)
        {
            uint off = (uint)strBuf.Count;
            strBuf.AddRange(Encoding.ASCII.GetBytes(s));
            strBuf.Add(0);
            return off;
        }

        var symEntries = new List<(uint Strx, byte Type, byte Sect, ulong Addr)>();
        if (includeSymtab)
        {
            symEntries.Add((AddString("_ravia_gpu_draw"), 0x0F, 1, 0x100000000UL));
            symEntries.Add((AddString("_Ravia_App_Main"), 0x0F, 1, 0x100000400UL));
            symEntries.Add((AddString("_System_Runtime_Helper"), 0x0F, 2, 0x101000000UL));
            if (includeEdgeSymbols)
            {
                // STAB debug symbol (skipped)
                symEntries.Add((AddString("_debug_stab"), 0x20, 1, 0x100000100UL));
                // Out-of-bounds strx (skipped)
                symEntries.Add((99999u, 0x0F, 1, 0x100000200UL));
                // Empty string at strx 0 (skipped)
                symEntries.Add((0u, 0x0F, 1, 0x100000300UL));
                // Wrong section ordinal 99 -> triggers ResolveOwningSectionIndex fallback scan!
                symEntries.Add((AddString("_plain_fallback_sym"), 0x0F, 99, 0x101000100UL));
                // Address outside all sections -> sectIdx == -1 (skipped)
                symEntries.Add((AddString("_outside_all_sections"), 0x0F, 1, 0x999000000UL));
            }
        }

        int totalSize = Math.Max(minTotalBytes, strTableOff + strBuf.Count + 64);
        byte[] bin = new byte[totalSize];
        Span<byte> span = bin;

        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], 0xFEEDFACFu);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], cpuType);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..16], 2u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], includeSymtab ? 2u : 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..24], (uint)cmdsSize);

        int p = 32;
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p, 4), 0x19u);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 4, 4), (uint)segCmdSize);
        // Full 16-byte segment name without NUL to exercise ReadNullTerminatedAscii non-null path
        Encoding.ASCII.GetBytes("__TEXT_16CHARSEG").CopyTo(span.Slice(p + 8, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 64, 4), (uint)nsects);

        // Section 1: 4096 B (KiB)
        int s1 = p + 72;
        Encoding.ASCII.GetBytes("__text").CopyTo(span.Slice(s1, 16));
        Encoding.ASCII.GetBytes("__TEXT").CopyTo(span.Slice(s1 + 16, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s1 + 32, 8), 0x100000000UL);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s1 + 40, 8), 4096UL);

        // Section 2: 512 B (B)
        int s2 = s1 + 80;
        Encoding.ASCII.GetBytes("__const").CopyTo(span.Slice(s2, 16));
        Encoding.ASCII.GetBytes("__DATA").CopyTo(span.Slice(s2 + 16, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s2 + 32, 8), 0x101000000UL);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s2 + 40, 8), 512UL);

        if (includeLargeMiBSection)
        {
            // Section 3: 2 MiB (MiB)
            int s3 = s2 + 80;
            Encoding.ASCII.GetBytes("__rodata").CopyTo(span.Slice(s3, 16));
            // Empty sectSegName falls back to segName
            BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s3 + 32, 8), 0x102000000UL);
            BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s3 + 40, 8), 2UL * 1024UL * 1024UL);
        }

        if (includeSymtab)
        {
            int lcSym = p + segCmdSize;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym, 4), 0x02u);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 4, 4), 24u);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 8, 4), (uint)symTableOff);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 12, 4), (uint)symEntries.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 16, 4), (uint)strTableOff);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 20, 4), (uint)strBuf.Count);

            int sp = symTableOff;
            foreach ((uint strx, byte nType, byte sect, ulong addr) in symEntries)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(sp, 4), strx);
                span[sp + 4] = nType;
                span[sp + 5] = sect;
                BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(sp + 8, 8), addr);
                sp += 16;
            }

            strBuf.CopyTo(bin, strTableOff);
        }

        return bin;
    }

    private static byte[] BuildUniversalFatMachO(IReadOnlyList<(uint CpuType, byte[] Slice)> slices)
    {
        int headerSize = 8 + (slices.Count * 20);
        int curOff = ((headerSize + 15) / 16) * 16;
        int total = curOff;
        for (int i = 0; i < slices.Count; i++)
        {
            total += slices[i].Slice.Length;
        }

        byte[] fat = new byte[total];
        Span<byte> span = fat;
        BinaryPrimitives.WriteUInt32BigEndian(span[0..4], 0xCAFEBABEu);
        BinaryPrimitives.WriteUInt32BigEndian(span[4..8], (uint)slices.Count);

        int off = curOff;
        for (int i = 0; i < slices.Count; i++)
        {
            int entryPos = 8 + (i * 20);
            BinaryPrimitives.WriteUInt32BigEndian(span.Slice(entryPos, 4), slices[i].CpuType);
            BinaryPrimitives.WriteUInt32BigEndian(span.Slice(entryPos + 8, 4), (uint)off);
            BinaryPrimitives.WriteUInt32BigEndian(span.Slice(entryPos + 12, 4), (uint)slices[i].Slice.Length);
            slices[i].Slice.CopyTo(fat, off);
            off += slices[i].Slice.Length;
        }

        return fat;
    }

    private sealed class FakeProcessRunner(Func<string, IReadOnlyList<string>, ProcessCommandResult> handler) : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(handler(fileName, arguments));
    }

    private sealed class FakeOsDialogRunner(
        Func<string, IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, OsDialogCommandOutput> handler) : IOsDialogCommandRunner
    {
        public Task<OsDialogCommandOutput> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environmentVariables = null,
            CancellationToken ct = default) =>
            Task.FromResult(handler(fileName, arguments, environmentVariables));
    }

    private sealed class TrackingMemoryStream(byte[] data) : MemoryStream(data)
    {
        public int FlushCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int DisposeAsyncCount { get; private set; }

        public override void Flush()
        {
            FlushCount++;
            base.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCount++;
            }

            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            DisposeAsyncCount++;
            return base.DisposeAsync();
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class ThrowingReadStreamContent : HttpContent
    {
        public ThrowingReadStreamContent()
        {
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(Encoding.UTF8.GetBytes("{}")).AsTask();

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromException<Stream>(new InvalidOperationException("Cannot open stream."));

        protected override bool TryComputeLength(out long length)
        {
            length = 2L;
            return true;
        }
    }
}
