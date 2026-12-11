using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW2EdgeCaseCoverageTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunGen(
        (string FileName, string Content)[] files,
        string? extraCs = null)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new List<AdditionalText>(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            texts.Add(new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content));
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestCov", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.CreateRange(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        using var peStream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(peStream);
        if (!emit.Success)
        {
            string errs = string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            Assert.Fail("Compilation failed:" + Environment.NewLine + errs);
        }

        peStream.Position = 0;
        var alc = new AssemblyLoadContext("LaneBW2Cov_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        return alc.LoadFromStream(peStream);
    }

    [Fact]
    public void TailwindRtlAndBorders_SafeNegatedRoundedAndPerSideVariants_CompileAndDiagnose()
    {
        const string validMarkup = """
            @namespace TestCov
            @using Ravia

            <Col Class="ps-safe pe-safe ps-3 pe-2 -m-1 -mx-2 -my-1 -mt-1 -mr-2 -mb-1 -ml-2 -ms-3 -me-2">
                <Box Class="dir-ltr -inset-1 -inset-x-2 -inset-y-1 -top-1 -right-2 -bottom-1 -left-2 -start-3 -end-2" />
                <Box Class="dir-auto rounded-s-sm rounded-e-md rounded-ss-lg rounded-se-xl rounded-es-2xl rounded-ee-md rounded-s-[10px]" />
                <Box Class="border-t border-r-0 border-b-2 border-l-4 border-x-2 border-y-4 border-s-8 border-e-4 border-t-[3px] border-e" />
            </Col>
            """;

        (GeneratorDriverRunResult okRes, Compilation okComp) = RunGen([("ValidRtlTokens.ravia", validMarkup)]);
        Assert.DoesNotContain(okRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        _ = EmitAssembly(okComp);

        // Diagnostic rejection paths: hover:ps-safe, bad spacing/rounded/border-arbitrary, negated auto & double-negated.
        const string badMarkup = """
            @namespace TestCov
            @using Ravia

            <Col Class="hover:ps-safe hover:dir-ltr -ms-auto -ms-[-4px] ps-bad pe-bad ms-bad me-bad start-bad end-bad rounded-s- rounded-s-[bad] border-b- border-b-[bad] -m-bad" />
            """;

        (GeneratorDriverRunResult badRes, _) = RunGen([("BadRtlTokens.ravia", badMarkup)]);
        Assert.Contains(badRes.Diagnostics, d => d.Id == "RAV012");
        Assert.Contains(badRes.Diagnostics, d => d.Id == "RAV010");
    }

    [Fact]
    public void M7b2Layout_ConditionalResponsiveDirBordersAndDynamicTextAlignPhysical_CompileAndExecute()
    {
        const string markup = """
            @namespace TestCov
            @using Ravia

            <Col Class="@(_a ? "dir-rtl" : "dir-ltr")">
                <Box Class="@(_a ? "dir-rtl" : "")" />
                <Box Class="@(_a ? "" : "dir-auto")" />
                <Box Class="dir-ltr md:dir-rtl" />
                <Box Class="@(_a ? "md:dir-rtl" : "md:dir-ltr")" />
                <Box Class="@(_a ? "border-s-4 md:border-e-2" : "border-b-2 md:border-2")" />
                <Box Class="border-s-4 md:hover:border-e-2 focus:border-b-2 active:border-t-4" />
                <Box Class="@(_a ? "border-s-2 hover:border-e-4 md:hover:border-2" : "border-b-2 hover:border-t-2 md:hover:border-b-4")" />
                <Col Class="text-left">
                    <Col Class="@(_a ? "text-right" : "text-start")">
                        <Text>Inherited dynamic</Text>
                    </Col>
                </Col>
                <Col Class="@(_a ? "text-left" : "text-right")">
                    <Col Class="md:text-start">
                        <Text>Inherited md</Text>
                    </Col>
                </Col>
                <Col Class="@(_a ? "md:text-right" : "md:text-center")">
                    <Text>Conditional md</Text>
                </Col>
                <Col Style="@_dynStyle">
                    <Text>Dynamic style override</Text>
                </Col>
            </Col>

            @code {
                private bool _a = true;
                private StyleOverride _dynStyle = StyleOverride.Empty.WithTextAlign(TextAlign.End, physical: true);
                public void Flip() { _a = !_a; StateHasChanged(); }
            }
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunGen([("LayoutBranches.ravia", markup)]);
        Assert.DoesNotContain(res.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        Assembly asm = EmitAssembly(comp);
        Type t = asm.GetType("TestCov.LayoutBranches")!;
        var instance = (RaviaComponent)Activator.CreateInstance(t)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(instance);
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(1200f, 800f, 1f);
        b1.AttachContext(default, host);
        host.RenderRoot(ref b1, rootId);
        host.PruneUnvisitedChildren();
        t.GetMethod("Flip")!.Invoke(instance, null);
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(500f, 800f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();
        Assert.True(arena.NodeCount > 10);
    }

    [Fact]
    public void InheritsAndArityOverloads_PeerChainsQualifiedBasesAndErrorDiagnostics()
    {
        const string extraCs = """
            using Ravia;
            namespace TestCov
            {
                public interface IMarker {}
                public sealed class SealedComp : RaviaComponent { public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {} }
                public static class StaticHelper {}
                public class PlainPoco {}
                public abstract class QualifiedBase<T> : RaviaComponent
                {
                    [Parameter] public T? BaseVal { get; set; }
                    protected override void InjectServices(System.IServiceProvider services) { }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
                public class OverloadBox : RaviaComponent
                {
                    [Parameter] public string Label { get; set; } = "";
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
                public class OverloadBox<T> : RaviaComponent
                {
                    [Parameter] public T? Data { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
                public class OverloadBox<T1, T2> : RaviaComponent
                {
                    [Parameter] public T1? First { get; set; }
                    [Parameter] public T2? Second { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
                public class MultiGenOnly<T> : RaviaComponent
                {
                    [Parameter] public T? Value { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
                public class MultiGenOnly<T1, T2> : RaviaComponent
                {
                    [Parameter] public T1? A { get; set; }
                    [Parameter] public T2? B { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) {}
                }
            }
            """;

        const string peerBase = """
            @namespace TestCov
            @using Ravia
            @typeparam TBase
            @attribute [RaviaScoped]

            <Text>@Label</Text>

            @code {
                [Parameter] public string Label { get; set; } = "";
                [CascadingParameter] public string? ThemeName { get; set; }
            }
            """;

        const string peerChild = """
            @namespace TestCov
            @using Ravia
            @inherits PeerBase<string>

            <Text>@Label</Text>
            """;

        const string qualifiedChild = """
            @namespace TestCov
            @using Ravia
            @typeparam TItem
            @inherits global::TestCov.QualifiedBase<TItem>

            <Text>ok</Text>
            """;

        const string qualifiedNoGlobal = """
            @namespace TestCov
            @using Ravia
            @typeparam TItem
            @inherits TestCov.QualifiedBase<TItem>

            <Text>ok2</Text>
            """;

        const string overloadHost = """
            @namespace TestCov
            @using Ravia

            <Col>
                <OverloadBox Label="plain" />
                <OverloadBox T="int" Data="@_n" />
                <OverloadBox Data="@_n" />
                <OverloadBox T1="int" T2="string" First="@_n" Second="hi" />
            </Col>

            @code {
                private int _n = 7;
            }
            """;

        (GeneratorDriverRunResult okRes, Compilation okComp) = RunGen(
            [
                ("PeerBase.ravia", peerBase),
                ("PeerChild.ravia", peerChild),
                ("QualifiedChild.ravia", qualifiedChild),
                ("QualifiedNoGlobal.ravia", qualifiedNoGlobal),
                ("OverloadHost.ravia", overloadHost),
            ],
            extraCs);
        Assert.DoesNotContain(okRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        _ = EmitAssembly(okComp);

        // Invalid @inherits & ambiguous generic overload diagnostics.
        const string cycleA = "@namespace TestCov\n@inherits CycleB\n<Text>A</Text>";
        const string cycleB = "@namespace TestCov\n@inherits CycleA\n<Text>B</Text>";
        const string badSealed = "@namespace TestCov\n@inherits SealedComp\n<Text>S</Text>";
        const string badStatic = "@namespace TestCov\n@inherits StaticHelper\n<Text>St</Text>";
        const string badIface = "@namespace TestCov\n@inherits IMarker\n<Text>I</Text>";
        const string badPoco = "@namespace TestCov\n@inherits PlainPoco\n<Text>P</Text>";
        const string badAmbig = """
            @namespace TestCov
            @using Ravia
            <MultiGenOnly Value="@_v" />
            @code { private int _v = 1; }
            """;
        const string badImports = "@typeparam T\n@inherits RaviaComponent\n";
        const string badDirectives = """
            @namespace TestCov
            @typeparam
            @typeparam 123Bad
            @typeparam T where U : class
            @typeparam T2 where T2 :
            @typeparam T3 where T3 : IEquatable<T3
            @typeparam T4 where T4 : IJSRuntime
            @inherits
            @inherits BadBase<int
            @inherits IJSRuntime
            <Text>bad</Text>
            """;

        (GeneratorDriverRunResult errRes, _) = RunGen(
            [
                ("CycleA.ravia", cycleA),
                ("CycleB.ravia", cycleB),
                ("BadSealed.ravia", badSealed),
                ("BadStatic.ravia", badStatic),
                ("BadIface.ravia", badIface),
                ("BadPoco.ravia", badPoco),
                ("BadAmbig.ravia", badAmbig),
                ("_Imports.ravia", badImports),
                ("BadDirectives.ravia", badDirectives),
            ],
            extraCs);

        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV048" && d.GetMessage().Contains("circular", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV048" && d.GetMessage().Contains("sealed", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV048" && d.GetMessage().Contains("static", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV048" && d.GetMessage().Contains("interface", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV048" && d.GetMessage().Contains("RaviaComponent", StringComparison.Ordinal));
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV047");
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV046");
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV003");
        Assert.Contains(errRes.Diagnostics, d => d.Id == "RAV002");
    }

    [Fact]
    public void GenericsInferenceAndHelperFallback_LiteralsConstraintsStyleAndFragments_CompileAndRun()
    {
        const string extraCs = """
            using Ravia;
            namespace TestCov
            {
                public enum SampleMode { Fast, Safe }
            }
            """;

        const string childGen = """
            @namespace TestCov
            @using Ravia
            @typeparam TVal where TVal : notnull

            <Box Class="p-1" Style="@Style">
                @if (ChildContent.HasValue)
                {
                    @ChildContent
                }
            </Box>

            @code {
                [Parameter] public TVal? Value { get; set; }
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public string Tag { get; set; } = "";
                [Parameter] public RaviaCallback TagChanged { get; set; }
                [Parameter] public bool Enabled { get; set; }
                [Parameter] public int Count { get; set; }
                [Parameter] public long Big { get; set; }
                [Parameter] public float Ratio { get; set; }
                [Parameter] public double Prec { get; set; }
                [Parameter] public decimal Money { get; set; }
                [Parameter] public SampleMode Mode { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
            }
            """;

        const string hostMarkup = """
            @namespace TestCov
            @using Ravia

            <Col>
                <GenLeaf Value="@("str")" Enabled="true" Count="3" Big="99" Ratio="1.5" Prec="2.5" Money="10.5" Mode="Safe" TagChanged="OnTagDone" />
                <GenLeaf Value="@('c')" />
                <GenLeaf Value="@(true)" />
                <GenLeaf Value="@(42)" />
                <GenLeaf Value="@(42L)" />
                <GenLeaf Value="@(42u)" />
                <GenLeaf Value="@(42UL)" />
                <GenLeaf Value="@(1.5f)" />
                <GenLeaf Value="@(1.5d)" />
                <GenLeaf Value="@(1.5m)" />
                <GenLeaf Value="@(default(int))" />
                <GenLeaf Value="@(this._localStr)" />
                <GenLeaf Value="@((_localStr))" />
                <GenLeaf Value="@ComputeInt()" Class="p-2 bg-surface">
                    <Text>Inside pure-data fallback</Text>
                </GenLeaf>
            </Col>

            @code {
                private string _localStr = "hello";
                private int ComputeInt() => 123;
                private void OnTagDone() { }
            }
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunGen(
            [
                ("GenLeaf.ravia", childGen),
                ("GenHost.ravia", hostMarkup),
            ],
            extraCs);
        Assert.DoesNotContain(res.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assembly asm = EmitAssembly(comp);
        Type t = asm.GetType("TestCov.GenHost")!;
        var instance = (RaviaComponent)Activator.CreateInstance(t)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(instance);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
        Assert.True(arena.NodeCount > 10);
    }

    [Fact]
    public void RefCapture_InsideDirectionalityConditionalBranch_AutoClearsOnUnmountAndRecaptures()
    {
        const string extraCs = """
            using Ravia;
            namespace TestCov
            {
                public sealed class RefLeaf : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                    {
                        b.Text(Style.Default, "leaf"u8);
                    }
                }
            }
            """;

        const string markup = """
            @namespace TestCov
            @using Ravia

            <Directionality Direction="TextDirection.Rtl">
                <Col>
                    @if (_show)
                    {
                        <RefLeaf @ref="_leaf" />
                    }
                </Col>
            </Directionality>

            @code {
                private bool _show = true;
                private RefLeaf? _leaf;
                public RefLeaf? Leaf => _leaf;
                public void Toggle() { _show = !_show; StateHasChanged(); }
            }
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunGen([("RefInFrag.ravia", markup)], extraCs);
        Assert.DoesNotContain(res.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assembly asm = EmitAssembly(comp);
        Type t = asm.GetType("TestCov.RefInFrag")!;
        var instance = (RaviaComponent)Activator.CreateInstance(t)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(instance);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();
        Assert.NotNull(t.GetProperty("Leaf")!.GetValue(instance));
        t.GetMethod("Toggle")!.Invoke(instance, null);
        RenderOnce();
        Assert.Null(t.GetProperty("Leaf")!.GetValue(instance));
        t.GetMethod("Toggle")!.Invoke(instance, null);
        RenderOnce();
        Assert.NotNull(t.GetProperty("Leaf")!.GetValue(instance));
    }
}
