using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary><c>tools/aot-check-mobile.sh</c> refuses phone packages that contain CoreCLR, managed code, or an ABI without an engine.</summary>
public sealed class MobileNativeAotGateTests
{
    private const string Lib = "lib/arm64-v8a/";
    private static readonly byte[] s_buildId = [.. Enumerable.Range(1, 20).Select(static i => (byte)i)];

    [Fact]
    public void AndroidPackages_CleanOnePasses_AndEachKindOfDirtIsNamed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempFolder();
        string[] clean = [Lib + "libApp.so", Lib + "libravia_native.so", "classes.dex"];
        Pass(VerifyApk(temp, "clean.apk", clean), "NativeAOT");
        Pass(VerifyApk(temp, "clean.aab", ["base/" + clean[0], "base/" + clean[1]]), "NativeAOT");

        Fail(VerifyApk(temp, "clr.apk", [.. clean, Lib + "libcoreclr.so"]), "libcoreclr.so");
        Fail(VerifyApk(temp, "jit.apk", [.. clean, Lib + "libclrjit.so"]), "libclrjit.so");
        Fail(VerifyApk(temp, "store.apk", [.. clean, Lib + "libassembly-store.so"]), "libassembly-store.so");
        Fail(VerifyApk(temp, "mono.apk", [.. clean, Lib + "libmonosgen-2.0.so"]), "libmonosgen-2.0.so");
        Fail(VerifyApk(temp, "dll.apk", [.. clean, "assets/App.dll"]), "App.dll");
        Fail(VerifyApk(temp, "abi.apk", [.. clean, "lib/x86_64/libApp.so"]), "lib/x86_64/libravia_native.so");
        Fail(VerifyApk(temp, "noapp.apk", [clean[1]]), Lib + "libApp.so");
        Fail(VerifyApk(temp, "empty.apk", ["classes.dex"]), "no native library");
        Fail(Gate("--verify-apk", Path.Combine(temp.Root, "missing.apk"), "--app", "App"), "missing.apk does not exist");
    }

    [Fact]
    public void AndroidSymbols_MustBelongToTheShippedLibrary()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempFolder();
        string apk = Path.Combine(temp.Root, "app.apk");
        using (ZipArchive zip = ZipFile.Open(apk, ZipArchiveMode.Create))
        {
            Write(zip, Lib + "libApp.so", ElfWithBuildId(s_buildId));
            Write(zip, Lib + "libravia_native.so", [0]);
        }

        string symbols = Path.Combine(temp.Root, "libApp.dbg.so");
        File.WriteAllBytes(symbols, ElfWithBuildId(s_buildId, "App.cs"));
        Pass(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols), "symbols");

        // A copy of the shipped library has the right build ID but nothing to look up.
        File.WriteAllBytes(symbols, ElfWithBuildId(s_buildId));
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols), "no source lines of any C# file");

        // The .NET runtime's own C++ code always has line tables, also when the C# part has none.
        File.WriteAllBytes(symbols, ElfWithBuildId(s_buildId, "gcenv.cpp"));
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols), "no source lines of any C# file");

        // .NET's own files are no proof that the app has lines.
        File.WriteAllBytes(symbols, ElfWithBuildId(s_buildId, "MyApp.cs"));
        Pass(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols, "--source", "MyApp.cs"), "source lines of MyApp.cs");
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols, "--source", "App.cs"), "no source lines of App.cs");

        File.WriteAllBytes(symbols, ElfWithBuildId([], "App.cs"));
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols), "has no build ID");

        File.WriteAllBytes(symbols, ElfWithBuildId([.. s_buildId.Reverse()], "App.cs"));
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols), "do not belong");
        Fail(Gate("--verify-apk", apk, "--app", "App", "--symbols", symbols + ".gone"), "libApp.dbg.so.gone do not exist");
    }

    [Fact]
    public void IphoneApps_CleanOnePasses_AndEachKindOfDirtIsNamed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempFolder();
        Pass(Gate("--verify-app", App(temp, "Clean")), "NativeAOT");
        Fail(Gate("--verify-app", App(temp, "Dll", "System.Private.CoreLib.dll")), "System.Private.CoreLib.dll");
        Fail(Gate("--verify-app", App(temp, "Clr", "Frameworks/libcoreclr.framework/libcoreclr")), "libcoreclr.framework");
        Fail(Gate("--verify-app", App(temp, "R2r", "Frameworks/App.r2r.framework/App.r2r")), "App.r2r.framework");
        Fail(Gate("--verify-app", Path.Combine(temp.Root, "Gone.app")), "Gone.app does not exist");

        string empty = App(temp, "NoBinary");
        File.Delete(Path.Combine(empty, "NoBinary"));
        Fail(Gate("--verify-app", empty), "NoBinary is missing");
    }

    [Fact]
    public void IphoneSymbols_MustBelongToTheShippedApp_AndContainTheEngine()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var temp = new TempFolder();
        string app = App(temp, "App");
        string good = Compile(temp, Path.Combine(app, "App"), "#line 1 \"App.cs\"\nint ravia_context_create(void) { return 1; } int main(void) { return ravia_context_create(); }");
        string other = Compile(temp, Path.Combine(temp.Root, "other"), "int ravia_context_create(void) { return 2; } int main(void) { return 7 + ravia_context_create(); }");
        Pass(Gate("--verify-app", app, "--symbols", good), "symbols");
        Pass(Gate("--verify-app", app, "--symbols", good, "--source", "App.cs"), "source lines of App.cs");
        Fail(Gate("--verify-app", app, "--symbols", good, "--source", "AppDelegate.cs"), "no source lines of AppDelegate.cs");
        Fail(Gate("--verify-app", app, "--symbols", other), "do not belong");

        string bare = App(temp, "Bare");
        string noEngine = Compile(temp, Path.Combine(bare, "Bare"), "#line 1 \"App.cs\"\nint main(void) { return 0; }");
        Fail(Gate("--verify-app", bare, "--symbols", noEngine), "ravia_context_create");

        string rustOnly = App(temp, "RustOnly");
        string noLines = Compile(temp, Path.Combine(rustOnly, "RustOnly"), "int ravia_context_create(void) { return 1; } int main(void) { return ravia_context_create(); }");
        Fail(Gate("--verify-app", rustOnly, "--symbols", noLines), "no source lines of any C# file");
    }

    [Fact]
    public void UnknownArgumentsAreRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Fail(Gate("--bogus"), "usage");
        Fail(Gate("--verify-apk", "x.apk"), "--app");
        Fail(Gate("--verify-app", "x.app", "--symbols", string.Empty), "--symbols needs a value");
        Fail(Gate("--verify-app", "x.app", "--source", "App.cs"), "--source needs --symbols");
    }

    private static void Pass((int Exit, string Output) result, string contains)
    {
        Assert.True(result.Exit == 0, result.Output);
        Assert.Contains("PASS", result.Output, StringComparison.Ordinal);
        Assert.Contains(contains, result.Output, StringComparison.Ordinal);
    }

    private static void Fail((int Exit, string Output) result, string contains)
    {
        Assert.NotEqual(0, result.Exit);
        Assert.DoesNotContain("PASS", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Traceback", result.Output, StringComparison.Ordinal);
        Assert.Contains(contains, result.Output, StringComparison.Ordinal);
    }

    private static (int Exit, string Output) VerifyApk(TempFolder temp, string name, string[] entries)
    {
        string path = Path.Combine(temp.Root, name);
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (string entry in entries)
            {
                Write(zip, entry, [0]);
            }
        }

        return Gate("--verify-apk", path, "--app", "App");
    }

    private static void Write(ZipArchive zip, string name, byte[] content)
    {
        using Stream stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    private static string App(TempFolder temp, string name, params string[] extra)
    {
        string app = Path.Combine(temp.Root, name + ".app");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, name), "binary");
        File.WriteAllText(
            Path.Combine(app, "Info.plist"),
            $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict><key>CFBundleExecutable</key><string>{name}</string></dict></plist>");
        foreach (string file in extra)
        {
            string path = Path.Combine(app, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }

        return app;
    }

    private static string Compile(TempFolder temp, string output, string source)
    {
        string file = Path.Combine(temp.Root, Path.GetFileName(output) + ".c");
        File.WriteAllText(file, source);
        // Link separately: dsymutil reads the debug information from the object file.
        string unit = file + ".o";
        (int exit, string log) = Run("xcrun", "clang", "-g", "-O0", "-c", file, "-o", unit);
        Assert.True(exit == 0, log);
        (exit, log) = Run("xcrun", "clang", unit, "-o", output);
        Assert.True(exit == 0, log);
        string symbols = Path.Combine(temp.Root, Path.GetFileName(output) + ".app.dSYM");
        (exit, log) = Run("xcrun", "dsymutil", output, "-o", symbols);
        Assert.True(exit == 0, log);
        return symbols;
    }

    /// <summary>Smallest 64-bit little-endian ELF file with a <c>.note.gnu.build-id</c> and, on request, debug sections that name <paramref name="source"/>.</summary>
    private static byte[] ElfWithBuildId(byte[] id, string? source = null)
    {
        byte[] note = [4, 0, 0, 0, (byte)id.Length, 0, 0, 0, 3, 0, 0, 0, .. "GNU\0"u8, .. id];
        List<(string Name, byte[] Content)> sections = [(string.Empty, []), (".note.gnu.build-id", note)];
        if (source is not null)
        {
            sections.Add((".debug_info", [1]));
            sections.Add((".debug_line", [.. System.Text.Encoding.UTF8.GetBytes(source), 0]));
        }

        sections.Add((".shstrtab", Encoding.ASCII.GetBytes(string.Concat(sections.Select(static s => s.Name + "\0")) + ".shstrtab\0")));
        int headers = 64 + sections.Sum(static s => s.Content.Length);
        byte[] elf = new byte[headers + (sections.Count * 64)];
        "\u007fELF\u0002\u0001\u0001"u8.CopyTo(elf);
        BinaryPrimitives.WriteUInt64LittleEndian(elf.AsSpan(40), (ulong)headers);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(58), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(60), (ushort)sections.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(62), (ushort)(sections.Count - 1));
        int offset = 64;
        int name = 0;
        for (int i = 0; i < sections.Count; i++)
        {
            Span<byte> header = elf.AsSpan(headers + (i * 64), 64);
            BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)name);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 1);
            BinaryPrimitives.WriteUInt64LittleEndian(header[24..], (ulong)offset);
            BinaryPrimitives.WriteUInt64LittleEndian(header[32..], (ulong)sections[i].Content.Length);
            sections[i].Content.CopyTo(elf, offset);
            offset += sections[i].Content.Length;
            name += sections[i].Name.Length + 1;
        }

        return elf;
    }

    private static (int Exit, string Output) Gate(params string[] args) =>
        Run("/bin/bash", [Path.Combine(LocateRepoRoot(), "tools", "aot-check-mobile.sh"), .. args]);

    private static (int Exit, string Output) Run(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process proc = Process.Start(psi)!;
        Task<string> stderr = proc.StandardError.ReadToEndAsync();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout + stderr.GetAwaiter().GetResult());
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("RaviaUi.slnx not found.");
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder() => Directory.CreateDirectory(Root);

        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"ravia-aot-gate-{Guid.NewGuid():N}");

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
