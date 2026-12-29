using System.Diagnostics;
using Xunit;

namespace Ravia.Rust.Tests;

public sealed class RustMsBuildPipelineTests
{
    private static string FindRepoRoot()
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunTool(string fileName, params string[] args)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["CARGO_BUILD_JOBS"] = "2";
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (proc.ExitCode, stdout, stderr);
    }

    [Fact]
    public void BuildRustXcframework_ProducesValidDualSliceIosDynamicFramework()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string script = Path.Combine(repoRoot, "tools", "build-rust-xcframework.sh");
        string manifest = Path.Combine(repoRoot, "samples", "Ravia.Samples.M6b", "rust", "Cargo.toml");
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-xcfw-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string outXcfw = Path.Combine(tempDir, "RaviaM6bFixture.xcframework");

        try
        {
            (int code, _, string stderr) = RunTool(
                "bash",
                script,
                "--manifest", manifest,
                "--package", "ravia_m6b_fixture",
                "--lib-name", "ravia_m6b_fixture",
                "--framework-name", "RaviaM6bFixture",
                "--kind", "framework",
                "--profile", "debug",
                "--output", outXcfw);

            Assert.True(code == 0, $"build-rust-xcframework.sh failed: {stderr}");

            string rootPlist = File.ReadAllText(Path.Combine(outXcfw, "Info.plist"));
            Assert.Contains("ios-arm64", rootPlist, StringComparison.Ordinal);
            Assert.Contains("ios-arm64-simulator", rootPlist, StringComparison.Ordinal);

            foreach (string slice in new[] { "ios-arm64", "ios-arm64-simulator" })
            {
                string fwDir = Path.Combine(outXcfw, slice, "RaviaM6bFixture.framework");
                string fwBin = Path.Combine(fwDir, "RaviaM6bFixture");
                Assert.True(File.Exists(Path.Combine(fwDir, "Info.plist")));
                Assert.True(File.Exists(fwBin));

                (int otoolCode, string otoolOut, string otoolErr) = RunTool("otool", "-D", fwBin);
                Assert.True(otoolCode == 0, otoolErr);
                Assert.Contains("@rpath/RaviaM6bFixture.framework/RaviaM6bFixture", otoolOut, StringComparison.Ordinal);

                (int csCode, _, string csErr) = RunTool("codesign", "--verify", "--strict", fwDir);
                Assert.True(csCode == 0, $"codesign verify failed for {slice}: {csErr}");
            }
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
    public void CargoBuildAndroid_AutoDetectsNdkAndEnforcesSonameAnd16KbAlignment()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string script = Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh");
        string manifest = Path.Combine(repoRoot, "samples", "Ravia.Samples.M6b", "rust", "Cargo.toml");
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-android-rust-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string metaOut = Path.Combine(tempDir, "android.meta.env");

        try
        {
            (int code, _, string stderr) = RunTool(
                "bash",
                script,
                "--manifest", manifest,
                "--package", "ravia_m6b_fixture",
                "--lib-name", "ravia_m6b_fixture",
                "--target-os", "android",
                "--profile", "debug",
                "--crate-type", "cdylib",
                "--android-api", "28",
                "--meta-out", metaOut);

            Assert.True(code == 0, $"Android build failed: {stderr}");
            Dictionary<string, string> meta = ParseMetaEnv(metaOut);
            Assert.True(meta.TryGetValue("CDYLIB", out string? soPath) && File.Exists(soPath), "Android .so missing.");
            Assert.True(meta.TryGetValue("NDK_LLVM_BIN", out string? llvmBin) && Directory.Exists(llvmBin));

            string readelf = Path.Combine(llvmBin!, "llvm-readelf");
            Assert.True(File.Exists(readelf), $"Expected {readelf}");

            (int dynCode, string dynOut, string dynErr) = RunTool(readelf, "-d", soPath!);
            Assert.True(dynCode == 0, dynErr);
            Assert.Contains("libravia_m6b_fixture.so", dynOut, StringComparison.Ordinal);

            (int phCode, string phOut, string phErr) = RunTool(readelf, "-l", soPath!);
            Assert.True(phCode == 0, phErr);

            int loadCount = 0;
            foreach (string line in phOut.Split('\n'))
            {
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("LOAD ", StringComparison.Ordinal))
                {
                    continue;
                }

                loadCount++;
                string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string alignToken = parts[^1];
                Assert.StartsWith("0x", alignToken, StringComparison.OrdinalIgnoreCase);
                ulong align = Convert.ToUInt64(alignToken[2..], 16);
                Assert.True(align >= 0x4000, $"ELF LOAD alignment {alignToken} is below 16 KB (0x4000).");
            }

            Assert.True(loadCount > 0, "Expected at least one ELF LOAD segment.");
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
    public void CargoBuildDesktop_MatchesPkgIdSpecV2WhenDirEqualsPackageAndStagesPrivately()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string script = Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh");
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-pkgidv2-{Guid.NewGuid():N}");
        // Directory name intentionally equals package name to exercise Cargo PkgIdSpec v2 ("...#0.1.0").
        string crateDir = Path.Combine(tempDir, "pkgid_match_demo");
        string srcDir = Path.Combine(crateDir, "src");
        string stageDir = Path.Combine(tempDir, "stage");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(stageDir);

        try
        {
            File.WriteAllText(
                Path.Combine(crateDir, "Cargo.toml"),
                """
                [package]
                name = "pkgid_match_demo"
                version = "0.1.0"
                edition = "2021"

                [lib]
                crate-type = ["cdylib", "staticlib"]
                """);
            File.WriteAllText(
                Path.Combine(crateDir, "build.rs"),
                """
                use std::env;
                use std::fs;
                use std::path::PathBuf;

                fn main() {
                    let out_dir = PathBuf::from(env::var("OUT_DIR").expect("OUT_DIR"));
                    fs::write(out_dir.join("NativeMethods.cs"), "// sentinel").expect("write");
                }
                """);
            File.WriteAllText(
                Path.Combine(srcDir, "lib.rs"),
                """
                #[no_mangle]
                pub extern "C" fn pkgid_match_answer() -> i32 { 42 }
                """);

            string manifest = Path.Combine(crateDir, "Cargo.toml");
            string metaOut = Path.Combine(stageDir, "desktop.meta.env");
            string stagedLib = Path.Combine(
                stageDir,
                OperatingSystem.IsMacOS() ? "libpkgid_match_demo.dylib" : "libpkgid_match_demo.so");

            (int code1, _, string err1) = RunTool(
                "bash",
                script,
                "--manifest", manifest,
                "--package", "pkgid_match_demo",
                "--lib-name", "pkgid_match_demo",
                "--target-os", "desktop",
                "--profile", "debug",
                "--crate-type", "cdylib",
                "--meta-out", metaOut,
                "--stage-cdylib", stagedLib);

            Assert.True(code1 == 0, $"ravia-cargo-build.sh failed: {err1}");
            Dictionary<string, string> meta = ParseMetaEnv(metaOut);
            Assert.True(meta.TryGetValue("OUT_DIR", out string? outDir) && !string.IsNullOrEmpty(outDir), "Expected OUT_DIR from PkgIdSpec v2 build-script-executed.");
            Assert.True(File.Exists(Path.Combine(outDir!, "NativeMethods.cs")), "Expected build.rs output inside resolved OUT_DIR.");
            Assert.True(File.Exists(stagedLib), "Expected staged cdylib in private stage directory.");

            DateTime firstStageWrite = File.GetLastWriteTimeUtc(stagedLib);

            if (OperatingSystem.IsMacOS())
            {
                (int otoolCode, string otoolOut, string otoolErr) = RunTool("otool", "-D", stagedLib);
                Assert.True(otoolCode == 0, otoolErr);
                Assert.Contains("@rpath/libpkgid_match_demo.dylib", otoolOut, StringComparison.Ordinal);

                (int csCode, _, string csErr) = RunTool("codesign", "--verify", "--strict", stagedLib);
                Assert.True(csCode == 0, $"Expected staged dylib to pass codesign --verify: {csErr}");
            }

            // Re-running with unchanged Rust sources must preserve staged mtime (no unnecessary copy/resign churn).
            Thread.Sleep(50);
            (int code2, _, string err2) = RunTool(
                "bash",
                script,
                "--manifest", manifest,
                "--package", "pkgid_match_demo",
                "--lib-name", "pkgid_match_demo",
                "--target-os", "desktop",
                "--profile", "debug",
                "--crate-type", "cdylib",
                "--meta-out", metaOut,
                "--stage-cdylib", stagedLib);
            Assert.True(code2 == 0, $"Second ravia-cargo-build.sh run failed: {err2}");
            Assert.Equal(firstStageWrite, File.GetLastWriteTimeUtc(stagedLib));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static Dictionary<string, string> ParseMetaEnv(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in File.ReadAllLines(path))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim().Trim('\'', '"');
            map[key] = val;
        }

        return map;
    }
}
