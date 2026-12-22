using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Blocking serial <c>B8c</c> (<c>M15b.3</c>) compiler and repository-audit tests covering
/// single-parameter <see cref="IRaviaComponent.Render(ref FrameBuilder)"/> contract enforcement,
/// unconditional <c>selfId = b.OwnerId</c> emission and <c>CS0136</c> shadowing protection (<c>B8c-MF1</c>),
/// zero legacy 2-arg <c>Render</c> repository audit (<c>B8c-MF2</c>),
/// generated 1-arg Hot Reload + mixed <see cref="ElementNode.SimpleEventSlot"/> dispatch (<c>B8c-MF3</c>),
/// and cross-assembly M16 Probe #1 survival across the cutover (<c>B8c-MF4</c>).
/// </summary>
[Collection("LaneBM15NonParallel")]
public sealed class LaneBM15RenderCutoverTests
{
    [Fact]
    public void B8c_MF1_SingleArgRenderContract_And_UnconditionalSelfIdEmission()
    {
        // 1. Reflection contract check: exactly one 1-arg Render(scoped ref FrameBuilder b) on interface & base class.
        MethodInfo[] ifaceRenders = typeof(IRaviaComponent)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(static m => string.Equals(m.Name, "Render", StringComparison.Ordinal))
            .ToArray();
        Assert.Single(ifaceRenders);
        ParameterInfo[] ifaceParams = ifaceRenders[0].GetParameters();
        Assert.Single(ifaceParams);
        Assert.Equal(typeof(FrameBuilder).MakeByRefType(), ifaceParams[0].ParameterType);

        MethodInfo[] baseRenders = typeof(RaviaComponent)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(static m => string.Equals(m.Name, "Render", StringComparison.Ordinal))
            .ToArray();
        Assert.Single(baseRenders);
        Assert.True(baseRenders[0].IsAbstract);
        ParameterInfo[] baseParams = baseRenders[0].GetParameters();
        Assert.Single(baseParams);
        Assert.Equal(typeof(FrameBuilder).MakeByRefType(), baseParams[0].ParameterType);

        // 2. Empty & non-shadowing tricky .ravia components compile with TreatWarningsAsErrors (no CS0219/IDE0059)
        //    while unconditionally binding `global::Ravia.ComponentId selfId = b.OwnerId;`.
        const string emptyMarkup = """
            @namespace TestB8c
            @using Ravia
            """;
        (string emptyGenerated, ImmutableArray<Diagnostic> emptyDiags) = RunGeneratorAndCompile(
            "SelfIdPage.ravia",
            emptyMarkup,
            supportCode: null,
            namespaceName: "TestB8c");
        Assert.Empty(emptyDiags.Where(static d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
        Assert.Contains("public override void Render(scoped ref global::Ravia.FrameBuilder b)", emptyGenerated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ComponentId selfId = b.OwnerId;", emptyGenerated, StringComparison.Ordinal);

        const string trickyNonShadowingMarkup = """
            @namespace TestB8c
            @using Ravia
            @if (_holder.selfId > 0 && (_holder?.selfId ?? 0) > 0 && Take(selfId: 1) > 0)
            {
                @if (new { selfId = 1 }.selfId > 0 && new SelfIdHolder { selfId = 1 }.selfId > 0 && "selfId".Length > 0)
                {
                    @if ((_rec with { selfId = 2 }).selfId > 0 && _holder is { selfId: > 0 } && _holder is { Name.Length: > 0 } && _nested is { selfId.Length: > 0 })
                    {
                    }
                }
            }
            @code {
                private sealed record SelfIdRecord(int selfId);
                private sealed class SelfIdHolder { public int selfId { get; set; } = 1; public string Name { get; set; } = "ok"; }
                private sealed class NestedSelfIdHolder { public string selfId { get; set; } = "abc"; }
                private readonly SelfIdHolder _holder = new();
                private readonly SelfIdRecord _rec = new(1);
                private readonly NestedSelfIdHolder _nested = new();
                private static int Take(int selfId) => selfId;
            }
            """;
        (string trickyGenerated, ImmutableArray<Diagnostic> trickyDiags) = RunGeneratorAndCompile(
            "SelfIdPage.ravia",
            trickyNonShadowingMarkup,
            supportCode: null,
            namespaceName: "TestB8c");
        Assert.Empty(trickyDiags.Where(static d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
        Assert.Contains("public override void Render(scoped ref global::Ravia.FrameBuilder b)", trickyGenerated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ComponentId selfId = b.OwnerId;", trickyGenerated, StringComparison.Ordinal);

        // 3. Regression guard: user-declared variables named `selfId` enclosing generated markup MUST fail
        //    with CS0136 rather than silently hijacking compiler-emitted `selfId.Value` calls.
        const string foreachShadowMarkup = """
            @namespace TestB8c
            @using Ravia
            @foreach (ComponentId selfId in _ids)
            {
                <Button OnClick="@Hit">x</Button>
            }
            @code {
                private readonly ComponentId[] _ids = [new ComponentId(2, 1)];
                private void Hit() { }
            }
            """;
        (_, ImmutableArray<Diagnostic> foreachShadowDiags) = RunGeneratorAndCompile(
            "ForeachShadowSelfId.ravia",
            foreachShadowMarkup,
            supportCode: null,
            namespaceName: "TestB8c");
        Assert.Contains(foreachShadowDiags, static d => d.Severity == DiagnosticSeverity.Error && d.Id == "CS0136");

        const string outVarShadowMarkup = """
            @namespace TestB8c
            @using Ravia
            @if (TryGet(out ComponentId selfId))
            {
                <Button OnClick="@Hit">x</Button>
            }
            @code {
                private static bool TryGet(out ComponentId id) { id = new ComponentId(2, 1); return true; }
                private void Hit() { }
            }
            """;
        (_, ImmutableArray<Diagnostic> outVarShadowDiags) = RunGeneratorAndCompile(
            "OutVarShadowSelfId.ravia",
            outVarShadowMarkup,
            supportCode: null,
            namespaceName: "TestB8c");
        Assert.Contains(outVarShadowDiags, static d => d.Severity == DiagnosticSeverity.Error && d.Id == "CS0128");

        // 4. Interactive component with fragments + generic child emits 1-arg Render with `selfId = b.OwnerId;`
        //    and preserves explicit `global::Ravia.ComponentId selfId` parameters on fragment thunks and generic child helpers.
        const string supportCs = """
            using System.Collections.Generic;
            using Ravia;
            namespace TestB8c;

            public sealed class GenericSlotHost<T> : RaviaComponent
            {
                [Parameter] public IReadOnlyList<T>? Items { get; set; }
                [Parameter] public RenderFragment<T> ItemTemplate { get; set; }

                public override void Render(scoped ref FrameBuilder b)
                {
                    _ = b.OpenCol(Style.Default);
                    if (Items is not null && ItemTemplate.HasValue)
                    {
                        for (int i = 0; i < Items.Count; i++)
                        {
                            T item = Items[i];
                            ItemTemplate.Invoke(ref b, in item, (uint)(i + 1));
                        }
                    }
                    b.CloseCol();
                }
            }
            """;

        const string interactiveMarkup = """
            @namespace TestB8c
            @using Ravia
            <Col Class="p-2">
                <Button OnClick="@Increment">Count @_count</Button>
                <GenericSlotHost Items="@_items">
                    <ItemTemplate Context="item">
                        <Text>@item</Text>
                    </ItemTemplate>
                </GenericSlotHost>
            </Col>
            @code {
                private int _count;
                private readonly string[] _items = ["Alpha", "Beta"];
                private void Increment() { _count++; StateHasChanged(); }
            }
            """;
        (string interactiveGenerated, ImmutableArray<Diagnostic> interactiveDiags) = RunGeneratorAndCompile(
            "InteractiveB8c.ravia",
            interactiveMarkup,
            supportCode: supportCs,
            namespaceName: "TestB8c");
        Assert.Empty(interactiveDiags.Where(static d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
        Assert.Contains("public override void Render(scoped ref global::Ravia.FrameBuilder b)", interactiveGenerated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ComponentId selfId = b.OwnerId;", interactiveGenerated, StringComparison.Ordinal);
        Assert.Contains("scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in string item)", interactiveGenerated, StringComparison.Ordinal);

        const string genericHelperSupportCs = """
            using Ravia;
            namespace TestB8c;

            public sealed class GenericValueHost<T> : RaviaComponent
            {
                [Parameter] public T? Value { get; set; }
                public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default);
            }
            """;

        const string genericParentMarkup = """
            @namespace TestB8c
            @using Ravia
            <Col Class="p-2">
                <GenericValueHost Value="@GetLabel()" />
            </Col>
            @code {
                private static string GetLabel() => "inferred-by-csc";
            }
            """;
        (string genericParentGenerated, ImmutableArray<Diagnostic> genericParentDiags) = RunGeneratorAndCompile(
            "GenericParentB8c.ravia",
            genericParentMarkup,
            supportCode: genericHelperSupportCs,
            namespaceName: "TestB8c");
        Assert.Empty(genericParentDiags.Where(static d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning));
        Assert.Contains("public override void Render(scoped ref global::Ravia.FrameBuilder b)", genericParentGenerated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ComponentId selfId = b.OwnerId;", genericParentGenerated, StringComparison.Ordinal);
        Assert.Contains("__RenderGenericChild_0<T>(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __childKey", genericParentGenerated, StringComparison.Ordinal);
    }

    [Fact]
    public void B8c_MF2_RepositoryStaticAudit_ZeroLegacyTwoArgRender()
    {
        string repoRoot = LocateRepoRoot();
        string[] csRoots =
        [
            Path.Combine(repoRoot, "src"),
            Path.Combine(repoRoot, "tests"),
            Path.Combine(repoRoot, "samples"),
            Path.Combine(repoRoot, "learn", "snippets"),
            Path.Combine(repoRoot, "templates"),
        ];

        var legacyHits = new List<string>();
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

        foreach (string root in csRoots)
        {
            Assert.True(Directory.Exists(root), $"Expected audited root to exist: {root}");
            foreach (string csFile in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(csFile))
                {
                    continue;
                }

                string source = File.ReadAllText(csFile);
                if (!source.Contains("Render", StringComparison.Ordinal) ||
                    !source.Contains("ComponentId", StringComparison.Ordinal))
                {
                    continue;
                }

                SyntaxTree tree = CSharpSyntaxTree.ParseText(source, parseOptions, path: csFile);
                SyntaxNode rootNode = tree.GetRoot();
                foreach (MethodDeclarationSyntax method in rootNode.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (!string.Equals(method.Identifier.ValueText, "Render", StringComparison.Ordinal) ||
                        method.ParameterList.Parameters.Count != 2)
                    {
                        continue;
                    }

                    string p0 = method.ParameterList.Parameters[0].Type?.ToString() ?? string.Empty;
                    string p1 = method.ParameterList.Parameters[1].Type?.ToString() ?? string.Empty;
                    if (p0.EndsWith("FrameBuilder", StringComparison.Ordinal) &&
                        p1.EndsWith("ComponentId", StringComparison.Ordinal))
                    {
                        int line = method.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        legacyHits.Add($"{Path.GetRelativePath(repoRoot, csFile)}:{line}: {method.Identifier}{method.ParameterList}");
                    }
                }
            }
        }

        // Also scan all .ravia files, Learn docs, and top-level core design docs (`doc/0*.md`)
        // for legacy 2-arg Render signatures (with or without parameter names).
        var legacySigRegex = new Regex(
            @"\bRender\s*\(\s*(?:scoped\s+)?ref\s+(?:(?:global::)?Ravia\.)?FrameBuilder(?:\s+\w+)?\s*,\s*(?:(?:global::)?Ravia\.)?ComponentId(?:\s+\w+)?\s*\)",
            RegexOptions.Compiled);

        string[] textRoots =
        [
            Path.Combine(repoRoot, "src"),
            Path.Combine(repoRoot, "tests"),
            Path.Combine(repoRoot, "samples"),
            Path.Combine(repoRoot, "learn", "src", "content", "docs"),
            Path.Combine(repoRoot, "templates"),
        ];

        var textFiles = new List<string>();
        foreach (string root in textRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(file))
                {
                    continue;
                }

                string ext = Path.GetExtension(file);
                if (string.Equals(ext, ".ravia", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".mdx", StringComparison.OrdinalIgnoreCase))
                {
                    textFiles.Add(file);
                }
            }
        }

        string designDocDir = Path.Combine(repoRoot, "doc");
        if (Directory.Exists(designDocDir))
        {
            textFiles.AddRange(Directory.EnumerateFiles(designDocDir, "0*.md", SearchOption.TopDirectoryOnly));
        }

        foreach (string file in textFiles)
        {
            string text = File.ReadAllText(file);
            Match m = legacySigRegex.Match(text);
            if (m.Success)
            {
                int line = text[..m.Index].Count(static c => c == '\n') + 1;
                legacyHits.Add($"{Path.GetRelativePath(repoRoot, file)}:{line}: {m.Value}");
            }
        }

        Assert.True(
            legacyHits.Count == 0,
            "Found legacy 2-arg Render(ref FrameBuilder, ComponentId) signatures:" + Environment.NewLine + string.Join(Environment.NewLine, legacyHits));
    }

    [Fact]
    public void B8c_MF3_GeneratedOneArgRender_HotReloadAndMixedSimpleDispatch()
    {
        const string markup = """
            @namespace TestB8c
            @using Ravia
            <Col Class="p-2">
                <Button OnClick="@OnGeneratedClick">Gen @GeneratedClicks</Button>
                @SimpleFragment
            </Col>
            @code {
                public const uint SimpleKey = 0x4238_4331u;
                private static readonly RenderFragmentDelegate s_simpleThunk = RenderSimple;

                public int GeneratedClicks { get; private set; }
                public int SimpleClicks { get; private set; }

                [Parameter]
                public RenderFragment SimpleFragment
                {
                    get => new(this, Id, s_simpleThunk);
                    set { _ = value; }
                }

                private static void RenderSimple(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
                {
                    _ = owner;
                    _ = ownerId;
                    _ = scopeKey;
                    _ = b.Button("Simple"u8, key: SimpleKey);
                }

                private void OnGeneratedClick()
                {
                    GeneratedClicks++;
                    StateHasChanged();
                }

                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click && e.StableKey == SimpleKey)
                    {
                        SimpleClicks++;
                        StateHasChanged();
                    }
                }
            }
            """;

        byte[] asmBytes = CompileRazorAssembly("TestB8c.HotReload", "MixedOneArg.ravia", markup, "TestB8c");
        var alc = new AssemblyLoadContext("B8cHotReload", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(asmBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type compType = asm.GetType("TestB8c.MixedOneArg", throwOnError: true)!;
            var comp = (RaviaComponent)Activator.CreateInstance(compType)!;
            PropertyInfo genClicksProp = compType.GetProperty("GeneratedClicks")!;
            PropertyInfo simpleClicksProp = compType.GetProperty("SimpleClicks")!;

            var host = new ComponentHost();
            using var arena = new FrameArena();
            ComponentId rootId = host.MountRoot(comp);
            InteractionSnapshot emptySnap = default;

            void RenderOnce()
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(400f, 200f, 1f, in emptySnap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            RenderOnce();
            Assert.False(host.HasDirtyComponents);

            // Trigger Debug Hot Reload invalidation on the 1-arg generated component type.
            RaviaHotReloadRegistry.Register(host);
            try
            {
                RaviaHotReloadRegistry.NotifyHotReload([compType]);
                Assert.True(host.DrainPendingHotReload());
                Assert.True(host.HasDirtyComponents);
                Assert.Equal(1L, host.HotReloadGeneration);
            }
            finally
            {
                RaviaHotReloadRegistry.Unregister(host);
            }

            RenderOnce();
            Assert.False(host.HasDirtyComponents);

            // Dispatch both generated slot 1 and ElementNode.SimpleEventSlot cleanly once each.
            var genClick = new UiEvent(UiEventKind.Click, stableKey: 1u);
            var simpleClick = new UiEvent(UiEventKind.Click, stableKey: 0x4238_4331u);
            Assert.True(host.DispatchEvent(rootId, slotId: 1, in genClick));
            Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in simpleClick));
            Assert.Equal(1, (int)genClicksProp.GetValue(comp)!);
            Assert.Equal(1, (int)simpleClicksProp.GetValue(comp)!);

            // Warmed re-render + dispatch loop allocates 0 B GC.
            for (int i = 0; i < 3; i++)
            {
                host.MarkComponentDirty(rootId);
                RenderOnce();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                host.MarkComponentDirty(rootId);
                RenderOnce();
                _ = host.DispatchEvent(rootId, slotId: 1, in genClick);
                _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in simpleClick);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
            Assert.Equal(11, (int)genClicksProp.GetValue(comp)!);
            Assert.Equal(11, (int)simpleClicksProp.GetValue(comp)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B8c_MF4_CrossAssemblyM16Probe1_OneArgCutover_DistinctIdentityAndStaleRemount()
    {
        const string badgeMarkup = """
            @namespace Shared.Ui
            @using Ravia
            <Button OnClick="@HandleClick" Class="px-3 py-1">Badge @ClickCount</Button>
            @code {
                public int ClickCount { get; private set; }
                private void HandleClick()
                {
                    ClickCount++;
                    StateHasChanged();
                }
            }
            """;

        byte[] acmeBytes = CompileRazorAssembly("Acme.B8c", "Badge.ravia", badgeMarkup, "Shared.Ui");
        byte[] contosoBytes = CompileRazorAssembly("Contoso.B8c", "Badge.ravia", badgeMarkup, "Shared.Ui");

        var alc = new AssemblyLoadContext("B8cM16Probe1", isCollectible: true);
        try
        {
            using var msAcme = new MemoryStream(acmeBytes);
            using var msContoso = new MemoryStream(contosoBytes);
            Assembly acmeAsm = alc.LoadFromStream(msAcme);
            Assembly contosoAsm = alc.LoadFromStream(msContoso);

            Type acmeType = acmeAsm.GetType("Shared.Ui.Badge", throwOnError: true)!;
            Type contosoType = contosoAsm.GetType("Shared.Ui.Badge", throwOnError: true)!;

            Assert.NotEqual(acmeType, contosoType);
            Assert.NotEqual(acmeType.AssemblyQualifiedName, contosoType.AssemblyQualifiedName);
            Assert.Single(acmeType.GetMethod("Render")!.GetParameters());
            Assert.Single(contosoType.GetMethod("Render")!.GetParameters());

            var first = (RaviaComponent)Activator.CreateInstance(acmeType)!;
            var second = (RaviaComponent)Activator.CreateInstance(acmeType)!;
            PropertyInfo clickProp = acmeType.GetProperty("ClickCount")!;

            var host = new ComponentHost();
            using var arena = new FrameArena();
            InteractionSnapshot emptySnap = default;

            ComponentId firstId = host.MountRoot(first);
            host.BeginRenderFrame();
            FrameBuilder f1 = arena.BeginFrame(400f, 200f, 1f, in emptySnap, host);
            host.RenderRoot(ref f1, firstId);
            host.PruneUnvisitedChildren();

            var click = new UiEvent(UiEventKind.Click, stableKey: 1u);
            Assert.True(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(first)!);

            host.Clear();
            ComponentId secondId = host.MountRoot(second);
            Assert.NotEqual(firstId, secondId);
            Assert.False(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.True(host.DispatchEvent(secondId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(first)!);
            Assert.Equal(1, (int)clickProp.GetValue(second)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static (string GeneratedSource, ImmutableArray<Diagnostic> Diagnostics) RunGeneratorAndCompile(
        string fileName,
        string markup,
        string? supportCode,
        string namespaceName)
    {
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation();
        SyntaxTree[] initialTrees = supportCode is null
            ? Array.Empty<SyntaxTree>()
            : [CSharpSyntaxTree.ParseText(supportCode, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))];

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "B8cGenCheck",
            syntaxTrees: initialTrees,
            references: baseComp.References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable)
                .WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new RazorParserTests.InMemoryAdditionalText(fileName, markup)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider(namespaceName, "/proj"));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out ImmutableArray<Diagnostic> genDiags);
        string generated = outputComp.SyntaxTrees
            .Single(t => t.FilePath.EndsWith(fileName + ".g.cs", StringComparison.Ordinal))
            .ToString();

        using var ms = new MemoryStream();
        EmitResult emitResult = outputComp.Emit(ms);
        ImmutableArray<Diagnostic> allDiags = genDiags.AddRange(emitResult.Diagnostics);
        return (generated, allDiags);
    }

    private static byte[] CompileRazorAssembly(string assemblyName, string fileName, string markup, string namespaceName)
    {
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation();
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: Array.Empty<SyntaxTree>(),
            references: baseComp.References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new RazorParserTests.InMemoryAdditionalText(fileName, markup)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider(namespaceName, "/proj"));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags.Where(static d => d.Severity == DiagnosticSeverity.Error));

        using var ms = new MemoryStream();
        EmitResult emitResult = outputComp.Emit(ms);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(static d => d.ToString())));
        return ms.ToArray();
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }

    private static bool IsBuildArtifactPath(string path)
    {
        string normalized = path.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.Ordinal) ||
               normalized.Contains("/obj/", StringComparison.Ordinal) ||
               normalized.Contains("/node_modules/", StringComparison.Ordinal) ||
               normalized.Contains("/target/", StringComparison.Ordinal) ||
               normalized.Contains("/TestResults/", StringComparison.Ordinal) ||
               normalized.Contains("/_site/", StringComparison.Ordinal) ||
               normalized.Contains("/.astro/", StringComparison.Ordinal);
    }
}
