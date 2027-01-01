using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ravia.Tests.SharedData;

/// <summary>
/// Test-only deterministic CSS Cascade Level 5 evaluator supporting first-seen nested <c>@layer</c>
/// trees (including the §6.4.1 unnested-outranks-nested rule), <c>@media</c> viewport &amp; accessibility
/// queries, <c>:where(:dir(ltr|rtl))</c>, <c>:not([data-ravia-unstyled="1"])</c>, interactive pseudo-classes,
/// logical-to-physical property expansion, <c>var()</c> resolution, winning origin attribution, and box bounds.
/// </summary>
internal sealed class LaneBM16WebCascadeEvaluator
{
    public sealed record EvaluationContext(
        string DesignSystem = "default",
        bool IsDark = true,
        float ViewportWidth = 1024f,
        bool IsRtl = false,
        bool ReducedTransparency = false,
        bool HighContrast = false,
        bool ReducedMotion = false,
        bool IsHovered = false,
        bool IsFocused = false,
        bool IsActive = false,
        bool IsDisabled = false);

    public sealed record ElementDescriptor(
        string TagName,
        IReadOnlyList<string> Classes,
        IReadOnlyDictionary<string, string> Attributes,
        string? InlineStyle = null,
        ElementDescriptor? Parent = null);

    public sealed record ComputedDeclaration(
        string Value,
        string WinningLayerPath,
        StyleOrigin WinningOrigin,
        bool FromInlineStyle);

    public sealed class ComputedStyleResult
    {
        public Dictionary<string, ComputedDeclaration> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> CustomProperties { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string Get(string prop, string fallback = "") =>
            Properties.TryGetValue(prop, out ComputedDeclaration? decl) ? decl.Value : fallback;

        public StyleOrigin GetOrigin(string prop) =>
            Properties.TryGetValue(prop, out ComputedDeclaration? decl) ? decl.WinningOrigin : StyleOrigin.VisualDefault;

        public string GetLayerPath(string prop) =>
            Properties.TryGetValue(prop, out ComputedDeclaration? decl) ? decl.WinningLayerPath : string.Empty;

        public float GetPx(string prop, float fallback = 0f)
        {
            string raw = Get(prop);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            raw = raw.Trim();
            if (raw.EndsWith("px", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(raw.Substring(0, raw.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out float px))
            {
                return px;
            }

            if (raw.EndsWith("rem", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(raw.Substring(0, raw.Length - 3), NumberStyles.Float, CultureInfo.InvariantCulture, out float rem))
            {
                return rem * 16f;
            }

            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float num))
            {
                return num;
            }

            return fallback;
        }

        public Edges GetPadding() => new(
            GetPx("padding-top"),
            GetPx("padding-right"),
            GetPx("padding-bottom"),
            GetPx("padding-left"));

        public (float Width, float Height) ComputeBoxBounds(float intrinsicContentWidth = 40f, float intrinsicContentHeight = 16f)
        {
            float padX = GetPx("padding-left") + GetPx("padding-right");
            float padY = GetPx("padding-top") + GetPx("padding-bottom");
            float borderX = GetPx("border-left-width") + GetPx("border-right-width");
            float borderY = GetPx("border-top-width") + GetPx("border-bottom-width");

            string rawW = Get("width");
            float w = !string.IsNullOrWhiteSpace(rawW) && !string.Equals(rawW, "auto", StringComparison.OrdinalIgnoreCase)
                ? GetPx("width")
                : intrinsicContentWidth + padX + borderX;

            string rawMinW = Get("min-width");
            if (!string.IsNullOrWhiteSpace(rawMinW) && !string.Equals(rawMinW, "auto", StringComparison.OrdinalIgnoreCase))
            {
                w = MathF.Max(w, GetPx("min-width"));
            }

            string rawH = Get("height");
            float h = !string.IsNullOrWhiteSpace(rawH) && !string.Equals(rawH, "auto", StringComparison.OrdinalIgnoreCase)
                ? GetPx("height")
                : intrinsicContentHeight + padY + borderY;

            string rawMinH = Get("min-height");
            if (!string.IsNullOrWhiteSpace(rawMinH) && !string.Equals(rawMinH, "auto", StringComparison.OrdinalIgnoreCase))
            {
                h = MathF.Max(h, GetPx("min-height"));
            }

            return (w, h);
        }
    }

    private sealed class LayerNode
    {
        public readonly string Name;
        public readonly List<LayerNode> Children = [];
        public LayerNode(string name) => Name = name;

        public LayerNode GetOrAddChild(string name)
        {
            for (int i = 0; i < Children.Count; i++)
            {
                if (string.Equals(Children[i].Name, name, StringComparison.Ordinal))
                {
                    return Children[i];
                }
            }

            var child = new LayerNode(name);
            Children.Add(child);
            return child;
        }
    }

    private sealed record MediaGuard(float? MinWidthPx, bool RequireReducedTransparency, bool RequireReducedMotion);

    private sealed record CssRule(
        string Selector,
        string LayerPath,
        bool IsUnlayered,
        int SourceOrder,
        List<MediaGuard> MediaGuards,
        List<(string Prop, string Value)> Declarations);

    private readonly LayerNode _rootLayer = new(string.Empty);
    private readonly List<CssRule> _rules = [];
    private int _nextOrder;

    public static LaneBM16WebCascadeEvaluator Parse(params string[] stylesheets)
    {
        var eval = new LaneBM16WebCascadeEvaluator();
        foreach (string css in stylesheets)
        {
            if (!string.IsNullOrWhiteSpace(css))
            {
                eval.ParseStylesheet(css);
            }
        }

        return eval;
    }

    public ComputedStyleResult Evaluate(ElementDescriptor element, EvaluationContext ctx)
    {
        Dictionary<string, int> layerRanks = ComputeLayerRanks();
        int unlayeredRank = layerRanks.Count + 1000;

        // Pass 1: resolve root custom properties (:root, [data-ravia-theme], [data-ravia-system], [data-ravia-high-contrast])
        var rootVars = new Dictionary<string, (string Val, int LayerRank, int Spec, int Order)>(StringComparer.OrdinalIgnoreCase);
        var elemProps = new Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)>(StringComparer.OrdinalIgnoreCase);

        bool effectiveIsRtl = ResolveEffectiveIsRtl(element);
        for (int i = 0; i < _rules.Count; i++)
        {
            CssRule rule = _rules[i];
            if (!MatchesMediaGuards(rule.MediaGuards, ctx))
            {
                continue;
            }

            int rank = rule.IsUnlayered ? unlayeredRank : layerRanks[rule.LayerPath];
            string[] selectorList = SplitTopLevel(rule.Selector, ',');
            foreach (string rawSel in selectorList)
            {
                string sel = rawSel.Trim();
                if (sel.Length == 0) continue;

                if (TryMatchRootSelector(sel, ctx, out int rootSpec))
                {
                    foreach ((string p, string v) in rule.Declarations)
                    {
                        if (p.StartsWith("--", StringComparison.Ordinal))
                        {
                            ApplyWinner(rootVars, p, v, rank, rootSpec, rule.SourceOrder);
                        }
                    }
                }

                if (TryMatchElementSelector(sel, element, ctx, out int elemSpec))
                {
                    foreach ((string p, string v) in rule.Declarations)
                    {
                        ExpandAndApplyDeclaration(elemProps, p, v, rank, elemSpec, rule.SourceOrder, rule.LayerPath, isInline: false, effectiveIsRtl);
                    }
                }
            }
        }

        // Inline style beats author layers (CSS Cascade Level 5).
        if (!string.IsNullOrWhiteSpace(element.InlineStyle))
        {
            int inlineRank = unlayeredRank + 1000;
            foreach ((string p, string v) in ParseDeclarations(element.InlineStyle!))
            {
                ExpandAndApplyDeclaration(elemProps, p, v, inlineRank, int.MaxValue, int.MaxValue, "inline", isInline: true, effectiveIsRtl);
            }
        }

        var result = new ComputedStyleResult();
        foreach (KeyValuePair<string, (string Val, int LayerRank, int Spec, int Order)> kv in rootVars)
        {
            result.CustomProperties[kv.Key] = kv.Value.Val;
        }

        foreach (KeyValuePair<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> kv in elemProps)
        {
            if (kv.Key.StartsWith("--", StringComparison.Ordinal))
            {
                if (string.Equals(kv.Value.Val.Trim(), "initial", StringComparison.OrdinalIgnoreCase))
                {
                    result.CustomProperties.Remove(kv.Key);
                }
                else
                {
                    result.CustomProperties[kv.Key] = kv.Value.Val;
                }
            }
        }

        foreach (KeyValuePair<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> kv in elemProps)
        {
            if (kv.Key.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            string resolved = ResolveCssVars(kv.Value.Val, result.CustomProperties, depth: 0);
            StyleOrigin origin = MapLayerPathToOrigin(kv.Value.LayerPath, kv.Value.IsInline);
            result.Properties[kv.Key] = new ComputedDeclaration(resolved, kv.Value.LayerPath, origin, kv.Value.IsInline);
        }

        return result;
    }

    private Dictionary<string, int> ComputeLayerRanks()
    {
        // CSS Cascade Level 5 §6.4.1: nested sub-layers are ordered BEFORE direct unnested rules of their parent!
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        int nextRank = 0;

        void Visit(LayerNode node, string prefix)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                LayerNode child = node.Children[i];
                string full = prefix.Length == 0 ? child.Name : prefix + "." + child.Name;
                Visit(child, full);
            }

            if (prefix.Length > 0)
            {
                ranks[prefix] = nextRank++;
            }
        }

        Visit(_rootLayer, string.Empty);
        return ranks;
    }

    private void ParseStylesheet(string css)
    {
        string cleaned = Regex.Replace(css, @"/\*[\s\S]*?\*/", string.Empty);
        int pos = 0;
        ParseBlock(cleaned, ref pos, layerStack: [], mediaGuards: []);
    }

    private void ParseBlock(string css, ref int pos, List<string> layerStack, List<MediaGuard> mediaGuards)
    {
        while (pos < css.Length)
        {
            SkipWs(css, ref pos);
            if (pos >= css.Length) break;
            if (css[pos] == '}')
            {
                pos++;
                return;
            }

            if (css[pos] == '@')
            {
                int start = pos;
                while (pos < css.Length && css[pos] != '{' && css[pos] != ';') pos++;
                string header = css.Substring(start, pos - start).Trim();
                if (pos < css.Length && css[pos] == ';')
                {
                    pos++;
                    if (header.StartsWith("@layer", StringComparison.OrdinalIgnoreCase))
                    {
                        string names = header.Substring(6).Trim();
                        foreach (string rawName in names.Split(','))
                        {
                            string n = rawName.Trim();
                            if (n.Length > 0) RegisterLayerPath(layerStack, n);
                        }
                    }

                    continue;
                }

                if (pos < css.Length && css[pos] == '{')
                {
                    pos++;
                    if (header.StartsWith("@layer", StringComparison.OrdinalIgnoreCase))
                    {
                        string name = header.Substring(6).Trim();
                        int added = PushLayerPath(layerStack, name);
                        ParseBlock(css, ref pos, layerStack, mediaGuards);
                        layerStack.RemoveRange(layerStack.Count - added, added);
                    }
                    else if (header.StartsWith("@media", StringComparison.OrdinalIgnoreCase))
                    {
                        MediaGuard guard = ParseMediaGuard(header.Substring(6));
                        mediaGuards.Add(guard);
                        ParseBlock(css, ref pos, layerStack, mediaGuards);
                        mediaGuards.RemoveAt(mediaGuards.Count - 1);
                    }
                    else
                    {
                        SkipBraceBody(css, ref pos);
                    }
                }

                continue;
            }

            int selStart = pos;
            while (pos < css.Length && css[pos] != '{' && css[pos] != '}') pos++;
            if (pos >= css.Length || css[pos] == '}')
            {
                if (pos < css.Length) pos++;
                return;
            }

            string selector = css.Substring(selStart, pos - selStart).Trim();
            pos++; // skip '{'
            int bodyStart = pos;
            int depth = 1;
            while (pos < css.Length && depth > 0)
            {
                if (css[pos] == '{') depth++;
                else if (css[pos] == '}') depth--;
                pos++;
            }

            string body = css.Substring(bodyStart, Math.Max(0, pos - bodyStart - 1));
            List<(string Prop, string Value)> decls = ParseDeclarations(body);
            if (decls.Count > 0 && selector.Length > 0)
            {
                string layerPath = string.Join(".", layerStack);
                if (layerPath.Length > 0) EnsureLayerPathRegistered(layerStack);
                _rules.Add(new CssRule(
                    selector,
                    layerPath,
                    IsUnlayered: layerStack.Count == 0,
                    _nextOrder++,
                    new List<MediaGuard>(mediaGuards),
                    decls));
            }
        }
    }

    private void RegisterLayerPath(List<string> currentStack, string dottedName)
    {
        LayerNode node = _rootLayer;
        for (int i = 0; i < currentStack.Count; i++) node = node.GetOrAddChild(currentStack[i]);
        foreach (string seg in dottedName.Split('.'))
        {
            string s = seg.Trim();
            if (s.Length > 0) node = node.GetOrAddChild(s);
        }
    }

    private int PushLayerPath(List<string> currentStack, string dottedName)
    {
        LayerNode node = _rootLayer;
        for (int i = 0; i < currentStack.Count; i++) node = node.GetOrAddChild(currentStack[i]);
        int added = 0;
        foreach (string seg in dottedName.Split('.'))
        {
            string s = seg.Trim();
            if (s.Length > 0)
            {
                currentStack.Add(s);
                node = node.GetOrAddChild(s);
                added++;
            }
        }

        return added;
    }

    private void EnsureLayerPathRegistered(List<string> stack)
    {
        LayerNode node = _rootLayer;
        for (int i = 0; i < stack.Count; i++) node = node.GetOrAddChild(stack[i]);
    }

    private static MediaGuard ParseMediaGuard(string cond)
    {
        float? minW = null;
        Match m = Regex.Match(cond, @"min-width\s*:\s*([0-9.]+)px", RegexOptions.IgnoreCase);
        if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float px))
        {
            minW = px;
        }

        bool rt = cond.Contains("prefers-reduced-transparency: reduce", StringComparison.OrdinalIgnoreCase);
        bool rm = cond.Contains("prefers-reduced-motion: reduce", StringComparison.OrdinalIgnoreCase);
        return new MediaGuard(minW, rt, rm);
    }

    private static bool MatchesMediaGuards(List<MediaGuard> guards, EvaluationContext ctx)
    {
        for (int i = 0; i < guards.Count; i++)
        {
            MediaGuard g = guards[i];
            if (g.MinWidthPx.HasValue && ctx.ViewportWidth < g.MinWidthPx.Value) return false;
            if (g.RequireReducedTransparency && !ctx.ReducedTransparency) return false;
            if (g.RequireReducedMotion && !ctx.ReducedMotion) return false;
        }

        return true;
    }

    private static bool TryMatchRootSelector(string sel, EvaluationContext ctx, out int specificity)
    {
        specificity = 0;
        if (sel.Contains(' ')) return false;
        if (string.Equals(sel, ":root", StringComparison.Ordinal))
        {
            specificity = 10;
            return true;
        }

        if (sel.StartsWith("[", StringComparison.Ordinal))
        {
            return TryMatchRootCompound(sel, ctx, out specificity);
        }

        return false;
    }

    private static bool TryMatchRootCompound(string compound, EvaluationContext ctx, out int spec)
    {
        spec = 0;
        int i = 0;
        while (i < compound.Length)
        {
            if (compound[i] == '[')
            {
                int end = compound.IndexOf(']', i);
                if (end < 0) return false;
                string attrExpr = compound.Substring(i + 1, end - i - 1);
                if (!MatchRootAttr(attrExpr, ctx)) return false;
                spec += 10;
                i = end + 1;
            }
            else
            {
                return false;
            }
        }

        return spec > 0;
    }

    private static bool MatchRootAttr(string expr, EvaluationContext ctx)
    {
        int eq = expr.IndexOf('=');
        if (eq <= 0) return false;
        string name = expr.Substring(0, eq).Trim();
        string val = expr.Substring(eq + 1).Trim().Trim('"');
        return name switch
        {
            "data-ravia-system" => string.Equals(ctx.DesignSystem, val, StringComparison.Ordinal),
            "data-ravia-theme" => string.Equals(ctx.IsDark ? "dark" : "light", val, StringComparison.Ordinal),
            "data-ravia-reduced-transparency" => ctx.ReducedTransparency && val == "1",
            "data-ravia-high-contrast" => ctx.HighContrast && val == "1",
            "data-ravia-reduced-motion" => ctx.ReducedMotion && val == "1",
            _ => false,
        };
    }

    private static bool TryMatchElementSelector(string sel, ElementDescriptor el, EvaluationContext ctx, out int specificity)
    {
        specificity = 0;
        if (sel is "*" or "::before" or "::after" or "*, ::before, ::after")
        {
            return true;
        }

        List<string> parts = SplitCombinatorSpace(sel);
        if (parts.Count == 1)
        {
            return TryMatchElementCompound(parts[0], el, ctx, out specificity);
        }

        if (parts.Count == 2)
        {
            if (!TryMatchRootCompound(parts[0], ctx, out int rootSpec)) return false;
            if (!TryMatchElementCompound(parts[1], el, ctx, out int elemSpec)) return false;
            specificity = rootSpec + elemSpec;
            return true;
        }

        return false;
    }

    private static bool TryMatchElementCompound(string compound, ElementDescriptor el, EvaluationContext ctx, out int spec)
    {
        spec = 0;
        int i = 0;
        while (i < compound.Length)
        {
            char c = compound[i];
            if (c == '.')
            {
                i++;
                string cls = ReadCssIdent(compound, ref i);
                if (!el.Classes.Contains(cls, StringComparer.Ordinal)) return false;
                spec += 10;
            }
            else if (c == '[')
            {
                int end = compound.IndexOf(']', i);
                if (end < 0) return false;
                if (!MatchElementAttr(compound.Substring(i + 1, end - i - 1), el, ctx)) return false;
                spec += 10;
                i = end + 1;
            }
            else if (c == ':')
            {
                if (compound.AsSpan(i).StartsWith(":where(", StringComparison.Ordinal))
                {
                    int close = FindMatchingParen(compound, i + 6);
                    string inner = compound.Substring(i + 7, close - (i + 7)).Trim();
                    if (!MatchWhereInner(inner, el, ctx)) return false;
                    // :where(...) has strictly 0 specificity!
                    i = close + 1;
                }
                else if (compound.AsSpan(i).StartsWith(":not(", StringComparison.Ordinal))
                {
                    int close = FindMatchingParen(compound, i + 4);
                    string inner = compound.Substring(i + 5, close - (i + 5)).Trim();
                    if (TryMatchElementCompound(inner, el, ctx, out int innerSpec)) return false;
                    spec += innerSpec;
                    i = close + 1;
                }
                else
                {
                    i++;
                    string pseudo = ReadCssIdent(compound, ref i);
                    bool ok = pseudo switch
                    {
                        "hover" => ctx.IsHovered,
                        "focus" or "focus-visible" => ctx.IsFocused,
                        "active" => ctx.IsActive,
                        "disabled" => ctx.IsDisabled,
                        _ => false,
                    };
                    if (!ok) return false;
                    spec += 10;
                }
            }
            else if (c == '*')
            {
                i++;
            }
            else if (char.IsLetter(c))
            {
                string tag = ReadCssIdent(compound, ref i);
                if (!string.Equals(el.TagName, tag, StringComparison.OrdinalIgnoreCase)) return false;
                spec += 1;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Resolves HTML directionality strictly from the <c>dir</c> attribute on <paramref name="el"/>
    /// or its nearest ancestor with an explicit <c>dir="rtl"</c> / <c>dir="ltr"</c> attribute (matching
    /// real browser <c>:dir()</c> semantics for Ravia-emitted DOM, which never writes <c>dir="auto"</c>).
    /// </summary>
    internal static bool ResolveEffectiveIsRtl(ElementDescriptor el)
    {
        ElementDescriptor? cursor = el;
        while (cursor is not null)
        {
            if (cursor.Attributes.TryGetValue("dir", out string? dir))
            {
                if (string.Equals(dir, "rtl", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(dir, "ltr", StringComparison.OrdinalIgnoreCase)) return false;
            }

            cursor = cursor.Parent;
        }

        return false;
    }

    private static bool MatchWhereInner(string inner, ElementDescriptor el, EvaluationContext ctx)
    {
        if (string.Equals(inner, ":dir(ltr)", StringComparison.Ordinal)) return !ResolveEffectiveIsRtl(el);
        if (string.Equals(inner, ":dir(rtl)", StringComparison.Ordinal)) return ResolveEffectiveIsRtl(el);
        return TryMatchElementCompound(inner, el, ctx, out _);
    }

    private static bool MatchElementAttr(string expr, ElementDescriptor el, EvaluationContext ctx)
    {
        int eq = expr.IndexOf('=');
        if (eq <= 0) return el.Attributes.ContainsKey(expr.Trim());
        string name = expr.Substring(0, eq).Trim();
        string val = expr.Substring(eq + 1).Trim().Trim('"');
        if (string.Equals(name, "aria-disabled", StringComparison.Ordinal) && val == "true" && ctx.IsDisabled)
        {
            return true;
        }

        return el.Attributes.TryGetValue(name, out string? actual) && string.Equals(actual, val, StringComparison.Ordinal);
    }

    private static void ExpandAndApplyDeclaration(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> map,
        string prop,
        string val,
        int rank,
        int spec,
        int order,
        string layerPath,
        bool isInline,
        bool isRtl)
    {
        switch (prop.ToLowerInvariant())
        {
            case "padding":
                ExpandBoxEdges(map, "padding", val, rank, spec, order, layerPath, isInline);
                return;
            case "margin":
                ExpandBoxEdges(map, "margin", val, rank, spec, order, layerPath, isInline);
                return;
            case "padding-inline-start":
                ApplyElemWinner(map, isRtl ? "padding-right" : "padding-left", val, rank, spec, order, layerPath, isInline);
                return;
            case "padding-inline-end":
                ApplyElemWinner(map, isRtl ? "padding-left" : "padding-right", val, rank, spec, order, layerPath, isInline);
                return;
            case "margin-inline-start":
                ApplyElemWinner(map, isRtl ? "margin-right" : "margin-left", val, rank, spec, order, layerPath, isInline);
                return;
            case "margin-inline-end":
                ApplyElemWinner(map, isRtl ? "margin-left" : "margin-right", val, rank, spec, order, layerPath, isInline);
                return;
            case "inset-inline-start":
                ApplyElemWinner(map, isRtl ? "right" : "left", val, rank, spec, order, layerPath, isInline);
                return;
            case "inset-inline-end":
                ApplyElemWinner(map, isRtl ? "left" : "right", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-inline-start-width":
                ApplyElemWinner(map, isRtl ? "border-right-width" : "border-left-width", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-inline-end-width":
                ApplyElemWinner(map, isRtl ? "border-left-width" : "border-right-width", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-inline-start-style":
                ApplyElemWinner(map, isRtl ? "border-right-style" : "border-left-style", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-inline-end-style":
                ApplyElemWinner(map, isRtl ? "border-left-style" : "border-right-style", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-start-start-radius":
                ApplyElemWinner(map, isRtl ? "border-top-right-radius" : "border-top-left-radius", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-end-start-radius":
                ApplyElemWinner(map, isRtl ? "border-bottom-right-radius" : "border-bottom-left-radius", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-start-end-radius":
                ApplyElemWinner(map, isRtl ? "border-top-left-radius" : "border-top-right-radius", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-end-end-radius":
                ApplyElemWinner(map, isRtl ? "border-bottom-left-radius" : "border-bottom-right-radius", val, rank, spec, order, layerPath, isInline);
                return;
            case "border-radius":
                ExpandCorners(map, val, rank, spec, order, layerPath, isInline);
                return;
            case "border-width":
                ExpandBorderWidths(map, val, rank, spec, order, layerPath, isInline);
                return;
            case "gap":
                {
                    string[] gParts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (gParts.Length >= 1) ApplyElemWinner(map, "row-gap", gParts[0], rank, spec, order, layerPath, isInline);
                    if (gParts.Length >= 1) ApplyElemWinner(map, "column-gap", gParts.Length >= 2 ? gParts[1] : gParts[0], rank, spec, order, layerPath, isInline);
                    return;
                }
            case "border":
                if (string.Equals(val.Trim(), "none", StringComparison.OrdinalIgnoreCase))
                {
                    ExpandBorderWidths(map, "0px", rank, spec, order, layerPath, isInline);
                    ApplyElemWinner(map, "border-style", "none", rank, spec, order, layerPath, isInline);
                    return;
                }

                string[] bParts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (bParts.Length >= 1) ExpandBorderWidths(map, bParts[0], rank, spec, order, layerPath, isInline);
                if (bParts.Length >= 2) ApplyElemWinner(map, "border-style", bParts[1], rank, spec, order, layerPath, isInline);
                if (bParts.Length >= 3) ApplyElemWinner(map, "border-color", string.Join(" ", bParts.Skip(2)), rank, spec, order, layerPath, isInline);
                return;
            default:
                ApplyElemWinner(map, prop, val, rank, spec, order, layerPath, isInline);
                return;
        }
    }

    private static void ExpandBorderWidths(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> map,
        string val,
        int rank,
        int spec,
        int order,
        string layerPath,
        bool isInline)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        (string t, string r, string b, string l) = parts.Length switch
        {
            1 => (parts[0], parts[0], parts[0], parts[0]),
            2 => (parts[0], parts[1], parts[0], parts[1]),
            3 => (parts[0], parts[1], parts[2], parts[1]),
            >= 4 => (parts[0], parts[1], parts[2], parts[3]),
            _ => ("0px", "0px", "0px", "0px"),
        };
        ApplyElemWinner(map, "border-width", parts.Length > 0 ? parts[0] : "0px", rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-top-width", t, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-right-width", r, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-bottom-width", b, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-left-width", l, rank, spec, order, layerPath, isInline);
    }

    private static void ExpandCorners(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> map,
        string val,
        int rank,
        int spec,
        int order,
        string layerPath,
        bool isInline)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        (string tl, string tr, string br, string bl) = parts.Length switch
        {
            1 => (parts[0], parts[0], parts[0], parts[0]),
            2 => (parts[0], parts[1], parts[0], parts[1]),
            3 => (parts[0], parts[1], parts[2], parts[1]),
            >= 4 => (parts[0], parts[1], parts[2], parts[3]),
            _ => ("0px", "0px", "0px", "0px"),
        };
        ApplyElemWinner(map, "border-radius", parts.Length > 0 ? parts[0] : "0px", rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-top-left-radius", tl, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-top-right-radius", tr, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-bottom-right-radius", br, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, "border-bottom-left-radius", bl, rank, spec, order, layerPath, isInline);
    }

    private static void ExpandBoxEdges(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> map,
        string prefix,
        string val,
        int rank,
        int spec,
        int order,
        string layerPath,
        bool isInline)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        (string t, string r, string b, string l) = parts.Length switch
        {
            1 => (parts[0], parts[0], parts[0], parts[0]),
            2 => (parts[0], parts[1], parts[0], parts[1]),
            3 => (parts[0], parts[1], parts[2], parts[1]),
            >= 4 => (parts[0], parts[1], parts[2], parts[3]),
            _ => ("0px", "0px", "0px", "0px"),
        };
        ApplyElemWinner(map, prefix + "-top", t, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, prefix + "-right", r, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, prefix + "-bottom", b, rank, spec, order, layerPath, isInline);
        ApplyElemWinner(map, prefix + "-left", l, rank, spec, order, layerPath, isInline);
    }

    private static void ApplyWinner(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order)> map,
        string prop,
        string val,
        int rank,
        int spec,
        int order)
    {
        if (!map.TryGetValue(prop, out var existing) ||
            rank > existing.LayerRank ||
            (rank == existing.LayerRank && (spec > existing.Spec || (spec == existing.Spec && order >= existing.Order))))
        {
            map[prop] = (val, rank, spec, order);
        }
    }

    private static void ApplyElemWinner(
        Dictionary<string, (string Val, int LayerRank, int Spec, int Order, string LayerPath, bool IsInline)> map,
        string prop,
        string val,
        int rank,
        int spec,
        int order,
        string layerPath,
        bool isInline)
    {
        if (!map.TryGetValue(prop, out var existing) ||
            rank > existing.LayerRank ||
            (rank == existing.LayerRank && (spec > existing.Spec || (spec == existing.Spec && order >= existing.Order))))
        {
            map[prop] = (val, rank, spec, order, layerPath, isInline);
        }
    }

    private static string ResolveCssVars(string value, Dictionary<string, string> vars, int depth)
    {
        if (depth > 8 || !value.Contains("var(", StringComparison.Ordinal))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        int i = 0;
        while (i < value.Length)
        {
            int idx = value.IndexOf("var(", i, StringComparison.Ordinal);
            if (idx < 0)
            {
                sb.Append(value, i, value.Length - i);
                break;
            }

            sb.Append(value, i, idx - i);
            int close = FindMatchingParen(value, idx + 3);
            string inner = value.Substring(idx + 4, close - (idx + 4));
            int comma = FindTopLevelComma(inner);
            string varName = (comma >= 0 ? inner.Substring(0, comma) : inner).Trim();
            string? fallback = comma >= 0 ? inner.Substring(comma + 1).Trim() : null;

            if (vars.TryGetValue(varName, out string? found) &&
                !string.Equals(found.Trim(), "initial", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(ResolveCssVars(found, vars, depth + 1));
            }
            else if (fallback is not null)
            {
                sb.Append(ResolveCssVars(fallback, vars, depth + 1));
            }
            else
            {
                sb.Append("var(").Append(varName).Append(')');
            }

            i = close + 1;
        }

        return sb.ToString();
    }

    private static StyleOrigin MapLayerPathToOrigin(string layerPath, bool isInline)
    {
        if (isInline) return StyleOrigin.LocalStyle;
        if (layerPath.Contains("ravia-a11y", StringComparison.Ordinal)) return StyleOrigin.Safety;
        if (layerPath.Contains("orig-local", StringComparison.Ordinal)) return StyleOrigin.LocalStyle;
        if (layerPath.Contains("ravia-r0", StringComparison.Ordinal) ||
            layerPath.Contains("ravia-r1", StringComparison.Ordinal) ||
            layerPath.Contains("ravia-r2", StringComparison.Ordinal) ||
            layerPath.Contains("ravia-r3", StringComparison.Ordinal) ||
            layerPath.EndsWith(".r0", StringComparison.Ordinal) && !layerPath.Contains("orig-", StringComparison.Ordinal) ||
            layerPath.EndsWith(".r1", StringComparison.Ordinal) && !layerPath.Contains("orig-", StringComparison.Ordinal) ||
            layerPath.EndsWith(".r2", StringComparison.Ordinal) && !layerPath.Contains("orig-", StringComparison.Ordinal) ||
            layerPath.EndsWith(".r3", StringComparison.Ordinal) && !layerPath.Contains("orig-", StringComparison.Ordinal))
        {
            return StyleOrigin.LocalClass;
        }

        if (layerPath.Contains("orig-class", StringComparison.Ordinal)) return StyleOrigin.PublicClass;
        if (layerPath.Contains("orig-variant", StringComparison.Ordinal)) return StyleOrigin.Variant;
        if (layerPath.Contains("orig-scope", StringComparison.Ordinal)) return StyleOrigin.Scope;
        if (layerPath.Contains("orig-global", StringComparison.Ordinal)) return StyleOrigin.GlobalBase;
        return StyleOrigin.VisualDefault;
    }

    private static List<(string Prop, string Value)> ParseDeclarations(string body)
    {
        var list = new List<(string, string)>();
        foreach (string stmt in SplitTopLevel(body, ';'))
        {
            int colon = stmt.IndexOf(':');
            if (colon <= 0) continue;
            string prop = stmt.Substring(0, colon).Trim();
            string val = stmt.Substring(colon + 1).Trim();
            if (prop.Length > 0 && val.Length > 0) list.Add((prop, val));
        }

        return list;
    }

    private static string[] SplitTopLevel(string input, char sep)
    {
        var parts = new List<string>();
        int start = 0;
        int parens = 0;
        int brackets = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '(') parens++;
            else if (c == ')') parens = Math.Max(0, parens - 1);
            else if (c == '[') brackets++;
            else if (c == ']') brackets = Math.Max(0, brackets - 1);
            else if (c == sep && parens == 0 && brackets == 0)
            {
                parts.Add(input.Substring(start, i - start));
                start = i + 1;
            }
        }

        parts.Add(input.Substring(start));
        return parts.ToArray();
    }

    private static List<string> SplitCombinatorSpace(string sel)
    {
        var parts = new List<string>();
        int start = 0;
        int parens = 0;
        int brackets = 0;
        for (int i = 0; i < sel.Length; i++)
        {
            char c = sel[i];
            if (c == '(') parens++;
            else if (c == ')') parens = Math.Max(0, parens - 1);
            else if (c == '[') brackets++;
            else if (c == ']') brackets = Math.Max(0, brackets - 1);
            else if (char.IsWhiteSpace(c) && parens == 0 && brackets == 0)
            {
                if (i > start) parts.Add(sel.Substring(start, i - start));
                start = i + 1;
            }
        }

        if (sel.Length > start) parts.Add(sel.Substring(start));
        return parts;
    }

    private static string ReadCssIdent(string s, ref int i)
    {
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                i++;
                int hexStart = i;
                while (i < s.Length && i - hexStart < 6 && IsHexDigit(s[i])) i++;
                if (i > hexStart)
                {
                    int cp = int.Parse(s.Substring(hexStart, i - hexStart), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    sb.Append(char.ConvertFromUtf32(cp));
                    if (i < s.Length && s[i] == ' ') i++;
                }
                else
                {
                    sb.Append(s[i++]);
                }
            }
            else if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
            {
                sb.Append(c);
                i++;
            }
            else
            {
                break;
            }
        }

        return sb.ToString();
    }

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static int FindMatchingParen(string s, int openIdx)
    {
        int depth = 1;
        for (int i = openIdx + 1; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }

        return s.Length - 1;
    }

    private static int FindTopLevelComma(string s)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth = Math.Max(0, depth - 1);
            else if (s[i] == ',' && depth == 0) return i;
        }

        return -1;
    }

    private static void SkipWs(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
    }

    private static void SkipBraceBody(string s, ref int pos)
    {
        int depth = 1;
        while (pos < s.Length && depth > 0)
        {
            if (s[pos] == '{') depth++;
            else if (s[pos] == '}') depth--;
            pos++;
        }
    }
}
