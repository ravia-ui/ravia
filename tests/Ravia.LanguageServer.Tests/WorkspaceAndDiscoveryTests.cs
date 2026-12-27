using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class WorkspaceAndDiscoveryTests
{
    [Fact]
    public void ProjectDiscovery_SelectsPreferredTargetFramework_PrefersNet11AndDesktopOverMobile()
    {
        Assert.Equal("net11.0", ProjectDiscovery.SelectPreferredTargetFramework("net11.0", null));
        Assert.Equal("net11.0", ProjectDiscovery.SelectPreferredTargetFramework(null, "net11.0-ios;net11.0-android;net11.0"));
        Assert.Equal("net10.0", ProjectDiscovery.SelectPreferredTargetFramework(null, "net10.0-ios;net10.0;net10.0-android"));
        Assert.Equal("net11.0-ios", ProjectDiscovery.SelectPreferredTargetFramework(null, "net11.0-ios;net11.0-android"));
        Assert.Null(ProjectDiscovery.SelectPreferredTargetFramework(null, "   "));
    }

    [Fact]
    public void ProjectDiscovery_FindsOwningCsprojRootNamespaceAndPeerRaviaFiles()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia_lsp_disc_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(tempRoot, "Components"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "bin"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "obj"));

            string csproj = Path.Combine(tempRoot, "Demo.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net11.0-ios;net11.0</TargetFrameworks>
                    <RootNamespace>Demo.Ui</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string appRavia = Path.Combine(tempRoot, "App.ravia");
            string appCs = Path.Combine(tempRoot, "App.ravia.cs");
            string cardRavia = Path.Combine(tempRoot, "Components", "CounterCard.ravia");
            string ignoredObjCs = Path.Combine(tempRoot, "obj", "Generated.cs");
            File.WriteAllText(appRavia, "<Col />");
            File.WriteAllText(appCs, "namespace Demo.Ui; public partial class App {}");
            File.WriteAllText(cardRavia, "<Box />");
            File.WriteAllText(ignoredObjCs, "// ignored");

            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(appRavia);
            Assert.Equal(Path.GetFullPath(csproj), info.ProjectFilePath);
            Assert.Equal("Demo.Ui", info.RootNamespace);
            Assert.Equal("net11.0", info.PreferredTargetFramework);
            Assert.Contains(info.SiblingCSharpFiles, p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(appCs), StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(info.SiblingCSharpFiles, p => p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.True(info.PeerRaviaFilesByComponent.ContainsKey("App"));
            Assert.True(info.PeerRaviaFilesByComponent.ContainsKey("CounterCard"));

            // Repeated lookup across subfolders shares the same project-scoped discovery cache until invalidated.
            DiscoveredProjectInfo cached = ProjectDiscovery.DiscoverForFile(appRavia);
            Assert.Same(info, cached);
            DiscoveredProjectInfo subfolderCached = ProjectDiscovery.DiscoverForFile(cardRavia);
            Assert.Same(info, subfolderCached);

            string newPeer = Path.Combine(tempRoot, "Components", "Badge.ravia");
            File.WriteAllText(newPeer, "<Box />");
            Assert.False(ProjectDiscovery.DiscoverForFile(appRavia).PeerRaviaFilesByComponent.ContainsKey("Badge"));

            ProjectDiscovery.Invalidate(newPeer);
            DiscoveredProjectInfo refreshed = ProjectDiscovery.DiscoverForFile(appRavia);
            Assert.NotSame(info, refreshed);
            Assert.True(refreshed.PeerRaviaFilesByComponent.ContainsKey("Badge"));

            // Changing RootNamespace in .csproj refreshes already-open documents in DocumentStore.
            var store = new DocumentStore();
            string appUri = PositionMapper.FilePathToUri(appRavia);
            OpenDocument openDoc = store.Upsert(appUri, 1, "<Col />");
            Assert.Equal("Demo.Ui", openDoc.RootNamespace);
            Assert.Equal("Demo.Ui", openDoc.Parsed.Namespace);

            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Renamed.Namespace</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            ProjectDiscovery.Invalidate(csproj);
            store.RefreshMetadata(csproj);

            Assert.True(store.TryGet(appUri, out OpenDocument updatedDoc));
            Assert.Equal("Renamed.Namespace", updatedDoc.RootNamespace);
            Assert.Equal("Renamed.Namespace", updatedDoc.Parsed.Namespace);
            Assert.Contains("namespace Renamed.Namespace;", updatedDoc.Projected.ProjectedCode, StringComparison.Ordinal);

            // Batch refresh scoped to another directory does not include unaffected open documents.
            string unrelatedFile = Path.Combine(Path.GetTempPath(), "unrelated_ravia_proj_" + Guid.NewGuid().ToString("N"), "Other.cs");
            List<OpenDocument> affected = store.RefreshMetadata(new[] { unrelatedFile });
            Assert.Empty(affected);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void MsBuildProjectLoader_ExcludeOpenMarkupFromAdditionalDocuments_RemovesOnlyActiveFile()
    {
        using var adhoc = new AdhocWorkspace();
        ProjectId projId = ProjectId.CreateNewId();
        string openPath = Path.Combine(Path.GetTempPath(), "App.ravia");
        string peerPath = Path.Combine(Path.GetTempPath(), "CounterCard.ravia");

        ProjectInfo projInfo = ProjectInfo.Create(projId, VersionStamp.Create(), "TestProj", "TestProj", LanguageNames.CSharp)
            .WithAdditionalDocuments(new[]
            {
                DocumentInfo.Create(DocumentId.CreateNewId(projId), "App.ravia", loader: TextLoader.From(TextAndVersion.Create(SourceText.From("<Col />"), VersionStamp.Create())), filePath: openPath),
                DocumentInfo.Create(DocumentId.CreateNewId(projId), "CounterCard.ravia", loader: TextLoader.From(TextAndVersion.Create(SourceText.From("<Box />"), VersionStamp.Create())), filePath: peerPath),
            });

        Project proj = adhoc.AddProject(projInfo);
        Assert.Equal(2, proj.AdditionalDocuments.Count());

        Project filtered = MsBuildProjectLoader.ExcludeOpenMarkupFromAdditionalDocuments(proj, openPath);
        TextDocument remaining = Assert.Single(filtered.AdditionalDocuments);
        Assert.Equal(peerPath, remaining.FilePath);
    }

    [Fact]
    public async Task DirectCompilationWorkspace_AndMsBuildFallback_ResolveDiskFilesAndInvalidate()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia_lsp_ws_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string appRavia = Path.Combine(tempRoot, "App.ravia");
            string appCs = Path.Combine(tempRoot, "App.ravia.cs");
            string cardRavia = Path.Combine(tempRoot, "CounterCard.ravia");

            File.WriteAllText(cardRavia, "<Box><Text>Card</Text></Box>");
            File.WriteAllText(appCs, """
                namespace DemoApp;
                public readonly record struct ChatMessage(int Id, string Body, bool IsUser);
                public partial class App
                {
                    private ChatMessage[] _messages = System.Array.Empty<ChatMessage>();
                    private void HandleClick() { }
                }
                """);
            string raviaSource = """
                <Col>
                    @foreach (ChatMessage msg in _messages)
                    {
                        <Text>@msg.Body</Text>
                    }
                    <CounterCard />
                </Col>
                """;
            File.WriteAllText(appRavia, raviaSource);

            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(appRavia), 1, raviaSource);

            MetadataReference[] refs =
            {
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            };
            using var direct = new DirectCompilationWorkspace(extraReferences: refs);
            using var ws = new MsBuildRoslynWorkspace(fallback: direct, enableMsBuild: false);

            SemanticSnapshot? snap = await ws.GetSemanticSnapshotAsync(doc);
            Assert.NotNull(snap);
            Assert.True(snap!.PeerRaviaFilesByComponent.ContainsKey("CounterCard"));

            // Ensure invalidation clears cached .cs trees so disk updates take effect.
            ws.InvalidateFile(appCs);
            SemanticSnapshot? snap2 = await ws.GetSemanticSnapshotAsync(doc);
            Assert.NotNull(snap2);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MsBuildRoslynWorkspace_FallsBackGracefullyOnMalformedCsproj()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia_lsp_badproj_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            File.WriteAllText(Path.Combine(tempRoot, "Broken.csproj"), "<Project><NotValid");
            string appRavia = Path.Combine(tempRoot, "App.ravia");
            File.WriteAllText(appRavia, "<Col><Text>Hi</Text></Col>");

            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(appRavia), 1, "<Col><Text>Hi</Text></Col>");

            using var logWriter = new StringWriter();
            MetadataReference[] refs =
            {
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            };
            using var fallback = new DirectCompilationWorkspace(extraReferences: refs);
            using var ws = new MsBuildRoslynWorkspace(fallback: fallback, logWriter: logWriter, enableMsBuild: true);

            SemanticSnapshot? snap = await ws.GetSemanticSnapshotAsync(doc);
            Assert.NotNull(snap);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MsBuildRoslynWorkspace_LoadsRealM2cSharedProjectWhenSdkAvailable()
    {
        // Locate the repo's real M2c.Shared project to verify real MSBuildWorkspace path end-to-end.
        string? dir = AppContext.BaseDirectory;
        string? repoRoot = null;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                repoRoot = dir;
                break;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(repoRoot);
        string appRavia = Path.Combine(repoRoot!, "samples", "Ravia.Samples.M2c.Shared", "App.ravia");
        Assert.True(File.Exists(appRavia));

        string source = await File.ReadAllTextAsync(appRavia);
        var store = new DocumentStore();
        OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(appRavia), 1, source);

        using var logs = new StringWriter();
        using var ws = new MsBuildRoslynWorkspace(logWriter: logs, enableMsBuild: true);
        SemanticSnapshot? snap = await ws.GetSemanticSnapshotAsync(doc);
        Assert.NotNull(snap);
        Assert.NotNull(snap!.SemanticModel);

        // Second call exercises cached project path + existing virtual doc update, then invalidate cleans up.
        SemanticSnapshot? snap2 = await ws.GetSemanticSnapshotAsync(doc);
        Assert.NotNull(snap2);
        ws.InvalidateFile(appRavia + ".cs");
    }

    [Fact]
    public async Task DependentProjects_AreRefreshedAndInvalidatedWhenReferencedLibrarySourceChanges()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia_lsp_dep_" + Guid.NewGuid().ToString("N"));
        try
        {
            string libDir = Path.Combine(tempRoot, "Lib");
            string appDir = Path.Combine(tempRoot, "App");
            string otherDir = Path.Combine(tempRoot, "Other");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(otherDir);

            string libCsproj = Path.Combine(libDir, "Lib.csproj");
            string libModel = Path.Combine(libDir, "Model.cs");
            string appCsproj = Path.Combine(appDir, "App.csproj");
            string appRavia = Path.Combine(appDir, "App.ravia");
            string otherCsproj = Path.Combine(otherDir, "Other.csproj");
            string otherRavia = Path.Combine(otherDir, "Other.ravia");

            File.WriteAllText(libCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(libModel, "namespace Lib; public readonly record struct LibItem(string Name);");
            File.WriteAllText(appCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup>
                </Project>
                """);
            File.WriteAllText(appRavia, "<Col />");
            File.WriteAllText(otherCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(otherRavia, "<Box />");

            DiscoveredProjectInfo appInfo = ProjectDiscovery.DiscoverForFile(appRavia);
            Assert.Contains(Path.GetFullPath(libDir), appInfo.ReferencedProjectDirectories);

            var store = new DocumentStore();
            OpenDocument appDoc = store.Upsert(PositionMapper.FilePathToUri(appRavia), 1, "<Col />");
            OpenDocument otherDoc = store.Upsert(PositionMapper.FilePathToUri(otherRavia), 1, "<Box />");

            ProjectDiscovery.Invalidate(libModel);
            List<OpenDocument> affected = store.RefreshMetadata(new[] { libModel });
            Assert.Contains(affected, d => d.Uri == appDoc.Uri);
            Assert.DoesNotContain(affected, d => d.Uri == otherDoc.Uri);

            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(appCsproj, libModel));
            Assert.False(MsBuildRoslynWorkspace.IsProjectAffectedByChange(otherCsproj, libModel));

            // Property-based `$(RefDir)` or `<Import>` marks graph unresolved -> conservative invalidation when MSBuild graph is unavailable,
            // and exact filtering once MSBuild-evaluated references are supplied.
            string dynamicDir = Path.Combine(tempRoot, "DynamicApp");
            Directory.CreateDirectory(dynamicDir);
            string dynamicCsproj = Path.Combine(dynamicDir, "DynamicApp.csproj");
            string dynamicRavia = Path.Combine(dynamicDir, "App.ravia");
            File.WriteAllText(dynamicCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="$(RefDir)/Lib.csproj" /></ItemGroup>
                </Project>
                """);
            File.WriteAllText(dynamicRavia, "<Col />");

            DiscoveredProjectInfo dynInfo = ProjectDiscovery.DiscoverForFile(dynamicRavia);
            Assert.True(dynInfo.HasUnresolvedProjectGraph);
            OpenDocument dynDoc = store.Upsert(PositionMapper.FilePathToUri(dynamicRavia), 1, "<Col />");

            // Without evaluated MSBuild refs, unresolved graph conservatively invalidates & refreshes.
            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(dynamicCsproj, libModel));
            List<OpenDocument> conservative = store.RefreshMetadata(new[] { libModel });
            Assert.Contains(conservative, d => d.Uri == dynDoc.Uri);

            // With evaluated MSBuild refs, exact graph determines membership (Lib = true, Other = false).
            var evaluatedRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(libDir) };
            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(dynamicCsproj, libModel, evaluatedReferencedDirs: evaluatedRefs));
            Assert.False(MsBuildRoslynWorkspace.IsProjectAffectedByChange(dynamicCsproj, otherRavia, evaluatedReferencedDirs: evaluatedRefs));

            List<OpenDocument> exactHit = store.RefreshMetadata(new[] { libModel }, _ => evaluatedRefs);
            Assert.Contains(exactHit, d => d.Uri == dynDoc.Uri);
            List<OpenDocument> exactMiss = store.RefreshMetadata(new[] { Path.Combine(otherDir, "Model.cs") }, _ => evaluatedRefs);
            Assert.DoesNotContain(exactMiss, d => d.Uri == dynDoc.Uri);

            // Implicit Directory.Build.props in an ancestor folder declaring <ProjectReference> marks graph unresolved,
            // and changing a shared .props/.targets file invalidates & refreshes dependent projects.
            string implicitRoot = Path.Combine(tempRoot, "ImplicitRoot");
            string implicitAppDir = Path.Combine(implicitRoot, "SubApp");
            Directory.CreateDirectory(implicitAppDir);
            string sharedProps = Path.Combine(implicitRoot, "Directory.Build.props");
            string implicitCsproj = Path.Combine(implicitAppDir, "SubApp.csproj");
            string implicitRavia = Path.Combine(implicitAppDir, "App.ravia");
            File.WriteAllText(sharedProps, """
                <Project>
                  <PropertyGroup><RootNamespace>Inherited.Ui</RootNamespace></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../../Lib/Lib.csproj" /></ItemGroup>
                </Project>
                """);
            File.WriteAllText(implicitCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(implicitRavia, "<Col />");

            DiscoveredProjectInfo implicitInfo = ProjectDiscovery.DiscoverForFile(implicitRavia);
            Assert.True(implicitInfo.HasUnresolvedProjectGraph);
            Assert.Equal("Inherited.Ui", implicitInfo.RootNamespace);
            OpenDocument implicitDoc = store.Upsert(PositionMapper.FilePathToUri(implicitRavia), 1, "<Col />");
            Assert.Equal("Inherited.Ui", implicitDoc.Parsed.Namespace);
            Assert.Contains(store.RefreshMetadata(new[] { libModel }), d => d.Uri == implicitDoc.Uri);

            // Updating RootNamespace in shared Directory.Build.props updates open document namespace on refresh.
            File.WriteAllText(sharedProps, """
                <Project>
                  <PropertyGroup><RootNamespace>Inherited.Updated</RootNamespace></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../../Lib/Lib.csproj" /></ItemGroup>
                </Project>
                """);
            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(appCsproj, sharedProps, evaluatedReferencedDirs: evaluatedRefs));
            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(otherCsproj, Path.Combine(implicitRoot, "Common.targets")));
            ProjectDiscovery.Invalidate(sharedProps);
            List<OpenDocument> propsAffected = store.RefreshMetadata(new[] { sharedProps });
            Assert.Contains(propsAffected, d => d.Uri == appDoc.Uri);
            Assert.Contains(propsAffected, d => d.Uri == implicitDoc.Uri && d.Parsed.Namespace == "Inherited.Updated");

            // Generated obj/*.nuget.g.props is scoped to its owning project + dependents, NOT unrelated projects!
            string otherObjProps = Path.Combine(otherDir, "obj", "Other.csproj.nuget.g.props");
            Assert.True(ProjectDiscovery.IsGeneratedBuildOutputPath(otherObjProps));
            Assert.True(MsBuildRoslynWorkspace.IsProjectAffectedByChange(otherCsproj, otherObjProps));
            Assert.False(MsBuildRoslynWorkspace.IsProjectAffectedByChange(appCsproj, otherObjProps, evaluatedReferencedDirs: evaluatedRefs));
            List<OpenDocument> objAffected = store.RefreshMetadata(new[] { otherObjProps }, _ => evaluatedRefs);
            Assert.Contains(objAffected, d => d.Uri == otherDoc.Uri);
            Assert.DoesNotContain(objAffected, d => d.Uri == appDoc.Uri);

            // Project located under an ancestor directory named `bin` (`.../bin/Widgets/Widgets.csproj`) with
            // `<RootNamespace>Demo.$(AssemblyName)</RootNamespace>` (defaulting AssemblyName -> project name)
            // and a nested source directory `src/bin/State.cs` preserves nested sources and only treats top-level
            // `<ProjectDir>/obj/...` and `<ProjectDir>/bin/...` as generated output.
            string underBinDir = Path.Combine(tempRoot, "bin", "Widgets");
            string nestedBinSrcDir = Path.Combine(underBinDir, "src", "bin");
            Directory.CreateDirectory(nestedBinSrcDir);
            string widgetsCsproj = Path.Combine(underBinDir, "Widgets.csproj");
            string widgetsProps = Path.Combine(underBinDir, "Shared.props");
            string widgetsCs = Path.Combine(underBinDir, "Widget.ravia.cs");
            string nestedBinStateCs = Path.Combine(nestedBinSrcDir, "State.cs");
            string widgetsObjProps = Path.Combine(underBinDir, "obj", "Widgets.csproj.nuget.g.props");
            File.WriteAllText(widgetsCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Demo.$(AssemblyName)</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(widgetsCs, "namespace Demo.Widgets; public partial class Widget {}");
            File.WriteAllText(nestedBinStateCs, "namespace Demo.Widgets; public sealed class State {}");

            // Nested project under Widgets (`Widgets/NestedSub/NestedSub.csproj`): its `obj/` must NOT leak into Widgets!
            string nestedProjObjDir = Path.Combine(underBinDir, "NestedSub", "obj");
            Directory.CreateDirectory(nestedProjObjDir);
            File.WriteAllText(Path.Combine(underBinDir, "NestedSub", "NestedSub.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string nestedProjObjCs = Path.Combine(nestedProjObjDir, "Generated.cs");
            File.WriteAllText(nestedProjObjCs, "namespace Demo.Widgets; public partial class Widget { private int _leakedField; }");

            DiscoveredProjectInfo widgetsInfo = ProjectDiscovery.DiscoverForFile(widgetsCs);
            Assert.Equal("Demo.Widgets", widgetsInfo.RootNamespace);
            Assert.Contains(widgetsInfo.SiblingCSharpFiles, p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(nestedBinStateCs), StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(widgetsInfo.SiblingCSharpFiles, p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(nestedProjObjCs), StringComparison.OrdinalIgnoreCase));
            Assert.False(ProjectDiscovery.IsGeneratedBuildOutputPath(widgetsCs));
            Assert.False(ProjectDiscovery.IsGeneratedBuildOutputPath(nestedBinStateCs));
            Assert.False(ProjectDiscovery.IsGeneratedBuildOutputPath(widgetsProps));
            Assert.True(ProjectDiscovery.IsGeneratedBuildOutputPath(widgetsObjProps));
            Assert.True(ProjectDiscovery.IsGeneratedBuildOutputPath(nestedProjObjCs));

            // Inherited AssemblyName in Directory.Build.props must resolve BEFORE expanding $(AssemblyName) in .csproj RootNamespace!
            string inheritedAsmRoot = Path.Combine(tempRoot, "InheritedAsm");
            string inheritedAsmApp = Path.Combine(inheritedAsmRoot, "App");
            Directory.CreateDirectory(inheritedAsmApp);
            File.WriteAllText(Path.Combine(inheritedAsmRoot, "Directory.Build.props"), "<Project><PropertyGroup><AssemblyName>Company.App</AssemblyName></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(inheritedAsmApp, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>$(AssemblyName).Ui</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            string inheritedAsmRavia = Path.Combine(inheritedAsmApp, "App.ravia");
            File.WriteAllText(inheritedAsmRavia, "<Col />");
            Assert.Equal("Company.App.Ui", ProjectDiscovery.DiscoverForFile(inheritedAsmRavia).RootNamespace);

            // Conditional Release-only TargetFramework / RootNamespace must NOT override unconditional defaults,
            // and single-TFM projects must not be marked IsMultiTargeted.
            string condDir = Path.Combine(tempRoot, "CondApp");
            Directory.CreateDirectory(condDir);
            File.WriteAllText(Path.Combine(condDir, "CondApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <Configuration>Debug</Configuration>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Debug.Default</RootNamespace>
                  </PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                    <TargetFramework>net10.0</TargetFramework>
                    <RootNamespace>Release.Only</RootNamespace>
                  </PropertyGroup>
                  <PropertyGroup>
                    <TargetFramework Condition="'$(Alt)' == 'true'">net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
            string condRavia = Path.Combine(condDir, "App.ravia");
            File.WriteAllText(condRavia, "<Col />");
            DiscoveredProjectInfo condInfo = ProjectDiscovery.DiscoverForFile(condRavia);
            Assert.Equal("net11.0", condInfo.PreferredTargetFramework);
            Assert.Equal("Debug.Default", condInfo.RootNamespace);
            Assert.False(condInfo.IsMultiTargeted);

            // MSBuild nearest Directory.Build.props boundary: outer props must NOT apply when a nearer props exists without <Import>.
            string boundaryOuter = Path.Combine(tempRoot, "BoundaryOuter");
            string boundaryInner = Path.Combine(boundaryOuter, "Inner");
            string boundaryChained = Path.Combine(boundaryOuter, "Chained");
            Directory.CreateDirectory(boundaryInner);
            Directory.CreateDirectory(boundaryChained);
            File.WriteAllText(Path.Combine(boundaryOuter, "Directory.Build.props"), "<Project><PropertyGroup><RootNamespace>Outer.Ns</RootNamespace></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(boundaryInner, "Directory.Build.props"), "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(boundaryInner, "InnerApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string innerRavia = Path.Combine(boundaryInner, "App.ravia");
            File.WriteAllText(innerRavia, "<Col />");
            Assert.Equal("InnerApp", ProjectDiscovery.DiscoverForFile(innerRavia).RootNamespace);

            File.WriteAllText(Path.Combine(boundaryChained, "Directory.Build.props"), """
                <Project>
                  <Import Project="../Directory.Build.props" />
                  <PropertyGroup><Nullable>enable</Nullable></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(boundaryChained, "ChainedApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string chainedRavia = Path.Combine(boundaryChained, "App.ravia");
            File.WriteAllText(chainedRavia, "<Col />");
            Assert.Equal("Outer.Ns", ProjectDiscovery.DiscoverForFile(chainedRavia).RootNamespace);

            // Unrelated <Import> in nearest Directory.Build.props must NOT pull outer Directory.Build.props;
            // instead, only the explicitly imported file (when its Condition is true) is evaluated.
            string boundaryUnrelated = Path.Combine(boundaryOuter, "Unrelated");
            Directory.CreateDirectory(boundaryUnrelated);
            File.WriteAllText(Path.Combine(boundaryUnrelated, "Other.props"), "<Project><PropertyGroup><CustomFlag>true</CustomFlag></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(boundaryUnrelated, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup><Configuration>Debug</Configuration></PropertyGroup>
                  <Import Project="Other.props" Condition="Exists('Other.props')" />
                  <Import Project="../Directory.Build.props" Condition="'$(Configuration)' == 'Release'" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(boundaryUnrelated, "UnrelatedApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string unrelatedRavia = Path.Combine(boundaryUnrelated, "App.ravia");
            File.WriteAllText(unrelatedRavia, "<Col />");
            Assert.Equal("UnrelatedApp", ProjectDiscovery.DiscoverForFile(unrelatedRavia).RootNamespace);

            // Idiomatic MSBuild GetPathOfFileAbove chain (with Condition guard) resolves the outer Directory.Build.props.
            string boundaryAbove = Path.Combine(boundaryOuter, "Above");
            Directory.CreateDirectory(boundaryAbove);
            File.WriteAllText(Path.Combine(boundaryAbove, "Directory.Build.props"), """
                <Project>
                  <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))"
                          Condition="'' != '$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))'" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(boundaryAbove, "AboveApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string aboveRavia = Path.Combine(boundaryAbove, "App.ravia");
            File.WriteAllText(aboveRavia, "<Col />");
            Assert.Equal("Outer.Ns", ProjectDiscovery.DiscoverForFile(aboveRavia).RootNamespace);

            // Active conditional Debug RootNamespace + TargetFrameworks override in both fallback discovery and MSBuild evaluation.
            string activeCondDir = Path.Combine(tempRoot, "ActiveCondApp");
            Directory.CreateDirectory(activeCondDir);
            string activeCondCsproj = Path.Combine(activeCondDir, "ActiveCondApp.csproj");
            File.WriteAllText(activeCondCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <Configuration>Debug</Configuration>
                    <Platform>AnyCPU</Platform>
                    <TargetFrameworks>net10.0;net10.0-ios</TargetFrameworks>
                    <RootNamespace>Base.Ns</RootNamespace>
                  </PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Debug' and '$(Platform)' == 'AnyCPU'">
                    <TargetFrameworks>net11.0-ios;net11.0</TargetFrameworks>
                    <RootNamespace>Debug.Active.Ns</RootNamespace>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Configuration)' == 'Release' or false">
                      <PropertyGroup><RootNamespace>Release.Choose.Ns</RootNamespace></PropertyGroup>
                    </When>
                    <Otherwise>
                      <PropertyGroup Condition="!Exists('NonExistentMarker.txt') and '$(RootNamespace)' != ''">
                        <AssemblyName>DebugActiveAsm</AssemblyName>
                      </PropertyGroup>
                    </Otherwise>
                  </Choose>
                </Project>
                """);
            string activeCondRavia = Path.Combine(activeCondDir, "App.ravia");
            string activeCondCs = Path.Combine(activeCondDir, "App.ravia.cs");
            File.WriteAllText(activeCondRavia, "<Col><Text>@_debugTitle</Text></Col>");
            File.WriteAllText(activeCondCs, "namespace Debug.Active.Ns; public partial class App { private string _debugTitle = \"ok\"; }");
            DiscoveredProjectInfo activeCondInfo = ProjectDiscovery.DiscoverForFile(activeCondRavia);
            Assert.Equal("Debug.Active.Ns", activeCondInfo.RootNamespace);
            Assert.Equal("net11.0", activeCondInfo.PreferredTargetFramework);
            Assert.True(activeCondInfo.IsMultiTargeted);

            // Fallback mode resolves code-behind in the active conditional Debug namespace with zero CS0103 errors.
            OpenDocument activeCondDoc = store.Upsert(PositionMapper.FilePathToUri(activeCondRavia), 1, "<Col><Text>@_debugTitle</Text></Col>");
            using (var directWs = new DirectCompilationWorkspace(extraReferences: new[] { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) }))
            {
                SemanticSnapshot? activeSnap = await directWs.GetSemanticSnapshotAsync(activeCondDoc);
                Assert.NotNull(activeSnap);
                Assert.Equal("Debug.Active.Ns", activeSnap!.EffectiveNamespace);
                Assert.DoesNotContain(activeSnap.SemanticModel.GetDiagnostics(), d => d.Id == "CS0103");
            }

            // Real MSBuild evaluation selects the active conditional TargetFrameworks override (`net11.0`),
            // while single-TFM projects return null so MSBuildWorkspace evaluates them natively.
            Assert.Equal("net11.0", MsBuildProjectLoader.ResolveGlobalTargetFramework(activeCondCsproj, "net10.0"));
            Assert.Null(MsBuildProjectLoader.ResolveGlobalTargetFramework(Path.Combine(condDir, "CondApp.csproj"), "net10.0"));

            // Exercise FallbackMsBuildEvaluator condition operators (numeric, version, OS platform, HasTrailingSlash, unknown function).
            var evalProps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Ver"] = "2.1",
                ["Num"] = "10",
                ["Dir"] = activeCondDir + Path.DirectorySeparatorChar,
            };
            Assert.True(FallbackMsBuildEvaluator.EvaluateCondition("'$(Num)' >= '10' and '$(Num)' > '5' and '$(Num)' < '20' and '$(Num)' <= '10'", activeCondDir, evalProps));
            Assert.True(FallbackMsBuildEvaluator.EvaluateCondition("'$(Ver)' > '1.9' and '$(Ver)' <= '2.1'", activeCondDir, evalProps));
            Assert.True(FallbackMsBuildEvaluator.EvaluateCondition("HasTrailingSlash('$(Dir)')", activeCondDir, evalProps));
            Assert.True(FallbackMsBuildEvaluator.EvaluateCondition(
                "$([MSBuild]::IsOSPlatform('OSX')) or $([MSBuild]::IsOSPlatform('Linux')) or $([MSBuild]::IsOSPlatform('Windows'))",
                activeCondDir,
                evalProps));
            Assert.Null(FallbackMsBuildEvaluator.EvaluateCondition("$([System.Environment]::GetEnvironmentVariable('PATH')) == 'x'", activeCondDir, evalProps));
            Assert.Null(FallbackMsBuildEvaluator.EvaluateCondition("UnknownFunc('a')", activeCondDir, evalProps));

            // 1. Conditional <ImportGroup> + undefined property expansion in both <Import> paths and property assignments.
            string importGroupDir = Path.Combine(tempRoot, "ImportGroupApp");
            Directory.CreateDirectory(importGroupDir);
            File.WriteAllText(Path.Combine(importGroupDir, "DebugNs.props"), """
                <Project>
                  <PropertyGroup>
                    <RootNamespace>Company.$(UnsetSegment)Ui</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(importGroupDir, "ReleaseNs.props"), """
                <Project>
                  <PropertyGroup>
                    <RootNamespace>Release.Ignored.Ns</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(importGroupDir, "ImportGroupApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <Configuration>Debug</Configuration>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ImportGroup Condition="'$(Configuration)' == 'Debug'">
                    <Import Project="$(UnsetPrefix)DebugNs.props" />
                  </ImportGroup>
                  <ImportGroup Condition="'$(Configuration)' == 'Release'">
                    <Import Project="ReleaseNs.props" />
                  </ImportGroup>
                </Project>
                """);
            string importGroupRavia = Path.Combine(importGroupDir, "App.ravia");
            string importGroupCs = Path.Combine(importGroupDir, "App.ravia.cs");
            File.WriteAllText(importGroupRavia, "<Col><Text>@_label</Text></Col>");
            File.WriteAllText(importGroupCs, "namespace Company.Ui; public partial class App { private string _label = \"hi\"; }");
            DiscoveredProjectInfo importGroupInfo = ProjectDiscovery.DiscoverForFile(importGroupRavia);
            Assert.Equal("Company.Ui", importGroupInfo.RootNamespace);

            OpenDocument importGroupDoc = store.Upsert(PositionMapper.FilePathToUri(importGroupRavia), 1, "<Col><Text>@_label</Text></Col>");
            using (var directWs = new DirectCompilationWorkspace(extraReferences: new[] { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) }))
            {
                SemanticSnapshot? igSnap = await directWs.GetSemanticSnapshotAsync(importGroupDoc);
                Assert.NotNull(igSnap);
                Assert.Equal("Company.Ui", igSnap!.EffectiveNamespace);
                Assert.DoesNotContain(igSnap.SemanticModel.GetDiagnostics(), d => d.Id == "CS0103");
            }

            // 2. SDK default RootNamespace comes from MSBuildProjectName (not later AssemblyName overrides).
            string asmOverrideDir = Path.Combine(tempRoot, "AsmOverrideApp");
            Directory.CreateDirectory(asmOverrideDir);
            File.WriteAllText(Path.Combine(asmOverrideDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <AssemblyName>Company.Widget</AssemblyName>
                  </PropertyGroup>
                </Project>
                """);
            string asmOverrideRavia = Path.Combine(asmOverrideDir, "Home.ravia");
            string asmOverrideCs = Path.Combine(asmOverrideDir, "Home.ravia.cs");
            File.WriteAllText(asmOverrideRavia, "<Col><Text>@_homeTitle</Text></Col>");
            File.WriteAllText(asmOverrideCs, "namespace App; public partial class Home { private string _homeTitle = \"home\"; }");
            Assert.Equal("App", ProjectDiscovery.DiscoverForFile(asmOverrideRavia).RootNamespace);

            OpenDocument asmOverrideDoc = store.Upsert(PositionMapper.FilePathToUri(asmOverrideRavia), 1, "<Col><Text>@_homeTitle</Text></Col>");
            using (var directWs = new DirectCompilationWorkspace(extraReferences: new[] { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) }))
            {
                SemanticSnapshot? asmSnap = await directWs.GetSemanticSnapshotAsync(asmOverrideDoc);
                Assert.NotNull(asmSnap);
                Assert.Equal("App", asmSnap!.EffectiveNamespace);
                Assert.DoesNotContain(asmSnap.SemanticModel.GetDiagnostics(), d => d.Id == "CS0103");
            }

            // 3. Pre-SDK Configuration/Platform (e.g. from Directory.Build.props) are preserved rather than overwritten with Debug/AnyCPU.
            string propsConfigDir = Path.Combine(tempRoot, "PropsConfigApp");
            Directory.CreateDirectory(propsConfigDir);
            File.WriteAllText(Path.Combine(propsConfigDir, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup>
                    <Configuration>Release</Configuration>
                    <Platform>x64</Platform>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(propsConfigDir, "PropsConfigApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release' and '$(Platform)' == 'x64'">
                    <RootNamespace>PropsConfig.ReleaseX64</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            string propsConfigRavia = Path.Combine(propsConfigDir, "App.ravia");
            File.WriteAllText(propsConfigRavia, "<Col />");
            Assert.Equal("PropsConfig.ReleaseX64", ProjectDiscovery.DiscoverForFile(propsConfigRavia).RootNamespace);

            // 4. Wildcard imports (`build/*.props` and `build/**/*.props`) expand in deterministic sorted order.
            string wildDir = Path.Combine(tempRoot, "WildImportApp");
            string wildBuildDir = Path.Combine(wildDir, "build");
            string wildNestedDir = Path.Combine(wildBuildDir, "nested");
            Directory.CreateDirectory(wildNestedDir);
            File.WriteAllText(Path.Combine(wildBuildDir, "01-base.props"), "<Project><PropertyGroup><RootNamespace>Wild.Base</RootNamespace></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(wildBuildDir, "02-override.props"), "<Project><PropertyGroup><RootNamespace>Wild.Override</RootNamespace></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(wildNestedDir, "03-deep.props"), "<Project><PropertyGroup><RootNamespace>Wild.Deep</RootNamespace></PropertyGroup></Project>");
            string wildCsproj = Path.Combine(wildDir, "WildImportApp.csproj");
            File.WriteAllText(wildCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <Import Project="build/*.props" />
                </Project>
                """);
            string wildRavia = Path.Combine(wildDir, "App.ravia");
            string wildCs = Path.Combine(wildDir, "App.ravia.cs");
            File.WriteAllText(wildRavia, "<Col><Text>@_wildTitle</Text></Col>");
            File.WriteAllText(wildCs, "namespace Wild.Override; public partial class App { private string _wildTitle = \"w\"; }");
            Assert.Equal("Wild.Override", ProjectDiscovery.DiscoverForFile(wildRavia).RootNamespace);

            OpenDocument wildDoc = store.Upsert(PositionMapper.FilePathToUri(wildRavia), 1, "<Col><Text>@_wildTitle</Text></Col>");
            using (var directWs = new DirectCompilationWorkspace(extraReferences: new[] { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) }))
            {
                SemanticSnapshot? wildSnap = await directWs.GetSemanticSnapshotAsync(wildDoc);
                Assert.NotNull(wildSnap);
                Assert.Equal("Wild.Override", wildSnap!.EffectiveNamespace);
                Assert.DoesNotContain(wildSnap.SemanticModel.GetDiagnostics(), d => d.Id == "CS0103");
            }

            // Recursive glob (`build/**/*.props`) also evaluates nested matches in sorted order.
            File.WriteAllText(wildCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <Import Project="build/**/*.props" />
                </Project>
                """);
            ProjectDiscovery.Invalidate(wildCsproj);
            Assert.Equal("Wild.Deep", ProjectDiscovery.DiscoverForFile(wildRavia).RootNamespace);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FallbackEnvironmentProperties_AreIsolatedInChildLspProcess()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia_lsp_envproc_" + Guid.NewGuid().ToString("N"));
        try
        {
            string raviaDllSource = typeof(Ravia.RaviaComponent).Assembly.Location;
            string lspDll = Path.Combine(AppContext.BaseDirectory, "Ravia.LanguageServer.dll");
            Assert.True(File.Exists(lspDll), $"Expected Ravia.LanguageServer.dll at '{lspDll}'.");

            // Project 1: environment-backed custom MSBuild property (`RAVIA_REVIEW_FLAVOR_TEST=Mobile`).
            string envPropDir = Path.Combine(tempRoot, "EnvPropApp");
            string envPropBin = Path.Combine(envPropDir, "bin", "Debug", "net11.0");
            Directory.CreateDirectory(envPropBin);
            File.Copy(raviaDllSource, Path.Combine(envPropBin, Path.GetFileName(raviaDllSource)));
            File.WriteAllText(Path.Combine(envPropDir, "EnvPropApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Company.$(RAVIA_REVIEW_FLAVOR_TEST)Ui</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            string envPropRavia = Path.Combine(envPropDir, "App.ravia");
            string envPropText = "<Col><Text>@_flavorLabel</Text></Col>";
            File.WriteAllText(envPropRavia, envPropText);
            File.WriteAllText(Path.Combine(envPropDir, "App.ravia.cs"), "namespace Company.MobileUi; public partial class App { private string _flavorLabel = \"m\"; }");

            // Project 2: environment-provided `Configuration=Release` activates Release-conditioned RootNamespace.
            string envCfgDir = Path.Combine(tempRoot, "EnvConfigApp");
            string envCfgBin = Path.Combine(envCfgDir, "bin", "Debug", "net11.0");
            Directory.CreateDirectory(envCfgBin);
            File.Copy(raviaDllSource, Path.Combine(envCfgBin, Path.GetFileName(raviaDllSource)));
            File.WriteAllText(Path.Combine(envCfgDir, "EnvConfigApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Debug'">
                    <RootNamespace>EnvConfig.DebugNs</RootNamespace>
                  </PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                    <RootNamespace>EnvConfig.ReleaseNs</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            string envCfgRavia = Path.Combine(envCfgDir, "App.ravia");
            string envCfgText = "<Col><Text>@_releaseLabel</Text></Col>";
            File.WriteAllText(envCfgRavia, envCfgText);
            File.WriteAllText(Path.Combine(envCfgDir, "App.ravia.cs"), "namespace EnvConfig.ReleaseNs; public partial class App { private string _releaseLabel = \"rel\"; }");

            // Negative control in the same project: missing member must still emit CS0103.
            string brokenRavia = Path.Combine(envCfgDir, "Broken.ravia");
            string brokenText = "<Col><Text>@_doesNotExist</Text></Col>";
            File.WriteAllText(brokenRavia, brokenText);

            var psi = new ProcessStartInfo("dotnet", $"\"{lspDll}\" --no-msbuild")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["RAVIA_REVIEW_FLAVOR_TEST"] = "Mobile";
            psi.Environment["Configuration"] = "Release";

            using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start child LSP process.");
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                using var transport = new LspTransport(proc.StandardOutput.BaseStream, proc.StandardInput.BaseStream);

                await transport.WriteMessageAsync(new JsonRpcMessage
                {
                    Id = JsonSerializer.SerializeToElement(1),
                    Method = "initialize",
                    Params = JsonSerializer.SerializeToElement(new { processId = (int?)null, rootUri = (string?)null, capabilities = new { } }),
                }, cts.Token);

                JsonRpcMessage? initResp = await ReadUntilResponseIdAsync(transport, 1, cts.Token);
                Assert.NotNull(initResp);

                await transport.SendNotificationAsync("initialized", new { }, cts.Token);

                string envPropUri = PositionMapper.FilePathToUri(envPropRavia);
                string envCfgUri = PositionMapper.FilePathToUri(envCfgRavia);
                string brokenUri = PositionMapper.FilePathToUri(brokenRavia);

                await SendDidOpenAsync(transport, envPropUri, envPropText, cts.Token);
                await SendDidOpenAsync(transport, envCfgUri, envCfgText, cts.Token);
                await SendDidOpenAsync(transport, brokenUri, brokenText, cts.Token);

                var diagnosticsByUri = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                while (diagnosticsByUri.Count < 3)
                {
                    JsonRpcMessage? msg = await transport.ReadMessageAsync(cts.Token);
                    Assert.NotNull(msg);
                    if (msg!.Method != "textDocument/publishDiagnostics" || !msg.Params.HasValue)
                    {
                        continue;
                    }

                    JsonElement parms = msg.Params.Value;
                    string uri = parms.GetProperty("uri").GetString()!;
                    var codes = new List<string>();
                    foreach (JsonElement diag in parms.GetProperty("diagnostics").EnumerateArray())
                    {
                        if (diag.TryGetProperty("code", out JsonElement codeEl))
                        {
                            codes.Add(codeEl.ToString());
                        }
                    }

                    diagnosticsByUri[uri] = codes;
                }

                Assert.DoesNotContain("CS0103", diagnosticsByUri[envPropUri]);
                Assert.DoesNotContain("CS0103", diagnosticsByUri[envCfgUri]);
                Assert.Contains("CS0103", diagnosticsByUri[brokenUri]);

                await transport.WriteMessageAsync(new JsonRpcMessage
                {
                    Id = JsonSerializer.SerializeToElement(2),
                    Method = "shutdown",
                }, cts.Token);
                JsonRpcMessage? shutdownResp = await ReadUntilResponseIdAsync(transport, 2, cts.Token);
                Assert.NotNull(shutdownResp);
                await transport.SendNotificationAsync("exit", null, cts.Token);

                await proc.WaitForExitAsync(cts.Token);
                string stderr = await stderrTask.WaitAsync(cts.Token);
                Assert.True(proc.ExitCode == 0, $"Child LSP exited with {proc.ExitCode}: {stderr}");
            }
            finally
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DirectCompilationWorkspace_WithSiblingRaviaNativeModule_ResolvesAttributesWithoutErrors()
    {
        const string raviaMarkup = """
            @namespace NativeIdeApp
            @using Ravia
            <Col><Text>Hello</Text></Col>
            """;

        const string siblingNativeModule = """
            using System;
            using System.Threading.Tasks;
            using Ravia;

            namespace NativeIdeApp;

            [RaviaNativeModule(Name = "IdeDemo", AppleLibrary = "IdeDemoApple", AndroidClass = "dev/raviaui/IdeDemoFacade")]
            public sealed partial class NativeIdeDemoModule
            {
                [RaviaNativeMethod]
                public partial int Ping(int seed);

                [RaviaNativeMethod]
                public partial ValueTask<string> EchoAsync(string value);

                [RaviaNativeEvent]
                public partial EventSubscription Subscribe(Action<int> onTick);
            }
            """;

        string raviaPath = Path.Combine(Path.GetTempPath(), "NativeIdeApp", "Main.ravia");
        string csPath = Path.Combine(Path.GetTempPath(), "NativeIdeApp", "NativeIdeDemoModule.cs");
        var store = new DocumentStore();
        OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(raviaPath), 1, raviaMarkup);

        using var workspace = new DirectCompilationWorkspace(
            inMemoryCsFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [csPath] = siblingNativeModule,
            });

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(doc, ct: CancellationToken.None);
        Assert.NotNull(snapshot);

        Compilation compilation = snapshot!.SemanticModel.Compilation;
        INamedTypeSymbol? attrSym = compilation.GetTypeByMetadataName("Ravia.RaviaNativeModuleAttribute");
        INamedTypeSymbol? methodAttrSym = compilation.GetTypeByMetadataName("Ravia.RaviaNativeMethodAttribute");
        INamedTypeSymbol? eventAttrSym = compilation.GetTypeByMetadataName("Ravia.RaviaNativeEventAttribute");
        INamedTypeSymbol? moduleSym = compilation.GetTypeByMetadataName("NativeIdeApp.NativeIdeDemoModule");

        Assert.NotNull(attrSym);
        Assert.NotNull(methodAttrSym);
        Assert.NotNull(eventAttrSym);
        Assert.NotNull(moduleSym);
        Assert.Contains(moduleSym!.GetAttributes(), a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attrSym));

        // Verify no CS0246 missing-attribute errors on the sibling [RaviaNativeModule] file (ignoring CS0246 on generated EventSubscription).
        IEnumerable<Diagnostic> attrDiagnostics = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error &&
                d.Location.SourceTree?.FilePath == csPath &&
                d.GetMessage().Contains("RaviaNative", StringComparison.Ordinal));
        Assert.Empty(attrDiagnostics);
    }

    /// <summary>A model is embedded under its own name, optimized or not, so the editor must not call its source missing.</summary>
    [Fact]
    public async Task RaviaModelItems_AreAssetsUnderTheirOwnNames()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_lsp_model_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "models"));
            foreach (string file in new[] { "pump.glb", "raw.glb", "old.glb" }) File.WriteAllText(Path.Combine(root, "models", file), "glTF");
            File.WriteAllText(Path.Combine(root, "Demo.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <RaviaModel Include="models/pump.glb" Optimize="true" />
                    <RaviaModel Include="models/raw.glb" Link="linked/valve.glb" />
                    <RaviaModel Include="models/old.glb" LogicalName="named/tank.glb" Optimize="true" />
                  </ItemGroup>
                </Project>
                """);
            string page = Path.Combine(root, "Page.ravia");
            const string text = """
                <Image Src="asset://Demo/models/pump.glb" />
                <Image Src="asset://Demo/linked/valve.glb" />
                <Image Src="asset://Demo/named/tank.glb" />
                <Image Src="asset://Demo/models/old.glb" />
                """;
            File.WriteAllText(page, text);
            ProjectDiscovery.Invalidate();
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(page);
            string[] assets = [.. Enumerable.Range(0, info.LocalAssets.Length).Select(i => info.LocalAssets[i])];
            Assert.Equal(["linked/valve.glb", "models/pump.glb", "named/tank.glb"], assets.Order(StringComparer.Ordinal));

            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument document = store.Upsert(PositionMapper.FilePathToUri(page), 1, text);
            List<LspDiagnostic> found = await DiagnosticsHandler.CollectAllDiagnosticsAsync(document, workspace, CancellationToken.None);
            Assert.Equal(3, Assert.Single(found, d => d.Code == "RAV021").Range.Start.Line);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The build takes its own output, exclusions and removed files out of a pattern, so the editor must not offer them.</summary>
    [Fact]
    public void PatternsLeaveOutExcludedRemovedAndOptimizedModels()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_lsp_glob_" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string file in new[] { "models/pump.glb", "models/raw.glb", "models/old/tank.glb", "models/old/deep/valve.glb", "models/note1.txt", "obj/ravia-models/Debug/net11.0/App-1/files/models/pump.glb" })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
                File.WriteAllText(Path.Combine(root, file), "glTF");
            }

            string[] Assets(string items)
            {
                File.WriteAllText(Path.Combine(root, "Demo.csproj"), $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup>{items}</ItemGroup></Project>""");
                string page = Path.Combine(root, "Page.ravia");
                File.WriteAllText(page, "<Text>x</Text>");
                ProjectDiscovery.Invalidate();
                DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(page);
                return [.. Enumerable.Range(0, info.LocalAssets.Length).Select(i => info.LocalAssets[i])];
            }

            Assert.Equal(["models/old/deep/valve.glb", "models/old/tank.glb", "models/pump.glb", "models/raw.glb"], Assets("""<RaviaModel Include="**/*.glb" Optimize="true" />"""));
            Assert.Equal(["models/pump.glb"], Assets("""<RaviaModel Include="**/*.glb" Exclude="models\\RAW.glb;models/old/**;$(Unknown)" />"""));
            Assert.Equal(["models/old/deep/valve.glb"], Assets("""<RaviaModel Include="models/**/*.glb" Exclude="models/*.glb" /><RaviaModel Remove="models/*/*.glb" />"""));

            // Remove acts on earlier items of the same kind only.
            Assert.Equal(["models/note1.txt", "models/pump.glb", "models/raw.glb"], Assets("""
                <RaviaAsset Include="models/note1.txt;models/pump.glb;models/old/tank.glb" />
                <RaviaModel Include="models/raw.glb" />
                <RaviaAsset Remove="models/raw.glb;models/old/**" />
                """));
            Assert.Equal(["models/pump.glb"], Assets("""<RaviaAsset Remove="models/pump.glb" /><RaviaAsset Include="models/pump.glb;models/note1.txt" Exclude="models/note?.txt" />"""));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Task SendDidOpenAsync(LspTransport transport, string uri, string text, CancellationToken ct) =>
        transport.SendNotificationAsync(
            "textDocument/didOpen",
            new
            {
                textDocument = new { uri, languageId = "ravia", version = 1, text },
            },
            ct);

    private static async Task<JsonRpcMessage?> ReadUntilResponseIdAsync(LspTransport transport, int expectedId, CancellationToken ct)
    {
        while (true)
        {
            JsonRpcMessage? msg = await transport.ReadMessageAsync(ct);
            if (msg is null)
            {
                return null;
            }

            if (msg.Id.HasValue &&
                msg.Id.Value.ValueKind == JsonValueKind.Number &&
                msg.Id.Value.GetInt32() == expectedId)
            {
                return msg;
            }
        }
    }
}
