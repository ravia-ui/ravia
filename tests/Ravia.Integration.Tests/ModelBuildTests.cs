using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Plan m10c F3a-4 D17–D22, row 6: <c>&lt;RaviaModel&gt;</c> items in real builds. A stand-in for Node writes
/// "optimized:" and the model, and counts its runs, so these tests need neither Node nor the tool's libraries
/// (<c>make model-tool-test</c> tests the tool itself).
/// </summary>
[Trait("Group", "msbuild")]
public sealed class ModelBuildTests : IClassFixture<ModelBuildTests.StandIn>, IDisposable
{
    /// <summary>The stand-in for Node: a small program, so that it starts on every system as Node does.</summary>
    public sealed class StandIn : IDisposable
    {
        private readonly string _source = Directory.CreateTempSubdirectory("ravia-model-node-").FullName;

        public StandIn()
        {
            File.WriteAllText(Path.Combine(_source, "node.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(_source, "node.cs"), """
                // node <convert.mjs> --list <list> --project <folder> --output <folder>
                Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(args[0])!, "calls"));
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(args[0])!, "calls", Guid.NewGuid().ToString("N")), string.Join(' ', args));
                if (args[1] != "--list" || args[3] != "--project" || args[5] != "--output" || !Directory.Exists(args[4])) return 2;
                string files = Path.GetFullPath(Path.Combine(args[6], "files"));
                string[][] jobs = [.. File.ReadAllLines(args[2]).Select(line => line.Split('\t'))];
                string Output(string[] job) => Path.GetFullPath(Path.Combine(files, job[1]));
                // Like the tool: deletes outputs that are not in the list.
                if (Directory.Exists(files))
                    foreach (string file in Directory.GetFiles(files, "*", SearchOption.AllDirectories).Except(jobs.Select(Output))) File.Delete(file);
                foreach (string[] job in jobs)
                {
                    string text = "optimized:" + File.ReadAllText(job[0]);
                    if (text.Contains("broken"))
                    {
                        Console.Error.WriteLine($"{job[0]} : error RAVM001: is broken");
                        return 1;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(Output(job))!);
                    if (!File.Exists(Output(job)) || File.ReadAllText(Output(job)) != text) File.WriteAllText(Output(job), text);
                }

                return 0;
                """);
            (int code, string text) = Dotnet(_source, "build", "-nologo", "-o", Folder);
            Assert.True(code == 0, text);
        }

        internal string Folder => Path.Combine(_source, "out");

        internal static string Name => OperatingSystem.IsWindows() ? "node.exe" : "node";

        public void Dispose() => Directory.Delete(_source, recursive: true);
    }

    private const string Optimized = """<RaviaModel Include="Models/pump.glb" Optimize="true" />""";

    private static readonly string s_repo = FindRepo();
    private static readonly string s_props = Path.Combine(s_repo, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
    private static readonly string s_addons = Path.Combine(s_repo, "src", "Ravia.Three.Addons");
    private static readonly string s_targets = Path.Combine(s_addons, "buildTransitive", "Ravia.Three.Addons.targets");

    private readonly string _root = Directory.CreateTempSubdirectory("ravia-model-build-").FullName;
    private readonly string _tool;

    private readonly StandIn _node;

    public ModelBuildTests(StandIn node)
    {
        _node = node;
        _tool = Path.Combine(_root, "tool");
        Directory.CreateDirectory(_tool);
        File.WriteAllText(Path.Combine(_tool, "convert.mjs"), "// stand-in\n");
        Model("Models/pump.glb", "pump");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A test that is skipped (not passed) on Windows, because it compares messages and paths of Unix.</summary>
    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows()) Skip = "Compares messages and paths of Unix.";
        }
    }

    private string _folder = "app";
    private string _project = "App.csproj";

    private string App => Path.Combine(_root, _folder);

    private int Runs => Directory.Exists(Path.Combine(_tool, "calls")) ? Directory.GetFiles(Path.Combine(_tool, "calls")).Length : 0;

    [Fact]
    public void OptimizedModelIsEmbeddedUnderItsOwnName_AndFollowsEveryChange()
    {
        Project(Optimized);
        Build();
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources());
        Assert.Equal(1, Runs);

        // Nothing changed: the tool looks again, but the assembly is not compiled again.
        DateTime built = File.GetLastWriteTimeUtc(Assembly());
        Build();
        Assert.Equal(2, Runs);
        Assert.Equal(built, File.GetLastWriteTimeUtc(Assembly()));

        Model("Models/pump.glb", "changed");
        Build();
        Assert.Equal(["Models/pump.glb=optimized:changed"], Resources());

        // Switching the option changes the bytes, never the name.
        Project("""<RaviaModel Include="Models/pump.glb" />""");
        int runs = Runs;
        Build();
        Assert.Equal(["Models/pump.glb=changed"], Resources());
        Assert.Equal(runs, Runs);

        File.Move(Path.Combine(App, "Models/pump.glb"), Path.Combine(App, "Models/engine.glb"));
        Project(Optimized.Replace("pump", "engine", StringComparison.Ordinal));
        Build();
        Assert.Equal(["Models/engine.glb=optimized:changed"], Resources());

        Project(string.Empty);
        Build();
        Assert.Empty(Resources());
    }

    [Fact]
    public void CleanRemovesTheOutputs_AndNoToolFileReachesTheApp()
    {
        Project(Optimized);
        Build();
        Assert.Contains(Files("obj"), static f => f.EndsWith("Models/pump.glb", StringComparison.Ordinal));
        Assert.DoesNotContain(Files("bin"), static f => f.EndsWith(".mjs", StringComparison.Ordinal) || f.EndsWith(".glb", StringComparison.Ordinal) || f.Contains("ravia-model", StringComparison.Ordinal));

        Run("clean");
        Assert.DoesNotContain(Files("obj"), static f => f.Contains("ravia-models/", StringComparison.Ordinal));
    }

    [Fact]
    public void NamesFollowLogicalNameAndLink_AndOtherAssetsStay()
    {
        Model("../shared/part.glb", "part");
        Model("logo.png", "logo");
        Project("""
            <RaviaAsset Include="logo.png" />
            <RaviaModel Include="Models/pump.glb" Optimize="true" LogicalName="3d/a.glb" MaxTextureSize="256" Textures="false" />
            <RaviaModel Include="../shared/part.glb" Optimize="TRUE" Link="3d\b.glb" />
            <RaviaModel Include="../shared/part.glb" Link="3d/c.glb" Optimize="false" />
            <RaviaModel Include="../shared/part.glb" LogicalName="3d/d.glb" Optimize="true" />
            """);
        Build();
        Assert.Equal(["3d/a.glb=optimized:pump", "3d/b.glb=optimized:part", "3d/c.glb=part", "3d/d.glb=optimized:part", "logo.png=logo"], Resources());
        string list = File.ReadAllText(Path.Combine(App, Files("obj").Single(static f => f.EndsWith("models.list", StringComparison.Ordinal))));
        Assert.Contains("\t3d/a.glb\t3d/a.glb\t256\tfalse\n", list.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("\t3d/d.glb\t3d/d.glb\t\t\n", list.ReplaceLineEndings("\n"), StringComparison.Ordinal); // says where a file outside the project belongs, as Link does
        Assert.Matches("\t3d/b\\.glb\t3d[/\\\\]b\\.glb\t\t\n", list.ReplaceLineEndings("\n"));
    }

    /// <summary>The outputs end in .glb and lie in the project's folder, where a recursive pattern finds them.</summary>
    [Fact]
    public void PatternsDoNotFindTheOutputs()
    {
        Model("Models/raw.glb", "raw");
        const string pattern = """
            <RaviaModel Include="**/*.glb" Exclude="Models/raw.glb" Optimize="true" />
            <RaviaAsset Include="**/*.glb" Exclude="Models/pump.glb" />
            """;
        Project(pattern);
        string[] expected = ["Models/pump.glb=optimized:pump", "Models/raw.glb=raw"];
        for (int i = 0; i < 2; i++)
        {
            Build();
            Assert.Equal(expected, Resources());
        }

        // Without any RaviaModel the old outputs are not found either, and they are deleted.
        Project("""<RaviaAsset Include="**/*.glb" />""");
        Build();
        Assert.Equal(["Models/pump.glb=pump", "Models/raw.glb=raw"], Resources());
        Assert.DoesNotContain(Files("obj"), static f => f.Contains("ravia-models/", StringComparison.Ordinal));
    }

    [UnixFact]
    public void ModelsAddedTooLateAreAnError()
    {
        Project(string.Empty);
        File.WriteAllText(Path.Combine(App, "Directory.Build.targets"), $"<Project><ItemGroup>{Optimized}</ItemGroup></Project>");
        string text = Fails("build");
        Assert.Contains("error RAVM001: ", text, StringComparison.Ordinal);
        Assert.Contains("Directory.Build.props", text, StringComparison.Ordinal);
        Assert.Contains("added, removed, replaced or changed too late", text, StringComparison.Ordinal);
    }

    /// <summary>The number of items stays the same, or changes when the first check is over.</summary>
    [Fact]
    public void ModelsReplacedOrAddedAfterTheFirstCheckAreAnError()
    {
        const string late = "error RAVM001: RaviaModel items were added, removed, replaced or changed too late";
        Model("Models/raw.glb", "raw");
        Project(Optimized);
        Run("restore");
        string targets = Path.Combine(App, "Directory.Build.targets");
        const string replace = """<RaviaModel Remove="Models/pump.glb" /><RaviaModel Include="Models/raw.glb" Optimize="true" />""";
        const string add = """<RaviaModel Include="Models/raw.glb" Optimize="true" />""";
        // Conditions of MSBuild do not see these two: another case, and the same file under another name.
        const string spelling = """<RaviaModel Remove="Models/pump.glb" /><RaviaModel Include="Models/Pump.glb" Optimize="true" />""";
        const string renamed = """<RaviaModel Remove="Models/pump.glb" /><RaviaModel Include="Models/pump.glb" Optimize="true" LogicalName="other.glb" />""";
        // A copy keeps what the item had, also anything that the build has noted on it.
        const string copied = """<Saved Include="@(RaviaModel)" /><RaviaModel Remove="@(RaviaModel)" /><RaviaModel Include="@(Saved)" LogicalName="other.glb" />""";
        const string changed = """<RaviaModel Update="Models/pump.glb" MaxTextureSize="64" />""";
        foreach (string text in new[]
        {
            $"<ItemGroup>{copied}</ItemGroup>",
            $"""<Target Name="Late" AfterTargets="_RaviaPrepareAssets"><ItemGroup>{copied}</ItemGroup></Target>""",
            $"<ItemGroup>{changed}</ItemGroup>",
            $"<ItemGroup>{spelling}</ItemGroup>",
            $"<ItemGroup>{renamed}</ItemGroup>",
            $"""<Target Name="Late" AfterTargets="_RaviaPrepareAssets"><ItemGroup>{spelling}</ItemGroup></Target>""",
            $"""<Target Name="Late" AfterTargets="_RaviaPrepareAssets"><ItemGroup>{renamed}</ItemGroup></Target>""",
            $"<ItemGroup>{replace}</ItemGroup>",
            $"""<Target Name="Late" AfterTargets="_RaviaPrepareAssets"><ItemGroup>{replace}</ItemGroup></Target>""",
            $"""<Target Name="Late" BeforeTargets="CoreCompile"><ItemGroup>{add}</ItemGroup></Target>""",
        })
        {
            File.WriteAllText(targets, $"<Project>{text}</Project>");
            Assert.Contains(late, Fails("build", "--no-restore"), StringComparison.Ordinal);
        }

        // Two names of one file, and then one of them twice.
        Project("""
            <RaviaModel Include="Models/pump.glb" LogicalName="a.glb" />
            <RaviaModel Include="Models/pump.glb" LogicalName="b.glb" />
            """);
        File.WriteAllText(targets, """
            <Project><ItemGroup>
              <Saved Include="@(RaviaModel->WithMetadataValue('LogicalName', 'a.glb'))" />
              <RaviaModel Remove="@(RaviaModel)" />
              <RaviaModel Include="@(Saved);@(Saved)" />
            </ItemGroup></Project>
            """);
        Assert.Contains(late, Fails("build", "--no-restore"), StringComparison.Ordinal);

        // Without any model before, and later than the first check.
        Project(string.Empty);
        File.WriteAllText(targets, $"""<Project><Target Name="Late" BeforeTargets="CoreCompile" DependsOnTargets="_RaviaCheckLateModels"><ItemGroup>{add}</ItemGroup></Target></Project>""");
        Assert.Contains(late, Fails("build", "--no-restore"), StringComparison.Ordinal);

        // The same again, with something of its own on it, is no change.
        Project(Optimized);
        File.WriteAllText(targets, """<Project><ItemGroup><Saved Include="@(RaviaModel)" Mine="1" /><RaviaModel Remove="@(RaviaModel)" /><RaviaModel Include="@(Saved)" /></ItemGroup></Project>""");
        Build("--no-restore");
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources());
    }

    /// <summary>"fr" looks like a language, and the SDK puts translated resources into an assembly of their own.</summary>
    [Fact]
    public void AModelNamedLikeATranslationStaysInTheApp()
    {
        Model("Models/pump.fr.glb", "raw");
        Project("""
            <RaviaModel Include="Models/pump.fr.glb" />
            <RaviaModel Include="Models/pump.glb" Optimize="true" LogicalName="Models/pump.de.glb" />
            """);
        Build();
        Assert.Equal(["Models/pump.de.glb=optimized:pump", "Models/pump.fr.glb=raw"], Resources());
        Assert.DoesNotContain(Files("bin"), static f => f.EndsWith(".resources.dll", StringComparison.Ordinal));
    }

    /// <summary>Two projects may have the same name and, with an absolute path, the same obj folder.</summary>
    [Fact]
    public async Task ProjectsOfOneNameInOneObjFolderKeepTheirOwnModels()
    {
        string shared = Path.Combine(_root, "shared-obj") + Path.DirectorySeparatorChar;
        var projects = new List<string>();
        foreach (string name in new[] { "one", "two" })
        {
            _folder = name;
            Model("Models/pump.glb", name);
            Project(Optimized);
            projects.Add(App);
        }

        string[] Outputs() => [.. Directory.GetFiles(shared, "pump.glb", SearchOption.AllDirectories).Select(File.ReadAllText).Order(StringComparer.Ordinal)];
        async Task Target(string folder, string target)
        {
            (int code, string text) = await Task.Run(() => Dotnet(folder, "msbuild", "App.csproj", "-nologo", $"-t:{target}", "-p:BuildingProject=true", $"-p:BaseIntermediateOutputPath={shared}"));
            Assert.True(code == 0, text);
        }

        await Task.WhenAll(projects.Select(folder => Target(folder, "_RaviaPrepareAssets")));
        Assert.Equal(["optimized:one", "optimized:two"], Outputs());

        // The second project cleans, and then has no model any more. Neither touches the first one.
        await Target(projects[1], "Clean");
        Assert.Equal(["optimized:one"], Outputs());
        await Target(projects[1], "_RaviaPrepareAssets");
        Project(string.Empty);
        await Target(projects[1], "_RaviaForgetModels");
        Assert.Equal(["optimized:one"], Outputs());
    }

    [UnixFact]
    public void PlatformsRuntimesAndProjectsKeepTheirOwnOutput()
    {
        // Asks for the path and starts the tool, without a compiler or a runtime pack.
        string[] Prepare(params string[] arguments)
        {
            Run("msbuild", ["-t:_RaviaPrepareAssets", "-p:BuildingProject=true", .. arguments]);
            return [.. Files("obj").Where(static f => f.EndsWith("Models/pump.glb", StringComparison.Ordinal))];
        }

        Project(Optimized);
        Assert.Single(Prepare());
        Assert.Equal(2, Prepare("-p:Platform=x64").Length);
        Assert.Equal(3, Prepare("-p:RuntimeIdentifier=osx-arm64").Length);
        Assert.Equal(3, Prepare().Length);

        // A second project in the same folder shares obj. It has no models and deletes only its own.
        string app = Path.Combine(App, "App.csproj"), other = Path.Combine(App, "Other.csproj");
        string text = File.ReadAllText(app);
        Project(string.Empty);
        File.Copy(app, other);
        File.WriteAllText(app, text);
        _project = "Other.csproj";
        Assert.Equal(3, Prepare().Length);
        Assert.Equal(3, Prepare("-p:RuntimeIdentifier=osx-arm64").Length);
    }

    [Fact]
    public void TheProjectFolderMayHaveAnyName()
    {
        string old = App;
        _folder = "a $HOME `b` 'c' (1) & d";
        Directory.Move(old, App);
        string node = Path.Combine(_root, "o'b");
        Directory.CreateDirectory(node);
        foreach (string file in Directory.GetFiles(_node.Folder)) File.Copy(file, Path.Combine(node, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(App, "Directory.Build.props"), $"<Project><PropertyGroup><RaviaModelNode>{Path.Combine(node, StandIn.Name)}</RaviaModelNode></PropertyGroup></Project>");
        Project(Optimized);
        Build();
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources());
    }

    [UnixFact]
    public void TwoFrameworksBuildInParallel_EachWithItsOwnOutput()
    {
        Project(Optimized, "<TargetFrameworks>net11.0;netstandard2.0</TargetFrameworks>");
        Build("-m:2");
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources("net11.0"));
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources("netstandard2.0"));
        Assert.Equal(2, Files("obj").Count(static f => f.EndsWith("Models/pump.glb", StringComparison.Ordinal)));
    }

    [UnixFact]
    public void DesignTimeBuildKnowsTheName_WithoutStartingTheTool()
    {
        Project(Optimized);
        Run("restore");
        string manifest = Run("msbuild", "-t:Compile", "-p:DesignTimeBuild=true", "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-getProperty:_RaviaAssetManifest");
        Assert.Equal("Models/pump.glb", manifest.Trim());

        // Each of the two properties is enough: an editor may run more than the Compile target.
        Run("msbuild", "-t:_RaviaPrepareAssets", "-p:DesignTimeBuild=true", "-p:BuildingProject=true");
        Run("msbuild", "-t:_RaviaPrepareAssets", "-p:BuildingProject=false");
        Assert.Equal(0, Runs);
    }

    [UnixFact]
    public void ProblemsAreBuildErrorsThatSayWhatToDo()
    {
        Project(Optimized);
        Run("restore");

        // `-t:Compile` alone does not start the tool either.
        string compile = Fails("msbuild", "-t:Compile");
        Assert.Contains("error RAVM003", compile, StringComparison.Ordinal);
        Assert.Contains("pump.glb", compile, StringComparison.Ordinal);
        Assert.Equal(0, Runs);

        string noTool = Fails("build", "--no-restore", "-p:RaviaModelToolDir=");
        Assert.Contains("error RAVM002", noTool, StringComparison.Ordinal);
        Assert.Contains("RaviaModelToolDir", noTool, StringComparison.Ordinal);
        Assert.Contains("Optimize=\"false\"", noTool, StringComparison.Ordinal);

        string noNode = Fails("build", "--no-restore", $"-p:RaviaModelNode={Path.Combine(_root, "no-node")}");
        Assert.Contains("error RAVM002", noNode, StringComparison.Ordinal);
        Assert.Contains("Node", noNode, StringComparison.Ordinal);

        Model("Models/pump.glb", "broken");
        string broken = Fails("build", "--no-restore");
        Assert.Matches(@"Models/pump\.glb\s*: error RAVM001: is broken", broken);
        Assert.DoesNotContain("RAVM002", broken, StringComparison.Ordinal); // Node and the tool are there

        Project(Optimized.Replace("true", "yes", StringComparison.Ordinal));
        Assert.Contains("error RAVM001: Optimize must be true or false, not \"yes\"", Fails("build", "--no-restore"), StringComparison.Ordinal);
    }

    [UnixFact]
    public void WithoutModelsNothingChanges()
    {
        Project(string.Empty);
        Run("restore");
        string[] query = ["-t:_RaviaPrepareCompilerProperties", "-getItem:RaviaAsset", "-getItem:EmbeddedResource", "-getItem:FileWrites"];
        string with = Run("msbuild", query);
        Project(string.Empty, import: false);
        Assert.Equal(Run("msbuild", query), with);
        Project(string.Empty);
        string log = Run("build", "--no-restore", "-v:diag");
        Assert.DoesNotContain("Done building target \"_RaviaOptimizeModels\"", log, StringComparison.Ordinal);
        Assert.DoesNotContain("ravia-models", string.Join('\n', Files("obj")), StringComparison.Ordinal);
        Assert.Equal(0, Runs);
    }

    /// <summary>
    /// The targets as a project gets them from a package: NuGet imports the file before the SDK's own targets. The package
    /// is made here from what the project file packs; <c>tools/pack-nuget.sh</c> checks the real one.
    /// </summary>
    [UnixFact]
    public void TheTargetsWorkFromAPackage()
    {
        XElement[] packed = [.. XDocument.Load(Path.Combine(s_addons, "Ravia.Three.Addons.csproj")).Descendants("None").Where(static e => (string?)e.Attribute("Pack") == "true")];
        Assert.Equal(["build", "buildTransitive"], packed.Select(static e => (string)e.Attribute("PackagePath")!).Order(StringComparer.Ordinal));
        Assert.All(packed, static e => Assert.Equal("buildTransitive/Ravia.Three.Addons.targets", (string)e.Attribute("Include")!));

        string feed = Path.Combine(_root, "feed");
        Directory.CreateDirectory(feed);
        using (ZipArchive zip = ZipFile.Open(Path.Combine(feed, "Ravia.Three.Addons.1.0.0.nupkg"), ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("Ravia.Three.Addons.nuspec").Open()))
                writer.Write("""<package><metadata><id>Ravia.Three.Addons</id><version>1.0.0</version><authors>t</authors><description>t</description></metadata></package>""");
            foreach (XElement e in packed) zip.CreateEntryFromFile(s_targets, $"{(string)e.Attribute("PackagePath")!}/Ravia.Three.Addons.targets");
        }

        File.WriteAllText(Path.Combine(_root, "nuget.config"), $"""<configuration><packageSources><clear /><add key="local" value="{feed}" /></packageSources></configuration>""");
        Project(
            Optimized + """<PackageReference Include="Ravia.Three.Addons" Version="1.0.0" />""",
            $"<TargetFramework>net11.0</TargetFramework><RestorePackagesPath>{Path.Combine(_root, "packages")}</RestorePackagesPath>",
            import: false);
        Build();
        Assert.Equal(["Models/pump.glb=optimized:pump"], Resources());
        Assert.DoesNotContain(Files("bin"), static f => f.EndsWith(".mjs", StringComparison.Ordinal));
    }

    private void Model(string path, string content)
    {
        string file = Path.Combine(App, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    private void Project(string items, string framework = "<TargetFramework>net11.0</TargetFramework>", bool import = true) =>
        File.WriteAllText(Path.Combine(App, "App.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                {framework}
                <RaviaModelToolDir Condition="'$(RaviaModelToolDir)' == ''">{_tool}</RaviaModelToolDir>
                <RaviaModelNode Condition="'$(RaviaModelNode)' == ''">{Path.Combine(_node.Folder, StandIn.Name)}</RaviaModelNode>
              </PropertyGroup>
              <Import Project="{s_props}" />
              <ItemGroup>
                {items}
              </ItemGroup>
              {(import ? $"""<Import Project="{s_targets}" />""" : string.Empty)}
            </Project>
            """);

    private string Assembly(string framework = "net11.0") => Path.Combine(App, "bin", "Debug", framework, "App.dll");

    private void Build(params string[] arguments) => Run("build", arguments);

    private string[] Files(string folder) => Directory.Exists(Path.Combine(App, folder))
        ? [.. Directory.EnumerateFiles(Path.Combine(App, folder), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(App, f).Replace('\\', '/'))]
        : [];

    /// <summary>"name=content" of every embedded resource.</summary>
    private string[] Resources(string framework = "net11.0")
    {
        using var pe = new PEReader(File.OpenRead(Assembly(framework)));
        MetadataReader metadata = pe.GetMetadataReader();
        int start = pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress;
        var found = new List<string>();
        foreach (ManifestResourceHandle handle in metadata.ManifestResources)
        {
            ManifestResource resource = metadata.GetManifestResource(handle);
            BlobReader data = pe.GetSectionData(start + (int)resource.Offset).GetReader();
            found.Add($"{metadata.GetString(resource.Name)}={Encoding.UTF8.GetString(data.ReadBytes(data.ReadInt32()))}");
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }

    private string Run(string command, params string[] arguments)
    {
        (int code, string text) = Start(command, arguments);
        Assert.True(code == 0, $"dotnet {command} {string.Join(' ', arguments)}: {code}\n{text}");
        return text;
    }

    private string Fails(string command, params string[] arguments)
    {
        (int code, string text) = Start(command, arguments);
        Assert.True(code != 0, $"dotnet {command} {string.Join(' ', arguments)} should fail\n{text}");
        return text;
    }

    private (int Code, string Text) Start(string command, string[] arguments) =>
        Dotnet(App, [command, Path.Combine(App, _project), "-nologo", .. arguments]);

    private static (int Code, string Text) Dotnet(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        foreach (string name in start.Environment.Keys.Where(static k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToArray()) start.Environment.Remove(name);
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["UseSharedCompilation"] = "false";
        // The stand-in is started by itself, not by `dotnet`, and has to find the same runtime.
        start.Environment["DOTNET_ROOT"] = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }

    private static string FindRepo()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Directory.Packages.props"))) return d.FullName;
        throw new InvalidOperationException("The repository root was not found.");
    }
}
