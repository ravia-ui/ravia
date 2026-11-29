using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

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
        Assert.Equal(48, sizeof(FramePacket));
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(16, sizeof(RaviaRenderStats));

        Assert.Equal(4 * 1024 * 1024, FrameArena.TotalBytes);
        Assert.Equal(2 * 1024 * 1024, FrameArena.HalfArenaBytes);
        Assert.Equal(1_048_576, FrameArena.LayoutBoxesSectionOffset);
        Assert.Equal(1_146_880, FrameArena.Utf8SectionOffset);
        Assert.Equal(950_272, FrameArena.Utf8CapacityBytes);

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

        Assert.Equal((nint)24, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.NodeCount)));
        Assert.Equal((nint)44, Marshal.OffsetOf<FramePacket>(nameof(FramePacket.DpiScale)));

        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));

        Assert.Equal(8, Unsafe.SizeOf<Dimension>());
        Assert.Equal(212, Unsafe.SizeOf<Style>());
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());
    }
}
