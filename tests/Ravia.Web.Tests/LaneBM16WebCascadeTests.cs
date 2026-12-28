using Xunit;
using Eval = Ravia.Web.Tests.LaneBM16WebCascadeEvaluator;

namespace Ravia.Web.Tests;

/// <summary>
/// Wave <c>9D</c> Slice <c>B9d</c> (<c>M16g.1</c> — Web Cascade) runtime, parity (<c>T1</c>, <c>T6</c>,
/// <c>T7</c>, <c>F4</c>-ready), atomic root-attribute switching, reduced-transparency fallback, and
/// <c>0 B</c> steady-state GC blocking verification (<c>B9d-MF1</c>–<c>B9d-MF7</c>).
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneBM16WebCascadeTests
{
    private static readonly DesignSystemId GlassId = DesignSystemId.FromName("Glass");
    private static readonly DesignSystemId CompactId = DesignSystemId.FromName("Compact");
    private static readonly StyleTargetId ButtonTarget = StyleTargetId.ForPrimitive("Button");
    private static readonly StyleTargetId SliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
    private static readonly StyleScopeId EditorScope = StyleScopeId.FromName("editor");
    private static readonly StyleClassId SurfaceClass = StyleClassId.FromName("surface");

    private static string LoadRaviaWebCss()
    {
        string path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "Ravia.Web", "wwwroot", "ravia-web.css"));
        Assert.True(File.Exists(path), $"Expected ravia-web.css at '{path}'.");
        return File.ReadAllText(path);
    }

    private static readonly string SharedFixtureDesignCss =
        RaviaWebCssRegistry.M16LayerOrderDeclaration + "\n" +
        """
        :root { --ravia-custom-brand: #2563EB; --ravia-spacing-control: 8px; }
        [data-ravia-theme="dark"] { --ravia-custom-brand: #60A5FA; }
        @layer ravia-orig-global {
            @layer r0, r1, r2, r3;
            @layer r0 {
                [data-ravia-system="default"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]) { padding: 8px 16px; }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]) {
                    padding: 8px 16px; min-width: 96px; border-radius: 12px;
                    background-color: #ffffff20; --ravia-bg-current: #ffffff20; --ravia-bg-solid: initial;
                    --ravia-bd-blur: 14px; --ravia-bd-sat: 1.4688; --ravia-bd-contrast: 1.04;
                    backdrop-filter: blur(var(--ravia-bd-blur)) saturate(var(--ravia-bd-sat)) contrast(var(--ravia-bd-contrast));
                    --ravia-glass-rim-val: inset 0 1px 0 0 rgba(255, 255, 255, 0.315);
                    --ravia-inner-shadow-val: inset 0px 1px 6px 0px #ffffff30;
                    box-shadow: var(--ravia-inner-shadow-val, 0 0 #0000), var(--ravia-glass-rim-val, 0 0 #0000);
                    justify-content: flex-start;
                }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Row"]:not([data-ravia-unstyled="1"]) { flex-direction: column; }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Text"]:not([data-ravia-unstyled="1"]) { font-size: 13px; }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Box"]:not([data-ravia-unstyled="1"]) { padding-left: 16px; }
                [data-ravia-system="glass"] [data-ravia-target="Acme/RtlBox"]:not([data-ravia-unstyled="1"]) { padding-left: 10px; }
                [data-ravia-system="glass"] [data-ravia-part-owner="Ravia.Controls/Slider"][data-ravia-part="track"]:not([data-ravia-unstyled="1"]) { height: 6px; }
                [data-ravia-system="glass"] [data-ravia-part-owner="Ravia.Controls/Slider"][data-ravia-part="fill"]:not([data-ravia-unstyled="1"]) { background-color: var(--ravia-custom-brand); }
                [data-ravia-system="glass"] [data-ravia-part-owner="Ravia.Controls/Slider"][data-ravia-part="thumb"]:not([data-ravia-unstyled="1"]) { width: 18px; background-color: var(--ravia-custom-brand); --ravia-bg-current: var(--ravia-custom-brand); --ravia-bg-solid: var(--ravia-custom-brand); }
                [data-ravia-system="compact"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]) { padding: 2px 8px; width: 120px; min-width: auto; border-width: 0px; backdrop-filter: none; }
            }
        }
        @layer ravia-orig-scope {
            @layer d0, d1, d2, d3, d4, d5, d6, d7;
            @layer d0 { @layer r0, r1, r2, r3; @layer r0 {
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"][data-ravia-s0="editor"]:not([data-ravia-unstyled="1"]) { padding: 4px 8px; }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"][data-ravia-s0="toolbar"]:not([data-ravia-unstyled="1"]) { padding: 10px 14px; }
                [data-ravia-system="glass"] [data-ravia-target="Acme/RtlBox"][data-ravia-s0="rtlScope"]:not([data-ravia-unstyled="1"]):where(:dir(ltr)) { padding-left: 16px; padding-right: 8px; }
                [data-ravia-system="glass"] [data-ravia-target="Acme/RtlBox"][data-ravia-s0="rtlScope"]:not([data-ravia-unstyled="1"]):where(:dir(rtl)) { padding-right: 8px; }
                [data-ravia-system="glass"] [data-ravia-part-owner="Ravia.Controls/Slider"][data-ravia-part="thumb"][data-ravia-s0="editor"]:not([data-ravia-unstyled="1"]) { width: 22px; }
                [data-ravia-system="compact"] [data-ravia-target="ravia/Button"][data-ravia-s0="editor"]:not([data-ravia-unstyled="1"]) { padding: 2px 6px; }
            } }
            @layer d1 { @layer r0, r1, r2, r3; @layer r0 {
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"][data-ravia-s1="editor"]:not([data-ravia-unstyled="1"]) { padding: 4px 8px; }
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"][data-ravia-s1="toolbar"]:not([data-ravia-unstyled="1"]) { padding: 10px 14px; }
            } }
        }
        @layer ravia-orig-variant {
            @layer base, d0, d1, d2, d3, d4, d5, d6, d7;
            @layer base { @layer r0, r1, r2, r3; @layer r0 {
                [data-ravia-system="glass"] [data-ravia-target="ravia/Button"][data-ravia-variant="primary"]:not([data-ravia-unstyled="1"]) {
                    background-color: var(--ravia-custom-brand); --ravia-bg-current: var(--ravia-custom-brand); --ravia-bg-solid: var(--ravia-custom-brand);
                }
            } }
        }
        @layer ravia-orig-class {
            @layer r0, r1, r2, r3;
            @layer r0 {
                [data-ravia-system="glass"] .surface {
                    background-color: #ffffff20; --ravia-bg-current: #ffffff20; --ravia-bg-solid: initial;
                    backdrop-filter: blur(14px) saturate(1.4688) contrast(1.04);
                    --ravia-glass-rim-val: inset 0 1px 0 0 rgba(255, 255, 255, 0.315);
                    --ravia-inner-shadow-val: inset 0px 1px 6px 0px #ffffff30;
                    box-shadow: var(--ravia-inner-shadow-val, 0 0 #0000), var(--ravia-glass-rim-val, 0 0 #0000);
                }
            }
        }
        @layer ravia-r0 {
            .p-2 { padding: 8px; }
            .bg-surface { background-color: var(--ravia-surface); --ravia-bg-current: var(--ravia-surface); --ravia-bg-solid: var(--ravia-surface); }
            .bg-white\/12 { background-color: #ffffff1f; --ravia-bg-current: #ffffff1f; --ravia-bg-solid: initial; }
            .bg-accent-muted { background-color: var(--ravia-accent-muted); --ravia-bg-current: var(--ravia-accent-muted); --ravia-bg-solid: initial; }
            .bg-danger { background-color: var(--ravia-danger); --ravia-bg-current: var(--ravia-danger); --ravia-bg-solid: var(--ravia-danger); }
        }
        @layer ravia-r1 {
            .px-5 { padding-left: 20px; padding-right: 20px; }
        }
        @layer ravia-r2 {
            .ps-4 { padding-inline-start: 16px; }
            .pe-2 { padding-inline-end: 8px; }
            .pl-2 { padding-left: 8px; }
        }
        @layer ravia-md {
            @layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;
            @media (min-width: 768px) {
                @layer orig-global { @layer r0, r1, r2, r3; @layer r0 {
                    [data-ravia-system="glass"] [data-ravia-target="ravia/Box"]:not([data-ravia-unstyled="1"]) { padding-left: 24px; }
                } }
                @layer r0 { .md\:p-2 { padding: 8px; } .md\:p-4 { padding: 16px; } }
            }
        }
        @layer ravia-hover {
            @layer none, sm, md, lg, xl;
            @layer none {
                @layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;
                @layer orig-global { @layer r0, r1, r2, r3; @layer r0 {
                    [data-ravia-system="glass"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]):hover {
                        background-color: color-mix(in srgb, var(--ravia-custom-brand) 80%, transparent);
                    }
                    [data-ravia-system="glass"] [data-ravia-target="ravia/Box"]:not([data-ravia-unstyled="1"]):hover { padding-left: 20px; }
                } }
                @layer r0 { .hover\:p-2:hover { padding: 8px; } .hover\:p-6:hover { padding: 24px; } }
            }
            @layer md {
                @layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;
                @media (min-width: 768px) {
                    @layer orig-global { @layer r0, r1, r2, r3; @layer r0 {
                        [data-ravia-system="glass"] [data-ravia-target="ravia/Box"]:not([data-ravia-unstyled="1"]):hover { padding-left: 28px; }
                    } }
                    @layer r0 { .md\:hover\:p-2:hover { padding: 8px; } .md\:hover\:p-8:hover { padding: 32px; } }
                }
            }
        }
        @layer ravia-disabled {
            @layer none, sm, md, lg, xl;
            @layer none {
                @layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;
                @layer r0 { .disabled\:opacity-100:disabled { opacity: 1; } }
            }
            @layer md {
                @layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;
                @media (min-width: 768px) {
                    @layer r0 { .md\:disabled\:opacity-75:disabled { opacity: 0.75; } }
                }
            }
        }
        @layer ravia-a11y {
            [data-ravia-reduced-transparency="1"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]),
            [data-ravia-high-contrast="1"] [data-ravia-target="ravia/Button"]:not([data-ravia-unstyled="1"]),
            [data-ravia-reduced-transparency="1"] .surface,
            [data-ravia-high-contrast="1"] .surface {
                backdrop-filter: none;
                --ravia-glass-rim-val: 0 0 #0000;
                background-color: var(--ravia-bg-solid, var(--ravia-surface));
            }
        }
        """;

    // B9d-MF1: State-outer/breakpoint-inner cascade, nested .ravia-link-disabled, & multi-assembly order independence.
    [Fact]
    public void B9d_MF1_StateOuterBreakpointInnerNestedLinkDisabledAndMultiAssemblyIndependence()
    {
        string webCss = LoadRaviaWebCss();
        Eval eval = Eval.Parse(webCss, SharedFixtureDesignCss);

        // 1. State-outer, breakpoint-inner: hover:p-6 beats md:p-4 at 1024px, and md:hover:p-8 beats hover:p-6!
        var el = new Eval.ElementDescriptor("div", ["md:p-4", "hover:p-6", "md:hover:p-8"], new Dictionary<string, string>());
        Eval.ComputedStyleResult baseMd = eval.Evaluate(el, new Eval.EvaluationContext(ViewportWidth: 1024f, IsHovered: false));
        Assert.Equal(16f, baseMd.GetPx("padding-left"));

        var elHoverOnly = new Eval.ElementDescriptor("div", ["md:p-4", "hover:p-6"], new Dictionary<string, string>());
        Eval.ComputedStyleResult hovered = eval.Evaluate(elHoverOnly, new Eval.EvaluationContext(ViewportWidth: 1024f, IsHovered: true));
        Assert.Equal(24f, hovered.GetPx("padding-left"));

        Eval.ComputedStyleResult mdHovered = eval.Evaluate(el, new Eval.EvaluationContext(ViewportWidth: 1024f, IsHovered: true));
        Assert.Equal(32f, mdHovered.GetPx("padding-left"));

        // 2. Fix #1: .ravia-link-disabled (in ravia-disabled.none.orig-default.r0) MUST lose to disabled:opacity-100 & md:disabled:opacity-75!
        var disabledLink = new Eval.ElementDescriptor("a", ["ravia-link-disabled", "disabled:opacity-100"], new Dictionary<string, string>());
        Eval.ComputedStyleResult disRes = eval.Evaluate(disabledLink, new Eval.EvaluationContext(ViewportWidth: 1024f, IsDisabled: true));
        Assert.Equal("1", disRes.Get("opacity"));

        var mdDisabledLink = new Eval.ElementDescriptor("a", ["ravia-link-disabled", "disabled:opacity-100", "md:disabled:opacity-75"], new Dictionary<string, string>());
        Eval.ComputedStyleResult mdDisRes = eval.Evaluate(mdDisabledLink, new Eval.EvaluationContext(ViewportWidth: 1024f, IsDisabled: true));
        Assert.Equal("0.75", mdDisRes.Get("opacity"));

        // 3. Multi-assembly order independence ([LibA, AppZ] vs [AppZ, LibA]) + single-entry registry preamble.
        try
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterProvider("SingleLib", static () => "@layer ravia-r0 { .only { padding: 12px; } }");
            string singleCombined = RaviaWebCssRegistry.GetCombinedStylesheet();
            Assert.StartsWith(RaviaWebCssRegistry.M16LayerOrderDeclaration, singleCombined, StringComparison.Ordinal);

            string libA = "@layer ravia-orig-global { @layer r0, r1, r2, r3; @layer r0 { [data-ravia-system=\"glass\"] [data-ravia-target=\"ravia/Button\"] { padding-left: 16px; } } }";
            string appZ = "@layer ravia-r0 { .p-2 { padding: 8px; } }";

            Eval orderAB = Eval.Parse(RaviaWebCssRegistry.M16LayerOrderDeclaration, libA, appZ);
            Eval orderBA = Eval.Parse(RaviaWebCssRegistry.M16LayerOrderDeclaration, appZ, libA);
            var btn = new Eval.ElementDescriptor("button", ["p-2"], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" });
            var ctx = new Eval.EvaluationContext(DesignSystem: "glass");
            Assert.Equal(8f, orderAB.Evaluate(btn, ctx).GetPx("padding-left"));
            Assert.Equal(8f, orderBA.Evaluate(btn, ctx).GetPx("padding-left"));
            Assert.Equal(StyleOrigin.LocalClass, orderAB.Evaluate(btn, ctx).GetOrigin("padding-left"));
            Assert.Equal(StyleOrigin.LocalClass, orderBA.Evaluate(btn, ctx).GetOrigin("padding-left"));
        }
        finally
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterProvider("Ravia.Samples.M7d.Web", static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
        }
    }

    // B9d-MF2: Multi-system reachability, outer-to-inner @scope in BOTH nesting orders, & depth-8 saturation!
    [Fact]
    public void B9d_MF2_MultiSystemScopeNestingOrdersAndDepth8Saturation()
    {
        Eval eval = Eval.Parse(LoadRaviaWebCss(), SharedFixtureDesignCss);

        // Outer-to-inner nesting: editor(s0) > toolbar(s1) -> toolbar wins; toolbar(s0) > editor(s1) -> editor wins!
        var editorThenToolbar = new Eval.ElementDescriptor(
            "button",
            ["ravia-btn"],
            new Dictionary<string, string>
            {
                ["data-ravia-target"] = "ravia/Button",
                ["data-ravia-s0"] = "editor",
                ["data-ravia-s1"] = "toolbar",
            });
        var toolbarThenEditor = new Eval.ElementDescriptor(
            "button",
            ["ravia-btn"],
            new Dictionary<string, string>
            {
                ["data-ravia-target"] = "ravia/Button",
                ["data-ravia-s0"] = "toolbar",
                ["data-ravia-s1"] = "editor",
            });

        var glassCtx = new Eval.EvaluationContext(DesignSystem: "glass");
        Assert.Equal(new Edges(10f, 14f, 10f, 14f), eval.Evaluate(editorThenToolbar, glassCtx).GetPadding());
        Assert.Equal(new Edges(4f, 8f, 4f, 8f), eval.Evaluate(toolbarThenEditor, glassCtx).GetPadding());
        Assert.Equal(StyleOrigin.Scope, eval.Evaluate(toolbarThenEditor, glassCtx).GetOrigin("padding-top"));

        // Depth-8 saturation on WebNodeTree: pushing a 9th scope and popping it MUST preserve slot 7 (data-ravia-s7)!
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), CreateTestProvider(GlassId, "Glass")]);
        host.SetDesignSystem(GlassId);
        host.MountRoot(new Depth9ScopeComponent());

        Assert.True(backend.TryFindNodeByTestId("after-pop9", out uint cid, out uint key, out _));
        Assert.True(backend.TryGetNodeAttribute(cid, key, "data-ravia-s0", out string s0) && s0 == "s0");
        Assert.True(backend.TryGetNodeAttribute(cid, key, "data-ravia-s7", out string s7) && s7 == "s7");
        Assert.False(backend.TryGetNodeAttribute(cid, key, "data-ravia-s8", out _));
    }

    // B9d-MF3: Global pl-4 vs local p-2 (base/hover/md/md:hover), structural primitive override, & RTL pure+mixed parity.
    [Fact]
    public void B9d_MF3_GlobalPl4VsLocalP2StructuralDefaultOverrideAndRtlMixedParity()
    {
        Eval eval = Eval.Parse(LoadRaviaWebCss(), SharedFixtureDesignCss);
        var glassCtx = new Eval.EvaluationContext(DesignSystem: "glass", ViewportWidth: 1024f);

        // 1. Global pl-4 vs local p-2 across Base, Md, Hover, Md:Hover.
        var boxEl = new Eval.ElementDescriptor(
            "div",
            ["p-2", "md:p-2", "hover:p-2", "md:hover:p-2"],
            new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Box" });

        Assert.Equal(8f, eval.Evaluate(boxEl, glassCtx with { ViewportWidth = 500f, IsHovered = false }).GetPx("padding-left"));
        Assert.Equal(StyleOrigin.LocalClass, eval.Evaluate(boxEl, glassCtx with { ViewportWidth = 500f, IsHovered = false }).GetOrigin("padding-left"));
        Assert.Equal(8f, eval.Evaluate(boxEl, glassCtx with { ViewportWidth = 1024f, IsHovered = false }).GetPx("padding-left"));
        Assert.Equal(8f, eval.Evaluate(boxEl, glassCtx with { ViewportWidth = 500f, IsHovered = true }).GetPx("padding-left"));
        Assert.Equal(8f, eval.Evaluate(boxEl, glassCtx with { ViewportWidth = 1024f, IsHovered = true }).GetPx("padding-left"));

        // Global hover:bg-brand/80 MUST beat local base bg-surface when hovered!
        var hoverBtn = new Eval.ElementDescriptor(
            "button",
            ["ravia-btn", "bg-surface"],
            new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" });
        Eval.ComputedStyleResult hoveredBtnRes = eval.Evaluate(hoverBtn, glassCtx with { IsHovered = true });
        Assert.Contains("#60A5FA", hoveredBtnRes.Get("background-color"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(StyleOrigin.GlobalBase, hoveredBtnRes.GetOrigin("background-color"));

        // 2. Fix #2: M16 stylesheet flex rules beat structural .ravia-btn / .ravia-row in @layer ravia-orig-default.r0!
        var styledBtn = new Eval.ElementDescriptor("button", ["ravia-btn"], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" });
        Assert.Equal("flex-start", eval.Evaluate(styledBtn, glassCtx).Get("justify-content"));
        Assert.Equal(StyleOrigin.GlobalBase, eval.Evaluate(styledBtn, glassCtx).GetOrigin("justify-content"));

        var styledRow = new Eval.ElementDescriptor("div", ["ravia-row"], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Row" });
        Assert.Equal("column", eval.Evaluate(styledRow, glassCtx).Get("flex-direction"));

        // 3. Fix #7 + M1: RTL pure logical (ps-4 vs p-2 / pe-2 / pl-2) AND uncontaminated mixed physical+logical (Acme/RtlBox)
        //    strictly driven by real HTML dir="rtl" attribute on the element or ancestor (never a synthetic IsRtl flag).
        var rtlAncestor = new Eval.ElementDescriptor("div", ["dir-rtl"], new Dictionary<string, string> { ["dir"] = "rtl" });
        var rtlPure = new Eval.ElementDescriptor("div", ["p-2", "ps-4"], new Dictionary<string, string>(), Parent: rtlAncestor);
        Eval.ComputedStyleResult rtlPureRes = eval.Evaluate(rtlPure, glassCtx);
        Assert.Equal(new Edges(8f, 16f, 8f, 8f), rtlPureRes.GetPadding());

        // Uncontaminated mixed physical+logical: GlobalBase sets padding-left:10px; @scope rtlScope sets `@apply ps-4 pr-2;`!
        // In LTR: left=16 (Scope), right=8 (Scope). In RTL: ps-4 (right:16) then pr-2 (right:8) -> right=8 (Scope), left=10 (GlobalBase shines through!).
        var ltrMixed = new Eval.ElementDescriptor(
            "div",
            [],
            new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlBox", ["data-ravia-s0"] = "rtlScope" });
        Eval.ComputedStyleResult ltrMixedRes = eval.Evaluate(ltrMixed, glassCtx with { ViewportWidth = 500f });
        Assert.Equal(16f, ltrMixedRes.GetPx("padding-left"));
        Assert.Equal(8f, ltrMixedRes.GetPx("padding-right"));
        Assert.Equal(StyleOrigin.Scope, ltrMixedRes.GetOrigin("padding-left"));
        Assert.Equal(StyleOrigin.Scope, ltrMixedRes.GetOrigin("padding-right"));

        // Inheriting dir="rtl" from an ancestor triggers :where(:dir(rtl)) cleanly!
        var rtlMixed = new Eval.ElementDescriptor(
            "div",
            [],
            new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlBox", ["data-ravia-s0"] = "rtlScope" },
            Parent: rtlAncestor);
        Eval.ComputedStyleResult rtlMixedRes = eval.Evaluate(rtlMixed, glassCtx with { ViewportWidth = 500f });
        Assert.Equal(8f, rtlMixedRes.GetPx("padding-right"));
        Assert.Equal(StyleOrigin.Scope, rtlMixedRes.GetOrigin("padding-right"));
        Assert.Equal(10f, rtlMixedRes.GetPx("padding-left"));
        Assert.Equal(StyleOrigin.GlobalBase, rtlMixedRes.GetOrigin("padding-left"));

        // Without an HTML dir="rtl" attribute, :where(:dir(rtl)) MUST NOT match even if EvaluationContext.IsRtl is true.
        Eval.ComputedStyleResult noDirAttrRes = eval.Evaluate(ltrMixed, glassCtx with { IsRtl = true, ViewportWidth = 500f });
        Assert.Equal(16f, noDirAttrRes.GetPx("padding-left"));
        Assert.Equal(8f, noDirAttrRes.GetPx("padding-right"));

        // Compare BOTH LTR and RTL directly against Native StyleResolver.TraceRoot!
        IStyleProvider ltrOracle = new OracleFixtureProvider(GlassId, "Glass", isRtl: false);
        var ltrNativeCtx = new ComponentStyleContext(
            ltrOracle,
            StyleTargetId.ForQualified("Acme/RtlBox"),
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty.Push(StyleScopeId.FromName("rtlScope")));
        StyleResolutionTrace nativeLtrTrace = StyleResolver.TraceRoot(in ltrNativeCtx, StyleOverride.None, StyleOverride.None);
        Style nativeLtrStyle = Style.Default;
        nativeLtrTrace.Resolved.ApplyTo(ref nativeLtrStyle);
        Assert.Equal(nativeLtrStyle.Padding.Left, ltrMixedRes.GetPx("padding-left"));
        Assert.Equal(nativeLtrStyle.Padding.Right, ltrMixedRes.GetPx("padding-right"));
        Assert.True(nativeLtrTrace.TryGetOrigin("padding-left", out StylePropertyOriginRecord nativeLtrLeftOrigin));
        Assert.Equal(nativeLtrLeftOrigin.Origin, ltrMixedRes.GetOrigin("padding-left"));

        IStyleProvider rtlOracle = new OracleFixtureProvider(GlassId, "Glass", isRtl: true);
        var rtlNativeCtx = new ComponentStyleContext(
            rtlOracle,
            StyleTargetId.ForQualified("Acme/RtlBox"),
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty.Push(StyleScopeId.FromName("rtlScope")));
        StyleResolutionTrace nativeRtlTrace = StyleResolver.TraceRoot(in rtlNativeCtx, StyleOverride.None, StyleOverride.None);
        Style nativeRtlStyle = Style.Default;
        nativeRtlTrace.Resolved.ApplyTo(ref nativeRtlStyle);
        Assert.Equal(nativeRtlStyle.Padding.Right, rtlMixedRes.GetPx("padding-right"));
        Assert.Equal(nativeRtlStyle.Padding.Left, rtlMixedRes.GetPx("padding-left"));
        Assert.True(nativeRtlTrace.TryGetOrigin("padding-right", out StylePropertyOriginRecord nativeRtlRightOrigin));
        Assert.Equal(nativeRtlRightOrigin.Origin, rtlMixedRes.GetOrigin("padding-right"));
        Assert.True(nativeRtlTrace.TryGetOrigin("padding-left", out StylePropertyOriginRecord nativeRtlLeftOrigin));
        Assert.Equal(nativeRtlLeftOrigin.Origin, rtlMixedRes.GetOrigin("padding-left"));
    }

    // E9c T6: the HTML writer omits the default text size and line height, so the stylesheet must supply both.
    [Fact]
    public void E9c_DefaultTextMetrics_MatchOtherRenderers_WithoutRescalingRem()
    {
        string expected = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $":where([data-ravia-theme]:not(:root)) {{ font-size: {Style.Default.FontSize}px; line-height: 1.35; }}");
        string css = System.Text.RegularExpressions.Regex.Replace(LoadRaviaWebCss(), @"\s+", " ");
        Assert.Contains(expected, css, StringComparison.Ordinal);
    }

    // B9d-MF4: Computed style & bounds parity vs managed oracle + Tier-3 custom slot/per-side border + Unstyled + F4-ready Slider parts.
    [Fact]
    public void B9d_MF4_ComputedParityUnstyledTier3CustomSlotsAndF4ScopedSliderParts()
    {
        Eval eval = Eval.Parse(LoadRaviaWebCss(), SharedFixtureDesignCss);

        // 1. Apply button parity across Glass -> Compact (Light & Dark): padding, min-width, width, bg-brand, winning origins!
        var applyEl = new Eval.ElementDescriptor(
            "button",
            ["ravia-btn", "px-5"],
            new Dictionary<string, string>
            {
                ["data-ravia-target"] = "ravia/Button",
                ["data-ravia-variant"] = "primary",
                ["data-ravia-s0"] = "editor",
            });

        Eval.ComputedStyleResult glassDark = eval.Evaluate(applyEl, new Eval.EvaluationContext(DesignSystem: "glass", IsDark: true));
        Assert.Equal(new Edges(4f, 20f, 4f, 20f), glassDark.GetPadding());
        Assert.Equal(StyleOrigin.Scope, glassDark.GetOrigin("padding-top"));
        Assert.Equal(StyleOrigin.LocalClass, glassDark.GetOrigin("padding-left"));
        Assert.Equal(96f, glassDark.GetPx("min-width"));
        Assert.Equal("#60A5FA", glassDark.Get("background-color"));
        Assert.Equal(StyleOrigin.Variant, glassDark.GetOrigin("background-color"));
        Assert.Equal((96f, 24f), glassDark.ComputeBoxBounds(intrinsicContentWidth: 40f, intrinsicContentHeight: 16f));

        // Verify Text { font-size: 13px; } vs nested <Button> text!
        var textEl = new Eval.ElementDescriptor("span", [], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Text" });
        Assert.Equal(13f, eval.Evaluate(textEl, new Eval.EvaluationContext(DesignSystem: "glass")).GetPx("font-size"));
        Assert.Equal(0f, glassDark.GetPx("font-size")); // Button doesn't inherit Text target rule!

        Eval.ComputedStyleResult glassLight = eval.Evaluate(applyEl, new Eval.EvaluationContext(DesignSystem: "glass", IsDark: false));
        Assert.Equal("#2563EB", glassLight.Get("background-color"));

        Eval.ComputedStyleResult compactDark = eval.Evaluate(applyEl, new Eval.EvaluationContext(DesignSystem: "compact", IsDark: true));
        Assert.Equal(new Edges(2f, 20f, 2f, 20f), compactDark.GetPadding());
        Assert.Equal(120f, compactDark.GetPx("width"));
        Assert.Equal("none", compactDark.Get("backdrop-filter"));
        Assert.Equal((120f, 20f), compactDark.ComputeBoxBounds(intrinsicContentWidth: 40f, intrinsicContentHeight: 16f));

        // Compare directly against Native StyleResolver.TraceRoot for Glass & Compact!
        IStyleProvider glassOracle = new OracleFixtureProvider(GlassId, "Glass");
        StyleOverride localPx5 = new(Style.Default with { Padding = new Edges(0f, 20f, 0f, 20f) }, StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight);
        var nativeApplyCtx = new ComponentStyleContext(glassOracle, ButtonTarget, StyleVariantId.FromName("primary"), isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty.Push(EditorScope));
        StyleResolutionTrace nativeApplyTrace = StyleResolver.TraceRoot(in nativeApplyCtx, StyleOverride.None, in localPx5);
        Style nativeApplyStyle = FrameBuilder.ButtonDefaultStyle;
        nativeApplyTrace.Resolved.ApplyTo(ref nativeApplyStyle);
        Assert.Equal(nativeApplyStyle.Padding, glassDark.GetPadding());
        Assert.Equal(nativeApplyStyle.MinWidth.Value, glassDark.GetPx("min-width"));

        // 1b. Fix #1: Verify real ravia-web.css @layer ravia-reset resets composition variables without RaviaWebGeneratedCss!
        string rawWebCss = LoadRaviaWebCss();
        Assert.Contains("--ravia-bg-shimmer: linear-gradient(transparent, transparent);", rawWebCss, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--ravia-border-subtle);", rawWebCss, StringComparison.Ordinal);

        // 2. Fix #5: <TextInput Unstyled="true" /> strips .ravia-input visual defaults while keeping structural font: inherit!
        var unstyledInput = new Eval.ElementDescriptor(
            "input",
            ["ravia-input"],
            new Dictionary<string, string> { ["data-ravia-unstyled"] = "1" });
        Eval.ComputedStyleResult unstyledRes = eval.Evaluate(unstyledInput, new Eval.EvaluationContext(DesignSystem: "glass"));
        Assert.Equal("inherit", unstyledRes.Get("font"));
        Assert.Equal(string.Empty, unstyledRes.Get("background-color"));
        Assert.Equal(string.Empty, unstyledRes.Get("border-width"));

        // 3. F4-ready live WebTreeBuilder.SetNodePartMetadata + scoped Slider @part thumb parity!
        using (var f4Backend = new InMemoryWebDomBackend())
        using (var f4Host = new RaviaWebHost(f4Backend))
        {
            f4Host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), glassOracle]);
            f4Host.SetDesignSystem(GlassId);
            f4Host.MountRoot(new ScopedSliderPartHostComponent());

            Assert.True(f4Backend.TryFindNodeByTestId("slider-thumb-scoped", out uint scCid, out uint scKey, out _));
            Assert.True(f4Backend.TryGetNodeAttribute(scCid, scKey, "data-ravia-part-owner", out string owner) && owner == "Ravia.Controls/Slider");
            Assert.True(f4Backend.TryGetNodeAttribute(scCid, scKey, "data-ravia-part", out string part) && part == "thumb");
            Assert.True(f4Backend.TryGetNodeAttribute(scCid, scKey, "data-ravia-s0", out string sc) && sc == "editor");

            var liveThumbDesc = new Eval.ElementDescriptor(
                "div",
                [],
                new Dictionary<string, string>
                {
                    ["data-ravia-part-owner"] = owner,
                    ["data-ravia-part"] = part,
                    ["data-ravia-s0"] = sc,
                });
            Assert.Equal(22f, eval.Evaluate(liveThumbDesc, new Eval.EvaluationContext(DesignSystem: "glass")).GetPx("width"));
            Assert.Equal(StyleOrigin.Scope, eval.Evaluate(liveThumbDesc, new Eval.EvaluationContext(DesignSystem: "glass")).GetOrigin("width"));
        }

        // 4. Fix #2 & Fix #3 live on RaviaWebHost:
        //    - Case 2 Tier-1 component reading b.ActiveStyleProvider invalidates on Glass -> Compact switch!
        //    - SetStyleProvider(replacementWithSameId) binds the NEW instance instead of stale registered entry!
        using (var c2Backend = new InMemoryWebDomBackend())
        using (var c2Host = new RaviaWebHost(c2Backend))
        {
            IStyleProvider pGlassV1 = new OracleFixtureProvider(GlassId, "Glass", version: 1u);
            IStyleProvider pGlassV2 = new OracleFixtureProvider(GlassId, "Glass", version: 2u);
            IStyleProvider pCompact = new OracleFixtureProvider(CompactId, "Compact", version: 1u);
            c2Host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), pGlassV1, pCompact]);
            c2Host.SetDesignSystem(GlassId);
            var case2Comp = new Case2ActiveProviderReaderComponent();
            c2Host.MountRoot(case2Comp);
            Assert.Equal("Glass:v1", case2Comp.LastSeenProviderTag);

            // Switch Glass -> Compact: Case 2 Tier-1 component read b.ActiveStyleProvider, so it MUST re-render!
            Assert.True(c2Host.SetDesignSystem(CompactId));
            _ = c2Host.RenderFrame();
            Assert.Equal("Compact:v1", case2Comp.LastSeenProviderTag);

            // Fix #3: SetStyleProvider(pGlassV2) with SAME DesignSystemId as registered pGlassV1 MUST bind pGlassV2!
            c2Host.SetStyleProvider(pGlassV2);
            _ = c2Host.RenderFrame();
            Assert.Same(pGlassV2, c2Host.ActiveStyleProvider);
            Assert.Equal("Glass:v2", case2Comp.LastSeenProviderTag);
        }

        // 5. Tier-3 WebFrameArenaStyleEmitter: custom color slot (>= 24) + shimmer/mesh custom slot + per-side border-color + direction:rtl + Tier-3 scope isolation!
        try
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterCustomColorSlot(24, "--ravia-custom-brand");

            using var backend = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(backend);
            host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), CreateTestProvider(GlassId, "Glass")]);
            host.SetDesignSystem(GlassId);
            host.MountRoot(new Tier3CustomSlotAndPerSideBorderComponent());

            Assert.True(backend.TryFindNodeByTestId("tier3-meter", out uint cid, out uint key, out _));
            Assert.True(backend.TryGetNodeInlineStyle(cid, key, out string inlineStyle));
            Assert.Contains("background-color:var(--ravia-custom-brand);", inlineStyle, StringComparison.Ordinal);
            Assert.Contains("border-left-width:3px;", inlineStyle, StringComparison.Ordinal);
            Assert.Contains("border-style:solid;border-color:var(--ravia-accent);", inlineStyle, StringComparison.Ordinal);
            Assert.Contains("direction:rtl;", inlineStyle, StringComparison.Ordinal);

            // Verify outer Tier-1 scope survived Tier-3 component execution cleanly.
            Assert.True(backend.TryFindNodeByTestId("after-tier3", out uint afterCid, out uint afterKey, out _));
            Assert.True(backend.TryGetNodeAttribute(afterCid, afterKey, "data-ravia-s0", out string outerScope) && outerScope == "editor");
        }
        finally
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterProvider("Ravia.Samples.M7d.Web", static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
        }

        // 6. Live Case 2 custom Tier-3 components (`Class="surface"` and `Class="surface px-5"`) on RaviaWebHost,
        //    proving parity with Native StyleResolver across Glass -> Compact!
        using (var case2HostBackend = new InMemoryWebDomBackend())
        using (var case2Host = new RaviaWebHost(case2HostBackend))
        {
            IStyleProvider glassP = new OracleFixtureProvider(GlassId, "Glass");
            IStyleProvider compactP = new OracleFixtureProvider(CompactId, "Compact");
            case2Host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), glassP, compactP]);
            case2Host.SetDesignSystem(GlassId);
            case2Host.MountRoot(new Case2CustomTier3ComponentsHost());

            Assert.True(case2HostBackend.TryFindNodeByTestId("case2-panel-surface", out uint pCid, out uint pKey, out _));
            Assert.True(case2HostBackend.TryGetNodeInlineStyle(pCid, pKey, out string panelGlassStyle));
            Assert.Contains("border:1px solid ", panelGlassStyle, StringComparison.Ordinal);

            Assert.True(case2HostBackend.TryFindNodeByTestId("case2-btn-surface-px5", out uint bCid, out uint bKey, out _));
            Assert.True(case2HostBackend.TryGetNodeInlineStyle(bCid, bKey, out string btnGlassStyle));
            Assert.Contains("border:1px solid ", btnGlassStyle, StringComparison.Ordinal);
            Assert.Contains("padding:0px 20px 0px 20px;", btnGlassStyle, StringComparison.Ordinal);

            // Switch Glass -> Compact: Case 2 reads ActiveStyleProvider so both custom Tier-3 children re-resolve!
            Assert.True(case2Host.SetDesignSystem(CompactId));
            _ = case2Host.RenderFrame();
            Assert.True(case2HostBackend.TryGetNodeInlineStyle(pCid, pKey, out string panelCompactStyle));
            Assert.DoesNotContain("border:1px solid ", panelCompactStyle, StringComparison.Ordinal);
            Assert.True(case2HostBackend.TryGetNodeInlineStyle(bCid, bKey, out string btnCompactStyle));
            Assert.DoesNotContain("border:1px solid ", btnCompactStyle, StringComparison.Ordinal);
            Assert.Contains("padding:0px 20px 0px 20px;", btnCompactStyle, StringComparison.Ordinal);
        }

        // 7. Live precompiled child (Option A `if (b.HasActiveStyleContext)`) inside <StyleScope> on RaviaWebHost:
        //    even with NO registered design system, inside <StyleScope> Option A attaches data-ravia-target & data-ravia-s0,
        //    while outside <StyleScope> with no design system it attaches ZERO style metadata attributes!
        using (var precompBackend = new InMemoryWebDomBackend())
        using (var precompHost = new RaviaWebHost(precompBackend))
        {
            precompHost.MountRoot(new PrecompiledOptionAScopeHostComponent());

            Assert.True(precompBackend.TryFindNodeByTestId("precomp-outside", out uint outCid, out uint outKey, out _));
            Assert.False(precompBackend.TryGetNodeAttribute(outCid, outKey, "data-ravia-target", out _));
            Assert.False(precompBackend.TryGetNodeAttribute(outCid, outKey, "data-ravia-s0", out _));

            Assert.True(precompBackend.TryFindNodeByTestId("precomp-inside-scope", out uint inCid, out uint inKey, out _));
            Assert.True(precompBackend.TryGetNodeAttribute(inCid, inKey, "data-ravia-target", out string preTarget) && preTarget == "ravia/Button");
            Assert.True(precompBackend.TryGetNodeAttribute(inCid, inKey, "data-ravia-s0", out string preScope) && preScope == "editor");
        }

        // 8. Live Tier-3 child calling FrameBuilder.EnterStyleScopeChain(...) inside <StyleScope Name="editor"> on RaviaWebHost:
        //    verifies isolated "toolbar" resolution inside EnterStyleScopeChain, restoration to "editor", and intact outer Tier-1 scope!
        using (var isoBackend = new InMemoryWebDomBackend())
        using (var isoHost = new RaviaWebHost(isoBackend))
        {
            isoHost.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), new OracleFixtureProvider(GlassId, "Glass")]);
            isoHost.SetDesignSystem(GlassId);
            var isoRoot = new Tier3EnterScopeChainHostComponent();
            isoHost.MountRoot(isoRoot);

            Assert.True(isoRoot.SawOuterEditorBeforeEnter);
            Assert.True(isoRoot.SawIsolatedToolbarInsideEnter);
            Assert.False(isoRoot.SawOuterEditorInsideEnter);
            Assert.Equal(new Edges(10f, 14f, 10f, 14f), isoRoot.IsolatedResolvedPadding);
            Assert.True(isoRoot.SawOuterEditorAfterDispose);

            Assert.True(isoBackend.TryFindNodeByTestId("after-enter-scope-chain", out uint afterIsoCid, out uint afterIsoKey, out _));
            Assert.True(isoBackend.TryGetNodeAttribute(afterIsoCid, afterIsoKey, "data-ravia-s0", out string survivingScope) && survivingScope == "editor");
        }
    }

    // B9d-MF5: Atomic root-attribute switching without remounting or losing focus/selection/scroll!
    [Fact]
    public void B9d_MF5_AtomicRootAttributeSwitchingPreservesNodeIdentityInputStateAndScroll()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);

        IStyleProvider defProvider = CreateTestProvider(DesignSystemId.Default, "Default");
        IStyleProvider glassProvider = CreateTestProvider(GlassId, "Glass");
        IStyleProvider compactProvider = CreateTestProvider(CompactId, "Compact");
        host.RegisterStyleProviders([defProvider, glassProvider, compactProvider]);

        // Auto-selects Default before MountRoot -> initial mount emits data-ravia-system="default"!
        Assert.Equal(DesignSystemId.Default, host.ActiveDesignSystemId);
        var root = new AtomicSwitchRootComponent();
        host.MountRoot(root);

        Assert.Equal("default", backend.ActiveDesignSystem);
        Assert.Contains("data-ravia-system=\"default\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.True(backend.TryFindNodeByTestId("apply-btn", out uint btnCid, out uint btnKey, out _));
        Assert.True(backend.TryGetNodeDomId(btnCid, btnKey, out uint initialBtnDomId));
        Assert.True(backend.TryFindNodeByTestId("editor-input", out uint inpCid, out uint inpKey, out ushort inpSlot));
        Assert.True(backend.TryGetNodeDomId(inpCid, inpKey, out uint initialInpDomId));

        // Seed live input text & selection + scroll offset via real DOM scroll sync.
        host.DispatchTextInputEvent(inpCid, inpKey, inpSlot, "hello world");
        host.Components.TextInputStates.SetSelection(new ComponentId(inpCid), inpKey, 2, 5, host.Components);
        Assert.True(host.DispatchScrollSync(host.Components.RootId.Value, 99u, 0f, 140f, 320f, 200f, 320f, 800f));
        host.RenderFrame();

        int rendersBefore = root.RenderCount;
        int envPatchesBefore = backend.EnvironmentPrefsPatchCount;
        int totalPatchesBefore = backend.TotalPatchesApplied;

        // 1. Switch Default -> Glass: single atomic SetEnvironmentPrefs patch, 0 remounts, 0 spurious Tier-1 rebuilds!
        Assert.True(host.SetDesignSystem(GlassId));
        int patchesGlass = host.RenderFrame();
        Assert.Equal(1, patchesGlass);
        Assert.Equal(envPatchesBefore + 1, backend.EnvironmentPrefsPatchCount);
        Assert.Equal(totalPatchesBefore + 1, backend.TotalPatchesApplied);
        Assert.Equal(rendersBefore, root.RenderCount);
        Assert.Equal("glass", backend.ActiveDesignSystem);
        Assert.True(backend.TryGetNodeDomId(btnCid, btnKey, out uint afterGlassDomId));
        Assert.Equal(initialBtnDomId, afterGlassDomId);
        Assert.True(backend.TryGetNodeDomId(inpCid, inpKey, out uint afterGlassInpDomId));
        Assert.Equal(initialInpDomId, afterGlassInpDomId);

        // 2. Switch Glass -> Compact -> same-value no-op -> unknown system false!
        Assert.True(host.SetDesignSystem(CompactId));
        Assert.Equal(1, host.RenderFrame());
        Assert.Equal("compact", backend.ActiveDesignSystem);
        Assert.True(host.SetDesignSystem(CompactId)); // same value = strict no-op
        Assert.Equal(0, host.RenderFrame());
        Assert.False(host.SetDesignSystem(DesignSystemId.FromName("NonExistent")));
        Assert.Equal(CompactId, host.ActiveDesignSystemId);

        // 3. Independent ColorScheme switch preserves active Compact design system!
        Assert.True(host.SetColorScheme(ColorScheme.Light));
        Assert.Equal(1, host.RenderFrame());
        Assert.False(backend.IsDarkTheme);
        Assert.Equal("compact", backend.ActiveDesignSystem);

        // 4. ReducedTransparency + HighContrast toggle preserves active system & theme!
        host.UpdateMediaPreferences(new AccessibilityPreferences(prefersReducedTransparency: true, prefersHighContrast: true));
        Assert.Equal(1, host.RenderFrame());
        Assert.True(backend.IsReducedTransparency);
        Assert.True(backend.IsHighContrast);
        Assert.Equal("compact", backend.ActiveDesignSystem);

        // 5. Verify input text, selection, and scroll offset stayed 100% intact across all switches!
        Assert.True(host.Components.TextInputStates.TryGetTextUtf8(inpCid, inpKey, out ReadOnlySpan<byte> textUtf8));
        Assert.Equal("hello world", System.Text.Encoding.UTF8.GetString(textUtf8));
        Assert.True(host.Components.TextInputStates.TryGetSelection(inpCid, inpKey, out int selStart, out int selEnd, out _));
        Assert.Equal((2, 5), (selStart, selEnd));
        Assert.True(host.Components.ScrollStates.TryGetMetrics(host.Components.RootId, 99u, out _, out float scrollY, out _, out _, out _, out _));
        Assert.Equal(140f, scrollY);

        // 6. SetStyleProvider(null) explicitly clears data-ravia-system on root!
        host.SetStyleProvider(null);
        _ = host.RenderFrame();
        Assert.Equal(string.Empty, backend.ActiveDesignSystem);
        Assert.DoesNotContain("data-ravia-system=", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
    }

    // B9d-MF6: Reduced-transparency & high-contrast opaque fallback parity (Tier-1 + Tier-3 + precompiled LibA preservation).
    [Fact]
    public void B9d_MF6_ReducedTransparencyAndHighContrastOpaqueFallbackParity()
    {
        Eval eval = Eval.Parse(LoadRaviaWebCss(), SharedFixtureDesignCss);
        var rtCtx = new Eval.EvaluationContext(DesignSystem: "glass", IsDark: true, ReducedTransparency: true);
        var hcCtx = new Eval.EvaluationContext(DesignSystem: "glass", IsDark: true, HighContrast: true);

        // 1. Translucent Glass Cancel button degrades to opaque var(--ravia-surface) (#181c26), strips backdrop-filter & rim, keeps shadow-inner!
        var cancelBtn = new Eval.ElementDescriptor("button", ["ravia-btn"], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" });
        Eval.ComputedStyleResult cancelRt = eval.Evaluate(cancelBtn, rtCtx);
        Assert.Equal("none", cancelRt.Get("backdrop-filter"));
        Assert.Equal("#181c26", cancelRt.Get("background-color"));
        Assert.Equal(StyleOrigin.Safety, cancelRt.GetOrigin("background-color"));
        Assert.Contains("inset 0px 1px 6px 0px #ffffff30", cancelRt.Get("box-shadow"), StringComparison.Ordinal);
        Assert.Contains("0 0 #0000", cancelRt.Get("box-shadow"), StringComparison.Ordinal);

        // HighContrast triggers identical opaque fallback.
        Assert.Equal("#181c26", eval.Evaluate(cancelBtn, hcCtx).Get("background-color"));

        // 2. Opaque Button.primary preserves var(--ravia-custom-brand) (#60A5FA) under Reduced Transparency!
        var saveBtn = new Eval.ElementDescriptor(
            "button",
            ["ravia-btn"],
            new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button", ["data-ravia-variant"] = "primary" });
        Eval.ComputedStyleResult saveRt = eval.Evaluate(saveBtn, rtCtx);
        Assert.Equal("none", saveRt.Get("backdrop-filter"));
        Assert.Equal("#60A5FA", saveRt.Get("background-color"));

        // 3. Precompiled library .bg-danger on .surface preserves opaque --ravia-danger (#f87171); translucent .bg-white/12 & .bg-accent-muted degrade to surface!
        var libDangerCard = new Eval.ElementDescriptor("div", ["surface", "bg-danger"], new Dictionary<string, string>());
        Assert.Equal("#f87171", eval.Evaluate(libDangerCard, rtCtx).Get("background-color"));

        var white12Card = new Eval.ElementDescriptor("div", ["surface", "bg-white/12"], new Dictionary<string, string>());
        Assert.Equal("#181c26", eval.Evaluate(white12Card, rtCtx).Get("background-color"));

        var accentMutedCard = new Eval.ElementDescriptor("div", ["surface", "bg-accent-muted"], new Dictionary<string, string>());
        Assert.Equal("#181c26", eval.Evaluate(accentMutedCard, rtCtx).Get("background-color"));

        // 4. Tier-3 UpdateMediaPreferences re-translates translucent glass into opaque surface fill automatically!
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.MountRoot(new Tier3GlassBoxComponent());
        Assert.True(backend.TryFindNodeByTestId("tier3-glass", out uint gCid, out uint gKey, out _));
        Assert.True(backend.TryGetNodeInlineStyle(gCid, gKey, out string beforeStyle));
        Assert.Contains("backdrop-filter:blur(", beforeStyle, StringComparison.Ordinal);

        host.UpdateMediaPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));
        Assert.True(host.NeedsFrame);
        host.RenderFrame();

        Assert.True(backend.TryGetNodeInlineStyle(gCid, gKey, out string afterStyle));
        Assert.DoesNotContain("backdrop-filter:", afterStyle, StringComparison.Ordinal);
        Assert.Contains("background-color:var(--ravia-surface);", afterStyle, StringComparison.Ordinal);
    }

    // B9d-MF7: 0 B steady-state GC over 10 warmed frames cycling design systems, color schemes, reduced transparency, nested <StyleScope>, AND Tier-3 re-translation!
    [Fact]
    public void B9d_MF7_ZeroGcSteadyStateRenderAtomicSwitchingAndZeroIdleCpu()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        IStyleProvider defProvider = CreateTestProvider(DesignSystemId.Default, "Default");
        IStyleProvider glassProvider = CreateTestProvider(GlassId, "Glass");
        IStyleProvider compactProvider = CreateTestProvider(CompactId, "Compact");
        host.RegisterStyleProviders([defProvider, glassProvider, compactProvider]);
        var root = new ZeroGcMixedWebComponent();
        host.MountRoot(root);

        // Warm up caches, slabs, nested scopes, Tier-3 translation, and JIT paths.
        for (int i = 0; i < 4; i++)
        {
            host.SetDesignSystem(i % 2 == 0 ? GlassId : CompactId);
            host.SetColorScheme(i % 2 == 0 ? ColorScheme.Light : ColorScheme.Dark);
            host.UpdateMediaPreferences(new AccessibilityPreferences(prefersReducedTransparency: i % 2 == 0));
            host.RenderFrame();
        }

        Assert.False(host.NeedsFrame);
        Assert.Equal(0, host.RenderFrame()); // 0% idle CPU

        int tier3Before = root.Tier3RenderCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.SetDesignSystem(i % 2 == 0 ? GlassId : CompactId);
            host.SetColorScheme(i % 2 == 0 ? ColorScheme.Light : ColorScheme.Dark);
            host.UpdateMediaPreferences(new AccessibilityPreferences(prefersReducedTransparency: i % 2 == 0));
            _ = host.RenderFrame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(tier3Before + 10, root.Tier3RenderCount);
        Assert.False(host.NeedsFrame);
    }

    [Fact]
    public void M5_DirAutoDoesNotEmitHtmlDirOnTier1OrTier3AndTier3EmitsUnicodeBidiPlaintext()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.MountRoot(new AutoDirectionWebComponent());

        Assert.True(backend.TryFindNodeByTestId("tier1-auto", out uint t1Cid, out uint t1Key, out _));
        Assert.False(backend.TryGetNodeAttribute(t1Cid, t1Key, "dir", out _));

        Assert.True(backend.TryFindNodeByTestId("tier3-auto", out uint t3Cid, out uint t3Key, out _));
        Assert.False(backend.TryGetNodeAttribute(t3Cid, t3Key, "dir", out _));
        Assert.True(backend.TryGetNodeInlineStyle(t3Cid, t3Key, out string t3Style));
        Assert.Contains("unicode-bidi:plaintext;", t3Style, StringComparison.Ordinal);
        Assert.DoesNotContain("direction:", t3Style, StringComparison.Ordinal);
        Assert.DoesNotContain("dir=\"auto\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
    }

    [Fact]
    public void M7_WebHostSyncsRootDirFromDirectionOverrideAndRtlLocalization()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.MountRoot(new AutoDirectionWebComponent());

        // L14: Default LTR emits explicit `dir="ltr"` at mount so author/host page `dir="rtl"` never leaks or flips later!
        Assert.Equal(TextDirection.Ltr, backend.RootDirection);
        Assert.Contains(" dir=\"ltr\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 1. Explicit DirectionOverride = Rtl -> root gets dir="rtl".
        host.Components.DirectionOverride = TextDirection.Rtl;
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame() > 0);
        Assert.Equal(TextDirection.Rtl, backend.RootDirection);
        Assert.Contains(" dir=\"rtl\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 2. Explicit DirectionOverride = Ltr -> root gets dir="ltr".
        host.Components.DirectionOverride = TextDirection.Ltr;
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame() > 0);
        Assert.Equal(TextDirection.Ltr, backend.RootDirection);
        Assert.Contains(" dir=\"ltr\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 3. Reset to Inherit with LTR locale -> stays explicit dir="ltr".
        host.Components.DirectionOverride = TextDirection.Inherit;
        Assert.Equal(TextDirection.Ltr, backend.RootDirection);
        Assert.Contains(" dir=\"ltr\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 4. RTL localization without DirectionOverride -> root gets dir="rtl".
        var rtlLoc = new RaviaLocalization("ar");
        host.Components.Localization = rtlLoc;
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame() > 0);
        Assert.Equal(TextDirection.Rtl, backend.RootDirection);
        Assert.Contains(" dir=\"rtl\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 5. Switch culture back to LTR -> root switches cleanly back to dir="ltr".
        rtlLoc.SetCulture("en-US");
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame() > 0);
        Assert.Equal(TextDirection.Ltr, backend.RootDirection);

        // 6. Verify browser JS parity asset handles envFlags bits 6 & 7 (`dir` attr).
        string js = ReadParityJsAsset();
        Assert.Contains("(flags & 64) !== 0", js, StringComparison.Ordinal);
        Assert.Contains("(flags & 128) !== 0", js, StringComparison.Ordinal);
        Assert.Contains("rootEl.setAttribute('dir'", js, StringComparison.Ordinal);
        Assert.Contains("rootEl.removeAttribute('dir')", js, StringComparison.Ordinal);
    }

    [Fact]
    public void L1_L2_L4_L11_WebRuntimeLowFixesRegression()
    {
        // L4: ravia-web.css sets --ravia-bg-current and --ravia-bg-solid on default TextInput/TextArea.
        string webCss = ReadWebCssAsset();
        int inputIdx = webCss.IndexOf(".ravia-input:not([data-ravia-unstyled=\"1\"])", StringComparison.Ordinal);
        Assert.True(inputIdx >= 0);
        int blockEnd = webCss.IndexOf('}', inputIdx);
        string inputBlock = webCss.Substring(inputIdx, blockEnd - inputIdx);
        Assert.Contains("--ravia-bg-current: var(--ravia-surface-elevated);", inputBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-solid: var(--ravia-surface-elevated);", inputBlock, StringComparison.Ordinal);

        // L1: StyleScope with both Name and ScopeId prefers explicit ScopeId (matching Native StyleScope.cs:48).
        StyleScopeId explicitScope = StyleScopeId.FromName("explicit-scope");
        RaviaWebCssRegistry.RegisterStyleScopeName(explicitScope, "explicit-scope");

        // L2: Re-registering a new provider instance for the active DesignSystemId rebinds ActiveStyleProvider.
        IStyleProvider provV1 = CreateTestProvider(DesignSystemId.Default, "Default");
        IStyleProvider provV2 = CreateTestProvider(DesignSystemId.Default, "Default");
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.RegisterStyleProviders([provV1]);
        Assert.Same(provV1, host.Components.ActiveStyleProvider);
        host.RegisterStyleProviders([provV2]);
        Assert.Same(provV2, host.Components.ActiveStyleProvider);

        // L19: Re-registering providers must NOT replace a custom provider explicitly attached via SetStyleProvider.
        IStyleProvider customOverride = CreateTestProvider(DesignSystemId.Default, "Default");
        host.SetStyleProvider(customOverride);
        Assert.Same(customOverride, host.Components.ActiveStyleProvider);
        host.RegisterStyleProviders([provV2]);
        Assert.Same(customOverride, host.Components.ActiveStyleProvider);

        // Restore registered provider before mounting root.
        host.SetDesignSystem(DesignSystemId.Default);
        Assert.Same(provV2, host.Components.ActiveStyleProvider);

        // L1 + M10: Mount root exercising StyleScope precedence + PushDirection(Rtl / Auto) parity across Tier-1 & Tier-3 children.
        var root = new LowFixesWebRootComponent(explicitScope);
        host.MountRoot(root);
        Assert.True(backend.TryFindNodeByTestId("l1-scoped-box", out uint scCid, out uint scKey, out _));
        Assert.True(backend.TryGetNodeAttribute(scCid, scKey, "data-ravia-s0", out string scopeAttr));
        Assert.Equal("explicit-scope", scopeAttr);

        Assert.True(root.ChildObservedIsRtl);
        Assert.True(root.StyleBuiltUnderRtl);
        Assert.True(backend.TryFindNodeByTestId("l11-hinted-child", out uint chCid, out uint chKey, out _));
        Assert.True(backend.TryGetNodeAttribute(chCid, chKey, "dir", out string childDir));
        Assert.Equal("rtl", childDir);

        Assert.False(root.AutoChildObservedIsRtl);
        Assert.True(backend.TryFindNodeByTestId("m10-auto-child", out uint auCid, out uint auKey, out _));
        Assert.False(backend.TryGetNodeAttribute(auCid, auKey, "dir", out _));

        // M10 Tier-3 parity: RangeSlider inside PushDirection(Rtl) observes b.IsRtl == true and stamps dir="rtl" on its root DOM node.
        Assert.True(root.Tier3ChildObservedIsRtl);
        Assert.True(backend.TryFindNodeByTestId("m10-t3-rtl-child", out uint t3Cid, out uint t3Key, out _));
        Assert.True(backend.TryGetNodeAttribute(t3Cid, t3Key, "dir", out string t3Dir));
        Assert.Equal("rtl", t3Dir);
    }

    private static string ReadWebCssAsset()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string path = Path.Combine(dir.FullName, "src", "Ravia.Web", "wwwroot", "ravia-web.css");
            if (File.Exists(path)) return File.ReadAllText(path);
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/Ravia.Web/wwwroot/ravia-web.css.");
    }

    private sealed class LowFixesWebRootComponent(StyleScopeId explicitScope) : RaviaComponent, IRaviaWebRenderable
    {
        private readonly StyleScope _scopeComp = new() { Name = "wrong-name", ScopeId = explicitScope };
        private readonly HintedChild _hintedChild = new("l11-hinted-child");
        private readonly HintedChild _autoChild = new("m10-auto-child");
        private readonly Tier3RtlProbeChild _t3Child = new();
        public bool ChildObservedIsRtl => _hintedChild.ObservedIsRtl;
        public bool AutoChildObservedIsRtl => _autoChild.ObservedIsRtl;
        public bool Tier3ChildObservedIsRtl => _t3Child.ObservedIsRtl;
        public bool StyleBuiltUnderRtl { get; private set; }

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            var frag = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { });
            _scopeComp.ChildContent = frag;
            b.RegisterWebFragment(in frag, static (object _, scoped ref WebTreeBuilder wb, ComponentId ownerId, uint _) =>
            {
                int idx = wb.OpenElement(WebNodeKind.Box, ownerId.Value, 10u, ""u8, testId: "l1-scoped-box");
                wb.SetNodeStyleMetadata(idx, "ravia/Box"u8);
                wb.CloseElement();
            });
            if (!b.TryGetChild(selfId, 1u, 1u, out StyleScope? sc, out ComponentId scId))
            {
                sc = _scopeComp;
                scId = b.MountChild(selfId, 1u, 1u, sc);
            }

            b.RenderChild(sc, scId, paramsChanged: false);

            {
                using WebDirectionScope dir = b.PushDirection(TextDirection.Rtl);
                StyleBuiltUnderRtl = b.IsRtl;
                if (!b.TryGetChild(selfId, 2u, 2u, out HintedChild? hc, out ComponentId hcId))
                {
                    hc = _hintedChild;
                    hcId = b.MountChild(selfId, 2u, 2u, hc);
                }

                b.SetNextChildClassHint("p-2 dir-rtl"u8);
                b.RenderChild(hc, hcId, paramsChanged: false);
            }

            {
                using WebDirectionScope autoDir = b.PushDirection(TextDirection.Auto);
                if (!b.TryGetChild(selfId, 3u, 3u, out HintedChild? ac, out ComponentId acId))
                {
                    ac = _autoChild;
                    acId = b.MountChild(selfId, 3u, 3u, ac);
                }

                b.RenderChild(ac, acId, paramsChanged: false);
            }

            {
                using WebDirectionScope t3Dir = b.PushDirection(TextDirection.Rtl);
                if (!b.TryGetChild(selfId, 4u, 4u, out Tier3RtlProbeChild? t3, out ComponentId t3Id))
                {
                    t3 = _t3Child;
                    t3Id = b.MountChild(selfId, 4u, 4u, t3);
                }

                b.RenderChild(t3, t3Id, paramsChanged: false);
            }
        }

        private sealed class HintedChild(string testId) : RaviaComponent, IRaviaWebRenderable
        {
            public bool ObservedIsRtl { get; private set; }
            public override void Render(scoped ref FrameBuilder b) { }

            public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
            {
                ObservedIsRtl = b.IsRtl;
                _ = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, b.CurrentChildClassHint, testId: testId);
                b.CloseElement();
            }
        }

        private sealed class Tier3RtlProbeChild : RaviaComponent
        {
            public bool ObservedIsRtl { get; private set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ObservedIsRtl = b.IsRtl;
                Style s = Style.Default with { Padding = new Edges(0f, b.IsRtl ? 16f : 0f, 0f, b.IsRtl ? 0f : 16f) };
                uint idx = b.OpenBox(in s, componentId: b.OwnerId.Value, stableKey: 30u);
                b.SetTestId(idx, b.OwnerId.Value, 30u, "m10-t3-rtl-child");
                b.CloseBox();
            }
        }
    }

    [Fact]
    public void M9_WebTier1DirRtlPushesDirectionToScratchBuilderAndMemoizedTier3Children()
    {
        var boxKey = new StyleRuleLookupKey(PrimitiveStyleTargets.Box);
        ImmutableStyleProvider dirProvider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new StyleRuleEntry(boxKey, StyleOverride.Empty.WithPaddingLeft(16f))],
            rtlRuleOverrides: [new StyleRuleEntry(boxKey, StyleOverride.Empty.WithPaddingRight(16f))]);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.RegisterStyleProviders([dirProvider]);
        var root = new Tier1DirWithTier3ChildrenComponent();
        host.MountRoot(root);

        // 1. Inside Tier-1 dir-rtl container: b.IsRtl == true; inside nested dir-ltr: false; after close: false.
        Assert.True(root.ObservedOuterIsRtl);
        Assert.False(root.ObservedNestedLtrIsRtl);
        Assert.False(root.ObservedAfterCloseIsRtl);

        // Tier-3 child & memoized grandchild inside dir-rtl get padding on RIGHT (16px), NOT left!
        Assert.True(backend.TryFindNodeByTestId("t3-outer-grandchild", out uint gcCid, out uint gcKey, out _));
        Assert.True(backend.TryGetNodeInlineStyle(gcCid, gcKey, out string rtlGcStyle));
        Assert.Contains("padding:0px 16px 0px 0px;", rtlGcStyle, StringComparison.Ordinal);
        Assert.Equal(1, root.OuterChild.Grandchild.RenderCount);

        // Tier-3 child inside nested dir-ltr gets padding on LEFT (16px)!
        Assert.True(backend.TryFindNodeByTestId("t3-nested-ltr", out uint nlCid, out uint nlKey, out _));
        Assert.True(backend.TryGetNodeInlineStyle(nlCid, nlKey, out string ltrStyle));
        Assert.Contains("padding:0px 0px 0px 16px;", ltrStyle, StringComparison.Ordinal);

        // 2. Flip outer Tier-1 container from dir-rtl to dir-ltr -> memoized Tier-3 grandchild MUST re-render and flip padding to LEFT!
        root.SetOuterRtl(false);
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame() > 0);
        Assert.False(root.ObservedOuterIsRtl);
        Assert.Equal(2, root.OuterChild.Grandchild.RenderCount);

        Assert.True(backend.TryGetNodeInlineStyle(gcCid, gcKey, out string flippedGcStyle));
        Assert.Contains("padding:0px 0px 0px 16px;", flippedGcStyle, StringComparison.Ordinal);
    }

    private sealed class Tier1DirWithTier3ChildrenComponent : RaviaComponent, IRaviaWebRenderable
    {
        private bool _outerRtl = true;
        public bool ObservedOuterIsRtl { get; private set; }
        public bool ObservedNestedLtrIsRtl { get; private set; }
        public bool ObservedAfterCloseIsRtl { get; private set; }
        public Tier3MemoParentChild OuterChild { get; } = new();
        private readonly Tier3LeafBoxChild _nestedLtrChild = new("t3-nested-ltr");

        public void SetOuterRtl(bool rtl)
        {
            _outerRtl = rtl;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            int outerIdx = b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, _outerRtl ? "ravia-col dir-rtl"u8 : "ravia-col dir-ltr"u8);
            b.SetNodeDirection(outerIdx, _outerRtl ? TextDirection.Rtl : TextDirection.Ltr);
            ObservedOuterIsRtl = b.IsRtl;

            if (!b.TryGetChild(selfId, 2u, 2u, out Tier3MemoParentChild? oc, out ComponentId ocId))
            {
                oc = OuterChild;
                ocId = b.MountChild(selfId, 2u, 2u, oc);
            }

            b.RenderChild(oc, ocId, paramsChanged: false);

            int innerIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 3u, "dir-ltr"u8);
            b.SetNodeDirection(innerIdx, TextDirection.Ltr);
            ObservedNestedLtrIsRtl = b.IsRtl;

            if (!b.TryGetChild(selfId, 4u, 4u, out Tier3LeafBoxChild? nlc, out ComponentId nlcId))
            {
                nlc = _nestedLtrChild;
                nlcId = b.MountChild(selfId, 4u, 4u, nlc);
            }

            b.RenderChild(nlc, nlcId, paramsChanged: false);
            b.CloseElement();

            b.CloseElement();
            ObservedAfterCloseIsRtl = b.IsRtl;
        }

        public sealed class Tier3MemoParentChild : RaviaComponent
        {
            public Tier3LeafBoxChild Grandchild { get; } = new("t3-outer-grandchild");

            public override void Render(scoped ref FrameBuilder b)
            {
                _ = b.OpenCol(Style.Default, stableKey: 10u);
                if (!b.TryGetChild(Id, 11u, 11u, out Tier3LeafBoxChild? gc, out ComponentId gcId))
                {
                    gc = Grandchild;
                    gcId = b.MountChild(Id, 11u, 11u, gc);
                }

                // Memoized grandchild (paramsChanged: false) must invalidate via ReadsDirection when Tier-1 parent flips dir!
                b.RenderChild(gc, gcId, paramsChanged: false);
                b.CloseCol();
            }
        }

        public sealed class Tier3LeafBoxChild(string testId) : RaviaComponent
        {
            public int RenderCount { get; private set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                RenderCount++;
                ComponentStyleContext ctx = b.GetComponentStyle(PrimitiveStyleTargets.Box);
                StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
                Style s = Style.Default;
                ov.ApplyTo(ref s);
                uint idx = b.OpenBox(in s, componentId: b.OwnerId.Value, stableKey: 20u);
                b.SetTestId(idx, b.OwnerId.Value, 20u, testId);
                b.CloseBox();
            }
        }
    }

    private static string ReadParityJsAsset()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string path = Path.Combine(dir.FullName, "src", "Ravia.Web", "wwwroot", "ravia-web-parity.js");
            if (File.Exists(path)) return File.ReadAllText(path);
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/Ravia.Web/wwwroot/ravia-web-parity.js.");
    }

    private sealed class AutoDirectionWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        private readonly AutoDirectionTier3Child _tier3 = new();
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            int idx = b.OpenElement(WebNodeKind.Row, selfId.Value, 1u, "ravia-row dir-auto"u8, testId: "tier1-auto");
            b.SetNodeDirection(idx, TextDirection.Auto);
            b.CloseElement();

            if (!b.TryGetChild(selfId, 2u, 2u, out AutoDirectionTier3Child? child, out ComponentId childId))
            {
                child = _tier3;
                childId = b.MountChild(selfId, 2u, 2u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
        }

        private sealed class AutoDirectionTier3Child : RaviaComponent
        {
            public override void Render(scoped ref FrameBuilder b)
            {
                uint idx = b.OpenBox(Style.Default, stableKey: 10u);
                b.SetTestId(idx, b.OwnerId.Value, 10u, "tier3-auto");
                NodeLayoutExt ext = NodeLayoutExt.Default;
                ext.TextDirection = TextDirection.Auto;
                b.AttachNodeLayoutExt(idx, in ext);
                b.CloseBox();
            }
        }
    }

    private static IStyleProvider CreateTestProvider(DesignSystemId id, string name) => new MinimalTestStyleProvider(id, name);

    private sealed class MinimalTestStyleProvider(DesignSystemId id, string name) : IStyleProvider
    {
        public DesignSystemId Id => id;
        public string Name => name;
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => target == ButtonTarget || target == SliderTarget;
        public bool HasPublicClass(StyleClassId classId) => classId == SurfaceClass;
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private sealed class Depth9ScopeComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            using var h0 = b.PushStyleScope("s0"u8, StyleScopeId.FromName("s0"));
            using var h1 = b.PushStyleScope("s1"u8, StyleScopeId.FromName("s1"));
            using var h2 = b.PushStyleScope("s2"u8, StyleScopeId.FromName("s2"));
            using var h3 = b.PushStyleScope("s3"u8, StyleScopeId.FromName("s3"));
            using var h4 = b.PushStyleScope("s4"u8, StyleScopeId.FromName("s4"));
            using var h5 = b.PushStyleScope("s5"u8, StyleScopeId.FromName("s5"));
            using var h6 = b.PushStyleScope("s6"u8, StyleScopeId.FromName("s6"));
            using var h7 = b.PushStyleScope("s7"u8, StyleScopeId.FromName("s7"));
            using (var h8 = b.PushStyleScope("s8"u8, StyleScopeId.FromName("s8")))
            {
                // 9th scope saturates at depth 8.
            }

            int idx = b.OpenElement(WebNodeKind.Button, selfId.Value, 10u, "ravia-btn"u8, testId: "after-pop9");
            b.SetNodeStyleMetadata(idx, "ravia/Button"u8);
            b.CloseElement();
        }
    }

    private sealed class AtomicSwitchRootComponent : RaviaComponent, IRaviaWebRenderable
    {
        public int RenderCount { get; private set; }
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            RenderCount++;
            _ = b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "ravia-col"u8);
            using (var scope = b.PushStyleScope("editor"u8, EditorScope))
            {
                int btnIdx = b.OpenElement(WebNodeKind.Button, selfId.Value, 2u, "ravia-btn px-5"u8, testId: "apply-btn");
                b.SetNodeStyleMetadata(btnIdx, "ravia/Button"u8, "primary"u8);
                b.CloseElement();
            }

            b.TextInput(selfId.Value, 3u, "ravia-input"u8, value: null, placeholder: "Type", isMultiLine: false, isPassword: false, isReadOnly: false, eventSlotId: 1, flags: InteractionFlags.Focusable | InteractionFlags.KeyInput, testId: "editor-input");
            _ = b.OpenScrollView(selfId.Value, 99u, "ravia-scroll"u8, ScrollDirection.Vertical, initialViewportWidth: 320f, initialViewportHeight: 200f);
            _ = b.OpenElement(WebNodeKind.Box, selfId.Value, 100u, "h-[600px]"u8);
            b.CloseElement();
            b.CloseScrollView();
            b.CloseElement();
        }
    }

    private sealed class Tier3CustomSlotAndPerSideBorderComponent : RaviaComponent, IRaviaWebRenderable
    {
        private readonly Tier3Child _child = new();
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            using var outer = b.PushStyleScope("editor"u8, EditorScope);
            if (!b.TryGetChild(selfId, 1u, 1u, out Tier3Child? child, out ComponentId childId))
            {
                child = _child;
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);

            int afterIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, ""u8, testId: "after-tier3");
            b.SetNodeStyleMetadata(afterIdx, "ravia/Box"u8);
            b.CloseElement();
        }

        private sealed class Tier3Child : RaviaComponent
        {
            public override void Render(scoped ref FrameBuilder b)
            {
                using var inner = b.PushStyleScope(StyleScopeId.FromName("inner-tier3"));
                Style s = Style.Default with
                {
                    Background = ColorToken.FromTheme((ThemeColorId)24),
                    BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                uint idx = b.OpenBox(in s, stableKey: 10u);
                b.SetTestId(idx, b.OwnerId.Value, 10u, "tier3-meter");
                NodeLayoutExt ext = NodeLayoutExt.FromBorderWidths(0f, 0f, 0f, 3f);
                ext.TextDirection = TextDirection.Rtl;
                b.AttachNodeLayoutExt(idx, in ext);
                b.CloseBox();
            }
        }
    }

    private sealed class Tier3GlassBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Background = ColorToken.FromHexRgba(0xFFFFFF20u) };
            uint idx = b.OpenBox(in s, stableKey: 1u);
            b.SetTestId(idx, b.OwnerId.Value, 1u, "tier3-glass");
            StyleOverride glassOv = StyleOverride.Empty.WithLiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f, dispersion: 0.12f, fresnelIntensity: 0.45f);
            b.ApplyStyleChannels(idx, in glassOv);
            b.CloseBox();
        }
    }

    private sealed class ZeroGcMixedWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly StyleScopeId ToolbarScope = StyleScopeId.FromName("toolbar");
        private readonly ZeroGcTier3Meter _meter = new();
        public int Tier3RenderCount => _meter.RenderCount;
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            using var outer = b.PushStyleScope("editor"u8, EditorScope);
            using var inner = b.PushStyleScope("toolbar"u8, ToolbarScope);
            int idx = b.OpenElement(WebNodeKind.Button, selfId.Value, 1u, "ravia-btn px-5"u8);
            if (b.HasActiveStyleContext)
            {
                b.SetNodeStyleMetadata(idx, "ravia/Button"u8, "primary"u8);
            }

            b.CloseElement();

            if (!b.TryGetChild(selfId, 2u, 2u, out ZeroGcTier3Meter? child, out ComponentId childId))
            {
                child = _meter;
                childId = b.MountChild(selfId, 2u, 2u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
        }

        private sealed class ZeroGcTier3Meter : RaviaComponent
        {
            private static readonly Style RootStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(12f), Background = ColorToken.FromTheme(ThemeColorId.Surface) };
            private static readonly Style FillStyle = Style.Default with { Width = Dimension.Percent(68f), Height = Dimension.Percent(100f), Background = ColorToken.FromTheme(ThemeColorId.Accent) };
            public int RenderCount { get; private set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                RenderCount++;
                _ = b.OpenRow(in RootStyle, stableKey: 30u);
                _ = b.OpenBox(in FillStyle, stableKey: 31u);
                b.CloseBox();
                b.CloseRow();
            }
        }
    }

    private sealed class OracleFixtureProvider(DesignSystemId id, string name, uint version = 1u, bool isRtl = false) : IStyleProvider
    {
        private static readonly StyleTargetId RtlBoxTarget = StyleTargetId.ForQualified("Acme/RtlBox");
        private static readonly StyleScopeId RtlScope = StyleScopeId.FromName("rtlScope");
        private static readonly StyleScopeId ToolbarScope = StyleScopeId.FromName("toolbar");
        private static readonly StyleVariantId Primary = StyleVariantId.FromName("primary");

        public DesignSystemId Id => id;
        public string Name => name;
        public uint Version => version;
        public bool HasTarget(StyleTargetId target) => target == ButtonTarget || target == RtlBoxTarget || target == SliderTarget;
        public bool HasPublicClass(StyleClassId classId) => classId == SurfaceClass;

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact)
        {
            if (classId != SurfaceClass || state != StyleConditionBucket.Base || breakpoint != StyleBreakpointBucket.None)
            {
                return false;
            }

            float bw = id == CompactId ? 0f : 1f;
            StyleOverride ov = StyleOverride.Empty.WithBorderWidth(bw);
            target = StyleOverride.Merge(in target, in ov);
            impact |= StyleImpact.Layout | StyleImpact.Paint;
            return true;
        }

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.State != StyleConditionBucket.Base || key.Breakpoint != StyleBreakpointBucket.None) return false;
            if (key.Target == ButtonTarget && key.Part == StylePartId.None)
            {
                if (key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                {
                    StyleOverride ov = StyleOverride.Empty.WithPadding(Edges.Symmetric(8f, 16f)).WithMinWidth(Dimension.Px(96f));
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == EditorScope && key.Variant == StyleVariantId.None)
                {
                    StyleOverride ov = StyleOverride.Empty.WithPadding(Edges.Symmetric(4f, 8f));
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == ToolbarScope && key.Variant == StyleVariantId.None)
                {
                    StyleOverride ov = StyleOverride.Empty.WithPadding(Edges.Symmetric(10f, 14f));
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == StyleScopeId.None && key.Variant == Primary)
                {
                    StyleOverride ov = StyleOverride.Empty.WithBackground(ColorToken.FromTheme((ThemeColorId)24));
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Paint;
                    return true;
                }
            }

            if (key.Target == RtlBoxTarget && key.Part == StylePartId.None)
            {
                if (key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                {
                    Style s = Style.Default with { Padding = new Edges(0f, 0f, 0f, 10f) };
                    StyleOverride ov = new(in s, StyleOverrideMask.PaddingLeft);
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == RtlScope && key.Variant == StyleVariantId.None)
                {
                    Style s = isRtl
                        ? Style.Default with { Padding = new Edges(0f, 8f, 0f, 0f) }
                        : Style.Default with { Padding = new Edges(0f, 8f, 0f, 16f) };
                    StyleOverrideMask mask = isRtl
                        ? StyleOverrideMask.PaddingRight
                        : StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight;
                    StyleOverride ov = new(in s, mask);
                    target = StyleOverride.Merge(in target, in ov);
                    impact |= StyleImpact.Layout;
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class Case2CustomTier3ComponentsHost : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly StyleTargetId PanelTarget = StyleTargetId.ForQualified("Acme/Panel");
        private static readonly StyleTargetId AcmeBtnTarget = StyleTargetId.ForQualified("Acme/Button");
        private static readonly StyleOverride LocalPx5 = new(Style.Default with { Padding = new Edges(0f, 20f, 0f, 20f) }, StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight);
        private readonly Tier3StyledLeaf _panel = new("case2-panel-surface", 101u);
        private readonly Tier3StyledLeaf _btn = new("case2-btn-surface-px5", 102u);

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            IStyleProvider? provider = b.ActiveStyleProvider;
            StyleBreakpointBucket bp = b.GetActiveBreakpointBucket();

            var panelCtx = new ComponentStyleContext(provider, PanelTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, bp, StyleScopeChain.Empty);
            StyleOverride panelStyle = StyleResolver.TraceRoot(in panelCtx, StyleOverride.None, StyleOverride.None, SurfaceClass).Resolved;
            if (!b.TryGetChild(selfId, 1u, 1u, out Tier3StyledLeaf? pChild, out ComponentId pId))
            {
                pChild = _panel;
                pId = b.MountChild(selfId, 1u, 1u, pChild);
            }

            bool pChanged = !pChild.Style.Equals(panelStyle);
            pChild.Style = panelStyle;
            b.RenderChild(pChild, pId, pChanged);

            var btnCtx = new ComponentStyleContext(provider, AcmeBtnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, bp, StyleScopeChain.Empty);
            StyleOverride btnStyle = StyleResolver.TraceRoot(in btnCtx, StyleOverride.None, in LocalPx5, SurfaceClass).Resolved;
            if (!b.TryGetChild(selfId, 2u, 2u, out Tier3StyledLeaf? bChild, out ComponentId bId))
            {
                bChild = _btn;
                bId = b.MountChild(selfId, 2u, 2u, bChild);
            }

            bool bChanged = !bChild.Style.Equals(btnStyle);
            bChild.Style = btnStyle;
            b.RenderChild(bChild, bId, bChanged);
        }

        private sealed class Tier3StyledLeaf(string testId, uint stableKey) : RaviaComponent
        {
            public StyleOverride Style { get; set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                Style s = global::Ravia.Style.Default;
                Style.ApplyTo(ref s);
                uint idx = b.OpenBox(in s, stableKey: stableKey);
                b.SetTestId(idx, b.OwnerId.Value, stableKey, testId);
                b.CloseBox();
            }
        }
    }

    private sealed class PrecompiledOptionAScopeHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        private readonly PrecompiledLibraryButton _outsideBtn = new("precomp-outside");
        private readonly PrecompiledLibraryButton _insideBtn = new("precomp-inside-scope");

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 1u, 1u, out PrecompiledLibraryButton? outChild, out ComponentId outId))
            {
                outChild = _outsideBtn;
                outId = b.MountChild(selfId, 1u, 1u, outChild);
            }

            b.RenderChild(outChild, outId, paramsChanged: false);

            using var scope = b.PushStyleScope("editor"u8, EditorScope);
            if (!b.TryGetChild(selfId, 2u, 2u, out PrecompiledLibraryButton? inChild, out ComponentId inId))
            {
                inChild = _insideBtn;
                inId = b.MountChild(selfId, 2u, 2u, inChild);
            }

            b.RenderChild(inChild, inId, paramsChanged: false);
        }

        private sealed class PrecompiledLibraryButton(string testId) : RaviaComponent, IRaviaWebRenderable
        {
            public override void Render(scoped ref FrameBuilder b) { }

            public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
            {
                int idx = b.OpenElement(WebNodeKind.Button, selfId.Value, 1u, "ravia-btn"u8, testId: testId);
                if (b.HasActiveStyleContext)
                {
                    b.SetNodeStyleMetadata(idx, "ravia/Button"u8);
                }

                b.CloseElement();
            }
        }
    }

    private sealed class Tier3EnterScopeChainHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly StyleScopeId ToolbarScope = StyleScopeId.FromName("toolbar");
        private readonly IsolatedScopeTier3Child _child = new();

        public bool SawOuterEditorBeforeEnter => _child.SawOuterEditorBeforeEnter;
        public bool SawIsolatedToolbarInsideEnter => _child.SawIsolatedToolbarInsideEnter;
        public bool SawOuterEditorInsideEnter => _child.SawOuterEditorInsideEnter;
        public Edges IsolatedResolvedPadding => _child.IsolatedResolvedPadding;
        public bool SawOuterEditorAfterDispose => _child.SawOuterEditorAfterDispose;

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            using var outer = b.PushStyleScope("editor"u8, EditorScope);
            if (!b.TryGetChild(selfId, 1u, 1u, out IsolatedScopeTier3Child? child, out ComponentId childId))
            {
                child = _child;
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);

            int afterIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, ""u8, testId: "after-enter-scope-chain");
            b.SetNodeStyleMetadata(afterIdx, "ravia/Box"u8);
            b.CloseElement();
        }

        private sealed class IsolatedScopeTier3Child : RaviaComponent
        {
            public bool SawOuterEditorBeforeEnter { get; private set; }
            public bool SawIsolatedToolbarInsideEnter { get; private set; }
            public bool SawOuterEditorInsideEnter { get; private set; }
            public Edges IsolatedResolvedPadding { get; private set; }
            public bool SawOuterEditorAfterDispose { get; private set; }

            private static bool ChainContains(in StyleScopeChain chain, StyleScopeId id)
            {
                for (int i = 0; i < chain.Count; i++)
                {
                    if (chain[i] == id) return true;
                }

                return false;
            }

            public override void Render(scoped ref FrameBuilder b)
            {
                StyleScopeChain before = b.CaptureStyleScopeChain();
                SawOuterEditorBeforeEnter = ChainContains(in before, EditorScope);
                StyleScopeChain isolated = StyleScopeChain.Empty.Push(ToolbarScope);
                using (b.EnterStyleScopeChain(in isolated))
                {
                    StyleScopeChain current = b.CaptureStyleScopeChain();
                    SawIsolatedToolbarInsideEnter = ChainContains(in current, ToolbarScope);
                    SawOuterEditorInsideEnter = ChainContains(in current, EditorScope);
                    var ctx = new ComponentStyleContext(b.ActiveStyleProvider, ButtonTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, b.GetActiveBreakpointBucket(), current);
                    Style s = Style.Default;
                    StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None).Resolved.ApplyTo(ref s);
                    IsolatedResolvedPadding = s.Padding;
                }

                StyleScopeChain after = b.CaptureStyleScopeChain();
                SawOuterEditorAfterDispose = ChainContains(in after, EditorScope);
                Style boxStyle = Style.Default;
                _ = b.OpenBox(in boxStyle, stableKey: 1u);
                b.CloseBox();
            }
        }
    }

    private sealed class ScopedSliderPartHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            using var scope = b.PushStyleScope("editor"u8, EditorScope);
            int idx = b.OpenElement(WebNodeKind.Box, selfId.Value, 5u, ""u8, testId: "slider-thumb-scoped");
            b.SetNodePartMetadata(idx, "Ravia.Controls/Slider"u8, "thumb"u8);
            b.CloseElement();
        }
    }

    [Fact]
    public void M1_WebDomEmitsRealDirAttributeForTier1AndTier3RtlSubtreesAndMatchesDirPseudoClass()
    {
        // End-to-end M1 proof: RTL comes strictly from Ravia's own rendered DOM (Tier-1 SetNodeDirection + Tier-3 PushDirection),
        // never from a synthetic evaluator flag.
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.RegisterStyleProviders([CreateTestProvider(DesignSystemId.Default, "Default"), CreateTestProvider(GlassId, "Glass")]);
        Assert.True(host.SetDesignSystem(GlassId));

        // 1. Tier-1 Web component emitting SetNodeDirection(TextDirection.Rtl) on an ancestor container.
        var tier1Root = new RtlMixedDirectionHostComponent { UseRtl = true };
        host.MountRoot(tier1Root);

        string htmlRtl = backend.RenderHtmlSnapshot();
        Assert.Contains("dir=\"rtl\"", htmlRtl, StringComparison.Ordinal);
        Assert.Contains("data-ravia-target=\"Acme/RtlBox\"", htmlRtl, StringComparison.Ordinal);

        Assert.True(backend.TryFindNodeByTestId("rtl-wrapper", out uint wrapCid, out uint wrapKey, out _));
        Assert.True(backend.TryGetNodeAttribute(wrapCid, wrapKey, "dir", out string wrapDir));
        Assert.Equal("rtl", wrapDir);

        Assert.True(backend.TryFindNodeByTestId("rtl-mixed-target", out uint tgtCid, out uint tgtKey, out _));
        Assert.True(backend.TryGetNodeAttribute(tgtCid, tgtKey, "data-ravia-target", out string tgtAttr));
        Assert.True(backend.TryGetNodeAttribute(tgtCid, tgtKey, "data-ravia-s0", out string scopeAttr));
        Assert.False(backend.TryGetNodeAttribute(tgtCid, tgtKey, "dir", out _)); // dir is on ancestor, not child!

        Eval eval = Eval.Parse(LoadRaviaWebCss(), SharedFixtureDesignCss);
        var ancestorDesc = new Eval.ElementDescriptor("div", ["dir-rtl"], new Dictionary<string, string> { ["dir"] = wrapDir });
        var targetDesc = new Eval.ElementDescriptor(
            "div",
            [],
            new Dictionary<string, string> { ["data-ravia-target"] = tgtAttr, ["data-ravia-s0"] = scopeAttr },
            Parent: ancestorDesc);
        var baseCtx = new Eval.EvaluationContext(DesignSystem: "glass", ViewportWidth: 500f);

        Eval.ComputedStyleResult rtlComputed = eval.Evaluate(targetDesc, baseCtx);
        Assert.Equal(8f, rtlComputed.GetPx("padding-right"));
        Assert.Equal(StyleOrigin.Scope, rtlComputed.GetOrigin("padding-right"));
        Assert.Equal(10f, rtlComputed.GetPx("padding-left"));
        Assert.Equal(StyleOrigin.GlobalBase, rtlComputed.GetOrigin("padding-left"));

        // Toggle Tier-1 container back to Inherit -> dir attribute removed cleanly by WebTreeDiffer -> resolves LTR!
        tier1Root.UseRtl = false;
        tier1Root.MarkDirty();
        Assert.True(host.RenderFrame() > 0);
        Assert.False(backend.TryGetNodeAttribute(wrapCid, wrapKey, "dir", out _));

        var ancestorAfterDesc = new Eval.ElementDescriptor("div", [], new Dictionary<string, string>());
        var targetAfterDesc = new Eval.ElementDescriptor(
            "div",
            [],
            new Dictionary<string, string> { ["data-ravia-target"] = tgtAttr, ["data-ravia-s0"] = scopeAttr },
            Parent: ancestorAfterDesc);
        Eval.ComputedStyleResult ltrComputed = eval.Evaluate(targetAfterDesc, baseCtx);
        Assert.Equal(16f, ltrComputed.GetPx("padding-left"));
        Assert.Equal(8f, ltrComputed.GetPx("padding-right"));

        // 2. Tier-3 FrameArena translation (b.PushDirection(TextDirection.Rtl)) ALSO emits real dir="rtl" on the DOM!
        var tier3Backend = new InMemoryWebDomBackend();
        using var tier3Host = new RaviaWebHost(tier3Backend);
        tier3Host.MountRoot(new Tier3PushDirectionComponent());
        string tier3Html = tier3Backend.RenderHtmlSnapshot();
        Assert.Contains("dir=\"rtl\"", tier3Html, StringComparison.Ordinal);
        Assert.True(tier3Backend.TryFindNodeByTestId("tier3-rtl-box", out uint t3Cid, out uint t3Key, out _));
        Assert.True(tier3Backend.TryGetNodeAttribute(t3Cid, t3Key, "dir", out string t3Dir));
        Assert.Equal("rtl", t3Dir);
    }

    private sealed class RtlMixedDirectionHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool UseRtl { get; set; }
        public void MarkDirty() => StateHasChanged();
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            int wrapIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, UseRtl ? "dir-rtl"u8 : ReadOnlySpan<byte>.Empty, testId: "rtl-wrapper");
            if (UseRtl)
            {
                b.SetNodeDirection(wrapIdx, TextDirection.Rtl);
            }

            using (b.PushStyleScope("rtlScope"u8, StyleScopeId.FromName("rtlScope")))
            {
                int childIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 2u, ReadOnlySpan<byte>.Empty, testId: "rtl-mixed-target");
                b.SetNodeStyleMetadata(childIdx, "Acme/RtlBox"u8);
                b.CloseElement();
            }

            b.CloseElement();
        }
    }

    private sealed class Tier3PushDirectionComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            using (b.PushDirection(TextDirection.Rtl))
            {
                uint idx = b.OpenBox(Style.Default, componentId: b.OwnerId.Value, stableKey: 10u);
                b.SetTestId(idx, b.OwnerId.Value, 10u, "tier3-rtl-box");
                b.CloseBox();
            }
        }
    }

    private sealed class Case2ActiveProviderReaderComponent : RaviaComponent, IRaviaWebRenderable
    {
        public string LastSeenProviderTag { get; private set; } = string.Empty;
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            IStyleProvider? prov = b.ActiveStyleProvider;
            LastSeenProviderTag = prov is null ? "none" : $"{prov.Name}:v{prov.Version}";
            _ = b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, "surface"u8);
            b.CloseElement();
        }
    }
}
