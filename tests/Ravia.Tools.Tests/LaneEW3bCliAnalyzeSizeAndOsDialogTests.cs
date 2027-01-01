using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Diagnostics;
using Ravia.Testing.Devices;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("LaneEW3bNonParallel")]
public sealed class LaneEW3bCliAnalyzeSizeAndOsDialogTests
{
    private sealed class FakeCliRunner(Func<string, IReadOnlyList<string>, ProcessCommandResult> handler) : IProcessCommandRunner
    {
        public List<(string FileName, IReadOnlyList<string> Args)> Invocations { get; } = new();

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            return Task.FromResult(handler(fileName, arguments));
        }
    }

    private sealed class FakeOsDialogRunner(
        Func<string, IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, OsDialogCommandOutput> handler) : IOsDialogCommandRunner
    {
        public List<(string FileName, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string>? Env)> Invocations { get; } = new();

        public Task<OsDialogCommandOutput> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environmentVariables = null,
            CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments, environmentVariables));
            return Task.FromResult(handler(fileName, arguments, environmentVariables));
        }
    }

    /// <summary>
    /// Builds a valid minimal 64-bit little-endian Mach-O binary containing two sections separated by a
    /// large 16 MiB virtual address gap plus LC_SYMTAB entries to verify strict section-end clamping!
    /// </summary>
    private static byte[] BuildSyntheticMachO64(bool includeSymbols, bool includeDiagnosticsLeak = false)
    {
        // Header (32 B) + LC_SEGMENT_64 (72 + 2*80 = 232 B) + optional LC_SYMTAB (24 B).
        int segCmdSize = 72 + (2 * 80);
        int symCmdSize = includeSymbols ? 24 : 0;
        int cmdsSize = segCmdSize + symCmdSize;
        int symTableOff = 512;
        int strTableOff = 1024;

        var strBuf = new List<byte> { 0 }; // strx 0 is empty string
        uint AddString(string s)
        {
            uint off = (uint)strBuf.Count;
            strBuf.AddRange(Encoding.ASCII.GetBytes(s));
            strBuf.Add(0);
            return off;
        }

        var symEntries = new List<(uint Strx, byte Sect, ulong Addr)>();
        if (includeSymbols)
        {
            // Section 1 (__TEXT,__text): [0x100000000 .. 0x100001000) -> 4096 bytes total.
            symEntries.Add((AddString("_ravia_gpu_render_frame"), 1, 0x100000000UL));
            // Duplicate alias at exact same address 0x100000000 must NOT double-count 1536 bytes!
            symEntries.Add((AddString("_ravia_gpu_render_frame_alias"), 1, 0x100000000UL));
            symEntries.Add((AddString("_Ravia_App_Render"), 1, 0x100000600UL)); // 0xA00 (2560 B) remaining in section 1!
            if (includeDiagnosticsLeak)
            {
                symEntries.Add((AddString("_RaviaDiagnosticsAgent_Attach"), 1, 0x100000E00UL));
            }

            // Section 2 (__DATA,__const): [0x101000000 .. 0x101000400) -> 1024 bytes, separated by a 16 MiB gap!
            symEntries.Add((AddString("_System_Globalization_Table"), 2, 0x101000000UL));
        }

        int totalSize = Math.Max(2048, strTableOff + strBuf.Count + 64);
        byte[] bin = new byte[totalSize];
        Span<byte> span = bin;

        // mach_header_64
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], 0xFEEDFACFu);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], 0x0100000Cu); // CPU_TYPE_ARM64
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..16], 2u); // MH_EXECUTE
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], includeSymbols ? 2u : 1u); // ncmds
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..24], (uint)cmdsSize);

        // LC_SEGMENT_64 at offset 32
        int p = 32;
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p, 4), 0x19u); // LC_SEGMENT_64
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 4, 4), (uint)segCmdSize);
        Encoding.ASCII.GetBytes("__TEXT").CopyTo(span.Slice(p + 8, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p + 64, 4), 2u); // nsects

        // Section 1: __TEXT,__text [0x100000000, size=4096]
        int s1 = p + 72;
        Encoding.ASCII.GetBytes("__text").CopyTo(span.Slice(s1, 16));
        Encoding.ASCII.GetBytes("__TEXT").CopyTo(span.Slice(s1 + 16, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s1 + 32, 8), 0x100000000UL);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s1 + 40, 8), 4096UL);

        // Section 2: __DATA,__const [0x101000000, size=1024] (16 MiB address gap after Section 1!)
        int s2 = s1 + 80;
        Encoding.ASCII.GetBytes("__const").CopyTo(span.Slice(s2, 16));
        Encoding.ASCII.GetBytes("__DATA").CopyTo(span.Slice(s2 + 16, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s2 + 32, 8), 0x101000000UL);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(s2 + 40, 8), 1024UL);

        if (includeSymbols)
        {
            int lcSym = p + segCmdSize;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym, 4), 0x02u); // LC_SYMTAB
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 4, 4), 24u);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 8, 4), (uint)symTableOff);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 12, 4), (uint)symEntries.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 16, 4), (uint)strTableOff);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(lcSym + 20, 4), (uint)strBuf.Count);

            int sp = symTableOff;
            foreach ((uint strx, byte sect, ulong addr) in symEntries)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(sp, 4), strx);
                span[sp + 4] = 0x0F; // N_SECT | N_EXT
                span[sp + 5] = sect;
                BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(sp + 8, 8), addr);
                sp += 16;
            }

            strBuf.CopyTo(bin, strTableOff);
        }

        return bin;
    }

    [Fact]
    public async Task AnalyzeSize_ParsesMachO64_ClampsSymbolDeltasToOwningSection_DetectsHintsAndMstat()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-analyze-size-" + Guid.NewGuid().ToString("N"));
        string appBundle = Path.Combine(tempDir, "Demo.app");
        string macOsDir = Path.Combine(appBundle, "Contents", "MacOS");
        string fwDir = Path.Combine(appBundle, "Contents", "Frameworks");
        Directory.CreateDirectory(macOsDir);
        Directory.CreateDirectory(fwDir);

        try
        {
            string binPath = Path.Combine(macOsDir, "DemoApp");
            await File.WriteAllBytesAsync(binPath, BuildSyntheticMachO64(includeSymbols: true, includeDiagnosticsLeak: true));
            // Duplicate sidecar libravia_native.dylib copies to trigger deduplication hint.
            await File.WriteAllBytesAsync(Path.Combine(macOsDir, "libravia_native.dylib"), new byte[128]);
            await File.WriteAllBytesAsync(Path.Combine(fwDir, "libravia_native.dylib"), new byte[128]);

            // Use a real compiled .dll in test output directory as a valid ECMA-335 .mstat metadata fixture.
            string mstatFixture = typeof(ComponentHost).Assembly.Location;

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var runner = new FakeCliRunner(static (_, _) => new ProcessCommandResult(1, string.Empty, "unused"));

            int code = await RaviaCliApp.RunAsync(
                ["analyze-size", appBundle, "--mstat", mstatFixture, "--top", "10", "--json"],
                stdout,
                stderr,
                runner: runner);

            Assert.Equal(0, code);
            Assert.Equal(string.Empty, stderr.ToString());

            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Contains("Mach-O 64-bit (arm64)", root.GetProperty("format").GetString());
            Assert.False(root.GetProperty("isStripped").GetBoolean());

            // Verify exact section sizes AND zero cross-section gap inflation!
            JsonElement topSyms = root.GetProperty("topSymbols");
            var symSizes = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (JsonElement s in topSyms.EnumerateArray())
            {
                symSizes[s.GetProperty("name").GetString()!] = s.GetProperty("sizeBytes").GetInt64();
            }

            // _ravia_gpu_render_frame: 0x600 - 0x0 = 1536 bytes; its alias at 0x100000000 must NOT be double-counted!
            Assert.Equal(1536L, symSizes["_ravia_gpu_render_frame"]);
            Assert.False(symSizes.ContainsKey("_ravia_gpu_render_frame_alias"));
            // Total attributed symbol bytes across Section 1 (4096) + Section 2 (1024) == exactly 5120 B!
            long totalBucketBytes = root.GetProperty("buckets").EnumerateArray().Sum(static b => b.GetProperty("sizeBytes").GetInt64());
            Assert.Equal(5120L, totalBucketBytes);
            // _Ravia_App_Render: 0xE00 - 0x600 = 2048 bytes.
            Assert.Equal(2048L, symSizes["_Ravia_App_Render"]);
            // _RaviaDiagnosticsAgent_Attach: clamped strictly to section 1 end (0x1000 - 0xE00 = 512 B, NOT 16 MiB!).
            Assert.Equal(512L, symSizes["_RaviaDiagnosticsAgent_Attach"]);
            // _System_Globalization_Table: clamped strictly to section 2 end (1024 B).
            Assert.Equal(1024L, symSizes["_System_Globalization_Table"]);

            // Verify .mstat PEReader metadata extraction.
            JsonElement mstat = root.GetProperty("mstat");
            Assert.True(mstat.GetProperty("typeCount").GetInt32() > 10);
            Assert.True(mstat.GetProperty("methodCount").GetInt32() > 50);

            // Verify actionable hints (Release diagnostics leak, duplicate libravia_native, InvariantGlobalization).
            List<string> hints = root.GetProperty("hints").EnumerateArray().Select(static h => h.GetString()!).ToList();
            Assert.Contains(hints, static h => h.Contains("Ravia.Diagnostics", StringComparison.Ordinal));
            Assert.Contains(hints, static h => h.Contains("Duplicate native core libraries", StringComparison.Ordinal));
            Assert.Contains(hints, static h => h.Contains("InvariantGlobalization", StringComparison.Ordinal));

            // Verify stripped Mach-O binary still reports exact LC_SEGMENT_64 section sizes!
            string strippedPath = Path.Combine(tempDir, "StrippedBin");
            await File.WriteAllBytesAsync(strippedPath, BuildSyntheticMachO64(includeSymbols: false));
            using var strippedOut = new StringWriter();
            using var strippedErr = new StringWriter();
            int strippedCode = await RaviaCliApp.RunAsync(
                ["analyze-size", strippedPath, "--json"],
                strippedOut,
                strippedErr,
                runner: runner);
            Assert.Equal(0, strippedCode);
            using JsonDocument strippedDoc = JsonDocument.Parse(strippedOut.ToString());
            Assert.True(strippedDoc.RootElement.GetProperty("isStripped").GetBoolean());
            Assert.Equal(2, strippedDoc.RootElement.GetProperty("sections").GetArrayLength());

            // Verify overflowing Fat Mach-O slice header (uint wrap: 0xFFFFFFF0 + 0x40) does NOT crash!
            byte[] badFat = new byte[64];
            BinaryPrimitives.WriteUInt32BigEndian(badFat.AsSpan(0, 4), 0xCAFEBABEu);
            BinaryPrimitives.WriteUInt32BigEndian(badFat.AsSpan(4, 4), 1u);
            BinaryPrimitives.WriteUInt32BigEndian(badFat.AsSpan(8, 4), 0x0100000Cu);
            BinaryPrimitives.WriteUInt32BigEndian(badFat.AsSpan(16, 4), 0xFFFFFFF0u);
            BinaryPrimitives.WriteUInt32BigEndian(badFat.AsSpan(20, 4), 0x00000040u);
            string badFatPath = Path.Combine(tempDir, "BadFatBin");
            await File.WriteAllBytesAsync(badFatPath, badFat);
            using var fatOut = new StringWriter();
            using var fatErr = new StringWriter();
            int fatCode = await RaviaCliApp.RunAsync(["analyze-size", badFatPath, "--json"], fatOut, fatErr, runner: runner);
            Assert.Equal(0, fatCode);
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
    public async Task OsDialogAutomator_AndCliDialogCommand_HandleAndroidUiAutomator_IosSimctl_ExitCodes_AndInjectionGuards()
    {
        // 1. Realistic Android permissioncontroller XML with a preceding non-clickable TextView title containing "Allow":
        //    --label "Allow" MUST tap the clickable Button (540, 1280), NEVER the non-clickable title TextView (540, 360)!
        const string androidTitleAndButtonDump =
            "UI hierchary dumped to: /dev/tty\n" +
            "<?xml version='1.0' encoding='UTF-8' standalone='yes' ?>" +
            "<hierarchy rotation=\"0\">" +
            "<node class=\"android.widget.TextView\" clickable=\"false\" text=\"Allow DemoApp to take pictures and record video?\" bounds=\"[40,300][1040,420]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"While using the app\" resource-id=\"com.android.permissioncontroller:id/permission_allow_foreground_only_button\" bounds=\"[140,1000][940,1160]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"Allow\" resource-id=\"com.android.permissioncontroller:id/permission_allow_button\" bounds=\"[140,1200][940,1360]\" />" +
            "<node class=\"android.widget.Button\" clickable=\"true\" text=\"Don't allow\" resource-id=\"com.android.permissioncontroller:id/permission_deny_button\" bounds=\"[140,1400][940,1520]\" />" +
            "</hierarchy>";

        Assert.True(OsDialogAutomator.TryFindAndroidDialogButton(
            androidTitleAndButtonDump,
            OsDialogAction.Allow,
            explicitLabel: "Allow",
            out string explicitMatched,
            out int explicitX,
            out int explicitY));
        Assert.Equal("Allow", explicitMatched);
        Assert.Equal(540, explicitX);
        Assert.Equal(1280, explicitY);

        const string androidDump =
            "UI hierchary dumped to: /dev/tty\n" +
            "<?xml version='1.0' encoding='UTF-8' standalone='yes' ?>" +
            "<hierarchy rotation=\"0\">" +
            "<node text=\"While using the app\" resource-id=\"com.android.permissioncontroller:id/permission_allow_foreground_only_button\" bounds=\"[140,1200][940,1360]\" />" +
            "<node text=\"Don't allow\" resource-id=\"com.android.permissioncontroller:id/permission_deny_button\" bounds=\"[140,1400][940,1520]\" />" +
            "</hierarchy>";

        var androidRunner = new FakeCliRunner((_, args) =>
        {
            if (args.Contains("uiautomator"))
            {
                return new ProcessCommandResult(0, androidDump, string.Empty);
            }

            if (args.Contains("tap"))
            {
                return new ProcessCommandResult(0, string.Empty, string.Empty);
            }

            return new ProcessCommandResult(1, string.Empty, "unexpected");
        });

        using var outAndroid = new StringWriter();
        using var errAndroid = new StringWriter();
        int androidCode = await RaviaCliApp.RunAsync(
            ["devices", "dialog", "--platform", "android", "--action", "while-using", "--device", "emulator-5554", "--json"],
            outAndroid,
            errAndroid,
            runner: androidRunner);

        Assert.Equal(0, androidCode);
        using (JsonDocument doc = JsonDocument.Parse(outAndroid.ToString()))
        {
            Assert.True(doc.RootElement.GetProperty("handled").GetBoolean());
            Assert.Equal("uiautomator-tap", doc.RootElement.GetProperty("strategy").GetString());
            Assert.Equal("While using the app", doc.RootElement.GetProperty("matchedButtonLabel").GetString());
            Assert.Equal(540, doc.RootElement.GetProperty("tapX").GetInt32());
            Assert.Equal(1280, doc.RootElement.GetProperty("tapY").GetInt32());
        }

        // 2. iOS simctl privacy grant fast path -> exit 0.
        var iosRunner = new FakeCliRunner((file, args) =>
            file == "xcrun" && args.Contains("privacy") && args.Contains("grant")
                ? new ProcessCommandResult(0, string.Empty, string.Empty)
                : new ProcessCommandResult(1, string.Empty, "err"));

        using var outIos = new StringWriter();
        using var errIos = new StringWriter();
        int iosCode = await RaviaCliApp.RunAsync(
            ["devices", "dialog", "--platform", "ios", "--action", "allow", "--bundle", "dev.raviaui.m3a", "--service", "camera", "--device", "booted", "--json"],
            outIos,
            errIos,
            runner: iosRunner);

        Assert.Equal(0, iosCode);
        using (JsonDocument doc = JsonDocument.Parse(outIos.ToString()))
        {
            Assert.True(doc.RootElement.GetProperty("handled").GetBoolean());
            Assert.Equal("simctl-privacy-grant", doc.RootElement.GetProperty("strategy").GetString());
        }

        // 3. Unhandled dialog MUST return exit code 1 (and still emit valid JSON when --json is passed)!
        using var outUnhandled = new StringWriter();
        using var errUnhandled = new StringWriter();
        int unhandledCode = await RaviaCliApp.RunAsync(
            ["devices", "dialog", "--platform", "ios", "--action", "allow", "--json"],
            outUnhandled,
            errUnhandled,
            runner: iosRunner);

        Assert.Equal(1, unhandledCode);
        using (JsonDocument doc = JsonDocument.Parse(outUnhandled.ToString()))
        {
            Assert.False(doc.RootElement.GetProperty("handled").GetBoolean());
            Assert.Equal("ios-unconfigured", doc.RootElement.GetProperty("strategy").GetString());
        }

        // 4. Leading '-' flag injection & shell metacharacters MUST be rejected with exit code 2!
        foreach (string badDevice in new[] { "-e", "--malicious", "dev;rm -rf /", "dev$(whoami)" })
        {
            using var badOut = new StringWriter();
            using var badErr = new StringWriter();
            int badCode = await RaviaCliApp.RunAsync(
                ["devices", "dialog", "--platform", "android", "--action", "allow", "--device", badDevice],
                badOut,
                badErr,
                runner: androidRunner);
            Assert.Equal(2, badCode);
            Assert.NotEmpty(badErr.ToString());
        }

        // 5. Direct OsDialogAutomator iOS XCUITest xctestrun passes TEST_RUNNER_RAVIA_DIALOG_ACTION env var!
        var xcRunner = new FakeOsDialogRunner((file, args, env) =>
            file == "xcodebuild" && args.Contains("-xctestrun") && env is not null && env["TEST_RUNNER_RAVIA_DIALOG_ACTION"] == "Allow"
                ? new OsDialogCommandOutput(0, "Test Suite Passed", string.Empty)
                : new OsDialogCommandOutput(1, string.Empty, "missing env"));
        var automator = new OsDialogAutomator(xcRunner);
        OsDialogResult xcRes = await automator.HandlePermissionDialogAsync(new OsDialogRequest
        {
            Platform = OsDialogPlatform.Ios,
            Action = OsDialogAction.Allow,
            DeviceId = "booted",
            XcTestRunPath = "/tmp/RaviaSpringBoard.xctestrun",
            ButtonLabel = "Allow",
        });
        Assert.True(xcRes.Handled);
        Assert.Equal("xcuitest-springboard", xcRes.Strategy);
    }

    [Fact]
    public async Task ProcessOsDialogCommandRunner_KillsSubprocessTreeOnCancellation()
    {
        var runner = new OsDialogAutomator.ProcessOsDialogCommandRunner();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        var sw = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync("node", ["-e", "setTimeout(() => {}, 30000)"], ct: cts.Token));

        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Subprocess should be killed promptly on cancel, took {sw.Elapsed}.");
    }

    [Fact]
    public async Task GenerateLlmsTxt_EmitsDeterministicCanonicalOutputWithResolvedSnippets()
    {
        string repoRoot = FindRepoRoot();
        string scriptPath = Path.Combine(repoRoot, "learn", "scripts", "generate-llms-txt.mjs");
        Assert.True(File.Exists(scriptPath), $"Missing {scriptPath}");

        string out1 = Path.Combine(Path.GetTempPath(), "ravia-llms-1-" + Guid.NewGuid().ToString("N"));
        string out2 = Path.Combine(Path.GetTempPath(), "ravia-llms-2-" + Guid.NewGuid().ToString("N"));
        string fixtureDir = Path.Combine(Path.GetTempPath(), "ravia-llms-fix-" + Guid.NewGuid().ToString("N"));
        try
        {
            await RunNodeScriptAsync(scriptPath, ["--out", out1]);
            await RunNodeScriptAsync(scriptPath, ["--out", out2]);

            string idx1 = await File.ReadAllTextAsync(Path.Combine(out1, "llms.txt"));
            string idx2 = await File.ReadAllTextAsync(Path.Combine(out2, "llms.txt"));
            string full1 = await File.ReadAllTextAsync(Path.Combine(out1, "llms-full.txt"));
            string full2 = await File.ReadAllTextAsync(Path.Combine(out2, "llms-full.txt"));

            Assert.Equal(idx1, idx2);
            Assert.Equal(full1, full2);
            Assert.Contains("https://ravia-ui.github.io/ravia/llms-full.txt", idx1);
            Assert.Contains("https://ravia-ui.github.io/ravia/guides/devtools-profilers-and-mobile-hud/", idx1);
            Assert.DoesNotContain("[!code-", full1);
            Assert.Contains("RaviaDiagnosticsRegistry.WrapHttpHandler", full1);

            // Regression #11: root-relative link rewriting, API subdir fallback, --schema injection & missing --schema failure!
            Directory.CreateDirectory(Path.Combine(fixtureDir, "docs", "guides"));
            Directory.CreateDirectory(Path.Combine(fixtureDir, "docs", "api", "Ravia.Diagnostics"));
            await File.WriteAllTextAsync(
                Path.Combine(fixtureDir, "docs", "guides", "sample.md"),
                "---\ntitle: Sample Guide\ndescription: Test\n---\nSee [Intro](/guides/intro/)\n\n```md\n[CodeLink](/do-not-rewrite/)\n```\n");
            await File.WriteAllTextAsync(
                Path.Combine(fixtureDir, "docs", "api", "Ravia.Diagnostics", "index.md"),
                "# Ravia.Diagnostics\n");
            string schemaPath = Path.Combine(fixtureDir, "schema.json");
            await File.WriteAllTextAsync(
                schemaPath,
                """{"primitives":[{"name":"Row"},{"name":"Text"}],"utilityTokens":[{"token":"px-4"}]}""");

            string fixOut = Path.Combine(fixtureDir, "out");
            await RunNodeScriptAsync(scriptPath, ["--docs", Path.Combine(fixtureDir, "docs"), "--out", fixOut, "--schema", schemaPath]);
            string fixIdx = await File.ReadAllTextAsync(Path.Combine(fixOut, "llms.txt"));
            string fixFull = await File.ReadAllTextAsync(Path.Combine(fixOut, "llms-full.txt"));

            Assert.Contains("https://ravia-ui.github.io/ravia/api/Ravia.Diagnostics/", fixIdx);
            Assert.Contains("Row, Text", fixIdx);
            Assert.Contains("[Intro](https://ravia-ui.github.io/ravia/guides/intro/)", fixFull);
            Assert.Contains("[CodeLink](/do-not-rewrite/)", fixFull);

            // Missing explicit --schema must exit non-zero!
            int missingSchemaExit = await RunNodeScriptReturningExitCodeAsync(
                scriptPath,
                ["--docs", Path.Combine(fixtureDir, "docs"), "--out", fixOut, "--schema", Path.Combine(fixtureDir, "does-not-exist.json")]);
            Assert.NotEqual(0, missingSchemaExit);
        }
        finally
        {
            if (Directory.Exists(out1)) Directory.Delete(out1, recursive: true);
            if (Directory.Exists(out2)) Directory.Delete(out2, recursive: true);
            if (Directory.Exists(fixtureDir)) Directory.Delete(fixtureDir, recursive: true);
        }
    }

    private static async Task<int> RunNodeScriptReturningExitCodeAsync(string scriptPath, IReadOnlyList<string> extraArgs)
    {
        var psi = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(scriptPath);
        foreach (string a in extraArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start node.");
        _ = await proc.StandardOutput.ReadToEndAsync();
        _ = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return proc.ExitCode;
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "learn", "scripts", "generate-llms-txt.mjs")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Could not locate RaviaUi worktree root containing learn/scripts/generate-llms-txt.mjs.");
    }

    private static async Task RunNodeScriptAsync(string scriptPath, IReadOnlyList<string> extraArgs)
    {
        var psi = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(scriptPath);
        foreach (string a in extraArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start node.");
        string stdout = await proc.StandardOutput.ReadToEndAsync();
        string stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        Assert.True(proc.ExitCode == 0, $"node generate-llms-txt.mjs failed ({proc.ExitCode}): {stderr}\n{stdout}");
    }
}
