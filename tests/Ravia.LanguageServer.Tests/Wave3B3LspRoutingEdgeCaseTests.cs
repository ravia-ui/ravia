using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class Wave3B3LspRoutingEdgeCaseTests
{
    private static readonly Lazy<MetadataReference> NavigationStubRef = new(BuildNavigationStubReference);
    private static readonly Lazy<MetadataReference> ReferencedRouteLibRef = new(BuildReferencedRouteLibReference);
    private static readonly Dictionary<string, string> EmptyCsFiles = new(StringComparer.Ordinal);

    [Fact]
    public async Task PageDirective_ParameterAndConstraintCompletion_CoversCodeBehindBaseClassBuiltInsAndEnums()
    {
        const string supportCs = """
            using Ravia;
            namespace LspRouteApp
            {
                public enum OrderStatus { Draft = 0, Paid = 1, Shipped = 2 }

                public abstract class BaseOrderPage : RaviaComponent
                {
                    [Parameter] public string? BaseTenant { get; set; }
                    public string? NotAParameter { get; set; }
                }

                public partial class OrderDetailPage
                {
                    [Parameter] public int CodeBehindId { get; set; }
                    [Parameter] public static int IgnoredStatic { get; set; }
                }
            }

            namespace LspRouteApp.SharedEnums
            {
                public enum BillingCycle { Monthly = 0, Annual = 1 }
            }
            """;

        const string baseRavia = """
            @namespace LspRouteApp
            @using global::LspRouteApp.SharedEnums
            @inherits BaseOrderPage
            @page "/orders/{OrderId:int}"
            <Col />
            @code {
                [Parameter] public int OrderId { get; set; }
                [Parameter] public string Slug { get; set; } = string.Empty;
                public int NonParamFieldProp { get; set; }
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/lsp/Support.cs"] = supportCs,
            });
        var store = new DocumentStore();
        string pageUri = PositionMapper.FilePathToUri("/lsp/OrderDetailPage.ravia");

        // 1. `@p` directive completion suggests `page`.
        OpenDocument dirDoc = store.Upsert(PositionMapper.FilePathToUri("/lsp/DirPrompt.ravia"), 1, "@p\n<Col />\n");
        LspCompletionList dirList = await CompletionHandler.HandleAsync(dirDoc, dirDoc.Positions.GetPosition(2), workspace, CancellationToken.None);
        Assert.Contains(dirList.Items, i => i.Label == "page");

        // 2. Empty `{` parameter completion returns @code, code-behind, and @inherits [Parameter] props (excluding static & non-parameter).
        string openBraceText = baseRavia.Replace("{OrderId:int}", "{", StringComparison.Ordinal);
        OpenDocument openBraceDoc = store.Upsert(pageUri, 1, openBraceText);
        int openBracePos = openBraceText.IndexOf("/orders/{", StringComparison.Ordinal) + "/orders/{".Length;
        LspCompletionList allParamItems = await CompletionHandler.HandleAsync(openBraceDoc, openBraceDoc.Positions.GetPosition(openBracePos), workspace, CancellationToken.None);
        Assert.Contains(allParamItems.Items, i => i.Label == "OrderId" && i.Kind == LspCompletionItemKind.Property);
        Assert.Contains(allParamItems.Items, i => i.Label == "Slug");
        Assert.Contains(allParamItems.Items, i => i.Label == "CodeBehindId");
        Assert.Contains(allParamItems.Items, i => i.Label == "BaseTenant");
        Assert.DoesNotContain(allParamItems.Items, i => i.Label == "IgnoredStatic");
        Assert.DoesNotContain(allParamItems.Items, i => i.Label == "NotAParameter");
        Assert.DoesNotContain(allParamItems.Items, i => i.Label == "NonParamFieldProp");

        // 3. Filtered parameter prefix `{base` matches BaseTenant case-insensitively and excludes unrelated props.
        string prefixParamText = baseRavia.Replace("{OrderId:int}", "{base", StringComparison.Ordinal);
        OpenDocument prefixParamDoc = store.Upsert(pageUri, 2, prefixParamText);
        int prefixParamPos = prefixParamText.IndexOf("{base", StringComparison.Ordinal) + "{base".Length;
        LspCompletionList filteredParams = await CompletionHandler.HandleAsync(prefixParamDoc, prefixParamDoc.Positions.GetPosition(prefixParamPos), workspace, CancellationToken.None);
        Assert.Single(filteredParams.Items, i => i.Label == "BaseTenant");
        Assert.DoesNotContain(filteredParams.Items, i => i.Label == "OrderId");

        // 4. Verbatim `@page @"/orders/{OrderId:` constraint completion lists all 16 built-ins + same-ns & global::@using enums.
        string verbatimConstraintText = baseRavia.Replace("@page \"/orders/{OrderId:int}\"", "@page @\"/orders/{OrderId:\"", StringComparison.Ordinal);
        OpenDocument constraintDoc = store.Upsert(pageUri, 3, verbatimConstraintText);
        int constraintPos = verbatimConstraintText.IndexOf("{OrderId:", StringComparison.Ordinal) + "{OrderId:".Length;
        LspCompletionList allConstraints = await CompletionHandler.HandleAsync(constraintDoc, constraintDoc.Positions.GetPosition(constraintPos), workspace, CancellationToken.None);
        foreach (RouteConstraintInfo builtIn in RouteTemplateParser.BuiltInConstraints)
        {
            Assert.Contains(allConstraints.Items, i => i.Label == builtIn.Name && i.Kind == LspCompletionItemKind.Keyword);
        }

        Assert.Contains(allConstraints.Items, i => i.Label == "OrderStatus" && i.Kind == LspCompletionItemKind.Enum);
        Assert.Contains(allConstraints.Items, i => i.Label == "BillingCycle" && i.Kind == LspCompletionItemKind.Enum);

        // 5. Filtered constraint prefix `:date` narrows built-ins; `:bill` narrows enum constraints.
        string datePrefixText = baseRavia.Replace("{OrderId:int}", "{OrderId:date", StringComparison.Ordinal);
        OpenDocument datePrefixDoc = store.Upsert(pageUri, 4, datePrefixText);
        int datePrefixPos = datePrefixText.IndexOf(":date", StringComparison.Ordinal) + ":date".Length;
        LspCompletionList dateConstraints = await CompletionHandler.HandleAsync(datePrefixDoc, datePrefixDoc.Positions.GetPosition(datePrefixPos), workspace, CancellationToken.None);
        Assert.Contains(dateConstraints.Items, i => i.Label == "datetime");
        Assert.Contains(dateConstraints.Items, i => i.Label == "datetimeoffset");
        Assert.Contains(dateConstraints.Items, i => i.Label == "dateonly");
        Assert.DoesNotContain(dateConstraints.Items, i => i.Label == "int");

        string enumPrefixText = baseRavia.Replace("{OrderId:int}", "{OrderId:bill", StringComparison.Ordinal);
        OpenDocument enumPrefixDoc = store.Upsert(pageUri, 5, enumPrefixText);
        int enumPrefixPos = enumPrefixText.IndexOf(":bill", StringComparison.Ordinal) + ":bill".Length;
        LspCompletionList enumConstraints = await CompletionHandler.HandleAsync(enumPrefixDoc, enumPrefixDoc.Positions.GetPosition(enumPrefixPos), workspace, CancellationToken.None);
        Assert.Single(enumConstraints.Items, i => i.Label == "BillingCycle");
    }

    [Fact]
    public async Task PageHover_AndGoToDefinition_CoverLiteralsParametersBuiltInEnumCustomUnresolvedAndMalformedRoutes()
    {
        const string typesCs = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using Ravia;

            namespace HoverApp;

            public enum TicketState { Open = 0, Closed = 1 }

            public readonly struct TicketCode : ISpanParsable<TicketCode>
            {
                public static TicketCode Parse(ReadOnlySpan<char> s, IFormatProvider? p) => default;
                public static TicketCode Parse(string s, IFormatProvider? p) => default;
                public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, out TicketCode r) { r = default; return true; }
                public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? p, out TicketCode r) { r = default; return true; }
            }

            public abstract class TicketBasePage : RaviaComponent
            {
                [Parameter] public string InheritedOrg { get; set; } = string.Empty;
            }
            """;

        const string hoverPageRavia = """
            @namespace HoverApp
            @inherits TicketBasePage
            @page "/tickets/{inheritedorg}/{Id:guid}/{State:TicketState}/{Code:TicketCode}/{Missing:NoSuchType}/{Ghost}"
            @page "/broken/{Bad?}"
            <Col />
            @code {
                [Parameter] public Guid Id { get; set; }
                [Parameter] public TicketState State { get; set; }
                [Parameter] public TicketCode Code { get; set; }
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/hover/Types.cs"] = typesCs,
            });
        var store = new DocumentStore();
        string pageUri = PositionMapper.FilePathToUri("/hover/TicketPage.ravia");
        string typesUri = PositionMapper.FilePathToUri("/hover/Types.cs");
        OpenDocument doc = store.Upsert(pageUri, 1, hoverPageRavia);

        // 1. Hover on literal segment `tickets` -> general @page directive hover.
        int literalOff = hoverPageRavia.IndexOf("tickets", StringComparison.Ordinal) + 2;
        LspHover? literalHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(literalOff), workspace, CancellationToken.None);
        Assert.NotNull(literalHover);
        Assert.Contains("Normalized `RouteRegistry` pattern", literalHover!.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("HoverApp.TicketPage", literalHover.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("Routes.TicketPage(...)", literalHover.Contents.Value, StringComparison.Ordinal);

        // 2. Hover on unconstrained parameter bound to `@inherits` base class property (case-insensitive).
        int inheritedOff = hoverPageRavia.IndexOf("inheritedorg", StringComparison.Ordinal) + 3;
        LspHover? inheritedHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(inheritedOff), workspace, CancellationToken.None);
        Assert.NotNull(inheritedHover);
        Assert.Contains("unconstrained", inheritedHover!.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("[Parameter] string InheritedOrg", inheritedHover.Contents.Value, StringComparison.Ordinal);

        // 3. Hover on unbound `{Ghost}` placeholder.
        int ghostOff = hoverPageRavia.IndexOf("Ghost", StringComparison.Ordinal) + 2;
        LspHover? ghostHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(ghostOff), workspace, CancellationToken.None);
        Assert.NotNull(ghostHover);
        Assert.Contains("unbound placeholder 'Ghost'", ghostHover!.Contents.Value, StringComparison.Ordinal);

        // 4. Hover on built-in `:guid`, enum `:TicketState`, custom ISpanParsable `:TicketCode`, unresolved `:NoSuchType`.
        int guidOff = hoverPageRavia.IndexOf(":guid", StringComparison.Ordinal) + 2;
        LspHover? guidHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(guidOff), workspace, CancellationToken.None);
        Assert.NotNull(guidHover);
        Assert.Contains("Route constraint `:guid`", guidHover!.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("System.Guid", guidHover.Contents.Value, StringComparison.Ordinal);

        int enumOff = hoverPageRavia.IndexOf(":TicketState", StringComparison.Ordinal) + 3;
        LspHover? enumHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(enumOff), workspace, CancellationToken.None);
        Assert.NotNull(enumHover);
        Assert.Contains("Enum route constraint", enumHover!.Contents.Value, StringComparison.Ordinal);

        int customOff = hoverPageRavia.IndexOf(":TicketCode", StringComparison.Ordinal) + 3;
        LspHover? customHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(customOff), workspace, CancellationToken.None);
        Assert.NotNull(customHover);
        Assert.Contains("Custom `ISpanParsable<T>` constraint", customHover!.Contents.Value, StringComparison.Ordinal);

        int unresolvedOff = hoverPageRavia.IndexOf(":NoSuchType", StringComparison.Ordinal) + 3;
        LspHover? unresolvedHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(unresolvedOff), workspace, CancellationToken.None);
        Assert.NotNull(unresolvedHover);
        Assert.Contains("Unresolved route constraint", unresolvedHover!.Contents.Value, StringComparison.Ordinal);

        // 5. Hover on malformed `@page "/broken/{Bad?}"` reports parse error markdown.
        int brokenOff = hoverPageRavia.IndexOf("broken", StringComparison.Ordinal) + 2;
        LspHover? brokenHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(brokenOff), workspace, CancellationToken.None);
        Assert.NotNull(brokenHover);
        Assert.Contains("Invalid route template:", brokenHover!.Contents.Value, StringComparison.Ordinal);

        // 6. Hover with null snapshot falls back cleanly for custom constraint without crashing.
        using var nullWorkspace = new NullSnapshotWorkspace();
        LspHover? nullSnapHover = await RouteCompletionAndHoverHelper.TryBuildPageHoverAsync(doc, enumOff, nullWorkspace, CancellationToken.None);
        Assert.NotNull(nullSnapHover);
        Assert.Contains("Custom route constraint `TicketState`", nullSnapHover!.Contents.Value, StringComparison.Ordinal);

        // 7. Hover & definition outside `@page` or on a non-`@page` doc return null.
        OpenDocument nonPageDoc = store.Upsert(PositionMapper.FilePathToUri("/hover/Plain.ravia"), 1, "@namespace HoverApp\n<Col />\n");
        Assert.Null(await RouteCompletionAndHoverHelper.TryBuildPageHoverAsync(nonPageDoc, 5, workspace, CancellationToken.None));
        Assert.Null(RouteCompletionAndHoverHelper.TryResolvePageDefinition(nonPageDoc, 5, snapshot: null));

        // 8. Go-to-Definition: `{inheritedorg}` -> `Types.cs`, `:TicketState` -> `Types.cs`, `:TicketCode` -> `Types.cs`, `:guid` -> null, malformed -> null.
        LspLocation? inheritedDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(inheritedOff), workspace, CancellationToken.None);
        Assert.NotNull(inheritedDef);
        Assert.Equal(typesUri, inheritedDef!.Value.Uri);

        LspLocation? enumDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(enumOff), workspace, CancellationToken.None);
        Assert.NotNull(enumDef);
        Assert.Equal(typesUri, enumDef!.Value.Uri);

        LspLocation? customDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(customOff), workspace, CancellationToken.None);
        Assert.NotNull(customDef);
        Assert.Equal(typesUri, customDef!.Value.Uri);

        SemanticSnapshot? snap = await workspace.GetSemanticSnapshotAsync(doc, ct: CancellationToken.None);
        Assert.Null(RouteCompletionAndHoverHelper.TryResolvePageDefinition(doc, guidOff, snap));
        Assert.Null(RouteCompletionAndHoverHelper.TryResolvePageDefinition(doc, brokenOff, snap));
    }

    [Fact]
    public async Task RouteOptions_CompletionHoverDiagnostics_AndAnchorRangeFallbacks()
    {
        const string parentRavia = """
            @namespace OptLspApp
            @page "/projects"
            <Col />
            """;

        const string validChildRavia = """
            @namespace OptLspApp
            @page "/projects/{ProjectId:int}"
            @attribute [RouteOptions(ParentPath = "/projects", BranchId = "projects")]
            <Col />
            @code {
                [Parameter] public int ProjectId { get; set; }
            }
            """;

        // Missing ParentPath target (AttributeDirective anchor on line 2).
        const string badOptionsRavia = """
            @namespace OptLspApp
            @page "/bad-opt"
            @attribute [RouteOptions(ParentPath = "/non-existent-parent")]
            <Col />
            """;

        // Unsupported query type on [Parameter, SupplyParameterFromQuery] (CodeProperty anchor on line 4).
        const string badQueryPropRavia = """
            @namespace OptLspApp
            @page "/bad-query-prop"
            <Col />
            @code {
                [Parameter, SupplyParameterFromQuery] public object? BadQueryProp { get; set; }
            }
            """;

        // Placeholder case mismatch in ParentPath (`{ProjectId}` vs `{projectId}`)
        const string placeholderMismatchRavia = """
            @namespace OptLspApp
            @page "/projects/{projectId:int}/tasks/{taskId:int}"
            @attribute [RouteOptions(ParentPath = "/projects/{ProjectId}")]
            <Col />
            @code {
                [Parameter] public int projectId { get; set; }
                [Parameter] public int taskId { get; set; }
            }
            """;

        // Ambiguous constructor triggers Component anchor fallback -> anchored to Pages[0].Span!
        const string ambiguousCtorRavia = """
            @namespace OptLspApp
            @page "/amb-ctor"
            <Col />
            @code {
                public AmbCtorPage(string a) { }
                public AmbCtorPage(int b) { }
            }
            """;

        var peerFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/ravia-opt-test/ProjectsPage.ravia"] = parentRavia,
            ["/ravia-opt-test/ValidChildPage.ravia"] = validChildRavia,
        };

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: EmptyCsFiles,
            inMemoryPeerRaviaFiles: peerFiles);
        var store = new DocumentStore();

        // 1. Valid `[RouteOptions(ParentPath = "/projects", BranchId = "projects")]`: zero errors + hover over ParentPath resolves Roslyn symbol!
        OpenDocument validChildDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/ValidChildPage.ravia"), 1, validChildRavia);
        List<LspDiagnostic> validDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(validChildDoc, workspace, CancellationToken.None);
        Assert.DoesNotContain(validDiags, d => d.Severity == 1);

        int parentPropOff = validChildRavia.IndexOf("ParentPath", StringComparison.Ordinal) + 3;
        LspHover? parentPropHover = await NavigationAndHoverHandler.HandleHoverAsync(validChildDoc, validChildDoc.Positions.GetPosition(parentPropOff), workspace, CancellationToken.None);
        Assert.NotNull(parentPropHover);
        Assert.Contains("ParentPath", parentPropHover!.Contents.Value, StringComparison.Ordinal);

        // 2. Hover over `RouteOptions` attribute name & completion inside `@attribute [RouteOpt` offers `RouteOptionsAttribute`.
        int routeOptOff = validChildRavia.IndexOf("RouteOptions", StringComparison.Ordinal) + 3;
        LspHover? routeOptHover = await NavigationAndHoverHandler.HandleHoverAsync(validChildDoc, validChildDoc.Positions.GetPosition(routeOptOff), workspace, CancellationToken.None);
        Assert.NotNull(routeOptHover);
        Assert.Contains("RouteOptionsAttribute", routeOptHover!.Contents.Value, StringComparison.Ordinal);

        string attrCompText = validChildRavia.Replace("[RouteOptions(ParentPath = \"/projects\", BranchId = \"projects\")]", "[RouteOpt]", StringComparison.Ordinal);
        OpenDocument attrCompDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/AttrCompPage.ravia"), 1, attrCompText);
        int attrCompOff = attrCompText.IndexOf("[RouteOpt", StringComparison.Ordinal) + "[RouteOpt".Length;
        LspCompletionList attrComp = await CompletionHandler.HandleAsync(attrCompDoc, attrCompDoc.Positions.GetPosition(attrCompOff), workspace, CancellationToken.None);
        Assert.Contains(attrComp.Items, i => i.Label == "RouteOptionsAttribute");

        // 3. Diagnostics on bad ParentPath (AttributeDirective anchor) & CodeProperty anchor ([Parameter, SupplyParameterFromQuery]).
        OpenDocument badOptDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/BadOptPage.ravia"), 1, badOptionsRavia);
        List<LspDiagnostic> badOptDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badOptDoc, workspace, CancellationToken.None);
        Assert.Contains(badOptDiags, d => d.Code == "RAV061" && d.Message.Contains("/non-existent-parent", StringComparison.Ordinal) && d.Range.Start.Line == 2);

        OpenDocument badPropDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/BadQueryPropPage.ravia"), 1, badQueryPropRavia);
        List<LspDiagnostic> badPropDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badPropDoc, workspace, CancellationToken.None);
        Assert.Contains(badPropDiags, d => d.Code == "RAV061" && d.Message.Contains("BadQueryProp", StringComparison.Ordinal) && d.Range.Start.Line == 4);

        OpenDocument mismatchDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/MismatchPage.ravia"), 1, placeholderMismatchRavia);
        List<LspDiagnostic> mismatchDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(mismatchDoc, workspace, CancellationToken.None);
        Assert.Contains(mismatchDiags, d => d.Code == "RAV061" && d.Message.Contains("exact case", StringComparison.Ordinal) && d.Range.Start.Line == 2);

        OpenDocument ambDoc = store.Upsert(PositionMapper.FilePathToUri("/ravia-opt-test/AmbCtorPage.ravia"), 1, ambiguousCtorRavia);
        List<LspDiagnostic> ambDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(ambDoc, workspace, CancellationToken.None);
        Assert.Contains(ambDiags, d => d.Code == "RAV031" && d.Range.Start.Line == 1);
    }

    [Fact]
    public async Task CollectRouteAndNavigationLiteralDiagnostics_CoversNonPageSiblingReferencedAssemblyManualMapAndAllNavApis()
    {
        const string supportCs = """
            using Ravia.Navigation;
            namespace NavDiagApp;

            public static class OuterScope
            {
                public enum NestedStatus { Ready = 0, Done = 1 }
            }

            public static class ManualRegistrar
            {
                public static void Register(RouteRegistry reg)
                {
                    reg.Map("/manual-sibling", static _ => new SiblingPage());
                }
            }
            """;

        const string siblingPageRavia = """
            @namespace NavDiagApp
            @page "/orders/{OrderId:int}/{Status:OuterScope.NestedStatus}"
            <Col />
            @code {
                [Parameter] public int OrderId { get; set; }
                [Parameter] public OuterScope.NestedStatus Status { get; set; }
            }
            """;

        // NON-@page component referencing sibling @page, referenced assembly route, manual Map, and ALL nav APIs!
        const string nonPageCallerRavia = """
            @namespace NavDiagApp
            @using System.Threading.Tasks
            @using Ravia.Navigation
            <Col />
            @code {
                [CascadingParameter] public INavigator? Nav { get; set; }

                private async Task ExerciseAsync(NavigationController ctrl, ShellNavigationController shell, RouteRegistry reg)
                {
                    // Valid routes (sibling @page, referenced assembly Ravia.Route, manual RouteRegistry.Map, default ctor arg):
                    Nav?.Push("/orders/42/Ready");
                    Nav?.Replace("/ext/99");
                    _ = await Nav!.PushAsync<int>("/manual-sibling");
                    _ = await Nav!.TryReplaceAsync("/orders/7/Done?tab=1");
                    ctrl.ResetTo("/ext/1");
                    _ = new NavigationController(reg);
                    _ = new NavigationController(reg, "/orders/10/Ready");
                    _ = new ShellBranch("orders", "/orders/10/Ready");
                    _ = await shell.NavigateDeepLinkAsync("/ext/5");

                    // Invalid routes (unknown route, wrong int param, wrong nested enum, wrong referenced assembly param, bad ctors):
                    Nav?.Push("/unknown-nowhere");
                    Nav?.Replace("/orders/not-an-int/Ready");
                    _ = await Nav!.PushAsync<int>("/orders/42/InvalidStatus");
                    _ = await Nav!.TryReplaceAsync("/ext/not-an-int");
                    ctrl.ResetTo("/bad-reset");
                    _ = new NavigationController(reg, "/bad-nav-ctor");
                    _ = new ShellBranch("bad", "/bad-shell-ctor");
                    _ = await shell.NavigateDeepLinkAsync("/bad-deeplink");
                }
            }
            """;

        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/nav/Support.cs"] = supportCs,
        };
        var peerFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/nav/SiblingPage.ravia"] = siblingPageRavia,
        };

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value, ReferencedRouteLibRef.Value },
            inMemoryCsFiles: csFiles,
            inMemoryPeerRaviaFiles: peerFiles);
        var store = new DocumentStore();
        OpenDocument callerDoc = store.Upsert(PositionMapper.FilePathToUri("/nav/SidebarWidget.ravia"), 1, nonPageCallerRavia);

        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(callerDoc, workspace, CancellationToken.None);
        List<LspDiagnostic> rav061 = diags.Where(d => d.Code == "RAV061").ToList();

        Assert.Equal(8, rav061.Count);
        Assert.Contains(rav061, d => d.Message.Contains("/unknown-nowhere", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/orders/not-an-int/Ready", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/orders/42/InvalidStatus", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/ext/not-an-int", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/bad-reset", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/bad-nav-ctor", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/bad-shell-ctor", StringComparison.Ordinal));
        Assert.Contains(rav061, d => d.Message.Contains("/bad-deeplink", StringComparison.Ordinal));

        // Early exits: null snapshot, compilation without Ravia.Navigation, or zero @page routes anywhere.
        var emptyList = new List<LspDiagnostic>();
        RouteCompletionAndHoverHelper.CollectRouteDiagnostics(callerDoc, snapshot: null, emptyList, CancellationToken.None);
        Assert.Empty(emptyList);

        using var noNavWorkspace = new DirectCompilationWorkspace(inMemoryCsFiles: EmptyCsFiles);
        OpenDocument plainDoc = store.Upsert(PositionMapper.FilePathToUri("/nav/PlainNoNav.ravia"), 1, "@namespace PlainNs\n<Col />\n");
        SemanticSnapshot? noNavSnap = await noNavWorkspace.GetSemanticSnapshotAsync(plainDoc, ct: CancellationToken.None);
        RouteCompletionAndHoverHelper.CollectRouteDiagnostics(plainDoc, noNavSnap, emptyList, CancellationToken.None);
        Assert.Empty(emptyList);

        using var zeroPagesWorkspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: EmptyCsFiles);
        OpenDocument zeroPagesDoc = store.Upsert(PositionMapper.FilePathToUri("/nav/ZeroPages.ravia"), 1, """
            @namespace ZeroPagesNs
            @using Ravia.Navigation
            <Col />
            @code {
                private void Go(INavigator nav) => nav.Push("/anything-when-no-pages");
            }
            """);
        List<LspDiagnostic> zeroPageDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(zeroPagesDoc, zeroPagesWorkspace, CancellationToken.None);
        Assert.DoesNotContain(zeroPageDiags, d => d.Code == "RAV061");
    }

    [Fact]
    public void VirtualCSharpProjector_PageRouting_ProjectsExactMembersAndVerifiedCustomConstraintsOnly()
    {
        // 1. Non-@page component omits __RaviaIdePageBindings().
        const string plainSrc = "@namespace ProjApp\n<Col />\n";
        RazorDocumentModel plainParsed = RazorParser.Parse("/proj/Plain.ravia", plainSrc, "ProjApp", "/proj");
        ProjectedDocument plainProj = VirtualCSharpProjector.Project(plainParsed, plainSrc);
        Assert.DoesNotContain("__RaviaIdePageBindings", plainProj.ProjectedCode, StringComparison.Ordinal);

        // 2. @page with exact-cased @code prop, case-mismatched prop, verified custom constraint, unverified custom constraint,
        //    built-in constraint, and a malformed @page directive.
        const string pageSrc = """
            @namespace ProjApp
            @page "/items/{ExactId:int}/{wrongCase:int}/{Kind:VerifiedEnum}/{Other:UnverifiedType}"
            @page "/bad/{Opt?}"
            <Col />
            @code {
                [Parameter] public int ExactId { get; set; }
                [Parameter] public int WrongCase { get; set; }
                [Parameter] public VerifiedEnum Kind { get; set; }
                [Parameter] public string Other { get; set; } = string.Empty;
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/proj/ItemPage.ravia", pageSrc, "ProjApp", "/proj");
        var verifiedConstraints = new HashSet<string>(StringComparer.Ordinal) { "VerifiedEnum" };
        ProjectedDocument proj = VirtualCSharpProjector.Project(
            parsed,
            pageSrc,
            resolvedCustomConstraints: verifiedConstraints);

        Assert.Contains("private void __RaviaIdePageBindings()", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_ = this.ExactId;", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_ = this.Kind;", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("_ = this.wrongCase;", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_ = typeof(VerifiedEnum);", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(UnverifiedType)", proj.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(int)", proj.ProjectedCode, StringComparison.Ordinal);

        // Bidirectional span mapping works for both exact member and verified custom constraint.
        int exactRaviaOff = pageSrc.IndexOf("ExactId", StringComparison.Ordinal);
        Assert.True(proj.SpanMap.TryMapRaviaToProjected(exactRaviaOff, out int exactProjOff));
        Assert.Equal("ExactId", proj.ProjectedCode.Substring(exactProjOff, "ExactId".Length));

        int enumRaviaOff = pageSrc.IndexOf("VerifiedEnum", StringComparison.Ordinal);
        Assert.True(proj.SpanMap.TryMapRaviaToProjected(enumRaviaOff, out int enumProjOff));
        Assert.Equal("VerifiedEnum", proj.ProjectedCode.Substring(enumProjOff, "VerifiedEnum".Length));
    }

    [Fact]
    public async Task ProjectedCodeEnumDefinition_AndDirectRouteTemplateParserEqualityAndEdgeBranches()
    {
        // 1. Go-to-Definition on a custom enum declared inside `@code` maps projected span back to `.ravia` URI!
        const string localEnumPage = """
            @namespace LocalDefApp
            @page "/local/{State:LocalState}"
            <Col />
            @code {
                public enum LocalState { Idle = 0, Busy = 1 }
                [Parameter] public LocalState State { get; set; }
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: EmptyCsFiles);
        var store = new DocumentStore();
        string pageUri = PositionMapper.FilePathToUri("/ravia-local-def/LocalEnumPage.ravia");
        OpenDocument doc = store.Upsert(pageUri, 1, localEnumPage);

        int constraintOff = localEnumPage.IndexOf(":LocalState", StringComparison.Ordinal) + 3;
        LspLocation? localDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(constraintOff), workspace, CancellationToken.None);
        Assert.NotNull(localDef);
        Assert.Equal(pageUri, localDef!.Value.Uri);
        Assert.Equal(4, localDef.Value.Range.Start.Line);

        // 2. Direct RouteTemplateParser & RouteDiscovery helper branch coverage (InternalsVisibleTo from Ravia.Compiler).
        Assert.True(RouteTemplateParser.TryParse("/nested/{Mode:MyNs.Outer+Mode}", out ParsedRouteTemplate? nested, out _, allowNestedMetadataSeparator: true));
        Assert.NotNull(nested);
        RouteTemplateSegment segA = nested!.Segments[1];
        RouteTemplateSegment segB = new("Mode", true, "MyNs.Outer+Mode", segA.RawOffset, segA.NameOffset, segA.NameLength, segA.ConstraintOffset, segA.ConstraintLength);
        Assert.True(segA.Equals(segB));
        Assert.True(segA.Equals((object)segB));
        Assert.False(segA.Equals(nested.Segments[0]));
        Assert.False(segA.Equals("other"));
        Assert.Equal(segA.GetHashCode(), segB.GetHashCode());

        Assert.False(RouteTemplateParser.TryValidateSegmentConstraints(nested, new[] { "only-one" }, null, out string? countErr));
        Assert.Contains("expected 2 path segments", countErr!, StringComparison.Ordinal);
        Assert.True(RouteTemplateParser.TryValidateSegmentConstraints(nested, new[] { "nested", "Ok" }, (_, v) => v == "Ok", out _));
        Assert.False(RouteTemplateParser.TryValidateSegmentConstraints(nested, new[] { "nested", "No" }, (_, v) => v == "Ok", out string? customErr));
        Assert.Contains("does not satisfy constraint", customErr!, StringComparison.Ordinal);

        Assert.Null(RouteTemplateParser.FindClosestRouteSuggestion("", new[] { nested }));
        Assert.Null(RouteTemplateParser.FindClosestRouteSuggestion("/nested/a", Array.Empty<ParsedRouteTemplate>()));
        Assert.Equal("Ravia.Generated", RouteDiscovery.ResolveRoutesNamespace(null, null, null));
        Assert.Equal("Ravia.Generated", RouteDiscovery.ResolveRoutesNamespace("...", null, null));
    }

    private sealed class NullSnapshotWorkspace : IRoslynWorkspace
    {
        public Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default) =>
            Task.FromResult<SemanticSnapshot?>(null);

        public void InvalidateFile(string filePath) { }

        public void Dispose() { }
    }

    private static MetadataReference BuildNavigationStubReference()
    {
        const string stubCode = """
            #nullable enable
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Ravia.Navigation
            {
                public enum NavTransitionKind { Auto = 0, None = 1 }
                public readonly record struct RouteOptions(string? ParentPath = null, string? BranchId = null);
                public readonly struct RouteParam
                {
                    public readonly string Name;
                    public readonly string Value;
                    public RouteParam(string name, string value) { Name = name; Value = value; }
                }
                public readonly struct RouteParams
                {
                    public ReadOnlySpan<RouteParam> Span => ReadOnlySpan<RouteParam>.Empty;
                    public bool TryGetString(string name, out string value) { value = string.Empty; return false; }
                }
                public interface IRouteModule { void RegisterRoutes(RouteRegistry registry); }
                public sealed class RouteRegistry
                {
                    public RouteRegistry Map(string pattern, Func<RouteParams, Ravia.RaviaComponent> factory, RouteOptions options = default) => this;
                    public RouteRegistry Map(string pattern, Func<RouteParams, IServiceProvider, Ravia.RaviaComponent> factory, RouteOptions options = default) => this;
                    public RouteRegistry MapModule(IRouteModule module) => this;
                }
                public interface INavigator
                {
                    void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto);
                    ValueTask<TResult?> PushAsync<TResult>(string path, NavTransitionKind transition = NavTransitionKind.Auto);
                    void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto);
                    ValueTask<bool> TryReplaceAsync(string path, NavTransitionKind transition = NavTransitionKind.Auto, CancellationToken ct = default);
                }
                public sealed class NavigationController : INavigator
                {
                    public NavigationController(RouteRegistry registry, string? initialPath = null) { }
                    public void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto) { }
                    public ValueTask<TResult?> PushAsync<TResult>(string path, NavTransitionKind transition = NavTransitionKind.Auto) => ValueTask.FromResult<TResult?>(default);
                    public void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto) { }
                    public ValueTask<bool> TryReplaceAsync(string path, NavTransitionKind transition = NavTransitionKind.Auto, CancellationToken ct = default) => ValueTask.FromResult(true);
                    public void ResetTo(string path, NavTransitionKind transition = NavTransitionKind.None) { }
                }
                public readonly record struct ShellBranch(string Id, string InitialPath);
                public sealed class ShellNavigationController
                {
                    public ValueTask<bool> NavigateDeepLinkAsync(string path, NavTransitionKind transition = NavTransitionKind.Auto, CancellationToken ct = default) => ValueTask.FromResult(true);
                }
            }
            """;

        return CompileStubAssembly("Ravia.Navigation", stubCode);
    }

    private static MetadataReference BuildReferencedRouteLibReference()
    {
        const string libCode = """
            [assembly: System.Reflection.AssemblyMetadata("Ravia.RouteModule", "global::ExtRouteLib.GeneratedRouteModule")]
            [assembly: System.Reflection.AssemblyMetadata("Ravia.Route", "/ext/{Id:int}")]
            namespace ExtRouteLib
            {
                public static class Marker { }
            }
            """;

        return CompileStubAssembly("ExtRouteLib", libCode);
    }

    private static MetadataReference CompileStubAssembly(string assemblyName, string source)
    {
        var refs = new List<MetadataReference>();
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fn = Path.GetFileName(dll);
                if (fn.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase))
                {
                    refs.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        refs.Add(MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location));

        var comp = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)) },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var res = comp.Emit(ms);
        Assert.True(res.Success, string.Join("\n", res.Diagnostics));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }
}
