using System.Globalization;
using System.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

/// <summary>
/// Synthesizes deterministic, tree-shaken Web CSS (zero Node.js) and emits
/// <c>RaviaWebGeneratedCss.g.cs</c> with a Hot-Reload-safe <c>Stylesheet</c> getter and optional
/// <c>[ModuleInitializer]</c> registration into <c>Ravia.Web.RaviaWebCssRegistry</c>.
/// </summary>
internal static class WebCssStylesheetEmitter
{
    public const string HintName = "RaviaWebGeneratedCss.g.cs";

    internal const string LayerOrderDeclaration =
        "@layer ravia-reset, ravia-fallback, ravia-r0, ravia-r1, ravia-r2, ravia-r3, ravia-hover, ravia-focus, ravia-active, ravia-disabled, ravia-sm, ravia-md, ravia-lg, ravia-xl;";

    /// <summary>
    /// Frozen <c>M16</c> multi-assembly predeclared CSS cascade layer order consumed by <c>B9d</c>
    /// when design-system stylesheets are active. Origin precedence (<c>default &lt; global &lt; scope &lt;
    /// variant &lt; local</c>) strictly outranks utility rank (<c>r0 &lt; r1 &lt; r2 &lt; r3</c>) inside every
    /// condition bucket, legacy <c>ravia-r0..r3</c> emitted by precompiled non-M16 libraries align with
    /// the <c>local</c> origin (after <c>ravia-orig-variant</c>), and <c>ravia-a11y</c> remains strictly last.
    /// </summary>
    internal const string M16LayerOrderDeclaration =
        "@layer ravia-reset, ravia-fallback, " +
        "ravia-orig-default, ravia-orig-global, ravia-orig-scope, ravia-orig-variant, ravia-r0, ravia-r1, ravia-r2, ravia-r3, ravia-orig-local, " +
        "ravia-hover, ravia-focus, ravia-active, ravia-disabled, " +
        "ravia-sm, ravia-md, ravia-lg, ravia-xl, " +
        "ravia-a11y;";

    /// <summary>Frozen utility-rank sub-layer order nested inside each <c>M16</c> origin layer.</summary>
    internal const string M16OriginRankSubLayerDeclaration =
        "@layer r0, r1, r2, r3;";

    /// <summary>Frozen origin sub-layer order nested inside each interactive state and breakpoint bucket.</summary>
    internal const string M16BucketOriginSubLayerDeclaration =
        "@layer orig-default, orig-global, orig-scope, orig-variant, r0, r1, r2, r3, orig-local;";

    internal const string A11yLayerDeclaration = "@layer ravia-a11y;";

    private static readonly (TailwindBreakpoint Breakpoint, int MinWidthPx, string LayerName)[] OrderedBreakpoints =
    {
        (TailwindBreakpoint.Sm, 640, "ravia-sm"),
        (TailwindBreakpoint.Md, 768, "ravia-md"),
        (TailwindBreakpoint.Lg, 1024, "ravia-lg"),
        (TailwindBreakpoint.Xl, 1280, "ravia-xl"),
    };

    private static readonly string[] RankLayerNames =
    {
        "ravia-r0",
        "ravia-r1",
        "ravia-r2",
        "ravia-r3",
    };

    public static string BuildStylesheet(
        EquatableArray<string> tokens,
        CustomThemeModel customTheme,
        FontPackageTable fontPackages)
    {
        var rules = new List<WebCssRuleEntry>(tokens.Length);
        WebCssRequiredKeyframes requiredKeyframes = WebCssRequiredKeyframes.None;
        WebCssFxMediaFlags requiredFxMedia = WebCssFxMediaFlags.None;
        bool hasGlassTokens = HasAnyGlassTokens(tokens);
        bool hasBgLayerFxTokens = HasAnyBgLayerFxTokens(tokens);

        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Equals(tokens[i], WebCssTokenCollector.SystemMaterialGlassMarker, StringComparison.Ordinal))
            {
                continue;
            }

            if (WebCssRuleEmitter.TryBuildRule(
                    tokens[i],
                    customTheme,
                    out WebCssRuleEntry entry,
                    emitGlassBgVars: hasGlassTokens,
                    emitBgLayerVars: hasBgLayerFxTokens))
            {
                rules.Add(entry);
                requiredKeyframes |= entry.Keyframes;
                requiredFxMedia |= entry.FxMedia;
            }
        }

        bool hasFonts = HasAnySanitizedFont(fontPackages);
        bool hasThemeColors = customTheme.HasColors && customTheme.Diagnostics.IsEmpty;
        if (rules.Count == 0 && !hasFonts && !hasThemeColors)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(2048);
        sb.AppendLine("/* Ravia UI Compile-Time Tree-Shaken Web CSS (deterministic, zero-Node) */");
        sb.AppendLine(LayerOrderDeclaration);
        if (requiredFxMedia != WebCssFxMediaFlags.None)
        {
            sb.AppendLine(A11yLayerDeclaration);
        }

        // Section 1: @font-face declarations from local + referenced <RaviaFont> manifests.
        if (hasFonts)
        {
            EmitFontFaces(sb, fontPackages);
        }

        // Section 2: Custom @theme / ravia.theme.json dark & light CSS custom properties.
        if (hasThemeColors)
        {
            EmitCustomThemeVariables(sb, customTheme);
        }

        // Section 3: Zero-specificity per-element composition variable reset (prevents inheritance bleed
        // of rings, shadows, transforms, gradients, and backdrop filters from parents into children,
        // while leaving theme palette custom properties inherited from :root / [data-ravia-theme]).
        EmitCompositionVariableReset(sb);

        // Section 4: Tree-shaken @keyframes (emitted strictly when referenced by animate-* tokens).
        EmitRequiredKeyframes(sb, requiredKeyframes);

        // Section 5: Unscoped base utilities grouped by CascadeRank CSS @layer (multi-assembly order-independent).
        EmitLayeredBaseRules(sb, rules, TailwindBreakpoint.None, indent: string.Empty);

        // Section 6: Unscoped interactive state variants in LVHFA @layer order (hover -> focus -> active -> disabled).
        EmitLayeredStateRules(sb, rules, TailwindBreakpoint.None, WebCssVariantState.Hover, "ravia-hover", indent: string.Empty);
        EmitLayeredStateRules(sb, rules, TailwindBreakpoint.None, WebCssVariantState.Focus, "ravia-focus", indent: string.Empty);
        EmitLayeredStateRules(sb, rules, TailwindBreakpoint.None, WebCssVariantState.Active, "ravia-active", indent: string.Empty);
        EmitLayeredStateRules(sb, rules, TailwindBreakpoint.None, WebCssVariantState.Disabled, "ravia-disabled", indent: string.Empty);

        // Section 7: Responsive @media blocks wrapped in breakpoint @layers (sm -> md -> lg -> xl),
        // with nested rank & LVHFA sub-layers so multi-assembly concatenation preserves exact precedence.
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, int minPx, string bpLayer) = OrderedBreakpoints[b];
            if (!HasRulesForBreakpoint(rules, bp))
            {
                continue;
            }

            sb.Append("@layer ").Append(bpLayer).AppendLine(" {");
            sb.AppendLine("  @layer r0, r1, r2, r3, hover, focus, active, disabled;");
            sb.Append("  @media (min-width: ").Append(minPx.ToString(CultureInfo.InvariantCulture)).AppendLine("px) {");
            EmitLayeredBaseRules(sb, rules, bp, indent: "    ", useShortSubLayers: true);
            EmitLayeredStateRules(sb, rules, bp, WebCssVariantState.Hover, "hover", indent: "    ");
            EmitLayeredStateRules(sb, rules, bp, WebCssVariantState.Focus, "focus", indent: "    ");
            EmitLayeredStateRules(sb, rules, bp, WebCssVariantState.Active, "active", indent: "    ");
            EmitLayeredStateRules(sb, rules, bp, WebCssVariantState.Disabled, "disabled", indent: "    ");
            sb.AppendLine("  }");
            sb.AppendLine("}");
        }

        // Section 8: Tree-shaken accessibility degradation (@layer ravia-a11y, zero !important).
        EmitAccessibilityFxRules(sb, rules);

        return sb.ToString();
    }

    private static bool HasAnyGlassTokens(EquatableArray<string> tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            string tok = tokens[i];
            if (string.Equals(tok, WebCssTokenCollector.SystemMaterialGlassMarker, StringComparison.Ordinal) ||
                tok.IndexOf("backdrop-glass", StringComparison.Ordinal) >= 0 ||
                tok.IndexOf("backdrop-fluted", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyBgLayerFxTokens(EquatableArray<string> tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            string tok = tokens[i];
            if (tok.IndexOf("backdrop-fluted", StringComparison.Ordinal) >= 0 ||
                tok.IndexOf("bg-grain", StringComparison.Ordinal) >= 0 ||
                tok.IndexOf("animate-shimmer", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    public static string? EmitSource(
        string? rootNamespace,
        string? effectivePackageId,
        bool hasCssRegistry,
        EquatableArray<string> tokens,
        CustomThemeModel customTheme,
        FontPackageTable fontPackages)
    {
        string css = BuildStylesheet(tokens, customTheme, fontPackages);
        if (css.Length == 0)
        {
            return null;
        }

        string ns = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        string pkgKey = string.IsNullOrWhiteSpace(effectivePackageId) ? ns : effectivePackageId!.Trim();
        string sanitizedPkg = RaviaAssetPackageEmitter.SanitizeIdentifier(pkgKey);
        string hashHex = ComputeFnv1aHex(css);

        var sb = new StringBuilder(css.Length + 1024);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("namespace ").Append(ns).AppendLine();
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// Compile-time, zero-Node, tree-shaken Web CSS generated by <c>Ravia.Compiler</c>.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static class RaviaWebGeneratedCss");
        sb.AppendLine("    {");
        sb.Append("        /// <summary>Deterministic 64-bit FNV-1a content digest of <see cref=\"Stylesheet\"/>.</summary>").AppendLine();
        sb.Append("        public const string ContentHash = \"").Append(hashHex).AppendLine("\";");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>Tree-shaken CSS stylesheet covering all Tailwind tokens, <c>@theme</c> variables, and <c>@font-face</c> rules used in this assembly.</summary>");
        sb.Append("        public static string Stylesheet => \"").Append(EscapeCSharpString(css)).AppendLine("\";");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        if (hasCssRegistry)
        {
            sb.AppendLine();
            sb.Append("namespace Ravia.GeneratedWebCss.").Append(sanitizedPkg).AppendLine();
            sb.AppendLine("{");
            sb.AppendLine("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            sb.AppendLine("    internal static class __RaviaWebCssBootstrap");
            sb.AppendLine("    {");
            sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
            sb.AppendLine("        internal static void Initialize()");
            sb.AppendLine("        {");
            sb.Append("            global::Ravia.Web.RaviaWebCssRegistry.RegisterProvider(\"")
                .Append(EscapeCSharpString(pkgKey))
                .Append("\", static () => global::")
                .Append(ns)
                .AppendLine(".RaviaWebGeneratedCss.Stylesheet);");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
        }

        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    internal static string EscapeCssClassIdentifier(string rawToken)
    {
        var sb = new StringBuilder(rawToken.Length + 8);
        for (int i = 0; i < rawToken.Length; i++)
        {
            char c = rawToken[i];
            if (i == 0 && c >= '0' && c <= '9')
            {
                sb.Append('\\').Append(((int)c).ToString("x", CultureInfo.InvariantCulture)).Append(' ');
                continue;
            }

            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('\\').Append(c);
            }
        }

        return sb.ToString();
    }

    private static bool HasAnySanitizedFont(FontPackageTable fontPackages)
    {
        for (int p = 0; p < fontPackages.Packages.Length; p++)
        {
            if (!fontPackages.Packages[p].Fonts.IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    private static void EmitFontFaces(StringBuilder sb, FontPackageTable fontPackages)
    {
        var entries = new List<(string Family, string PackageId, string LogicalName)>();
        for (int p = 0; p < fontPackages.Packages.Length; p++)
        {
            FontPackageEntry pkg = fontPackages.Packages[p];
            for (int f = 0; f < pkg.Fonts.Length; f++)
            {
                entries.Add((pkg.Fonts[f].Family, pkg.PackageId, pkg.Fonts[f].LogicalName));
            }
        }

        entries.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Family, b.Family);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.PackageId, b.PackageId);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.LogicalName, b.LogicalName);
        });

        for (int i = 0; i < entries.Count; i++)
        {
            (string family, string pkgId, string logicalName) = entries[i];
            if (!WebCssRuleEmitter.TrySanitizeCssIdentifierString(family, out string safeFamily))
            {
                continue;
            }

            string url = $"_content/{pkgId}/{logicalName}";
            if (!IsSafeCssUrl(url))
            {
                continue;
            }

            string format = ResolveCssFontFormat(logicalName);
            sb.AppendLine("@font-face {");
            sb.Append("  font-family: \"").Append(safeFamily).AppendLine("\";");
            sb.Append("  src: url(\"").Append(url).Append("\") format(\"").Append(format).AppendLine("\");");
            sb.AppendLine("  font-display: swap;");
            sb.AppendLine("}");
        }
    }

    private static bool IsSafeCssUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            url.IndexOf("</style", StringComparison.OrdinalIgnoreCase) >= 0 ||
            url.IndexOf("..", StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        for (int i = 0; i < url.Length; i++)
        {
            char c = url[i];
            if (char.IsControl(c) || c == '"' || c == '\'' || c == '(' || c == ')' || c == '\\' || c == ';' || c == '{' || c == '}' || c == '<' || c == '>')
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveCssFontFormat(string logicalName)
    {
        if (logicalName.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)) return "opentype";
        if (logicalName.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)) return "collection";
        if (logicalName.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase)) return "woff2";
        return "truetype";
    }

    private static void EmitCustomThemeVariables(StringBuilder sb, CustomThemeModel customTheme)
    {
        EmitThemeBlock(sb, ":root, [data-ravia-theme=\"dark\"]", customTheme, isDark: true);
        EmitThemeBlock(sb, "[data-ravia-theme=\"light\"]", customTheme, isDark: false);
    }

    private static void EmitThemeBlock(StringBuilder sb, string selector, CustomThemeModel customTheme, bool isDark)
    {
        sb.Append(selector).AppendLine(" {");
        for (int i = 0; i < customTheme.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = customTheme.Colors[i];
            string cssVar;
            if (entry.IsBuiltInOverride)
            {
                if (!WebCssRuleEmitter.TryGetBuiltInCssVarName(entry.BuiltInEnumMember, out cssVar))
                {
                    continue;
                }
            }
            else
            {
                cssVar = "--ravia-custom-" + entry.TokenName;
            }

            uint rgba = isDark ? entry.DarkRgba8 : entry.LightRgba8;
            sb.Append("  ").Append(cssVar).Append(": #")
                .Append(rgba.ToString("x8", CultureInfo.InvariantCulture)).AppendLine(";");
        }

        sb.AppendLine("}");
    }

    private static void EmitCompositionVariableReset(StringBuilder sb)
    {
        sb.AppendLine("@layer ravia-reset {");
        sb.AppendLine("  *, ::before, ::after {");
        sb.AppendLine("    box-sizing: border-box;");
        sb.AppendLine("    --ravia-tx: 0px;");
        sb.AppendLine("    --ravia-ty: 0px;");
        sb.AppendLine("    --ravia-rot: 0deg;");
        sb.AppendLine("    --ravia-sx: 1;");
        sb.AppendLine("    --ravia-sy: 1;");
        sb.AppendLine("    --ravia-ring-val: 0 0 #0000;");
        sb.AppendLine("    --ravia-ring-color: var(--ravia-focus-ring);");
        sb.AppendLine("    --ravia-ring-glow-val: 0 0 #0000;");
        sb.AppendLine("    --ravia-ring-glow-color: var(--ravia-focus-ring);");
        sb.AppendLine("    --ravia-shadow-val: 0 0 #0000;");
        sb.AppendLine("    --ravia-shadow-color: var(--ravia-shadow);");
        sb.AppendLine("    --ravia-inner-shadow-val: 0 0 #0000;");
        sb.AppendLine("    --ravia-inner-shadow-color: var(--ravia-shadow);");
        sb.AppendLine("    --ravia-glass-rim-val: 0 0 #0000;");
        sb.AppendLine("    --ravia-grad-from: transparent;");
        sb.AppendLine("    --ravia-grad-via: transparent;");
        sb.AppendLine("    --ravia-grad-to: transparent;");
        sb.AppendLine("    --ravia-grad-from-pos: 0%;");
        sb.AppendLine("    --ravia-grad-via-pos: 50%;");
        sb.AppendLine("    --ravia-grad-to-pos: 100%;");
        sb.AppendLine("    --ravia-grad-stops: initial;");
        sb.AppendLine("    --ravia-bd-blur: 0px;");
        sb.AppendLine("    --ravia-bd-sat: 1;");
        sb.AppendLine("    --ravia-bd-contrast: 1;");
        sb.AppendLine("    --ravia-bg-current: transparent;");
        sb.AppendLine("    --ravia-bg-solid: initial;");
        sb.AppendLine("    --ravia-glass-fallback-bg: initial;");
        sb.AppendLine("    --ravia-shimmer-color: rgba(255, 255, 255, 0.27);");
        sb.AppendLine("    --ravia-bg-shimmer: linear-gradient(transparent, transparent);");
        sb.AppendLine("    --ravia-bg-shimmer-size: auto;");
        sb.AppendLine("    --ravia-bg-grain: linear-gradient(transparent, transparent);");
        sb.AppendLine("    --ravia-bg-fluted: linear-gradient(transparent, transparent);");
        sb.AppendLine("    --ravia-bg-grad: linear-gradient(transparent, transparent);");
        sb.AppendLine("    border-color: var(--ravia-border-subtle);");
        sb.AppendLine("  }");
        sb.AppendLine("}");
    }

    private static void EmitRequiredKeyframes(StringBuilder sb, WebCssRequiredKeyframes kf)
    {
        if ((kf & WebCssRequiredKeyframes.Spin) != 0)
        {
            sb.AppendLine("@keyframes ravia-spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }");
        }

        if ((kf & WebCssRequiredKeyframes.Pulse) != 0)
        {
            sb.AppendLine("@keyframes ravia-pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.5; } }");
        }

        if ((kf & WebCssRequiredKeyframes.Bounce) != 0)
        {
            sb.AppendLine("@keyframes ravia-bounce { 0%, 100% { transform: translateY(-25%); animation-timing-function: cubic-bezier(0.8, 0, 1, 1); } 50% { transform: none; animation-timing-function: cubic-bezier(0, 0, 0.2, 1); } }");
        }

        if ((kf & WebCssRequiredKeyframes.Ping) != 0)
        {
            sb.AppendLine("@keyframes ravia-ping { 75%, 100% { transform: scale(2); opacity: 0; } }");
        }

        if ((kf & WebCssRequiredKeyframes.Shimmer) != 0)
        {
            sb.AppendLine("@keyframes ravia-shimmer { 0% { background-position: 200% 0, 0 0, 0 0, 0 0; } 100% { background-position: -200% 0, 0 0, 0 0, 0 0; } }");
        }
    }

    private static void EmitAccessibilityFxRules(StringBuilder sb, List<WebCssRuleEntry> rules)
    {
        var shimmerRules = new List<WebCssRuleEntry>();
        var glassRules = new List<WebCssRuleEntry>();
        for (int i = 0; i < rules.Count; i++)
        {
            WebCssRuleEntry r = rules[i];
            if ((r.FxMedia & WebCssFxMediaFlags.ReducedMotionShimmer) != 0)
            {
                shimmerRules.Add(r);
            }

            if ((r.FxMedia & WebCssFxMediaFlags.ReducedTransparencyGlass) != 0)
            {
                glassRules.Add(r);
            }
        }

        if (shimmerRules.Count == 0 && glassRules.Count == 0)
        {
            return;
        }

        shimmerRules.Sort(CompareAccessibilityRuleEntries);
        glassRules.Sort(CompareAccessibilityRuleEntries);

        sb.AppendLine("@layer ravia-a11y {");
        if (shimmerRules.Count > 0)
        {
            const string shimmerDecls = "animation: none; background-position: 50% 0, 0 0, 0 0, 0 0;";
            EmitAccessibilityRuleGroup(
                sb,
                shimmerRules,
                shimmerDecls,
                "prefers-reduced-motion: reduce",
                ["[data-ravia-reduced-motion=\"1\"] "]);
        }

        if (glassRules.Count > 0)
        {
            const string glassDecls =
                "backdrop-filter: none; -webkit-backdrop-filter: none; --ravia-glass-rim-val: 0 0 #0000; --ravia-bg-fluted: linear-gradient(transparent, transparent); background-color: var(--ravia-glass-fallback-bg, var(--ravia-bg-current));";
            EmitAccessibilityRuleGroup(
                sb,
                glassRules,
                glassDecls,
                "prefers-reduced-transparency: reduce",
                ["[data-ravia-reduced-transparency=\"1\"] ", "[data-ravia-high-contrast=\"1\"] "]);
        }

        sb.AppendLine("}");
    }

    private static int CompareAccessibilityRuleEntries(WebCssRuleEntry a, WebCssRuleEntry b)
    {
        int bpCmp = a.Breakpoint.CompareTo(b.Breakpoint);
        if (bpCmp != 0) return bpCmp;
        int stCmp = a.State.CompareTo(b.State);
        if (stCmp != 0) return stCmp;
        return string.CompareOrdinal(a.RawToken, b.RawToken);
    }

    private static void EmitAccessibilityRuleGroup(
        StringBuilder sb,
        List<WebCssRuleEntry> entries,
        string decls,
        string mediaCondition,
        string[] attrPrefixes)
    {
        // Unscoped (Breakpoint == None) entries first.
        EmitAccessibilityBucket(sb, entries, TailwindBreakpoint.None, minPx: 0, decls, mediaCondition, attrPrefixes);

        // Responsive breakpoint entries wrapped in matching min-width @media guards.
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, int minPx, _) = OrderedBreakpoints[b];
            EmitAccessibilityBucket(sb, entries, bp, minPx, decls, mediaCondition, attrPrefixes);
        }
    }

    private static void EmitAccessibilityBucket(
        StringBuilder sb,
        List<WebCssRuleEntry> entries,
        TailwindBreakpoint bp,
        int minPx,
        string decls,
        string mediaCondition,
        string[] attrPrefixes)
    {
        var bucket = new List<WebCssRuleEntry>();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Breakpoint == bp)
            {
                bucket.Add(entries[i]);
            }
        }

        if (bucket.Count == 0)
        {
            return;
        }

        if (bp == TailwindBreakpoint.None)
        {
            sb.Append("  @media (").Append(mediaCondition).AppendLine(") {");
            sb.Append("    ");
            AppendAccessibilitySelectorList(sb, bucket, prefix: null);
            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");

            sb.Append("  ");
            for (int p = 0; p < attrPrefixes.Length; p++)
            {
                if (p > 0) sb.Append(", ");
                AppendAccessibilitySelectorList(sb, bucket, attrPrefixes[p]);
            }

            sb.Append(" { ").Append(decls).AppendLine(" }");
        }
        else
        {
            string minPxStr = minPx.ToString(CultureInfo.InvariantCulture);
            sb.Append("  @media (").Append(mediaCondition).Append(") and (min-width: ").Append(minPxStr).AppendLine("px) {");
            sb.Append("    ");
            AppendAccessibilitySelectorList(sb, bucket, prefix: null);
            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");

            sb.Append("  @media (min-width: ").Append(minPxStr).AppendLine("px) {");
            sb.Append("    ");
            for (int p = 0; p < attrPrefixes.Length; p++)
            {
                if (p > 0) sb.Append(", ");
                AppendAccessibilitySelectorList(sb, bucket, attrPrefixes[p]);
            }

            sb.Append(" { ").Append(decls).AppendLine(" }");
            sb.AppendLine("  }");
        }
    }

    private static void AppendAccessibilitySelectorList(StringBuilder sb, List<WebCssRuleEntry> entries, string? prefix)
    {
        bool first = true;
        for (int i = 0; i < entries.Count; i++)
        {
            WebCssRuleEntry entry = entries[i];
            string escaped = EscapeCssClassIdentifier(entry.RawToken);
            if (!first) sb.Append(", ");
            first = false;

            switch (entry.State)
            {
                case WebCssVariantState.Hover:
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append(":hover");
                    break;
                case WebCssVariantState.Focus:
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append(":focus, ");
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append(":focus-visible");
                    break;
                case WebCssVariantState.Active:
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append(":active");
                    break;
                case WebCssVariantState.Disabled:
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append(":disabled, ");
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped).Append("[aria-disabled=\"true\"]");
                    break;
                default:
                    if (prefix is not null) sb.Append(prefix);
                    sb.Append('.').Append(escaped);
                    break;
            }
        }
    }

    private static bool HasRulesForBreakpoint(List<WebCssRuleEntry> rules, TailwindBreakpoint bp)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            if (rules[i].Breakpoint == bp)
            {
                return true;
            }
        }

        return false;
    }

    private static void EmitLayeredBaseRules(
        StringBuilder sb,
        List<WebCssRuleEntry> rules,
        TailwindBreakpoint bp,
        string indent,
        bool useShortSubLayers = false)
    {
        for (byte rank = 0; rank <= 3; rank++)
        {
            var bucket = new List<WebCssRuleEntry>();
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].Breakpoint == bp && rules[i].State == WebCssVariantState.None && rules[i].CascadeRank == rank)
                {
                    bucket.Add(rules[i]);
                }
            }

            if (bucket.Count == 0)
            {
                continue;
            }

            bucket.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.RawToken, b.RawToken));
            string layerName = useShortSubLayers ? ("r" + rank.ToString(CultureInfo.InvariantCulture)) : RankLayerNames[rank];
            sb.Append(indent).Append("@layer ").Append(layerName).AppendLine(" {");
            EmitRuleLines(sb, bucket, WebCssVariantState.None, indent + "  ");
            sb.Append(indent).AppendLine("}");
        }
    }

    private static void EmitLayeredStateRules(
        StringBuilder sb,
        List<WebCssRuleEntry> rules,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        string layerName,
        string indent)
    {
        bool hasAny = false;
        for (int i = 0; i < rules.Count; i++)
        {
            if (rules[i].Breakpoint == bp && rules[i].State == state)
            {
                hasAny = true;
                break;
            }
        }

        if (!hasAny)
        {
            return;
        }

        sb.Append(indent).Append("@layer ").Append(layerName).AppendLine(" {");
        sb.Append(indent).AppendLine("  @layer r0, r1, r2, r3;");
        for (byte rank = 0; rank <= 3; rank++)
        {
            var rankBucket = new List<WebCssRuleEntry>();
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].Breakpoint == bp && rules[i].State == state && rules[i].CascadeRank == rank)
                {
                    rankBucket.Add(rules[i]);
                }
            }

            if (rankBucket.Count == 0)
            {
                continue;
            }

            rankBucket.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.RawToken, b.RawToken));
            sb.Append(indent).Append("  @layer r").Append(rank.ToString(CultureInfo.InvariantCulture)).AppendLine(" {");
            EmitRuleLines(sb, rankBucket, state, indent + "    ");
            sb.Append(indent).AppendLine("  }");
        }

        sb.Append(indent).AppendLine("}");
    }

    private static void EmitRuleLines(
        StringBuilder sb,
        List<WebCssRuleEntry> bucket,
        WebCssVariantState state,
        string indent)
    {
        for (int i = 0; i < bucket.Count; i++)
        {
            WebCssRuleEntry r = bucket[i];
            string escaped = EscapeCssClassIdentifier(r.RawToken);
            sb.Append(indent);
            switch (state)
            {
                case WebCssVariantState.None:
                    sb.Append('.').Append(escaped);
                    break;
                case WebCssVariantState.Hover:
                    sb.Append('.').Append(escaped).Append(":hover");
                    break;
                case WebCssVariantState.Focus:
                    sb.Append('.').Append(escaped).Append(":focus, .").Append(escaped).Append(":focus-visible");
                    break;
                case WebCssVariantState.Active:
                    sb.Append('.').Append(escaped).Append(":active");
                    break;
                case WebCssVariantState.Disabled:
                    sb.Append('.').Append(escaped).Append(":disabled, .").Append(escaped).Append("[aria-disabled=\"true\"]");
                    break;
            }

            sb.Append(" { ").Append(r.Declarations).AppendLine(" }");
        }
    }

    private static string ComputeFnv1aHex(string text)
    {
        ulong hash = 14695981039346656037UL;
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        for (int i = 0; i < utf8.Length; i++)
        {
            hash ^= utf8[i];
            hash *= 1099511628211UL;
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static string EscapeCSharpString(string value)
    {
        var sb = new StringBuilder(value.Length + 32);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }
}
