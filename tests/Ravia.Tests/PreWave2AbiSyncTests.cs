using System.Globalization;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Localization;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave2AbiSyncTests
{
    private sealed class RecordingTextMetricsProvider : ITextMetricsProvider
    {
        public int ExtendedHitTestCalls;
        public NodeLayoutExt LastLayoutExt;
        public bool LastAmbientRtl;
        public float LastLocalX;
        public float LastLocalY;
        public float LastContentWidth;

        public float MeasureCaretX(ReadOnlySpan<byte> utf8Text, int byteIndex, float fontSize, float lineHeight, ushort fontWeight, float dpiScale) => byteIndex * 8f;
        public int HitTestX(ReadOnlySpan<byte> utf8Text, float logicalX, float fontSize, float lineHeight, ushort fontWeight, float dpiScale) => Math.Clamp((int)(logicalX / 8f), 0, utf8Text.Length);

        public TextHitTestExtResult HitTestTextExt(
            ReadOnlySpan<byte> utf8Text,
            in NodeExt ext,
            bool hasExt,
            ReadOnlySpan<RichTextSpan> spans,
            float logicalX,
            float logicalY,
            float maxWidthLogical,
            float fontSize,
            float lineHeight,
            ushort fontWeight,
            bool noWrap,
            float dpiScale,
            float osTextScale,
            in NodeLayoutExt layoutExt,
            bool ambientRtl)
        {
            ExtendedHitTestCalls++;
            LastLayoutExt = layoutExt;
            LastAmbientRtl = ambientRtl;
            LastLocalX = logicalX;
            LastLocalY = logicalY;
            LastContentWidth = maxWidthLogical;
            return new TextHitTestExtResult(0, spans.Length > 0 ? 0 : -1, spans.Length > 0 ? spans[0].LinkId : (ushort)0);
        }
    }

    private sealed class MockCompiledLocalization : RaviaCompiledLocalizationBase
    {
        private static readonly string[] Locales = ["en", "ar", "he"];
        private static readonly CultureInfo?[] Cache = new CultureInfo?[3];

        public MockCompiledLocalization(string defaultCulture = "en")
            : base(defaultCulture, Locales, Cache)
        {
        }

        public MockCompiledLocalization(ILocalization shared)
            : base(shared, Locales, Cache)
        {
        }

        protected override bool TryGetStaticString(int localeIndex, string key, out string value)
        {
            value = key;
            return true;
        }

        protected override bool TryGetStaticUtf8(int localeIndex, string key, out ReadOnlySpan<byte> utf8)
        {
            utf8 = "ok"u8;
            return true;
        }
    }

    private sealed class LeafMemoChild : RaviaComponent
    {
        public int RenderCount;
        public bool LastObservedIsRtl;
        public TextDirection LastObservedScoped;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastObservedIsRtl = b.IsRtl;
            LastObservedScoped = b.ScopedDirection;
            uint idx = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) }, selfId.Value, 1u);
            b.ApplyStyleOverrideLayout(idx, StyleOverride.Empty.WithBorderBottom(2f));
        }
    }

    private sealed class DirectionMemoRoot : RaviaComponent
    {
        public TextDirection ChildWrapDirection = TextDirection.Inherit;
        public LeafMemoChild? MountedChild;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(100f) }, selfId.Value, 1u);
            using (b.PushDirection(ChildWrapDirection))
            {
                if (!b.TryGetChild(selfId, 10u, 1u, out LeafMemoChild? child, out ComponentId childId))
                {
                    child = new LeafMemoChild();
                    childId = b.MountChild(selfId, 10u, 1u, child);
                }

                MountedChild = child;
                b.RenderChild(child, childId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class ThrowingScopedChild : RaviaComponent
    {
        public bool ShouldThrow = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(TextDirection.Rtl))
            {
                uint tmp = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) }, selfId.Value, 1u);
                b.ApplyStyleOverrideLayout(tmp, StyleOverride.Empty.WithBorderTop(6f));
                if (ShouldThrow)
                {
                    throw new InvalidOperationException("Simulated fault inside PushDirection(Rtl).");
                }
            }
        }
    }

    private sealed class WrapperComponentsLayoutRoot : RaviaComponent
    {
        public bool FaultChild = true;
        public uint HeroNodeIndex = ElementNode.NoneIndex;
        public uint BoundaryNodeIndex = ElementNode.NoneIndex;
        public uint PresenceNodeIndex = ElementNode.NoneIndex;
        public bool ObservedIsRtlAfterBoundary;
        public TextDirection ObservedScopedAfterBoundary;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // 1. <Hero> with layout-only StyleOverride (Mask == None, LayoutPatch.HasAny == true).
            if (!b.TryGetChild(selfId, 1u, 1u, out Hero? hero, out ComponentId heroId))
            {
                hero = new Hero();
                heroId = b.MountChild(selfId, 1u, 1u, hero);
            }

            HeroNodeIndex = b.NodeCount;
            hero.Key = new HeroKey(77u);
            hero.Style = StyleOverride.Empty.WithBorderBottom(3f).WithTextDirection(TextDirection.Rtl);
            hero.ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                _ = fb.Box(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) }, ownerId.Value, 10u));
            b.RenderChild(hero, heroId, paramsChanged: true);

            // 2. <ErrorBoundary> with layout-only StyleOverride catching a fault inside PushDirection(Rtl).
            if (!b.TryGetChild(selfId, 2u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 2u, 1u, eb);
            }

            BoundaryNodeIndex = b.NodeCount;
            eb.Style = StyleOverride.Empty.WithBorderTop(4f).WithTextDirection(TextDirection.Rtl);
            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (WrapperComponentsLayoutRoot)owner;
                if (!fb.TryGetChild(ownerId, 21u, 1u, out ThrowingScopedChild? child, out ComponentId childId))
                {
                    child = new ThrowingScopedChild();
                    childId = fb.MountChild(ownerId, 21u, 1u, child);
                }

                child.ShouldThrow = self.FaultChild;
                fb.RenderChild(child, childId, paramsChanged: true);
            });
            eb.ErrorContent = new RenderFragment<Exception>(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in Exception _) =>
                _ = fb.Box(Style.Default with { Width = Dimension.Px(30f), Height = Dimension.Px(10f) }, ownerId.Value, 22u));
            b.RenderChild(eb, ebId, paramsChanged: true);
            ObservedIsRtlAfterBoundary = b.IsRtl;
            ObservedScopedAfterBoundary = b.ScopedDirection;

            // 3. <AnimatedPresence> with layout-only StyleOverride.
            if (!b.TryGetChild(selfId, 3u, 1u, out AnimatedPresence? presence, out ComponentId presenceId))
            {
                presence = new AnimatedPresence();
                presenceId = b.MountChild(selfId, 3u, 1u, presence);
            }

            PresenceNodeIndex = b.NodeCount;
            presence.Visible = true;
            presence.Style = StyleOverride.Empty.WithBorderLeft(5f).WithTextDirection(TextDirection.Rtl);
            presence.ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                _ = fb.Box(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) }, ownerId.Value, 30u));
            b.RenderChild(presence, presenceId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class ZeroGcAllOpsRoot : RaviaComponent
    {
        private static readonly StyleOverride BaseBorder = StyleOverride.Empty.WithBorderWidth(1f);
        private static readonly StyleOverride BottomAccent = StyleOverride.Empty.WithBorderBottom(3f);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // 1. Memoized child copy.
            if (!b.TryGetChild(selfId, 10u, 1u, out LeafMemoChild? memo, out ComponentId memoId))
            {
                memo = new LeafMemoChild();
                memoId = b.MountChild(selfId, 10u, 1u, memo);
            }

            using (b.PushDirection(TextDirection.Ltr))
            {
                b.RenderChild(memo, memoId, paramsChanged: false);
            }

            // 2. Live <Directionality> + AttachNodeLayoutExt + ApplyStyleOverrideLayout + StyleOverride.Merge.
            if (!b.TryGetChild(selfId, 20u, 1u, out Directionality? dirComp, out ComponentId dirId))
            {
                dirComp = new Directionality();
                dirId = b.MountChild(selfId, 20u, 1u, dirComp);
            }

            dirComp.Direction = TextDirection.Rtl;
            dirComp.ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                uint n1 = fb.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(20f) }, ownerId.Value, 50u);
                NodeLayoutExt rawExt = NodeLayoutExt.FromBorderWidths(1f, 2f, 3f, 4f);
                fb.AttachNodeLayoutExt(n1, in rawExt);

                uint n2 = fb.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(20f), BorderWidth = 1f }, ownerId.Value, 51u);
                StyleOverride merged = StyleOverride.Merge(in BaseBorder, in BottomAccent);
                fb.ApplyStyleOverrideLayout(n2, in merged);
            });
            b.RenderChild(dirComp, dirId, paramsChanged: false, forceRender: true);

            b.CloseCol();
        }
    }

    private sealed class SelectionPerSideBorderRoot : RaviaComponent
    {
        public uint TextNodeIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.BeginSelectionArea(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(100f) }, selfId.Value, 1u);
            using (b.PushDirection(TextDirection.Rtl))
            {
                TextNodeIndex = b.Text(
                    Style.Default with
                    {
                        Width = Dimension.Px(200f),
                        Height = Dimension.Px(40f),
                        Padding = new Edges(2f, 4f, 2f, 6f),
                    },
                    "abcde"u8,
                    selfId.Value,
                    2u);
                b.ApplyStyleOverrideLayout(TextNodeIndex, StyleOverride.Empty.WithBorderSides(top: 3f, right: 5f, bottom: 1f, left: 10f));
            }

            b.EndSelectionArea();
        }
    }

    private sealed class DeclarativeDirectionalityRoot : RaviaComponent
    {
        public TextDirection ScopeDir = TextDirection.Rtl;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f) }, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 20u, 1u, out Directionality? dirComp, out ComponentId dirId))
            {
                dirComp = new Directionality();
                dirId = b.MountChild(selfId, 20u, 1u, dirComp);
            }

            bool changed = dirComp.Direction != ScopeDir;
            dirComp.Direction = ScopeDir;
            dirComp.ChildContent = new RenderFragment(this, selfId, static (object target, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey) =>
            {
                _ = target;
                _ = scopeKey;
                _ = fb.Text(Style.Default with { FontSize = 14f }, "hello"u8, ownerId.Value, 99u);
            });
            b.RenderChild(dirComp, dirId, changed);
            b.CloseCol();
        }
    }

    [Fact]
    public unsafe void AbiSizesOffsetsAndArenaSections_MatchRustSpec()
    {
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(212, sizeof(Style));
        Assert.Equal(32, sizeof(NodeExt));
        Assert.Equal(32, sizeof(NodeEffectExt));
        Assert.Equal(12, sizeof(NodeLayoutExt));
        Assert.Equal(16, sizeof(NodeLayoutPatch));
        Assert.Equal(280, sizeof(FramePacket));

        Assert.Equal((nint)0, Marshal.OffsetOf<NodeLayoutExt>(nameof(NodeLayoutExt.Flags)));
        Assert.Equal((nint)4, Marshal.OffsetOf<NodeLayoutExt>(nameof(NodeLayoutExt.BorderTopPx16)));
        Assert.Equal((nint)6, Marshal.OffsetOf<NodeLayoutExt>(nameof(NodeLayoutExt.BorderRightPx16)));
        Assert.Equal((nint)8, Marshal.OffsetOf<NodeLayoutExt>(nameof(NodeLayoutExt.BorderBottomPx16)));
        Assert.Equal((nint)10, Marshal.OffsetOf<NodeLayoutExt>(nameof(NodeLayoutExt.BorderLeftPx16)));
        Assert.Equal((nint)208, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeLayoutExts)));

        Assert.Equal(0, FrameArena.NodeLayoutExtsSectionOffset % 64);
        Assert.Equal(0, FrameArena.NodeLayoutExtsSectionBytes % 64);
        Assert.Equal(0, FrameArena.Utf8SectionOffset % 64);
        Assert.Equal(1_695_232, FrameArena.NodeLayoutExtsSectionOffset);
        Assert.Equal(49_152, FrameArena.NodeLayoutExtsSectionBytes);
        Assert.Equal(1_778_688, FrameArena.Utf8SectionOffset);
        Assert.Equal(318_464, FrameArena.Utf8CapacityBytes);
    }

    [Fact]
    public void NodeLayoutExt_Q12_4_EncodingDecodingEqualityAndResolveBorders()
    {
        Assert.Equal((ushort)0, NodeLayoutExt.EncodePx16(0f));
        Assert.Equal((ushort)0, NodeLayoutExt.EncodePx16(-3f));
        Assert.Equal((ushort)0, NodeLayoutExt.EncodePx16(float.NaN));
        Assert.Equal((ushort)0, NodeLayoutExt.EncodePx16(float.NegativeInfinity));
        Assert.Equal((ushort)0, NodeLayoutExt.EncodePx16(float.PositiveInfinity));
        Assert.Equal((ushort)1, NodeLayoutExt.EncodePx16(0.03125f));
        Assert.Equal((ushort)3, NodeLayoutExt.EncodePx16(0.15625f));
        Assert.Equal((ushort)4, NodeLayoutExt.EncodePx16(0.25f));
        Assert.Equal((ushort)8, NodeLayoutExt.EncodePx16(0.5f));
        Assert.Equal((ushort)24, NodeLayoutExt.EncodePx16(1.5f));
        Assert.Equal((ushort)64, NodeLayoutExt.EncodePx16(4f));
        Assert.Equal(ushort.MaxValue, NodeLayoutExt.EncodePx16(NodeLayoutExt.MaxBorderPx16));
        Assert.Equal(ushort.MaxValue, NodeLayoutExt.EncodePx16(9999f));
        Assert.Equal(1.5f, NodeLayoutExt.DecodePx16(24), 5);

        NodeLayoutExt def = NodeLayoutExt.Default;
        Assert.True(def.IsDefault);
        def.ResolveBorderWidths(2f, out float t, out float r, out float bt, out float l);
        Assert.Equal((2f, 2f, 2f, 2f), (t, r, bt, l));

        NodeLayoutExt perSide = NodeLayoutExt.FromBorderWidths(1f, 0.5f, 3f, 0f);
        perSide.TextDirection = TextDirection.Rtl;
        perSide.IsTextAlignPhysical = true;
        Assert.False(perSide.IsDefault);
        Assert.Equal(TextDirection.Rtl, perSide.TextDirection);
        Assert.True(perSide.IsTextAlignPhysical);
        Assert.True(perSide.HasPerSideBorders);
        perSide.ResolveBorderWidths(8f, out t, out r, out bt, out l);
        Assert.Equal((1f, 0.5f, 3f, 0f), (t, r, bt, l));

        NodeLayoutExt copy = perSide;
        Assert.True(perSide == copy);
        Assert.False(perSide != copy);
        Assert.Equal(perSide.GetHashCode(), copy.GetHashCode());
        Assert.True(perSide.Equals((object)copy));
        copy.BorderLeftPx16 = 16;
        Assert.True(perSide != copy);
    }

    [Fact]
    public void StyleOverride_LayoutPatchPrecedenceMergeChainingAndEquality()
    {
        // Layout-only StyleOverride (Mask == None) must NOT equal StyleOverride.None.
        StyleOverride bottomOnly = StyleOverride.Empty.WithBorderBottom(2f);
        Assert.True(bottomOnly.HasAny);
        Assert.True(bottomOnly.HasLayoutPatch);
        Assert.False(bottomOnly.Equals(StyleOverride.None));
        Assert.NotEqual(StyleOverride.None.GetHashCode(), bottomOnly.GetHashCode());

        // Chaining With* from StyleOverride.Fluent and StyleOverride.M6c preserves LayoutPatch.
        StyleOverride chained = StyleOverride.Empty
            .WithBorderBottom(2f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithOpacity(0.9f)
            .WithBlur(4f)
            .WithTextDirection(TextDirection.Rtl);
        Assert.True(chained.HasLayoutPatch);
        Assert.Equal(TextDirection.Rtl, chained.LayoutPatch.Direction);
        Assert.Equal(NodeLayoutExt.EncodePx16(2f), chained.LayoutPatch.BorderBottomPx16);

        // Chained WithBorderWidth(1f).WithBorderBottom(4f) seeds [1, 1, 4, 1].
        StyleOverride widthThenSide = StyleOverride.Empty.WithBorderWidth(1f).WithBorderBottom(4f);
        NodeLayoutExt target = NodeLayoutExt.FromBorderWidths(8f, 0f, 0f, 0f);
        widthThenSide.LayoutPatch.ApplyTo(ref target, baseUniformBorderWidth: 0f);
        target.ResolveBorderWidths(0f, out float t, out float r, out float bt, out float l);
        Assert.Equal((1f, 1f, 4f, 1f), (t, r, bt, l));

        // Direct 8-arg StyleOverride ctor (as emitted by B2 StyleCodeEmitter) canonicalizes identically.
        var directCtor = new StyleOverride(
            default(Style) with { BorderWidth = 1f },
            StyleOverrideMask.BorderWidth,
            default,
            default,
            default,
            gradientCleared: false,
            default,
            new NodeLayoutPatch
            {
                Mask = NodeLayoutPatchMask.BorderBottom,
                BorderBottomPx16 = NodeLayoutExt.EncodePx16(4f),
            });
        Assert.Equal(widthThenSide.LayoutPatch, directCtor.LayoutPatch);
        Assert.Equal(widthThenSide, directCtor);
        NodeLayoutExt directTarget = NodeLayoutExt.FromBorderWidths(8f, 0f, 0f, 0f);
        directCtor.LayoutPatch.ApplyTo(ref directTarget, baseUniformBorderWidth: 0f);
        directTarget.ResolveBorderWidths(0f, out t, out r, out bt, out l);
        Assert.Equal((1f, 1f, 4f, 1f), (t, r, bt, l));

        // Merge(WithBorderWidth(1f), WithBorderBottom(4f)) seeds [1, 1, 4, 1].
        StyleOverride mergedWToS = StyleOverride.Merge(
            StyleOverride.Empty.WithBorderWidth(1f),
            StyleOverride.Empty.WithBorderBottom(4f));
        NodeLayoutExt target2 = NodeLayoutExt.Default;
        mergedWToS.LayoutPatch.ApplyTo(ref target2, baseUniformBorderWidth: 2f);
        target2.ResolveBorderWidths(2f, out t, out r, out bt, out l);
        Assert.Equal((1f, 1f, 4f, 1f), (t, r, bt, l));

        // Merge(WithBorderBottom(4f), WithBorderWidth(2f)) clears per-side borders back to uniform 2f.
        StyleOverride mergedSToW = StyleOverride.Merge(
            StyleOverride.Empty.WithBorderBottom(4f),
            StyleOverride.Empty.WithBorderWidth(2f));
        NodeLayoutExt target3 = NodeLayoutExt.FromBorderWidths(0f, 0f, 4f, 0f);
        mergedSToW.LayoutPatch.ApplyTo(ref target3, baseUniformBorderWidth: 2f);
        Assert.False(target3.HasPerSideBorders);
        target3.ResolveBorderWidths(2f, out t, out r, out bt, out l);
        Assert.Equal((2f, 2f, 2f, 2f), (t, r, bt, l));

        // WithTextAlign(End, physical: true) followed by logical WithTextAlign(Start) clears TextAlignPhysical.
        StyleOverride physThenLogical = StyleOverride.Empty
            .WithTextAlign(TextAlign.End, physical: true)
            .WithTextAlign(TextAlign.Start);
        Assert.False(physThenLogical.LayoutPatch.IsTextAlignPhysical);
        Assert.Equal(TextAlign.Start, physThenLogical.NodeExt.Flags.HasFlag(NodeExtFlags.TextAlignEnd) ? TextAlign.End : TextAlign.Start);

        // Logical fluent edge/radius/border helpers flip cleanly between LTR and RTL.
        StyleOverride ltrEdges = StyleOverride.Empty
            .WithPaddingStart(12f, isRtl: false)
            .WithPaddingEnd(4f, isRtl: false)
            .WithMarginStart(8f, isRtl: false)
            .WithMarginEnd(2f, isRtl: false)
            .WithInsetStart(6f, isRtl: false)
            .WithInsetEnd(10f, isRtl: false)
            .WithRadiusStart(8f, isRtl: false)
            .WithRadiusEnd(2f, isRtl: false)
            .WithBorderStart(3f, isRtl: false)
            .WithBorderEnd(1f, isRtl: false);
        Assert.Equal(12f, ltrEdges.Values.Padding.Left);
        Assert.Equal(4f, ltrEdges.Values.Padding.Right);
        Assert.Equal(8f, ltrEdges.Values.Margin.Left);
        Assert.Equal(2f, ltrEdges.Values.Margin.Right);
        Assert.Equal(6f, ltrEdges.Values.Inset.Left);
        Assert.Equal(10f, ltrEdges.Values.Inset.Right);
        Assert.Equal(8f, ltrEdges.Values.BorderRadius.TopLeft);
        Assert.Equal(8f, ltrEdges.Values.BorderRadius.BottomLeft);
        Assert.Equal(2f, ltrEdges.Values.BorderRadius.TopRight);
        Assert.Equal(NodeLayoutExt.EncodePx16(3f), ltrEdges.LayoutPatch.BorderLeftPx16);
        Assert.Equal(NodeLayoutExt.EncodePx16(1f), ltrEdges.LayoutPatch.BorderRightPx16);

        StyleOverride rtlEdges = StyleOverride.Empty
            .WithPaddingStart(12f, isRtl: true)
            .WithMarginStart(8f, isRtl: true)
            .WithInsetStart(6f, isRtl: true)
            .WithRadiusStartStart(9f, isRtl: true)
            .WithRadiusStartEnd(5f, isRtl: true)
            .WithRadiusEndStart(7f, isRtl: true)
            .WithRadiusEndEnd(3f, isRtl: true)
            .WithBorderStart(3f, isRtl: true)
            .WithBorderX(2f)
            .WithBorderY(4f);
        Assert.Equal(12f, rtlEdges.Values.Padding.Right);
        Assert.Equal(8f, rtlEdges.Values.Margin.Right);
        Assert.Equal(6f, rtlEdges.Values.Inset.Right);
        Assert.Equal(9f, rtlEdges.Values.BorderRadius.TopRight);
        Assert.Equal(5f, rtlEdges.Values.BorderRadius.TopLeft);
        Assert.Equal(7f, rtlEdges.Values.BorderRadius.BottomRight);
        Assert.Equal(3f, rtlEdges.Values.BorderRadius.BottomLeft);
        Assert.Equal(NodeLayoutExt.EncodePx16(2f), rtlEdges.LayoutPatch.BorderLeftPx16);
        Assert.Equal(NodeLayoutExt.EncodePx16(4f), rtlEdges.LayoutPatch.BorderTopPx16);
    }

    [Fact]
    public void LocalizationCultureHelper_AndLocalizationIsRtl_StandaloneAndLinked()
    {
        Assert.False(LocalizationCultureHelper.IsRtlCulture((string?)null));
        Assert.False(LocalizationCultureHelper.IsRtlCulture(""));
        Assert.False(LocalizationCultureHelper.IsRtlCulture("en-US"));
        Assert.False(LocalizationCultureHelper.IsRtlCulture("pl-PL"));
        Assert.False(LocalizationCultureHelper.IsRtlCulture("ja-JP"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("ar"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("ar-SA"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("he-IL"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("iw"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("fa-IR"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("ur-PK"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("ckb-IQ"));
        Assert.True(LocalizationCultureHelper.IsRtlCulture("pa-Arab-PK"));
        Assert.False(LocalizationCultureHelper.IsRtlCulture("ar-Latn"));
        Assert.False(LocalizationCultureHelper.IsRtlCulture("az-Latn-AZ"));

        var loc = new RaviaLocalization("en");
        Assert.False(loc.IsRtl);
        Assert.True(loc.SetCulture("ar-EG"));
        Assert.True(loc.IsRtl);

        var standalone = new MockCompiledLocalization("he");
        Assert.True(standalone.IsRtl);
        Assert.True(standalone.SetCulture("en"));
        Assert.False(standalone.IsRtl);

        var linked = new MockCompiledLocalization(loc);
        Assert.True(linked.IsRtl);
        Assert.True(loc.SetCulture("en"));
        Assert.False(linked.IsRtl);
    }

    [Fact]
    public void FrameBuilder_PushDirection_SeedsNodeLayoutExt_HandlesDepthOverflow_AndDiagnosticsPreservesDefaultRtl()
    {
        using var arena = new FrameArena();
        uint initialEpoch = arena.DirectionEpoch;
        arena.SetDefaultRtl(true);
        Assert.NotEqual(initialEpoch, arena.DirectionEpoch);

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        Assert.True(b.IsRtl);
        Assert.Equal(TextDirection.Inherit, b.ScopedDirection);

        uint rootIdx = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), BorderWidth = 1f });
        Assert.False(arena.TryGetNodeLayoutExt(rootIdx, out NodeLayoutExt rootExt));
        Assert.Equal(TextDirection.Inherit, rootExt.TextDirection);

        uint ltrChildIdx;
        uint autoChildIdx;
        using (b.PushDirection(TextDirection.Ltr))
        {
            Assert.False(b.IsRtl);
            Assert.Equal(TextDirection.Ltr, b.ScopedDirection);
            ltrChildIdx = b.OpenCol(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f), BorderWidth = 1f });
            // Base BorderWidth=1f + WithBorderBottom(4f) seeds [1, 1, 4, 1].
            b.ApplyStyleOverrideLayout(ltrChildIdx, StyleOverride.Empty.WithBorderBottom(4f));

            using (b.PushDirection(TextDirection.Auto))
            {
                Assert.False(b.IsRtl);
                Assert.Equal(TextDirection.Auto, b.ScopedDirection);
                autoChildIdx = b.Text(Style.Default with { FontSize = 14f }, "مرحبا"u8);
            }

            b.CloseCol();
        }

        // Depth > 64 nesting must remain safe and pop cleanly.
        for (int i = 0; i < 70; i++)
        {
            _ = b.PushDirection(i % 2 == 0 ? TextDirection.Rtl : TextDirection.Ltr);
        }

        for (int i = 0; i < 70; i++)
        {
            b._state.PopDirection();
        }

        Assert.True(b.IsRtl);
        Assert.Equal(TextDirection.Inherit, b.ScopedDirection);
        b.CloseCol();

        Assert.True(arena.TryGetNodeLayoutExt(ltrChildIdx, out NodeLayoutExt ltrExt));
        Assert.Equal(TextDirection.Ltr, ltrExt.TextDirection);
        ltrExt.ResolveBorderWidths(1f, out float t, out float r, out float bt, out float l);
        Assert.Equal((1f, 1f, 4f, 1f), (t, r, bt, l));

        Assert.True(arena.TryGetNodeLayoutExt(autoChildIdx, out NodeLayoutExt autoExt));
        Assert.Equal(TextDirection.Auto, autoExt.TextDirection);

        // ResolveNodeDirectionAndBorders walks ancestor container direction for Auto/Inherit nodes:
        // autoChildIdx is inside an explicit PushDirection(Ltr) container inside an RTL root -> ambientRtl == false!
        arena.ResolveNodeDirectionAndBorders(autoChildIdx, out _, out bool autoAmbientRtl, out _, out _, out _, out _);
        Assert.False(autoAmbientRtl);

        // AttachNodeLayoutExt strips reserved high bits (>= bit 4) and preserves live Diagnostics overrides.
        NodeLayoutExt dirtyFlagsExt = new()
        {
            Flags = (NodeLayoutFlags)0xFFFF_FFF0u | NodeLayoutFlags.DirectionRtl | NodeLayoutFlags.HasPerSideBorders,
            BorderTopPx16 = NodeLayoutExt.EncodePx16(2f),
        };
        b.AttachNodeLayoutExt(rootIdx, in dirtyFlagsExt);
        Assert.True(arena.TryGetNodeLayoutExt(rootIdx, out NodeLayoutExt sanitizedRoot));
        Assert.Equal(NodeLayoutFlags.DirectionRtl | NodeLayoutFlags.HasPerSideBorders, sanitizedRoot.Flags);

        // Diagnostics overlay pass MUST keep FramePacketFlags.DefaultRtl intact while HUD nodes emit LTR.
        Assert.True(arena.BeginDiagnosticsOverlayPass(out FrameBuilder hudBuilder, out ArenaOverlayCheckpoint cp));
        Assert.False(hudBuilder.IsRtl);
        Assert.Equal(TextDirection.Ltr, hudBuilder.ScopedDirection);
        uint hudNodeIdx = hudBuilder.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(24f) });
        Assert.True(arena.TryGetNodeLayoutExt(hudNodeIdx, out NodeLayoutExt hudExt));
        Assert.Equal(TextDirection.Ltr, hudExt.TextDirection);

        FramePacket pkt = arena.BuildPacket();
        Assert.True((pkt.FrameFlags & FramePacketFlags.DefaultRtl) != 0);

        arena.RestoreOverlayCheckpoint(in cp);
        Assert.Equal(3u, arena.NodeCount);
    }

    [Fact]
    public void ComponentHost_DirectionOverride_Localization_DirectionEpoch_AndMemoizationTransitions()
    {
        using var arena = new FrameArena();
        var loc = new RaviaLocalization("en");
        var host = new ComponentHost { Localization = loc };
        var root = new DirectionMemoRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;

        // Frame 1: Root LTR, Inherit -> renders child once.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b1, rootId);
        Assert.Equal(1, root.MountedChild!.RenderCount);
        Assert.False(root.MountedChild.LastObservedIsRtl);
        Assert.Equal(TextDirection.Inherit, root.MountedChild.LastObservedScoped);
        uint epoch1 = arena.DirectionEpoch;
        Assert.Equal(0u, (uint)(arena.BuildPacket().FrameFlags & FramePacketFlags.DefaultRtl));

        // Frame 2: Steady-state LTR -> child memoizes (RenderCount stays 1), copies NodeLayoutExt per-side border.
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b2, rootId);
        Assert.Equal(1, root.MountedChild.RenderCount);
        Assert.Equal(epoch1, arena.DirectionEpoch);
        Assert.True(arena.TryGetNodeLayoutExt(1u, out NodeLayoutExt memoExt));
        Assert.True(memoExt.HasPerSideBorders);
        Assert.Equal(NodeLayoutExt.EncodePx16(2f), memoExt.BorderBottomPx16);

        // Frame 3: Root switches to RTL via ILocalization AND parent wraps child in PushDirection(Ltr).
        // Even though child's effective IsRtl is still false, ScopedDirection changed (Inherit -> Ltr),
        // so memoization MUST invalidate and seed TextDirection.Ltr into NodeLayoutExt!
        Assert.True(loc.SetCulture("ar"));
        root.ChildWrapDirection = TextDirection.Ltr;
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder b3 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b3, rootId);
        Assert.Equal(2, root.MountedChild.RenderCount);
        Assert.False(root.MountedChild.LastObservedIsRtl);
        Assert.Equal(TextDirection.Ltr, root.MountedChild.LastObservedScoped);
        Assert.True((arena.BuildPacket().FrameFlags & FramePacketFlags.DefaultRtl) != 0);
        Assert.True(arena.TryGetNodeLayoutExt(1u, out NodeLayoutExt ltrScopedExt));
        Assert.Equal(TextDirection.Ltr, ltrScopedExt.TextDirection);
        uint epochRtl = arena.DirectionEpoch;
        Assert.NotEqual(epoch1, epochRtl);

        // Frame 4 & 5: Steady-state RTL frames MUST keep DirectionEpoch constant (0 bumps — even right after BeginFrame!).
        for (int f = 0; f < 2; f++)
        {
            host.BeginRenderFrame();
            FrameBuilder bf = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            Assert.Equal(epochRtl, arena.DirectionEpoch);
            host.RenderRoot(ref bf, rootId);
            Assert.Equal(epochRtl, arena.DirectionEpoch);
            Assert.Equal(2, root.MountedChild.RenderCount);
        }

        // Switching PushDirection(Ltr) -> PushDirection(Auto) changes ScopedDirection while keeping IsRtl?
        // First switch root to LTR + Inherit -> Auto (IsRtl stays false, ScopedDirection flips Inherit -> Auto).
        Assert.True(loc.SetCulture("en"));
        root.ChildWrapDirection = TextDirection.Inherit;
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder bEn1 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref bEn1, rootId);
        int countBeforeAuto = root.MountedChild.RenderCount;

        root.ChildWrapDirection = TextDirection.Auto;
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder bEnAuto = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref bEnAuto, rootId);
        Assert.Equal(countBeforeAuto + 1, root.MountedChild.RenderCount);
        Assert.Equal(TextDirection.Auto, root.MountedChild.LastObservedScoped);

        // Standalone DefaultRtl memoization invalidation (Localization == null).
        using var arenaNoLoc = new FrameArena();
        var hostNoLoc = new ComponentHost();
        var rootNoLoc = new DirectionMemoRoot();
        ComponentId rootNoLocId = hostNoLoc.MountRoot(rootNoLoc);
        hostNoLoc.BeginRenderFrame();
        FrameBuilder bn1 = arenaNoLoc.BeginFrame(300f, 100f, 1f, in empty, hostNoLoc);
        hostNoLoc.RenderRoot(ref bn1, rootNoLocId);
        Assert.Equal(1, rootNoLoc.MountedChild!.RenderCount);

        arenaNoLoc.SetDefaultRtl(true);
        hostNoLoc.MarkComponentDirty(rootNoLocId);
        hostNoLoc.BeginRenderFrame();
        FrameBuilder bn2 = arenaNoLoc.BeginFrame(300f, 100f, 1f, in empty, hostNoLoc);
        hostNoLoc.RenderRoot(ref bn2, rootNoLocId);
        Assert.Equal(2, rootNoLoc.MountedChild.RenderCount);
        Assert.True(rootNoLoc.MountedChild.LastObservedIsRtl);

        // Restore Arabic culture on main host before DirectionOverride assertions.
        Assert.True(loc.SetCulture("ar"));
        host.BeginRenderFrame();
        FrameBuilder bRestoreAr = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref bRestoreAr, rootId);
        epochRtl = arena.DirectionEpoch;

        // DirectionOverride = Ltr overrides Arabic localization and marks root dirty automatically.
        host.DirectionOverride = TextDirection.Ltr;
        Assert.True(host.HasDirtyComponents);
        host.BeginRenderFrame();
        FrameBuilder b6 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b6, rootId);
        Assert.Equal(0u, (uint)(arena.BuildPacket().FrameFlags & FramePacketFlags.DefaultRtl));
        Assert.NotEqual(epochRtl, arena.DirectionEpoch);

        // Resetting DirectionOverride back to Inherit recovers Arabic RTL cleanly without clobbering arena.DefaultRtl.
        host.DirectionOverride = TextDirection.Inherit;
        Assert.False(arena.DefaultRtl);
        host.BeginRenderFrame();
        FrameBuilder b7 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b7, rootId);
        Assert.True((arena.BuildPacket().FrameFlags & FramePacketFlags.DefaultRtl) != 0);
    }

    [Fact]
    public void DeclarativeDirectionality_AndSelectionPerSideBordersForwardToTextMetrics()
    {
        using var arena = new FrameArena();
        var metrics = new RecordingTextMetricsProvider();
        var host = new ComponentHost();
        host.AttachPlatformServices(metrics, clipboard: null);
        var root = new DeclarativeDirectionalityRoot { ScopeDir = TextDirection.Rtl };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(300f, 100f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);

        Assert.Equal(2u, arena.NodeCount);
        Assert.True(arena.TryGetNodeLayoutExt(1u, out NodeLayoutExt textExt));
        Assert.Equal(TextDirection.Rtl, textExt.TextDirection);

        // Verify native layout + InteractionController selection hit-test uses per-side border offsets & ambientRtl.
        using var gpu = new RaviaGpuContext();
        var selHost = new ComponentHost();
        selHost.AttachPlatformServices(metrics, clipboard: null);
        var selRoot = new SelectionPerSideBorderRoot();
        ComponentId selRootId = selHost.MountRoot(selRoot);
        selHost.BeginRenderFrame();
        FrameBuilder bSel = arena.BeginFrame(300f, 100f, 1f, in empty, selHost);
        selHost.RenderRoot(ref bSel, selRootId);
        gpu.ComputeLayout(arena);

        var interaction = new InteractionController();
        LayoutBox tBox = arena.ActiveLayoutBoxes[(int)selRoot.TextNodeIndex];
        interaction.HandlePointerDown(arena, selHost, tBox.X + 20f, tBox.Y + 12f, KeyModifiers.None);
        Assert.True(metrics.ExtendedHitTestCalls >= 1);
        Assert.True(metrics.LastAmbientRtl);
        Assert.Equal(TextDirection.Rtl, metrics.LastLayoutExt.TextDirection);
        // padLeft = Padding.Left (6) + BorderLeft (10) = 16 -> localX = 20 - 16 = 4.
        Assert.Equal(4f, metrics.LastLocalX, 3);
        // padTop = Padding.Top (2) + BorderTop (3) = 5 -> localY = 12 - 5 = 7.
        Assert.Equal(7f, metrics.LastLocalY, 3);
        // contentW = 200 - (6+10) - (4+5) = 175.
        Assert.Equal(175f, metrics.LastContentWidth, 3);

        // Verify RaviaStyleMerge.ApplyNodeLayout (StyleOverride + Style) and TestFontTextMetricsProvider forwarding.
        FrameBuilder bMerge = arena.BeginFrame(200f, 100f, 1f);
        uint boxIdx = bMerge.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f), BorderWidth = 2f });
        StyleOverride patchOv = StyleOverride.Empty.WithBorderTop(5f).WithTextDirection(TextDirection.Rtl).WithTextAlignPhysical(true);
        RaviaStyleMerge.ApplyNodeLayout(ref bMerge, boxIdx, in patchOv);
        Assert.True(arena.TryGetNodeLayoutExt(boxIdx, out NodeLayoutExt mergedExt));
        Assert.True(mergedExt.HasPerSideBorders);
        Assert.True(mergedExt.IsTextAlignPhysical);
        Assert.Equal(TextDirection.Rtl, mergedExt.TextDirection);

        Style fullStyle = Style.Default with { BorderWidth = 3f };
        RaviaStyleMerge.ApplyNodeLayout(ref bMerge, boxIdx, in fullStyle);
        Assert.True(arena.TryGetNodeLayoutExt(boxIdx, out NodeLayoutExt clearedExt));
        Assert.False(clearedExt.HasPerSideBorders);
        Assert.Equal(TextDirection.Rtl, clearedExt.TextDirection);

        // Out-of-bounds ResolveNodeDirectionAndBorders returns defaults cleanly.
        arena.ResolveNodeDirectionAndBorders(9999u, out NodeLayoutExt oobExt, out _, out float ot, out float or_, out float ob, out float ol);
        Assert.True(oobExt.IsDefault);
        Assert.Equal((0f, 0f, 0f, 0f), (ot, or_, ob, ol));

        // Verify TestFontTextMetricsProvider keeps RaviaGoldenSans parity on LTR/Inherit and forwards RTL/Auto cleanly.
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();
        ITextMetricsProvider testProvider = new TestFontTextMetricsProvider(gpu, goldenId);
        ReadOnlySpan<byte> sample = "Hello"u8;
        float baseCaret = testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f);
        Assert.Equal(baseCaret, testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f, TextDirection.Ltr), 4);
        Assert.Equal(baseCaret, testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f, TextDirection.Inherit), 4);
        Assert.True(testProvider.MeasureCaretX(sample, 2, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0f);
        Assert.True(testProvider.HitTestX(sample, 4f, 14f, 0f, 400, 1f, TextDirection.Ltr) >= 0);
        Assert.True(testProvider.HitTestX(sample, 4f, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0);
        MultilineCaretMetrics mlCaret = testProvider.MeasureMultilineCaret(sample, 2, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl);
        Assert.True(mlCaret.LineCount >= 1u);
        Assert.True(testProvider.HitTestMultiline(sample, 4f, 2f, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0);
        Span<SelectionRect> selRects = stackalloc SelectionRect[4];
        Assert.True(testProvider.MeasureMultilineSelectionRects(sample, 0, 3, 120f, 14f, 0f, 400, 1f, TextDirection.Ltr, selRects) >= 0);
        Assert.True(testProvider.MeasureMultilineSelectionRects(sample, 0, 3, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl, selRects) >= 0);
        NodeExt emptyNodeExt = NodeExt.Default;
        NodeLayoutExt rtlLayout = new() { TextDirection = TextDirection.Rtl };
        TextHitTestExtResult extHit = testProvider.HitTestTextExt(sample, in emptyNodeExt, false, ReadOnlySpan<RichTextSpan>.Empty, 4f, 2f, 120f, 14f, 0f, 400, false, 1f, 1f, in rtlLayout, true);
        Assert.True(extHit.ByteIndex >= 0);
        Assert.True(testProvider.MeasureSelectionExt(sample, in emptyNodeExt, false, ReadOnlySpan<RichTextSpan>.Empty, 0, 3, 120f, 14f, 0f, 400, false, 1f, 1f, in rtlLayout, true, selRects) >= 0);

        // Container styled via AttachNodeLayoutExt(Rtl) propagates ambientRtl=true to Inherit child text leaves,
        // including sibling container #80 (> FrameBuilder.MaxDepth + 4 = 68) proving O(depth) cursor stack safety.
        FrameBuilder bCont = arena.BeginFrame(300f, 100f, 1f);
        uint cIdx = bCont.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(100f) });
        NodeLayoutExt cRtl = new() { TextDirection = TextDirection.Rtl };
        bCont.AttachNodeLayoutExt(cIdx, in cRtl);
        uint inheritLeafIdx = ElementNode.NoneIndex;
        for (int i = 0; i < 80; i++)
        {
            _ = bCont.OpenRow(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(10f) });
            inheritLeafIdx = bCont.Text(Style.Default with { FontSize = 14f }, "test"u8);
            bCont.CloseRow();
        }

        bCont.CloseCol();
        arena.ResolveNodeDirectionAndBorders(inheritLeafIdx, out NodeLayoutExt leafExt, out bool inheritedAmbientRtl, out _, out _, out _, out _);
        Assert.Equal(TextDirection.Inherit, leafExt.TextDirection);
        Assert.True(inheritedAmbientRtl);
    }

    [Fact]
    public void WrapperComponents_HeroErrorBoundaryAnimatedPresence_ForwardLayoutPatchAndRollbackDirectionStack()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new WrapperComponentsLayoutRoot { FaultChild = true };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);

        // ErrorBoundary caught the fault inside PushDirection(Rtl) without leaking RTL onto subsequent siblings.
        Assert.False(root.ObservedIsRtlAfterBoundary);
        Assert.Equal(TextDirection.Inherit, root.ObservedScopedAfterBoundary);

        // Hero, ErrorBoundary, and AnimatedPresence wrappers all applied their layout-only StyleOverrides.
        Assert.True(arena.TryGetNodeLayoutExt(root.HeroNodeIndex, out NodeLayoutExt heroExt));
        Assert.Equal(TextDirection.Rtl, heroExt.TextDirection);
        Assert.Equal(NodeLayoutExt.EncodePx16(3f), heroExt.BorderBottomPx16);

        Assert.True(arena.TryGetNodeLayoutExt(root.BoundaryNodeIndex, out NodeLayoutExt ebExt));
        Assert.Equal(TextDirection.Rtl, ebExt.TextDirection);
        Assert.Equal(NodeLayoutExt.EncodePx16(4f), ebExt.BorderTopPx16);

        Assert.True(arena.TryGetNodeLayoutExt(root.PresenceNodeIndex, out NodeLayoutExt presExt));
        Assert.Equal(TextDirection.Rtl, presExt.TextDirection);
        Assert.Equal(NodeLayoutExt.EncodePx16(5f), presExt.BorderLeftPx16);
    }

    [Fact]
    public void SteadyState_DirectionScoping_LayoutPatch_AndMemoizedRender_AllocatesZeroBytes()
    {
        using var arena = new FrameArena();
        var loc = new RaviaLocalization("ar");
        var host = new ComponentHost { Localization = loc };
        var root = new ZeroGcAllOpsRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;
        using var gpu = new RaviaGpuContext();

        // Warmup frames.
        for (int i = 0; i < 3; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder bw = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            host.RenderRoot(ref bw, rootId);
            gpu.ComputeLayout(arena);
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            for (int i = 0; i < 16; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
                host.RenderRoot(ref b, rootId);
                _ = loc.IsRtl;
                _ = arena.DirectionEpoch;
                _ = arena.BuildPacket();
                gpu.ComputeLayout(arena);
            }
        });
    }
}
