using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Routing;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class Wave3B3RoutingEdgeCaseTests
{
    private static readonly CSharpParseOptions ParseOpts =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    [Fact]
    public void PageGenerator_RejectsAllMalformedRouteTemplateSyntaxEdgeCases()
    {
        const string malformedPageRavia = """
            @namespace MalformedApp
            @page ""
            @page "notes/1"
            @page "/notes /1"
            @page "/notes?page=1"
            @page "/notes#section"
            @page "/notes/"
            @page "/notes/{id"
            @page "/notes/id}"
            @page "/notes/pre{id}"
            @page "/notes/{id}post"
            @page "/notes/{{id}}"
            @page "/notes/{}"
            @page "/notes/{*catchall}"
            @page "/notes/{Id?}"
            @page "/notes/{Id?:int}"
            @page "/notes/{Id:int?}"
            @page "/notes/{Id:}"
            @page "/notes/{Id:global::}"
            @page "/notes/{Id:123bad}"
            @page "/notes/{Id:Ns..Type}"
            @page "/notes/{Id:Outer+Inner}"
            @page "/notes/{123}"
            @page "/notes/{my-id}"
            @page "/notes/{:int}"
            @page "/notes/{Id}/sub/{id}"
            <Col />
            @code {
                [Parameter] public int Id { get; set; }
            }
            """;

        // Pass `//` and `/notes//detail` via C# code-behind `[RouteOptions]` so Razor directive comment stripping doesn't truncate `//`.
        const string emptySegCodeBehindCs = """
            using Ravia;
            namespace MalformedApp;

            [RouteOptions(ParentPath = "/notes//detail")]
            [RouteOptions(Pattern = "//")]
            public partial class EmptySegPage : RaviaComponent { }
            """;
        const string emptySegPageRavia = """
            @namespace MalformedApp
            @page "/valid-for-opts"
            <Col />
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "MalformedApp",
            new[] { ("EmptySegPage.ravia.cs", emptySegCodeBehindCs) },
            new[]
            {
                ("/m/MalformedPage.ravia", malformedPageRavia),
                ("/m/EmptySegPage.ravia", emptySegPageRavia),
            });

        List<string> messages = res.Diagnostics
            .Where(d => d.Id == "RAV061")
            .Select(d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToList();

        string[] expectedFragments =
        {
            "cannot be empty",
            "must start with '/'",
            "cannot contain whitespace",
            "cannot contain a '?' query string",
            "cannot contain a '#' fragment",
            "cannot end with a trailing '/'",
            "empty path segment",
            "malformed parameter segment",
            "empty parameter placeholder",
            "catch-all route parameter",
            "optional route parameter",
            "missing type constraint",
            "invalid route constraint",
            "invalid route parameter identifier",
            "duplicate route parameter name",
        };

        foreach (string fragment in expectedFragments)
        {
            Assert.Contains(messages, m => m.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Equal(27, messages.Count);
    }

    [Fact]
    public async Task RouteLiteralAnalyzer_ValidatesAllSixteenBuiltInConstraints_Suggestions_AndScoreMatchPriority()
    {
        const string typedPagesRavia = """
            @namespace BuiltInApp
            @using System
            @page "/"
            @page "/items/featured"
            @page "/items/{I:int}"
            @page "/t-long/{L:long}"
            @page "/t-short/{S:short}"
            @page "/t-byte/{B:byte}"
            @page "/t-uint/{UI:uint}"
            @page "/t-ulong/{UL:ulong}"
            @page "/t-bool/{Flag:bool}"
            @page "/t-dec/{Dec:decimal}"
            @page "/t-dbl/{Dbl:double}"
            @page "/t-flt/{Flt:float}"
            @page "/t-guid/{G:guid}"
            @page "/t-dt/{Dt:datetime}"
            @page "/t-dto/{Dto:datetimeoffset}"
            @page "/t-date/{D:dateonly}"
            @page "/t-time/{T:timeonly}"
            @page "/t-str/{Str:string}"
            @page "/notes/items/{I:int}"
            @page "/alpha"
            @page "/alphe"
            <Col />
            @code {
                [Parameter] public int I { get; set; }
                [Parameter] public long L { get; set; }
                [Parameter] public short S { get; set; }
                [Parameter] public byte B { get; set; }
                [Parameter] public uint UI { get; set; }
                [Parameter] public ulong UL { get; set; }
                [Parameter] public bool Flag { get; set; }
                [Parameter] public decimal Dec { get; set; }
                [Parameter] public double Dbl { get; set; }
                [Parameter] public float Flt { get; set; }
                [Parameter] public Guid G { get; set; }
                [Parameter] public DateTime Dt { get; set; }
                [Parameter] public DateTimeOffset Dto { get; set; }
                [Parameter] public DateOnly D { get; set; }
                [Parameter] public TimeOnly T { get; set; }
                [Parameter] public string Str { get; set; } = string.Empty;
            }
            """;

        const string callerCs = """
            using Ravia.Navigation;
            namespace BuiltInApp;

            public static class BuiltInCalls
            {
                public static void Exercise(INavigator nav)
                {
                    // Valid values for all 16 built-in constraints + ScoreMatch literal priority + query/fragment stripping:
                    nav.Push("/?k=v#top");
                    nav.Push("/items/featured");
                    nav.Push("/items/-42?a=1#frag");
                    nav.Push("/t-long/9000000000000");
                    nav.Push("/t-short/32000");
                    nav.Push("/t-byte/255");
                    nav.Push("/t-uint/42");
                    nav.Push("/t-ulong/18446744073709551615");
                    nav.Push("/t-bool/true");
                    nav.Push("/t-dec/123.45");
                    nav.Push("/t-dbl/3.14159");
                    nav.Push("/t-flt/1.5");
                    nav.Push("/t-guid/11111111-2222-3333-4444-555555555555");
                    nav.Push("/t-dt/2026-12-13T10:30:00Z");
                    nav.Push("/t-dto/2026-12-13T10:30:00+02:00");
                    nav.Push("/t-date/2026-12-13");
                    nav.Push("/t-time/14:30:15");
                    nav.Push("/t-str/hello-world#sec");

                    // Invalid values for built-in constraints + suggestion distance & tie-breaking + out-of-threshold unknown:
                    nav.Push("/items/not-int");
                    nav.Push("/t-long/99999999999999999999999");
                    nav.Push("/t-short/40000");
                    nav.Push("/t-byte/256");
                    nav.Push("/t-uint/-1");
                    nav.Push("/t-ulong/-1");
                    nav.Push("/t-bool/yes");
                    nav.Push("/t-dec/abc");
                    nav.Push("/t-dbl/xyz");
                    nav.Push("/t-flt/xyz");
                    nav.Push("/t-guid/not-a-guid");
                    nav.Push("/t-dt/not-a-date");
                    nav.Push("/t-dto/not-a-dto");
                    nav.Push("/t-date/2026-12-13T10:30:00");
                    nav.Push("/t-date/10:30");
                    nav.Push("/t-time/25:00");
                    nav.Push("/t-time/1.02:00");
                    nav.Push("/t-time/1430");
                    nav.Push("/notes/item/99?tab=1");
                    nav.Push("/alpho");
                    nav.Push("/zzzzzzzzzzzzzzzzzzzz");
                }
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = "BuiltInApp",
            ["build_property.RaviaValidateRouteLiterals"] = "true",
        };
        AdditionalText[] addFiles =
        {
            new InMemoryAdditionalText("/b/TypedPages.ravia", typedPagesRavia),
        };

        (Compilation updated, GeneratorDriverRunResult genRes) = RunGenerator(
            "BuiltInApp",
            new[] { ("BuiltInCalls.cs", callerCs) },
            addFiles,
            opts);
        Assert.DoesNotContain(genRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        ImmutableArray<Diagnostic> diags = await RunAnalyzerAsync(updated, addFiles, opts);
        List<string> messages = diags.Where(d => d.Id == "RAV061").Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ToList();

        Assert.Equal(21, messages.Count);
        Assert.Contains(messages, m => m.Contains("/items/not-int", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-long/99999999999999999999999", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-short/40000", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-byte/256", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-uint/-1", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-ulong/-1", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-bool/yes", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-dec/abc", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-dbl/xyz", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-flt/xyz", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-guid/not-a-guid", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-dt/not-a-date", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-dto/not-a-dto", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-date/2026-12-13T10:30:00", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-date/10:30", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-time/25:00", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-time/1.02:00", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/t-time/1430", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/notes/item/99?tab=1", StringComparison.Ordinal) && m.Contains("did you mean '/notes/items/{I}'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/alpho", StringComparison.Ordinal) && m.Contains("did you mean '/alpha'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/zzzzzzzzzzzzzzzzzzzz", StringComparison.Ordinal) && m.Contains("no matching route found in this compilation", StringComparison.Ordinal));
    }

    [Fact]
    public void RouteDiscovery_AllBuiltInConstraints_Nullable_Enums_CustomSpanParsable_AndUnconstrainedTypes()
    {
        const string typesCs = """
            using System;
            using System.Diagnostics.CodeAnalysis;

            namespace AllTypesApp
            {
                public enum Priority { Low = 0, High = 1 }

                [Flags]
                public enum AccessFlags { None = 0, Read = 1, Write = 2 }

                internal enum InternalMode { A = 0, B = 1 }

                public readonly struct PlainToken : ISpanParsable<PlainToken>
                {
                    public readonly string Raw;
                    public PlainToken(string raw) => Raw = raw;
                    public static PlainToken Parse(ReadOnlySpan<char> s, IFormatProvider? p) => new(s.ToString());
                    public static PlainToken Parse(string s, IFormatProvider? p) => new(s);
                    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, [MaybeNullWhen(false)] out PlainToken r)
                    {
                        r = new PlainToken(s.ToString());
                        return s.Length > 0;
                    }
                    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? p, [MaybeNullWhen(false)] out PlainToken r) =>
                        TryParse(s.AsSpan(), p, out r);
                    public override string ToString() => Raw;
                }

                public readonly struct FormattableToken : ISpanParsable<FormattableToken>, IFormattable
                {
                    public readonly string Raw;
                    public FormattableToken(string raw) => Raw = raw;
                    public static FormattableToken Parse(ReadOnlySpan<char> s, IFormatProvider? p) => new(s.ToString());
                    public static FormattableToken Parse(string s, IFormatProvider? p) => new(s);
                    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, [MaybeNullWhen(false)] out FormattableToken r)
                    {
                        r = new FormattableToken(s.ToString());
                        return s.Length > 0;
                    }
                    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? p, [MaybeNullWhen(false)] out FormattableToken r) =>
                        TryParse(s.AsSpan(), p, out r);
                    public string ToString(string? format, IFormatProvider? formatProvider) => Raw;
                    public override string ToString() => Raw;
                }

                public readonly struct WrongSelfParsable : ISpanParsable<int>
                {
                    public static int Parse(ReadOnlySpan<char> s, IFormatProvider? p) => 0;
                    public static int Parse(string s, IFormatProvider? p) => 0;
                    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, out int r) { r = 0; return true; }
                    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? p, out int r) { r = 0; return true; }
                }
            }
            """;

        const string numericAndTemporalPage = """
            @namespace AllTypesApp
            @using System
            @page "/all-a/{I:int}/{L:long}/{S:short}/{B:byte}/{UI:uint}/{UL:ulong}/{Flag:bool}/{Dec:decimal}/{Dbl:double}/{Flt:float}"
            @page "/all-b/{G:guid}/{Dt:datetime}/{Dto:datetimeoffset}/{D:dateonly}/{T:timeonly}/{Str:string}"
            <Col />
            @code {
                [Parameter] public int I { get; set; }
                [Parameter] public System.Nullable<long> L { get; set; }
                [Parameter] public short S { get; set; }
                [Parameter] public byte B { get; set; }
                [Parameter] public uint UI { get; set; }
                [Parameter] public global::System.Nullable<ulong> UL { get; set; }
                [Parameter] public bool Flag { get; set; }
                [Parameter] public decimal Dec { get; set; }
                [Parameter] public double Dbl { get; set; }
                [Parameter] public float Flt { get; set; }
                [Parameter] public Guid G { get; set; }
                [Parameter] public DateTime Dt { get; set; }
                [Parameter] public DateTimeOffset Dto { get; set; }
                [Parameter] public DateOnly D { get; set; }
                [Parameter] public TimeOnly T { get; set; }
                [Parameter] public string Str { get; set; } = string.Empty;
            }
            """;

        // Unconstrained typed route + enums + [Flags] + global:: constraint + plain & formattable ISpanParsable<T>.
        const string customAndUnconstrainedPage = """
            @namespace AllTypesApp.Sub
            @using global::AllTypesApp
            @page "/custom/{Prio}/{Flags:global::AllTypesApp.AccessFlags}/{Plain:PlainToken}/{Fmt:FormattableToken}"
            <Col />
            @code {
                [Parameter] public Priority Prio { get; set; }
                [Parameter] public AccessFlags Flags { get; set; }
                [Parameter] public PlainToken Plain { get; set; }
                [Parameter] public FormattableToken Fmt { get; set; }
            }
            """;

        const string internalParamPage = """
            @namespace AllTypesApp
            @page "/internal-param/{Mode:InternalMode}"
            <Col />
            @code {
                [Parameter] internal InternalMode Mode { get; set; }
            }
            """;

        // Path param + query param sharing property name via distinct query Name -> exercises DisambiguateBuilderParamNames.
        const string disambigParamPage = """
            @namespace AllTypesApp
            @page "/disambig/{Filter}"
            <Col />
            @code {
                [Parameter, SupplyParameterFromQuery(Name = "q")] public string Filter { get; set; } = string.Empty;
            }
            """;

        (Compilation updated, GeneratorDriverRunResult res) = RunGenerator(
            "AllTypesApp",
            new[] { ("AllTypes.cs", typesCs) },
            new[]
            {
                ("/app/NumericPage.ravia", numericAndTemporalPage),
                ("/app/CustomPage.ravia", customAndUnconstrainedPage),
                ("/app/InternalParamPage.ravia", internalParamPage),
                ("/app/DisambigParamPage.ravia", disambigParamPage),
            },
            props: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RootNamespace"] = "AllTypesApp",
                ["build_property.RaviaRoutesNamespace"] = "AllTypesApp.CustomRoutes",
            });

        Assert.DoesNotContain(res.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(updated.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        string routesSrc = GetGeneratedSource(res, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("namespace AllTypesApp.CustomRoutes;", routesSrc, StringComparison.Ordinal);
        Assert.Contains("AssemblyMetadata(\"Ravia.Route\", \"/custom/{Prio:AllTypesApp.Priority}/{Flags:AllTypesApp.AccessFlags}/{Plain:AllTypesApp.PlainToken}/{Fmt:AllTypesApp.FormattableToken}\")", routesSrc, StringComparison.Ordinal);
        Assert.Contains("internal static string InternalParamPage(", routesSrc, StringComparison.Ordinal);
        Assert.Contains("global::System.String filter, global::System.String? filter2 = null", routesSrc, StringComparison.Ordinal);

        // WrongSelfParsable (`ISpanParsable<int>` instead of `ISpanParsable<WrongSelfParsable>`) MUST be rejected!
        const string wrongSelfPage = """
            @namespace AllTypesApp
            @page "/wrong-self/{Bad}"
            <Col />
            @code {
                [Parameter] public WrongSelfParsable Bad { get; set; }
            }
            """;
        (_, GeneratorDriverRunResult wrongRes) = RunGenerator(
            "WrongSelfApp",
            new[] { ("AllTypes.cs", typesCs) },
            new[] { ("/app/WrongSelfPage.ravia", wrongSelfPage) });
        Assert.Contains(wrongRes.Diagnostics, d => d.Id == "RAV061" && d.GetMessage().Contains("unsupported property type", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RouteDiscovery_RejectsGenericAbstractStaticScopedAndAmbiguousComponentsAndCtors()
    {
        const string codeBehindCs = """
            using Ravia;
            namespace RejectApp;

            public interface ISvcA { }
            public interface ISvcB { }

            public abstract partial class AbstractPage : RaviaComponent { }
            public static partial class StaticPage { }
            public partial class GenericCodeBehindPage<T> : RaviaComponent { }

            [RaviaScoped]
            public partial class CodeBehindScopedPage : RaviaComponent { }

            public partial class AmbiguousCtorPage : RaviaComponent
            {
                public AmbiguousCtorPage(ISvcA a) { }
                public AmbiguousCtorPage(ISvcB b) { }
            }

            public partial class DoubleActivatorPage : RaviaComponent
            {
                [RaviaActivator] public DoubleActivatorPage(ISvcA a) { }
                [RaviaActivator] public DoubleActivatorPage(ISvcB b) { }
            }

            public partial class RefParamCtorPage : RaviaComponent
            {
                public RefParamCtorPage(ref int count) { }
            }

            public partial class ValidActivatorDefaultsPage : RaviaComponent
            {
                public ValidActivatorDefaultsPage(ISvcA a) { }
                [RaviaActivator]
                public ValidActivatorDefaultsPage(ISvcB b, bool flag = true, string label = "ok", char sep = '-', int count = 3, int? opt = null) { }
            }

            internal partial class InternalOnlyPage : RaviaComponent { }
            """;

        const string genericRazorPage = """
            @namespace RejectApp
            @typeparam TItem
            @page "/gen-razor"
            <Col />
            """;
        const string genericCbRavia = """
            @namespace RejectApp
            @page "/gen-cb"
            <Col />
            """;
        const string abstractRavia = """
            @namespace RejectApp
            @page "/abstract"
            <Col />
            """;
        const string staticRavia = """
            @namespace RejectApp
            @page "/static"
            <Col />
            """;
        const string cbScopedRavia = """
            @namespace RejectApp
            @page "/cb-scoped"
            <Col />
            """;
        const string ambCtorRavia = """
            @namespace RejectApp
            @page "/amb-ctor"
            <Col />
            """;
        const string dblActRavia = """
            @namespace RejectApp
            @page "/dbl-act"
            <Col />
            """;
        const string refCtorRavia = """
            @namespace RejectApp
            @page "/ref-ctor"
            <Col />
            """;
        const string codeBlockBadCtorRavia = """
            @namespace RejectApp
            @page "/params-ctor"
            <Col />
            @code {
                public CodeBlockBadCtorPage(params string[] items) { }
            }
            """;
        const string validActivatorRavia = """
            @namespace RejectApp
            @page "/valid-act"
            <Col />
            """;
        const string codeBlockDefaultCtorRavia = """
            @namespace RejectApp
            @page "/default-ctor"
            <Col />
            @code {
                public CodeBlockDefaultCtorPage() { }
            }
            """;
        const string internalOnlyRavia = """
            @namespace RejectApp
            @page "/internal-only"
            <Col />
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "RejectApp",
            new[] { ("CodeBehind.cs", codeBehindCs) },
            new[]
            {
                ("/r/GenericRazorPage.ravia", genericRazorPage),
                ("/r/GenericCodeBehindPage.ravia", genericCbRavia),
                ("/r/AbstractPage.ravia", abstractRavia),
                ("/r/StaticPage.ravia", staticRavia),
                ("/r/CodeBehindScopedPage.ravia", cbScopedRavia),
                ("/r/AmbiguousCtorPage.ravia", ambCtorRavia),
                ("/r/DoubleActivatorPage.ravia", dblActRavia),
                ("/r/RefParamCtorPage.ravia", refCtorRavia),
                ("/r/CodeBlockBadCtorPage.ravia", codeBlockBadCtorRavia),
                ("/r/ValidActivatorDefaultsPage.ravia", validActivatorRavia),
                ("/r/CodeBlockDefaultCtorPage.ravia", codeBlockDefaultCtorRavia),
                ("/r/InternalOnlyPage.ravia", internalOnlyRavia),
            });

        List<Diagnostic> diags = res.Diagnostics.ToList();
        Assert.Contains(diags, d => d.Id == "RAV061" && d.GetMessage().Contains("generic '@typeparam'", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV061" && d.GetMessage().Contains("AbstractPage", StringComparison.Ordinal) && d.GetMessage().Contains("non-abstract", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV061" && d.GetMessage().Contains("StaticPage", StringComparison.Ordinal) && d.GetMessage().Contains("non-static", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV061" && d.GetMessage().Contains("CodeBehindScopedPage", StringComparison.Ordinal) && d.GetMessage().Contains("[RaviaScoped]", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV031" && d.GetMessage().Contains("AmbiguousCtorPage", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV031" && d.GetMessage().Contains("DoubleActivatorPage", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV032" && d.GetMessage().Contains("RefParamCtorPage", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV032" && d.GetMessage().Contains("CodeBlockBadCtorPage", StringComparison.Ordinal));

        // ValidActivatorDefaultsPage, CodeBlockDefaultCtorPage, InternalOnlyPage all succeeded!
        string routesSrc = GetGeneratedSource(res, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("ValidActivatorDefaultsPage", routesSrc, StringComparison.Ordinal);
        Assert.Contains("CodeBlockDefaultCtorPage", routesSrc, StringComparison.Ordinal);
        Assert.Contains("internal static string InternalOnlyPage(", routesSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void RouteDiscovery_MissingNavigationReference_AndSanitizedRoutesNamespace()
    {
        // Compilation WITHOUT Ravia.Navigation reference -> RAV061 when @page is present, zero route diagnostics when no @page.
        const string pageRavia = "@namespace NoNavApp\n@page \"/\"\n<Col />\n";
        const string nonPageRavia = "@namespace NoNavApp\n<Col />\n";

        (_, GeneratorDriverRunResult missingNavRes) = RunGenerator(
            "NoNavApp",
            Array.Empty<(string, string)>(),
            new AdditionalText[] { new InMemoryAdditionalText("/p/Home.ravia", pageRavia) },
            includeNavigation: false);
        Assert.Contains(missingNavRes.Diagnostics, d => d.Id == "RAV061" && d.GetMessage().Contains("Ravia.Navigation", StringComparison.Ordinal));

        (_, GeneratorDriverRunResult noPageRes) = RunGenerator(
            "NoNavApp",
            Array.Empty<(string, string)>(),
            new AdditionalText[] { new InMemoryAdditionalText("/p/Plain.ravia", nonPageRavia) },
            includeNavigation: false);
        Assert.DoesNotContain(noPageRes.Diagnostics, d => d.Id == "RAV061");

        // Sanitized RootNamespace (`123App.My-Ns` -> `_23App.My_Ns`) when RaviaRoutesNamespace is omitted.
        (_, GeneratorDriverRunResult sanRes) = RunGenerator(
            "SanitizedAsm",
            Array.Empty<(string, string)>(),
            new[] { ("/s/Home.ravia", "@namespace SanNs\n@page \"/\"\n<Col />\n") },
            props: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RootNamespace"] = "123App.My-Ns",
            });
        string routesSrc = GetGeneratedSource(sanRes, "RaviaGeneratedRoutes.g.cs");
        Assert.Contains("namespace _23App.My_Ns;", routesSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void RouteDiscovery_QueryValidation_SetterVisibility_CaseAmbiguity_AndCustomConstraintMismatch()
    {
        const string cs = """
            using System.Collections.Generic;
            using Ravia;
            namespace QueryAndPropApp;

            public enum KindA { One = 0 }
            public enum KindB { Two = 0 }

            public abstract class CaseBasePage : RaviaComponent
            {
                [Parameter] public int id { get; set; }
            }

            public partial class SymbolSetterPage : RaviaComponent
            {
                [Parameter, SupplyParameterFromQuery] public int NoSetter => 5;
                [Parameter, SupplyParameterFromQuery] public int InitQuery { get; init; }
                [Parameter, SupplyParameterFromQuery] public int PrivateSetter { get; private set; }
                [SupplyParameterFromQuery] public string? MissingParamAttr { get; set; }
            }
            """;

        const string queryErrorsRavia = """
            @namespace QueryAndPropApp
            @page "/q-errors"
            <Col />
            @code {
                [SupplyParameterFromQuery] public string? NoParamInCode { get; set; }
                [Parameter, SupplyParameterFromQuery] public int GetOnlyCode { get; }
                [Parameter, SupplyParameterFromQuery] public int InitCode { get; init; }
                [Parameter, SupplyParameterFromQuery] public int PrivSetCode { get; private set; }
                [Parameter, SupplyParameterFromQuery] public int ProtSetCode { get; protected set; }
                [Parameter, SupplyParameterFromQuery] private int PrivPropCode { get; set; }
                [Parameter, SupplyParameterFromQuery] public List<int>? UnsupportedList { get; set; }
                [Parameter, SupplyParameterFromQuery] public UnknownMissingType? UnresolvedType { get; set; }
                [Parameter, SupplyParameterFromQuery(Name = "search")] public string? Q1 { get; set; }
                [Parameter, SupplyParameterFromQuery(Name = "SEARCH")] public string? Q2 { get; set; }
            }
            """;

        const string symbolSetterRavia = """
            @namespace QueryAndPropApp
            @page "/sym-setters"
            <Col />
            """;

        const string caseAmbiguousRavia = """
            @namespace QueryAndPropApp
            @inherits CaseBasePage
            @page "/amb/{Id:int}"
            <Col />
            @code {
                [Parameter] public int Id { get; set; }
            }
            """;

        const string customMismatchRavia = """
            @namespace QueryAndPropApp
            @page "/cm/{Mode:KindB}"
            <Col />
            @code {
                [Parameter] public KindA Mode { get; set; }
            }
            """;

        const string nonWritablePathRavia = """
            @namespace QueryAndPropApp
            @page "/nw/{ReadOnlyId:int}"
            <Col />
            @code {
                [Parameter] public int ReadOnlyId => 42;
            }
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "QueryAndPropApp",
            new[] { ("Types.cs", cs) },
            new[]
            {
                ("/q/QueryErrorsPage.ravia", queryErrorsRavia),
                ("/q/SymbolSetterPage.ravia", symbolSetterRavia),
                ("/q/CaseAmbiguousPage.ravia", caseAmbiguousRavia),
                ("/q/CustomMismatchPage.ravia", customMismatchRavia),
                ("/q/NonWritablePathPage.ravia", nonWritablePathRavia),
            });

        List<string> messages = res.Diagnostics.Where(d => d.Id == "RAV061").Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ToList();
        Assert.Contains(messages, m => m.Contains("NoParamInCode", StringComparison.Ordinal) && m.Contains("must also be annotated with '[Parameter]'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("MissingParamAttr", StringComparison.Ordinal) && m.Contains("must also be annotated with '[Parameter]'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("GetOnlyCode", StringComparison.Ordinal) && m.Contains("does not have a 'set;' accessor", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("InitCode", StringComparison.Ordinal) && m.Contains("'init'-only", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("PrivSetCode", StringComparison.Ordinal) && m.Contains("not accessible", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("ProtSetCode", StringComparison.Ordinal) && m.Contains("not accessible", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("PrivPropCode", StringComparison.Ordinal) && m.Contains("must be 'public' or 'internal'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("NoSetter", StringComparison.Ordinal) && m.Contains("does not have a setter", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("InitQuery", StringComparison.Ordinal) && m.Contains("'init'-only", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("PrivateSetter", StringComparison.Ordinal) && m.Contains("not accessible", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("UnsupportedList", StringComparison.Ordinal) && m.Contains("unsupported query parameter type", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("UnresolvedType", StringComparison.Ordinal) && m.Contains("unsupported query parameter type", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("duplicate query parameter key", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(messages, m => m.Contains("ambiguous across multiple '[Parameter]' properties", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("resolves to 'global::QueryAndPropApp.KindB'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("ReadOnlyId", StringComparison.Ordinal) && m.Contains("init-only or lacks an accessible setter", StringComparison.Ordinal));
    }

    [Fact]
    public void RouteDiscovery_RouteOptionsValidation_Cycles_PlaceholderMismatch_AndOverloadDisambiguation()
    {
        const string routeOptionsBadRavia = """
            @namespace OptApp
            @page "/p1"
            @page "/p2"
            @attribute [RouteOptions(ParentPath = "no-slash")]
            @attribute [RouteOptions(Pattern = "bad-pattern")]
            @attribute [RouteOptions(BranchId = "b1")]
            @attribute [RouteOptions(BranchId = "b2")]
            @attribute [RouteOptions(Pattern = "/not-on-this-page", BranchId = "x")]
            @attribute [RouteOptions(Pattern = "/p1", BranchId = "one")]
            @attribute [RouteOptions(Pattern = "/p1", BranchId = "two")]
            <Col />
            """;

        const string selfParentRavia = """
            @namespace OptApp
            @page "/self"
            @attribute [RouteOptions(ParentPath = "/self")]
            <Col />
            """;

        const string placeholderMismatchRavia = """
            @namespace OptApp
            @page "/orgs/{orgId}/items/{itemId}"
            @attribute [RouteOptions(ParentPath = "/orgs/{OrgId}")]
            <Col />
            @code {
                [Parameter] public string orgId { get; set; } = "";
                [Parameter] public string itemId { get; set; } = "";
            }
            """;

        // 3-node cycle: /c1 -> /c2 -> /c3 -> /c1
        const string c1Ravia = """
            @namespace OptApp
            @page "/c1"
            @attribute [RouteOptions(ParentPath = "/c2")]
            <Col />
            """;
        const string c2Ravia = """
            @namespace OptApp
            @page "/c2"
            @attribute [RouteOptions(ParentPath = "/c3")]
            <Col />
            """;
        const string c3Ravia = """
            @namespace OptApp
            @page "/c3"
            @attribute [RouteOptions(ParentPath = "/c1")]
            <Col />
            """;

        // Valid multi-hop non-cyclic chain + multi-@page overload disambiguation + cross-namespace collision.
        const string rootOrgRavia = """
            @namespace OptApp.NsA
            @page "/orgs"
            <Col />
            """;
        const string orgRavia = """
            @namespace OptApp.NsA
            @page "/orgs/{OrgId}"
            @attribute [RouteOptions(ParentPath = "/orgs")]
            <Col />
            @code { [Parameter] public string OrgId { get; set; } = ""; }
            """;
        const string multiOverloadRavia = """
            @namespace OptApp.NsA
            @page "/articles/{Id:int}"
            @page "/posts/{Id:int}"
            @page "/2026-items/{Id:int}"
            @page "/{Id:int}"
            @attribute [RouteOptions(Pattern = "/articles/{Id:int}", BranchId = "articles")]
            @attribute [RouteOptions(Pattern = "/posts/{Id:int}", BranchId = "posts")]
            <Col />
            @code { [Parameter] public int Id { get; set; } }
            """;
        const string sameNameNsBRavia = """
            @namespace OptApp.NsB
            @page "/nsb/orgs"
            <Col />
            """;

        (_, GeneratorDriverRunResult res) = RunGenerator(
            "OptApp",
            Array.Empty<(string, string)>(),
            new[]
            {
                ("/o/RouteOptionsBadPage.ravia", routeOptionsBadRavia),
                ("/o/SelfParentPage.ravia", selfParentRavia),
                ("/o/PlaceholderMismatchPage.ravia", placeholderMismatchRavia),
                ("/o/C1Page.ravia", c1Ravia),
                ("/o/C2Page.ravia", c2Ravia),
                ("/o/C3Page.ravia", c3Ravia),
                ("/o/OrgPage.ravia", rootOrgRavia),
                ("/o/OrgDetailPage.ravia", orgRavia),
                ("/o/MultiOverloadPage.ravia", multiOverloadRavia),
                ("/o/NsB/OrgPage.ravia", sameNameNsBRavia),
            });

        List<string> messages = res.Diagnostics.Where(d => d.Id == "RAV061").Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ToList();
        Assert.Contains(messages, m => m.Contains("invalid '[RouteOptions(ParentPath = \"no-slash\")]'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("invalid '[RouteOptions(Pattern = \"bad-pattern\")]'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("duplicate default '[RouteOptions]'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("does not match any '@page' directive", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("duplicate '[RouteOptions]' targeting pattern '/p1'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("cannot declare itself as its own ParentPath", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("references placeholder '{OrgId}' which is not present (exact case)", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("cyclic ParentPath chain", StringComparison.Ordinal));

        string routesSrc = GetGeneratedSource(res, "RaviaGeneratedRoutes.g.cs");
        // Cross-namespace `OrgPage` disambiguated by namespace prefix.
        Assert.Contains("OptApp_NsA_OrgPage(", routesSrc, StringComparison.Ordinal);
        Assert.Contains("OptApp_NsB_OrgPage(", routesSrc, StringComparison.Ordinal);
        // Same-component same-signature `@page` overloads disambiguated by literal suffix + digit prefix + counter fallback.
        Assert.Contains("MultiOverloadPage(global::System.Int32 id)", routesSrc, StringComparison.Ordinal);
        Assert.Contains("MultiOverloadPage_Posts(global::System.Int32 id)", routesSrc, StringComparison.Ordinal);
        Assert.Contains("MultiOverloadPage_Route2026Items(global::System.Int32 id)", routesSrc, StringComparison.Ordinal);
        Assert.Contains("MultiOverloadPage_2(global::System.Int32 id)", routesSrc, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RouteLiteralAnalyzer_AllNavApis_EnumsFlags_CustomParsable_ManualMapConsts_AndOptOut()
    {
        const string typesAndCallsCs = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.Threading.Tasks;
            using Ravia.Navigation;

            namespace LitEdgeApp;

            public enum ColorKind : byte { Red = 1, Blue = 2 }
            public enum SignedKind : sbyte { Neg = -1, Pos = 1 }
            public enum BigKind : ulong { Small = 1, Big = 2 }

            [Flags]
            public enum PermFlags : ushort { None = 0, Read = 1, Write = 2, Exec = 4 }

            public readonly struct CustomCode : ISpanParsable<CustomCode>
            {
                public static CustomCode Parse(ReadOnlySpan<char> s, IFormatProvider? p) => default;
                public static CustomCode Parse(string s, IFormatProvider? p) => default;
                public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, out CustomCode r) { r = default; return true; }
                public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? p, out CustomCode r) { r = default; return true; }
            }

            public static class NavEdgeCalls
            {
                private const string ManualFieldRoute = "/manual-field/";

                public static async Task RunAsync(INavigator nav, NavigationController ctrl, ShellNavigationController shell, string dynamicPath)
                {
                    const string manualLocalRoute = "/manual-local?ignored=1";
                    var reg = new RouteRegistry();
                    reg.Map(ManualFieldRoute, static _ => new HomePage());
                    reg.Map(manualLocalRoute, static _ => new HomePage());
                    // Manual Map on same structural key as typed @page must NOT weaken :int constraint.
                    reg.Map("/items/{Id}", static _ => new HomePage());

                    // Valid calls across all APIs, query/fragment stripping, ScoreMatch literal priority, enums, flags, custom ISpanParsable, dynamic path:
                    nav.Push("/");
                    nav.Push("/?tab=1#top");
                    nav.Replace("/items/featured?x=1#sec");
                    _ = await nav.PushAsync<int>("/items/42?mode=a#b");
                    _ = await nav.TryReplaceAsync("/colors/blue");
                    ctrl.ResetTo("/colors/2");
                    ctrl.Push("/perms/Read,Write");
                    ctrl.Replace("/perms/3");
                    _ = await shell.NavigateDeepLinkAsync("/custom/anything-goes");
                    nav.Push("/manual-field");
                    nav.Push("/manual-local");
                    nav.Push(dynamicPath);
                    _ = new NavigationController(reg);
                    _ = new NavigationController(reg, "/items/7");
                    _ = new ShellBranch("home", "/");

                    // Invalid calls:
                    nav.Push("");
                    nav.Push("no-leading-slash");
                    nav.Replace("/items//42");
                    _ = await nav.PushAsync<int>("/items/not-int");
                    _ = await nav.TryReplaceAsync("/colors/Green");
                    ctrl.ResetTo("/colors/99");
                    ctrl.Push("/perms/Read,");
                    ctrl.Replace("/perms/Read,Bogus");
                    _ = await shell.NavigateDeepLinkAsync("/dates/2026-12-13T10:00:00");
                    _ = new NavigationController(reg, initialPath: "/bad-init-ctor");
                    _ = new ShellBranch(Id: "bad", InitialPath: "/bad-shell-ctor");
                    nav.Push("/times/25:99");
                    nav.Push("/big/999");
                    nav.Push("/signed/99");
                }
            }
            """;

        const string homePage = """
            @namespace LitEdgeApp
            @page "/"
            @page "/items/featured"
            <Col />
            """;

        const string typedPage = """
            @namespace LitEdgeApp
            @using System
            @page "/items/{Id:int}"
            @page "/colors/{Color:ColorKind}"
            @page "/perms/{Perm:PermFlags}"
            @page "/custom/{Code:CustomCode}"
            @page "/dates/{Day:dateonly}"
            @page "/times/{At:timeonly}"
            @page "/big/{Big:BigKind}"
            @page "/signed/{Sig:SignedKind}"
            <Col />
            @code {
                [Parameter] public int Id { get; set; }
                [Parameter] public ColorKind Color { get; set; }
                [Parameter] public PermFlags Perm { get; set; }
                [Parameter] public CustomCode Code { get; set; }
                [Parameter] public DateOnly Day { get; set; }
                [Parameter] public TimeOnly At { get; set; }
                [Parameter] public BigKind Big { get; set; }
                [Parameter] public SignedKind Sig { get; set; }
            }
            """;

        var enabledOpts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RootNamespace"] = "LitEdgeApp",
            ["build_property.RaviaValidateRouteLiterals"] = "true",
        };
        AdditionalText[] addFiles =
        {
            new InMemoryAdditionalText("/lit/HomePage.ravia", homePage),
            new InMemoryAdditionalText("/lit/TypedPage.ravia", typedPage),
        };

        (Compilation updatedComp, GeneratorDriverRunResult genRes) = RunGenerator(
            "LitEdgeApp",
            new[] { ("NavEdgeCalls.cs", typesAndCallsCs) },
            addFiles,
            enabledOpts);
        Assert.DoesNotContain(genRes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        // 1. Run analyzer on generated compilation (uses AssemblyMetadata + manual Map + AdditionalFiles).
        ImmutableArray<Diagnostic> diags = await RunAnalyzerAsync(updatedComp, addFiles, enabledOpts);
        List<string> messages = diags.Where(d => d.Id == "RAV061").Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ToList();

        Assert.Equal(14, messages.Count);
        Assert.Contains(messages, m => m.Contains("malformed navigation path", StringComparison.Ordinal) || m.Contains("must start with '/'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("no-leading-slash", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/items//42", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/items/not-int", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/colors/Green", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/colors/99", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/perms/Read,", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/perms/Read,Bogus", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/dates/2026-12-13T10:00:00", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/bad-init-ctor", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/bad-shell-ctor", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/times/25:99", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/big/999", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("/signed/99", StringComparison.Ordinal));

        // 2. Run analyzer WITHOUT prior generator metadata (AdditionalFiles-only path, resolves enums via RazorDocumentModel).
        CSharpCompilation rawComp = CreateBaseCompilation(
            "LitEdgeRaw",
            new[]
            {
                ("HomeStub.cs", "namespace LitEdgeApp { public partial class HomePage : Ravia.RaviaComponent { } }"),
                ("NavEdgeCalls.cs", typesAndCallsCs),
            });
        ImmutableArray<Diagnostic> rawDiags = await RunAnalyzerAsync(rawComp, addFiles, enabledOpts);
        Assert.Equal(14, rawDiags.Count(d => d.Id == "RAV061"));

        // 3. Opt-out via RaviaValidateRouteLiterals=false emits ZERO diagnostics.
        var disabledOpts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.RaviaValidateRouteLiterals"] = "false",
        };
        ImmutableArray<Diagnostic> disabledDiags = await RunAnalyzerAsync(updatedComp, addFiles, disabledOpts);
        Assert.Empty(disabledDiags);

        // 4. Zero @page routes -> early exit with ZERO diagnostics.
        ImmutableArray<Diagnostic> noPagesDiags = await RunAnalyzerAsync(rawComp, Array.Empty<AdditionalText>(), enabledOpts);
        Assert.Empty(noPagesDiags);
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        Compilation compilation,
        AdditionalText[] additionalFiles,
        Dictionary<string, string> props)
    {
        var analyzer = new RaviaRouteLiteralAnalyzer();
        var options = new AnalyzerOptions(
            ImmutableArray.Create(additionalFiles),
            new SimpleAnalyzerConfigOptionsProvider(props));
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(analyzer),
            options);
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }

    private static (Compilation UpdatedCompilation, GeneratorDriverRunResult Result) RunGenerator(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        (string Path, string Content)[] raviaFiles,
        Dictionary<string, string>? props = null,
        bool includeNavigation = true)
    {
        AdditionalText[] addTexts = raviaFiles.Select(f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content)).ToArray();
        return RunGenerator(assemblyName, csFiles, addTexts, props, includeNavigation);
    }

    private static (Compilation UpdatedCompilation, GeneratorDriverRunResult Result) RunGenerator(
        string assemblyName,
        (string Path, string Content)[] csFiles,
        AdditionalText[] additionalTexts,
        Dictionary<string, string>? props = null,
        bool includeNavigation = true)
    {
        Compilation comp = CreateBaseCompilation(assemblyName, csFiles, includeNavigation);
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
        bool includeNavigation = true)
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
        if (includeNavigation)
        {
            AddAsm(typeof(RouteRegistry).Assembly.Location);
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
