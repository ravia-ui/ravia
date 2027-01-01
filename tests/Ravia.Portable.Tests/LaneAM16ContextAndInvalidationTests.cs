using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> blocking must-fail tests (<c>A9b-MF1</c>–<c>A9b-MF6</c>, portable <c>A9b-MF8</c>)
/// verifying <c>M16a.2</c> style context wiring, scope checkpoints, fragment placement vs ownership,
/// deferred overlay isolation, selective invalidation, and <c>0 B</c> steady-state GC strictly over public APIs.
/// </summary>
public sealed class LaneAM16ContextAndInvalidationTests
{
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleScopeId PortalScope = StyleScopeId.FromName("portal");
    private static readonly StyleScopeId AltScope = StyleScopeId.FromName("alt");
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;
    private static readonly StyleOverride LocalPx5 = StyleOverride.Empty.WithPaddingX(20f);

    private sealed class StyledPrimitivesOracleRoot : RaviaComponent
    {
        public bool UseLocalPx5 { get; set; }
        public StyleVariantId Variant { get; set; }
        public bool Unstyled { get; set; }
        public bool WrapInEditor { get; set; }
        public uint ButtonNodeIndex { get; private set; }
        public uint LabelNodeIndex { get; private set; }
        public uint StyledTextNodeIndex { get; private set; }
        public uint StyledBoxNodeIndex { get; private set; }
        public uint StyledRowNodeIndex { get; private set; }
        public uint StyledColNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style rootCol = Ravia.Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenCol(in rootCol, componentId: b.OwnerId.Value, stableKey: 1u);

            using (StyleScopeHandle scope = WrapInEditor ? b.PushStyleScope(EditorScope) : default)
            {
                if (UseLocalPx5 || Unstyled)
                {
                    StyleOverride local = UseLocalPx5 ? LocalPx5 : StyleOverride.None;
                    ButtonNodeIndex = b.Button("Apply"u8, key: 10u, in local, variant: Variant, unstyled: Unstyled);
                }
                else if (Variant.IsValid)
                {
                    ButtonNodeIndex = b.Button("Save"u8, key: 10u, variant: Variant);
                }
                else
                {
                    ButtonNodeIndex = b.Button("Cancel"u8, key: 10u);
                }

                LabelNodeIndex = ButtonNodeIndex != ElementNode.NoneIndex ? ButtonNodeIndex + 1u : ElementNode.NoneIndex;
                StyledTextNodeIndex = b.StyledText("Body"u8, stableKey: 20u);
                StyledBoxNodeIndex = b.StyledBox(Ravia.Style.Default, StyleOverride.None, StyleOverride.Empty.WithPaddingX(10f), componentId: b.OwnerId.Value, stableKey: 21u, publicClass: SurfaceClass);
                StyledRowNodeIndex = b.OpenStyledRow(Ravia.Style.Default, StyleOverride.None, StyleOverride.None, componentId: b.OwnerId.Value, stableKey: 22u);
                b.CloseRow();
                StyledColNodeIndex = b.OpenStyledCol(Ravia.Style.Default, StyleOverride.None, StyleOverride.None, componentId: b.OwnerId.Value, stableKey: 23u);
                b.CloseCol();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_MF1_StyledPrimitivesOracleNullFastPathTouchSafetyAndPrivateChildIsolation()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new StyledPrimitivesOracleRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // 1. Null provider fast path: 2-arg Button keeps exact M15 defaults (padding 8/14, border 1, radius 8, font 13).
        host.BeginRenderFrame();
        FrameBuilder fbNull = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbNull, rootId);
        host.PruneUnvisitedChildren();
        ElementNode nullBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        ElementNode nullLbl = arena.ActiveNodes[(int)root.LabelNodeIndex];
        Assert.Equal(8f, nullBtn.Style.Padding.Top);
        Assert.Equal(14f, nullBtn.Style.Padding.Left);
        Assert.Equal(1f, nullBtn.Style.BorderWidth);
        Assert.Equal(8f, nullBtn.Style.BorderRadius.TopLeft);
        Assert.Equal(13f, nullLbl.Style.FontSize);
        Assert.Equal(0u, arena.FxDescriptorCount);

        // Null provider + Unstyled + local px-5 still strips visual defaults and applies local override.
        root.Unstyled = true;
        root.UseLocalPx5 = true;
        host.BeginRenderFrame();
        FrameBuilder fbNullUnstyled = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbNullUnstyled, rootId);
        ElementNode unstyledBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        Assert.Equal(0f, unstyledBtn.Style.BorderWidth);
        Assert.Equal(20f, unstyledBtn.Style.Padding.Left);
        Assert.Equal(20f, unstyledBtn.Style.Padding.Right);
        Assert.Equal(0f, unstyledBtn.Style.Padding.Top);

        // 2. Glass provider + editor scope + primary variant + local px-5 + hover:
        //    px-5 changes ONLY horizontal padding while preserving vertical padding (4px), variant/hover, min-width 96, glass & inner shadow!
        root.Unstyled = false;
        root.UseLocalPx5 = true;
        root.Variant = PrimaryVariant;
        root.WrapInEditor = true;
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);

        // Base state (not hovered): primary Accent background, 4px vertical, 20px horizontal, min-width 96, glass + inner shadow.
        host.BeginRenderFrame();
        FrameBuilder fbGlass = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbGlass, rootId);
        ElementNode glassBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        ElementNode glassLbl = arena.ActiveNodes[(int)root.LabelNodeIndex];
        ElementNode glassText = arena.ActiveNodes[(int)root.StyledTextNodeIndex];
        Assert.Equal(20f, glassBtn.Style.Padding.Left);
        Assert.Equal(20f, glassBtn.Style.Padding.Right);
        Assert.Equal(4f, glassBtn.Style.Padding.Top);
        Assert.Equal(4f, glassBtn.Style.Padding.Bottom);
        Assert.Equal(96f, glassBtn.Style.MinWidth.Value);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), glassBtn.Style.Background);
        Assert.Equal(2u, arena.FxDescriptorCount); // Glass Button + StyledBox with publicClass SurfaceClass
        Assert.Equal(2u, arena.InnerShadowCount);
        // Private label inside Button does NOT inherit global Text { font-size: 14px } rule, while StyledText DOES!
        Assert.Equal(13f, glassLbl.Style.FontSize);
        Assert.Equal(14f, glassText.Style.FontSize);

        // Hover state: global hover:bg-brand/80 (AccentHover) beats local base px-5 and variant base!
        var hoverSnap = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: 10u);
        host.BeginRenderFrame();
        FrameBuilder fbHover = arena.BeginFrame(800f, 600f, 1f, in hoverSnap, host);
        host.RenderRoot(ref fbHover, rootId);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), arena.ActiveNodes[(int)root.ButtonNodeIndex].Style.Background);

        // 3. Touch safety minima: MathF.Max clamps MinHeight >= 44pt WITHOUT shrinking Glass's 96pt MinWidth,
        //    and enforces >= 44pt even when Unstyled == true!
        host.BeginRenderFrame();
        FrameBuilder fbTouch = arena.BeginFrame(800f, 600f, 1f, in snap, host, inputModality: InputModality.Touch);
        host.RenderRoot(ref fbTouch, rootId);
        ElementNode touchGlassBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        Assert.Equal(96f, touchGlassBtn.Style.MinWidth.Value);
        Assert.True(touchGlassBtn.Style.MinHeight.Value >= 44f);

        root.Unstyled = true;
        host.BeginRenderFrame();
        FrameBuilder fbTouchUnstyled = arena.BeginFrame(800f, 600f, 1f, in snap, host, inputModality: InputModality.Touch);
        host.RenderRoot(ref fbTouchUnstyled, rootId);
        ElementNode touchUnstyledBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        Assert.True(touchUnstyledBtn.Style.MinWidth.Value >= 44f);
        Assert.True(touchUnstyledBtn.Style.MinHeight.Value >= 44f);

        // 4. Compact switch clears Glass effects while preserving local px-5 and setting width 120px & vertical padding 2px.
        root.Unstyled = false;
        host.AttachStyleProvider(M16FakeStyleProviders.Compact);
        host.BeginRenderFrame();
        FrameBuilder fbCompact = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbCompact, rootId);
        ElementNode compactBtn = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        Assert.Equal(120f, compactBtn.Style.Width.Value);
        Assert.Equal(20f, compactBtn.Style.Padding.Left);
        Assert.Equal(2f, compactBtn.Style.Padding.Top);
        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.Equal(0u, arena.InnerShadowCount);
        Assert.Equal(13f, arena.ActiveNodes[(int)root.StyledTextNodeIndex].Style.FontSize);

        // 5. Truncation safety: Button, StyledBox, and StyledText with VisualEffect (opacity) must NOT leak VisualEffect slots when arena is full.
        var opacityPatch = StyleOverride.Empty.WithOpacity(0.5f);
        var truncHost = new ComponentHost();
        truncHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var truncRoot = new TruncationButtonRoot { Patch = opacityPatch };
        ComponentId truncRootId = truncHost.MountRoot(truncRoot);
        truncHost.BeginRenderFrame();
        FrameBuilder fbTrunc = arena.BeginFrame(800f, 600f, 1f, in snap, truncHost);
        truncHost.RenderRoot(ref fbTrunc, truncRootId);
        Assert.True(fbTrunc.Truncated);
        Assert.Equal(ElementNode.NoneIndex, truncRoot.TruncatedButtonIndex);
        Assert.Equal(ElementNode.NoneIndex, truncRoot.TruncatedBoxIndex);
        Assert.Equal(ElementNode.NoneIndex, truncRoot.TruncatedTextIndex);
        Assert.Equal(0u, arena.VisualEffectCount);

        // 6. StyledText(..., unstyled: true) strips default TextColor; interpolated styled Button/StyledText work;
        //    touch safety preserves Dimension.Percent(100f) and clamps float.NaN; responsive publicClass + GetActiveBreakpointBucket() invalidate on viewport crossing.
        StyleClassId responsiveCls = StyleClassId.FromName("resp-card");
        StyleOverride mdBg = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride dangerText = StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.Danger));
        ImmutableStyleProvider bpProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("BpSys"),
            "BpSys",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), in dangerText),
            ],
            publicClasses: [
                new(responsiveCls, StyleConditionBucket.Base, StyleBreakpointBucket.Md, in mdBg),
            ]);
        var bpHost = new ComponentHost();
        bpHost.AttachStyleProvider(bpProvider);
        var bpRoot = new BreakpointAndTouchProbeRoot { ResponsiveClass = responsiveCls };
        ComponentId bpRootId = bpHost.MountRoot(bpRoot);

        // Narrow viewport (< 768pt -> Sm): responsive Md publicClass does not match; touch percent & NaN clamping checked;
        // unstyled StyledText strips provider Danger text rule and visual defaults (keeping Style.Default.TextColor) while styled interpolated text gets Danger!
        bpHost.BeginRenderFrame();
        FrameBuilder fbSm = arena.BeginFrame(660f, 400f, 1f, in snap, bpHost, inputModality: InputModality.Touch);
        bpHost.RenderRoot(ref fbSm, bpRootId);
        bpHost.PruneUnvisitedChildren();
        Assert.Equal(StyleBreakpointBucket.Sm, bpRoot.ObservedBucket);
        Assert.Equal(Ravia.Style.Default.TextColor, arena.ActiveNodes[(int)bpRoot.UnstyledTextNodeIndex].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[(int)bpRoot.InterpTextNodeIndex].Style.TextColor);
        Assert.Equal(DimensionUnit.Percent, arena.ActiveNodes[(int)bpRoot.PercentTouchBtnIndex].Style.MinWidth.Unit);
        Assert.Equal(100f, arena.ActiveNodes[(int)bpRoot.PercentTouchBtnIndex].Style.MinWidth.Value);
        Assert.Equal(DimensionUnit.Pixels, arena.ActiveNodes[(int)bpRoot.NanTouchBtnIndex].Style.MinWidth.Unit);
        Assert.Equal(44f, arena.ActiveNodes[(int)bpRoot.NanTouchBtnIndex].Style.MinWidth.Value);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[(int)bpRoot.ResponsiveBoxChild!.BoxNodeIndex].Style.Background);
        Assert.Equal(1, bpRoot.ResponsiveBoxChild.RenderCount);

        // Cross viewport threshold (>= 768pt -> Md): NotifyBreakpointRead() invalidates cached child and responsive publicClass applies!
        bpHost.BeginRenderFrame();
        FrameBuilder fbMd = arena.BeginFrame(900f, 400f, 1f, in snap, bpHost, inputModality: InputModality.Touch);
        bpHost.RenderRoot(ref fbMd, bpRootId);
        bpHost.PruneUnvisitedChildren();
        Assert.Equal(StyleBreakpointBucket.Md, bpRoot.ObservedBucket);
        Assert.Equal(2, bpRoot.ResponsiveBoxChild.RenderCount);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[(int)bpRoot.ResponsiveBoxChild.BoxNodeIndex].Style.Background);
    }

    private sealed class BreakpointAndTouchProbeRoot : RaviaComponent
    {
        public StyleClassId ResponsiveClass { get; set; }
        public StyleBreakpointBucket ObservedBucket { get; private set; }
        public uint UnstyledTextNodeIndex { get; private set; }
        public uint InterpTextNodeIndex { get; private set; }
        public uint PercentTouchBtnIndex { get; private set; }
        public uint NanTouchBtnIndex { get; private set; }
        public ResponsiveBoxChildComponent? ResponsiveBoxChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            ObservedBucket = b.GetActiveBreakpointBucket();
            UnstyledTextNodeIndex = b.StyledText("UnstyledText"u8, stableKey: 2u, unstyled: true);
            InterpTextNodeIndex = b.StyledText($"Interp:{(int)ObservedBucket}", stableKey: 3u);
            StyleOverride pctMin = StyleOverride.Empty.WithMinWidth(Dimension.Percent(100f));
            PercentTouchBtnIndex = b.Button($"Pct:{(int)ObservedBucket}", key: 4u, in pctMin);
            StyleOverride nanMin = StyleOverride.Empty.WithMinWidth(Dimension.Px(float.NaN));
            NanTouchBtnIndex = b.Button("NaN"u8, key: 5u, in nanMin);

            if (!b.TryGetChild(b.OwnerId, 10u, 10u, out ResponsiveBoxChildComponent? child, out ComponentId childId))
            {
                child = new ResponsiveBoxChildComponent { PublicClass = ResponsiveClass };
                childId = b.MountChild(b.OwnerId, 10u, 10u, child);
            }

            ResponsiveBoxChild = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class ResponsiveBoxChildComponent : RaviaComponent
    {
        public StyleClassId PublicClass { get; set; }
        public int RenderCount { get; private set; }
        public uint BoxNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            BoxNodeIndex = b.StyledBox(Ravia.Style.Default, StyleOverride.None, StyleOverride.None, componentId: b.OwnerId.Value, stableKey: 1u, publicClass: PublicClass);
        }
    }

    private sealed class TruncationButtonRoot : RaviaComponent
    {
        public StyleOverride Patch { get; set; }
        public uint TruncatedButtonIndex { get; private set; }
        public uint TruncatedBoxIndex { get; private set; }
        public uint TruncatedTextIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            // Fill arena to MaxNodes - 1 so only 1 node slot remains (Button needs 2), then fill the final slot and test StyledBox + StyledText truncation!
            for (int i = 0; i < FrameArena.MaxNodes - 2; i++)
            {
                _ = b.Box(Ravia.Style.Default);
            }

            StyleOverride p = Patch;
            TruncatedButtonIndex = b.Button("Truncated"u8, key: 99u, in p);
            _ = b.Box(Ravia.Style.Default); // Now completely full (MaxNodes).
            TruncatedBoxIndex = b.StyledBox(Ravia.Style.Default, StyleOverride.None, in p, componentId: b.OwnerId.Value, stableKey: 100u);
            TruncatedTextIndex = b.StyledText("TruncatedText"u8, in p, componentId: b.OwnerId.Value, stableKey: 101u);
            b.CloseCol();
        }
    }

    private sealed class LeakyThrowingChild : RaviaComponent
    {
        public override StyleTargetId StyleTarget => M16FakeStyleProviders.AcmeButtonTarget;
        public bool UseReplaceBeforeThrow { get; set; }
        public bool OverflowBeforeThrow { get; set; }
        public bool ThrowAfterPush { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            // Intentionally push WITHOUT `using` (and read styles / overflow) before throwing or returning!
            _ = b.GetComponentStyle();
            if (OverflowBeforeThrow)
            {
                for (int i = 0; i < StyleScopeChain.MaxDepth + 2; i++)
                {
                    _ = b.PushStyleScope(StyleScopeId.FromName($"ovf-{i}"));
                }
            }
            else if (UseReplaceBeforeThrow)
            {
                StyleScopeChain replaced = StyleScopeChain.Empty.Push(PortalScope);
                _ = b.EnterStyleScopeChain(in replaced);
            }
            else
            {
                _ = b.PushStyleScope(AltScope);
            }

            if (ThrowAfterPush)
            {
                throw new InvalidOperationException("Simulated render fault after unguarded scope push.");
            }
        }
    }

    private sealed class ExceptionRollbackRoot : RaviaComponent
    {
        public bool UseReplace { get; set; }
        public bool OverflowBeforeThrow { get; set; }
        public bool ThrowInChild { get; set; } = true;
        public StyleScopeChain ScopeAfterBoundary { get; private set; }
        public StyleTargetId TargetAfterBoundary { get; private set; }
        public StyleScopeChain ScopeAfterLeakySibling { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            using (StyleScopeHandle outer = b.PushStyleScope(EditorScope))
            {
                // 1. Throwing child inside ErrorBoundary (with unguarded scope push + overflow + style read).
                if (!b.TryGetChild(b.OwnerId, 10u, 10u, out ErrorBoundary? eb, out ComponentId ebId))
                {
                    eb = new ErrorBoundary();
                    ebId = b.MountChild(b.OwnerId, 10u, 10u, eb);
                }

                eb.ChildContent = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                {
                    var self = (ExceptionRollbackRoot)o;
                    if (!fb.TryGetChild(ownerId, 11u, 11u, out LeakyThrowingChild? bad, out ComponentId badId))
                    {
                        bad = new LeakyThrowingChild();
                        badId = fb.MountChild(ownerId, 11u, 11u, bad);
                    }

                    bad.UseReplaceBeforeThrow = self.UseReplace;
                    bad.OverflowBeforeThrow = self.OverflowBeforeThrow;
                    bad.ThrowAfterPush = self.ThrowInChild;
                    fb.RenderChild(bad, badId, paramsChanged: true);
                });
                b.RenderChild(eb, ebId, paramsChanged: false);

                ScopeAfterBoundary = b.CaptureStyleScopeChain();
                TargetAfterBoundary = b.CurrentStyleTarget;

                // 2. Non-throwing child that leaks a PushStyleScope without `using` must STILL be rolled back by RenderOwned!
                if (!b.TryGetChild(b.OwnerId, 20u, 20u, out LeakyThrowingChild? leakyOk, out ComponentId leakyOkId))
                {
                    leakyOk = new LeakyThrowingChild { ThrowAfterPush = false };
                    leakyOkId = b.MountChild(b.OwnerId, 20u, 20u, leakyOk);
                }

                b.RenderChild(leakyOk, leakyOkId, paramsChanged: false);
                ScopeAfterLeakySibling = b.CaptureStyleScopeChain();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_MF2_ExceptionAndUnguardedRollbackRestoresScopesTargetsAndErrorBoundaryFlags()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new ExceptionRollbackRoot { OverflowBeforeThrow = true };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();

        // Outer EditorScope survived BOTH the throwing overflow child inside ErrorBoundary AND the non-throwing leaky sibling!
        Assert.Equal(1, root.ScopeAfterBoundary.Count);
        Assert.False(root.ScopeAfterBoundary.Overflowed);
        Assert.Equal(EditorScope, root.ScopeAfterBoundary[0]);
        Assert.Equal(StyleTargetId.None, root.TargetAfterBoundary);

        Assert.Equal(1, root.ScopeAfterLeakySibling.Count);
        Assert.False(root.ScopeAfterLeakySibling.Overflowed);
        Assert.Equal(EditorScope, root.ScopeAfterLeakySibling[0]);

        // Also test Replace-mode unguarded throw inside ErrorBoundary.
        var host2 = new ComponentHost();
        host2.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root2 = new ExceptionRollbackRoot { UseReplace = true };
        ComponentId root2Id = host2.MountRoot(root2);
        host2.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host2);
        host2.RenderRoot(ref fb2, root2Id);
        host2.PruneUnvisitedChildren();
        Assert.Equal(1, root2.ScopeAfterBoundary.Count);
        Assert.Equal(EditorScope, root2.ScopeAfterBoundary[0]);

        // Verify ErrorBoundary itself was NOT poisoned with StyleDependencyIncomplete after rolling back the overflowed child!
        // On a selective style switch (Glass -> Compact), a faulted ErrorBoundary rendering only its unstyled fallback card
        // must NOT trigger conservative fallback invalidation across unrelated clean siblings!
        var ebHost = new ComponentHost();
        ebHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var ebIsolationRoot = new ErrorBoundaryIsolationRoot();
        ComponentId ebIsoId = ebHost.MountRoot(ebIsolationRoot);

        ebHost.BeginRenderFrame();
        FrameBuilder fbIso1 = arena.BeginFrame(800f, 600f, 1f, in snap, ebHost);
        ebHost.RenderRoot(ref fbIso1, ebIsoId);
        ebHost.PruneUnvisitedChildren();
        Assert.Equal(1, ebIsolationRoot.CleanSiblingRenderCount);

        ebHost.ResetStyleInvalidationStats();
        ebHost.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Paint);
        Assert.Equal(0L, ebHost.StyleInvalidationStats.ConservativeFallbackInvalidations);

        ebHost.BeginRenderFrame();
        FrameBuilder fbIso2 = arena.BeginFrame(800f, 600f, 1f, in snap, ebHost);
        ebHost.RenderRoot(ref fbIso2, ebIsoId);
        ebHost.PruneUnvisitedChildren();
        // Clean sibling hit memoization (NOT conservatively dirtied by rolled-back ErrorBoundary fault)!
        Assert.Equal(1, ebIsolationRoot.CleanSiblingRenderCount);

        // 4. Direct non-ErrorBoundary throw rollback across <StyleScope>, RenderFragment.Invoke, RenderFragment<T>.Invoke, and RenderOwned!
        var directHost = new ComponentHost();
        directHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var directRoot = new DirectThrowRollbackRoot();
        ComponentId directRootId = directHost.MountRoot(directRoot);
        directHost.BeginRenderFrame();
        FrameBuilder fbDirect = arena.BeginFrame(800f, 600f, 1f, in snap, directHost);
        directHost.RenderRoot(ref fbDirect, directRootId);
        directHost.PruneUnvisitedChildren();
        Assert.Equal(1, directRoot.ScopeAfterStyleScopeThrow.Count);
        Assert.Equal(EditorScope, directRoot.ScopeAfterStyleScopeThrow[0]);
        Assert.Equal(M16FakeStyleProviders.PanelTarget, directRoot.TargetAfterStyleScopeThrow);
        Assert.Equal(1, directRoot.ScopeAfterFragThrow.Count);
        Assert.Equal(EditorScope, directRoot.ScopeAfterFragThrow[0]);
        Assert.Equal(M16FakeStyleProviders.PanelTarget, directRoot.TargetAfterFragThrow);
        Assert.Equal(1, directRoot.ScopeAfterTemplatedFragThrow.Count);
        Assert.Equal(EditorScope, directRoot.ScopeAfterTemplatedFragThrow[0]);
        Assert.Equal(M16FakeStyleProviders.PanelTarget, directRoot.TargetAfterTemplatedFragThrow);
        Assert.Equal(1, directRoot.ScopeAfterRenderOwnedThrow.Count);
        Assert.Equal(EditorScope, directRoot.ScopeAfterRenderOwnedThrow[0]);
        Assert.Equal(M16FakeStyleProviders.PanelTarget, directRoot.TargetAfterRenderOwnedThrow);
    }

    private sealed class DirectThrowRollbackRoot : RaviaComponent
    {
        public override StyleTargetId StyleTarget => M16FakeStyleProviders.PanelTarget;
        public StyleScopeChain ScopeAfterStyleScopeThrow { get; private set; }
        public StyleTargetId TargetAfterStyleScopeThrow { get; private set; }
        public StyleScopeChain ScopeAfterFragThrow { get; private set; }
        public StyleTargetId TargetAfterFragThrow { get; private set; }
        public StyleScopeChain ScopeAfterTemplatedFragThrow { get; private set; }
        public StyleTargetId TargetAfterTemplatedFragThrow { get; private set; }
        public StyleScopeChain ScopeAfterRenderOwnedThrow { get; private set; }
        public StyleTargetId TargetAfterRenderOwnedThrow { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            using StyleScopeHandle outer = b.PushStyleScope(EditorScope);

            // (a) Throwing inside <StyleScope> (no ErrorBoundary).
            var styleScopeComp = new StyleScope
            {
                ScopeId = AltScope,
                ChildContent = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                {
                    _ = fb.PushStyleScope(PortalScope); // unguarded push before throw
                    throw new InvalidOperationException("StyleScope throw");
                }),
            };
            ComponentId ssId = b.MountChild(b.OwnerId, 1u, 1u, styleScopeComp);
            try { b.RenderChild(styleScopeComp, ssId, paramsChanged: false); }
            catch (InvalidOperationException) { }
            ScopeAfterStyleScopeThrow = b.CaptureStyleScopeChain();
            TargetAfterStyleScopeThrow = b.CurrentStyleTarget;

            // (b) Throwing inside RenderFragment.Invoke (no ErrorBoundary, unguarded push without using).
            var throwFrag = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                _ = fb.PushStyleScope(AltScope);
                throw new InvalidOperationException("Fragment throw");
            });
            try { throwFrag.Invoke(ref b); }
            catch (InvalidOperationException) { }
            ScopeAfterFragThrow = b.CaptureStyleScopeChain();
            TargetAfterFragThrow = b.CurrentStyleTarget;

            // (c) Throwing inside RenderFragment<int>.Invoke (no ErrorBoundary, unguarded replace without using).
            var throwTemplated = new RenderFragment<int>(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in int _) =>
            {
                StyleScopeChain r = StyleScopeChain.Empty.Push(PortalScope);
                _ = fb.EnterStyleScopeChain(in r);
                throw new InvalidOperationException("Templated fragment throw");
            });
            int dummy = 7;
            try { throwTemplated.Invoke(ref b, in dummy); }
            catch (InvalidOperationException) { }
            ScopeAfterTemplatedFragThrow = b.CaptureStyleScopeChain();
            TargetAfterTemplatedFragThrow = b.CurrentStyleTarget;

            // (d) Throwing inside RenderChild / RenderOwned (no ErrorBoundary, unguarded push without using).
            var badChild = new LeakyThrowingChild { ThrowAfterPush = true };
            ComponentId badId = b.MountChild(b.OwnerId, 2u, 2u, badChild);
            try { b.RenderChild(badChild, badId, paramsChanged: false); }
            catch (InvalidOperationException) { }
            ScopeAfterRenderOwnedThrow = b.CaptureStyleScopeChain();
            TargetAfterRenderOwnedThrow = b.CurrentStyleTarget;

            b.CloseCol();
        }
    }

    private sealed class CleanStaticSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Box(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
        }
    }

    private sealed class ErrorBoundaryIsolationRoot : RaviaComponent
    {
        private CleanStaticSibling? _clean;
        public int CleanSiblingRenderCount => _clean?.RenderCount ?? 0;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out CleanStaticSibling? clean, out ComponentId cleanId))
            {
                clean = new CleanStaticSibling();
                cleanId = b.MountChild(b.OwnerId, 1u, 1u, clean);
            }

            _clean = clean;
            b.RenderChild(clean, cleanId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(b.OwnerId, 2u, 2u, eb);
            }

            eb.ChildContent = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                _ = fb.GetComponentStyle(M16FakeStyleProviders.ButtonTarget);
                for (int i = 0; i < StyleScopeChain.MaxDepth + 2; i++)
                {
                    _ = fb.PushStyleScope(StyleScopeId.FromName($"eb-ovf-{i}"));
                }

                throw new InvalidOperationException("EB overflow fault");
            });
            b.RenderChild(eb, ebId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class FragmentSlotHost : RaviaComponent
    {
        public override StyleTargetId StyleTarget => M16FakeStyleProviders.PanelTarget;
        public RenderFragment ChildContent { get; set; }
        public RenderFragment<int> TemplatedContent { get; set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            ChildContent.Invoke(ref b);
            if (TemplatedContent.HasValue)
            {
                int ctxVal = 42;
                TemplatedContent.Invoke(ref b, in ctxVal, itemKey: 7u);
            }

            b.CloseCol();
        }
    }

    private sealed class FragmentPlacementRoot : RaviaComponent
    {
        public bool WrapMovedHostInEditor { get; set; }
        public bool MountForeignChildInWrapper { get; set; }
        public ComponentId ObservedFragOwner { get; private set; }
        public StyleTargetId ObservedFragTarget { get; private set; }
        public StyleScopeChain ObservedMovedScope { get; private set; }
        public ComponentId ObservedTemplatedOwner { get; private set; }
        public StyleTargetId ObservedTemplatedTarget { get; private set; }
        public int ObservedTemplateArg { get; private set; }
        public uint MovedButtonNodeIndex { get; private set; }
        public uint UnscopedSlotButtonNodeIndex { get; private set; }
        public uint ScopedSlotButtonNodeIndex { get; private set; }
        public int MovedSlotRenderCount => _movedSlot?.RenderCount ?? 0;
        public int UnscopedSlotRenderCount => _unscopedSlot?.RenderCount ?? 0;
        public int ScopedSlotRenderCount => _scopedSlot?.RenderCount ?? 0;
        public ComponentId ForeignMeterId { get; private set; }

        private FragmentSlotHost? _movedSlot;
        private FragmentSlotHost? _unscopedSlot;
        private FragmentSlotHost? _scopedSlot;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);

            var movedFrag = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (FragmentPlacementRoot)o;
                self.ObservedFragOwner = fb.OwnerId;
                self.ObservedFragTarget = fb.CurrentStyleTarget;
                self.ObservedMovedScope = fb.CaptureStyleScopeChain();
                self.MovedButtonNodeIndex = fb.Button("Moved"u8, key: 10u, in LocalPx5, PrimaryVariant);

                if (self.MountForeignChildInWrapper)
                {
                    if (!fb.TryGetChild(ownerId, 500u, 500u, out Meter? meter, out ComponentId meterId))
                    {
                        meter = new Meter { Value = 0.5f };
                        meterId = fb.MountChild(ownerId, 500u, 500u, meter);
                    }

                    self.ForeignMeterId = meterId;
                    fb.RenderChild(meter, meterId, paramsChanged: false);
                }
            });

            var templatedFrag = new RenderFragment<int>(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId _, uint _, in int val) =>
            {
                var self = (FragmentPlacementRoot)o;
                self.ObservedTemplatedOwner = fb.OwnerId;
                self.ObservedTemplatedTarget = fb.CurrentStyleTarget;
                self.ObservedTemplateArg = val;
            });

            // 1. Single cached FragmentSlotHost moved dynamically between unscoped and EditorScope.
            using (StyleScopeHandle s = WrapMovedHostInEditor ? b.PushStyleScope(EditorScope) : default)
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out FragmentSlotHost? moved, out ComponentId movedId))
                {
                    moved = new FragmentSlotHost { ChildContent = movedFrag, TemplatedContent = templatedFrag };
                    movedId = b.MountChild(b.OwnerId, 1u, 1u, moved);
                }

                _movedSlot = moved;
                b.RenderChild(moved, movedId, paramsChanged: false);
            }

            // 2. Same RenderFragment placed concurrently at TWO different scopes (unscoped vs EditorScope).
            var sharedFrag = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId _, uint scopeKey) =>
            {
                var self = (FragmentPlacementRoot)o;
                uint btnIdx = fb.Button("Shared"u8, key: 20u, in LocalPx5, PrimaryVariant);
                if (scopeKey == 1u)
                {
                    self.UnscopedSlotButtonNodeIndex = btnIdx;
                }
                else
                {
                    self.ScopedSlotButtonNodeIndex = btnIdx;
                }
            }, scopeKey: 1u);

            var sharedFragScoped = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                var self = (FragmentPlacementRoot)o;
                self.ScopedSlotButtonNodeIndex = fb.Button("Shared"u8, key: 21u, in LocalPx5, PrimaryVariant);
            }, scopeKey: 2u);

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out FragmentSlotHost? unscopedHost, out ComponentId unscopedId))
            {
                unscopedHost = new FragmentSlotHost { ChildContent = sharedFrag };
                unscopedId = b.MountChild(b.OwnerId, 2u, 2u, unscopedHost);
            }

            _unscopedSlot = unscopedHost;
            b.RenderChild(unscopedHost, unscopedId, paramsChanged: false);

            using (StyleScopeHandle editor = b.PushStyleScope(EditorScope))
            {
                if (!b.TryGetChild(b.OwnerId, 3u, 3u, out FragmentSlotHost? scopedHost, out ComponentId scopedId))
                {
                    scopedHost = new FragmentSlotHost { ChildContent = sharedFragScoped };
                    scopedId = b.MountChild(b.OwnerId, 3u, 3u, scopedHost);
                }

                _scopedSlot = scopedHost;
                b.RenderChild(scopedHost, scopedId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_MF3_FragmentInheritsPlacementScopePreservesOwnerAndInvalidatesCachedPlacementAndForeignChildren()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new FragmentPlacementRoot { WrapMovedHostInEditor = false };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Frame 1: movedSlot rendered unscoped (Glass base py-2 = 8px).
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(rootId, root.ObservedFragOwner);
        Assert.Equal(StyleTargetId.None, root.ObservedFragTarget); // Panel's Acme/Panel target did NOT leak!
        Assert.Equal(rootId, root.ObservedTemplatedOwner);
        Assert.Equal(StyleTargetId.None, root.ObservedTemplatedTarget);
        Assert.Equal(42, root.ObservedTemplateArg);
        Assert.True(root.ObservedMovedScope.IsEmpty);
        Assert.Equal(8f, arena.ActiveNodes[(int)root.MovedButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(8f, arena.ActiveNodes[(int)root.UnscopedSlotButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(4f, arena.ActiveNodes[(int)root.ScopedSlotButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(1, root.MovedSlotRenderCount);

        // Frame 2 (same scope): ALL 3 cached slot hosts hit memoization!
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.MovedSlotRenderCount);
        Assert.Equal(1, root.UnscopedSlotRenderCount);
        Assert.Equal(1, root.ScopedSlotRenderCount);
        Assert.True(host.LastFrameMemoHitCount >= 3);

        // Frame 3: Move movedSlot into EditorScope (paramsChanged: false!).
        // Memoization MUST miss due to StyleScope change and emit 4px vertical padding!
        root.WrapMovedHostInEditor = true;
        host.BeginRenderFrame();
        FrameBuilder fb3 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb3, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(2, root.MovedSlotRenderCount);
        Assert.Equal(1, root.UnscopedSlotRenderCount); // Untouched siblings still hit memo!
        Assert.Equal(1, root.ScopedSlotRenderCount);
        Assert.Equal(1, root.ObservedMovedScope.Count);
        Assert.Equal(EditorScope, root.ObservedMovedScope[0]);
        Assert.Equal(4f, arena.ActiveNodes[(int)root.MovedButtonNodeIndex].Style.Padding.Top);
        Assert.True(host.StyleInvalidationStats.StyleScopeInvalidationMisses >= 1L);

        // Frame 4: Steady state in EditorScope -> movedSlot hits memo again!
        host.BeginRenderFrame();
        FrameBuilder fb4 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb4, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(2, root.MovedSlotRenderCount);

        // Frame 5-7: Foreign-parented child (Meter owned by root) mounted inside FragmentSlotHost's ChildContent!
        // Must NEVER be pruned across frames, must invalidate on Glass -> Compact, and Meter itself hits memo when clean!
        var foreignHost = new ComponentHost();
        foreignHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var foreignRoot = new FragmentPlacementRoot { WrapMovedHostInEditor = false, MountForeignChildInWrapper = true };
        ComponentId foreignRootId = foreignHost.MountRoot(foreignRoot);

        foreignHost.BeginRenderFrame();
        FrameBuilder ff1 = arena.BeginFrame(800f, 600f, 1f, in snap, foreignHost);
        foreignHost.RenderRoot(ref ff1, foreignRootId);
        foreignHost.PruneUnvisitedChildren();
        ComponentId meterId = foreignRoot.ForeignMeterId;
        Assert.True(foreignHost.IsMounted(meterId));

        // Next frame: Meter stays mounted (not pruned!) and gets a memo hit!
        foreignHost.BeginRenderFrame();
        FrameBuilder ff2 = arena.BeginFrame(800f, 600f, 1f, in snap, foreignHost);
        foreignHost.RenderRoot(ref ff2, foreignRootId);
        foreignHost.PruneUnvisitedChildren();
        Assert.True(foreignHost.IsMounted(meterId));
        Assert.True(foreignHost.LastFrameMemoHitCount >= 1);

        // Switch Glass -> Compact: Meter updates width 120 -> 100 without losing ComponentId!
        foreignHost.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Paint);
        foreignHost.BeginRenderFrame();
        FrameBuilder ff3 = arena.BeginFrame(800f, 600f, 1f, in snap, foreignHost);
        foreignHost.RenderRoot(ref ff3, foreignRootId);
        foreignHost.PruneUnvisitedChildren();
        Assert.True(foreignHost.IsMounted(meterId));
        Assert.Equal(meterId, foreignRoot.ForeignMeterId);
        bool foundCompactMeter = false;
        foreach (ElementNode node in arena.ActiveNodes)
        {
            if (node.ComponentId == meterId.Value && node.StableKey == 1u)
            {
                Assert.Equal(100f, node.Style.Width.Value);
                foundCompactMeter = true;
            }
        }

        Assert.True(foundCompactMeter);
    }

    private sealed class DeferredOverlayRoot : RaviaComponent
    {
        public StyleScopeChain CapturedOriginScope { get; private set; }
        public StyleScopeChain ObservedOverlayScope { get; private set; }
        public ComponentId ObservedOverlayOwner { get; private set; }
        public StyleScopeChain ObservedPortalScopeAfterOverlay { get; private set; }
        public uint OverlayButtonNodeIndex { get; private set; }
        public bool CaptureEmptyOrigin { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);

            // Capture originating placement scope separately from callback ownership.
            if (CaptureEmptyOrigin)
            {
                CapturedOriginScope = b.CaptureStyleScopeChain();
            }
            else
            {
                using StyleScopeHandle editor = b.PushStyleScope(EditorScope);
                CapturedOriginScope = b.CaptureStyleScopeChain();
            }

            var overlayFrag = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                var self = (DeferredOverlayRoot)o;
                self.ObservedOverlayOwner = fb.OwnerId;
                self.ObservedOverlayScope = fb.CaptureStyleScopeChain();
                self.OverlayButtonNodeIndex = fb.Button("OverlayAction"u8, key: 77u, in LocalPx5, PrimaryVariant);
            });

            // Render deferred overlay inside an unrelated portal host scope (PortalScope).
            using (StyleScopeHandle portal = b.PushStyleScope(PortalScope))
            {
                StyleScopeChain origin = CapturedOriginScope;
                using (StyleScopeHandle isolated = b.EnterStyleScopeChain(in origin))
                {
                    overlayFrag.Invoke(ref b, itemKey: 1u);
                }

                ObservedPortalScopeAfterOverlay = b.CaptureStyleScopeChain();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_MF4_DeferredOverlayIsolatesOriginatingScopeFromPortalHostAndKeepsHandleSafety()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new DeferredOverlayRoot { CaptureEmptyOrigin = false };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // 1. Originating [EditorScope] rendered inside [PortalScope]: overlay sees ONLY [EditorScope] (never PortalScope),
        //    retains callback OwnerId == rootId, and restores [PortalScope] after dispose!
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        Assert.Equal(rootId, root.ObservedOverlayOwner);
        Assert.Equal(1, root.ObservedOverlayScope.Count);
        Assert.Equal(EditorScope, root.ObservedOverlayScope[0]);
        Assert.Equal(4f, arena.ActiveNodes[(int)root.OverlayButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(1, root.ObservedPortalScopeAfterOverlay.Count);
        Assert.Equal(PortalScope, root.ObservedPortalScopeAfterOverlay[0]);

        // 2. Originating Empty scope rendered inside [PortalScope]: overlay sees Empty (PortalScope does NOT leak!).
        root.CaptureEmptyOrigin = true;
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        Assert.True(root.ObservedOverlayScope.IsEmpty);
        Assert.Equal(8f, arena.ActiveNodes[(int)root.OverlayButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(1, root.ObservedPortalScopeAfterOverlay.Count);
        Assert.Equal(PortalScope, root.ObservedPortalScopeAfterOverlay[0]);

        // 3. Copied / out-of-order EnterStyleScopeChain handle immunity: disposing outer handle while inner is active is ignored.
        FrameBuilder fb3 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        using (StyleScopeHandle outer = fb3.PushStyleScope(PortalScope))
        {
            StyleScopeChain editorChain = StyleScopeChain.Empty.Push(EditorScope);
            StyleScopeHandle replaceOuter = fb3.EnterStyleScopeChain(in editorChain);
            StyleScopeHandle innerPush = fb3.PushStyleScope(AltScope);
            // Out-of-order dispose of replaceOuter while innerPush is active must be ignored!
            replaceOuter.Dispose();
            StyleScopeChain mid = fb3.CaptureStyleScopeChain();
            Assert.Equal(2, mid.Count);
            Assert.Equal(EditorScope, mid[0]);
            Assert.Equal(AltScope, mid[1]);

            innerPush.Dispose();
            // After innerPush is popped, replaceOuter's dispose was already consumed — scope stays [EditorScope] until checkpoint/scope exit.
            Assert.Equal(1, fb3.CaptureStyleScopeChain().Count);
            Assert.Equal(EditorScope, fb3.CaptureStyleScopeChain()[0]);
        }

        // 4. Exception thrown inside `using (EnterStyleScopeChain(...))` (outside ErrorBoundary) restores PortalScope via Dispose()!
        FrameBuilder fb4 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        using (StyleScopeHandle portal = fb4.PushStyleScope(PortalScope))
        {
            StyleScopeChain origin = StyleScopeChain.Empty.Push(EditorScope);
            try
            {
                using StyleScopeHandle isolated = fb4.EnterStyleScopeChain(in origin);
                Assert.Equal(1, fb4.CaptureStyleScopeChain().Count);
                Assert.Equal(EditorScope, fb4.CaptureStyleScopeChain()[0]);
                throw new InvalidOperationException("Overlay render throw");
            }
            catch (InvalidOperationException)
            {
                // Expected unwind.
            }

            StyleScopeChain restored = fb4.CaptureStyleScopeChain();
            Assert.Equal(1, restored.Count);
            Assert.Equal(PortalScope, restored[0]);
        }
    }

    private sealed class SelectiveInvalidationRoot : RaviaComponent
    {
        public StyledLeafChild? StyledChild { get; private set; }
        public CleanStaticSibling? CleanSibling { get; private set; }
        public StyledAncestorWrapper? AncestorWrapper { get; private set; }
        public bool TriggerDepthOverflow { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out CleanStaticSibling? clean, out ComponentId cleanId))
            {
                clean = new CleanStaticSibling();
                cleanId = b.MountChild(b.OwnerId, 1u, 1u, clean);
            }

            CleanSibling = clean;
            b.RenderChild(clean, cleanId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out StyledLeafChild? styled, out ComponentId styledId))
            {
                styled = new StyledLeafChild();
                styledId = b.MountChild(b.OwnerId, 2u, 2u, styled);
            }

            StyledChild = styled;
            bool triggerOverflow = TriggerDepthOverflow;
            if (triggerOverflow)
            {
                StyleScopeChain ovf = StyleScopeChain.Empty;
                for (int i = 0; i < StyleScopeChain.MaxDepth + 2; i++)
                {
                    ovf = ovf.Push(StyleScopeId.FromName($"outer-ovf-{i}"));
                }

                using StyleScopeHandle h = b.EnterStyleScopeChain(in ovf);
                b.RenderChild(styled, styledId, paramsChanged: false);
            }
            else
            {
                b.RenderChild(styled, styledId, paramsChanged: false);
            }

            if (!b.TryGetChild(b.OwnerId, 3u, 3u, out StyledAncestorWrapper? wrapper, out ComponentId wrapperId))
            {
                wrapper = new StyledAncestorWrapper();
                wrapperId = b.MountChild(b.OwnerId, 3u, 3u, wrapper);
            }

            AncestorWrapper = wrapper;
            b.RenderChild(wrapper, wrapperId, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class StyledLeafChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint ButtonNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ButtonNodeIndex = b.Button("StyledBtn"u8, key: 1u);
        }
    }

    private sealed class StyledAncestorWrapper : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public Meter? InnerMeter { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Meter? meter, out ComponentId meterId))
            {
                meter = new Meter { Value = 0.5f };
                meterId = b.MountChild(b.OwnerId, 1u, 1u, meter);
            }

            InnerMeter = meter;
            b.RenderChild(meter, meterId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_MF5_NoOpPaletteOnlyAndSwitchStyleProviderPreserveGeometryAndMemoHits()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ThemePalette customLight = ThemePalettes.Light;
        ThemePalette customDark = ThemePalettes.Dark;

        StyleOverride btnRule = StyleOverride.Empty.WithPadding(8f, 16f).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        ImmutableStyleProvider pV1 = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysA"),
            "SysA",
            version: 1u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), in btnRule)],
            lightPaletteOverride: customLight);
        ImmutableStyleProvider pV2SameRulesDiffPalette = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysA"),
            "SysA",
            version: 2u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), in btnRule)],
            lightPaletteOverride: customDark);

        host.AttachStyleProvider(pV1);
        var root = new SelectiveInvalidationRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Initial render.
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();
        Assert.False(host.HasDirtyComponents);

        uint verBefore = host.StyleVersion;
        host.ResetStyleInvalidationStats();

        // 1. StyleImpact.None: strict 0-work no-op.
        host.InvalidateStyles(999u, StyleImpact.None);
        Assert.Equal(verBefore, host.StyleVersion);
        Assert.False(host.HasDirtyComponents);
        Assert.Equal(StyleImpact.None, host.PendingStyleImpact);
        Assert.False(host.NeedsPaletteRedraw);
        Assert.False(host.NeedsPaint);
        Assert.False(host.NeedsLayoutSolve);
        Assert.False(host.NeedsTextRemeasure);
        Assert.Equal(1L, host.StyleInvalidationStats.NoOpInvalidations);

        // 2. StyleImpact.PaletteOnly: 0 dirty marks, 0 layout solves, 0 text remeasures, 0 rebuilds!
        host.InvalidateStyles(verBefore + 1u, StyleImpact.PaletteOnly);
        Assert.Equal(verBefore + 1u, host.StyleVersion);
        Assert.False(host.HasDirtyComponents);
        Assert.True(host.NeedsPaletteRedraw);
        Assert.True(host.NeedsPaint);
        Assert.False(host.NeedsLayoutSolve);
        Assert.False(host.NeedsTextRemeasure);
        Assert.True(host.PendingStyleWorkPlan.RequiresPaletteSwapOnly);
        Assert.False(host.PendingStyleWorkPlan.RequiresSubtreeRebuild);
        host.CompletePaletteOnlyRedraw();
        Assert.False(host.NeedsPaletteRedraw);
        Assert.Equal(1L, host.StyleInvalidationStats.PaletteOnlyInvalidations);
        Assert.Equal(1L, host.StyleInvalidationStats.PaintPasses);
        Assert.Equal(0L, host.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(0L, host.StyleInvalidationStats.TextRemeasures);

        // 3. SwitchStyleProvider to pV2SameRulesDiffPalette (Version 1 -> 2, identical rules, different palette):
        //    classifies as PaletteOnly and preserves 100% memoization hits on the next unrelated render!
        StyleImpact switchImp = host.SwitchStyleProvider(pV2SameRulesDiffPalette);
        Assert.Equal(StyleImpact.PaletteOnly, switchImp);
        Assert.False(host.HasDirtyComponents);
        Assert.True(host.NeedsPaletteRedraw);

        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.CleanSibling!.RenderCount);
        Assert.Equal(1, root.StyledChild!.RenderCount);
        Assert.Equal(1, root.AncestorWrapper!.RenderCount);
        Assert.Equal(3, host.LastFrameMemoHitCount);
        Assert.True(host.StyleInvalidationStats.SubtreeCacheHits >= 3L);

        // 4. ResetStyleInvalidationStats() resets SubtreeCacheHits to 0 while keeping MemoizedSubtreeHitCount monotonic,
        //    and CompletePaletteOnlyRedraw() is a strict no-op when non-palette rebuild work is coalesced!
        long lifetimeHitsBeforeReset = host.MemoizedSubtreeHitCount;
        host.ResetStyleInvalidationStats();
        Assert.Equal(0L, host.StyleInvalidationStats.SubtreeCacheHits);
        Assert.Equal(lifetimeHitsBeforeReset, host.MemoizedSubtreeHitCount);

        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.PaletteOnly | StyleImpact.Layout);
        Assert.False(host.NeedsPaletteRedraw);
        host.CompletePaletteOnlyRedraw();
        Assert.Equal(0L, host.StyleInvalidationStats.PaintPasses);
        Assert.Equal(StyleImpact.PaletteOnly | StyleImpact.Layout, host.PendingStyleImpact);

        // 5. ComponentHost.Clear() resets PendingStyleImpact while preserving ActiveStyleProvider.
        host.Clear();
        Assert.Equal(StyleImpact.None, host.PendingStyleImpact);
        Assert.False(host.NeedsPaletteRedraw);
        Assert.Same(pV2SameRulesDiffPalette, host.ActiveStyleProvider);
    }

    [Fact]
    public void A9b_MF6_SelectiveInvalidationPreservesCleanSiblingsAndFallsBackConservativelyWhenIncomplete()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new SelectiveInvalidationRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.CleanSibling!.RenderCount);
        Assert.Equal(1, root.StyledChild!.RenderCount);
        Assert.Equal(1, root.AncestorWrapper!.RenderCount);

        // 1. Selective Glass -> Compact invalidation:
        //    StyledChild + AncestorWrapper (via Meter descendant) rebuild, while CleanSibling HITS MEMOIZATION!
        host.ResetStyleInvalidationStats();
        host.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
        Assert.True(host.HasDirtyComponents);
        Assert.True(host.NeedsLayoutSolve);
        Assert.True(host.NeedsTextRemeasure);
        Assert.True(host.StyleInvalidationStats.InvalidatedSubtrees >= 2L);
        Assert.True(host.StyleInvalidationStats.PreservedCleanSubtrees >= 1L);
        Assert.Equal(0L, host.StyleInvalidationStats.ConservativeFallbackInvalidations);

        StyleInvalidationWorkPlan plan = host.ConsumeStyleInvalidationWork();
        Assert.True(plan.RequiresSubtreeRebuild);
        Assert.True(plan.RequiresLayoutSolve);
        Assert.True(plan.RequiresTextRemeasure);
        Assert.False(plan.RequiresPaletteSwapOnly);
        Assert.Equal(StyleImpact.None, host.PendingStyleImpact);

        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();
        host.RecordLayoutSolve(textRemeasured: true);
        host.RecordPaintPass();

        Assert.Equal(1, root.CleanSibling.RenderCount); // Clean sibling PRESERVED via memo hit!
        Assert.Equal(2, root.StyledChild.RenderCount);  // Styled child rebuilt!
        Assert.Equal(2, root.AncestorWrapper.RenderCount); // Cached ancestor re-entered for dirty Meter (DirtyDescendant, NOT overcounted as StyleVersion)!
        Assert.Equal(2L, host.StyleInvalidationStats.InvalidatedSubtrees); // StyledChild + Meter only (not AncestorWrapper)
        Assert.Equal(2L, host.StyleInvalidationStats.StyleVersionInvalidationMisses); // Exact 1:1 with style-dirty leaves (StyledChild + Meter)
        Assert.Equal(1L, host.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(1L, host.StyleInvalidationStats.TextRemeasures);
        Assert.Equal(1L, host.StyleInvalidationStats.PaintPasses);

        // 2. Conservative fallback on depth-8 scope overflow (CachedStyleScopeChain.Overflowed rejects memoization AND flags StyleDependencyIncomplete):
        root.TriggerDepthOverflow = true;
        host.BeginRenderFrame();
        FrameBuilder fbOvf1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbOvf1, rootId);
        host.PruneUnvisitedChildren();
        int ovfRenderCount1 = root.StyledChild.RenderCount;

        // Next frame under depth-8 overflow MUST conservatively miss memoization (cannot prove scopes 9+ didn't change) while CleanSibling hits memo!
        host.BeginRenderFrame();
        FrameBuilder fbOvf2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fbOvf2, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(ovfRenderCount1 + 1, root.StyledChild.RenderCount);
        Assert.Equal(1, root.CleanSibling.RenderCount);
        root.TriggerDepthOverflow = false;

        // 3. Conservative fallback on explicit MarkStyleDependencyIncomplete():
        host.MarkStyleDependencyIncomplete();
        host.ResetStyleInvalidationStats();
        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.Paint);
        Assert.True(host.StyleInvalidationStats.ConservativeFallbackInvalidations >= 1L);
        host.BeginRenderFrame();
        FrameBuilder fb3 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref fb3, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(2, root.CleanSibling.RenderCount); // Clean sibling conservatively rebuilt!

        // 4. Bidirectional null <-> non-null non-palette attach + null -> PaletteOnly -> styled deferred catch-up!
        var unstyledHost = new ComponentHost();
        var unstyledRoot = new SelectiveInvalidationRoot();
        ComponentId unstyledRootId = unstyledHost.MountRoot(unstyledRoot);
        unstyledHost.BeginRenderFrame();
        FrameBuilder fbu1 = arena.BeginFrame(800f, 600f, 1f, in snap, unstyledHost);
        unstyledHost.RenderRoot(ref fbu1, unstyledRootId);
        unstyledHost.PruneUnvisitedChildren();
        Assert.Equal(8f, arena.ActiveNodes[(int)unstyledRoot.StyledChild!.ButtonNodeIndex].Style.Padding.Top);

        // null -> PaletteOnly provider (0 rules, palette override only): 0 dirty marks, 100% memo hits!
        ImmutableStyleProvider paletteOnlyProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("PaletteOnly"),
            "PaletteOnly",
            1u,
            rules: [],
            lightPaletteOverride: ThemePalettes.Light);
        StyleImpact nullToPaletteImp = unstyledHost.SwitchStyleProvider(paletteOnlyProvider);
        Assert.Equal(StyleImpact.PaletteOnly, nullToPaletteImp);
        Assert.False(unstyledHost.HasDirtyComponents);

        // PaletteOnly -> Compact: deferred incomplete catch-up ensures previously null-fast-path 2-arg Button is NOT stranded!
        unstyledHost.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Paint);
        Assert.True(unstyledHost.HasDirtyComponents);
        unstyledHost.BeginRenderFrame();
        FrameBuilder fbu2 = arena.BeginFrame(800f, 600f, 1f, in snap, unstyledHost);
        unstyledHost.RenderRoot(ref fbu2, unstyledRootId);
        unstyledHost.PruneUnvisitedChildren();
        Assert.Equal(120f, arena.ActiveNodes[(int)unstyledRoot.StyledChild.ButtonNodeIndex].Style.Width.Value);

        // Compact (non-null) -> null: conservatively invalidates and restores M15 unstyled Button defaults (padding 8/14, width Auto)!
        unstyledHost.AttachStyleProvider(null, StyleImpact.Layout | StyleImpact.Paint);
        Assert.True(unstyledHost.HasDirtyComponents);
        unstyledHost.BeginRenderFrame();
        FrameBuilder fbu3 = arena.BeginFrame(800f, 600f, 1f, in snap, unstyledHost);
        unstyledHost.RenderRoot(ref fbu3, unstyledRootId);
        unstyledHost.PruneUnvisitedChildren();
        Assert.Equal(8f, arena.ActiveNodes[(int)unstyledRoot.StyledChild.ButtonNodeIndex].Style.Padding.Top);
        Assert.Equal(14f, arena.ActiveNodes[(int)unstyledRoot.StyledChild.ButtonNodeIndex].Style.Padding.Left);
        Assert.Equal(DimensionUnit.Auto, arena.ActiveNodes[(int)unstyledRoot.StyledChild.ButtonNodeIndex].Style.Width.Unit);

        // 5. Unstyled-only tree (0 style-dependent slots) does NOT leave PendingStyleImpact stuck on Paint/Layout!
        var pureCleanHost = new ComponentHost();
        pureCleanHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var pureCleanRoot = new CleanStaticSibling();
        ComponentId pureCleanId = pureCleanHost.MountRoot(pureCleanRoot);
        pureCleanHost.BeginRenderFrame();
        FrameBuilder fpc = arena.BeginFrame(800f, 600f, 1f, in snap, pureCleanHost);
        pureCleanHost.RenderRoot(ref fpc, pureCleanId);
        pureCleanHost.PruneUnvisitedChildren();
        _ = pureCleanHost.ConsumeStyleInvalidationWork();

        pureCleanHost.InvalidateStyles(pureCleanHost.StyleVersion + 1u, StyleImpact.Layout | StyleImpact.Paint);
        Assert.False(pureCleanHost.HasDirtyComponents);
        Assert.Equal(StyleImpact.None, pureCleanHost.PendingStyleImpact);
    }

    [Fact]
    public void A9b_MF8_Portable_ZeroGcSteadyStateContextScopesMemoAndInvalidation()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new SelectiveInvalidationRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Warmup.
        for (int w = 0; w < 8; w++)
        {
            RunSteadyStateStep(arena, host, rootId, in snap, w);
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunSteadyStateStep(arena, host, rootId, in snap, i);
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
    }

    private static void RunSteadyStateStep(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        in InteractionSnapshot snap,
        int step)
    {
        host.InvalidateStyles(host.StyleVersion, StyleImpact.None);
        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.PaletteOnly);
        host.CompletePaletteOnlyRedraw();

        if ((step & 7) == 0)
        {
            IStyleProvider next = (step & 8) == 0 ? M16FakeStyleProviders.Compact : M16FakeStyleProviders.Glass;
            host.AttachStyleProvider(next, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            _ = host.ConsumeStyleInvalidationWork();
            host.RecordLayoutSolve(textRemeasured: true);
            host.RecordPaintPass();
        }

        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        using (StyleScopeHandle outer = fb.PushStyleScope(EditorScope))
        {
            StyleScopeChain captured = fb.CaptureStyleScopeChain();
            using StyleScopeHandle isolated = fb.EnterStyleScopeChain(in captured);
            host.RenderRoot(ref fb, rootId);
        }

        host.PruneUnvisitedChildren();
    }

    private sealed class R1PlainLeaf : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Box(Ravia.Style.Default, b.OwnerId.Value, 1u);
        }
    }

    private sealed class R1SlotCard : RaviaComponent
    {
        public RenderFragment ChildContent { get; set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            ChildContent.Invoke(ref b, itemKey: 1u);
            b.CloseCol();
        }
    }

    private sealed class R1OuterWrapper : RaviaComponent
    {
        public RenderFragment ChildContent { get; set; }
        public R1SlotCard? Card { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1SlotCard? card, out ComponentId cardId))
            {
                card = new R1SlotCard();
                cardId = b.MountChild(b.OwnerId, 1u, 1u, card);
            }

            Card = card;
            card.ChildContent = ChildContent;
            b.RenderChild(card, cardId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class R1PageRoot(bool nestedWrapper) : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public R1PlainLeaf? Leaf { get; private set; }
        public ComponentId LeafId { get; private set; }
        public R1SlotCard? DirectCard { get; private set; }
        public R1OuterWrapper? Outer { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);

            var frag = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (R1PageRoot)o;
                if (!fb.TryGetChild(ownerId, 10u, 10u, out R1PlainLeaf? leaf, out ComponentId leafId))
                {
                    leaf = new R1PlainLeaf();
                    leafId = fb.MountChild(ownerId, 10u, 10u, leaf);
                }

                self.Leaf = leaf;
                self.LeafId = leafId;
                fb.RenderChild(leaf, leafId, paramsChanged: false);
            });

            if (!nestedWrapper)
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1SlotCard? card, out ComponentId cardId))
                {
                    card = new R1SlotCard();
                    cardId = b.MountChild(b.OwnerId, 1u, 1u, card);
                }

                DirectCard = card;
                card.ChildContent = frag;
                b.RenderChild(card, cardId, paramsChanged: false);
            }
            else
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1OuterWrapper? outer, out ComponentId outerId))
                {
                    outer = new R1OuterWrapper();
                    outerId = b.MountChild(b.OwnerId, 1u, 1u, outer);
                }

                Outer = outer;
                outer.ChildContent = frag;
                b.RenderChild(outer, outerId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class R1AppHostRoot(bool nestedWrapper) : RaviaComponent
    {
        public R1PageRoot? Page { get; private set; }
        public ComponentId PageId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1PageRoot? page, out ComponentId pageId))
            {
                page = new R1PageRoot(nestedWrapper);
                pageId = b.MountChild(b.OwnerId, 1u, 1u, page);
            }

            Page = page;
            PageId = pageId;
            b.RenderChild(page, pageId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewR1_SlottedChildDoesNotDisableAncestorMemoization()
    {
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;

        // 1. Direct wrapper: AppHost -> Page -> Card -> Leaf (zero styling).
        //    Page owns Leaf, so Page's memoized slice is self-contained and renders ONCE across 10 clean frames!
        var host1 = new ComponentHost();
        var app1 = new R1AppHostRoot(nestedWrapper: false);
        ComponentId app1Id = host1.MountRoot(app1);

        for (int f = 0; f < 10; f++)
        {
            host1.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host1);
            host1.RenderRoot(ref fb, app1Id);
            host1.PruneUnvisitedChildren();
        }

        Assert.NotNull(app1.Page);
        Assert.NotNull(app1.Page!.Leaf);
        Assert.Equal(1, app1.Page.RenderCount);
        Assert.Equal(1, app1.Page.DirectCard!.RenderCount);
        Assert.Equal(1, app1.Page.Leaf!.RenderCount);
        Assert.True(host1.IsMounted(app1.Page.LeafId));

        // 2. Multi-level wrapper: AppHost -> Page -> Outer -> Card -> Leaf.
        //    Page still renders ONCE across 10 clean frames, Leaf stays mounted; when Page dirties,
        //    both Outer and Card stay unskippable so Leaf is still visited and never pruned!
        var host2 = new ComponentHost();
        var app2 = new R1AppHostRoot(nestedWrapper: true);
        ComponentId app2Id = host2.MountRoot(app2);

        for (int f = 0; f < 10; f++)
        {
            host2.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host2);
            host2.RenderRoot(ref fb, app2Id);
            host2.PruneUnvisitedChildren();
        }

        Assert.Equal(1, app2.Page!.RenderCount);
        Assert.True(host2.IsMounted(app2.Page.LeafId));

        // Dirty Page (ancestor owner of Leaf): Outer and Card must NOT be skipped, keeping Leaf mounted!
        host2.MarkComponentDirty(app2.PageId);
        host2.BeginRenderFrame();
        FrameBuilder fbDirty = arena.BeginFrame(800f, 600f, 1f, in snap, host2);
        host2.RenderRoot(ref fbDirty, app2Id);
        host2.PruneUnvisitedChildren();
        Assert.Equal(2, app2.Page.RenderCount);
        Assert.Equal(2, app2.Page.Outer!.RenderCount);
        Assert.Equal(2, app2.Page.Outer.Card!.RenderCount);
        Assert.True(host2.IsMounted(app2.Page.LeafId));
    }

    private sealed class R9ButtonProbeComponent(StyleOverride ov) : RaviaComponent
    {
        public uint SpanBtnIdx { get; private set; }
        public uint InterpBtnIdx { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            SpanBtnIdx = b.Button("Hi"u8, 10u, in ov);
            InterpBtnIdx = b.Button($"Hi {42}", 11u, in ov);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewR9_StyledButtonCopiesLabelTypographyNodeExtWithoutCursorOrAspectRatio()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot snap = default;

        StyleOverride ov = StyleOverride.Empty
            .WithLetterSpacing(1.6f)
            .WithFontFamilyId(3)
            .WithCursor(CursorStyle.Pointer)
            .WithAspectRatio(2f);

        var probe = new R9ButtonProbeComponent(ov);
        ComponentId rootId = host.MountRoot(probe);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        // Span overload: label is the first child of SpanBtnIdx.
        uint spanLabelIdx = arena.ActiveNodes[(int)probe.SpanBtnIdx].FirstChildIndex;
        Assert.Equal(ElementKind.Text, arena.ActiveNodes[(int)spanLabelIdx].Kind);
        Assert.True(arena.TryGetNodeExt(spanLabelIdx, out NodeExt spanLabelExt));
        Assert.Equal((ushort)3, spanLabelExt.FontFamilyId);
        Assert.Equal(1.6f, spanLabelExt.LetterSpacingPx, precision: 3);
        Assert.Equal(CursorStyle.Auto, spanLabelExt.CursorStyle);
        Assert.False(spanLabelExt.HasCustomAspectRatio);

        // Interpolated handler overload: label is the first child of InterpBtnIdx.
        uint interpLabelIdx = arena.ActiveNodes[(int)probe.InterpBtnIdx].FirstChildIndex;
        Assert.Equal(ElementKind.Text, arena.ActiveNodes[(int)interpLabelIdx].Kind);
        Assert.True(arena.TryGetNodeExt(interpLabelIdx, out NodeExt interpLabelExt));
        Assert.Equal((ushort)3, interpLabelExt.FontFamilyId);
        Assert.Equal(1.6f, interpLabelExt.LetterSpacingPx, precision: 3);
        Assert.Equal(CursorStyle.Auto, interpLabelExt.CursorStyle);
        Assert.False(interpLabelExt.HasCustomAspectRatio);
    }

    private sealed class R4DescendantOwner : RaviaComponent
    {
        public Action<RenderFragment>? RegisterFragment { get; set; }
        public R1PlainLeaf? Grandchild { get; private set; }
        public ComponentId GrandchildId { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Box(Ravia.Style.Default, b.OwnerId.Value, 1u);
            RegisterFragment?.Invoke(new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (R4DescendantOwner)o;
                if (!fb.TryGetChild(ownerId, 20u, 20u, out R1PlainLeaf? grand, out ComponentId grandId))
                {
                    grand = new R1PlainLeaf();
                    grandId = fb.MountChild(ownerId, 20u, 20u, grand);
                }

                self.Grandchild = grand;
                self.GrandchildId = grandId;
                fb.RenderChild(grand, grandId, paramsChanged: false);
            }));
        }
    }

    private sealed class R4AncestorInvokingDescendantFragment : RaviaComponent
    {
        private RenderFragment _descendantFragment;
        public R4DescendantOwner? Child { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R4DescendantOwner? child, out ComponentId childId))
            {
                child = new R4DescendantOwner { RegisterFragment = f => _descendantFragment = f };
                childId = b.MountChild(b.OwnerId, 1u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            _descendantFragment.Invoke(ref b, itemKey: 2u);

            b.CloseCol();
        }
    }

    private sealed class R4AppRoot : RaviaComponent
    {
        public R4AncestorInvokingDescendantFragment? Ancestor { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R4AncestorInvokingDescendantFragment? anc, out ComponentId ancId))
            {
                anc = new R4AncestorInvokingDescendantFragment();
                ancId = b.MountChild(b.OwnerId, 1u, 1u, anc);
            }

            Ancestor = anc;
            b.RenderChild(anc, ancId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewRound2_R4_DescendantOwnedFragmentRenderedByAncestorStillMemoizes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new R4AppRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Render 10 clean frames: Ancestor invokes a fragment owned by its own descendant Child.
        // Because the escape slot equals Ancestor itself, Ancestor MUST memoize cleanly instead of rendering 10 times!
        for (int f = 0; f < 10; f++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        Assert.NotNull(root.Ancestor);
        Assert.NotNull(root.Ancestor!.Child);
        Assert.NotNull(root.Ancestor.Child!.Grandchild);
        // Baseline: Frame 1 mounts Child + Grandchild (after Child's render), Frame 2 settles Child's clean subtree,
        // and Frames 3..10 are 100% memo hits (2 renders total across 10 clean frames, never 10!).
        Assert.Equal(2, root.Ancestor.RenderCount);
        Assert.True(root.Ancestor.Child.RenderCount <= 2);
        Assert.Equal(1, root.Ancestor.Child.Grandchild!.RenderCount);
        Assert.True(host.IsMounted(root.Ancestor.Child.GrandchildId));
    }

    private sealed class ProfilerStyleMissRoot : RaviaComponent
    {
        public bool WrapInEditor { get; set; }
        public StyledLeaf? Leaf { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            using (StyleScopeHandle h = WrapInEditor ? b.PushStyleScope(EditorScope) : default)
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out StyledLeaf? leaf, out ComponentId leafId))
                {
                    leaf = new StyledLeaf();
                    leafId = b.MountChild(b.OwnerId, 1u, 1u, leaf);
                }

                Leaf = leaf;
                b.RenderChild(leaf, leafId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class StyledLeaf : RaviaComponent
    {
        public bool TruncateThisFrame { get; set; }
        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            if (TruncateThisFrame)
            {
                _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 10u);
                for (int i = 0; i < FrameArena.MaxNodes; i++)
                {
                    _ = b.Box(Ravia.Style.Default);
                }

                b.CloseCol();
                return;
            }

            _ = b.Button("Profiled"u8, key: 1u);
        }
    }

    [Fact]
    public void A9b_ProfilerClassifiesStyleVersionAndStyleScopeMemoizationMissesAccurately()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.SetDiagnosticsAttached(true); // Enables memo profiler ring buffer via standard public diagnostics seam.
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new ProfilerStyleMissRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Frame 1: FirstRender.
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();

        // Frame 2: Two coalesced non-palette style switches before render (Glass -> Default -> Compact)
        //          must STILL attribute to MemoizationMissReason.StyleVersion (NOT DirtyState!).
        host.AttachStyleProvider(M16FakeStyleProviders.Default, StyleImpact.Layout | StyleImpact.Paint);
        host.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Paint);
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();

        // Frame 3: Move into EditorScope => MemoizationMissReason.StyleScope (NOT ArenaEvicted!).
        root.WrapInEditor = true;
        host.BeginRenderFrame();
        FrameBuilder fb3 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb3, rootId);
        host.PruneUnvisitedChildren();

        // Frame 4: PaletteOnly invalidation followed by explicit StateHasChanged => MemoizationMissReason.DirtyState (NOT ThemeEpoch or StyleVersion!).
        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.PaletteOnly);
        host.CompletePaletteOnlyRedraw();
        root.Leaf!.TriggerDirty();
        host.BeginRenderFrame();
        FrameBuilder fb4 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb4, rootId);
        host.PruneUnvisitedChildren();

        // Frame 5-6: Truncated child (CachedArenaGeneration == 0) re-rendering with no style/scope change
        //            must report MemoizationMissReason.ArenaEvicted (NOT StyleVersion/StyleScope) and 0 style miss increments!
        root.Leaf.TruncateThisFrame = true;
        root.Leaf.TriggerDirty();
        host.BeginRenderFrame();
        FrameBuilder fb5 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb5, rootId);
        host.PruneUnvisitedChildren();

        root.Leaf.TruncateThisFrame = false;
        host.ResetStyleInvalidationStats();
        host.BeginRenderFrame();
        FrameBuilder fb6 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb6, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(0L, host.StyleInvalidationStats.StyleVersionInvalidationMisses);
        Assert.Equal(0L, host.StyleInvalidationStats.StyleScopeInvalidationMisses);

        Span<MemoizationMissRecord> records = new MemoizationMissRecord[16];
        int count = host.CopyMemoMissRecords(records, sinceSequence: 0L, out _);
        Assert.Equal(6, count);
        Assert.Equal(MemoizationMissReason.FirstRender, records[0].Reason);
        Assert.Equal(MemoizationMissReason.StyleVersion, records[1].Reason);
        Assert.Equal(MemoizationMissReason.StyleScope, records[2].Reason);
        Assert.Equal(MemoizationMissReason.DirtyState, records[3].Reason);
        Assert.Equal(MemoizationMissReason.DirtyState, records[4].Reason);
        Assert.Equal(MemoizationMissReason.ArenaEvicted, records[5].Reason);
    }
}
