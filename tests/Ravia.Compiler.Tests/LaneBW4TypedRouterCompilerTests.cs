using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Routing;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW4TypedRouterCompilerTests
{
    private static readonly CSharpParseOptions ParseOpts =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    [Fact]
    public void PageDirectives_EmitZeroReflectionRouteModule_CrossAssemblyChaining_AndTypedRoutesBuilders()
    {
        // 1. Compile referenced library `FeatureLib` with a public @page component.
        const string featureTypesCs = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.Globalization;

            namespace FeatureLib;

            public enum FeatureMode { View = 0, Edit = 1 }

            [Flags]
            public enum FeatureFlags { None = 0, Alpha = 1, Beta = 2, Gamma = 4 }

            public readonly record struct ShortTag(string Code) : ISpanParsable<ShortTag>, IFormattable
            {
                public static ShortTag Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
                    TryParse(s, provider, out ShortTag v) ? v : throw new FormatException();
                public static ShortTag Parse(string s, IFormatProvider? provider) => Parse(s.AsSpan(), provider);
                public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out ShortTag result)
                {
                    if (s.Length >= 2 && s[0] == 'T')
                    {
                        result = new ShortTag(s.ToString());
                        return true;
                    }
                    result = default;
                    return false;
                }
                public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out ShortTag result) =>
                    TryParse(s.AsSpan(), provider, out result);
                public string ToString(string? format, IFormatProvider? formatProvider) => Code;
                public override string ToString() => Code;
            }

            public abstract class FeatureBasePage : Ravia.RaviaComponent
            {
                [Ravia.Parameter, Ravia.SupplyParameterFromQuery(Name = "org")]
                public string? OrgSlug { get; set; }
            }
            """;

        const string featurePageRavia = """
            @namespace FeatureLib
            @page "/feature/{Code:ShortTag}"
            @inherits FeatureBasePage

            <Col><Text>@Code.Code</Text></Col>

            @code {
                [Parameter] public ShortTag Code { get; set; }
            }
            """;

        (Compilation featureComp, GeneratorDriverRunResult featureResult, byte[] featurePe) = RunAndEmitAssembly(
            "FeatureLib",
            new[] { ("FeatureTypes.cs", featureTypesCs) },
            new[] { ("/feature/FeaturePage.ravia", featurePageRavia) },
            rootNamespace: "FeatureLib");

        Assert.DoesNotContain(featureComp.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(featureResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        string featureRoutesSrc = GetGeneratedSource(featureResult, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("AssemblyMetadata(\"Ravia.RouteModule\", \"global::FeatureLib.GeneratedRouteModule\")", featureRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("AssemblyMetadata(\"Ravia.Route\", \"/feature/{Code:FeatureLib.ShortTag}\")", featureRoutesSrc, StringComparison.Ordinal);

        MetadataReference featureRef = MetadataReference.CreateFromImage(featurePe);

        // 2. Compile consumer `AppHost` referencing `FeatureLib`, exercising multi-@page, Nullable<T>,
        //    [SupplyParameterFromQuery], [Flags] enum, C# keyword param name, Constructor DI + @inject, and cross-assembly @inherits.
        const string appTypesCs = """
            using System;
            namespace AppHost;

            public interface IAppClock { string NowLabel { get; } }
            public sealed class FixedAppClock : IAppClock { public string NowLabel => "2026-12-13"; }
            """;

        const string indexPageRavia = """
            @namespace AppHost
            @page "/notes"
            @attribute [RouteOptions(BranchId = "notes")]

            <Col><Text>@Filter</Text></Col>

            @code {
                [Parameter, SupplyParameterFromQuery] public string? Filter { get; set; }
            }
            """;

        const string detailPageRavia = """
            @namespace AppHost
            @using System
            @using FeatureLib
            @inherits FeatureBasePage
            @page "/notes/{NoteId:int}"
            @page "/notes/{NoteId:int}/revisions/{RevisionId:guid}/{Class:string}"
            @attribute [RouteOptions(ParentPath = "/notes", BranchId = "notes")]
            @inject IAppClock InjectedClock

            <Col><Text>@($"{NoteId}:{_ctorClock.NowLabel}:{InjectedClock.NowLabel}")</Text></Col>

            @code {
                private readonly IAppClock _ctorClock;
                public DetailPage(IAppClock clock) => _ctorClock = clock;

                [Parameter] public int NoteId { get; set; }
                [Parameter] public Guid? RevisionId { get; set; }
                [Parameter] public string Class { get; set; } = string.Empty;
                [Parameter, SupplyParameterFromQuery] public int? Limit { get; set; }
                [Parameter, SupplyParameterFromQuery] public bool? Highlight { get; set; }
                [Parameter, SupplyParameterFromQuery(Name = "mode")] public FeatureMode? Mode { get; set; }
                [Parameter, SupplyParameterFromQuery] public FeatureFlags? Flags { get; set; }
                [Parameter, SupplyParameterFromQuery] public ShortTag? Tag { get; set; }
                [Parameter, SupplyParameterFromQuery] public DateOnly? Since { get; set; }
            }
            """;

        (Compilation appComp, GeneratorDriverRunResult appResult, byte[] appPe) = RunAndEmitAssembly(
            "AppHost",
            new[] { ("AppTypes.cs", appTypesCs) },
            new[]
            {
                ("/app/IndexPage.ravia", indexPageRavia),
                ("/app/DetailPage.ravia", detailPageRavia),
            },
            rootNamespace: "AppHost",
            extraRefs: new[] { featureRef });

        Assert.DoesNotContain(appResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(appComp.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        string appRoutesSrc = GetGeneratedSource(appResult, "RaviaGeneratedRoutes.g.cs");

        // Verify named static factories (zero `<>c` display class / inline lambdas), zero System.Reflection runtime calls,
        // internal UseGeneratedRoutes() chaining FeatureLib.GeneratedRouteModule.Instance, and `@class` keyword escaping.
        Assert.Contains("__Create_DetailPage_0", appRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("__Create_DetailPage_1", appRoutesSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("static (p, sp) =>", appRoutesSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("GetProperty(", appRoutesSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("Activator.CreateInstance", appRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("internal static class GeneratedRouteRegistryExtensions", appRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("registry.MapModule(global::FeatureLib.GeneratedRouteModule.Instance);", appRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("global::System.String @class", appRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("global::System.ArgumentException.ThrowIfNullOrEmpty(@class);", appRoutesSrc, StringComparison.Ordinal);

        // Load both assemblies into a collectible ALC and invoke Routes.* & UseGeneratedRoutes() live!
        var alc = new CollectibleTestAlc();
        try
        {
            Assembly featureAsm = alc.LoadFromStream(new MemoryStream(featurePe));
            Assembly appAsm = alc.LoadFromStream(new MemoryStream(appPe));

            Type routesType = appAsm.GetType("AppHost.Routes")!;
            Type featureModeType = featureAsm.GetType("FeatureLib.FeatureMode")!;
            Type featureFlagsType = featureAsm.GetType("FeatureLib.FeatureFlags")!;
            Type shortTagType = featureAsm.GetType("FeatureLib.ShortTag")!;

            // Bare static route returns constant string literal.
            MethodInfo indexBuilder = routesType.GetMethod("IndexPage")!;
            string bareIndex = (string)indexBuilder.Invoke(null, new object?[] { null })!;
            Assert.Equal("/notes", bareIndex);

            // Parameterized builder with lowercase bool, ISO-8601 DateOnly, URI escaping, Guid "D", nullable query params.
            MethodInfo detail3Arg = routesType.GetMethods().Single(m => m.Name == "DetailPage" && m.GetParameters().Length == 10);
            Guid rev = new("11111111-2222-3333-4444-555555555555");
            object modeEdit = Enum.Parse(featureModeType, "Edit");
            object flagsAlphaBeta = Enum.ToObject(featureFlagsType, 3); // Alpha | Beta
            object tagVal = Activator.CreateInstance(shortTagType, "T99")!;
            DateOnly sinceDate = new(2026, 12, 13);

            var argByName = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["noteId"] = 42,
                ["revisionId"] = rev,
                ["class"] = "a & b",
                ["limit"] = 25,
                ["highlight"] = true,
                ["mode"] = modeEdit,
                ["flags"] = flagsAlphaBeta,
                ["tag"] = tagVal,
                ["since"] = sinceDate,
                ["orgSlug"] = "my org",
            };
            object?[] invokeArgs = detail3Arg.GetParameters().Select(p => argByName[p.Name!]).ToArray();
            string builtUrl = (string)detail3Arg.Invoke(null, invokeArgs)!;
            Assert.Contains("/notes/42/revisions/11111111-2222-3333-4444-555555555555/a%20%26%20b?", builtUrl, StringComparison.Ordinal);
            Assert.Contains("highlight=true", builtUrl, StringComparison.Ordinal);
            Assert.Contains("since=2026-12-13", builtUrl, StringComparison.Ordinal);
            Assert.Contains("mode=Edit", builtUrl, StringComparison.Ordinal);
            Assert.Contains("org=my%20org", builtUrl, StringComparison.Ordinal);

            // Guard empty string path arg -> throws ArgumentException.
            TargetInvocationException tie = Assert.Throws<TargetInvocationException>(() =>
                detail3Arg.Invoke(null, new object?[] { 42, rev, "", null, null, null, null, null, null, null }));
            Assert.IsType<ArgumentException>(tie.InnerException);

            // Invoke internal UseGeneratedRoutes() and verify BOTH FeatureLib's `/feature/{Code}` AND AppHost's `/notes` registered!
            Type extType = appAsm.GetType("AppHost.GeneratedRouteRegistryExtensions")!;
            MethodInfo useGen = extType.GetMethod("UseGeneratedRoutes", BindingFlags.Public | BindingFlags.Static)!;
            var registry = new RouteRegistry();
            _ = useGen.Invoke(null, new object[] { registry });
            Assert.True(registry.CanMatch("/feature/T42"));
            Assert.True(registry.CanMatch("/notes"));
            Assert.True(registry.CanMatch("/notes/42"));
            Assert.True(registry.CanMatch("/notes/42/revisions/11111111-2222-3333-4444-555555555555/ok"));

            // Verify cross-assembly @inherits query param `org` + [Flags] enum binding!
            Assert.True(registry.TryMatch("/feature/T42?org=acme", out Func<RouteParams, RaviaComponent> featureFactory, out RouteParams fp));
            RaviaComponent featureCompInstance = featureFactory(fp);
            Assert.Equal("acme", featureCompInstance.GetType().GetProperty("OrgSlug")!.GetValue(featureCompInstance));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void PageGenerator_EmitsRAV061_ForMalformedDuplicateMismatchScopedInitAndCycleRoutes()
    {
        const string badPagesCs = """
            namespace BadApp;
            public sealed class UnsupportedPayload { }
            """;

        // 1. Trailing slash, optional {Id?}, catch-all {*slug}, unknown constraint, missing [Parameter],
        //    type mismatch, init-only setter, unsupported type, [RaviaScoped], cross-property path/query collision.
        const string badPage1 = """
            @namespace BadApp
            @page "/trailing/"
            @page "/opt/{Id?}"
            @page "/catch/{*slug}"
            @page "/unknown/{Id:nope}"
            @page "/missing/{MissingProp:int}"
            @page "/mismatch/{Id:guid}"
            @page "/init/{InitOnlyProp:int}"
            @page "/unsupported/{Payload}"
            @page "/collide/{filter}"

            <Col />

            @code {
                [Parameter] public int Id { get; set; }
                [Parameter] public int InitOnlyProp { get; init; }
                [Parameter] public UnsupportedPayload? Payload { get; set; }
                [Parameter, SupplyParameterFromQuery(Name = "Filter")] public string? QueryFilter { get; set; }
            }
            """;

        const string scopedPage = """
            @namespace BadApp
            @page "/scoped"
            @attribute [RaviaScoped]
            <Col />
            """;

        // 2. Structural duplicate across two components (`/dup/{Id:int}` vs `/dup/{Slug}`).
        const string dupA = """
            @namespace BadApp
            @page "/dup/{Id:int}"
            <Col />
            @code { [Parameter] public int Id { get; set; } }
            """;
        const string dupB = """
            @namespace BadApp
            @page "/dup/{Slug}"
            <Col />
            @code { [Parameter] public string Slug { get; set; } = ""; }
            """;

        // 3. Dead ParentPath & renamed-placeholder / mixed literal-param ParentPath cycle (`HasCycleFromRoute`).
        const string deadParent = """
            @namespace BadApp
            @page "/orphan"
            @attribute [RouteOptions(ParentPath = "/does-not-exist")]
            <Col />
            """;

        const string cycleA = """
            @namespace BadApp
            @page "/a/{x}"
            @attribute [RouteOptions(ParentPath = "/b/{x}")]
            <Col />
            @code { [Parameter] public string x { get; set; } = ""; }
            """;
        const string cycleB = """
            @namespace BadApp
            @page "/b/foo"
            @attribute [RouteOptions(ParentPath = "/a/foo")]
            <Col />
            """;
        const string cycleBParam = """
            @namespace BadApp
            @page "/b/{y}"
            @attribute [RouteOptions(ParentPath = "/a/{y}")]
            <Col />
            @code { [Parameter] public string y { get; set; } = ""; }
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "BadApp",
            new[] { ("BadTypes.cs", badPagesCs) },
            new[]
            {
                ("/bad/BadPage1.ravia", badPage1),
                ("/bad/ScopedPage.ravia", scopedPage),
                ("/bad/DupA.ravia", dupA),
                ("/bad/DupB.ravia", dupB),
                ("/bad/DeadParent.ravia", deadParent),
                ("/bad/CycleA.ravia", cycleA),
                ("/bad/CycleB.ravia", cycleB),
                ("/bad/CycleBParam.ravia", cycleBParam),
            });

        List<Diagnostic> rav061 = res.Diagnostics.Where(d => d.Id == "RAV061").ToList();
        Assert.Contains(rav061, d => d.GetMessage().Contains("trailing '/'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("optional route parameter", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("catch-all", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("unknown route constraint", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("MissingProp", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("does not match", StringComparison.OrdinalIgnoreCase) || d.GetMessage().Contains("expects 'global::System.Guid'", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("init-only", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("unsupported", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("collides", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("[RaviaScoped]", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("duplicate route pattern", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rav061, d => d.GetMessage().Contains("does not match any declared '@page'", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("cyclic ParentPath", StringComparison.OrdinalIgnoreCase));
        Assert.All(rav061, d =>
        {
            Assert.NotEqual(Location.None, d.Location);
            FileLinePositionSpan ls = d.Location.GetLineSpan();
            Assert.True(ls.IsValid);
            Assert.False(string.IsNullOrEmpty(ls.Path));
            Assert.True(ls.StartLinePosition.Line >= 1);
        });
    }

    [Fact]
    public async Task RouteLiteralAnalyzer_EmitsRAV061_WithScoreMatchPrecedenceUnescapeAndWebDedup()
    {
        const string noteNewPage = """
            @namespace AnalyzerApp
            @page "/notes/new"
            <Col><Text>New</Text></Col>
            """;

        const string noteDetailPage = """
            @namespace AnalyzerApp
            @page "/notes/{NoteId:int}"
            @page "/modes/{Mode:ViewMode}"
            @using Ravia.Navigation

            <Col>
                <Button OnClick="GoBad"><Text>Bad</Text></Button>
            </Col>

            @code {
                [CascadingParameter] public INavigator? Nav { get; set; }
                [Parameter] public int NoteId { get; set; }
                [Parameter] public ViewMode Mode { get; set; }

                private void GoBad() => Nav?.Push("/notess/new");
            }
            """;

        const string callerCs = """
            using Ravia.Navigation;
            namespace AnalyzerApp;

            public enum ViewMode { Preview = 0, Edit = 1 }

            public static class NavCalls
            {
                public static void RegisterAndCall(INavigator nav, ShellNavigationController shell)
                {
                    var reg = new RouteRegistry();
                    reg.Map("/manual/ok", static _ => new NoteNewPage());

                    // Valid calls (literal `/notes/new` outranks `/notes/{NoteId:int}`, URI-unescaped `42`, valid enum, manual Map):
                    nav.Push("/notes/new");
                    nav.Push("/notes/%34%32");
                    nav.Push("/modes/Edit");
                    nav.Push("/manual/ok");
                    _ = new NavigationController(reg, "/notes/new");
                    _ = new ShellBranch("ok", "/notes/new");

                    // Invalid calls (must emit RAV061):
                    nav.Push("/notess");
                    nav.Push("/notes/abc");
                    nav.Push("/modes/NotAMode");
                    _ = new NavigationController(reg, "/bad-initial");
                    _ = new ShellBranch("bad", "/bad-branch");
                    _ = shell.NavigateDeepLinkAsync("/notes/xyz");
                }
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = "AnalyzerApp",
            ["build_property.RaviaEmitWeb"] = "true",
            ["build_property.RaviaValidateRouteLiterals"] = "true",
        };

        AdditionalText[] additionalFiles =
        {
            new InMemoryAdditionalText("/app/NoteNewPage.ravia", noteNewPage),
            new InMemoryAdditionalText("/app/NoteDetailPage.ravia", noteDetailPage),
        };

        (Compilation updatedComp, GeneratorDriverRunResult genRes) = RunGenerator(
            "AnalyzerApp",
            new[] { ("NavCalls.cs", callerCs) },
            additionalFiles,
            opts);
        Assert.DoesNotContain(genRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var analyzer = new RaviaRouteLiteralAnalyzer();
        var analyzerOpts = new AnalyzerOptions(
            ImmutableArray.Create(additionalFiles),
            new SimpleAnalyzerConfigOptionsProvider(opts));

        CompilationWithAnalyzers withAnalyzers = updatedComp.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(analyzer),
            analyzerOpts);
        ImmutableArray<Diagnostic> analyzerDiags = await withAnalyzers.GetAnalyzerDiagnosticsAsync();

        List<Diagnostic> rav061 = analyzerDiags.Where(d => d.Id == "RAV061").ToList();

        // 6 invalid calls in NavCalls.cs + EXACTLY 1 from NoteDetailPage.ravia (NOT duplicated in RenderWeb!).
        Assert.Equal(7, rav061.Count);
        Assert.Contains(rav061, d => d.GetMessage().Contains("/notess", StringComparison.Ordinal) && d.GetMessage().Contains("did you mean", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/notes/abc", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/modes/NotAMode", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/bad-initial", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/bad-branch", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/notes/xyz", StringComparison.Ordinal));
        Assert.Single(rav061, d => d.GetMessage().Contains("/notess/new", StringComparison.Ordinal));
    }

    [Fact]
    public void PageGenerator_IncrementalCaching_SkipsRouteReEmitOnMarkupEditAboveCode()
    {
        const string pageV1 = """
            @namespace CacheApp
            @page "/items/{Id:int}"

            <Col>
                <Text>Version 1</Text>
            </Col>

            @code {
                [Parameter] public int Id { get; set; }
            }
            """;

        // Markup edit ABOVE @code shifts line numbers and offsets without changing @page / [Parameter] / ctor!
        const string pageV2 = """
            @namespace CacheApp
            @page "/items/{Id:int}"

            <Col>
                <Text>Version 2 — line 1</Text>
                <Text>Version 2 — line 2</Text>
                <Text>Version 2 — line 3</Text>
            </Col>

            @code {
                [Parameter] public int Id { get; set; }
            }
            """;

        const string nonPageV1 = """
            @namespace CacheApp
            <Col><Text>Card 1</Text></Col>
            """;
        const string nonPageV2 = """
            @namespace CacheApp
            <Col><Text>Card 2</Text></Col>
            """;

        var comp = CreateBaseCompilation("CacheApp", Array.Empty<(string, string)>());
        var generator = new RaviaRazorGenerator();
        var driverOpts = new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true);

        AdditionalText page1 = new InMemoryAdditionalText("/cache/ItemPage.ravia", pageV1);
        AdditionalText card1 = new InMemoryAdditionalText("/cache/Card.ravia", nonPageV1);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: new[] { page1, card1 },
            parseOptions: ParseOpts,
            optionsProvider: new SimpleAnalyzerConfigOptionsProvider(new Dictionary<string, string> { ["build_property.RootNamespace"] = "CacheApp" }),
            driverOptions: driverOpts);

        driver = driver.RunGenerators(comp);

        // Edit markup above @code in ItemPage.ravia + edit non-@page Card.ravia.
        AdditionalText page2 = new InMemoryAdditionalText("/cache/ItemPage.ravia", pageV2);
        AdditionalText card2 = new InMemoryAdditionalText("/cache/Card.ravia", nonPageV2);
        driver = driver
            .ReplaceAdditionalText(page1, page2)
            .ReplaceAdditionalText(card1, card2)
            .RunGenerators(comp);

        GeneratorDriverRunResult run2 = driver.GetRunResult();
        GeneratorRunResult genRun = run2.Results[0];
        Assert.True(genRun.TrackedSteps.TryGetValue("RaviaRouteEmit", out ImmutableArray<IncrementalGeneratorRunStep> steps));
        Assert.NotEmpty(steps);
        Assert.All(steps.SelectMany(s => s.Outputs), output =>
            Assert.True(
                output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected RaviaRouteEmit to be Cached/Unchanged, got {output.Reason}"));
    }

    [Fact]
    public void PageGenerator_FiftyPages_ProducesDeterministicOrderAcrossShuffledInputs()
    {
        var filesA = new List<(string Path, string Content)>(50);
        for (int i = 0; i < 50; i++)
        {
            filesA.Add(($"/stress/Page{i:D2}.ravia",
                $"@namespace StressApp\n@page \"/p/{i:D2}/{{Id:int}}\"\n<Col />\n@code {{ [Parameter] public int Id {{ get; set; }} }}\n"));
        }

        var filesB = new List<(string Path, string Content)>(filesA);
        filesB.Reverse();

        (_, GeneratorDriverRunResult resA) = RunGenerator("StressApp", Array.Empty<(string, string)>(), filesA.ToArray());
        (_, GeneratorDriverRunResult resB) = RunGenerator("StressApp", Array.Empty<(string, string)>(), filesB.ToArray());

        string srcA = GetGeneratedSource(resA, "RaviaGeneratedRoutes.g.cs");
        string srcB = GetGeneratedSource(resB, "RaviaGeneratedRoutes.g.cs");
        Assert.Equal(srcA, srcB);
    }

    [Fact]
    public async Task CrossAssembly_PublicNestedEnumAndInternalOnlyLibrary_NoDriftAndValidatedByAnalyzer()
    {
        // 1. Internal-only library: advertises Ravia.Route metadata for its own local analyzer,
        //    but NO Ravia.RouteModule (not auto-chained by UseGeneratedRoutes() at runtime).
        const string internalMetaCs = """
            [assembly: System.Reflection.AssemblyMetadata("Ravia.Route", "/secret-internal")]
            [assembly: System.Reflection.AssemblyMetadata("Ravia.Route", "/secret-dup")]
            namespace InternalOnlyLib;
            internal static class InternalMarker { }
            """;

        (Compilation intComp, GeneratorDriverRunResult intRes, byte[] intPe) = RunAndEmitAssembly(
            "InternalOnlyLib",
            new[] { ("InternalMeta.cs", internalMetaCs) },
            Array.Empty<(string, string)>(),
            rootNamespace: "InternalOnlyLib");
        Assert.DoesNotContain(intRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(intComp.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        // 2. Public library with a NESTED enum route constraint (`Outer.Status` -> `PublicLib.Outer+Status`).
        const string publicTypesCs = """
            namespace PublicLib;
            public static class Outer
            {
                public enum Status { Open = 0, Closed = 1 }
            }
            """;
        const string publicPageRavia = """
            @namespace PublicLib
            @page "/pub/{Status:Outer.Status}"
            <Col><Text>@Status.ToString()</Text></Col>
            @code { [Parameter] public Outer.Status Status { get; set; } }
            """;

        (Compilation pubComp, GeneratorDriverRunResult pubRes, byte[] pubPe) = RunAndEmitAssembly(
            "PublicLib",
            new[] { ("PublicTypes.cs", publicTypesCs) },
            new[] { ("/pub/PublicStatusPage.ravia", publicPageRavia) },
            rootNamespace: "PublicLib");
        Assert.DoesNotContain(pubRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(pubComp.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        string pubRoutesSrc = GetGeneratedSource(pubRes, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("AssemblyMetadata(\"Ravia.Route\", \"/pub/{Status:PublicLib.Outer+Status}\")", pubRoutesSrc, StringComparison.Ordinal);
        Assert.Contains("AssemblyMetadata(\"Ravia.RouteModule\", \"global::PublicLib.GeneratedRouteModule\")", pubRoutesSrc, StringComparison.Ordinal);

        MetadataReference intRef = MetadataReference.CreateFromImage(intPe);
        MetadataReference pubRef = MetadataReference.CreateFromImage(pubPe);

        // 3. Consumer references BOTH InternalOnlyLib and PublicLib:
        //    - Declaring its own "/secret-dup" MUST NOT collide with InternalOnlyLib's non-exported route.
        //    - Dead ParentPath="/secret-internal" MUST reject "/secret-internal" (RAV061).
        //    - Analyzer MUST accept "/pub/Open", reject "/pub/Bogus" (nested enum!), and reject "/secret-internal"!
        const string consumerPageRavia = """
            @namespace ConsumerApp
            @page "/consumer-home"
            @page "/secret-dup"
            <Col><Text>Home</Text></Col>
            """;
        const string deadParentRavia = """
            @namespace ConsumerApp
            @page "/dead-child"
            @attribute [RouteOptions(ParentPath = "/secret-internal")]
            <Col />
            """;
        const string consumerCallsCs = """
            using Ravia.Navigation;
            namespace ConsumerApp;

            public static class ConsumerCalls
            {
                public static void Go(INavigator nav)
                {
                    nav.Push("/pub/Open");
                    nav.Push("/pub/Bogus");
                    nav.Push("/secret-internal");
                }
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = "ConsumerApp",
            ["build_property.RaviaValidateRouteLiterals"] = "true",
        };
        AdditionalText[] consumerAdd =
        {
            new InMemoryAdditionalText("/c/Home.ravia", consumerPageRavia),
            new InMemoryAdditionalText("/c/DeadChild.ravia", deadParentRavia),
        };

        (Compilation consComp, GeneratorDriverRunResult consRes) = RunGenerator(
            "ConsumerApp",
            new[] { ("ConsumerCalls.cs", consumerCallsCs) },
            consumerAdd,
            opts,
            extraRefs: new[] { intRef, pubRef });

        // Dead ParentPath pointing to internal-only library route is rejected at compile time,
        // and local "/secret-dup" does NOT falsely collide with InternalOnlyLib's unexported route!
        Assert.Contains(consRes.Diagnostics, d => d.Id == "RAV061" && d.GetMessage().Contains("/secret-internal", StringComparison.Ordinal));
        Assert.DoesNotContain(consRes.Diagnostics, d => d.GetMessage().Contains("/secret-dup", StringComparison.Ordinal));

        var analyzer = new RaviaRouteLiteralAnalyzer();
        CompilationWithAnalyzers withAnalyzers = consComp.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(analyzer),
            new AnalyzerOptions(ImmutableArray.Create(consumerAdd), new SimpleAnalyzerConfigOptionsProvider(opts)));
        ImmutableArray<Diagnostic> analyzerDiags = await withAnalyzers.GetAnalyzerDiagnosticsAsync();
        List<Diagnostic> rav061 = analyzerDiags.Where(d => d.Id == "RAV061").ToList();

        Assert.DoesNotContain(rav061, d => d.GetMessage().Contains("/pub/Open", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/pub/Bogus", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.GetMessage().Contains("/secret-internal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RouteLiteralAnalyzer_RaviaEmitWeb_DeduplicatesLiftedFragmentLambdas()
    {
        const string cardRavia = """
            @namespace WebFragApp
            <Box>@if (ChildContent.HasValue) { @ChildContent }</Box>
            @code { [Parameter] public RenderFragment ChildContent { get; set; } }
            """;
        const string hostPageRavia = """
            @namespace WebFragApp
            @using Ravia.Navigation
            @page "/web-home"

            <Card>
                <Button OnClick="GoBadInFrag"><Text>Click</Text></Button>
            </Card>

            @code {
                [CascadingParameter] public INavigator? Nav { get; set; }
                private void GoBadInFrag() => Nav?.Push("/web-typo");
            }
            """;
        const string inlineFragPageRavia = """
            @namespace WebFragApp
            @using Ravia.Navigation
            @page "/web-inline"

            <Card>
                <Text>@(Check(Nav))</Text>
            </Card>

            @code {
                [CascadingParameter] public INavigator? Nav { get; set; }
                private static string Check(INavigator? nav)
                {
                    nav?.Push("/web-typo-2");
                    return "ok";
                }
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = "WebFragApp",
            ["build_property.RaviaEmitWeb"] = "true",
            ["build_property.RaviaValidateRouteLiterals"] = "true",
        };
        AdditionalText[] addFiles =
        {
            new InMemoryAdditionalText("/wf/Card.ravia", cardRavia),
            new InMemoryAdditionalText("/wf/HostPage.ravia", hostPageRavia),
            new InMemoryAdditionalText("/wf/InlineFragPage.ravia", inlineFragPageRavia),
        };

        (Compilation updatedComp, GeneratorDriverRunResult genRes) = RunGenerator(
            "WebFragApp",
            Array.Empty<(string, string)>(),
            addFiles,
            opts);
        Assert.DoesNotContain(genRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        CompilationWithAnalyzers withAnalyzers = updatedComp.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new RaviaRouteLiteralAnalyzer()),
            new AnalyzerOptions(ImmutableArray.Create(addFiles), new SimpleAnalyzerConfigOptionsProvider(opts)));
        List<Diagnostic> rav061 = (await withAnalyzers.GetAnalyzerDiagnosticsAsync()).Where(d => d.Id == "RAV061").ToList();

        Assert.Single(rav061, d => d.GetMessage().Contains("/web-typo'", StringComparison.Ordinal));
        Assert.Single(rav061, d => d.GetMessage().Contains("/web-typo-2'", StringComparison.Ordinal));
    }

    [Fact]
    public void CodeBehindConstNameofAttributes_KeywordProperty_ExplicitIFormattable_CompileCleanly()
    {
        const string codeBehindCs = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.Globalization;
            using Ravia;

            namespace EdgeCasesApp;

            public static class RouteKeys
            {
                public const string Home = "/edge-home";
                public const string FilterKey = "q";
            }

            public readonly struct ExplicitFmtCode : ISpanParsable<ExplicitFmtCode>, IFormattable
            {
                public readonly int Value;
                public ExplicitFmtCode(int value) => Value = value;
                public static ExplicitFmtCode Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
                    TryParse(s, provider, out ExplicitFmtCode v) ? v : throw new FormatException();
                public static ExplicitFmtCode Parse(string s, IFormatProvider? provider) => Parse(s.AsSpan(), provider);
                public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out ExplicitFmtCode result)
                {
                    if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    {
                        result = new ExplicitFmtCode(n);
                        return true;
                    }
                    result = default;
                    return false;
                }
                public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out ExplicitFmtCode result) =>
                    TryParse(s.AsSpan(), provider, out result);

                // Explicit interface implementation only!
                string IFormattable.ToString(string? format, IFormatProvider? formatProvider) =>
                    string.Create(CultureInfo.InvariantCulture, $"EF-{Value}");
            }

            [RouteOptions(ParentPath = RouteKeys.Home, BranchId = nameof(RouteKeys.Home))]
            public partial class EdgeDetailPage
            {
                [Parameter] public string @class { get; set; } = string.Empty;
                [Parameter] public ExplicitFmtCode Code { get; set; }
                [Parameter, SupplyParameterFromQuery(Name = RouteKeys.FilterKey)] public string? Tag { get; set; }
            }
            """;

        const string homeRavia = """
            @namespace EdgeCasesApp
            @page "/edge-home"
            <Col><Text>Home</Text></Col>
            """;

        const string detailRavia = """
            @namespace EdgeCasesApp
            @page "/edge/{class}/{Code:ExplicitFmtCode}"
            <Col><Text>@(@class)</Text></Col>
            """;

        (Compilation comp, GeneratorDriverRunResult res, byte[] pe) = RunAndEmitAssembly(
            "EdgeCasesApp",
            new[] { ("EdgeDetailPage.ravia.cs", codeBehindCs) },
            new[]
            {
                ("/edge/EdgeHomePage.ravia", homeRavia),
                ("/edge/EdgeDetailPage.ravia", detailRavia),
            },
            rootNamespace: "EdgeCasesApp");

        Assert.DoesNotContain(res.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(comp.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        string routesSrc = GetGeneratedSource(res, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("__c.@class =", routesSrc, StringComparison.Ordinal);
        Assert.Contains("__FormatFormattable(", routesSrc, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.Navigation.RouteOptions(\"/edge-home\", \"Home\")", routesSrc, StringComparison.Ordinal);
        Assert.Contains("__TryGetParamIgnoreCase(p, \"q\"", routesSrc, StringComparison.Ordinal);

        var alc = new CollectibleTestAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(new MemoryStream(pe));
            Type routesType = asm.GetType("EdgeCasesApp.Routes")!;
            Type codeType = asm.GetType("EdgeCasesApp.ExplicitFmtCode")!;
            object codeVal = Activator.CreateInstance(codeType, 123)!;
            string url = (string)routesType.GetMethod("EdgeDetailPage")!.Invoke(null, new object?[] { "primary", codeVal, "ok" })!;
            Assert.Equal("/edge/primary/EF-123?q=ok", url);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void RouteDiscovery_InheritedScopedRaviaBaseComponent_WithGeneratedTreeInCompilation_StillRejected()
    {
        // Simulate LSP where a same-project `.ravia` base component already has its `.g.cs` tree carrying `[RaviaScoped]`
        // in the Compilation, and a derived `@page` component inherits from it via `@inherits`.
        const string baseGeneratedCs = """
            using Ravia;
            namespace ScopedBaseApp;
            [RaviaScoped]
            public partial class ScopedBasePage : RaviaComponent { }
            """;
        const string derivedIdeCs = """
            namespace ScopedBaseApp;
            public partial class DerivedPage : ScopedBasePage { }
            """;
        const string derivedRavia = """
            @namespace ScopedBaseApp
            @inherits ScopedBasePage
            @page "/derived-scoped"
            <Col />
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "ScopedBaseApp",
            new[]
            {
                ("/proj/ScopedBasePage.ravia.g.cs", baseGeneratedCs),
                ("/proj/DerivedPage.ravia.ide.g.cs", derivedIdeCs),
            },
            new[]
            {
                ("/proj/DerivedPage.ravia", derivedRavia),
            });

        Assert.Contains(res.Diagnostics, d => d.Id == "RAV061" && d.GetMessage().Contains("RaviaScoped", StringComparison.Ordinal));
    }

    private static (Compilation UpdatedCompilation, GeneratorDriverRunResult Result, byte[] PeBytes) RunAndEmitAssembly(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        (string Path, string Content)[] raviaFiles,
        string rootNamespace,
        MetadataReference[]? extraRefs = null)
    {
        var opts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = rootNamespace,
        };
        AdditionalText[] addTexts = raviaFiles.Select(f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content)).ToArray();
        (Compilation updated, GeneratorDriverRunResult res) = RunGenerator(assemblyName, csFiles, addTexts, opts, extraRefs);

        using var ms = new MemoryStream();
        var emitRes = updated.Emit(ms);
        Assert.True(emitRes.Success, string.Join("\n", emitRes.Diagnostics.Select(d => d.ToString())));
        return (updated, res, ms.ToArray());
    }

    private static (Compilation UpdatedCompilation, GeneratorDriverRunResult Result) RunGenerator(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        (string Path, string Content)[] raviaFiles,
        Dictionary<string, string>? props = null,
        MetadataReference[]? extraRefs = null)
    {
        AdditionalText[] addTexts = raviaFiles.Select(f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content)).ToArray();
        return RunGenerator(assemblyName, csFiles, addTexts, props, extraRefs);
    }

    private static (Compilation UpdatedCompilation, GeneratorDriverRunResult Result) RunGenerator(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        AdditionalText[] additionalTexts,
        Dictionary<string, string>? props = null,
        MetadataReference[]? extraRefs = null)
    {
        Compilation comp = CreateBaseCompilation(assemblyName, csFiles, extraRefs);
        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: additionalTexts,
            parseOptions: ParseOpts,
            optionsProvider: new SimpleAnalyzerConfigOptionsProvider(props ?? new Dictionary<string, string> { ["build_property.RootNamespace"] = assemblyName }));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        return (updated, driver.GetRunResult());
    }

    private static CSharpCompilation CreateBaseCompilation(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        MetadataReference[]? extraRefs = null)
    {
        var trees = csFiles.Select(f => CSharpSyntaxTree.ParseText(f.Content, ParseOpts, path: f.Path)).ToList();
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddAsm(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && seen.Add(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string name = Path.GetFileName(dll);
                if (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    AddAsm(dll);
                }
            }
        }

        AddAsm(typeof(RaviaComponent).Assembly.Location);
        AddAsm(typeof(RouteRegistry).Assembly.Location);
        if (extraRefs is not null)
        {
            refs.AddRange(extraRefs);
        }

        return CSharpCompilation.Create(
            assemblyName,
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static string GetGeneratedSource(GeneratorDriverRunResult result, string hintName)
    {
        foreach (GeneratorRunResult gr in result.Results)
        {
            foreach (GeneratedSourceResult src in gr.GeneratedSources)
            {
                if (string.Equals(src.HintName, hintName, StringComparison.OrdinalIgnoreCase))
                {
                    return src.SourceText.ToString();
                }
            }
        }

        throw new InvalidOperationException($"Generated source '{hintName}' was not emitted.");
    }

    private sealed class CollectibleTestAlc : AssemblyLoadContext
    {
        public CollectibleTestAlc() : base(isCollectible: true) { }
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly SourceText _text;
        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }
        public override string Path { get; }
        public override SourceText? GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class SimpleAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly SimpleOptions _global;
        public SimpleAnalyzerConfigOptionsProvider(Dictionary<string, string> props) => _global = new SimpleOptions(props);
        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => SimpleOptions.Empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => SimpleOptions.Empty;

        private sealed class SimpleOptions : AnalyzerConfigOptions
        {
            public static readonly SimpleOptions Empty = new(new Dictionary<string, string>());
            private readonly Dictionary<string, string> _map;
            public SimpleOptions(Dictionary<string, string> map) => _map = map;
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => _map.TryGetValue(key, out value);
        }
    }
}
