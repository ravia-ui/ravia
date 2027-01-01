using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed unsafe class AbiLayoutParityTests
{
    [Fact]
    public void CSharpAndRust_StructSizesAlignmentsAndOffsets_MatchExactly()
    {
        Assert.Equal(8, sizeof(Dimension));
        Assert.Equal(16, sizeof(Edges));
        Assert.Equal(16, sizeof(Corners));
        Assert.Equal(8, sizeof(ColorToken));
        Assert.Equal(16, sizeof(ThemeColorRgba));
        Assert.Equal(1024, sizeof(ThemePalette));
        Assert.Equal(212, sizeof(Style));
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(24, sizeof(LayoutBox));
        Assert.Equal(32, sizeof(VisualEffect));
        Assert.Equal(32, sizeof(RippleEffect));
        Assert.Equal(32, sizeof(NodeExt));
        Assert.Equal(32, sizeof(RichTextSpan));
        Assert.Equal(24, sizeof(SelectionHighlight));
        Assert.Equal(32, sizeof(ImageCrop));
        Assert.Equal(48, sizeof(GradientSpec));
        Assert.Equal(64, sizeof(CanvasCommand));
        Assert.Equal(8, sizeof(CanvasPoint));
        Assert.Equal(32, sizeof(NodeEffectExt));
        Assert.Equal(24, sizeof(ExtraShadow));
        Assert.Equal(12, sizeof(NodeLayoutExt));
        Assert.Equal(16, sizeof(NodeLayoutPatch));
        Assert.Equal(64, sizeof(GpuFxDescriptor));
        Assert.Equal(24, sizeof(InnerShadow));
        Assert.Equal(32, sizeof(LightSceneDesc));
        Assert.Equal(48, sizeof(LightSource));
        Assert.Equal(32, sizeof(LightOccluder));
        Assert.Equal(280, sizeof(FramePacket));
        Assert.Equal(24, sizeof(MultilineCaretMetrics));
        Assert.Equal(16, sizeof(SelectionRect));
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(16, sizeof(RaviaRenderStats));

        Assert.Equal(4 * 1024 * 1024, FrameArena.TotalBytes);
        Assert.Equal(2 * 1024 * 1024, FrameArena.HalfArenaBytes);
        Assert.Equal(1_048_576, FrameArena.LayoutBoxesSectionOffset);
        Assert.Equal(1_146_880, FrameArena.VisualEffectsSectionOffset);
        Assert.Equal(131_072, FrameArena.VisualEffectsSectionBytes);
        Assert.Equal(4095, FrameArena.MaxVisualEffects);
        Assert.Equal(1_277_952, FrameArena.RipplesSectionOffset);
        Assert.Equal(2_048, FrameArena.RipplesSectionBytes);
        Assert.Equal(64, FrameArena.MaxRipples);
        Assert.Equal(1_280_000, FrameArena.NodeExtIndicesSectionOffset);
        Assert.Equal(1_288_192, FrameArena.NodeExtsSectionOffset);
        Assert.Equal(1_353_728, FrameArena.RichTextSpansSectionOffset);
        Assert.Equal(1_419_264, FrameArena.SelectionHighlightsSectionOffset);
        Assert.Equal(1_420_800, FrameArena.ImageCropsSectionOffset);
        Assert.Equal(1_437_184, FrameArena.GradientsSectionOffset);
        Assert.Equal(1_461_760, FrameArena.CanvasCommandsSectionOffset);
        Assert.Equal(1_592_832, FrameArena.CanvasPointsSectionOffset);
        Assert.Equal(1_658_368, FrameArena.NodeEffectIndicesSectionOffset);
        Assert.Equal(1_666_560, FrameArena.NodeEffectsSectionOffset);
        Assert.Equal(1_682_944, FrameArena.ExtraShadowsSectionOffset);
        Assert.Equal(1_695_232, FrameArena.NodeLayoutExtsSectionOffset);
        Assert.Equal(49_152, FrameArena.NodeLayoutExtsSectionBytes);
        Assert.Equal(1_744_384, FrameArena.FxDescriptorsSectionOffset);
        Assert.Equal(16_384, FrameArena.FxDescriptorsSectionBytes);
        Assert.Equal(1_760_768, FrameArena.InnerShadowsSectionOffset);
        Assert.Equal(6_144, FrameArena.InnerShadowsSectionBytes);
        Assert.Equal(1_766_912, FrameArena.LightScenesSectionOffset);
        Assert.Equal(512, FrameArena.LightScenesSectionBytes);
        Assert.Equal(1_767_424, FrameArena.LightSourcesSectionOffset);
        Assert.Equal(3_072, FrameArena.LightSourcesSectionBytes);
        Assert.Equal(1_770_496, FrameArena.LightOccludersSectionOffset);
        Assert.Equal(8_192, FrameArena.LightOccludersSectionBytes);
        Assert.Equal(1_778_688, FrameArena.Utf8SectionOffset);
        Assert.Equal(318_464, FrameArena.Utf8CapacityBytes);
        Assert.Equal(0, FrameArena.FxDescriptorsSectionOffset % 64);
        Assert.Equal(0, FrameArena.InnerShadowsSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightScenesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightSourcesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightOccludersSectionOffset % 64);
        Assert.Equal(0, FrameArena.Utf8SectionOffset % 64);

        // Verify critical field offsets match Rust `offset_of!` assertions.
        Assert.Equal((nint)8, Marshal.OffsetOf<Style>(nameof(Style.Width)));
        Assert.Equal((nint)56, Marshal.OffsetOf<Style>(nameof(Style.Padding)));
        Assert.Equal((nint)88, Marshal.OffsetOf<Style>(nameof(Style.Inset)));
        Assert.Equal((nint)104, Marshal.OffsetOf<Style>(nameof(Style.FlexGrow)));
        Assert.Equal((nint)128, Marshal.OffsetOf<Style>(nameof(Style.BorderRadius)));
        Assert.Equal((nint)160, Marshal.OffsetOf<Style>(nameof(Style.Background)));
        Assert.Equal((nint)184, Marshal.OffsetOf<Style>(nameof(Style.ShadowOffsetX)));
        Assert.Equal((nint)200, Marshal.OffsetOf<Style>(nameof(Style.ShadowColor)));
        Assert.Equal((nint)208, Marshal.OffsetOf<Style>(nameof(Style.OverflowY)));
        Assert.Equal((nint)209, Marshal.OffsetOf<Style>(nameof(Style.OverlayPlacement)));
        Assert.Equal((nint)210, Marshal.OffsetOf<Style>(nameof(Style.OverlayOffsetPx)));

        Assert.Equal((nint)1, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.InteractionFlags)));
        Assert.Equal((nint)2, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.EventSlotId)));
        Assert.Equal((nint)4, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.FirstChildIndex)));
        Assert.Equal((nint)32, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.ScrollOffsetX)));
        Assert.Equal((nint)36, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.ScrollOffsetY)));
        Assert.Equal((nint)40, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.OverlayAnchorIndex)));
        Assert.Equal((nint)44, Marshal.OffsetOf<ElementNode>(nameof(ElementNode.Style)));

        Assert.Equal((nint)0, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.TranslateX)));
        Assert.Equal((nint)4, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.TranslateY)));
        Assert.Equal((nint)8, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.ScaleX)));
        Assert.Equal((nint)12, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.ScaleY)));
        Assert.Equal((nint)16, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.Opacity)));
        Assert.Equal((nint)20, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.RotationRadians)));
        Assert.Equal((nint)24, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.OriginX)));
        Assert.Equal((nint)28, Marshal.OffsetOf<VisualEffect>(nameof(VisualEffect.OriginY)));

        Assert.Equal((nint)24, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.VisualEffects)));
        Assert.Equal((nint)32, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeCount)));
        Assert.Equal((nint)36, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.Utf8ByteCount)));
        Assert.Equal((nint)40, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.VisualEffectCount)));
        Assert.Equal((nint)44, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.RootNodeIndex)));
        Assert.Equal((nint)48, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LogicalWidth)));
        Assert.Equal((nint)52, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LogicalHeight)));
        Assert.Equal((nint)56, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.DpiScale)));
        Assert.Equal((nint)60, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.FrameFlags)));
        Assert.Equal((nint)64, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.Ripples)));
        Assert.Equal((nint)72, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.RippleCount)));
        Assert.Equal((nint)76, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.Reserved2)));
        Assert.Equal((nint)128, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.ImageCrops)));
        Assert.Equal((nint)136, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.Gradients)));
        Assert.Equal((nint)144, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.ImageCropCount)));
        Assert.Equal((nint)148, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.GradientCount)));
        Assert.Equal((nint)176, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeEffectIndices)));
        Assert.Equal((nint)184, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeEffects)));
        Assert.Equal((nint)192, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.ExtraShadows)));
        Assert.Equal((nint)200, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeEffectCount)));
        Assert.Equal((nint)204, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.ExtraShadowCount)));
        Assert.Equal((nint)208, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeLayoutExts)));
        Assert.Equal((nint)216, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.FxDescriptors)));
        Assert.Equal((nint)224, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.InnerShadows)));
        Assert.Equal((nint)232, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightScenes)));
        Assert.Equal((nint)240, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightSources)));
        Assert.Equal((nint)248, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightOccluders)));
        Assert.Equal((nint)256, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.FxDescriptorCount)));
        Assert.Equal((nint)260, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.InnerShadowCount)));
        Assert.Equal((nint)264, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightSceneCount)));
        Assert.Equal((nint)268, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightSourceCount)));
        Assert.Equal((nint)272, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.LightOccluderCount)));
        Assert.Equal((nint)276, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.CapabilityMask)));

        Assert.Equal((nint)0, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.BackdropBlurPx)));
        Assert.Equal((nint)4, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.BackdropSaturation)));
        Assert.Equal((nint)8, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.ForegroundBlurPx)));
        Assert.Equal((nint)12, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.Flags)));
        Assert.Equal((nint)14, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.ExtraShadowStart)));
        Assert.Equal((nint)16, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.ExtraShadowCount)));
        Assert.Equal((nint)17, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowCount)));
        Assert.Equal((nint)18, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowStart)));
        Assert.Equal((nint)20, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.BackdropFallbackColor)));
        Assert.Equal((nint)28, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorStart)));
        Assert.Equal((nint)30, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorCount)));
        Assert.Equal((nint)31, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.LightSceneIndex)));

        // M13 GPU Visual FX & 2.5D SDF Lighting ABI structs (`native/ravia_frame/src/abi_m13.rs`).
        Assert.Equal((nint)0, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Kind)));
        Assert.Equal((nint)1, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.LayerMode)));
        Assert.Equal((nint)2, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Flags)));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.TimeSeconds)));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Seed)));
        Assert.Equal((nint)12, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Intensity)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Param0)));
        Assert.Equal((nint)20, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Param1)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Param2)));
        Assert.Equal((nint)28, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Param3)));
        Assert.Equal((nint)32, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Color0)));
        Assert.Equal((nint)40, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Color1)));
        Assert.Equal((nint)48, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Color2)));
        Assert.Equal((nint)56, Marshal.OffsetOf<GpuFxDescriptor>(nameof(GpuFxDescriptor.Color3)));

        Assert.Equal((nint)0, Marshal.OffsetOf<InnerShadow>(nameof(InnerShadow.OffsetX)));
        Assert.Equal((nint)4, Marshal.OffsetOf<InnerShadow>(nameof(InnerShadow.OffsetY)));
        Assert.Equal((nint)8, Marshal.OffsetOf<InnerShadow>(nameof(InnerShadow.BlurPx)));
        Assert.Equal((nint)12, Marshal.OffsetOf<InnerShadow>(nameof(InnerShadow.SpreadPx)));
        Assert.Equal((nint)16, Marshal.OffsetOf<InnerShadow>(nameof(InnerShadow.Color)));

        Assert.Equal((nint)0, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.LightStart)));
        Assert.Equal((nint)2, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.LightCount)));
        Assert.Equal((nint)4, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.OccluderStart)));
        Assert.Equal((nint)6, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.OccluderCount)));
        Assert.Equal((nint)8, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.AmbientColor)));
        Assert.Equal((nint)16, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.AmbientIntensity)));
        Assert.Equal((nint)20, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.ShadowSoftness)));
        Assert.Equal((nint)24, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.MaxSteps)));
        Assert.Equal((nint)26, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.Flags)));
        Assert.Equal((nint)28, Marshal.OffsetOf<LightSceneDesc>(nameof(LightSceneDesc.ElevationScale)));

        Assert.Equal((nint)0, Marshal.OffsetOf<LightSource>(nameof(LightSource.X)));
        Assert.Equal((nint)4, Marshal.OffsetOf<LightSource>(nameof(LightSource.Y)));
        Assert.Equal((nint)8, Marshal.OffsetOf<LightSource>(nameof(LightSource.Z)));
        Assert.Equal((nint)12, Marshal.OffsetOf<LightSource>(nameof(LightSource.Radius)));
        Assert.Equal((nint)16, Marshal.OffsetOf<LightSource>(nameof(LightSource.Intensity)));
        Assert.Equal((nint)20, Marshal.OffsetOf<LightSource>(nameof(LightSource.Falloff)));
        Assert.Equal((nint)24, Marshal.OffsetOf<LightSource>(nameof(LightSource.DirX)));
        Assert.Equal((nint)28, Marshal.OffsetOf<LightSource>(nameof(LightSource.DirY)));
        Assert.Equal((nint)32, Marshal.OffsetOf<LightSource>(nameof(LightSource.ConeCosOuter)));
        Assert.Equal((nint)36, Marshal.OffsetOf<LightSource>(nameof(LightSource.Kind)));
        Assert.Equal((nint)37, Marshal.OffsetOf<LightSource>(nameof(LightSource.Flags)));
        Assert.Equal((nint)38, Marshal.OffsetOf<LightSource>(nameof(LightSource.Reserved)));
        Assert.Equal((nint)40, Marshal.OffsetOf<LightSource>(nameof(LightSource.Color)));

        Assert.Equal((nint)0, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.TargetNodeIndex)));
        Assert.Equal((nint)4, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.X)));
        Assert.Equal((nint)8, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.Y)));
        Assert.Equal((nint)12, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.Width)));
        Assert.Equal((nint)16, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.Height)));
        Assert.Equal((nint)20, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.CornerRadius)));
        Assert.Equal((nint)24, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.Elevation)));
        Assert.Equal((nint)28, Marshal.OffsetOf<LightOccluder>(nameof(LightOccluder.Opacity)));

        Assert.Equal((nint)0, Marshal.OffsetOf<ExtraShadow>(nameof(ExtraShadow.OffsetX)));
        Assert.Equal((nint)4, Marshal.OffsetOf<ExtraShadow>(nameof(ExtraShadow.OffsetY)));
        Assert.Equal((nint)8, Marshal.OffsetOf<ExtraShadow>(nameof(ExtraShadow.BlurPx)));
        Assert.Equal((nint)12, Marshal.OffsetOf<ExtraShadow>(nameof(ExtraShadow.SpreadPx)));
        Assert.Equal((nint)16, Marshal.OffsetOf<ExtraShadow>(nameof(ExtraShadow.Color)));

        Assert.Equal((nint)0, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.FocalX)));
        Assert.Equal((nint)4, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.FocalY)));
        Assert.Equal((nint)8, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.Zoom)));
        Assert.Equal((nint)12, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.Flags)));
        Assert.Equal((nint)16, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.SrcX)));
        Assert.Equal((nint)20, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.SrcY)));
        Assert.Equal((nint)24, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.SrcW)));
        Assert.Equal((nint)28, Marshal.OffsetOf<ImageCrop>(nameof(ImageCrop.SrcH)));

        Assert.Equal((nint)0, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop0)));
        Assert.Equal((nint)8, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop1)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop2)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Param0)));
        Assert.Equal((nint)28, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Param1)));
        Assert.Equal((nint)32, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Param2)));
        Assert.Equal((nint)36, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Param3)));
        Assert.Equal((nint)40, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Kind)));
        Assert.Equal((nint)41, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.StopCount)));
        Assert.Equal((nint)42, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop0PosU16)));
        Assert.Equal((nint)44, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop1PosU16)));
        Assert.Equal((nint)46, Marshal.OffsetOf<GradientSpec>(nameof(GradientSpec.Stop2PosU16)));

        Assert.Equal((nint)0, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.TargetNodeIndex)));
        Assert.Equal((nint)4, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.OriginU)));
        Assert.Equal((nint)8, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.OriginV)));
        Assert.Equal((nint)12, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.RadiusPt)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.SoftnessPt)));
        Assert.Equal((nint)20, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.Alpha)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RippleEffect>(nameof(RippleEffect.Color)));

        Assert.Equal((nint)0, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.X)));
        Assert.Equal((nint)4, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.Y)));
        Assert.Equal((nint)8, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.LineHeight)));
        Assert.Equal((nint)12, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.VisualLineIndex)));
        Assert.Equal((nint)16, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.LineCount)));
        Assert.Equal((nint)20, Marshal.OffsetOf<MultilineCaretMetrics>(nameof(MultilineCaretMetrics.ContentHeight)));

        Assert.Equal((nint)0, Marshal.OffsetOf<SelectionRect>(nameof(SelectionRect.X)));
        Assert.Equal((nint)4, Marshal.OffsetOf<SelectionRect>(nameof(SelectionRect.Y)));
        Assert.Equal((nint)8, Marshal.OffsetOf<SelectionRect>(nameof(SelectionRect.Width)));
        Assert.Equal((nint)12, Marshal.OffsetOf<SelectionRect>(nameof(SelectionRect.Height)));

        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));

        Assert.Equal(8, Unsafe.SizeOf<Dimension>());
        Assert.Equal(212, Unsafe.SizeOf<Style>());
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());

        // M3a offscreen <GpuViewport> ABI structs (`native/ravia_frame/src/abi_viewport.rs`).
        Assert.Equal(8, sizeof(GpuViewportHandle));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuViewportHandle>(nameof(GpuViewportHandle.Generation)));

        Assert.Equal(8, sizeof(GpuPipelineHandle));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuPipelineHandle>(nameof(GpuPipelineHandle.Generation)));

        Assert.Equal(8, sizeof(GpuBufferHandle));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuBufferHandle>(nameof(GpuBufferHandle.Generation)));

        Assert.Equal(16, sizeof(GpuViewportOptions));
        Assert.Equal((nint)0, Marshal.OffsetOf<GpuViewportOptions>(nameof(GpuViewportOptions.DepthFormat)));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuViewportOptions>(nameof(GpuViewportOptions.SampleCount)));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuViewportOptions>(nameof(GpuViewportOptions.Flags)));
        Assert.Equal((nint)12, Marshal.OffsetOf<GpuViewportOptions>(nameof(GpuViewportOptions.Reserved)));

        Assert.Equal(32, sizeof(GpuViewportStats));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuViewportStats>(nameof(GpuViewportStats.BudgetBytes)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GpuViewportStats>(nameof(GpuViewportStats.ActiveViewportCount)));
        Assert.Equal((nint)20, Marshal.OffsetOf<GpuViewportStats>(nameof(GpuViewportStats.AllocatedTextureCount)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GpuViewportStats>(nameof(GpuViewportStats.PipelineCount)));
        Assert.Equal((nint)28, Marshal.OffsetOf<GpuViewportStats>(nameof(GpuViewportStats.BufferCount)));

        Assert.Equal(16, sizeof(GpuVertexAttribute));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuVertexAttribute>(nameof(GpuVertexAttribute.Offset)));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuVertexAttribute>(nameof(GpuVertexAttribute.ShaderLocation)));
        Assert.Equal((nint)12, Marshal.OffsetOf<GpuVertexAttribute>(nameof(GpuVertexAttribute.Reserved)));

        Assert.Equal(80, sizeof(RaviaGpuPipelineDescNative));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexEntryUtf8)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.FragmentEntryUtf8)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexAttrs)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.WgslLen)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexEntryLen)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.FragmentEntryLen)));
        Assert.Equal((nint)44, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexAttrCount)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexStride)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.Topology)));
        Assert.Equal((nint)56, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.CullMode)));
        Assert.Equal((nint)60, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.BlendMode)));
        Assert.Equal((nint)64, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.DepthMode)));
        Assert.Equal((nint)68, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.UniformBindingSize)));
        Assert.Equal((nint)72, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.SampleCount)));
        Assert.Equal((nint)76, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.Reserved)));

        Assert.Equal(8, sizeof(GpuComputePipelineHandle));
        Assert.Equal((nint)0, Marshal.OffsetOf<GpuComputePipelineHandle>(nameof(GpuComputePipelineHandle.Id)));
        Assert.Equal((nint)4, Marshal.OffsetOf<GpuComputePipelineHandle>(nameof(GpuComputePipelineHandle.Generation)));

        Assert.Equal(40, sizeof(RaviaGpuComputePipelineDescNative));
        Assert.Equal((nint)0, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.WgslUtf8)));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.EntryUtf8)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.WgslLen)));
        Assert.Equal((nint)20, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.EntryLen)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.StorageBufferCount)));
        Assert.Equal((nint)28, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.StorageBufferReadOnlyMask)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.UniformBindingSize)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.Reserved)));

        Assert.Equal(64, sizeof(GpuComputeDispatchCommand));
        Assert.Equal((nint)0, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.Pipeline)));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.StorageBuffer0)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.StorageBuffer1)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.StorageBuffer2)));
        Assert.Equal((nint)32, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.StorageBuffer3)));
        Assert.Equal((nint)40, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.StorageBufferCount)));
        Assert.Equal((nint)44, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.UniformOffset)));
        Assert.Equal((nint)48, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.UniformLength)));
        Assert.Equal((nint)52, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.WorkgroupsX)));
        Assert.Equal((nint)56, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.WorkgroupsY)));
        Assert.Equal((nint)60, Marshal.OffsetOf<GpuComputeDispatchCommand>(nameof(GpuComputeDispatchCommand.WorkgroupsZ)));

        Assert.Equal(32, sizeof(GpuNativeProducerArgs));
        Assert.Equal((nint)0, Marshal.OffsetOf<GpuNativeProducerArgs>(nameof(GpuNativeProducerArgs.ClearR)));
        Assert.Equal((nint)12, Marshal.OffsetOf<GpuNativeProducerArgs>(nameof(GpuNativeProducerArgs.ClearA)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GpuNativeProducerArgs>(nameof(GpuNativeProducerArgs.Handle)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GpuNativeProducerArgs>(nameof(GpuNativeProducerArgs.Flags)));
        Assert.Equal((nint)28, Marshal.OffsetOf<GpuNativeProducerArgs>(nameof(GpuNativeProducerArgs.Reserved)));
        Assert.Equal(16u, (uint)RaviaStatus.Unsupported);
        Assert.Equal(2u, (uint)GpuNativeProducerKind.Three);

        Assert.Equal(72, sizeof(GpuDrawCommand));
        Assert.Equal((nint)8, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.VertexBuffer)));
        Assert.Equal((nint)16, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.IndexBuffer)));
        Assert.Equal((nint)24, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.UniformOffset)));
        Assert.Equal((nint)28, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.UniformLength)));
        Assert.Equal((nint)32, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.VertexOrIndexCount)));
        Assert.Equal((nint)36, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.InstanceCount)));
        Assert.Equal((nint)40, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.FirstVertexOrIndex)));
        Assert.Equal((nint)44, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.FirstInstance)));
        Assert.Equal((nint)48, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.BaseVertex)));
        Assert.Equal((nint)52, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.IndexFormat)));
        Assert.Equal((nint)56, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.ScissorX)));
        Assert.Equal((nint)60, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.ScissorY)));
        Assert.Equal((nint)64, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.ScissorWidth)));
        Assert.Equal((nint)68, Marshal.OffsetOf<GpuDrawCommand>(nameof(GpuDrawCommand.ScissorHeight)));

        Assert.Equal(56, sizeof(RaviaViewportPassDescNative));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.InlineUniformBytes)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.CommandCount)));
        Assert.Equal((nint)20, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.InlineUniformLen)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearR)));
        Assert.Equal((nint)28, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearG)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearB)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearA)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearDepth)));
        Assert.Equal((nint)44, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.LoadOp)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.DepthLoadOp)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.Reserved)));

        // M3b zero-copy <Video> & <NativeHost> ABI structs (`native/ravia_frame/src/abi_video.rs`).
        Assert.Equal(8, sizeof(VideoHandle));
        Assert.Equal((nint)0, Marshal.OffsetOf<VideoHandle>(nameof(VideoHandle.Id)));
        Assert.Equal((nint)4, Marshal.OffsetOf<VideoHandle>(nameof(VideoHandle.Generation)));

        Assert.Equal(32, sizeof(VideoFrameMeta));
        Assert.Equal((nint)0, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.Width)));
        Assert.Equal((nint)4, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.Height)));
        Assert.Equal((nint)8, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.PixelFormat)));
        Assert.Equal((nint)12, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.ColorSpace)));
        Assert.Equal((nint)16, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.ColorRange)));
        Assert.Equal((nint)20, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.TransferFunction)));
        Assert.Equal((nint)24, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.Flags)));
        Assert.Equal((nint)28, Marshal.OffsetOf<VideoFrameMeta>(nameof(VideoFrameMeta.Reserved)));

        Assert.Equal(64, sizeof(RaviaVideoYuvPlanesDescNative));
        Assert.Equal((nint)0, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.Meta)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YPtr)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvPtr)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YStrideBytes)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvStrideBytes)));
        Assert.Equal((nint)56, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YByteLen)));
        Assert.Equal((nint)60, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvByteLen)));

        Assert.Equal(32, sizeof(VideoGpuStats));
        Assert.Equal((nint)0, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.ResidentBytes)));
        Assert.Equal((nint)8, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.BudgetBytes)));
        Assert.Equal((nint)16, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.ActiveVideoCount)));
        Assert.Equal((nint)20, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.ResidentFrameCount)));
        Assert.Equal((nint)24, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.ZeroCopyImportCount)));
        Assert.Equal((nint)28, Marshal.OffsetOf<VideoGpuStats>(nameof(VideoGpuStats.Supports16BitNormRaw)));

        // Verify AspectRatioPreset packs into Style.Flags bits 13..15 without growing Style beyond 212 bytes.
        Style aspectStyle = Style.Default with { AspectRatio = AspectRatioPreset.Video };
        Assert.Equal(AspectRatioPreset.Video, aspectStyle.AspectRatio);
        Assert.Equal(AspectRatioPreset.Square, (Style.Default with { AspectRatio = AspectRatioPreset.Square }).AspectRatio);
        Assert.Equal(AspectRatioPreset.Photo, (Style.Default with { AspectRatio = AspectRatioPreset.Photo }).AspectRatio);
        Assert.Equal(AspectRatioPreset.Portrait, (Style.Default with { AspectRatio = AspectRatioPreset.Portrait }).AspectRatio);
        Assert.Equal(AspectRatioPreset.None, (aspectStyle with { AspectRatio = AspectRatioPreset.None }).AspectRatio);
        Assert.Equal(4, (byte)ElementKind.Video);
        Assert.Equal(5, (byte)ElementKind.NativeHost);
        Assert.Equal(6, (byte)ElementKind.Icon);
    }
}
