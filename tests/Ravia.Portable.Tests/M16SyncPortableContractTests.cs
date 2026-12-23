using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> (zero Cargo, zero native dylib, zero OS SDK) verification of all
/// frozen <c>M16.0</c> styling contracts, two-assembly non-friend <c>Ravia.M16.FixtureLib</c>,
/// <see cref="StyleScope"/> placement-vs-ownership, <see cref="FakeAppearanceHostService"/>,
/// and <c>0 B</c> steady-state GC.
/// </summary>
public sealed class M16SyncPortableContractTests
{
    private sealed class FragmentAuthorRoot : RaviaComponent
    {
        private readonly StyleScope _editorScope = new() { Name = "editor" };
        public ComponentId ObservedFragmentOwner { get; private set; }
        public StyleScopeChain ObservedFragmentScope { get; private set; }
        public StyleOverride ObservedApplyResolved { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            // Fragment authored by outer root, invoked inside <StyleScope Name="editor">.
            var inner = new RenderFragment(this, b.OwnerId, static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                var self = (FragmentAuthorRoot)owner;
                self.ObservedFragmentOwner = fb.OwnerId;
                self.ObservedFragmentScope = fb.CaptureStyleScopeChain();
                ComponentStyleContext ctx = fb.GetComponentStyle(
                    M16FakeStyleProviders.ButtonTarget,
                    variant: M16FakeStyleProviders.PrimaryVariant);
                self.ObservedApplyResolved = ctx.ResolveRoot(
                    StyleOverride.None,
                    M16FakeStyleProviders.PaddingX(20f));
                Ravia.Style st = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, self.ObservedApplyResolved);
                uint idx = fb.OpenButton(in st, componentId: fb.OwnerId.Value, stableKey: 77u);
                fb.ApplyStyleChannels(idx, self.ObservedApplyResolved);
                fb.CloseButton();
            });

            _editorScope.ChildContent = inner;
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out StyleScope? scopeChild, out ComponentId scopeChildId))
            {
                scopeChild = _editorScope;
                scopeChildId = b.MountChild(b.OwnerId, 1u, 1u, scopeChild);
            }

            scopeChild.ChildContent = inner;
            b.RenderChild(scopeChild, scopeChildId, paramsChanged: true);
        }
    }

    private sealed class ThrowingScopeRoot : RaviaComponent
    {
        public bool ShouldThrow { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            using StyleScopeHandle outer = b.PushStyleScope(M16FakeStyleProviders.EditorScope);
            if (ShouldThrow)
            {
                throw new InvalidOperationException("Intentional throw inside StyleScope.");
            }

            _ = b.OpenBox(Ravia.Style.Default, stableKey: 1u);
            b.CloseBox();
        }
    }

    [Fact]
    public void MF1_Portable_TwoAssemblyNonFriendControlsAndPublicApiOnly()
    {
        // Confirm two same-named targets (Acme/Button vs ravia/Button) never collide.
        Assert.NotEqual(M16FakeStyleProviders.AcmeButtonTarget, M16FakeStyleProviders.ButtonTarget);
        Assert.Equal(DesignSystemId.FromName("Glass"), DesignSystemId.FromName("glass"));
        Assert.Equal(DesignSystemId.Default, DesignSystemId.FromName("DEFAULT"));

        // Render Acme.Controls.Meter + Acme.Controls.Button + Panel + Toolbar strictly over public APIs.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);

        var meter = new Meter { Value = 0.65f, Style = StyleOverride.Empty.WithWidth(Dimension.Px(160f)) };
        ComponentId meterId = host.MountRoot(meter);
        InteractionSnapshot emptySnap = default;
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in emptySnap, host);
        host.RenderRoot(ref b, meterId);

        Assert.Equal(2u, b.NodeCount); // root Row + fill Box
        Assert.False(b.Truncated);
        Assert.Equal(160f, arena.ActiveNodes[0].Style.Width.Value); // local 160px beats Glass 120px
        // Verify @part fill received Glass provider Accent (overriding Meter's default AccentMuted).
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[1].Style.Background);

        // Verify Acme/Button receives Glass backdrop + inner shadow via ApplyStyleChannels (zero channel loss)
        // and propagates resolved FontWeight + LineHeight onto the emitted label Text node.
        var acmeBtn = new Button
        {
            Label = "Save",
            PublicClass = M16FakeStyleProviders.SurfaceClass,
            Style = StyleOverride.Empty.WithFontWeight(700).WithLineHeight(24f),
        };
        var btnHost = new ComponentHost();
        btnHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        ComponentId btnId = btnHost.MountRoot(acmeBtn);
        FrameBuilder b2 = arena.BeginFrame(800f, 600f, 1f, in emptySnap, btnHost);
        btnHost.RenderRoot(ref b2, btnId);

        Assert.Equal(2u, b2.NodeCount);
        Assert.Equal((ushort)700, arena.ActiveNodes[1].Style.FontWeight);
        Assert.Equal(24f, arena.ActiveNodes[1].Style.LineHeight);
        Assert.True(arena.FxDescriptorCount > 0u, "Glass backdrop FX must be emitted through ApplyStyleChannels.");
        Assert.True(arena.InnerShadowCount > 0u, "Glass inner shadow must be emitted through ApplyStyleChannels.");

        // Verify Acme/Panel (Glass p-4 + FX) and Acme/Toolbar (Compact gap: 4px) strictly via public APIs.
        var panelHost = new ComponentHost();
        panelHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        ComponentId panelId = panelHost.MountRoot(new Panel());
        FrameBuilder bPanel = arena.BeginFrame(800f, 600f, 1f, in emptySnap, panelHost);
        panelHost.RenderRoot(ref bPanel, panelId);
        Assert.Equal(1u, bPanel.NodeCount);
        Assert.Equal(16f, arena.ActiveNodes[0].Style.Padding.Left);
        Assert.True(arena.FxDescriptorCount > 0u);

        var toolbarHost = new ComponentHost();
        toolbarHost.AttachStyleProvider(M16FakeStyleProviders.Compact);
        ComponentId toolbarId = toolbarHost.MountRoot(new Toolbar());
        FrameBuilder bToolbar = arena.BeginFrame(800f, 600f, 1f, in emptySnap, toolbarHost);
        toolbarHost.RenderRoot(ref bToolbar, toolbarId);
        Assert.Equal(1u, bToolbar.NodeCount);
        Assert.Equal(4f, arena.ActiveNodes[0].Style.GapColumn);
        Assert.Equal(6f, arena.ActiveNodes[0].Style.Padding.Top);
        Assert.Equal(10f, arena.ActiveNodes[0].Style.Padding.Left);

        // Verify BuildStyle seeds/clears VisualEffect and ApplyStyleChannels preserves existing NodeExt + applies Effects/LayoutPatch.
        FrameBuilder bChan = arena.BeginFrame(800f, 600f, 1f, in emptySnap, panelHost);
        Ravia.Style baseWithFx = Ravia.Style.Default;
        bChan.AttachVisualEffect(ref baseWithFx, new VisualEffect { Opacity = 0.5f, ScaleX = 1.2f, ScaleY = 1.2f });
        uint seedFxIdx = baseWithFx.VisualEffectIndex;
        Assert.True(seedFxIdx > 0u);

        // Partial VisualEffect override (opacity=1) preserves existing ScaleX=1.2f; full identity reset clears VisualEffectIndex to 0.
        Ravia.Style partialFx = bChan.BuildStyle(in baseWithFx, StyleOverride.Empty.WithOpacity(1f));
        Assert.True(partialFx.VisualEffectIndex > 0u);
        VisualEffect mergedFx = arena.ActiveVisualEffects[(int)partialFx.VisualEffectIndex - 1];
        Assert.Equal(1f, mergedFx.Opacity);
        Assert.Equal(1.2f, mergedFx.ScaleX);

        Ravia.Style clearedFx = bChan.BuildStyle(in baseWithFx, StyleOverride.Empty.WithOpacity(1f).WithScale(1f, 1f));
        Assert.Equal(0u, clearedFx.VisualEffectIndex);

        // ApplyStyleChannels merges into existing NodeExt (preserving CustomAspectRatio), applies Effects & LayoutPatch, and clears per-side borders on border-0.
        uint boxIdx = bChan.OpenBox(Ravia.Style.Default, stableKey: 99u);
        Assert.True(bChan.TryAttachCustomAspectRatio(boxIdx, 1.5f));
        StyleOverride channelPatch = StyleOverride.Empty
            .WithCursor(CursorStyle.Pointer)
            .WithBorderTop(3f)
            .WithBackdropBlur(8f);
        bChan.ApplyStyleChannels(boxIdx, in channelPatch);
        Assert.True(arena.NodeExtCount > 0u);
        Assert.Equal(1.5f, arena.ActiveNodeExts[0].CustomAspectRatio);
        Assert.Equal(CursorStyle.Pointer, arena.ActiveNodeExts[0].CursorStyle);
        Assert.True(arena.NodeEffectCount > 0u);
        Assert.Equal(3f, NodeLayoutExt.DecodePx16(arena.ActiveNodeLayoutExts[(int)boxIdx].BorderTopPx16));

        bChan.ApplyStyleChannels(boxIdx, StyleOverride.Empty.WithBorderWidth(0f));
        Assert.Equal(0f, NodeLayoutExt.DecodePx16(arena.ActiveNodeLayoutExts[(int)boxIdx].BorderTopPx16));
        bChan.CloseBox();
    }

    [Fact]
    public void MF2_Portable_PropertyOracleEffectIsolationAndPlacementVsOwnership()
    {
        // 1. Verify all 4 buttons in style-resolution.md oracle under Glass and Compact.
        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride px5 = M16FakeStyleProviders.PaddingX(20f);

        // Default: Cancel, Save (primary), Settings (px-5), Apply (editor + primary + px-5)
        StyleOverride defCancel = new ComponentStyleContext(M16FakeStyleProviders.Default, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride defSave = new ComponentStyleContext(M16FakeStyleProviders.Default, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride defSettings = new ComponentStyleContext(M16FakeStyleProviders.Default, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, in px5);
        StyleOverride defApply = new ComponentStyleContext(M16FakeStyleProviders.Default, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in editorScope).ResolveRoot(StyleOverride.None, in px5);

        Assert.Equal(16f, defCancel.Values.Padding.Left);
        Assert.Equal(8f, defCancel.Values.Padding.Top);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), defSave.Values.Background);
        Assert.Equal(20f, defSettings.Values.Padding.Left);
        Assert.Equal(8f, defSettings.Values.Padding.Top);
        Assert.Equal(20f, defApply.Values.Padding.Left);
        Assert.Equal(6f, defApply.Values.Padding.Top);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), defApply.Values.Background);

        // Glass: Cancel, Save (primary), Settings (px-5), Apply (editor + primary + px-5)
        StyleOverride glassCancel = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride glassSave = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride glassSettings = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, in px5);
        StyleOverride glassApply = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in editorScope).ResolveRoot(StyleOverride.None, in px5);

        Assert.Equal(16f, glassCancel.Values.Padding.Left);
        Assert.Equal(8f, glassCancel.Values.Padding.Top);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), glassCancel.Values.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), glassSave.Values.Background);
        Assert.Equal(20f, glassSettings.Values.Padding.Left);
        Assert.Equal(8f, glassSettings.Values.Padding.Top);
        Assert.Equal(20f, glassApply.Values.Padding.Left);
        Assert.Equal(4f, glassApply.Values.Padding.Top);
        Assert.Equal(96f, glassApply.Values.MinWidth.Value);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), glassApply.Values.Background);
        Assert.True((glassApply.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0);
        Assert.True((glassApply.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);

        // Hover bucket on Glass Button applies hover:bg-brand/80 even when combined with base .surface PublicClass (bucket > origin).
        StyleOverride glassHoverWithSurface = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Hover, StyleBreakpointBucket.None, in noneScope)
            .ResolveRoot(StyleOverride.None, StyleOverride.None, M16FakeStyleProviders.SurfaceClass);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), glassHoverWithSurface.Values.Background);

        // Multi-class span overload preserves bucket > origin ordering too.
        ReadOnlySpan<StyleClassId> multiClasses = [M16FakeStyleProviders.SurfaceClass];
        StyleOverride glassHoverMulti = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Hover, StyleBreakpointBucket.None, in noneScope)
            .ResolveRoot(StyleOverride.None, StyleOverride.None, multiClasses, out StyleImpact multiImpact);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), glassHoverMulti.Values.Background);
        Assert.True((multiImpact & StyleImpact.Paint) != 0);

        // Unstyled skips visual defaults & target rules while keeping local override.
        StyleOverride unstyled = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, isUnstyled: true, StyleConditionBucket.Base, StyleBreakpointBucket.None, in editorScope)
            .ResolveRoot(M16FakeStyleProviders.PaddingSymmetric(8f, 16f), in px5);
        Assert.Equal(20f, unstyled.Values.Padding.Left);
        Assert.True((unstyled.Mask & StyleOverrideMask.PaddingTop) == 0);
        Assert.True((unstyled.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) == 0);

        // Out-of-range cast breakpoint ((StyleBreakpointBucket)255) clamps cleanly to Xl without looping infinitely.
        StyleOverride maxBpResolved = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, (StyleBreakpointBucket)255, in noneScope)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        Assert.Equal(16f, maxBpResolved.Values.Padding.Left);

        // Lazy debug metadata returns source location when queried.
        var hoverKey = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Hover, StyleBreakpointBucket.None);
        Assert.True(M16FakeStyleProviders.Glass.TryGetDebugMetadata(in hoverKey, out StyleRuleDebugInfo dbgInfo));
        Assert.Equal("Styles/Glass.ravia.css", dbgInfo.SourceFile);

        // Compact: Cancel, Save (primary), Settings (px-5), Apply (editor + primary + px-5)
        StyleOverride compactCancel = new ComponentStyleContext(M16FakeStyleProviders.Compact, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride compactSave = new ComponentStyleContext(M16FakeStyleProviders.Compact, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride compactSettings = new ComponentStyleContext(M16FakeStyleProviders.Compact, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope).ResolveRoot(StyleOverride.None, in px5);
        StyleOverride compactApply = new ComponentStyleContext(M16FakeStyleProviders.Compact, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in editorScope).ResolveRoot(StyleOverride.None, in px5);

        Assert.Equal(8f, compactCancel.Values.Padding.Left);
        Assert.Equal(4f, compactCancel.Values.Padding.Top);
        Assert.Equal(120f, compactCancel.Values.Width.Value);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), compactSave.Values.Background);
        Assert.Equal(20f, compactSettings.Values.Padding.Left);
        Assert.Equal(4f, compactSettings.Values.Padding.Top);
        Assert.Equal(20f, compactApply.Values.Padding.Left);
        Assert.Equal(2f, compactApply.Values.Padding.Top);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), compactApply.Values.Background);
        Assert.True((compactApply.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) == 0);

        // 2. Effect clear isolation: backdrop-glass-none border-0 keeps shadow-inner until shadow-inner-none.
        StyleOverride clearGlassBorder = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
        StyleOverride cleared1 = StyleOverride.Merge(in glassCancel, in clearGlassBorder);
        Assert.Equal(0f, cleared1.Values.BorderWidth);
        Assert.True((cleared1.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) == 0);
        Assert.True((cleared1.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);

        StyleOverride cleared2 = StyleOverride.Merge(in cleared1, StyleOverride.Empty.ClearInnerShadow());
        Assert.True((cleared2.FxPatch.Mask & NodeFxPatchMask.InnerShadow) == 0);

        // 3. Public class .surface resolves across all 3 switchable providers.
        foreach (IStyleProvider provider in M16FakeStyleProviders.All)
        {
            Assert.True(provider.HasPublicClass(M16FakeStyleProviders.SurfaceClass));
            StyleOverride surface = new ComponentStyleContext(provider, M16FakeStyleProviders.BoxTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
                .ResolveRoot(StyleOverride.None, StyleOverride.None, M16FakeStyleProviders.SurfaceClass);
            Assert.True((surface.Mask & StyleOverrideMask.BorderWidth) != 0);
        }

        // 4. Placement vs callback ownership: outer-authored RenderFragment inside <StyleScope Name="editor">
        //    inherits editor visual scope while retaining outer root OwnerId.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new FragmentAuthorRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref b, rootId);

        Assert.Equal(rootId, root.ObservedFragmentOwner);
        Assert.Equal(1, root.ObservedFragmentScope.Count);
        Assert.Equal(M16FakeStyleProviders.EditorScope, root.ObservedFragmentScope[0]);
        Assert.Equal(20f, root.ObservedApplyResolved.Values.Padding.Left);
        Assert.Equal(4f, root.ObservedApplyResolved.Values.Padding.Top);

        // 5. Depth-8 overflow saturates cleanly & CaptureStyleScopeChain / PushStyleScopeChain round-trips.
        StyleScopeChain chain = StyleScopeChain.Empty;
        for (int i = 0; i < StyleScopeChain.MaxDepth + 2; i++)
        {
            chain = chain.Push(StyleScopeId.FromName($"scope-{i}"));
        }

        Assert.Equal(StyleScopeChain.MaxDepth, chain.Count);
        Assert.True(chain.Overflowed);

        FrameBuilder bScope = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        using (StyleScopeHandle h = bScope.PushStyleScopeChain(in chain))
        {
            StyleScopeChain captured = bScope.CaptureStyleScopeChain();
            Assert.Equal(chain, captured);
        }

        Assert.True(bScope.CaptureStyleScopeChain().IsEmpty);
    }

    [Fact]
    public void MF3_Portable_SixStepWindowExperimentAndInvalidationNoOp()
    {
        var appearance = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);

        var invA = new FakeStyleInvalidationTarget();
        var invB = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = appearance.CreateWindow(invA);
        using IWindowAppearanceHandle winB = appearance.CreateWindow(invB);

        // Step 1: Both open under Glass / Light (both inherited).
        Assert.Equal(M16FakeStyleProviders.GlassId, winA.Current.EffectiveSystemId);
        Assert.True(winA.Current.InheritsSystem);
        Assert.True(winA.Current.InheritsColorScheme);
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(0, invB.CallCount);

        // Unknown system ID fails without mutating.
        Assert.False(winA.SetDesignSystem(DesignSystemId.FromName("NonExistent")));
        Assert.Equal(M16FakeStyleProviders.GlassId, winA.Current.EffectiveSystemId);
        Assert.Equal(0, invA.CallCount);

        // Step 2: Pin B to Glass (equal to default -> flips InheritsSystem=false, 0 invalidations) and Dark (PaletteOnly on B only).
        Assert.True(winB.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.False(winB.Current.InheritsSystem);
        Assert.Equal(0, invB.CallCount);

        Assert.True(winB.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(1, invB.CallCount);
        Assert.Equal(StyleImpact.PaletteOnly, invB.LastImpact);
        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);

        // Step 3: App selects Compact -> remeasure A only; B stays Glass / Dark.
        Assert.True(appearance.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(1, invA.CallCount);
        Assert.True((invA.LastImpact & StyleImpact.Layout) != 0);
        Assert.Equal(M16FakeStyleProviders.CompactId, winA.Current.EffectiveSystemId);
        Assert.Equal(M16FakeStyleProviders.GlassId, winB.Current.EffectiveSystemId);
        Assert.Equal(1, invB.CallCount);

        // Step 4: Open C -> starts Compact / Light inheriting defaults.
        var invC = new FakeStyleInvalidationTarget();
        IWindowAppearanceHandle winC = appearance.CreateWindow(invC, deferNotifications: true);
        Assert.Equal(M16FakeStyleProviders.CompactId, winC.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, winC.Current.EffectiveColorScheme);
        Assert.Equal(0, invC.CallCount);

        // Step 5: Clear B's system override -> B adopts Compact while keeping Dark.
        Assert.True(winB.ClearDesignSystemOverride());
        Assert.True(winB.Current.InheritsSystem);
        Assert.Equal(M16FakeStyleProviders.CompactId, winB.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);
        Assert.Equal(2, invB.CallCount);

        // Step 6: Queue change on C then dispose C before flush -> 0 callbacks reach disposed C.
        appearance.SetOsColorScheme(SystemColorScheme.Dark);
        winC.Dispose();
        winC.FlushPendingNotifications();
        Assert.True(winC.IsDisposed);
        Assert.Equal(0, invC.CallCount);

        // ClearColorSchemeOverride & SetApplicationColorScheme round-trip.
        Assert.True(winB.ClearColorSchemeOverride());
        Assert.True(winB.Current.InheritsColorScheme);
        Assert.True(appearance.SetApplicationColorScheme(ColorScheme.Light));
        Assert.Equal(SystemColorScheme.Light, winA.Current.EffectiveColorScheme);
        Assert.Equal(SystemColorScheme.Light, winB.Current.EffectiveColorScheme);

        // Reentrant disposal during broadcast does not skip the next live window.
        IWindowAppearanceHandle? reentrantA = null;
        var reentrantTargetA = new ReentrantDisposingTarget(() => reentrantA?.Dispose());
        var targetAfterDispose = new FakeStyleInvalidationTarget();
        reentrantA = appearance.CreateWindow(reentrantTargetA);
        using IWindowAppearanceHandle winAfter = appearance.CreateWindow(targetAfterDispose);
        Assert.True(appearance.SetApplicationDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.True(reentrantA.IsDisposed);
        Assert.Equal(1, targetAfterDispose.CallCount);
        Assert.Equal(M16FakeStyleProviders.GlassId, winAfter.Current.EffectiveSystemId);

        // Nested reentrant broadcast inside InvalidateStyles does not clobber outer snapshot or throw.
        bool triggeredNested = false;
        var nestedTriggerTarget = new ReentrantDisposingTarget(() =>
        {
            if (!triggeredNested)
            {
                triggeredNested = true;
                _ = appearance.SetApplicationColorScheme(ColorScheme.Dark);
            }
        });
        var nestedPeerTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winNestedA = appearance.CreateWindow(nestedTriggerTarget);
        using IWindowAppearanceHandle winNestedB = appearance.CreateWindow(nestedPeerTarget);
        Assert.True(appearance.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.True(triggeredNested);
        Assert.Equal(1, nestedPeerTarget.CallCount); // coalesced atomically with both Default system & Dark scheme
        Assert.Equal(M16FakeStyleProviders.DefaultId, winNestedB.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winNestedB.Current.EffectiveColorScheme);
        Assert.True((nestedPeerTarget.AccumulatedImpact & (StyleImpact.Layout | StyleImpact.PaletteOnly)) == (StyleImpact.Layout | StyleImpact.PaletteOnly));

        // ComponentHost.InvalidateStyles(v, StyleImpact.None) is a strict no-op (0 dirty marks),
        // while AttachStyleProvider monotonically bumps StyleVersion and invalidates memoized child subtrees.
        var compHost = new ComponentHost();
        compHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        uint glassVersion = compHost.StyleVersion;
        var parentRoot = new MeterParentHost();
        ComponentId id = compHost.MountRoot(parentRoot);
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;
        FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in snap, compHost);
        compHost.RenderRoot(ref fb, id);
        Assert.False(compHost.HasDirtyComponents);
        Assert.Equal(120f, arena.ActiveNodes[1].Style.Width.Value); // Glass Meter width

        compHost.InvalidateStyles(42u, StyleImpact.None);
        Assert.False(compHost.HasDirtyComponents);
        Assert.Equal(glassVersion, compHost.StyleVersion);

        // Switching Glass (v1) -> Compact (v1) bumps StyleVersion monotonically & updates memoized child Meter to 100px.
        compHost.AttachStyleProvider(M16FakeStyleProviders.Compact);
        Assert.True(compHost.StyleVersion > glassVersion);
        FrameBuilder fbCompact = arena.BeginFrame(400f, 300f, 1f, in snap, compHost);
        compHost.RenderRoot(ref fbCompact, id);
        Assert.Equal(100f, arena.ActiveNodes[1].Style.Width.Value); // Compact Meter width (not stale memoized 120px)
    }

    private sealed class ReentrantDisposingTarget(Action onInvalidate) : IStyleInvalidationTarget
    {
        public void InvalidateStyles(uint version, StyleImpact impact) => onInvalidate();
    }

    private sealed class MeterParentHost : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Meter? child, out ComponentId childId))
            {
                child = new Meter { Value = 0.5f };
                childId = b.MountChild(b.OwnerId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void MF7_Portable_ZeroGcHotLookupAndScopeExceptionUnwind()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var throwRoot = new ThrowingScopeRoot { ShouldThrow = true };
        ComponentId throwId = host.MountRoot(throwRoot);
        InteractionSnapshot snap = default;

        // Scope unwinds cleanly on throw with zero leaked scope.
        FrameBuilder bThrow = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        bool threw = false;
        try
        {
            host.RenderRoot(ref bThrow, throwId);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        Assert.True(threw);
        Assert.True(bThrow.CaptureStyleScopeChain().IsEmpty);

        // Disposing a stale StyleScopeHandle or querying CaptureStyleScopeChain on a stale builder from frame N
        // after frame N+1 begins must NOT corrupt or leak across frames.
        FrameBuilder staleBuilder = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        StyleScopeHandle staleHandle = staleBuilder.PushStyleScope(M16FakeStyleProviders.EditorScope);
        FrameBuilder nextBuilder = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        using (StyleScopeHandle activeHandle = nextBuilder.PushStyleScope(StyleScopeId.FromName("next-frame")))
        {
            Assert.True(staleBuilder.CaptureStyleScopeChain().IsEmpty);
            staleHandle.Dispose();
            StyleScopeChain activeChain = nextBuilder.CaptureStyleScopeChain();
            Assert.Equal(1, activeChain.Count);
            Assert.Equal(StyleScopeId.FromName("next-frame"), activeChain[0]);
        }

        // Warm steady-state 0 B GC loop across NoStylesheet, Glass -> Compact, StyleScope push/pop, and InvalidateStyles.
        var appearance = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        var inv = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle win = appearance.CreateWindow(inv);
        StyleOverride px5 = M16FakeStyleProviders.PaddingX(20f);

        for (int w = 0; w < 8; w++)
        {
            RunHotStyleCycle(arena, host, win, in px5, ref snap);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunHotStyleCycle(arena, host, win, in px5, ref snap);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    private static void RunHotStyleCycle(
        FrameArena arena,
        ComponentHost host,
        IWindowAppearanceHandle win,
        in StyleOverride px5,
        ref InteractionSnapshot snap)
    {
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        using (StyleScopeHandle h = fb.PushStyleScope(M16FakeStyleProviders.EditorScope))
        {
            ComponentStyleContext ctx = fb.GetComponentStyle(
                M16FakeStyleProviders.ButtonTarget,
                variant: M16FakeStyleProviders.PrimaryVariant);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in px5);
            Ravia.Style st = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
            uint idx = fb.OpenButton(in st, componentId: 1u, stableKey: 1u);
            fb.ApplyStyleChannels(idx, in resolved);
            fb.CloseButton();
        }

        _ = win.Current;
        host.InvalidateStyles(1u, StyleImpact.None);
    }

    [Fact]
    public void M16Contracts_EdgeBranchesProvidersAppearanceAndChannels()
    {
        // 1. StyleIdentity: empty, 3-byte UTF-8, 4-byte surrogate pair, attributes, DesignSystemId.IsValid.
        Assert.Equal(0UL, StyleIdentityHash.Compute("target:".AsSpan(), ReadOnlySpan<char>.Empty));
        Assert.NotEqual(0UL, StyleIdentityHash.Compute("target:".AsSpan(), "日本語".AsSpan()));
        Assert.NotEqual(0UL, StyleIdentityHash.Compute("target:".AsSpan(), "🎨".AsSpan()));
        Assert.True(M16FakeStyleProviders.GlassId.IsValid);
        Assert.False(DesignSystemId.None.IsValid);
        var targetAttr = new RaviaStyleTargetAttribute("Meter");
        var partAttr = new RaviaStylePartAttribute("fill");
        Assert.Equal("Meter", targetAttr.TargetName);
        Assert.Equal("fill", partAttr.PartName);

        // 2. StyleScopeChain value equality, hash code, operators, out-of-range indexer, and None push no-op.
        StyleScopeChain c1 = StyleScopeChain.Empty.Push(StyleScopeId.None);
        Assert.True(c1.IsEmpty);
        StyleScopeChain c2 = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleScopeChain c3 = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        Assert.True(c2 == c3);
        Assert.False(c2 != c3);
        Assert.True(c2.Equals((object)c3));
        Assert.False(c2.Equals((object?)null));
        Assert.False(c2.Equals(c1));
        Assert.Equal(c2.GetHashCode(), c3.GetHashCode());
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = c2[1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = c2[-1]);

        // 3. M16FakeStyleProviders: cover all targets (Text, Panel, Toolbar, Slider/thumb, Acme/Button, Acme/Meter),
        //    PaddingY, and TryGetDebugMetadata + default IStyleProvider interface members across Default, Glass, Compact.
        StyleOverride py3 = M16FakeStyleProviders.PaddingY(12f);
        Assert.Equal(12f, py3.Values.Padding.Top);
        Assert.Equal(0f, py3.Values.Padding.Left);

        StyleScopeChain emptyScopes = StyleScopeChain.Empty;
        StyleScopeChain edScopes = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        foreach (IStyleProvider p in M16FakeStyleProviders.All)
        {
            Assert.False(string.IsNullOrEmpty(p.Name));
            Assert.Equal(1u, p.Version);
            Assert.Null(p.LightPaletteOverride);
            Assert.Null(p.DarkPaletteOverride);
            Assert.True(p.HasTarget(M16FakeStyleProviders.TextTarget));

            _ = new ComponentStyleContext(p, M16FakeStyleProviders.TextTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.PanelTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.ToolbarTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.AcmeButtonTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in emptyScopes)
                .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None);
            _ = new ComponentStyleContext(p, M16FakeStyleProviders.SliderTarget, default, false, StyleConditionBucket.Hover, StyleBreakpointBucket.Md, in edScopes)
                .ResolvePart(M16FakeStyleProviders.SliderThumbPart, StyleOverride.None, in py3, out _);

            // Multi-class with breakpoint + hover + local override.
            ReadOnlySpan<StyleClassId> classes = [M16FakeStyleProviders.SurfaceClass];
            ComponentStyleContext fullCtx = new(p, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, false, StyleConditionBucket.Hover, StyleBreakpointBucket.Md, in edScopes);
            Assert.True(fullCtx.HasProvider);
            Assert.Equal(1u, fullCtx.ProviderVersion);
            Assert.Equal(p.Id, fullCtx.SystemId);
            _ = fullCtx.ResolveRoot(StyleOverride.None, in py3, classes, out _);

            var kBase = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None);
            var kEditor = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, StylePartId.None, M16FakeStyleProviders.EditorScope, StyleVariantId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None);
            var kPrimary = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, M16FakeStyleProviders.PrimaryVariant, StyleConditionBucket.Base, StyleBreakpointBucket.None);
            var kMiss = new StyleRuleLookupKey(M16FakeStyleProviders.BoxTarget, StylePartId.None, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Disabled, StyleBreakpointBucket.Xl);
            _ = p.TryGetDebugMetadata(in kBase, out StyleRuleDebugInfo baseDbg);
            _ = p.TryGetDebugMetadata(in kEditor, out _);
            _ = p.TryGetDebugMetadata(in kPrimary, out _);
            Assert.False(p.TryGetDebugMetadata(in kMiss, out _));
            if (p.Id == M16FakeStyleProviders.DefaultId)
            {
                Assert.Equal(StyleOrigin.GlobalBase, baseDbg.Origin);
                Assert.Equal(2, baseDbg.Line);
                Assert.Equal(1, baseDbg.Column);
                Assert.Equal("Button", baseDbg.SelectorText);
            }
        }

        // 4. FakeAppearanceHostService & FakeStyleInvalidationTarget edge branches.
        Assert.Throws<ArgumentException>(() => new FakeAppearanceHostService(M16FakeStyleProviders.GlassId, ColorScheme.System, SystemColorScheme.Light, Array.Empty<IStyleProvider>()));
        Assert.Throws<ArgumentException>(() => new FakeAppearanceHostService(DesignSystemId.FromName("Unknown"), ColorScheme.System, SystemColorScheme.Light, M16FakeStyleProviders.All));

        var svc = new FakeAppearanceHostService(M16FakeStyleProviders.GlassId, ColorScheme.System, SystemColorScheme.Light, M16FakeStyleProviders.All);
        Assert.Equal(M16FakeStyleProviders.GlassId, svc.ApplicationSystemId);
        Assert.Equal(ColorScheme.System, svc.ApplicationColorScheme);
        Assert.Equal(SystemColorScheme.Light, svc.OsColorScheme);
        Assert.Equal(1u, svc.StyleVersion);

        // Zero-window broadcast, no-op identical calls, unknown system call.
        Assert.False(svc.SetApplicationDesignSystem(DesignSystemId.FromName("Missing")));
        Assert.True(svc.SetApplicationDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.True(svc.SetApplicationColorScheme(ColorScheme.System));
        svc.SetOsColorScheme(SystemColorScheme.Light);
        Assert.True(svc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));

        // Grow scratch buffer (>4 windows) + deferred flush + FakeStyleInvalidationTarget Reset/AccumulatedImpact/LastVersion + disposed window guards.
        var targets = new FakeStyleInvalidationTarget[6];
        var handles = new IWindowAppearanceHandle[6];
        for (int i = 0; i < handles.Length; i++)
        {
            targets[i] = new FakeStyleInvalidationTarget();
            handles[i] = svc.CreateWindow(targets[i], deferNotifications: i == 5);
        }

        Assert.True(svc.SetApplicationDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(1, targets[0].CallCount);
        Assert.True(targets[0].LastVersion > 1u);
        Assert.True((targets[0].AccumulatedImpact & StyleImpact.Layout) != 0);
        targets[0].InvalidateStyles(99u, StyleImpact.None);
        Assert.Equal(1, targets[0].CallCount);
        targets[0].Reset();
        Assert.Equal(0, targets[0].CallCount);

        // Deferred window coalesces and delivers on FlushPendingNotifications.
        Assert.Equal(0, targets[5].CallCount);
        handles[5].FlushPendingNotifications();
        Assert.Equal(1, targets[5].CallCount);

        // Disposed window ignores further mutations and double-dispose cleanly.
        handles[0].Dispose();
        handles[0].Dispose();
        Assert.False(handles[0].SetDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.False(handles[0].ClearDesignSystemOverride());
        Assert.False(handles[0].SetColorScheme(ColorScheme.Dark));
        Assert.False(handles[0].ClearColorSchemeOverride());
        for (int i = 1; i < handles.Length; i++)
        {
            handles[i].Dispose();
        }

        // 5. FrameBuilderState.Styles edge branches (None scope, depth-8 overflow via PushStyleScope, Gradient set & clear, NoneIndex no-op),
        //    StyleScope with ScopeId param, ComponentHost.Styles same-provider no-op & LastStyleImpact, and Acme.Controls.Button click callback.
        using var arena = new FrameArena();
        var compHost = new ComponentHost();
        compHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        uint verAfterGlass = compHost.StyleVersion;
        compHost.AttachStyleProvider(M16FakeStyleProviders.Glass); // same-ref no-op
        Assert.Equal(verAfterGlass, compHost.StyleVersion);
        compHost.InvalidateStyles(0u, StyleImpact.Paint);
        Assert.Equal(StyleImpact.Paint, compHost.LastStyleImpact);

        bool[] clicked = [false];
        var btn = new Button { Label = "Go", OnClick = new RaviaCallback(clicked, static o => ((bool[])o)[0] = true) };
        ComponentId btnId = compHost.MountRoot(btn);
        var clickEvt = new UiEvent(UiEventKind.Click, stableKey: 1u);
        compHost.DispatchEvent(btnId, ElementNode.SimpleEventSlot, in clickEvt);
        Assert.True(clicked[0]);

        InteractionSnapshot snap = default;
        FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in snap, compHost);
        using (StyleScopeHandle noneScope = fb.PushStyleScope(StyleScopeId.None))
        {
            Assert.True(fb.CaptureStyleScopeChain().IsEmpty);
        }

        // Push 9 scopes directly via PushStyleScope to exercise depth-8 overflow branch on FrameBuilderState.
        StyleScopeHandle h1 = fb.PushStyleScope(StyleScopeId.FromName("s1"));
        StyleScopeHandle h2 = fb.PushStyleScope(StyleScopeId.FromName("s2"));
        StyleScopeHandle h3 = fb.PushStyleScope(StyleScopeId.FromName("s3"));
        StyleScopeHandle h4 = fb.PushStyleScope(StyleScopeId.FromName("s4"));
        StyleScopeHandle h5 = fb.PushStyleScope(StyleScopeId.FromName("s5"));
        StyleScopeHandle h6 = fb.PushStyleScope(StyleScopeId.FromName("s6"));
        StyleScopeHandle h7 = fb.PushStyleScope(StyleScopeId.FromName("s7"));
        StyleScopeHandle h8 = fb.PushStyleScope(StyleScopeId.FromName("s8"));
        StyleScopeHandle h9 = fb.PushStyleScope(StyleScopeId.FromName("s9"));
        Assert.True(fb.CaptureStyleScopeChain().Overflowed);
        h9.Dispose();
        h8.Dispose();
        h7.Dispose();
        h6.Dispose();
        h5.Dispose();
        h4.Dispose();
        h3.Dispose();
        h2.Dispose();
        h1.Dispose();

        // ApplyStyleChannels: NoneIndex no-op + Gradient set & GradientCleared.
        fb.ApplyStyleChannels(ElementNode.NoneIndex, StyleOverride.Empty);
        uint gradBox = fb.OpenBox(Ravia.Style.Default, stableKey: 55u);
        GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromTheme(ThemeColorId.Surface));
        fb.ApplyStyleChannels(gradBox, StyleOverride.Empty.WithGradient(in grad));
        Assert.True(arena.GradientCount > 0u);
        fb.ApplyStyleChannels(gradBox, StyleOverride.Empty.WithoutGradient());
        fb.CloseBox();

        // StyleScope with explicit ScopeId parameter + empty Name no-op.
        var idScopeHost = new ComponentHost();
        var explicitScope = new StyleScope { ScopeId = M16FakeStyleProviders.EditorScope };
        ComponentId scId = idScopeHost.MountRoot(explicitScope);
        FrameBuilder fbSc = arena.BeginFrame(400f, 300f, 1f, in snap, idScopeHost);
        idScopeHost.RenderRoot(ref fbSc, scId);
        Assert.Equal(0u, fbSc.NodeCount);
    }

    private sealed class SimultaneousStateProvider : IStyleProvider
    {
        public static readonly ColorToken HoverBg = ColorToken.FromHexRgba(0x112233FFu);
        public static readonly ColorToken FocusBorder = ColorToken.FromHexRgba(0x445566FFu);
        public static readonly ColorToken MdBg = ColorToken.FromHexRgba(0x778899FFu);

        public DesignSystemId Id => DesignSystemId.FromName("SimState");
        public string Name => "SimState";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => target == M16FakeStyleProviders.ButtonTarget || target == M16FakeStyleProviders.AcmeButtonTarget;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Breakpoint == StyleBreakpointBucket.Md && key.State == StyleConditionBucket.Base)
            {
                StyleOverride mdPatch = StyleOverride.Empty.WithBackground(MdBg);
                target = StyleOverride.Merge(in target, in mdPatch);
                impact |= StyleImpact.Paint;
                return true;
            }

            if (key.Breakpoint != StyleBreakpointBucket.None)
            {
                return false;
            }

            if (key.State == StyleConditionBucket.Hover)
            {
                StyleOverride p = StyleOverride.Empty.WithBackground(HoverBg);
                target = StyleOverride.Merge(in target, in p);
                impact |= StyleImpact.Paint;
                return true;
            }

            if (key.State == StyleConditionBucket.Focus)
            {
                StyleOverride p = StyleOverride.Empty.WithBorderColor(FocusBorder);
                target = StyleOverride.Merge(in target, in p);
                impact |= StyleImpact.Paint;
                return true;
            }

            if (key.State == StyleConditionBucket.Active)
            {
                StyleOverride p = StyleOverride.Empty.WithOpacity(0.75f).WithBorderWidth(3f);
                target = StyleOverride.Merge(in target, in p);
                impact |= StyleImpact.Paint | StyleImpact.Layout;
                return true;
            }

            return false;
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private readonly struct LocalConditionalBuckets(
        StyleOverride basePatch,
        StyleOverride hoverPatch = default,
        StyleOverride mdPatch = default) : ILocalStyleBuckets
    {
        private readonly StyleOverride _base = basePatch;
        private readonly StyleOverride _hover = hoverPatch;
        private readonly StyleOverride _md = mdPatch;

        public void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target)
        {
            if (breakpoint == StyleBreakpointBucket.None && condition == StyleConditionBucket.Base && _base.Mask != StyleOverrideMask.None)
            {
                target = StyleOverride.Merge(in target, in _base);
            }
            else if (breakpoint == StyleBreakpointBucket.None && condition == StyleConditionBucket.Hover && _hover.Mask != StyleOverrideMask.None)
            {
                target = StyleOverride.Merge(in target, in _hover);
            }
            else if (breakpoint == StyleBreakpointBucket.Md && condition == StyleConditionBucket.Base && _md.Mask != StyleOverrideMask.None)
            {
                target = StyleOverride.Merge(in target, in _md);
            }
        }
    }

    private sealed class ThrowingStyleTargetChild : RaviaComponent
    {
        public override StyleTargetId StyleTarget => throw new InvalidOperationException("Boom in StyleTarget getter.");

        public override void Render(scoped ref FrameBuilder b)
        {
        }
    }

    private sealed class CatchingParentOfThrowingTarget : RaviaComponent
    {
        public static readonly StyleTargetId ParentTargetId = StyleTargetId.ForQualified("Test/CatchingParent");
        public override StyleTargetId StyleTarget => ParentTargetId;

        public bool CaughtException { get; private set; }
        public ComponentId OwnerAfterCatch { get; private set; }
        public StyleTargetId TargetAfterCatch { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out ThrowingStyleTargetChild? child, out ComponentId childId))
            {
                child = new ThrowingStyleTargetChild();
                childId = b.MountChild(b.OwnerId, 1u, 1u, child);
            }

            try
            {
                b.RenderChild(child, childId, paramsChanged: false);
            }
            catch (InvalidOperationException)
            {
                CaughtException = true;
            }

            OwnerAfterCatch = b.OwnerId;
            TargetAfterCatch = b.CurrentStyleTarget;
            _ = b.OpenBox(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            b.CloseBox();
        }
    }

    [Fact]
    public void ReviewFixes_ConditionPrecedenceSimultaneousStatesReentrancyAndScopeHandles()
    {
        StyleScopeChain noneScope = StyleScopeChain.Empty;
        ColorToken localRed = ColorToken.FromHexRgba(0xDC2626FFu);
        ColorToken localGreen = ColorToken.FromHexRgba(0x16A34AFFu);
        ColorToken localBlue = ColorToken.FromHexRgba(0x2563EBFFu);
        StyleOverride localRedBase = StyleOverride.Empty.WithBackground(localRed);

        // 1. [P1] Global hover overrides local base (ResolveRoot single, multi-class, and ResolvePart).
        var hoverCtx = new ComponentStyleContext(
            M16FakeStyleProviders.Glass,
            M16FakeStyleProviders.ButtonTarget,
            default,
            false,
            StyleConditionFlags.Hover,
            StyleBreakpointBucket.None,
            in noneScope);
        StyleOverride hoveredOverLocalBase = hoverCtx.ResolveRoot(StyleOverride.None, in localRedBase);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), hoveredOverLocalBase.Values.Background);

        ReadOnlySpan<StyleClassId> surfaceSpan = [M16FakeStyleProviders.SurfaceClass];
        StyleOverride hoveredMultiOverLocalBase = hoverCtx.ResolveRoot(StyleOverride.None, in localRedBase, surfaceSpan, out _);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), hoveredMultiOverLocalBase.Values.Background);

        // Matching local hover beats global hover, and matching local md beats global md (0 B GC struct buckets).
        var simProvider = new SimultaneousStateProvider();
        var simHoverCtx = new ComponentStyleContext(simProvider, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, in noneScope);
        var localHoverBuckets = new LocalConditionalBuckets(localRedBase, hoverPatch: StyleOverride.Empty.WithBackground(localGreen));
        StyleOverride localHoverWins = simHoverCtx.ResolveRoot(StyleOverride.None, ref localHoverBuckets, StyleClassId.None, out _);
        Assert.Equal(localGreen, localHoverWins.Values.Background);

        // Global md beats local base, while local md beats global md.
        var simMdCtx = new ComponentStyleContext(simProvider, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionFlags.None, StyleBreakpointBucket.Md, in noneScope);
        StyleOverride globalMdBeatsLocalBase = simMdCtx.ResolveRoot(StyleOverride.None, in localRedBase);
        Assert.Equal(SimultaneousStateProvider.MdBg, globalMdBeatsLocalBase.Values.Background);
        var localMdBuckets = new LocalConditionalBuckets(localRedBase, mdPatch: StyleOverride.Empty.WithBackground(localBlue));
        StyleOverride localMdWins = simMdCtx.ResolveRoot(StyleOverride.None, ref localMdBuckets, StyleClassId.None, out _);
        Assert.Equal(localBlue, localMdWins.Values.Background);

        // ResolvePart also respects condition precedence over local base.
        var partHoverCtx = new ComponentStyleContext(simProvider, M16FakeStyleProviders.ButtonTarget, default, false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, in noneScope);
        StyleOverride partHoverWins = partHoverCtx.ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, in localRedBase);
        Assert.Equal(SimultaneousStateProvider.HoverBg, partHoverWins.Values.Background);

        // 2. [P2 #3] Simultaneous Hover | Focus | Active combines all 3 non-conflicting properties in LVHFA order.
        StyleConditionFlags allThree = StyleConditionFlags.Hover | StyleConditionFlags.Focus | StyleConditionFlags.Active;
        var simAllCtx = new ComponentStyleContext(simProvider, M16FakeStyleProviders.ButtonTarget, default, false, allThree, StyleBreakpointBucket.None, in noneScope);
        StyleOverride combined = simAllCtx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Assert.Equal(SimultaneousStateProvider.HoverBg, combined.Values.Background);
        Assert.Equal(SimultaneousStateProvider.FocusBorder, combined.Values.BorderColor);
        Assert.Equal(3f, combined.Values.BorderWidth);
        Assert.Equal(0.75f, combined.VisualEffect.Opacity);

        // Acme.Controls.Button forwards simultaneous Hover + Focus + Active from InteractionSnapshot.
        using var arena = new FrameArena();
        var simHost = new ComponentHost();
        simHost.AttachStyleProvider(simProvider);
        ComponentId acmeBtnId = simHost.MountRoot(new Button { Label = "Combo" });
        InteractionSnapshot comboSnap = new(
            hoveredComponentId: acmeBtnId.Value,
            hoveredStableKey: 1u,
            pressedComponentId: acmeBtnId.Value,
            pressedStableKey: 1u,
            focusedComponentId: acmeBtnId.Value,
            focusedStableKey: 1u);
        FrameBuilder comboFb = arena.BeginFrame(400f, 200f, 1f, in comboSnap, simHost);
        simHost.RenderRoot(ref comboFb, acmeBtnId);
        Assert.Equal(SimultaneousStateProvider.HoverBg, arena.ActiveNodes[0].Style.Background);
        Assert.Equal(SimultaneousStateProvider.FocusBorder, arena.ActiveNodes[0].Style.BorderColor);
        Assert.Equal(3f, arena.ActiveNodes[0].Style.BorderWidth);
        Assert.True(arena.ActiveNodes[0].Style.VisualEffectIndex > 0u);
        Assert.Equal(0.75f, arena.ActiveVisualEffects[(int)arena.ActiveNodes[0].Style.VisualEffectIndex - 1].Opacity);

        // 3. [P2 #2] Same-axis AND cross-axis reentrant appearance broadcasts converge to latest state with monotonic versions.
        var reentrantSvc = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        bool triggeredSameAxis = false;
        var peerSameAxis = new FakeStyleInvalidationTarget();
        var sameAxisTarget = new ReentrantDisposingTarget(() =>
        {
            if (!triggeredSameAxis)
            {
                triggeredSameAxis = true;
                // Respond to Glass -> Compact by switching to Default!
                _ = reentrantSvc.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId);
            }
        });
        using IWindowAppearanceHandle winSameA = reentrantSvc.CreateWindow(sameAxisTarget);
        using IWindowAppearanceHandle winSameB = reentrantSvc.CreateWindow(peerSameAxis);
        Assert.True(reentrantSvc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(M16FakeStyleProviders.DefaultId, reentrantSvc.ApplicationSystemId);
        Assert.Equal(M16FakeStyleProviders.DefaultId, winSameA.Current.EffectiveSystemId);
        Assert.Equal(M16FakeStyleProviders.DefaultId, winSameB.Current.EffectiveSystemId); // NOT reverted to stale Compact!
        Assert.Equal(reentrantSvc.StyleVersion, winSameB.Current.StyleVersion);

        // Cross-axis reentrancy (system switch triggers scheme change) keeps versions monotonic even for deferred windows.
        bool triggeredCrossAxis = false;
        var deferredPeer = new FakeStyleInvalidationTarget();
        var crossAxisTarget = new ReentrantDisposingTarget(() =>
        {
            if (!triggeredCrossAxis)
            {
                triggeredCrossAxis = true;
                _ = reentrantSvc.SetApplicationColorScheme(ColorScheme.Dark);
            }
        });
        using IWindowAppearanceHandle winCrossA = reentrantSvc.CreateWindow(crossAxisTarget);
        using IWindowAppearanceHandle winCrossDeferred = reentrantSvc.CreateWindow(deferredPeer, deferNotifications: true);
        uint verBeforeCross = winCrossDeferred.Current.StyleVersion;
        Assert.True(reentrantSvc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(M16FakeStyleProviders.CompactId, winCrossA.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winCrossA.Current.EffectiveColorScheme);
        Assert.Equal(M16FakeStyleProviders.CompactId, winCrossDeferred.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winCrossDeferred.Current.EffectiveColorScheme);
        Assert.True(winCrossDeferred.Current.StyleVersion > verBeforeCross);
        winCrossDeferred.FlushPendingNotifications();
        Assert.Equal(1, deferredPeer.CallCount);
        Assert.Equal(winCrossDeferred.Current.StyleVersion, deferredPeer.LastVersion);

        // [P2 #1 R2] Outer weak PaletteOnly switch + reentrant strong Layout switch to Compact must deliver Layout impact to Window B!
        var impactSvc = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        bool triggeredUpgrade = false;
        var impactPeerB = new FakeStyleInvalidationTarget();
        var impactTargetA = new ReentrantDisposingTarget(() =>
        {
            if (!triggeredUpgrade)
            {
                triggeredUpgrade = true;
                _ = impactSvc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            }
        });
        using IWindowAppearanceHandle winImpA = impactSvc.CreateWindow(impactTargetA);
        using IWindowAppearanceHandle winImpB = impactSvc.CreateWindow(impactPeerB);
        Assert.True(impactSvc.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId, StyleImpact.PaletteOnly));
        Assert.Equal(M16FakeStyleProviders.CompactId, winImpB.Current.EffectiveSystemId);
        Assert.True((impactPeerB.AccumulatedImpact & StyleImpact.Layout) != 0, "Window B must receive the stronger Layout impact from the nested Compact switch.");

        // [P3 #6 R2] Non-converging reentrant broadcast (>32 passes) fails explicitly instead of silently dropping updates, and recovers cleanly.
        var oscSvc = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        int oscSteps = 0;
        var oscTarget = new ReentrantDisposingTarget(() =>
        {
            oscSteps++;
            if (oscSteps <= 35)
            {
                DesignSystemId nextSys = (oscSteps & 1) == 0 ? M16FakeStyleProviders.GlassId : M16FakeStyleProviders.CompactId;
                _ = oscSvc.SetApplicationDesignSystem(nextSys);
            }
        });
        using IWindowAppearanceHandle oscWin = oscSvc.CreateWindow(oscTarget);
        var oscPeer = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle oscPeerWin = oscSvc.CreateWindow(oscPeer);
        Assert.Throws<InvalidOperationException>(() => oscSvc.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId));
        oscSteps = 100; // stop oscillating
        // Retrying with the CURRENT application system (same value!) must still resync surviving windows via _needsResync!
        DesignSystemId stuckAppSystem = oscSvc.ApplicationSystemId;
        Assert.True(oscSvc.SetApplicationDesignSystem(stuckAppSystem));
        Assert.Equal(stuckAppSystem, oscWin.Current.EffectiveSystemId);
        Assert.Equal(stuckAppSystem, oscPeerWin.Current.EffectiveSystemId);

        // [P3 #1 R4] Exception thrown by a window's InvalidateStyles keeps _needsResync set so retrying the
        // same application system resynchronizes surviving subsequent windows.
        var throwSvc = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        bool shouldThrowOnNotify = true;
        var throwingFirst = new ReentrantDisposingTarget(() =>
        {
            if (shouldThrowOnNotify)
            {
                throw new InvalidOperationException("Simulated target failure.");
            }
        });
        var survivingSecond = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle throwWin1 = throwSvc.CreateWindow(throwingFirst);
        using IWindowAppearanceHandle throwWin2 = throwSvc.CreateWindow(survivingSecond);
        Assert.Throws<InvalidOperationException>(() => throwSvc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(M16FakeStyleProviders.GlassId, throwWin2.Current.EffectiveSystemId);
        shouldThrowOnNotify = false;
        Assert.True(throwSvc.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(M16FakeStyleProviders.CompactId, throwWin2.Current.EffectiveSystemId);
        Assert.Equal(1, survivingSecond.CallCount);

        // [P3 R5] Redundant same-value reentrant call during a healthy PaletteOnly broadcast remains a no-op
        // (does not bump StyleVersion or upgrade subsequent windows' impact to Layout).
        var noopSvc = new FakeAppearanceHostService(
            M16FakeStyleProviders.GlassId,
            ColorScheme.System,
            SystemColorScheme.Light,
            M16FakeStyleProviders.All);
        var noopPeerB = new FakeStyleInvalidationTarget();
        var noopCallerA = new ReentrantDisposingTarget(() =>
        {
            // Reapply the already-current system with default Layout|Metrics|Paint impact -> must be a no-op!
            _ = noopSvc.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId);
        });
        using IWindowAppearanceHandle noopWinA = noopSvc.CreateWindow(noopCallerA);
        using IWindowAppearanceHandle noopWinB = noopSvc.CreateWindow(noopPeerB);
        uint verBeforeNoop = noopSvc.StyleVersion;
        Assert.True(noopSvc.SetApplicationDesignSystem(M16FakeStyleProviders.DefaultId, StyleImpact.PaletteOnly));
        Assert.Equal(verBeforeNoop + 1u, noopSvc.StyleVersion); // only 1 version bump, not 2
        Assert.Equal(StyleImpact.PaletteOnly, noopPeerB.AccumulatedImpact); // NOT upgraded to Layout!

        // 4. [P2 #4] Throwing component.StyleTarget getter does not leak RenderOwned owner or StyleTarget.
        var throwTargetHost = new ComponentHost();
        var catchingParent = new CatchingParentOfThrowingTarget();
        ComponentId parentId = throwTargetHost.MountRoot(catchingParent);
        InteractionSnapshot emptySnap = default;
        FrameBuilder throwTargetFb = arena.BeginFrame(400f, 300f, 1f, in emptySnap, throwTargetHost);
        throwTargetHost.RenderRoot(ref throwTargetFb, parentId);
        Assert.True(catchingParent.CaughtException);
        Assert.Equal(parentId, catchingParent.OwnerAfterCatch);
        Assert.Equal(CatchingParentOfThrowingTarget.ParentTargetId, catchingParent.TargetAfterCatch);

        // 5. [P2 #5] Copied StyleScopeHandle & reassigned FrameBuilder local variable cannot corrupt active scopes.
        FrameBuilder reusedVar = arena.BeginFrame(400f, 300f, 1f, in emptySnap, simHost);
        StyleScopeHandle outer = reusedVar.PushStyleScope(M16FakeStyleProviders.EditorScope);
        StyleScopeHandle outerCopy = outer; // struct copy
        StyleScopeId innerId = StyleScopeId.FromName("inner");
        StyleScopeHandle inner = reusedVar.PushStyleScope(innerId);
        // Disposing outerCopy while inner is active must be ignored and NOT wipe inner!
        outerCopy.Dispose();
        StyleScopeChain stillNested = reusedVar.CaptureStyleScopeChain();
        Assert.Equal(2, stillNested.Count);
        Assert.Equal(innerId, stillNested[1]);
        inner.Dispose();
        Assert.Equal(1, reusedVar.CaptureStyleScopeChain().Count);
        outer.Dispose();
        Assert.True(reusedVar.CaptureStyleScopeChain().IsEmpty);

        // Reassign the EXACT SAME FrameBuilder variable for frame N+1 before disposing frame N's handle.
        StyleScopeHandle frameNHandle = reusedVar.PushStyleScope(M16FakeStyleProviders.EditorScope);
        reusedVar = arena.BeginFrame(400f, 300f, 1f, in emptySnap, simHost);
        StyleScopeId frameNPlus1Scope = StyleScopeId.FromName("frame-next");
        using (StyleScopeHandle frameNPlus1Handle = reusedVar.PushStyleScope(frameNPlus1Scope))
        {
            frameNHandle.Dispose(); // Must NOT corrupt frame N+1 even though ref _state points to same local!
            StyleScopeChain chainNext = reusedVar.CaptureStyleScopeChain();
            Assert.Equal(1, chainNext.Count);
            Assert.Equal(frameNPlus1Scope, chainNext[0]);
        }

        // 6. [P3 #12] TryGetDebugMetadata returns true ONLY for keys accepted by TryApplyRule.
        StyleRuleLookupKey[] nonMatchingKeys =
        [
            new(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Hover, StyleBreakpointBucket.Md),
            new(M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.MeterFillPart, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Hover, StyleBreakpointBucket.None),
            new(M16FakeStyleProviders.ButtonTarget, StylePartId.None, M16FakeStyleProviders.EditorScope, StyleVariantId.None, StyleConditionBucket.Hover, StyleBreakpointBucket.None),
            new(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, M16FakeStyleProviders.PrimaryVariant, StyleConditionBucket.Hover, StyleBreakpointBucket.None),
            new(M16FakeStyleProviders.ButtonTarget, StylePartId.None, M16FakeStyleProviders.EditorScope, M16FakeStyleProviders.PrimaryVariant, StyleConditionBucket.Base, StyleBreakpointBucket.None),
            new(M16FakeStyleProviders.ButtonTarget, StylePartId.None, StyleScopeId.None, StyleVariantId.None, StyleConditionBucket.Base, StyleBreakpointBucket.Sm),
        ];
        foreach (IStyleProvider provider in M16FakeStyleProviders.All)
        {
            foreach (StyleRuleLookupKey key in nonMatchingKeys)
            {
                StyleOverride scratch = StyleOverride.None;
                StyleImpact imp = StyleImpact.None;
                bool applied = provider.TryApplyRule(in key, ref scratch, ref imp);
                bool hasMeta = provider.TryGetDebugMetadata(in key, out _);
                Assert.False(applied);
                Assert.False(hasMeta, $"Provider '{provider.Name}' returned debug metadata for non-matching key {key}.");
            }
        }
    }
}
