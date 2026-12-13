using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

/// <summary>
/// Discovers, validates, and resolves all <c>@page</c> directives across a compilation (including
/// code-behind partials, <c>@inherits</c> base classes across assemblies, <c>[SupplyParameterFromQuery]</c>,
/// <c>[RouteOptions]</c>, Constructor DI, structural duplicates, and <c>ParentPath</c> cycles).
/// </summary>
internal static partial class RouteDiscovery
{
    internal const string ParameterAttrMetadataName = "Ravia.ParameterAttribute";
    internal const string QueryAttrMetadataName = "Ravia.SupplyParameterFromQueryAttribute";
    internal const string RouteOptionsAttrMetadataName = "Ravia.RouteOptionsAttribute";
    internal const string RaviaScopedAttrMetadataName = "Ravia.RaviaScopedAttribute";
    internal const string RaviaActivatorAttrMetadataName = "Ravia.RaviaActivatorAttribute";
    internal const string FlagsAttrMetadataName = "System.FlagsAttribute";
    internal const string AssemblyMetadataAttrName = "System.Reflection.AssemblyMetadataAttribute";

    internal static readonly SymbolDisplayFormat GlobalFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    public static RouteCompilationModel Discover(
        Compilation compilation,
        EquatableArray<PageComponentInput> pageInputs,
        string? explicitRoutesNamespace,
        string? rootNamespace,
        CancellationToken ct,
        bool forOpenPagePartialSynthesis = false)
    {
        CollectReferencedAssemblyRoutingMetadata(
            compilation,
            ct,
            out List<ParsedRouteTemplate> referencedRoutes,
            out List<string> referencedModules);

        if (pageInputs.IsEmpty && referencedModules.Count == 0)
        {
            return RouteCompilationModel.Empty;
        }

        string routesNamespace = ResolveRoutesNamespace(explicitRoutesNamespace, rootNamespace, compilation.AssemblyName);
        var diagnostics = new List<RouteDiagnosticModel>();

        INamedTypeSymbol? routeRegistrySym = compilation.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry");
        if (routeRegistrySym is null)
        {
            if (!pageInputs.IsEmpty)
            {
                for (int i = 0; i < pageInputs.Length; i++)
                {
                    PageComponentInput p = pageInputs[i];
                    string subject = p.PageTemplates.IsEmpty ? p.ComponentName : p.PageTemplates[0];
                    diagnostics.Add(new RouteDiagnosticModel(
                        "RAV061",
                        p.FilePath,
                        RouteDiagnosticAnchorKind.PageDirective,
                        anchorIndex: 0,
                        anchorText: subject,
                        explicitSpan: default,
                        subject,
                        "'@page' requires a reference to 'Ravia.Navigation' ('Ravia.Navigation.RouteRegistry' was not found in this compilation)."));
                }

                return new RouteCompilationModel(
                    routesNamespace,
                    isModulePublic: false,
                    isRoutesClassPublic: false,
                    routes: EquatableArray<ResolvedPageRoute>.Empty,
                    referencedRouteModules: EquatableArray<string>.Empty,
                    diagnostics: EquatableArray<RouteDiagnosticModel>.FromList(diagnostics));
            }

            return RouteCompilationModel.Empty;
        }

        // Sort page inputs deterministically so RouteId, duplicate reporting, and Routes.* output are order-independent.
        var sortedInputs = new List<PageComponentInput>(pageInputs.Length);
        for (int i = 0; i < pageInputs.Length; i++)
        {
            sortedInputs.Add(pageInputs[i]);
        }

        sortedInputs.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Namespace, b.Namespace);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.ComponentName, b.ComponentName);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.FilePath, b.FilePath);
        });

        var pendingRoutes = new List<PendingRouteCandidate>(sortedInputs.Count * 2);
        var seenStructuralKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < referencedRoutes.Count; i++)
        {
            if (!seenStructuralKeys.ContainsKey(referencedRoutes[i].StructuralKey))
            {
                seenStructuralKeys[referencedRoutes[i].StructuralKey] = referencedRoutes[i].RawTemplate;
            }
        }

        for (int i = 0; i < sortedInputs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            ProcessPageComponent(
                compilation,
                sortedInputs[i],
                seenStructuralKeys,
                pendingRoutes,
                diagnostics,
                ct);
        }

        // Validate ParentPath target existence & HasCycleFromRoute cycle parity across ALL valid routes + referenced routes.
        // Skip cross-file ParentPath validation during single-file open-tab Routes.* partial synthesis in MsBuildRoslynWorkspace.
        if (!forOpenPagePartialSynthesis)
        {
            ValidateParentPathsAndCycles(pendingRoutes, referencedRoutes, diagnostics);
        }

        // Filter out routes invalidated during parent/cycle validation.
        var validCandidates = new List<PendingRouteCandidate>(pendingRoutes.Count);
        for (int i = 0; i < pendingRoutes.Count; i++)
        {
            if (!pendingRoutes[i].Invalidated)
            {
                validCandidates.Add(pendingRoutes[i]);
            }
        }

        // Assign deterministic Routes.* builder method names (handling cross-namespace and same-component overload collisions).
        List<ResolvedPageRoute> resolvedRoutes = FinalizeBuilderNamesAndBuildModels(validCandidates);

        bool isModulePublic = false;
        bool isRoutesClassPublic = false;
        for (int i = 0; i < resolvedRoutes.Count; i++)
        {
            if (resolvedRoutes[i].IsComponentPublic) isModulePublic = true;
            if (resolvedRoutes[i].IsBuilderPublic) isRoutesClassPublic = true;
        }

        return new RouteCompilationModel(
            routesNamespace,
            isModulePublic,
            isRoutesClassPublic,
            EquatableArray<ResolvedPageRoute>.FromList(resolvedRoutes),
            EquatableArray<string>.FromList(referencedModules),
            EquatableArray<RouteDiagnosticModel>.FromList(diagnostics));
    }

    private static void ProcessPageComponent(
        Compilation compilation,
        PageComponentInput input,
        Dictionary<string, string> seenStructuralKeys,
        List<PendingRouteCandidate> pendingRoutes,
        List<RouteDiagnosticModel> diagnostics,
        CancellationToken ct)
    {
        string fullTypeName = string.IsNullOrEmpty(input.Namespace)
            ? input.ComponentName
            : input.Namespace + "." + input.ComponentName;
        string globalTypeName = "global::" + fullTypeName;

        INamedTypeSymbol? componentSymbol = compilation.GetTypeByMetadataName(fullTypeName);
        if (componentSymbol is null && !input.TypeParamNames.IsEmpty)
        {
            componentSymbol = compilation.GetTypeByMetadataName(fullTypeName + "`" + input.TypeParamNames.Length.ToString(CultureInfo.InvariantCulture));
        }

        // Reject generic, abstract/static, inaccessible, or [RaviaScoped] @page components.
        if (!input.TypeParamNames.IsEmpty || (componentSymbol is not null && componentSymbol.IsGenericType))
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV061",
                input.FilePath,
                RouteDiagnosticAnchorKind.PageDirective,
                0,
                input.PageTemplates[0],
                default,
                fullTypeName,
                "generic '@typeparam' components cannot declare '@page' routes."));
            return;
        }

        if (componentSymbol is not null && (componentSymbol.IsAbstract || componentSymbol.IsStatic))
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV061",
                input.FilePath,
                RouteDiagnosticAnchorKind.PageDirective,
                0,
                input.PageTemplates[0],
                default,
                fullTypeName,
                "'@page' component must be a concrete, non-abstract, non-static class."));
            return;
        }

        bool isComponentPublic = true;
        if (componentSymbol is not null)
        {
            if (componentSymbol.DeclaredAccessibility == Accessibility.Internal)
            {
                isComponentPublic = false;
            }
            else if (componentSymbol.DeclaredAccessibility != Accessibility.Public)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    0,
                    input.PageTemplates[0],
                    default,
                    fullTypeName,
                    "'@page' component must be 'public' or 'internal'."));
                return;
            }
        }

        if (IsComponentRaviaScoped(input, componentSymbol, compilation, out int scopedAttrIndex))
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV061",
                input.FilePath,
                scopedAttrIndex >= 0 ? RouteDiagnosticAnchorKind.AttributeDirective : RouteDiagnosticAnchorKind.PageDirective,
                scopedAttrIndex >= 0 ? scopedAttrIndex : 0,
                "RaviaScoped",
                default,
                fullTypeName,
                "'[RaviaScoped]' is not supported on '@page' route components because NavHost does not open a per-route child DI scope; place '[RaviaScoped]' on a child component inside the page instead."));
            return;
        }

        // Resolve Constructor DI (reusing RAV031 / RAV032 rules).
        ConstructorDiDescriptor ctorDi = ExtractConstructorDi(input, componentSymbol, compilation, ct);
        if (ctorDi.Status is DiConstructorStatus.AmbiguousMultipleCtors or DiConstructorStatus.AmbiguousMultipleActivators)
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV031",
                input.FilePath,
                RouteDiagnosticAnchorKind.Component,
                0,
                input.ComponentName,
                default,
                input.ComponentName,
                ctorDi.ErrorDetail ?? "multiple accessible constructors"));
            return;
        }

        if (ctorDi.Status == DiConstructorStatus.UnsupportedParameterModifier)
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV032",
                input.FilePath,
                RouteDiagnosticAnchorKind.Component,
                0,
                input.ComponentName,
                default,
                input.ComponentName,
                ctorDi.ErrorDetail ?? "parameter"));
            return;
        }

        // Collect all [Parameter] and [SupplyParameterFromQuery] properties from symbols + @code.
        List<DiscoveredPageProperty> properties = CollectPageProperties(input, componentSymbol, compilation, ct);

        // Validate [SupplyParameterFromQuery] properties and build query parameter list.
        var queryParams = new List<BoundQueryParam>();
        var queryKeyToProp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool queryValid = true;
        for (int p = 0; p < properties.Count; p++)
        {
            DiscoveredPageProperty prop = properties[p];
            if (!prop.HasSupplyFromQuery)
            {
                continue;
            }

            if (!prop.HasParameterAttribute)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    prop.DeclaringFilePath ?? input.FilePath,
                    prop.ExplicitSpan.Length > 0 ? RouteDiagnosticAnchorKind.ExplicitSpan : RouteDiagnosticAnchorKind.CodeProperty,
                    0,
                    prop.Name,
                    prop.ExplicitSpan,
                    prop.Name,
                    "property with '[SupplyParameterFromQuery]' must also be annotated with '[Parameter]'."));
                queryValid = false;
                continue;
            }

            if (!prop.IsWritable)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    prop.DeclaringFilePath ?? input.FilePath,
                    prop.ExplicitSpan.Length > 0 ? RouteDiagnosticAnchorKind.ExplicitSpan : RouteDiagnosticAnchorKind.CodeProperty,
                    0,
                    prop.Name,
                    prop.ExplicitSpan,
                    prop.Name,
                    prop.NonWritableReason ?? "query parameter property must declare an accessible non-init setter."));
                queryValid = false;
                continue;
            }

            if (prop.ValueKind == RouteParamValueKind.Unsupported)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    prop.DeclaringFilePath ?? input.FilePath,
                    prop.ExplicitSpan.Length > 0 ? RouteDiagnosticAnchorKind.ExplicitSpan : RouteDiagnosticAnchorKind.CodeProperty,
                    0,
                    prop.Name,
                    prop.ExplicitSpan,
                    prop.Name,
                    $"unsupported query parameter type '{prop.DisplayTypeName}'; supported types are string, bool, enums, built-in primitives/Guid/Date/Time, Nullable<T>, and custom ISpanParsable<T>."));
                queryValid = false;
                continue;
            }

            string effectiveKey = !string.IsNullOrWhiteSpace(prop.ExplicitQueryName)
                ? prop.ExplicitQueryName!.Trim()
                : ToCamelCase(prop.Name);

            if (queryKeyToProp.TryGetValue(effectiveKey, out string? existingProp))
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    prop.DeclaringFilePath ?? input.FilePath,
                    prop.ExplicitSpan.Length > 0 ? RouteDiagnosticAnchorKind.ExplicitSpan : RouteDiagnosticAnchorKind.CodeProperty,
                    0,
                    prop.Name,
                    prop.ExplicitSpan,
                    effectiveKey,
                    $"duplicate query parameter key '{effectiveKey}' (conflicts with property '{existingProp}' on '{input.ComponentName}'; query keys are matched case-insensitively)."));
                queryValid = false;
                continue;
            }

            queryKeyToProp[effectiveKey] = prop.Name;
            queryParams.Add(new BoundQueryParam(
                queryKey: effectiveKey,
                propertyName: prop.Name,
                builderParamName: ToCamelCase(prop.Name),
                underlyingTypeName: prop.UnderlyingGlobalTypeName,
                isValueType: prop.IsValueType,
                isNullableValueType: prop.IsNullableValueType,
                isFlagsEnum: prop.IsFlagsEnum,
                isPublicType: prop.IsPublicType,
                valueKind: prop.ValueKind,
                formatKind: prop.FormatKind));
        }

        // Parse all @page directives on this component.
        var parsedPages = new List<(int Index, string RawTemplate, ParsedRouteTemplate Parsed)>(input.PageTemplates.Length);
        for (int p = 0; p < input.PageTemplates.Length; p++)
        {
            string raw = input.PageTemplates[p];
            if (!RouteTemplateParser.TryParse(raw, out ParsedRouteTemplate? parsed, out string? parseError) || parsed is null)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    p,
                    raw,
                    default,
                    raw,
                    parseError ?? "invalid route template."));
                continue;
            }

            parsedPages.Add((p, raw, parsed));
        }

        if (parsedPages.Count == 0)
        {
            return;
        }

        // Collect and validate [RouteOptions(...)] attributes on this component.
        List<ParsedRouteOptionsEntry> routeOptionsEntries = CollectRouteOptions(input, componentSymbol, compilation, diagnostics);

        // Validate Pattern matching & duplicate [RouteOptions] targeting.
        ParsedRouteOptionsEntry? defaultOptions = null;
        var patternOptions = new Dictionary<string, ParsedRouteOptionsEntry>(StringComparer.Ordinal);
        for (int o = 0; o < routeOptionsEntries.Count; o++)
        {
            ParsedRouteOptionsEntry entry = routeOptionsEntries[o];
            if (entry.HasParseError)
            {
                continue;
            }

            if (string.IsNullOrEmpty(entry.NormalizedPattern))
            {
                if (defaultOptions.HasValue)
                {
                    diagnostics.Add(new RouteDiagnosticModel(
                        "RAV061",
                        entry.FilePath,
                        entry.AnchorKind,
                        entry.AnchorIndex,
                        "RouteOptions",
                        entry.ExplicitSpan,
                        fullTypeName,
                        "duplicate default '[RouteOptions]' without 'Pattern'; specify 'Pattern = \"...\"' when attaching distinct options to multiple '@page' routes."));
                    continue;
                }

                defaultOptions = entry;
            }
            else
            {
                bool matchesAnyPage = false;
                for (int p = 0; p < parsedPages.Count; p++)
                {
                    if (string.Equals(parsedPages[p].Parsed.NormalizedRegistryPattern, entry.NormalizedPattern, StringComparison.Ordinal))
                    {
                        matchesAnyPage = true;
                        break;
                    }
                }

                if (!matchesAnyPage)
                {
                    diagnostics.Add(new RouteDiagnosticModel(
                        "RAV061",
                        entry.FilePath,
                        entry.AnchorKind,
                        entry.AnchorIndex,
                        entry.RawPattern,
                        entry.ExplicitSpan,
                        entry.RawPattern!,
                        $"'[RouteOptions(Pattern = \"{entry.RawPattern}\")]' does not match any '@page' directive declared on '{input.ComponentName}'."));
                    continue;
                }

                if (patternOptions.ContainsKey(entry.NormalizedPattern!))
                {
                    diagnostics.Add(new RouteDiagnosticModel(
                        "RAV061",
                        entry.FilePath,
                        entry.AnchorKind,
                        entry.AnchorIndex,
                        entry.RawPattern,
                        entry.ExplicitSpan,
                        entry.RawPattern!,
                        $"duplicate '[RouteOptions]' targeting pattern '{entry.RawPattern}' on '{input.ComponentName}'."));
                    continue;
                }

                patternOptions[entry.NormalizedPattern!] = entry;
            }
        }

        if (!queryValid)
        {
            return;
        }

        // Bind each valid @page directive on this component.
        for (int p = 0; p < parsedPages.Count; p++)
        {
            (int pageIndex, string rawTemplate, ParsedRouteTemplate parsed) = parsedPages[p];

            // Cross-compilation structural duplicate detection.
            if (seenStructuralKeys.TryGetValue(parsed.StructuralKey, out string? conflictingRoute))
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    rawTemplate,
                    default,
                    rawTemplate,
                    $"duplicate route pattern conflicts structurally with '{conflictingRoute}' (both match '{parsed.StructuralKey}')."));
                continue;
            }

            if (!TryBindRouteParameters(
                input,
                componentSymbol,
                compilation,
                pageIndex,
                parsed,
                properties,
                queryKeyToProp,
                diagnostics,
                out List<BoundRouteParam> boundPathParams,
                out List<RouteSegmentEmitModel> segmentModels,
                out string canonicalMetadataTemplate))
            {
                continue;
            }

            // Resolve effective RouteOptions for this @page.
            ParsedRouteOptionsEntry? effectiveOpt = patternOptions.TryGetValue(parsed.NormalizedRegistryPattern, out ParsedRouteOptionsEntry specific)
                ? specific
                : defaultOptions;

            string? normalizedParentPath = null;
            ParsedRouteTemplate? parsedParent = null;
            string? branchId = null;
            bool parentOk = true;

            if (effectiveOpt.HasValue)
            {
                ParsedRouteOptionsEntry opt = effectiveOpt.Value;
                branchId = opt.BranchId;
                if (opt.ParsedParentPath is not null)
                {
                    parsedParent = opt.ParsedParentPath;
                    normalizedParentPath = opt.NormalizedParentPath;

                    if (string.Equals(normalizedParentPath, parsed.NormalizedRegistryPattern, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new RouteDiagnosticModel(
                            "RAV061",
                            opt.FilePath,
                            opt.AnchorKind,
                            opt.AnchorIndex,
                            opt.RawParentPath,
                            opt.ExplicitSpan,
                            opt.RawParentPath!,
                            $"route '{parsed.NormalizedRegistryPattern}' cannot declare itself as its own ParentPath."));
                        parentOk = false;
                    }
                    else if (!ValidateParentPlaceholders(parsed, parsedParent, out string? missingPlaceholder))
                    {
                        diagnostics.Add(new RouteDiagnosticModel(
                            "RAV061",
                            opt.FilePath,
                            opt.AnchorKind,
                            opt.AnchorIndex,
                            opt.RawParentPath,
                            opt.ExplicitSpan,
                            opt.RawParentPath!,
                            $"ParentPath '{normalizedParentPath}' references placeholder '{{{missingPlaceholder}}}' which is not present (exact case) in '{parsed.NormalizedRegistryPattern}'."));
                        parentOk = false;
                    }
                }
            }

            if (!parentOk)
            {
                continue;
            }

            seenStructuralKeys[parsed.StructuralKey] = rawTemplate;

            // Ensure builder parameter names do not collide between path params and query params on the same method.
            List<BoundQueryParam> adjustedQueryParams = DisambiguateBuilderParamNames(boundPathParams, queryParams);

            bool isBuilderPublic = isComponentPublic;
            for (int k = 0; k < boundPathParams.Count && isBuilderPublic; k++)
            {
                if (!boundPathParams[k].IsPublicType) isBuilderPublic = false;
            }

            for (int k = 0; k < adjustedQueryParams.Count && isBuilderPublic; k++)
            {
                if (!adjustedQueryParams[k].IsPublicType) isBuilderPublic = false;
            }

            pendingRoutes.Add(new PendingRouteCandidate(
                pageIndex: pageIndex,
                filePath: input.FilePath,
                @namespace: input.Namespace,
                componentName: input.ComponentName,
                componentFullTypeName: fullTypeName,
                componentGlobalTypeName: globalTypeName,
                isComponentPublic: isComponentPublic,
                isBuilderPublic: isBuilderPublic,
                parsedTemplate: parsed,
                canonicalMetadataTemplate: canonicalMetadataTemplate,
                normalizedParentPath: normalizedParentPath,
                parsedParentPath: parsedParent,
                parentOptionsSource: effectiveOpt,
                branchId: branchId,
                constructor: ctorDi,
                segments: segmentModels,
                pathParams: boundPathParams,
                queryParams: adjustedQueryParams));
        }
    }

    private static bool TryBindRouteParameters(
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation,
        int pageIndex,
        ParsedRouteTemplate parsed,
        List<DiscoveredPageProperty> properties,
        Dictionary<string, string> queryKeyToProp,
        List<RouteDiagnosticModel> diagnostics,
        out List<BoundRouteParam> boundPathParams,
        out List<RouteSegmentEmitModel> segmentModels,
        out string canonicalMetadataTemplate)
    {
        boundPathParams = new List<BoundRouteParam>();
        segmentModels = new List<RouteSegmentEmitModel>(parsed.Segments.Length);
        var metaBuilder = new StringBuilder(parsed.RawTemplate.Length + 16);

        if (parsed.Segments.IsEmpty)
        {
            canonicalMetadataTemplate = "/";
            return true;
        }

        var usedBuilderParamNames = new HashSet<string>(StringComparer.Ordinal);
        bool ok = true;

        for (int s = 0; s < parsed.Segments.Length; s++)
        {
            RouteTemplateSegment seg = parsed.Segments[s];
            if (!seg.IsParam)
            {
                segmentModels.Add(new RouteSegmentEmitModel(seg.Text, isParam: false, boundParamIndex: -1));
                metaBuilder.Append('/').Append(seg.Text);
                continue;
            }

            // Cross-property OrdinalIgnoreCase collision with ANY [SupplyParameterFromQuery] key (D4).
            if (queryKeyToProp.TryGetValue(seg.Text, out string? collidingQueryProp))
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    parsed.RawTemplate,
                    default,
                    parsed.RawTemplate,
                    $"route path parameter '{{{seg.Text}}}' collides (case-insensitively) with '[SupplyParameterFromQuery]' key on property '{collidingQueryProp}'; rename the path placeholder or set '[SupplyParameterFromQuery(Name = \"...\")]'."));
                ok = false;
                continue;
            }

            // Match [Parameter] property OrdinalIgnoreCase (rejecting case-only ambiguity).
            DiscoveredPageProperty? matched = null;
            int matchCount = 0;
            for (int p = 0; p < properties.Count; p++)
            {
                if (properties[p].HasParameterAttribute &&
                    string.Equals(properties[p].Name, seg.Text, StringComparison.OrdinalIgnoreCase))
                {
                    matched = properties[p];
                    matchCount++;
                }
            }

            if (matchCount == 0 || matched is null)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    parsed.RawTemplate,
                    default,
                    parsed.RawTemplate,
                    $"route parameter '{{{seg.Text}}}' has no matching '[Parameter]' property on '{input.ComponentName}'."));
                ok = false;
                continue;
            }

            if (matchCount > 1)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    parsed.RawTemplate,
                    default,
                    parsed.RawTemplate,
                    $"route parameter '{{{seg.Text}}}' is ambiguous across multiple '[Parameter]' properties differing only by case on '{input.ComponentName}'."));
                ok = false;
                continue;
            }

            if (!matched.IsWritable)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    parsed.RawTemplate,
                    default,
                    parsed.RawTemplate,
                    $"route parameter '{{{seg.Text}}}' binds to property '{matched.Name}' which is init-only or lacks an accessible setter."));
                ok = false;
                continue;
            }

            if (matched.ValueKind == RouteParamValueKind.Unsupported)
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    input.FilePath,
                    RouteDiagnosticAnchorKind.PageDirective,
                    pageIndex,
                    parsed.RawTemplate,
                    default,
                    parsed.RawTemplate,
                    $"route parameter '{{{seg.Text}}}' binds to unsupported property type '{matched.DisplayTypeName}'; supported types are string, bool, enums, built-in primitives/Guid/Date/Time, Nullable<T>, and custom ISpanParsable<T>."));
                ok = false;
                continue;
            }

            string? canonicalConstraint = null;
            if (!string.IsNullOrEmpty(seg.Constraint))
            {
                string constraint = seg.Constraint!;
                if (RouteTemplateParser.TryGetBuiltInConstraint(constraint, out RouteConstraintInfo builtIn))
                {
                    if (!string.Equals(builtIn.ClrFullTypeName, matched.UnderlyingGlobalTypeName, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new RouteDiagnosticModel(
                            "RAV061",
                            input.FilePath,
                            RouteDiagnosticAnchorKind.PageDirective,
                            pageIndex,
                            parsed.RawTemplate,
                            default,
                            parsed.RawTemplate,
                            $"route constraint ':{constraint}' on '{{{seg.Text}:{constraint}}}' expects '{builtIn.ClrFullTypeName}' but property '{matched.Name}' has type '{matched.DisplayTypeName}'."));
                        ok = false;
                        continue;
                    }

                    canonicalConstraint = builtIn.Name;
                }
                else
                {
                    ITypeSymbol? constraintSym = ResolveTypeSymbol(constraint, input, componentSymbol, compilation);
                    if (constraintSym is null)
                    {
                        diagnostics.Add(new RouteDiagnosticModel(
                            "RAV061",
                            input.FilePath,
                            RouteDiagnosticAnchorKind.PageDirective,
                            pageIndex,
                            parsed.RawTemplate,
                            default,
                            parsed.RawTemplate,
                            $"unknown route constraint ':{constraint}' on '{{{seg.Text}:{constraint}}}'."));
                        ok = false;
                        continue;
                    }

                    string constraintGlobal = constraintSym.ToDisplayString(GlobalFormat);
                    if (!string.Equals(constraintGlobal, matched.UnderlyingGlobalTypeName, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new RouteDiagnosticModel(
                            "RAV061",
                            input.FilePath,
                            RouteDiagnosticAnchorKind.PageDirective,
                            pageIndex,
                            parsed.RawTemplate,
                            default,
                            parsed.RawTemplate,
                            $"route constraint ':{constraint}' resolves to '{constraintGlobal}' which does not match property '{matched.Name}' type '{matched.DisplayTypeName}'."));
                        ok = false;
                        continue;
                    }

                    canonicalConstraint = GetFullMetadataName(constraintSym as INamedTypeSymbol) ?? constraint;
                }
            }
            else if (matched.ValueKind != RouteParamValueKind.String)
            {
                // Even without an explicit `:constraint` in `@page`, record the canonical constraint in
                // AssemblyMetadata("Ravia.Route") so RaviaRouteLiteralAnalyzer validates literals against typed properties too!
                canonicalConstraint = GetCanonicalConstraintForType(matched);
            }

            string builderParamName = MakeUniqueBuilderParamName(ToCamelCase(seg.Text), usedBuilderParamNames);
            int boundIdx = boundPathParams.Count;
            boundPathParams.Add(new BoundRouteParam(
                placeholderName: seg.Text,
                propertyName: matched.Name,
                builderParamName: builderParamName,
                underlyingTypeName: matched.UnderlyingGlobalTypeName,
                isNullableValueType: matched.IsNullableValueType,
                isFlagsEnum: matched.IsFlagsEnum,
                isPublicType: matched.IsPublicType,
                valueKind: matched.ValueKind,
                formatKind: matched.FormatKind));

            segmentModels.Add(new RouteSegmentEmitModel(seg.Text, isParam: true, boundParamIndex: boundIdx));
            metaBuilder.Append("/{").Append(seg.Text);
            if (!string.IsNullOrEmpty(canonicalConstraint))
            {
                metaBuilder.Append(':').Append(canonicalConstraint);
            }

            metaBuilder.Append('}');
        }

        canonicalMetadataTemplate = metaBuilder.ToString();
        return ok;
    }

    private static string? GetCanonicalConstraintForType(DiscoveredPageProperty prop)
    {
        for (int i = 0; i < RouteTemplateParser.BuiltInConstraints.Length; i++)
        {
            if (string.Equals(RouteTemplateParser.BuiltInConstraints[i].ClrFullTypeName, prop.UnderlyingGlobalTypeName, StringComparison.Ordinal))
            {
                return RouteTemplateParser.BuiltInConstraints[i].Name;
            }
        }

        return prop.MetadataTypeName;
    }
}
