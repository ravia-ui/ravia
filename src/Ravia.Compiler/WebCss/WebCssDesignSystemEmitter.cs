using System.Globalization;
using System.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

/// <summary>
/// Emits deterministic, order-independent Web CSS (<c>RaviaWebDesignSystemCss.g.cs</c>) covering ALL
/// registered <c>Styles/*.ravia.css</c> design systems (plus implicit <c>Default</c>), library targets,
/// opt-in <c>@part</c> rules, depth-layered <c>@scope</c> (<c>d0..d7</c>), <c>.variant</c> (<c>base</c>
/// + <c>d0..d7</c>), cross-system public <c>.class</c> rules, non-color <c>@theme</c> variables, RTL
/// logical / <c>:where(:dir(ltr|rtl))</c> rules, and <c>@layer ravia-a11y</c> accessibility fallbacks.
/// </summary>
internal static partial class WebCssDesignSystemEmitter
{
    public const string HintName = "RaviaWebDesignSystemCss.g.cs";

    private const int MaxScopeDepth = 8;

    private enum OriginKind : byte
    {
        Global = 0,
        Scope = 1,
        VariantBase = 2,
        VariantScoped = 3,
        PublicClass = 4,
    }

    private readonly struct EmittedDesignRule
    {
        public readonly string SystemNorm;
        public readonly OriginKind Origin;
        public readonly StyleConditionBucketKind Condition;
        public readonly StyleBreakpointBucketKind Breakpoint;
        public readonly string BaseSelectorPrefix;
        public readonly string TargetOrPartAttr;
        public readonly string? ScopeName;
        public readonly string? VariantName;
        public readonly string CommonDecls;
        public readonly string? LtrOnlyDecls;
        public readonly string? RtlOnlyDecls;
        public readonly WebCssFxMediaFlags FxMedia;
        public readonly string SortKey;

        public EmittedDesignRule(
            string systemNorm,
            OriginKind origin,
            StyleConditionBucketKind condition,
            StyleBreakpointBucketKind breakpoint,
            string baseSelectorPrefix,
            string targetOrPartAttr,
            string? scopeName,
            string? variantName,
            string commonDecls,
            string? ltrOnlyDecls,
            string? rtlOnlyDecls,
            WebCssFxMediaFlags fxMedia,
            string sortKey)
        {
            SystemNorm = systemNorm;
            Origin = origin;
            Condition = condition;
            Breakpoint = breakpoint;
            BaseSelectorPrefix = baseSelectorPrefix;
            TargetOrPartAttr = targetOrPartAttr;
            ScopeName = scopeName;
            VariantName = variantName;
            CommonDecls = commonDecls;
            LtrOnlyDecls = ltrOnlyDecls;
            RtlOnlyDecls = rtlOnlyDecls;
            FxMedia = fxMedia;
            SortKey = sortKey;
        }
    }

    private static readonly (StyleBreakpointBucketKind Breakpoint, int MinWidthPx, string TopLayer, string ShortLayer)[] OrderedBreakpoints =
    {
        (StyleBreakpointBucketKind.Sm, 640, "ravia-sm", "sm"),
        (StyleBreakpointBucketKind.Md, 768, "ravia-md", "md"),
        (StyleBreakpointBucketKind.Lg, 1024, "ravia-lg", "lg"),
        (StyleBreakpointBucketKind.Xl, 1280, "ravia-xl", "xl"),
    };

    private static readonly (StyleConditionBucketKind Condition, string StateLayer)[] OrderedStates =
    {
        (StyleConditionBucketKind.Hover, "ravia-hover"),
        (StyleConditionBucketKind.Focus, "ravia-focus"),
        (StyleConditionBucketKind.Active, "ravia-active"),
        (StyleConditionBucketKind.Disabled, "ravia-disabled"),
    };

    public static string BuildStylesheet(
        ResolvedStylesheetCatalog catalog,
        CustomThemeModel customTheme)
    {
        if (catalog.Systems.IsEmpty || !catalog.Diagnostics.IsEmpty)
        {
            return string.Empty;
        }

        var entries = new List<EmittedDesignRule>(64);
        WebCssRequiredKeyframes requiredKeyframes = WebCssRequiredKeyframes.None;
        // Always emit the composed 4-layer background-image contract (`--ravia-bg-{shimmer,grain,fluted,grad}`)
        // matching WebCssStylesheetEmitter so stylesheet effects and clears (e.g. hover:bg-none, animate-shimmer)
        // compose seamlessly with local utilities and precompiled Razor libraries.
        const bool hasAnyBgLayerFx = true;

        for (int s = 0; s < catalog.Systems.Length; s++)
        {
            ResolvedStyleSystem sys = catalog.Systems[s];
            string sysNorm = EscapeAttrValue(sys.NormalizedName);
            string sysPrefix = $"[data-ravia-system=\"{sysNorm}\"] ";

            // 1. Strict cross-system public classes (never private @apply-only helpers such as .glass).
            for (int c = 0; c < sys.Classes.Length; c++)
            {
                ResolvedStyleRule cls = sys.Classes[c];
                if (!catalog.IsPublicClass(cls.TargetName))
                {
                    continue;
                }

                string escapedCls = "." + WebCssStylesheetEmitter.EscapeCssClassIdentifier(cls.TargetName);
                CollectRuleBuckets(
                    entries,
                    sysNorm,
                    sysPrefix,
                    OriginKind.PublicClass,
                    escapedCls,
                    scopeName: null,
                    variantName: null,
                    cls,
                    customTheme,
                    hasAnyBgLayerFx,
                    ref requiredKeyframes,
                    sourceOrder: c);
            }

            // 2. Target, scoped target, variant, scoped variant, and opt-in @part rules.
            for (int r = 0; r < sys.Rules.Length; r++)
            {
                ResolvedStyleRule rule = sys.Rules[r];
                string canonicalTarget = rule.LibraryAlias is null
                    ? "ravia/" + rule.LocalTargetName
                    : rule.TargetName;
                string safeTarget = EscapeAttrValue(canonicalTarget);
                string targetOrPartAttr = rule.PartName is not null
                    ? $"[data-ravia-part-owner=\"{safeTarget}\"][data-ravia-part=\"{EscapeAttrValue(rule.PartName)}\"]"
                    : $"[data-ravia-target=\"{safeTarget}\"]";

                OriginKind origin = ResolveOriginKind(rule.ScopeName, rule.VariantName);
                CollectRuleBuckets(
                    entries,
                    sysNorm,
                    sysPrefix,
                    origin,
                    targetOrPartAttr,
                    rule.ScopeName is not null ? EscapeAttrValue(rule.ScopeName) : null,
                    rule.VariantName is not null ? EscapeAttrValue(rule.VariantName) : null,
                    rule,
                    customTheme,
                    hasAnyBgLayerFx,
                    ref requiredKeyframes);
            }
        }

        entries.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.SortKey, b.SortKey));

        var sb = new StringBuilder(4096);
        sb.AppendLine("/* Ravia UI Compile-Time M16 Design-System Web CSS (deterministic, multi-assembly order-independent) */");
        sb.AppendLine(WebCssStylesheetEmitter.M16LayerOrderDeclaration);

        // Section 0: Per-element composition variable reset (self-contained for pure-M16 / zero-utility Web apps).
        WebCssStylesheetEmitter.EmitCompositionVariableReset(sb);

        // Section 1: Non-color @theme custom properties (:root + per-system overrides + implicit Default).
        EmitNonColorThemeVariables(sb, catalog);

        // Section 2: Required keyframes (strictly when referenced by M16 rules).
        if ((requiredKeyframes & WebCssRequiredKeyframes.Shimmer) != 0)
        {
            sb.AppendLine("@keyframes ravia-shimmer { 0% { background-position: 200% 0, 0 0, 0 0, 0 0; } 100% { background-position: -200% 0, 0 0, 0 0, 0 0; } }");
        }

        // Section 3: (Base, None) -> top-level @layer ravia-orig-{global|scope|variant|class} -> @layer r0.
        EmitBaseNoneOriginLayers(sb, entries);

        // Section 4: (Base, Sm..Xl) -> @layer ravia-{sm..xl} -> @media -> @layer orig-* -> @layer r0.
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (StyleBreakpointBucketKind bp, int minPx, string topLayer, _) = OrderedBreakpoints[b];
            if (!HasEntriesForBucket(entries, StyleConditionBucketKind.Base, bp))
            {
                continue;
            }

            sb.Append("@layer ").Append(topLayer).AppendLine(" {");
            sb.Append("  ").AppendLine(WebCssStylesheetEmitter.M16BucketOriginSubLayerDeclaration);
            sb.Append("  @media (min-width: ").Append(minPx.ToString(CultureInfo.InvariantCulture)).AppendLine("px) {");
            EmitNestedBucketOriginLayers(sb, entries, StyleConditionBucketKind.Base, bp, indent: "    ");
            sb.AppendLine("  }");
            sb.AppendLine("}");
        }

        // Section 5: (Hover..Disabled, None..Xl) -> @layer ravia-{state} -> @layer {none..xl} -> (optional @media) -> @layer orig-* -> @layer r0.
        for (int st = 0; st < OrderedStates.Length; st++)
        {
            (StyleConditionBucketKind cond, string stateLayer) = OrderedStates[st];
            if (!HasAnyEntriesForCondition(entries, cond))
            {
                continue;
            }

            sb.Append("@layer ").Append(stateLayer).AppendLine(" {");
            sb.Append("  ").AppendLine(WebCssStylesheetEmitter.M16StateBreakpointSubLayerDeclaration);

            if (HasEntriesForBucket(entries, cond, StyleBreakpointBucketKind.None))
            {
                sb.AppendLine("  @layer none {");
                sb.Append("    ").AppendLine(WebCssStylesheetEmitter.M16BucketOriginSubLayerDeclaration);
                EmitNestedBucketOriginLayers(sb, entries, cond, StyleBreakpointBucketKind.None, indent: "    ");
                sb.AppendLine("  }");
            }

            for (int b = 0; b < OrderedBreakpoints.Length; b++)
            {
                (StyleBreakpointBucketKind bp, int minPx, _, string shortBp) = OrderedBreakpoints[b];
                if (!HasEntriesForBucket(entries, cond, bp))
                {
                    continue;
                }

                sb.Append("  @layer ").Append(shortBp).AppendLine(" {");
                sb.Append("    ").AppendLine(WebCssStylesheetEmitter.M16BucketOriginSubLayerDeclaration);
                sb.Append("    @media (min-width: ").Append(minPx.ToString(CultureInfo.InvariantCulture)).AppendLine("px) {");
                EmitNestedBucketOriginLayers(sb, entries, cond, bp, indent: "      ");
                sb.AppendLine("    }");
                sb.AppendLine("  }");
            }

            sb.AppendLine("}");
        }

        // Section 6: @layer ravia-a11y (strictly last, zero !important).
        EmitAccessibilityFallbackRules(sb, entries);

        return sb.ToString();
    }

    public static string? EmitSource(
        string? rootNamespace,
        string? effectivePackageId,
        bool hasCssRegistry,
        bool hasStyleNameRegistry,
        ResolvedStylesheetCatalog catalog,
        CustomThemeModel customTheme)
    {
        string css = BuildStylesheet(catalog, customTheme);
        if (css.Length == 0)
        {
            return null;
        }

        string ns = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        string pkgKey = string.IsNullOrWhiteSpace(effectivePackageId) ? ns : effectivePackageId!.Trim();
        string sanitizedPkg = RaviaAssetPackageEmitter.SanitizeIdentifier(pkgKey);
        string hashHex = WebCssStylesheetEmitter.ComputeFnv1aHex(css);

        var sb = new StringBuilder(css.Length + 1024);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("namespace ").Append(ns).AppendLine();
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// Compile-time, zero-Node M16 design-system Web CSS covering all registered <c>Styles/*.ravia.css</c> systems.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static class RaviaWebDesignSystemCss");
        sb.AppendLine("    {");
        sb.AppendLine("        /// <summary>Deterministic 64-bit FNV-1a content digest of <see cref=\"Stylesheet\"/>.</summary>");
        sb.Append("        public const string ContentHash = \"").Append(hashHex).AppendLine("\";");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>Reachable multi-system M16 Web CSS stylesheet.</summary>");
        sb.Append("        public static string Stylesheet => \"").Append(WebCssStylesheetEmitter.EscapeCSharpString(css)).AppendLine("\";");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        if (hasCssRegistry)
        {
            sb.AppendLine();
            sb.Append("namespace Ravia.GeneratedWebCss.").Append(sanitizedPkg).AppendLine();
            sb.AppendLine("{");
            sb.AppendLine("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            sb.AppendLine("    internal static class __RaviaWebDesignSystemCssBootstrap");
            sb.AppendLine("    {");
            sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
            sb.AppendLine("        internal static void Initialize()");
            sb.AppendLine("        {");
            sb.Append("            global::Ravia.Web.RaviaWebCssRegistry.RegisterProvider(\"")
                .Append(WebCssStylesheetEmitter.EscapeCSharpString(pkgKey))
                .Append(":m16-styles\", static () => global::")
                .Append(ns)
                .AppendLine(".RaviaWebDesignSystemCss.Stylesheet);");

            if (hasStyleNameRegistry)
            {
                EmitScopeAndVariantRegistrations(sb, catalog);
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
        }

        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    private static void EmitScopeAndVariantRegistrations(StringBuilder sb, ResolvedStylesheetCatalog catalog)
    {
        var scopes = new SortedSet<string>(StringComparer.Ordinal);
        var variants = new SortedSet<string>(StringComparer.Ordinal);

        for (int s = 0; s < catalog.Systems.Length; s++)
        {
            ResolvedStyleSystem sys = catalog.Systems[s];
            for (int d = 0; d < sys.DeclaredScopes.Length; d++)
            {
                if (!string.IsNullOrEmpty(sys.DeclaredScopes[d]))
                {
                    scopes.Add(sys.DeclaredScopes[d]);
                }
            }

            for (int r = 0; r < sys.Rules.Length; r++)
            {
                ResolvedStyleRule rule = sys.Rules[r];
                if (!string.IsNullOrEmpty(rule.ScopeName)) scopes.Add(rule.ScopeName!);
                if (!string.IsNullOrEmpty(rule.VariantName)) variants.Add(rule.VariantName!);
            }
        }

        foreach (string scopeName in scopes)
        {
            ulong hash = StyleIdentityHash.ForScope(scopeName);
            sb.Append("            global::Ravia.Web.RaviaWebCssRegistry.RegisterStyleScopeName(new global::Ravia.StyleScopeId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .Append("UL), \"")
                .Append(WebCssStylesheetEmitter.EscapeCSharpString(scopeName))
                .AppendLine("\");");
        }

        foreach (string variantName in variants)
        {
            ulong hash = StyleIdentityHash.ForVariant(variantName);
            sb.Append("            global::Ravia.Web.RaviaWebCssRegistry.RegisterStyleVariantName(new global::Ravia.StyleVariantId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .Append("UL), \"")
                .Append(WebCssStylesheetEmitter.EscapeCSharpString(variantName))
                .AppendLine("\");");
        }
    }

    private static void EmitNonColorThemeVariables(StringBuilder sb, ResolvedStylesheetCatalog catalog)
    {
        if (!catalog.RootNonColorTokens.IsEmpty)
        {
            sb.AppendLine(":root {");
            EmitTokenVarLines(sb, catalog.RootNonColorTokens, "  ");
            sb.AppendLine("}");
        }

        var orderedSystems = new List<(string Norm, EquatableArray<CustomThemeTokenEntry> Tokens)>(catalog.Systems.Length + 1);
        for (int i = 0; i < catalog.Systems.Length; i++)
        {
            orderedSystems.Add((catalog.Systems[i].NormalizedName, catalog.Systems[i].ResolvedTokens));
        }

        if (catalog.HasImplicitDefault)
        {
            orderedSystems.Add(("default", catalog.RootNonColorTokens));
        }

        orderedSystems.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Norm, b.Norm));
        for (int i = 0; i < orderedSystems.Count; i++)
        {
            (string norm, EquatableArray<CustomThemeTokenEntry> tokens) = orderedSystems[i];
            if (tokens.IsEmpty)
            {
                continue;
            }

            sb.Append("[data-ravia-system=\"").Append(EscapeAttrValue(norm)).AppendLine("\"] {");
            EmitTokenVarLines(sb, tokens, "  ");
            sb.AppendLine("}");
        }
    }

    private static void EmitTokenVarLines(StringBuilder sb, EquatableArray<CustomThemeTokenEntry> tokens, string indent)
    {
        var sorted = new List<CustomThemeTokenEntry>(tokens.Length);
        for (int i = 0; i < tokens.Length; i++)
        {
            sorted.Add(tokens[i]);
        }

        sorted.Sort(static (a, b) =>
        {
            int k = a.Kind.CompareTo(b.Kind);
            return k != 0 ? k : StringComparer.Ordinal.Compare(a.TokenName, b.TokenName);
        });

        for (int i = 0; i < sorted.Count; i++)
        {
            CustomThemeTokenEntry t = sorted[i];
            string prefix = t.Kind switch
            {
                ThemeTokenKind.Spacing => "--ravia-spacing-",
                ThemeTokenKind.Radius => "--ravia-radius-",
                ThemeTokenKind.FontSize => "--ravia-font-size-",
                _ => "--ravia-token-",
            };
            sb.Append(indent).Append(prefix).Append(t.TokenName).Append(": ")
                .Append(WebCssRuleEmitter.FormatPx(t.ValuePx)).AppendLine(";");
        }
    }

    private static void CollectRuleBuckets(
        List<EmittedDesignRule> dest,
        string sysNorm,
        string sysPrefix,
        OriginKind origin,
        string targetOrPartAttr,
        string? scopeName,
        string? variantName,
        ResolvedStyleRule rule,
        CustomThemeModel customTheme,
        bool hasAnyBgLayerFx,
        ref WebCssRequiredKeyframes requiredKeyframes,
        int sourceOrder = -1)
    {
        for (int b = 0; b < rule.Buckets.Length; b++)
        {
            ResolvedStyleBucket bucket = rule.Buckets[b];
            string? targetLocalName = origin != OriginKind.PublicClass && rule.LibraryAlias is null && rule.PartName is null
                ? rule.LocalTargetName
                : null;
            BuildPatchDeclarations(
                bucket.Patch,
                bucket.RtlPeer,
                customTheme,
                hasAnyBgLayerFx,
                targetLocalName,
                out string commonDecls,
                out string? ltrOnlyDecls,
                out string? rtlOnlyDecls,
                out WebCssRequiredKeyframes kf,
                out WebCssFxMediaFlags fxMedia);

            if (commonDecls.Length == 0 && ltrOnlyDecls is null && rtlOnlyDecls is null)
            {
                continue;
            }

            requiredKeyframes |= kf;
            string orderKey = sourceOrder >= 0 ? sourceOrder.ToString("D6", CultureInfo.InvariantCulture) : string.Empty;
            string sortKey = $"{sysNorm}|{(int)origin}|{orderKey}|{targetOrPartAttr}|{scopeName ?? string.Empty}|{variantName ?? string.Empty}|{(int)bucket.Condition}|{(int)bucket.Breakpoint}";
            dest.Add(new EmittedDesignRule(
                sysNorm,
                origin,
                bucket.Condition,
                bucket.Breakpoint,
                sysPrefix,
                targetOrPartAttr,
                scopeName,
                variantName,
                commonDecls,
                ltrOnlyDecls,
                rtlOnlyDecls,
                fxMedia,
                sortKey));
        }
    }

    private static OriginKind ResolveOriginKind(string? scopeName, string? variantName)
    {
        if (variantName is not null)
        {
            return scopeName is not null ? OriginKind.VariantScoped : OriginKind.VariantBase;
        }

        return scopeName is not null ? OriginKind.Scope : OriginKind.Global;
    }

    private static void EmitBaseNoneOriginLayers(StringBuilder sb, List<EmittedDesignRule> entries)
    {
        EmitSingleOriginBlock(sb, entries, StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, OriginKind.Global, "ravia-orig-global", indent: string.Empty);
        EmitScopedOriginBlock(sb, entries, StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, "ravia-orig-scope", indent: string.Empty);
        EmitVariantOriginBlock(sb, entries, StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, "ravia-orig-variant", indent: string.Empty);
        EmitSingleOriginBlock(sb, entries, StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, OriginKind.PublicClass, "ravia-orig-class", indent: string.Empty);
    }

    private static void EmitNestedBucketOriginLayers(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        StyleConditionBucketKind cond,
        StyleBreakpointBucketKind bp,
        string indent)
    {
        EmitSingleOriginBlock(sb, entries, cond, bp, OriginKind.Global, "orig-global", indent);
        EmitScopedOriginBlock(sb, entries, cond, bp, "orig-scope", indent);
        EmitVariantOriginBlock(sb, entries, cond, bp, "orig-variant", indent);
        EmitSingleOriginBlock(sb, entries, cond, bp, OriginKind.PublicClass, "orig-class", indent);
    }

    private static void EmitSingleOriginBlock(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        StyleConditionBucketKind cond,
        StyleBreakpointBucketKind bp,
        OriginKind origin,
        string layerName,
        string indent)
    {
        var list = FilterEntries(entries, cond, bp, origin);
        if (list.Count == 0)
        {
            return;
        }

        sb.Append(indent).Append("@layer ").Append(layerName).AppendLine(" {");
        sb.Append(indent).Append("  ").AppendLine(WebCssStylesheetEmitter.M16OriginRankSubLayerDeclaration);
        sb.Append(indent).AppendLine("  @layer r0 {");
        for (int i = 0; i < list.Count; i++)
        {
            EmitRuleEntry(sb, list[i], scopeDepth: -1, indent + "    ");
        }

        sb.Append(indent).AppendLine("  }");
        sb.Append(indent).AppendLine("}");
    }

    private static void EmitScopedOriginBlock(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        StyleConditionBucketKind cond,
        StyleBreakpointBucketKind bp,
        string layerName,
        string indent)
    {
        var list = FilterEntries(entries, cond, bp, OriginKind.Scope);
        if (list.Count == 0)
        {
            return;
        }

        sb.Append(indent).Append("@layer ").Append(layerName).AppendLine(" {");
        sb.Append(indent).Append("  ").AppendLine(WebCssStylesheetEmitter.M16ScopeDepthSubLayerDeclaration);
        for (int depth = 0; depth < MaxScopeDepth; depth++)
        {
            sb.Append(indent).Append("  @layer d").Append(depth.ToString(CultureInfo.InvariantCulture)).AppendLine(" {");
            sb.Append(indent).Append("    ").AppendLine(WebCssStylesheetEmitter.M16OriginRankSubLayerDeclaration);
            sb.Append(indent).AppendLine("    @layer r0 {");
            for (int i = 0; i < list.Count; i++)
            {
                EmitRuleEntry(sb, list[i], depth, indent + "      ");
            }

            sb.Append(indent).AppendLine("    }");
            sb.Append(indent).AppendLine("  }");
        }

        sb.Append(indent).AppendLine("}");
    }

    private static void EmitVariantOriginBlock(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        StyleConditionBucketKind cond,
        StyleBreakpointBucketKind bp,
        string layerName,
        string indent)
    {
        var baseList = FilterEntries(entries, cond, bp, OriginKind.VariantBase);
        var scopedList = FilterEntries(entries, cond, bp, OriginKind.VariantScoped);
        if (baseList.Count == 0 && scopedList.Count == 0)
        {
            return;
        }

        sb.Append(indent).Append("@layer ").Append(layerName).AppendLine(" {");
        sb.Append(indent).Append("  ").AppendLine(WebCssStylesheetEmitter.M16VariantScopeSubLayerDeclaration);

        if (baseList.Count > 0)
        {
            sb.Append(indent).AppendLine("  @layer base {");
            sb.Append(indent).Append("    ").AppendLine(WebCssStylesheetEmitter.M16OriginRankSubLayerDeclaration);
            sb.Append(indent).AppendLine("    @layer r0 {");
            for (int i = 0; i < baseList.Count; i++)
            {
                EmitRuleEntry(sb, baseList[i], scopeDepth: -1, indent + "      ");
            }

            sb.Append(indent).AppendLine("    }");
            sb.Append(indent).AppendLine("  }");
        }

        if (scopedList.Count > 0)
        {
            for (int depth = 0; depth < MaxScopeDepth; depth++)
            {
                sb.Append(indent).Append("  @layer d").Append(depth.ToString(CultureInfo.InvariantCulture)).AppendLine(" {");
                sb.Append(indent).Append("    ").AppendLine(WebCssStylesheetEmitter.M16OriginRankSubLayerDeclaration);
                sb.Append(indent).AppendLine("    @layer r0 {");
                for (int i = 0; i < scopedList.Count; i++)
                {
                    EmitRuleEntry(sb, scopedList[i], depth, indent + "      ");
                }

                sb.Append(indent).AppendLine("    }");
                sb.Append(indent).AppendLine("  }");
            }
        }

        sb.Append(indent).AppendLine("}");
    }

    private static void EmitRuleEntry(StringBuilder sb, in EmittedDesignRule entry, int scopeDepth, string indent)
    {
        string coreSelector = BuildSelectorCore(in entry, scopeDepth);
        if (entry.CommonDecls.Length > 0)
        {
            sb.Append(indent);
            AppendSelectorWithCondition(sb, coreSelector, entry.Condition, dirSuffix: null);
            sb.Append(" { ").Append(entry.CommonDecls).AppendLine(" }");
        }

        if (!string.IsNullOrEmpty(entry.LtrOnlyDecls))
        {
            sb.Append(indent);
            AppendSelectorWithCondition(sb, coreSelector, entry.Condition, dirSuffix: ":where(:dir(ltr))");
            sb.Append(" { ").Append(entry.LtrOnlyDecls).AppendLine(" }");
        }

        if (!string.IsNullOrEmpty(entry.RtlOnlyDecls))
        {
            sb.Append(indent);
            AppendSelectorWithCondition(sb, coreSelector, entry.Condition, dirSuffix: ":where(:dir(rtl))");
            sb.Append(" { ").Append(entry.RtlOnlyDecls).AppendLine(" }");
        }
    }

    private static string BuildSelectorCore(in EmittedDesignRule entry, int scopeDepth)
    {
        var sb = new StringBuilder(96);
        sb.Append(entry.BaseSelectorPrefix).Append(entry.TargetOrPartAttr);
        if (entry.Origin != OriginKind.PublicClass)
        {
            if (scopeDepth >= 0 && entry.ScopeName is not null)
            {
                sb.Append("[data-ravia-s").Append(scopeDepth.ToString(CultureInfo.InvariantCulture))
                    .Append("=\"").Append(entry.ScopeName).Append("\"]");
            }

            if (entry.VariantName is not null)
            {
                sb.Append("[data-ravia-variant=\"").Append(entry.VariantName).Append("\"]");
            }

            sb.Append(":not([data-ravia-unstyled=\"1\"])");
        }

        return sb.ToString();
    }

    private static void AppendSelectorWithCondition(
        StringBuilder sb,
        string coreSelector,
        StyleConditionBucketKind cond,
        string? dirSuffix,
        string? rootAttrPrefix = null)
    {
        string prefix = rootAttrPrefix ?? string.Empty;
        string suffix = dirSuffix ?? string.Empty;
        switch (cond)
        {
            case StyleConditionBucketKind.Hover:
                sb.Append(prefix).Append(coreSelector).Append(suffix).Append(":hover");
                break;
            case StyleConditionBucketKind.Focus:
                sb.Append(prefix).Append(coreSelector).Append(suffix).Append(":focus, ")
                    .Append(prefix).Append(coreSelector).Append(suffix).Append(":focus-visible");
                break;
            case StyleConditionBucketKind.Active:
                sb.Append(prefix).Append(coreSelector).Append(suffix).Append(":active");
                break;
            case StyleConditionBucketKind.Disabled:
                sb.Append(prefix).Append(coreSelector).Append(suffix).Append(":disabled, ")
                    .Append(prefix).Append(coreSelector).Append(suffix).Append("[aria-disabled=\"true\"]");
                break;
            default:
                sb.Append(prefix).Append(coreSelector).Append(suffix);
                break;
        }
    }

    private static void EmitAccessibilityFallbackRules(StringBuilder sb, List<EmittedDesignRule> entries)
    {
        var shimmerEntries = new List<EmittedDesignRule>();
        var glassEntries = new List<EmittedDesignRule>();

        for (int i = 0; i < entries.Count; i++)
        {
            if ((entries[i].FxMedia & WebCssFxMediaFlags.ReducedMotionShimmer) != 0) shimmerEntries.Add(entries[i]);
            if ((entries[i].FxMedia & WebCssFxMediaFlags.ReducedTransparencyGlass) != 0) glassEntries.Add(entries[i]);
        }

        if (shimmerEntries.Count == 0 && glassEntries.Count == 0)
        {
            return;
        }

        sb.AppendLine("@layer ravia-a11y {");
        if (shimmerEntries.Count > 0)
        {
            const string shimmerDecls = "animation: none; background-position: 50% 0, 0 0, 0 0, 0 0;";
            EmitA11yEntryGroup(sb, shimmerEntries, shimmerDecls, "prefers-reduced-motion: reduce", ["[data-ravia-reduced-motion=\"1\"]"]);
        }

        if (glassEntries.Count > 0)
        {
            const string glassDecls =
                "backdrop-filter: none; -webkit-backdrop-filter: none; --ravia-glass-rim-val: 0 0 #0000; --ravia-bg-fluted: linear-gradient(transparent, transparent); background-color: var(--ravia-glass-fallback-bg, var(--ravia-bg-current));";
            EmitA11yEntryGroup(
                sb,
                glassEntries,
                glassDecls,
                "prefers-reduced-transparency: reduce",
                ["[data-ravia-reduced-transparency=\"1\"]", "[data-ravia-high-contrast=\"1\"]", "[data-ravia-invert-colors=\"1\"]"]);
        }

        sb.AppendLine("}");
    }

    private static void EmitA11yEntryGroup(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        string decls,
        string mediaCondition,
        string[] rootAttrQualifiers)
    {
        EmitA11yBucket(sb, entries, StyleBreakpointBucketKind.None, 0, decls, mediaCondition, rootAttrQualifiers);
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (StyleBreakpointBucketKind bp, int minPx, _, _) = OrderedBreakpoints[b];
            EmitA11yBucket(sb, entries, bp, minPx, decls, mediaCondition, rootAttrQualifiers);
        }
    }

    private static void EmitA11yBucket(
        StringBuilder sb,
        List<EmittedDesignRule> entries,
        StyleBreakpointBucketKind bp,
        int minPx,
        string decls,
        string mediaCondition,
        string[] rootAttrQualifiers)
    {
        var bucket = new List<EmittedDesignRule>();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Breakpoint == bp) bucket.Add(entries[i]);
        }

        if (bucket.Count == 0)
        {
            return;
        }

        if (bp == StyleBreakpointBucketKind.None)
        {
            sb.Append("  @media (").Append(mediaCondition).AppendLine(") {");
            sb.Append("    ");
            AppendA11ySelectorList(sb, bucket, rootAttrQualifier: null);
            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");

            sb.Append("  ");
            for (int q = 0; q < rootAttrQualifiers.Length; q++)
            {
                if (q > 0) sb.Append(", ");
                AppendA11ySelectorList(sb, bucket, rootAttrQualifiers[q]);
            }

            sb.Append(" { ").Append(decls).AppendLine(" }");
        }
        else
        {
            string minPxStr = minPx.ToString(CultureInfo.InvariantCulture);
            sb.Append("  @media (").Append(mediaCondition).Append(") and (min-width: ").Append(minPxStr).AppendLine("px) {");
            sb.Append("    ");
            AppendA11ySelectorList(sb, bucket, rootAttrQualifier: null);
            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");

            sb.Append("  @media (min-width: ").Append(minPxStr).AppendLine("px) {");
            sb.Append("    ");
            for (int q = 0; q < rootAttrQualifiers.Length; q++)
            {
                if (q > 0) sb.Append(", ");
                AppendA11ySelectorList(sb, bucket, rootAttrQualifiers[q]);
            }

            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");
        }
    }

    private static void AppendA11ySelectorList(StringBuilder sb, List<EmittedDesignRule> bucket, string? rootAttrQualifier)
    {
        bool first = true;
        for (int i = 0; i < bucket.Count; i++)
        {
            EmittedDesignRule entry = bucket[i];
            int minDepth = entry.Origin is OriginKind.Scope or OriginKind.VariantScoped ? 0 : -1;
            int maxDepth = entry.Origin is OriginKind.Scope or OriginKind.VariantScoped ? MaxScopeDepth - 1 : -1;
            for (int depth = minDepth; depth <= maxDepth; depth++)
            {
                if (!first) sb.Append(", ");
                first = false;
                string core = BuildSelectorCore(in entry, depth);
                // Attach root attribute qualifier directly onto [data-ravia-system="..."] (same #app root element!).
                if (rootAttrQualifier is not null)
                {
                    AppendSelectorWithCondition(sb, rootAttrQualifier + core, entry.Condition, dirSuffix: null);
                }
                else
                {
                    AppendSelectorWithCondition(sb, core, entry.Condition, dirSuffix: null);
                }
            }
        }
    }

    private static List<EmittedDesignRule> FilterEntries(
        List<EmittedDesignRule> entries,
        StyleConditionBucketKind cond,
        StyleBreakpointBucketKind bp,
        OriginKind origin)
    {
        var result = new List<EmittedDesignRule>();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Condition == cond && entries[i].Breakpoint == bp && entries[i].Origin == origin)
            {
                result.Add(entries[i]);
            }
        }

        return result;
    }

    private static bool HasEntriesForBucket(List<EmittedDesignRule> entries, StyleConditionBucketKind cond, StyleBreakpointBucketKind bp)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Condition == cond && entries[i].Breakpoint == bp) return true;
        }

        return false;
    }

    private static bool HasAnyEntriesForCondition(List<EmittedDesignRule> entries, StyleConditionBucketKind cond)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Condition == cond) return true;
        }

        return false;
    }

    private static string EscapeAttrValue(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsControl(c) || c == '<' || c == '>')
            {
                continue;
            }

            if (c == '"' || c == '\\')
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }
}
