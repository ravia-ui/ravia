using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneEW2PackageMacOsTests
{
    private const string SampleSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
          <rect x="16" y="16" width="224" height="224" rx="48" fill="#34D399" />
        </svg>
        """;

    // ── Must-Fail #3: Bundle Assembly, Info.plist, Icons, SemVer & Unsafe Inputs ──────────────────

    [Fact]
    public async Task PackageMacOsCommand_AssemblesBundleInfoPlistIconsSemVerAndRejectsUnsafeInputs()
    {
        string temp = CreateTempDir("mf3");
        try
        {
            string projDir = Path.Combine(temp, "MyProject");
            string publishDir = Path.Combine(temp, "publish");
            string outDir = Path.Combine(temp, "out");
            Directory.CreateDirectory(projDir);
            Directory.CreateDirectory(publishDir);

            string svgPath = Path.Combine(projDir, "icon.svg");
            File.WriteAllText(svgPath, SampleSvg);

            string csprojPath = Path.Combine(projDir, "MyApp.Desktop.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <AssemblyName>MyApp.Desktop</AssemblyName>
                    <ApplicationTitle>My Custom App</ApplicationTitle>
                    <ApplicationId>com.example.mycustomapp</ApplicationId>
                    <Version>0.1.0-alpha.3+build99</Version>
                  </PropertyGroup>
                </Project>
                """);

            // Release NativeAOT-like publish output (no MyApp.Desktop.dll) with junk files that must NOT leak
            File.WriteAllBytes(Path.Combine(publishDir, "MyApp.Desktop"), [0xCF, 0xFA, 0xED, 0xFE]);
            File.WriteAllText(Path.Combine(publishDir, "MyApp.Desktop.pdb"), "pdb");
            File.WriteAllText(Path.Combine(publishDir, "MyApp.Desktop.xml"), "<doc/>");
            File.WriteAllText(Path.Combine(publishDir, "MyApp.Desktop.dbg"), "dbg");
            Directory.CreateDirectory(Path.Combine(publishDir, "MyApp.Desktop.dSYM"));
            File.WriteAllText(Path.Combine(publishDir, "MyApp.Desktop.dSYM", "dwarf"), "dwarf");
            File.WriteAllBytes(Path.Combine(publishDir, "libravia_native.dylib"), [1, 2, 3, 4]);

            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var runner = CreateNoOpMacOsRunner();
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--project", csprojPath,
                    "--publish-dir", publishDir,
                    "--icon", svgPath,
                    "--url-scheme", "myapp",
                    "--usage-description", "NSCameraUsageDescription=Scan QR=codes & tags",
                    "--out", outDir,
                    "--no-sign",
                    "--json",
                ],
                stdout,
                stderr,
                null,
                null,
                runner,
                macEnv,
                static () => new StubPngRasterizer());

            Assert.Equal(0, exitCode);
            string appDir = Path.Combine(outDir, "My Custom App.app");
            Assert.True(Directory.Exists(appDir));

            string exePath = Path.Combine(appDir, "Contents", "MacOS", "MyApp.Desktop");
            Assert.True(File.Exists(exePath));
            if (!OperatingSystem.IsWindows())
            {
                UnixFileMode mode = File.GetUnixFileMode(exePath);
                Assert.True((mode & UnixFileMode.UserExecute) != 0);
                Assert.True((mode & UnixFileMode.GroupExecute) != 0);
                Assert.True((mode & UnixFileMode.OtherExecute) != 0);
            }

            // Junk files & stray AOT libravia_native.dylib must NOT leak
            Assert.False(File.Exists(Path.Combine(appDir, "Contents", "MacOS", "MyApp.Desktop.pdb")));
            Assert.False(File.Exists(Path.Combine(appDir, "Contents", "MacOS", "MyApp.Desktop.xml")));
            Assert.False(File.Exists(Path.Combine(appDir, "Contents", "MacOS", "MyApp.Desktop.dbg")));
            Assert.False(Directory.Exists(Path.Combine(appDir, "Contents", "MacOS", "MyApp.Desktop.dSYM")));
            Assert.False(File.Exists(Path.Combine(appDir, "Contents", "MacOS", "libravia_native.dylib")));
            Assert.False(File.Exists(Path.Combine(appDir, "Contents", "Frameworks", "libravia_native.dylib")));

            // PkgInfo == APPL????
            Assert.Equal("APPL????", File.ReadAllText(Path.Combine(appDir, "Contents", "PkgInfo")));

            // Info.plist verification
            XDocument plist = AssetsGenerator.LoadPlistXmlSafe(Path.Combine(appDir, "Contents", "Info.plist"));
            string plistText = File.ReadAllText(Path.Combine(appDir, "Contents", "Info.plist"));
            Assert.Contains("<!DOCTYPE plist", plistText, StringComparison.Ordinal);
            XElement dict = plist.Root!.Element("dict")!;
            Assert.Equal("MyApp.Desktop", ReadPlistKey(dict, "CFBundleExecutable"));
            Assert.Equal("My Custom App", ReadPlistKey(dict, "CFBundleName"));
            Assert.Equal("My Custom App", ReadPlistKey(dict, "CFBundleDisplayName"));
            Assert.Equal("com.example.mycustomapp", ReadPlistKey(dict, "CFBundleIdentifier"));
            Assert.Equal("0.1.0", ReadPlistKey(dict, "CFBundleShortVersionString"));
            Assert.Equal("AppIcon", ReadPlistKey(dict, "CFBundleIconFile"));
            Assert.Equal("Scan QR=codes & tags", ReadPlistKey(dict, "NSCameraUsageDescription"));
            Assert.Contains("<string>myapp</string>", plistText, StringComparison.Ordinal);

            // Rasterized AppIcon.icns must be valid standard macOS ICNS
            string icnsPath = Path.Combine(appDir, "Contents", "Resources", "AppIcon.icns");
            Assert.True(File.Exists(icnsPath));
            Assert.True(IcnsWriter.ValidateStandardMacOsIcns(File.ReadAllBytes(icnsPath), out string? icnsErr), icnsErr);

            // Unsafe path traversal inputs rejected with exit 2
            string[] badNames = ["../escape", "bad/name", "bad\\name", "bad:name", ".hidden", "-leadingdash"];
            foreach (string bad in badNames)
            {
                int badAppCode = await RaviaCliApp.RunAsync(
                    ["package", "macos", "--publish-dir", publishDir, "--app-name", bad, "--executable", "MyApp.Desktop", "--no-sign", "--out", outDir],
                    new StringWriter(),
                    new StringWriter(),
                    null,
                    null,
                    runner,
                    macEnv,
                    null);
                Assert.Equal(2, badAppCode);

                int badExeCode = await RaviaCliApp.RunAsync(
                    ["package", "macos", "--publish-dir", publishDir, "--app-name", "GoodApp", "--executable", bad, "--no-sign", "--out", outDir],
                    new StringWriter(),
                    new StringWriter(),
                    null,
                    null,
                    runner,
                    macEnv,
                    null);
                Assert.Equal(2, badExeCode);
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ── Must-Fail #4: XCFramework Slicing, Symlinks, Mach-O Rewriting & LC_SYMTAB Alignment ──────

    [Fact]
    public async Task PackageMacOsCommand_ExtractsXcframeworkPreservesSymlinksRewritesMachOAndAlignsLinkedit()
    {
        string temp = CreateTempDir("mf4");
        try
        {
            string publishDir = Path.Combine(temp, "publish");
            string outDir = Path.Combine(temp, "out");
            string externalLibDir = Path.Combine(temp, "extlibs");
            Directory.CreateDirectory(publishDir);
            Directory.CreateDirectory(externalLibDir);

            // Main executable + pre-aligned dylib + unaligned synthetic Mach-O dylib + incomplete .framework
            byte[] misalignedMachO = BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 4);
            File.WriteAllBytes(Path.Combine(publishDir, "Space App"), misalignedMachO);
            File.WriteAllBytes(Path.Combine(publishDir, "libalreadyaligned.dylib"), BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 0));
            File.WriteAllBytes(Path.Combine(publishDir, "libmoved.dylib"), misalignedMachO);
            File.WriteAllBytes(Path.Combine(externalLibDir, "libabsdep.dylib"), BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 0));

            // Incomplete .framework lacking Info.plist (like RaviaCameraApple.framework)
            string incompleteFw = Path.Combine(publishDir, "RaviaCameraApple.framework");
            Directory.CreateDirectory(incompleteFw);
            File.WriteAllBytes(Path.Combine(incompleteFw, "RaviaCameraApple"), [0x00, 0x01, 0x02]);

            // Dynamic XCFramework with ios + maccatalyst + macos-arm64 versioned .framework with relative symlinks
            string dynXcfw = CreateSampleXcframework(temp, "DemoDynamic.xcframework", includeMacOs: true, isStaticArchive: false);
            // Static .a XCFramework (must be skipped with diagnostic, never staged into Contents/Frameworks)
            string staticXcfw = CreateSampleXcframework(temp, "DemoStatic.xcframework", includeMacOs: true, isStaticArchive: true);

            var calls = new List<(string File, string[] Args)>();
            var runner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                string[] arr = args.ToArray();
                calls.Add((file, arr));

                if (file == "otool" && arr.Length >= 4 && arr[0] == "-l" && arr[1] == "-arch" && arr[2] == "arm64")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "cmd LC_RPATH\n  path @executable_path (offset 12)\n", ""));
                }

                if (file == "otool" && arr.Length >= 4 && arr[0] == "-D" && arr[1] == "-arch" && arr[2] == "arm64")
                {
                    string target = arr[3];
                    if (target.EndsWith("Space App", StringComparison.Ordinal))
                    {
                        // MH_EXECUTE has empty install ID (only header line!)
                        return Task.FromResult(new ProcessCommandResult(0, target + ":\n", ""));
                    }

                    if (target.EndsWith("libalreadyaligned.dylib", StringComparison.Ordinal))
                    {
                        // Already has exact @rpath/libalreadyaligned.dylib -> install_name_tool -id MUST NOT run!
                        return Task.FromResult(new ProcessCommandResult(0, target + ":\n@rpath/libalreadyaligned.dylib\n", ""));
                    }

                    return Task.FromResult(new ProcessCommandResult(0, target + ":\n/old/build/path/" + Path.GetFileName(target) + "\n", ""));
                }

                if (file == "otool" && arr.Length >= 4 && arr[0] == "-L" && arr[1] == "-arch" && arr[2] == "arm64")
                {
                    string target = arr[3];
                    if (target.EndsWith("Space App", StringComparison.Ordinal))
                    {
                        string absDep = Path.Combine(externalLibDir, "libabsdep.dylib");
                        // First dependency line MUST NOT be dropped (MH_EXECUTE!), plus spaces in path
                        string outText =
                            $"{target}:\n" +
                            $"\t@executable_path/libmoved.dylib (compatibility version 1.0.0, current version 1.0.0)\n" +
                            $"\t@loader_path/RaviaCameraApple.framework/RaviaCameraApple (compatibility version 1.0.0, current version 1.0.0)\n" +
                            $"\t{absDep} (compatibility version 1.0.0, current version 1.0.0)\n" +
                            "\t/System/Library/Frameworks/Cocoa.framework/Versions/A/Cocoa (compatibility version 1.0.0, current version 23.0.0)\n" +
                            "\t/usr/lib/libSystem.B.dylib (compatibility version 1.0.0, current version 1345.0.0)\n";
                        return Task.FromResult(new ProcessCommandResult(0, outText, ""));
                    }

                    if (target.EndsWith("DemoDynamic", StringComparison.Ordinal))
                    {
                        string outText =
                            $"{target}:\n" +
                            "\t/old/build/path/DemoDynamic (compatibility version 1.0.0, current version 1.0.0)\n" +
                            "\t@loader_path/Helpers/libinner.dylib (compatibility version 1.0.0, current version 1.0.0)\n" +
                            "\t@executable_path/libmoved.dylib (compatibility version 1.0.0, current version 1.0.0)\n";
                        return Task.FromResult(new ProcessCommandResult(0, outText, ""));
                    }

                    return Task.FromResult(new ProcessCommandResult(0, target + ":\n\t/usr/lib/libSystem.B.dylib (compatibility version 1.0.0, current version 1345.0.0)\n", ""));
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });

            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--publish-dir", publishDir,
                    "--app-name", "Ravia M3a",
                    "--executable", "Space App",
                    "--bundle-id", "dev.raviaui.test.mf4",
                    "--framework", dynXcfw,
                    "--framework", staticXcfw,
                    "--out", outDir,
                    "--json",
                ],
                stdout,
                stderr,
                null,
                null,
                runner,
                macEnv,
                null);

            Assert.Equal(0, exitCode);
            string appDir = Path.Combine(outDir, "Ravia M3a.app");
            string fwDir = Path.Combine(appDir, "Contents", "Frameworks");

            // 1. Dynamic macOS slice staged, static .a skipped with warning
            Assert.True(Directory.Exists(Path.Combine(fwDir, "DemoDynamic.framework")));
            Assert.False(File.Exists(Path.Combine(fwDir, "libdemostatic.a")));
            Assert.Contains("static .a", stderr.ToString(), StringComparison.OrdinalIgnoreCase);

            // 2. Versioned .framework symlinks preserved (NOT dereferenced!)
            string currentLink = Path.Combine(fwDir, "DemoDynamic.framework", "Versions", "Current");
            Assert.Equal("A", new DirectoryInfo(currentLink).LinkTarget);
            string binLink = Path.Combine(fwDir, "DemoDynamic.framework", "DemoDynamic");
            Assert.Equal("Versions/Current/DemoDynamic", new FileInfo(binLink).LinkTarget);

            // 3. Incomplete .framework repaired with FMWK Info.plist
            string repairedPlistPath = Path.Combine(fwDir, "RaviaCameraApple.framework", "Info.plist");
            Assert.True(File.Exists(repairedPlistPath));
            XDocument repairedDoc = AssetsGenerator.LoadPlistXmlSafe(repairedPlistPath);
            Assert.Equal("FMWK", ReadPlistKey(repairedDoc.Root!.Element("dict")!, "CFBundlePackageType"));

            // 4. Mach-O rpath added, redundant -id NOT run for libalreadyaligned.dylib, refs rewritten cleanly
            Assert.Contains(calls, c => c.File == "install_name_tool" && c.Args[0] == "-add_rpath" && c.Args[1] == "@executable_path/../Frameworks");
            Assert.DoesNotContain(calls, c => c.File == "install_name_tool" && c.Args[0] == "-id" && c.Args[2].EndsWith("libalreadyaligned.dylib", StringComparison.Ordinal));
            Assert.Contains(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1] == "@executable_path/libmoved.dylib" && c.Args[2] == "@rpath/libmoved.dylib");
            Assert.Contains(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1] == "@loader_path/RaviaCameraApple.framework/RaviaCameraApple" && c.Args[2] == "@rpath/RaviaCameraApple.framework/RaviaCameraApple");
            Assert.Contains(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1].EndsWith("libabsdep.dylib", StringComparison.Ordinal) && c.Args[2] == "@rpath/libabsdep.dylib");
            // System & intra-framework @loader_path/ refs untouched
            Assert.DoesNotContain(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1].StartsWith("/System/Library/", StringComparison.Ordinal));
            Assert.DoesNotContain(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1].StartsWith("/usr/lib/", StringComparison.Ordinal));
            Assert.DoesNotContain(calls, c => c.File == "install_name_tool" && c.Args[0] == "-change" && c.Args[1] == "@loader_path/Helpers/libinner.dylib");

            // 5. LC_SYMTAB.stroff aligned to 8-byte boundary on mutated Mach-O binaries!
            AssertStroffAligned8(Path.Combine(appDir, "Contents", "MacOS", "Space App"));
            AssertStroffAligned8(Path.Combine(fwDir, "libmoved.dylib"));

            // 6. --no-sign MUST skip ALL install_name_tool mutations
            calls.Clear();
            int noSignCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "NoSignApp", "--executable", "Space App", "--no-sign", "--out", outDir],
                new StringWriter(),
                new StringWriter(),
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(0, noSignCode);
            Assert.DoesNotContain(calls, c => c.File == "install_name_tool");

            // 7. Duplicate non-identical dylib basename collision fails cleanly
            string dupDir = Path.Combine(temp, "dup");
            Directory.CreateDirectory(dupDir);
            string dupLib = Path.Combine(dupDir, "libmoved.dylib");
            File.WriteAllBytes(dupLib, [0xDE, 0xAD, 0xBE, 0xEF, 0x01]);
            var dupErr = new StringWriter();
            int dupCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "DupApp", "--executable", "Space App", "--framework", dupLib, "--no-sign", "--out", outDir],
                new StringWriter(),
                dupErr,
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(1, dupCode);
            Assert.Contains("collision", dupErr.ToString(), StringComparison.OrdinalIgnoreCase);

            // 8. Symlink escaping framework boundary rejected
            string badFw = Path.Combine(temp, "Evil.framework");
            Directory.CreateDirectory(badFw);
            File.CreateSymbolicLink(Path.Combine(badFw, "Escape"), "../../../etc/passwd");
            var evilErr = new StringWriter();
            int evilCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "EvilApp", "--executable", "Space App", "--framework", badFw, "--no-sign", "--out", outDir],
                new StringWriter(),
                evilErr,
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(1, evilCode);
            Assert.Contains("escapes boundary", evilErr.ToString(), StringComparison.OrdinalIgnoreCase);

            // 9. iOS-only / MacCatalyst-only XCFramework rejected
            string iosOnlyXcfw = CreateSampleXcframework(temp, "IosOnly.xcframework", includeMacOs: false, isStaticArchive: false);
            int iosOnlyCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "IosOnlyApp", "--executable", "Space App", "--framework", iosOnlyXcfw, "--no-sign", "--out", outDir],
                new StringWriter(),
                new StringWriter(),
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(1, iosOnlyCode);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ── Must-Fail #5: Inside-Out Signing, Rollback, JIT Guard & Unsafe Notarize Rejection ────────

    [Fact]
    public async Task PackageMacOsCommand_SignsInsideOutVerifiesRollsBackAndRejectsUnsafeNotarizeOrJitArgs()
    {
        string temp = CreateTempDir("mf5");
        try
        {
            string publishDir = Path.Combine(temp, "publish");
            string outDir = Path.Combine(temp, "out");
            Directory.CreateDirectory(publishDir);
            File.WriteAllBytes(Path.Combine(publishDir, "MyApp"), [0x01, 0x02]);
            File.WriteAllBytes(Path.Combine(publishDir, "MyApp.dll"), [0x03, 0x04]); // Non-AOT CoreCLR Debug marker!
            File.WriteAllBytes(Path.Combine(publishDir, "libalpha.dylib"), [0x05]);
            string fw = Path.Combine(publishDir, "Alpha.framework");
            Directory.CreateDirectory(fw);
            File.WriteAllBytes(Path.Combine(fw, "Alpha"), [0x06]);

            string entNoJit = Path.Combine(temp, "ent-nojit.plist");
            File.WriteAllText(entNoJit, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0"><dict><key>com.apple.security.network.client</key><true/></dict></plist>
                """);

            string p8Path = Path.Combine(temp, "AuthKey_TEST123.p8");
            File.WriteAllText(p8Path, "-----BEGIN PRIVATE KEY-----\nDUMMY\n-----END PRIVATE KEY-----\n");

            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();

            // 1. Inside-out codesign order + Developer ID --options runtime --timestamp + --entitlements + Debug JIT warning
            var signedTargets = new List<(string Target, string[] Args)>();
            var signRunner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                string[] arr = args.ToArray();
                if (file == "codesign" && arr.Contains("--sign"))
                {
                    signedTargets.Add((arr[^1], arr));
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int code = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--publish-dir", publishDir,
                    "--app-name", "SignedApp",
                    "--executable", "MyApp",
                    "--configuration", "Debug",
                    "--sign", "Developer ID Application: Acme Corp (TEAM1234)",
                    "--entitlements", entNoJit,
                    "--out", outDir,
                    "--json",
                ],
                stdout,
                stderr,
                null,
                null,
                signRunner,
                macEnv,
                null);

            Assert.Equal(0, code);
            int idxDylib = signedTargets.FindIndex(t => t.Target.EndsWith("libalpha.dylib", StringComparison.Ordinal));
            int idxFw = signedTargets.FindIndex(t => t.Target.EndsWith("Alpha.framework", StringComparison.Ordinal));
            int idxApp = signedTargets.FindIndex(t => !t.Target.Contains(Path.DirectorySeparatorChar + "Contents" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.True(idxDylib >= 0 && idxFw > idxDylib && idxApp == signedTargets.Count - 1 && idxApp > idxFw, "Expected strict inside-out codesign order: *.dylib -> *.framework -> outer .app");
            Assert.Contains("--options", signedTargets[idxApp].Args);
            Assert.Contains("runtime", signedTargets[idxApp].Args);
            Assert.Contains("--timestamp", signedTargets[idxApp].Args);
            Assert.Contains("--entitlements", signedTargets[idxApp].Args);
            Assert.Contains("com.apple.security.cs.allow-jit", stderr.ToString(), StringComparison.Ordinal);

            // 2. Failed codesign rolls back staging dir and leaves NO partial .app
            var failingSignRunner = new LaneEW2DoctorTests.DelegateProcessRunner((file, _, _) =>
            {
                if (file == "codesign")
                {
                    return Task.FromResult(new ProcessCommandResult(1, "", "errSecInternalComponent"));
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });

            string rollbackOut = Path.Combine(temp, "rollback-out");
            int failCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "BrokenApp", "--executable", "MyApp", "--out", rollbackOut],
                new StringWriter(),
                new StringWriter(),
                null,
                null,
                failingSignRunner,
                macEnv,
                null);
            Assert.Equal(1, failCode);
            Assert.False(Directory.Exists(Path.Combine(rollbackOut, "BrokenApp.app")));
            Assert.Empty(Directory.GetDirectories(rollbackOut, "*.staging.*"));

            // 3. Reject unsafe/invalid notarization flags with exit 2
            string[][] badNotarizeInvocations =
            [
                // Ad-hoc '-' cannot be notarized
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--sign", "-", "--notarize", "--notary-profile", "P"],
                // --no-sign cannot be notarized
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--no-sign", "--notarize", "--notary-profile", "P"],
                // Missing credentials
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--sign", "Developer ID Application: X", "--notarize"],
                // Mixed profile + key
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--sign", "Developer ID Application: X", "--notarize", "--notary-profile", "P", "--notary-key", p8Path, "--notary-key-id", "KID"],
                // Legacy unsafe flags explicitly rejected (Path B zero-argv policy)
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--password", "secret"],
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--password-env", "MY_PASS"],
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--apple-id", "dev@example.com"],
                // --pkg + --notarize without --installer-sign
                ["package", "macos", "--publish-dir", publishDir, "--executable", "MyApp", "--sign", "Developer ID Application: X", "--notarize", "--notary-profile", "P", "--pkg"],
            ];

            foreach (string[] badArgs in badNotarizeInvocations)
            {
                int rejectCode = await RaviaCliApp.RunAsync(badArgs, new StringWriter(), new StringWriter(), null, null, signRunner, macEnv, null);
                Assert.Equal(2, rejectCode);
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ── Must-Fail #6: Path B Notarize + Staple + DMG + PKG Ordering & Locked 22-Field JSON ───────

    [Fact]
    public async Task PackageMacOsCommand_OrchestratesPathBNotarizeStapleDmgAndPkgAndEmitsValidJson()
    {
        string temp = CreateTempDir("mf6");
        try
        {
            string publishDir = Path.Combine(temp, "publish");
            string outDir = Path.Combine(temp, "out");
            Directory.CreateDirectory(publishDir);
            File.WriteAllBytes(Path.Combine(publishDir, "MyApp"), [0x01, 0x02]);
            string p8Path = Path.Combine(temp, "AuthKey_ABC123.p8");
            File.WriteAllText(p8Path, "-----BEGIN PRIVATE KEY-----\nDUMMY\n-----END PRIVATE KEY-----\n");

            string? capturedComponentPlistContent = null;
            string? capturedTempZip = null;
            string? capturedTempPlist = null;
            string? capturedDmgStage = null;
            string? capturedPkgRoot = null;
            bool applicationsSymlinkSeenInDmgStage = false;
            var trace = new List<(string File, string[] Args)>();

            var runner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                string[] arr = args.ToArray();
                trace.Add((file, arr));

                // Never allow secrets on argv
                Assert.DoesNotContain("--password", arr);
                Assert.DoesNotContain("--apple-id", arr);

                if (file == "ditto" && arr.Length == 5 && arr[0] == "-c")
                {
                    capturedTempZip = arr[4];
                    File.WriteAllBytes(capturedTempZip, [0x50, 0x4B, 0x03, 0x04]);
                }
                else if (file == "ditto" && arr.Length == 2)
                {
                    MacOsBundleBuilder.CopyDirectoryPreservingSymlinks(arr[0], arr[1], arr[0]);
                }
                else if (file == "hdiutil" && arr[0] == "create")
                {
                    int srcIdx = Array.IndexOf(arr, "-srcfolder");
                    capturedDmgStage = arr[srcIdx + 1];
                    string appsLink = Path.Combine(capturedDmgStage, "Applications");
                    applicationsSymlinkSeenInDmgStage = string.Equals(new FileInfo(appsLink).LinkTarget, "/Applications", StringComparison.Ordinal);
                    File.WriteAllBytes(arr[^1], [0x01, 0x02]);
                }
                else if (file == "pkgbuild")
                {
                    int rootIdx = Array.IndexOf(arr, "--root");
                    Assert.True(rootIdx >= 0, "pkgbuild must use --root when paired with --component-plist.");
                    Assert.DoesNotContain("--component", arr);
                    capturedPkgRoot = arr[rootIdx + 1];
                    Assert.True(Directory.Exists(Path.Combine(capturedPkgRoot, "Acme App.app")));
                    int plistIdx = Array.IndexOf(arr, "--component-plist");
                    capturedTempPlist = arr[plistIdx + 1];
                    capturedComponentPlistContent = File.ReadAllText(capturedTempPlist);
                    File.WriteAllBytes(arr[^1], [0x03, 0x04]);
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });

            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // Run with App Store Connect JWT (.p8) + --dmg + --pkg
            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--publish-dir", publishDir,
                    "--app-name", "Acme App",
                    "--executable", "MyApp",
                    "--bundle-id", "com.acme.app",
                    "--sign", "Developer ID Application: Acme Corp (TEAM1234)",
                    "--installer-sign", "Developer ID Installer: Acme Corp (TEAM1234)",
                    "--notarize",
                    "--notary-key", p8Path,
                    "--notary-key-id", "ABC123",
                    "--notary-issuer", "00000000-0000-0000-0000-000000000000",
                    "--dmg",
                    "--pkg",
                    "--out", outDir,
                    "--json",
                ],
                stdout,
                stderr,
                null,
                null,
                runner,
                macEnv,
                null);

            Assert.Equal(0, exitCode);
            Assert.True(applicationsSymlinkSeenInDmgStage);
            Assert.NotNull(capturedComponentPlistContent);
            Assert.Contains("<key>BundleIsRelocatable</key>", capturedComponentPlistContent, StringComparison.Ordinal);
            Assert.Contains("<false/>", capturedComponentPlistContent, StringComparison.Ordinal);
            Assert.Contains("<string>Acme App.app</string>", capturedComponentPlistContent, StringComparison.Ordinal);

            // Temp artifacts must be cleaned up!
            Assert.False(File.Exists(capturedTempZip));
            Assert.False(File.Exists(capturedTempPlist));
            Assert.False(Directory.Exists(capturedDmgStage));
            Assert.False(Directory.Exists(capturedPkgRoot));

            // Verify strict ordering: app ditto zip -> notarytool(zip) -> stapler(app) -> hdiutil(dmg) -> codesign(dmg) -> notarytool(dmg) -> stapler(dmg) -> pkgbuild -> notarytool(pkg) -> stapler(pkg)
            int idxZip = trace.FindIndex(c => c.File == "ditto" && c.Args[0] == "-c");
            int idxNotarizeApp = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "notarytool" && c.Args[2].EndsWith(".zip", StringComparison.Ordinal));
            int idxStapleApp = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "stapler" && c.Args[2].EndsWith("Acme App.app", StringComparison.Ordinal));
            int idxHdiutil = trace.FindIndex(c => c.File == "hdiutil" && c.Args[0] == "create");
            int idxNotarizeDmg = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "notarytool" && c.Args[2].EndsWith("Acme App.dmg", StringComparison.Ordinal));
            int idxStapleDmg = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "stapler" && c.Args[2].EndsWith("Acme App.dmg", StringComparison.Ordinal));
            int idxPkgbuild = trace.FindIndex(c => c.File == "pkgbuild");
            int idxNotarizePkg = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "notarytool" && c.Args[2].EndsWith("Acme App.pkg", StringComparison.Ordinal));
            int idxStaplePkg = trace.FindIndex(c => c.File == "xcrun" && c.Args[0] == "stapler" && c.Args[2].EndsWith("Acme App.pkg", StringComparison.Ordinal));

            Assert.True(idxZip >= 0 && idxZip < idxNotarizeApp && idxNotarizeApp < idxStapleApp);
            Assert.True(idxStapleApp < idxHdiutil && idxHdiutil < idxNotarizeDmg && idxNotarizeDmg < idxStapleDmg);
            Assert.True(idxStapleApp < idxPkgbuild && idxPkgbuild < idxNotarizePkg && idxNotarizePkg < idxStaplePkg);
            Assert.Contains("--key", trace[idxNotarizeApp].Args);
            Assert.Contains("--key-id", trace[idxNotarizeApp].Args);
            Assert.Contains("--issuer", trace[idxNotarizeApp].Args);
            Assert.Contains("--root", trace[idxPkgbuild].Args);
            Assert.Contains("--identifier", trace[idxPkgbuild].Args);
            Assert.Contains("com.acme.app", trace[idxPkgbuild].Args);
            Assert.Contains("--version", trace[idxPkgbuild].Args);
            Assert.Contains("--sign", trace[idxPkgbuild].Args);
            Assert.Contains("Developer ID Installer: Acme Corp (TEAM1234)", trace[idxPkgbuild].Args);

            // Verify all 22 locked PackageMacOsReport JSON fields
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            string[] lockedFields =
            [
                "schemaVersion", "appName", "bundleIdentifier", "executable", "shortVersion", "buildVersion",
                "rid", "configuration", "appBundlePath", "dmgPath", "pkgPath", "iconBundled", "signed",
                "signingIdentity", "hardenedRuntime", "verified", "notarized", "stapled",
                "bundledFrameworks", "bundledDylibs", "warnings", "exitCode",
            ];
            foreach (string field in lockedFields)
            {
                Assert.True(root.TryGetProperty(field, out _), $"Locked PackageMacOsReport JSON field '{field}' is missing.");
            }

            Assert.True(root.GetProperty("notarized").GetBoolean());
            Assert.True(root.GetProperty("stapled").GetBoolean());

            // Also verify Keychain profile mode (--notary-profile)
            trace.Clear();
            int profileCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--publish-dir", publishDir,
                    "--app-name", "ProfileApp",
                    "--executable", "MyApp",
                    "--sign", "Developer ID Application: Acme Corp (TEAM1234)",
                    "--notarize",
                    "--notary-profile", "AC_PROFILE",
                    "--out", outDir,
                ],
                new StringWriter(),
                new StringWriter(),
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(0, profileCode);
            Assert.Contains(trace, c => c.File == "xcrun" && c.Args[0] == "notarytool" && c.Args.Contains("--keychain-profile") && c.Args.Contains("AC_PROFILE"));

            // Verify hdiutil Resource busy hint
            var busyRunner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                if (file == "ditto" && args.Count == 2)
                {
                    MacOsBundleBuilder.CopyDirectoryPreservingSymlinks(args[0], args[1], args[0]);
                }

                if (file == "hdiutil")
                {
                    return Task.FromResult(new ProcessCommandResult(1, "", "hdiutil: create failed - Resource busy"));
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });
            var busyErr = new StringWriter();
            int busyCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", publishDir, "--app-name", "Busy App", "--executable", "MyApp", "--dmg", "--out", outDir],
                new StringWriter(),
                busyErr,
                null,
                null,
                busyRunner,
                macEnv,
                null);
            Assert.Equal(1, busyCode);
            Assert.Contains("hdiutil detach \"/Volumes/Busy App\"", busyErr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ── Must-Fail #7: Templates (Single & Split) Metadata Resolution & Dry-Run Packaging ─────────

    [Fact]
    public async Task RaviaAppTemplates_SingleAndSplit_ResolvePackageMetadataAndDryRunCleanly()
    {
        string repoRoot = FindRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string temp = CreateTempDir("mf7");
        try
        {
            // 1. Single-project template
            string singleProj = Path.Combine(templateRoot, "RaviaStarterApp", "RaviaStarterApp.csproj");
            Assert.True(File.Exists(singleProj));
            string singleCsprojText = File.ReadAllText(singleProj);
            Assert.Contains("<ApplicationTitle>", singleCsprojText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationId>", singleCsprojText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationDisplayVersion>", singleCsprojText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationVersion>", singleCsprojText, StringComparison.Ordinal);

            string singleStub = Path.Combine(temp, "single-pub");
            string singleOut = Path.Combine(temp, "single-out");
            Directory.CreateDirectory(singleStub);
            File.WriteAllBytes(Path.Combine(singleStub, "RaviaStarterApp"), [0x01, 0x02]);

            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var runner = CreateNoOpMacOsRunner();
            var singleOutWriter = new StringWriter();
            int singleCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--project", singleProj, "--publish-dir", singleStub, "--no-sign", "--out", singleOut, "--json"],
                singleOutWriter,
                new StringWriter(),
                null,
                null,
                runner,
                macEnv,
                null);
            Assert.Equal(0, singleCode);
            using (JsonDocument sDoc = JsonDocument.Parse(singleOutWriter.ToString()))
            {
                Assert.Equal("RaviaStarterApp", sDoc.RootElement.GetProperty("appName").GetString());
                Assert.Equal("RaviaStarterApp", sDoc.RootElement.GetProperty("executable").GetString());
                Assert.Equal("com.companyname.raviastarterapp", sDoc.RootElement.GetProperty("bundleIdentifier").GetString());
                Assert.Equal("1.0.0", sDoc.RootElement.GetProperty("shortVersion").GetString());
                Assert.Equal("1", sDoc.RootElement.GetProperty("buildVersion").GetString());
                Assert.True(sDoc.RootElement.GetProperty("iconBundled").GetBoolean());
            }

            // 2. Materialize Split/ workspace matching template.json source mappings (including .iOS and .Android heads!)
            string splitWorkspace = Path.Combine(temp, "split-ws");
            string sharedDir = Path.Combine(splitWorkspace, "RaviaStarterApp.Shared");
            string desktopDir = Path.Combine(splitWorkspace, "RaviaStarterApp.Desktop");
            string iosDir = Path.Combine(splitWorkspace, "RaviaStarterApp.iOS");
            string androidDir = Path.Combine(splitWorkspace, "RaviaStarterApp.Android");
            Directory.CreateDirectory(Path.Combine(sharedDir, "Assets"));
            Directory.CreateDirectory(desktopDir);
            Directory.CreateDirectory(iosDir);
            Directory.CreateDirectory(androidDir);

            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.Split.slnx"),
                Path.Combine(splitWorkspace, "RaviaStarterApp.slnx"));
            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared", "RaviaStarterApp.Shared.csproj"),
                Path.Combine(sharedDir, "RaviaStarterApp.Shared.csproj"));
            File.Copy(
                Path.Combine(templateRoot, "RaviaStarterApp", "Assets", "app-icon.svg"),
                Path.Combine(sharedDir, "Assets", "app-icon.svg"));
            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop", "RaviaStarterApp.Desktop.csproj"),
                Path.Combine(desktopDir, "RaviaStarterApp.Desktop.csproj"));
            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "RaviaStarterApp.iOS.csproj"),
                Path.Combine(iosDir, "RaviaStarterApp.iOS.csproj"));
            File.Copy(
                Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android", "RaviaStarterApp.Android.csproj"),
                Path.Combine(androidDir, "RaviaStarterApp.Android.csproj"));
            File.Copy(
                Path.Combine(templateRoot, "RaviaStarterApp", "Platforms", "Desktop", "AppIcon.icns"),
                Path.Combine(desktopDir, "AppIcon.icns"));

            string splitDesktopText = File.ReadAllText(Path.Combine(desktopDir, "RaviaStarterApp.Desktop.csproj"));
            Assert.Contains("<ApplicationTitle>", splitDesktopText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationId>", splitDesktopText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationDisplayVersion>", splitDesktopText, StringComparison.Ordinal);
            Assert.Contains("<ApplicationVersion>", splitDesktopText, StringComparison.Ordinal);

            string splitStub = Path.Combine(temp, "split-pub");
            string splitOut = Path.Combine(temp, "split-out");
            Directory.CreateDirectory(splitStub);
            File.WriteAllBytes(Path.Combine(splitStub, "RaviaStarterApp.Desktop"), [0x01, 0x02]);

            foreach (string splitEntryPoint in new[]
            {
                Path.Combine(splitWorkspace, "RaviaStarterApp.slnx"),
                Path.Combine(sharedDir, "RaviaStarterApp.Shared.csproj"),
            })
            {
                var splitOutWriter = new StringWriter();
                int splitCode = await RaviaCliApp.RunAsync(
                    ["package", "macos", "--project", splitEntryPoint, "--publish-dir", splitStub, "--no-sign", "--out", splitOut, "--json"],
                    splitOutWriter,
                    new StringWriter(),
                    null,
                    null,
                    runner,
                    macEnv,
                    null);
                Assert.Equal(0, splitCode);
                using JsonDocument spDoc = JsonDocument.Parse(splitOutWriter.ToString());
                // AppName MUST be "RaviaStarterApp" while CFBundleExecutable MUST be "RaviaStarterApp.Desktop" (never .Android/.iOS)!
                Assert.Equal("RaviaStarterApp", spDoc.RootElement.GetProperty("appName").GetString());
                Assert.Equal("RaviaStarterApp.Desktop", spDoc.RootElement.GetProperty("executable").GetString());
                Assert.Equal("com.companyname.raviastarterapp", spDoc.RootElement.GetProperty("bundleIdentifier").GetString());
                Assert.Equal("1.0.0", spDoc.RootElement.GetProperty("shortVersion").GetString());
                Assert.Equal("1", spDoc.RootElement.GetProperty("buildVersion").GetString());
                Assert.True(spDoc.RootElement.GetProperty("iconBundled").GetBoolean());
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ── Must-Fail #8: Live macOS Debug-Staged M3a Signed .app Verification (make ci-safe) ────────

    [Fact]
    public async Task PackageMacOsCommand_LiveMacOsM3aBundle_PassesCodesignVerifyAndUnlocksNotifications()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string m3aCsproj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "Ravia.Samples.M3a.csproj");
        string m3aBinDir = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "bin", "Debug", "net11.0");
        string m3aExe = Path.Combine(m3aBinDir, "Ravia.Samples.M3a");

        if (!File.Exists(m3aExe))
        {
            ProcessCommandResult buildRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["build", m3aCsproj, "-c", "Debug", "--no-restore", "-nr:false"]);
            if (buildRes.ExitCode != 0)
            {
                buildRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                    "dotnet",
                    ["build", m3aCsproj, "-c", "Debug", "-nr:false"]);
            }

            Assert.Equal(0, buildRes.ExitCode);
        }

        Assert.True(File.Exists(m3aExe), $"Expected Debug AppHost binary at '{m3aExe}'.");

        // 1. Unbundled binary MUST return exit 1 (RequiresAppBundle / IsSupported == false)
        ProcessCommandResult unbundledProbe = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
            m3aExe,
            ["--check-bundle"]);
        Assert.Equal(1, unbundledProbe.ExitCode);
        Assert.Contains("bundle-notifications-supported=false", unbundledProbe.StandardOutput, StringComparison.Ordinal);

        string tempOut = CreateTempDir("mf8");
        try
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--project", m3aCsproj,
                    "--publish-dir", m3aBinDir,
                    "--configuration", "Debug",
                    "--pkg",
                    "--out", tempOut,
                    "--json",
                ],
                stdout,
                stderr);

            Assert.True(exitCode == 0, $"ravia package macos failed (exit {exitCode}): {stderr}");

            string appPath = Path.Combine(tempOut, "Ravia M3a.app");
            string pkgPath = Path.Combine(tempOut, "Ravia M3a.pkg");
            string bundledExe = Path.Combine(appPath, "Contents", "MacOS", "Ravia.Samples.M3a");
            string bundledIcns = Path.Combine(appPath, "Contents", "Resources", "AppIcon.icns");

            Assert.True(Directory.Exists(appPath));
            Assert.True(File.Exists(pkgPath) && new FileInfo(pkgPath).Length > 0, "Expected live macOS pkgbuild to emit Ravia M3a.pkg.");
            Assert.True(File.Exists(bundledExe));
            Assert.True(File.Exists(bundledIcns));
            Assert.True(IcnsWriter.ValidateStandardMacOsIcns(File.ReadAllBytes(bundledIcns), out string? icnsErr), icnsErr);

            // Real codesign --verify --deep --strict
            ProcessCommandResult verifyRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "codesign",
                ["--verify", "--deep", "--strict", "--verbose=2", appPath]);
            Assert.True(verifyRes.ExitCode == 0, verifyRes.StandardError);

            // Real otool -l MUST contain @executable_path/../Frameworks
            ProcessCommandResult otoolRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "otool",
                ["-l", bundledExe]);
            Assert.Equal(0, otoolRes.ExitCode);
            Assert.Contains("@executable_path/../Frameworks", otoolRes.StandardOutput, StringComparison.Ordinal);

            // Bundled binary MUST return exit 0 (bundle-notifications-supported=true)!
            ProcessCommandResult bundledProbe = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                bundledExe,
                ["--check-bundle"]);
            Assert.Equal(0, bundledProbe.ExitCode);
            Assert.Contains("bundle-notifications-supported=true", bundledProbe.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(tempOut);
        }
    }

    [Fact]
    public async Task PackageCommand_RoutingHelpAndM9Targets_ReturnExpectedExitCodes()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "--help"], stdout, stderr));
        Assert.Contains("ravia package macos", stdout.ToString(), StringComparison.Ordinal);

        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "macos", "--help"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package", "windows"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package", "linux"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package", "unknown"], new StringWriter(), stderr));
    }

    [Fact]
    public async Task PackageMacOsCommand_ReviewRegressions_FatMachOSymlinksCollisionsCodesignAndSecretRedaction()
    {
        string temp = CreateTempDir("rev-reg");
        try
        {
            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var noOpRunner = CreateNoOpMacOsRunner();

            // 1. --password=SECRET / --password-env=VAR / --apple-id=X rejected with exit 2 and ZERO secret echo to stderr
            foreach (string badFlag in new[] { "--password=SUPER_SECRET_999", "--password-env=SECRET_ENV_VAR", "--apple-id=user@secret.test" })
            {
                var err = new StringWriter();
                int rc = await RaviaCliApp.RunAsync(["package", "macos", badFlag], new StringWriter(), err, null, null, noOpRunner, macEnv, null);
                Assert.Equal(2, rc);
                Assert.DoesNotContain("SUPER_SECRET_999", err.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("SECRET_ENV_VAR", err.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("user@secret.test", err.ToString(), StringComparison.Ordinal);
            }

            // 2. StripSemVerForPlist handles leading '-' / '+'
            Assert.Equal("1.0.0", MacOsBundleBuilder.StripSemVerForPlist("-alpha"));
            Assert.Equal("1.0.0", MacOsBundleBuilder.StripSemVerForPlist("+build"));

            // 3. Universal FAT_MAGIC (0xCAFEBABE) Mach-O alignment aligns misaligned arm64 slice & preserves x86_64 slice
            byte[] arm64Misaligned = BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 4);
            byte[] x86Aligned = BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 0);
            BinaryPrimitives.WriteUInt32LittleEndian(x86Aligned.AsSpan(4, 4), 0x01000007); // CPU_TYPE_X86_64
            string fatPath = Path.Combine(temp, "libuniversal.dylib");
            File.WriteAllBytes(fatPath, BuildSyntheticFatMachO(arm64Misaligned, x86Aligned));
            await MacOsMachOAndFrameworks.AlignMachO64LinkeditStroffAsync(fatPath, noOpRunner, CancellationToken.None);
            byte[] repacked = File.ReadAllBytes(fatPath);
            Assert.Equal(0xCAFEBABEu, BinaryPrimitives.ReadUInt32BigEndian(repacked.AsSpan(0, 4)));
            uint slice0Off = BinaryPrimitives.ReadUInt32BigEndian(repacked.AsSpan(8 + 8, 4));
            uint slice0Size = BinaryPrimitives.ReadUInt32BigEndian(repacked.AsSpan(8 + 12, 4));
            uint slice0Stroff = BinaryPrimitives.ReadUInt32LittleEndian(repacked.AsSpan((int)slice0Off + 32 + 72 + 16, 4));
            Assert.Equal(0u, slice0Stroff % 8);
            Assert.Equal((uint)arm64Misaligned.Length + 4u, slice0Size);

            // Truncated Mach-O header safely ignored without throwing
            string truncatedPath = Path.Combine(temp, "truncated.dylib");
            byte[] truncBytes = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(truncBytes.AsSpan(0, 4), 0xFEEDFACF);
            BinaryPrimitives.WriteUInt32LittleEndian(truncBytes.AsSpan(16, 4), 5);
            BinaryPrimitives.WriteUInt32LittleEndian(truncBytes.AsSpan(20, 4), 500);
            File.WriteAllBytes(truncatedPath, truncBytes);
            await MacOsMachOAndFrameworks.AlignMachO64LinkeditStroffAsync(truncatedPath, noOpRunner, CancellationToken.None);
            Assert.Equal(40, File.ReadAllBytes(truncatedPath).Length);

            // 4. --executable fallback for AppName when --project is omitted + incomplete versioned my_crate.framework repair
            string pubDir = Path.Combine(temp, "pub-fallback");
            string outDir = Path.Combine(temp, "out-fallback");
            Directory.CreateDirectory(pubDir);
            File.WriteAllBytes(Path.Combine(pubDir, "CustomBin"), BuildSyntheticMachO64(0));
            File.WriteAllBytes(Path.Combine(pubDir, "createdump"), BuildSyntheticMachO64(0)); // Native Mach-O helper!
            File.WriteAllBytes(Path.Combine(pubDir, "CustomBin.dll"), [0x4D, 0x5A, 0x90, 0x00]); // Managed PE DLL

            // Incomplete versioned framework with underscore in name and nested dylib behind Versions/Current -> A symlink
            string versionedFw = Path.Combine(pubDir, "my_crate.framework");
            Directory.CreateDirectory(Path.Combine(versionedFw, "Versions", "A", "Helpers"));
            File.WriteAllBytes(Path.Combine(versionedFw, "Versions", "A", "my_crate"), [0x01, 0x02]);
            File.WriteAllBytes(Path.Combine(versionedFw, "Versions", "A", "Helpers", "libnested.dylib"), [0x03, 0x04]);
            Directory.CreateSymbolicLink(Path.Combine(versionedFw, "Versions", "Current"), "A");
            File.CreateSymbolicLink(Path.Combine(versionedFw, "my_crate"), "Versions/Current/my_crate");

            var signCalls = new List<string[]>();
            var signCaptureRunner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                if (file == "codesign" && args.Contains("--sign"))
                {
                    signCalls.Add(args.ToArray());
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });

            // 4a. Ad-hoc --sign - --hardened-runtime MUST NOT pass --timestamp; versioned nested dylib signed ONLY ONCE
            var jsonOut = new StringWriter();
            int adHocCode = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", pubDir, "--executable", "CustomBin", "--sign", "-", "--hardened-runtime", "--out", outDir, "--json"],
                jsonOut,
                new StringWriter(),
                null,
                null,
                signCaptureRunner,
                macEnv,
                null);
            Assert.Equal(0, adHocCode);
            using (JsonDocument doc = JsonDocument.Parse(jsonOut.ToString()))
            {
                Assert.Equal("CustomBin", doc.RootElement.GetProperty("appName").GetString());
                Assert.Equal("CustomBin", doc.RootElement.GetProperty("executable").GetString());
            }

            Assert.All(signCalls, args => Assert.DoesNotContain("--timestamp", args));
            Assert.Equal(1, signCalls.Count(args => args[^1].EndsWith("libnested.dylib", StringComparison.Ordinal)));
            string[] createdumpSign = Assert.Single(signCalls, args => args[^1].EndsWith("createdump", StringComparison.Ordinal));
            Assert.Contains("--options", createdumpSign);
            Assert.Contains("runtime", createdumpSign);
            string[] managedDllSign = Assert.Single(signCalls, args => args[^1].EndsWith("CustomBin.dll", StringComparison.Ordinal));
            Assert.DoesNotContain("--options", managedDllSign);

            // Repaired versioned framework has sanitized bundle ID ('my-crate') AND top-level Resources symlink
            string repairedFwDir = Path.Combine(outDir, "CustomBin.app", "Contents", "Frameworks", "my_crate.framework");
            string repairedPlist = Path.Combine(repairedFwDir, "Versions", "Current", "Resources", "Info.plist");
            Assert.True(File.Exists(repairedPlist));
            Assert.Contains(".framework.my-crate</string>", File.ReadAllText(repairedPlist), StringComparison.Ordinal);
            Assert.Equal("Versions/Current/Resources", new DirectoryInfo(Path.Combine(repairedFwDir, "Resources")).LinkTarget);

            // 5. Symlink boundary regressions: absolute symlink, framework-to-publish escape, runtimes/ dir symlink escape
            string absPub = Path.Combine(temp, "pub-abssym");
            Directory.CreateDirectory(Path.Combine(absPub, "BadAbs.framework"));
            File.WriteAllBytes(Path.Combine(absPub, "App"), [0x01]);
            File.WriteAllText(Path.Combine(absPub, "BadAbs.framework", "real.txt"), "ok");
            File.CreateSymbolicLink(
                Path.Combine(absPub, "BadAbs.framework", "abslink"),
                Path.Combine(absPub, "BadAbs.framework", "real.txt"));
            Assert.Equal(1, await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", absPub, "--executable", "App", "--no-sign", "--out", outDir],
                new StringWriter(), new StringWriter(), null, null, noOpRunner, macEnv, null));

            string fwEscapePub = Path.Combine(temp, "pub-fwesc");
            Directory.CreateDirectory(Path.Combine(fwEscapePub, "Esc.framework"));
            File.WriteAllBytes(Path.Combine(fwEscapePub, "App"), [0x01]);
            File.WriteAllText(Path.Combine(fwEscapePub, "sibling.txt"), "secret");
            File.CreateSymbolicLink(Path.Combine(fwEscapePub, "Esc.framework", "leak"), "../sibling.txt");
            Assert.Equal(1, await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", fwEscapePub, "--executable", "App", "--no-sign", "--out", outDir],
                new StringWriter(), new StringWriter(), null, null, noOpRunner, macEnv, null));

            string runtimesEscapePub = Path.Combine(temp, "pub-rtesc");
            string outsideDir = Path.Combine(temp, "outside-secret");
            Directory.CreateDirectory(Path.Combine(runtimesEscapePub, "runtimes"));
            Directory.CreateDirectory(outsideDir);
            File.WriteAllText(Path.Combine(outsideDir, "secret.txt"), "nope");
            File.WriteAllBytes(Path.Combine(runtimesEscapePub, "App"), [0x01]);
            Directory.CreateSymbolicLink(Path.Combine(runtimesEscapePub, "runtimes", "evil"), "../../outside-secret");
            Assert.Equal(1, await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", runtimesEscapePub, "--executable", "App", "--no-sign", "--out", outDir],
                new StringWriter(), new StringWriter(), null, null, noOpRunner, macEnv, null));

            // 6. Transitive otool -L non-identical dylib collision MUST fail instead of silently aliasing
            string colPub = Path.Combine(temp, "pub-col");
            string extColDir = Path.Combine(temp, "ext-col");
            Directory.CreateDirectory(colPub);
            Directory.CreateDirectory(extColDir);
            File.WriteAllBytes(Path.Combine(colPub, "App"), [0x01, 0x02]);
            File.WriteAllBytes(Path.Combine(colPub, "libdup.dylib"), [0xAA, 0xBB]);
            string extDup = Path.Combine(extColDir, "libdup.dylib");
            File.WriteAllBytes(extDup, [0xCC, 0xDD, 0xEE]);
            var colRunner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) =>
            {
                if (file == "otool" && args[0] == "-L" && args[^1].EndsWith("App", StringComparison.Ordinal))
                {
                    return Task.FromResult(new ProcessCommandResult(0, $"{args[^1]}:\n\t{extDup} (compatibility version 1.0.0, current version 1.0.0)\n", ""));
                }

                return Task.FromResult(new ProcessCommandResult(0, "", ""));
            });
            var colErr = new StringWriter();
            int colRc = await RaviaCliApp.RunAsync(
                ["package", "macos", "--publish-dir", colPub, "--executable", "App", "--out", outDir],
                new StringWriter(), colErr, null, null, colRunner, macEnv, null);
            Assert.Equal(1, colRc);
            Assert.Contains("collision", colErr.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static byte[] BuildSyntheticFatMachO(byte[] slice0, byte[] slice1)
    {
        // FAT_MAGIC (0xCAFEBABE), 2 slices aligned to 2^12 (4096) bytes
        const uint alignShift = 12;
        const uint page = 1u << (int)alignShift;
        uint off0 = page;
        uint off1 = ((off0 + (uint)slice0.Length + page - 1u) / page) * page;
        byte[] fat = new byte[off1 + slice1.Length];
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(0, 4), 0xCAFEBABE);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(4, 4), 2);
        // fat_arch[0] arm64
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(8, 4), 0x0100000C);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(12, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(16, 4), off0);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(20, 4), (uint)slice0.Length);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(24, 4), alignShift);
        // fat_arch[1] x86_64
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(28, 4), 0x01000007);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(32, 4), 3);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(36, 4), off1);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(40, 4), (uint)slice1.Length);
        BinaryPrimitives.WriteUInt32BigEndian(fat.AsSpan(44, 4), alignShift);

        Buffer.BlockCopy(slice0, 0, fat, (int)off0, slice0.Length);
        Buffer.BlockCopy(slice1, 0, fat, (int)off1, slice1.Length);
        return fat;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────

    private static IProcessCommandRunner CreateNoOpMacOsRunner() =>
        new LaneEW2DoctorTests.DelegateProcessRunner((_, _, _) => Task.FromResult(new ProcessCommandResult(0, "", "")));

    private static string CreateSampleXcframework(string root, string name, bool includeMacOs, bool isStaticArchive)
    {
        string xcfw = Path.Combine(root, name);
        Directory.CreateDirectory(xcfw);

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">");
        sb.AppendLine("<plist version=\"1.0\"><dict><key>AvailableLibraries</key><array>");

        // iOS slice
        sb.AppendLine("""
            <dict>
              <key>LibraryIdentifier</key><string>ios-arm64</string>
              <key>LibraryPath</key><string>DemoIos.framework</string>
              <key>SupportedArchitectures</key><array><string>arm64</string></array>
              <key>SupportedPlatform</key><string>ios</string>
            </dict>
            <dict>
              <key>LibraryIdentifier</key><string>ios-arm64-maccatalyst</string>
              <key>LibraryPath</key><string>DemoCatalyst.framework</string>
              <key>SupportedArchitectures</key><array><string>arm64</string></array>
              <key>SupportedPlatform</key><string>ios</string>
              <key>SupportedPlatformVariant</key><string>maccatalyst</string>
            </dict>
            """);

        if (includeMacOs)
        {
            if (isStaticArchive)
            {
                string sliceDir = Path.Combine(xcfw, "macos-arm64");
                Directory.CreateDirectory(sliceDir);
                File.WriteAllBytes(Path.Combine(sliceDir, "libdemostatic.a"), [0x21, 0x3C, 0x61, 0x72, 0x63, 0x68, 0x3E, 0x0A]);
                sb.AppendLine("""
                    <dict>
                      <key>LibraryIdentifier</key><string>macos-arm64</string>
                      <key>LibraryPath</key><string>libdemostatic.a</string>
                      <key>SupportedArchitectures</key><array><string>arm64</string></array>
                      <key>SupportedPlatform</key><string>macos</string>
                    </dict>
                    """);
            }
            else
            {
                string fwRoot = Path.Combine(xcfw, "macos-arm64", "DemoDynamic.framework");
                string verA = Path.Combine(fwRoot, "Versions", "A");
                Directory.CreateDirectory(Path.Combine(verA, "Resources"));
                Directory.CreateDirectory(Path.Combine(verA, "Helpers"));
                File.WriteAllBytes(Path.Combine(verA, "DemoDynamic"), BuildSyntheticMachO64(stroffOffsetFromSymtabEnd: 0));
                File.WriteAllBytes(Path.Combine(verA, "Helpers", "libinner.dylib"), [0x01, 0x02]);
                File.WriteAllText(Path.Combine(verA, "Resources", "Info.plist"), "<plist version=\"1.0\"><dict><key>CFBundlePackageType</key><string>FMWK</string></dict></plist>");

                Directory.CreateSymbolicLink(Path.Combine(fwRoot, "Versions", "Current"), "A");
                File.CreateSymbolicLink(Path.Combine(fwRoot, "DemoDynamic"), "Versions/Current/DemoDynamic");
                Directory.CreateSymbolicLink(Path.Combine(fwRoot, "Resources"), "Versions/Current/Resources");

                sb.AppendLine("""
                    <dict>
                      <key>LibraryIdentifier</key><string>macos-arm64</string>
                      <key>LibraryPath</key><string>DemoDynamic.framework</string>
                      <key>SupportedArchitectures</key><array><string>arm64</string></array>
                      <key>SupportedPlatform</key><string>macos</string>
                    </dict>
                    """);
            }
        }

        sb.AppendLine("</array></dict></plist>");
        File.WriteAllText(Path.Combine(xcfw, "Info.plist"), sb.ToString());
        return xcfw;
    }

    /// <summary>Builds a minimal valid 64-bit arm64 Mach-O binary with controllable LC_SYMTAB.stroff alignment.</summary>
    private static byte[] BuildSyntheticMachO64(uint stroffOffsetFromSymtabEnd)
    {
        // Header (32) + LC_SEGMENT_64 __LINKEDIT (72) + LC_SYMTAB (24) = 128 bytes
        const int linkeditCmdPos = 32;
        const int symtabCmdPos = 32 + 72;
        const uint symoff = 128;
        const uint nsyms = 1; // 16 bytes -> end = 144 (8-byte aligned)
        uint stroff = 144 + stroffOffsetFromSymtabEnd;
        const uint strsize = 16;
        uint totalLen = stroff + strsize;

        byte[] buf = new byte[totalLen];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), 0xFEEDFACF); // MH_MAGIC_64
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), 0x0100000C); // CPU_TYPE_ARM64
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(16, 4), 2);         // ncmds = 2
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(20, 4), 96);        // sizeofcmds

        // LC_SEGMENT_64 (__LINKEDIT)
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(linkeditCmdPos, 4), 0x19);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(linkeditCmdPos + 4, 4), 72);
        Encoding.ASCII.GetBytes("__LINKEDIT", buf.AsSpan(linkeditCmdPos + 8, 10));
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(linkeditCmdPos + 24, 8), 0x4000); // vmaddr
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(linkeditCmdPos + 32, 8), 0x4000); // vmsize
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(linkeditCmdPos + 40, 8), 128);    // fileoff
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(linkeditCmdPos + 48, 8), totalLen - 128); // filesize

        // LC_SYMTAB
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos, 4), 0x2);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos + 4, 4), 24);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos + 8, 4), symoff);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos + 12, 4), nsyms);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos + 16, 4), stroff);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(symtabCmdPos + 20, 4), strsize);

        Encoding.ASCII.GetBytes("_main\0", buf.AsSpan((int)stroff, 6));
        return buf;
    }

    private static void AssertStroffAligned8(string binaryPath)
    {
        byte[] raw = File.ReadAllBytes(binaryPath);
        Assert.Equal(0xFEEDFACFu, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)));
        uint stroff = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(32 + 72 + 16, 4));
        Assert.Equal(0u, stroff % 8);
    }

    private static string? ReadPlistKey(XElement dict, string keyName)
    {
        List<XElement> children = dict.Elements().ToList();
        for (int i = 0; i < children.Count - 1; i++)
        {
            if (children[i].Name.LocalName == "key" && children[i].Value == keyName)
            {
                return children[i + 1].Value;
            }
        }

        return null;
    }

    private static string CreateTempDir(string suffix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"ravia-e2-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Ignore cleanup failure in tests.
        }
    }

    private static string FindRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (cur is not null)
        {
            if (File.Exists(Path.Combine(cur, "RaviaUi.slnx")))
            {
                return cur;
            }

            cur = Directory.GetParent(cur)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx.");
    }

    private sealed class StubPngRasterizer : ISvgAssetRasterizer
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
}
