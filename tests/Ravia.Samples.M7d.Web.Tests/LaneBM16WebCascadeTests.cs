using Xunit;
using Eval = Ravia.Tests.SharedData.LaneBM16WebCascadeEvaluator;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Wave <c>9D</c> Slice <c>B9d</c> (<c>M16g.1</c>, Web Cascade): <c>B9d-MF1</c> and <c>B9d-MF4</c>, which render
/// components of <c>Ravia.Samples.M7d.Web</c>. The other rows are in <c>Ravia.Web.Tests</c>.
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
