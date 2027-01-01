using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Integration.Tests;

/// <summary>
/// NativeAOT is the Release default of every phone app head (samples and starter templates), Debug stays on CoreCLR,
/// and a phone build never falls back to CoreCLR without saying so.
/// </summary>
/// <remarks>MSBuild evaluations only: nothing is restored or built. Without the phone workloads each case only writes "SKIPPED".</remarks>
[Trait("Group", "msbuild")]
public sealed class MobileNativeAotDefaultsTests(ITestOutputHelper output)
{
    private const string AndroidTfm = "net11.0-android";
    private const string IosTfm = "net11.0-ios";

    private static readonly string[] s_ios = [$"-p:TargetFramework={IosTfm}", "-p:RuntimeIdentifier=ios-arm64", "-p:_IsPublishing=true"];
    private static readonly string[] s_android = [$"-p:TargetFramework={AndroidTfm}"];

    /// <summary>Every phone app head: four samples, and the starter templates (the single project counts once per phone).</summary>
    public static TheoryData<string, string> PhoneHeads => new()
    {
        { "Ravia.Samples.M10.Android", AndroidTfm },
        { "Ravia.Samples.M2c.Android", AndroidTfm },
        { "single", AndroidTfm },
        { "split-android", AndroidTfm },
        { "Ravia.Samples.M10.iOS", IosTfm },
        { "Ravia.Samples.M2c.iOS", IosTfm },
        { "single", IosTfm },
        { "split-ios", IosTfm },
    };

    [Theory]
    [MemberData(nameof(PhoneHeads))]
    public void ReleaseIsNativeAot_DebugIsCoreClr_AndOptOutWins(string head, string tfm)
    {
        if (!HasWorkload(tfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string project = Head(temp, head, packageMode: false);
        bool android = tfm == AndroidTfm;
        string[] target = android ? s_android : s_ios;
        string runtime = android ? "_AndroidRuntime" : "_UseNativeAot";

        Dictionary<string, string> release = Evaluate(project, ["PublishAot", runtime], [.. target, "-p:Configuration=Release"]);
        Assert.Equal("true", release["PublishAot"]);
        Assert.Equal(android ? "NativeAOT" : "true", release[runtime]);

        Dictionary<string, string> debug = Evaluate(project, ["PublishAot", runtime], [.. target, "-p:Configuration=Debug"]);
        Assert.Equal(string.Empty, debug["PublishAot"]);
        Assert.Equal(android ? "CoreCLR" : string.Empty, debug[runtime]);

        Dictionary<string, string> optOut = Evaluate(project, ["PublishAot", runtime], [.. target, "-p:Configuration=Release", "-p:PublishAot=false"]);
        Assert.Equal("false", optOut["PublishAot"]);
        Assert.Equal(android ? "CoreCLR" : string.Empty, optOut[runtime]);
    }

    [Theory]
    [InlineData("Ravia.Samples.M10.Android")]
    [InlineData("Ravia.Samples.M2c.Android")]
    [InlineData("single")]
    [InlineData("split-android")]
    public void AndroidReleaseBuildsOnlyTheAbiThatHasAnEngine(string head)
    {
        if (!HasWorkload(AndroidTfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string project = Head(temp, head, packageMode: false);
        string[] names = ["RuntimeIdentifiers", "RuntimeIdentifier"];

        Assert.Equal("android-arm64", Evaluate(project, names, [.. s_android, "-p:Configuration=Release"])["RuntimeIdentifiers"]);
        Assert.Contains("android-x64", Evaluate(project, names, [.. s_android, "-p:Configuration=Debug"])["RuntimeIdentifiers"], StringComparison.Ordinal);

        Dictionary<string, string> oneRid = Evaluate(project, names, [.. s_android, "-p:Configuration=Release", "-p:RuntimeIdentifier=android-x64"]);
        Assert.Equal("android-x64", oneRid["RuntimeIdentifier"]);
        Assert.DoesNotContain("android-arm64", oneRid["RuntimeIdentifiers"], StringComparison.Ordinal);

        if (!head.StartsWith("Ravia.", StringComparison.Ordinal))
        {
            File.WriteAllText(
                Path.Combine(temp.Root, "Directory.Build.props"),
                "<Project><PropertyGroup><RuntimeIdentifiers>android-arm64;android-x64</RuntimeIdentifiers></PropertyGroup></Project>");
            Assert.Equal("android-arm64;android-x64", Evaluate(project, names, [.. s_android, "-p:Configuration=Release"])["RuntimeIdentifiers"]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleProjectDesktopTargetIgnoresPhoneRids(bool packageMode)
    {
        if (!HasWorkload(IosTfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string project = Head(temp, "single", packageMode);
        string[] rids = ["ios-arm64", "iossimulator-arm64", "android-arm64", "osx-arm64"];
        foreach (string rid in rids)
        {
            // `dotnet publish -r <phone rid>` restores every target framework, the desktop one included.
            using JsonDocument doc = EvaluateJson(
                project,
                ["-getProperty:PublishAot", "-getProperty:_RaviaDesktopRid", "-getItem:PackageReference"],
                ["-p:TargetFramework=net11.0", "-p:Configuration=Release", $"-p:RuntimeIdentifier={rid}"]);
            string aot = doc.RootElement.GetProperty("Properties").GetProperty("PublishAot").GetString()!;
            string[] engines = [.. doc.RootElement.GetProperty("Items").GetProperty("PackageReference").EnumerateArray()
                .Select(static i => i.GetProperty("Identity").GetString()!)
                .Where(static id => id.StartsWith("Ravia.Native.", StringComparison.Ordinal))];

            if (rid == "osx-arm64")
            {
                Assert.Equal("true", aot);
                Assert.Equal(packageMode ? ["Ravia.Native.osx-arm64"] : [], engines);
            }
            else
            {
                Assert.Equal(string.Empty, aot);
                Assert.DoesNotContain($"Ravia.Native.{rid}", engines);
                Assert.DoesNotContain(rid, doc.RootElement.GetProperty("Properties").GetProperty("_RaviaDesktopRid").GetString()!, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("split-android", AndroidTfm)]
    [InlineData("split-ios", IosTfm)]
    public void APhoneAppThatFallsBackToCoreClrIsReported(string head, string tfm)
    {
        if (!HasWorkload(tfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string project = Head(temp, head, packageMode: false);
        string withoutDefault = string.Join('\n', File.ReadAllLines(project).Where(static l => !l.Contains("<PublishAot", StringComparison.Ordinal)));
        File.WriteAllText(temp.Own(project), withoutDefault);
        bool android = tfm == AndroidTfm;
        string[] publish = android
            ? ["-p:Configuration=Release", "-p:_IsPublishing=true"]
            : ["-p:Configuration=Release", "-p:_IsPublishing=true", "-p:RuntimeIdentifier=ios-arm64"];

        // Without the default: one message, no failure. Opting out is silent.
        (int exit, string log) = Validate(project, publish);
        Assert.True(exit == 0, log);
        Assert.Contains("uses CoreCLR", log, StringComparison.Ordinal);
        Assert.DoesNotContain("warning", log, StringComparison.OrdinalIgnoreCase);
        (exit, log) = Validate(project, [.. publish, "-p:PublishAot=false"]);
        Assert.True(exit == 0, log);
        Assert.DoesNotContain("uses CoreCLR", log, StringComparison.Ordinal);

        // A default that comes from a package .targets file is too late: the SDK has already chosen CoreCLR.
        string obj = Path.Combine(Path.GetDirectoryName(project)!, "obj");
        Directory.CreateDirectory(obj);
        File.WriteAllText(
            Path.Combine(obj, Path.GetFileName(project) + ".late.targets"),
            "<Project><PropertyGroup><PublishAot Condition=\"'$(PublishAot)' == ''\">true</PublishAot></PropertyGroup></Project>");
        (exit, log) = Validate(project, publish);
        Assert.NotEqual(0, exit);
        Assert.Contains("RAVIA_PHONE_AOT", log, StringComparison.Ordinal);

        if (android)
        {
            // A Release `dotnet build` is optimized, so it must be native too.
            (exit, log) = Validate(project, ["-p:Configuration=Release"]);
            Assert.NotEqual(0, exit);
            Assert.Contains("RAVIA_PHONE_AOT", log, StringComparison.Ordinal);
        }

        // The check runs by itself in a normal build.
        (exit, log) = RunDotNet(["msbuild", project, "-nologo", "-nr:false", "-t:BeforeBuild", .. publish], Path.GetDirectoryName(project)!);
        Assert.NotEqual(0, exit);
        Assert.Contains("RAVIA_PHONE_AOT", log, StringComparison.Ordinal);

        // Builds that are CoreCLR on purpose stay possible: iPhone Release `dotnet build`, Android Debug, opt-out.
        (exit, log) = Validate(project, android ? ["-p:Configuration=Debug"] : ["-p:Configuration=Release", "-p:RuntimeIdentifier=iossimulator-arm64"]);
        Assert.True(exit == 0, log);
        (exit, log) = Validate(project, [.. publish, "-p:PublishAot=false"]);
        Assert.True(exit == 0, log);

        if (!android)
        {
            // Packaging without the `dotnet publish` command would produce a CoreCLR package.
            string[] build = ["-p:Configuration=Release", "-p:RuntimeIdentifier=ios-arm64"];
            string[] debug = ["-p:Configuration=Debug", "-p:RuntimeIdentifier=ios-arm64", "-p:PublishAot=true"];
            string[] simulator = ["-p:Configuration=Release", "-p:RuntimeIdentifier=iossimulator-arm64"];
            foreach (string package in new[] { "-p:ArchiveOnBuild=true", "-p:BuildIpa=true" })
            {
                (exit, log) = Validate(project, [.. build, package]);
                Assert.NotEqual(0, exit);
                Assert.Contains("RAVIA_PHONE_AOT", log, StringComparison.Ordinal);

                // Debug and the Simulator are CoreCLR on purpose.
                (exit, log) = Validate(project, [.. debug, package]);
                Assert.True(exit == 0, log);
                (exit, log) = Validate(project, [.. simulator, package]);
                Assert.True(exit == 0, log);
            }

            (exit, log) = RunDotNet(["msbuild", project, "-nologo", "-nr:false", "-t:_PrePublish", .. build], Path.GetDirectoryName(project)!);
            Assert.NotEqual(0, exit);
            Assert.Contains("RAVIA_PHONE_AOT", log, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("-p:RuntimeIdentifier=ios-arm64", "BeforeBuild", "ios-arm64")]
    [InlineData("-p:RuntimeIdentifiers=ios-arm64", "BuildOnlySettings", "")] // the outer build runs no BeforeBuild
    public void PublishingForIphoneRemovesWhatACoreClrBuildLeftInTheApp(string rid, string target, string folder)
    {
        if (!HasWorkload(IosTfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string project = Head(temp, "split-ios", packageMode: false);
        string root = Path.GetDirectoryName(project)!;
        string app = Path.Combine(root, "bin", "Release", IosTfm, folder, "RaviaStarterApp.iOS.app");
        string[] stamps = [.. new[] { "codesign", "strip" }.Select(name => Path.Combine(root, "obj", "Release", IosTfm, folder, name, "App.stamp"))];
        string[] symbols = [.. new[] { "libcoreclr", "libSystem.Native", "Old.r2r" }.Select(name => Path.Combine(app, "..", name + ".framework.dSYM", "x"))];
        string own = Path.Combine(app, "..", "RaviaBillingApple.framework.dSYM", "x");
        string[] args = ["msbuild", project, "-nologo", "-nr:false", "-t:" + target, "-p:Configuration=Release", rid];

        foreach (string stale in new[] { "Old.dll", "pl/Old.resources.dll", "Frameworks/libcoreclr.framework/libcoreclr", "Frameworks/Old.r2r.framework/Old.r2r" })
        {
            string file = Path.Combine(app, stale);
            foreach (string path in (string[])[file, own, .. stamps, .. symbols])
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "x");
            }

            // `dotnet build` stays CoreCLR and keeps its files; `dotnet publish` starts from an empty app.
            Run([]);
            Assert.True(File.Exists(file), stale);
            Assert.All([.. stamps, .. symbols], static path => Assert.True(File.Exists(path), path));
            string log = Run(["-p:_IsPublishing=true"]);
            Assert.False(Directory.Exists(app), stale + "\n" + log);

            // Without its stamps the SDK strips and signs the files again.
            Assert.All([.. stamps, .. symbols], static path => Assert.False(File.Exists(path), path));
            Assert.True(File.Exists(own), own);
        }

        // An app without CoreCLR files stays, so repeated publishes remain incremental.
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "Info.plist"), "x");
        _ = Run(["-p:_IsPublishing=true"]);
        Assert.True(File.Exists(Path.Combine(app, "Info.plist")));

        string Run(string[] extra)
        {
            (int exit, string log) = RunDotNet([.. args, .. extra], root);
            Assert.True(exit == 0, log);
            return log;
        }
    }

    [Theory]
    [InlineData("single")]
    [InlineData("split-ios")]
    [InlineData("Ravia.Samples.M10.iOS")]
    [InlineData("Ravia.Samples.M2c.iOS")]
    public void TheIphoneCompilerGetsTheSymbolsOfRewrittenAssemblies(string head)
    {
        if (!HasWorkload(IosTfm))
        {
            return;
        }

        using var temp = new TempFolder();
        string prepared = Path.Combine(temp.Root, "prepared");
        string linked = Path.Combine(temp.Root, "linked") + "/";
        Directory.CreateDirectory(prepared);
        Directory.CreateDirectory(linked);
        File.WriteAllText(Path.Combine(prepared, "App.dll"), "x");
        File.WriteAllText(Path.Combine(prepared, "App.pdb"), "new");
        File.WriteAllText(Path.Combine(prepared, "NoSymbols.dll"), "x");
        File.WriteAllText(Path.Combine(linked, "App.pdb"), "left by a CoreCLR build");

        // Stands in for the SDK's assembly rewriting, so nothing has to be compiled: the SDK's own target then skips itself.
        string after = Path.Combine(temp.Root, "after.targets");
        File.WriteAllText(after, $"""
            <Project>
              <Target Name="_TestRewrittenAssemblies" BeforeTargets="_PopulateLinkDirWhenSkippingILLink">
                <ItemGroup><ManagedAssemblyToLink Include="{prepared}/*.dll" /></ItemGroup>
              </Target>
            </Project>
            """);
        string project = Head(temp, head, packageMode: false);
        string[] coreClr = ["msbuild", project, "-nologo", "-nr:false", "-t:_PopulateLinkDirWhenSkippingILLink", "-p:Configuration=Release", .. s_ios[..2],
            $"-p:IntermediateLinkDir={linked}", $"-p:IntermediateOutputPath={temp.Root}/", $"-p:CustomAfterMicrosoftCommonTargets={after}"];
        string symbols = Path.Combine(linked, "App.pdb");

        Run(s_ios[2]);
        Assert.Equal("new", File.ReadAllText(symbols));
        Assert.Equal([symbols], Directory.GetFiles(linked));

        // A publish without symbols (DebugType=none) leaves no older copy behind.
        File.Move(Path.Combine(prepared, "App.pdb"), Path.Combine(temp.Root, "App.pdb"));
        Run(s_ios[2]);
        Assert.Empty(Directory.GetFiles(linked));
        File.Move(Path.Combine(temp.Root, "App.pdb"), Path.Combine(prepared, "App.pdb"));
        Run(s_ios[2]);
        Assert.Equal([symbols], Directory.GetFiles(linked));

        // A CoreCLR build stops at symbols that do not match its own assemblies, so it removes these copies and nothing else.
        string other = Path.Combine(linked, "Other.pdb");
        File.WriteAllText(other, "from ILLink");
        Run();
        Assert.Equal([other], Directory.GetFiles(linked));

        // The symbols that ILLink writes after that stay, also when a publish runs ILLink.
        File.WriteAllText(symbols, "from ILLink");
        Run();
        Run(s_ios[2], "-p:_SkipILLink=false");
        Assert.Equal("from ILLink", File.ReadAllText(symbols));

        // Deleting after ILLink would be too late: it is ILLink that stops at them. Only the package check runs that order for real.
        string file = head.StartsWith("Ravia.", StringComparison.Ordinal) ? project : Path.Combine(LocateRepoRoot(), "src", "Ravia.App", "buildTransitive", "Ravia.App.targets");
        XElement hook = XDocument.Load(file).Descendants("Target").Single(static t => (string?)t.Attribute("Name") == "_RaviaCopyIphoneSymbolsForIlc");
        Assert.Equal("_RunILLink", (string?)hook.Attribute("BeforeTargets"));

        void Run(params string[] extra)
        {
            (int exit, string log) = RunDotNet([.. coreClr, .. extra], Path.GetDirectoryName(project)!);
            Assert.True(exit == 0, log);
        }
    }

    private static (int ExitCode, string Output) Validate(string project, string[] args) =>
        RunDotNet(["msbuild", project, "-nologo", "-nr:false", "-t:_ValidateRaviaPhoneNativeAot", .. args], Path.GetDirectoryName(project)!);

    private static Dictionary<string, string> Evaluate(string project, string[] properties, string[] args)
    {
        using JsonDocument doc = EvaluateJson(project, [.. properties.Select(static p => "-getProperty:" + p)], args);
        return doc.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(static p => p.Name, static p => p.Value.GetString()!, StringComparer.Ordinal);
    }

    private static JsonDocument EvaluateJson(string project, string[] queries, string[] args)
    {
        (int exit, string log) = RunDotNet(["msbuild", project, "-nologo", "-nr:false", .. queries, .. args], Path.GetDirectoryName(project)!);
        Assert.True(exit == 0, log);
        return JsonDocument.Parse(log);
    }

    /// <summary>Returns a sample project, or writes one template head as <c>dotnet new ravia</c> would.</summary>
    private static string Head(TempFolder temp, string head, bool packageMode)
    {
        string repo = LocateRepoRoot();
        if (head.StartsWith("Ravia.", StringComparison.Ordinal))
        {
            return Path.Combine(repo, "samples", head, head + ".csproj");
        }

        string content = Path.Combine(repo, "templates", "Ravia.Templates", "content", "ravia-app");
        string name = head switch
        {
            "single" => "RaviaStarterApp",
            "split-android" => "RaviaStarterApp.Android",
            _ => "RaviaStarterApp.iOS",
        };
        string source = Path.Combine(head == "single" ? content : Path.Combine(content, "Split"), name, name + ".csproj");
        string folder = Path.Combine(temp.Root, name);
        Directory.CreateDirectory(folder);
        string project = Path.Combine(folder, name + ".csproj");
        File.WriteAllText(project, Render(File.ReadAllText(source), packageMode ? string.Empty : repo));

        if (packageMode)
        {
            // NuGet imports the package files this way after a restore.
            string obj = Path.Combine(folder, "obj");
            Directory.CreateDirectory(obj);
            string files = Path.Combine(repo, "src", "Ravia.App", "buildTransitive", "Ravia.App");
            File.WriteAllText(Path.Combine(obj, name + ".csproj.nuget.g.props"), $"<Project><Import Project=\"{files}.props\" /></Project>");
            File.WriteAllText(Path.Combine(obj, name + ".csproj.nuget.g.targets"), $"<Project><Import Project=\"{files}.targets\" /></Project>");
        }

        return project;
    }

    private static string Render(string raw, string repoRoot)
    {
        var lines = new List<string>();
        bool skip = false;
        foreach (string line in raw.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed == "<!--#if (desktop-only)-->")
            {
                skip = true;
            }
            else if (trimmed.StartsWith("<!--#", StringComparison.Ordinal))
            {
                skip = false;
            }
            else if (!skip)
            {
                lines.Add(line);
            }
        }

        return string.Join('\n', lines)
            .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
            .Replace("__RAVIA_VERSION__", "0.1.0-alpha.6", StringComparison.Ordinal);
    }

    private bool HasWorkload(string tfm)
    {
        // The runtime of this test lies in <dotnet>/shared/Microsoft.NETCore.App/<version>/.
        string packs = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "packs"));
        string prefix = tfm == IosTfm ? "Microsoft.iOS.Sdk" : "Microsoft.Android.Sdk";
        bool found = (tfm != IosTfm || OperatingSystem.IsMacOS()) &&
            Directory.Exists(packs) && Directory.EnumerateDirectories(packs, prefix + "*").Any();
        if (!found)
        {
            output.WriteLine($"SKIPPED: no {prefix} in {packs}.");
        }

        return found;
    }

    private static (int ExitCode, string Output) RunDotNet(IReadOnlyList<string> args, string workingDir)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment.Remove("RAVIA_REPO_ROOT");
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
        public TempFolder()
        {
            string temp = Path.GetTempPath();
            if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal))
            {
                temp = "/private" + temp;
            }

            Root = Path.Combine(temp, $"ravia-phone-aot-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        /// <summary>Returns the path, or fails if it is not in this folder. <c>Head</c> also gives tracked samples.</summary>
        public string Own(string path)
        {
            Assert.StartsWith(Root + Path.DirectorySeparatorChar, Path.GetFullPath(path), StringComparison.Ordinal);
            return path;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
