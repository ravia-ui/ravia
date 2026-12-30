using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class DependencyInjectionTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] files,
        string? extraCSharp = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] syntaxTrees = extraCSharp is null
            ? []
            : [CSharpSyntaxTree.ParseText(extraCSharp, options: parseOpts, path: "/app/Services.cs")];

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);
        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("MyApp", "/app");

        AdditionalText[] additional = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(files[i].Path, files[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diags);
        return (driver.GetRunResult().GeneratedTrees, diags, (CSharpCompilation)updated);
    }

    [Fact]
    public void ConstructorDi_ScopedAndInject_GenerateZeroReflectionTypedCallsAndCompile()
    {
        const string servicesCs = """
            using Ravia;
            namespace MyApp;

            public interface IRepo { string Title { get; } }
            public interface ILogger { void Info(string m); }
            public interface IScopedDb { string Id { get; } }

            public abstract class ViewModelBase : RaviaComponent
            {
                [Inject]
                protected IRepo BaseRepo { get; set; } = default!;
            }

            public sealed class PrimaryChild(IRepo repo, ILogger? logger, int retries = 3) : RaviaComponent
            {
                public IRepo Repo { get; } = repo;
                public ILogger? Logger { get; } = logger;
                public int Retries { get; } = retries;
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaScoped]
            public sealed class ScopedChild : RaviaComponent
            {
                public IScopedDb Db { get; }
                public ScopedChild() => Db = null!;
                [RaviaActivator]
                public ScopedChild(IScopedDb db) => Db = db;
                public override void Render(scoped ref FrameBuilder b) { }
            }

            public partial class DerivedInjectPage : ViewModelBase
            {
            }
            """;

        const string derivedRavia = """
            @inject ILocalization L
            <Col>
                <Text>@BaseRepo.Title @L["hello"]</Text>
                <PrimaryChild />
                <ScopedChild />
            </Col>
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/DerivedInjectPage.ravia", derivedRavia)],
            extraCSharp: servicesCs);

        Assert.Empty(diags);
        SyntaxTree tree = Assert.Single(trees, t => t.FilePath.Contains("DerivedInjectPage", StringComparison.Ordinal));
        string src = tree.GetText().ToString();

        // @inject + inherited [Inject] + automatic Observe(L)
        Assert.Contains("protected override void InjectServices(global::System.IServiceProvider services)", src, StringComparison.Ordinal);
        Assert.Contains("this.BaseRepo = global::Ravia.RaviaServiceLookup.GetRequired<global::MyApp.IRepo>(services, typeof(DerivedInjectPage));", src, StringComparison.Ordinal);
        Assert.Contains("this.L = global::Ravia.RaviaServiceLookup.GetRequired<global::Ravia.ILocalization>(services, typeof(DerivedInjectPage));", src, StringComparison.Ordinal);
        Assert.Contains("Observe(__loc_L);", src, StringComparison.Ordinal);

        // Primary constructor DI (required + optional + default value)
        Assert.Contains("b.GetRequiredService<global::MyApp.IRepo>(typeof(PrimaryChild))", src, StringComparison.Ordinal);
        Assert.Contains("b.GetOptionalService<global::MyApp.ILogger>()", src, StringComparison.Ordinal);
        Assert.Contains("b.TryGetService<int>(out var __di_", src, StringComparison.Ordinal);

        // [RaviaScoped] + [RaviaActivator] child construction with deterministic scope disposal
        Assert.Contains("b.BeginComponentScope(selfId)", src, StringComparison.Ordinal);
        Assert.Contains("b.PushActiveScope(in __scope", src, StringComparison.Ordinal);
        Assert.Contains("b.MountScopedChild(selfId,", src, StringComparison.Ordinal);
        Assert.Contains(".Dispose();", src, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void DependencyInjection_MustFail_RAV031_RAV032_RAV033()
    {
        const string badServicesCs = """
            using Ravia;
            namespace MyApp;

            public interface IA { }
            public interface IB { }

            public sealed class AmbiguousComp : RaviaComponent
            {
                public AmbiguousComp(IA a) { }
                public AmbiguousComp(IB b) { }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            public sealed class BadParamComp : RaviaComponent
            {
                public BadParamComp(params IA[] items) { }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            public abstract class PrivateSetterBase : RaviaComponent
            {
                [Inject]
                public IA Hidden { get; private set; } = default!;
            }

            public partial class BadConsumer : PrivateSetterBase
            {
            }
            """;

        const string badConsumerRavia = """
            <Col>
                <AmbiguousComp />
                <BadParamComp />
            </Col>
            """;

        var (_, diags, _) = RunGenerator(
            [("/app/BadConsumer.ravia", badConsumerRavia)],
            extraCSharp: badServicesCs);

        Assert.Contains(diags, d => d.Id == "RAV031");
        Assert.Contains(diags, d => d.Id == "RAV032");
        Assert.Contains(diags, d => d.Id == "RAV033");
    }

    [Fact]
    public void CodeBlockConstructors_DefaultValueLiterals_MultipleActivatorsAndPeerRaviaBaseInject_WorkCleanly()
    {
        const string extraCs = """
            using Ravia;
            namespace MyApp;

            public enum Mode { Fast = 1, Slow = 2 }
            public interface IClock { string Now { get; } }
            public interface IOpt { string Tag { get; } }

            public sealed class AllDefaultsChild(
                IClock clock,
                IOpt? opt = null,
                bool flag = true,
                string label = "hi",
                char ch = 'x',
                float f = 1.5f,
                double d = 2.5d,
                decimal m = 3.5m,
                long l = 10L,
                ulong ul = 20UL,
                uint ui = 30u,
                byte by = 1,
                sbyte sby = -1,
                short sh = 2,
                ushort us = 3,
                float nanF = float.NaN,
                float infF = float.PositiveInfinity,
                float ninfF = float.NegativeInfinity,
                double nanD = double.NaN,
                double infD = double.PositiveInfinity,
                double ninfD = double.NegativeInfinity,
                Mode mode = Mode.Fast) : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }

            public abstract class ExplicitInjectBase : RaviaComponent
            {
                protected override void InjectServices(System.IServiceProvider services) => base.InjectServices(services);
            }

            public partial class DerivedExplicitBase : ExplicitInjectBase { }

            public sealed class MultiActivatorChild : RaviaComponent
            {
                [RaviaActivator]
                public MultiActivatorChild(IClock c) { }
                [RaviaActivator]
                public MultiActivatorChild(IOpt o) { }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            public partial class DerivedFromRaviaBase : BaseRaviaComp { }
            """;

        const string baseRavia = """
            @inject IClock BaseClock
            <Text>@BaseClock.Now</Text>
            """;

        const string codeBlockCtorRavia = """
            <Text>CodeCtor</Text>
            @code {
                public CodeCtorChild() { }
                [RaviaActivator]
                public CodeCtorChild(IClock clock, IOpt? opt = null) { _ = clock; _ = opt; }
            }
            """;

        const string derivedRavia = """
            @inject IOpt? OptionalOpt
            <Col>
                <AllDefaultsChild />
                <CodeCtorChild />
            </Col>
            """;

        var (trees, diags, updated) = RunGenerator(
            [
                ("/app/BaseRaviaComp.ravia", baseRavia),
                ("/app/CodeCtorChild.ravia", codeBlockCtorRavia),
                ("/app/DerivedFromRaviaBase.ravia", derivedRavia),
                ("/app/DerivedExplicitBase.ravia", "@inject IClock C\n<Text>@C.Now</Text>"),
            ],
            extraCSharp: extraCs);

        Assert.Empty(diags);
        SyntaxTree explicitDerivedTree = Assert.Single(trees, t => t.FilePath.Contains("DerivedExplicitBase", StringComparison.Ordinal));
        Assert.Contains("base.InjectServices(services);", explicitDerivedTree.GetText().ToString(), StringComparison.Ordinal);
        SyntaxTree derivedTree = Assert.Single(trees, t => t.FilePath.Contains("DerivedFromRaviaBase", StringComparison.Ordinal));
        string src = derivedTree.GetText().ToString();
        Assert.Contains("base.InjectServices(services);", src, StringComparison.Ordinal);
        Assert.Contains("GetOptional<global::MyApp.IOpt>(services)", src, StringComparison.Ordinal);
        Assert.Contains("b.GetRequiredService<global::MyApp.IClock>(typeof(CodeCtorChild))", src, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);

        // Multiple [RaviaActivator] attributes -> RAV031.
        var (_, multiActDiags, _) = RunGenerator(
            [("/app/BadMultiAct.ravia", "<MultiActivatorChild />")],
            extraCSharp: extraCs);
        Assert.Contains(multiActDiags, d => d.Id == "RAV031");

        // @code block [Inject] + @code block ref param (RAV032) + @code block ambiguous ctors (RAV031).
        const string codeBlockInjectAndBadCtor = """
            <Col><CodeBadRef /><CodeAmbiguous /></Col>
            @code {
                [Inject(Optional = true)]
                public ILocalization? OptLoc { get; set; }
            }
            """;
        const string codeBadRefRavia = """
            <Text>Bad</Text>
            @code {
                public CodeBadRef(ref int x) { _ = x; }
            }
            """;
        const string codeAmbigRavia = """
            <Text>Amb</Text>
            @code {
                public CodeAmbiguous(IClock a) { _ = a; }
                public CodeAmbiguous(IOpt b) { _ = b; }
            }
            """;
        var (_, codeBlockDiags, _) = RunGenerator(
            [
                ("/app/CodeBadRef.ravia", codeBadRefRavia),
                ("/app/CodeAmbiguous.ravia", codeAmbigRavia),
                ("/app/CodeHost.ravia", codeBlockInjectAndBadCtor),
            ],
            extraCSharp: extraCs);
        Assert.Contains(codeBlockDiags, d => d.Id == "RAV031");
        Assert.Contains(codeBlockDiags, d => d.Id == "RAV032");

        // Incremental generator caching re-run exercises value equality across DI descriptors.
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([CSharpSyntaxTree.ParseText(extraCs, options: parseOpts)]);
        var gen = new RaviaRazorGenerator().AsSourceGenerator();
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("MyApp", "/app");
        AdditionalText[] inputs =
        [
            new InMemoryAdditionalText("/app/BaseRaviaComp.ravia", baseRavia),
            new InMemoryAdditionalText("/app/DerivedFromRaviaBase.ravia", derivedRavia),
        ];
        GeneratorDriver driver = CSharpGeneratorDriver.Create([gen], inputs, parseOpts, opts);
        driver = driver.RunGenerators(comp);
        driver = driver.RunGenerators(comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// noop", options: parseOpts)));
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }

    [Fact]
    public void NullableValueTypeDi_PeerCodeBehindInjectBases_AndCrossAssemblyInternalCtors_WorkCorrectly()
    {
        // External assembly declaring a component with a public DI ctor AND an inaccessible internal ctor (Must-Fail #4).
        const string extLibCode = """
            using Ravia;
            namespace ExternalKit
            {
                public interface IExtSvc { string Name { get; } }
                public sealed class ExtWidget : RaviaComponent
                {
                    public ExtWidget(IExtSvc svc) { _ = svc; }
                    internal ExtWidget(IExtSvc svc, int secret) { _ = svc; _ = secret; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
            }
            """;

        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation extComp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(extLibCode, parseOptions)]);
        using var extMs = new MemoryStream();
        Assert.True(extComp.Emit(extMs).Success);
        MetadataReference extRef = MetadataReference.CreateFromImage(extMs.ToArray());

        const string extraCs = """
            using System;
            using Ravia;
            using ExternalKit;
            namespace MyApp
            {
                public readonly record struct MyOptions(int TimeoutMs);
                public interface IClock { string Now { get; } }

                public sealed class NullableValueCtorChild(MyOptions? opts, Nullable<MyOptions> opts2, MyOptions? withDef = null) : RaviaComponent
                {
                    public MyOptions? Opts => opts;
                    public MyOptions? Opts2 => opts2;
                    public MyOptions? WithDef => withDef;
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                // Peer .ravia base declaring [Inject] in code-behind with a private setter.
                public partial class PeerCodeBehindBase : RaviaComponent
                {
                    [Inject]
                    private IClock PrivateBaseClock { get; set; } = default!;
                    protected string ReadPrivateClock() => PrivateBaseClock.Now;
                }

                public partial class DerivedFromCodeBehindBase : PeerCodeBehindBase { }
                public partial class DerivedFromCodeBlockBase : PeerCodeBlockBase { }
            }
            """;

        const string peerCodeBehindBaseRavia = """
            <Text>@ReadPrivateClock()</Text>
            """;

        const string peerCodeBlockBaseRavia = """
            <Text>@CodeBaseClock.Now</Text>
            @code {
                [Inject]
                protected IClock CodeBaseClock { get; set; } = default!;
            }
            """;

        const string derivedCodeBehindRavia = """
            @using ExternalKit
            @inject MyOptions? OptsProp
            <Col>
                <NullableValueCtorChild />
                <ExtWidget />
            </Col>
            """;

        const string derivedCodeBlockRavia = """
            @inject System.Nullable<MyOptions> OptsProp2
            <Text>@CodeBaseClock.Now</Text>
            """;

        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(extraCs, parseOptions)])
            .AddReferences(extRef);
        AdditionalText[] inputs =
        [
            new InMemoryAdditionalText("/app/PeerCodeBehindBase.ravia", peerCodeBehindBaseRavia),
            new InMemoryAdditionalText("/app/PeerCodeBlockBase.ravia", peerCodeBlockBaseRavia),
            new InMemoryAdditionalText("/app/DerivedFromCodeBehindBase.ravia", derivedCodeBehindRavia),
            new InMemoryAdditionalText("/app/DerivedFromCodeBlockBase.ravia", derivedCodeBlockRavia),
        ];

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RaviaRazorGenerator().AsSourceGenerator()],
            inputs,
            parseOptions,
            new RazorParserTests.TestAnalyzerConfigOptionsProvider("MyApp", "/app"));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out ImmutableArray<Diagnostic> diags);

        Assert.Empty(diags);
        ImmutableArray<SyntaxTree> trees = driver.GetRunResult().GeneratedTrees;
        string derivedBehindSrc = Assert.Single(trees, t => t.FilePath.Contains("DerivedFromCodeBehindBase", StringComparison.Ordinal)).GetText().ToString();
        string derivedBlockSrc = Assert.Single(trees, t => t.FilePath.Contains("DerivedFromCodeBlockBase", StringComparison.Ordinal)).GetText().ToString();

        // Peer .ravia bases with @code / code-behind [Inject] emit base.InjectServices(services) with zero RAV033.
        Assert.Contains("base.InjectServices(services);", derivedBehindSrc, StringComparison.Ordinal);
        Assert.Contains("base.InjectServices(services);", derivedBlockSrc, StringComparison.Ordinal);

        // Nullable value-type Constructor DI & @inject emit GetOptionalValueService / GetOptionalValue (returning null when unregistered).
        Assert.Contains("b.GetOptionalValueService<global::MyApp.MyOptions>()", derivedBehindSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaServiceLookup.GetOptionalValue<global::MyApp.MyOptions>(services)", derivedBehindSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaServiceLookup.GetOptionalValue<global::MyApp.MyOptions>(services)", derivedBlockSrc, StringComparison.Ordinal);

        // Cross-assembly internal constructor is ignored; public IExtSvc constructor is called cleanly without RAV031.
        Assert.Contains("b.GetRequiredService<global::ExternalKit.IExtSvc>(typeof(ExtWidget))", derivedBehindSrc, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void ReferencedAssemblyBase_InjectOptionalNamedArgument_ResolvesOptionalAndRequiredFromMetadata()
    {
        const string extLibCode = """
            using Ravia;
            namespace ExternalDiKit
            {
                public interface IExtOptionalService { string Tag { get; } }
                public interface IExtExplicitRequiredService { string Name { get; } }
                public interface IExtDefaultRequiredService { string Key { get; } }

                public abstract class ExternalInjectBase : RaviaComponent
                {
                    [Inject(Optional = true)]
                    protected IExtOptionalService? OptionalFromMetadata { get; set; }

                    [Inject(Optional = true)]
                    protected IExtOptionalService NonNullableOptionalFromMetadata { get; set; } = default!;

                    [Inject(Optional = false)]
                    protected IExtExplicitRequiredService ExplicitRequiredFromMetadata { get; set; } = default!;

                    [Inject]
                    protected IExtDefaultRequiredService DefaultRequiredFromMetadata { get; set; } = default!;
                }
            }
            """;

        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation extComp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(extLibCode, parseOptions)]);
        using var extMs = new MemoryStream();
        Assert.True(extComp.Emit(extMs).Success);
        MetadataReference extRef = MetadataReference.CreateFromImage(extMs.ToArray());

        const string consumerCode = """
            using ExternalDiKit;
            namespace MyApp
            {
                public partial class MetadataInjectConsumerPage : ExternalInjectBase { }
            }
            """;

        const string consumerRavia = """
            <Text>@(OptionalFromMetadata?.Tag ?? "none") @(NonNullableOptionalFromMetadata?.Tag ?? "none") @ExplicitRequiredFromMetadata.Name @DefaultRequiredFromMetadata.Key</Text>
            """;

        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(consumerCode, parseOptions)])
            .AddReferences(extRef);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RaviaRazorGenerator().AsSourceGenerator()],
            [new InMemoryAdditionalText("/app/MetadataInjectConsumerPage.ravia", consumerRavia)],
            parseOptions,
            new RazorParserTests.TestAnalyzerConfigOptionsProvider("MyApp", "/app"));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out ImmutableArray<Diagnostic> diags);

        Assert.Empty(diags);
        SyntaxTree tree = Assert.Single(driver.GetRunResult().GeneratedTrees, t => t.FilePath.Contains("MetadataInjectConsumerPage", StringComparison.Ordinal));
        string src = tree.GetText().ToString();

        // Both nullable and non-nullable [Inject(Optional = true)] properties in referenced metadata resolve via GetOptional.
        Assert.Contains(
            "this.OptionalFromMetadata = global::Ravia.RaviaServiceLookup.GetOptional<global::ExternalDiKit.IExtOptionalService>(services);",
            src,
            StringComparison.Ordinal);
        Assert.Contains(
            "this.NonNullableOptionalFromMetadata = global::Ravia.RaviaServiceLookup.GetOptional<global::ExternalDiKit.IExtOptionalService>(services);",
            src,
            StringComparison.Ordinal);

        // [Inject(Optional = false)] and bare [Inject] resolve via GetRequired.
        Assert.Contains(
            "this.ExplicitRequiredFromMetadata = global::Ravia.RaviaServiceLookup.GetRequired<global::ExternalDiKit.IExtExplicitRequiredService>(services, typeof(MetadataInjectConsumerPage));",
            src,
            StringComparison.Ordinal);
        Assert.Contains(
            "this.DefaultRequiredFromMetadata = global::Ravia.RaviaServiceLookup.GetRequired<global::ExternalDiKit.IExtDefaultRequiredService>(services, typeof(MetadataInjectConsumerPage));",
            src,
            StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }
}
