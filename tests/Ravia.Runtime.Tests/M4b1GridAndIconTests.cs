using System.Text;
using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M4b1GridAndIconTests
{
    [Fact]
    public void StyleAndStyleOverride_GridLayoutAndSpans_PreserveIndependentLanesAndClearCleanly()
    {
        Style s = Style.Default;
        Assert.False(s.IsGrid);
        Assert.False(s.IsGridAutoFit);
        Assert.Equal((byte)0, s.GridColumns);
        Assert.Equal((ushort)0, s.GridAutoFitMinPx);

        s.GridColumns = 3;
        Assert.True(s.IsGrid);
        Assert.False(s.IsGridAutoFit);
        Assert.Equal((byte)3, s.GridColumns);

        s.GridAutoFitMinPx = 220;
        Assert.True(s.IsGrid);
        Assert.True(s.IsGridAutoFit);
        Assert.Equal((ushort)220, s.GridAutoFitMinPx);
        Assert.Equal((byte)0, s.GridColumns);

        s.ClearGridLayout();
        Assert.False(s.IsGrid);
        Assert.Equal(FlexDirection.Row, s.Direction);
        Assert.Equal(FlexWrap.NoWrap, s.FlexWrap);

        s.GridColSpan = 2;
        s.GridRowSpan = 3;
        Assert.Equal((byte)2, s.GridColSpan);
        Assert.Equal((byte)3, s.GridRowSpan);
        s.GridColSpan = Style.GridColSpanFull;
        Assert.Equal(Style.GridColSpanFull, s.GridColSpan);
        Assert.Equal((byte)3, s.GridRowSpan);
        s.ClearGridItemSpan();
        Assert.Equal((byte)0, s.GridColSpan);
        Assert.Equal((byte)0, s.GridRowSpan);
        Assert.Equal(DimensionUnit.Auto, s.FlexBasis.Unit);

        // StyleOverride independent span lanes + merge + FlexBasis clearing span.
        StyleOverride colOv = StyleOverride.Empty.WithGridColSpan(4);
        StyleOverride rowOv = StyleOverride.Empty.WithGridRowSpan(2);
        StyleOverride merged = StyleOverride.Merge(colOv, rowOv);
        Style applied = Style.Default;
        merged.ApplyTo(ref applied);
        Assert.Equal((byte)4, applied.GridColSpan);
        Assert.Equal((byte)2, applied.GridRowSpan);

        StyleOverride gridOv = StyleOverride.Empty.WithGridAutoFit(180);
        Style gridApplied = Style.Default;
        gridOv.ApplyTo(ref gridApplied);
        Assert.True(gridApplied.IsGridAutoFit);
        Assert.Equal((ushort)180, gridApplied.GridAutoFitMinPx);

        // Flex override clears grid layout BEFORE applying explicit Direction.
        Style flexClearStyle = Style.Default with { Direction = FlexDirection.Column };
        var flexClearOv = new StyleOverride(flexClearStyle, StyleOverrideMask.GridLayout | StyleOverrideMask.Direction);
        Style backToFlex = gridApplied;
        flexClearOv.ApplyTo(ref backToFlex);
        Assert.False(backToFlex.IsGrid);
        Assert.Equal(FlexDirection.Column, backToFlex.Direction);

        // FlexBasis override clears GridItemSpan.
        Style basisStyle = Style.Default with { FlexBasis = Dimension.Px(120f) };
        var basisOv = new StyleOverride(basisStyle, StyleOverrideMask.FlexBasis);
        Style clearedSpan = applied;
        basisOv.ApplyTo(ref clearedSpan);
        Assert.Equal((byte)0, clearedSpan.GridColSpan);
        Assert.Equal((byte)0, clearedSpan.GridRowSpan);
        Assert.Equal(DimensionUnit.Pixels, clearedSpan.FlexBasis.Unit);
        Assert.Equal(120f, clearedSpan.FlexBasis.Value);
    }


    [Fact]
    public void IconPath_RejectsOversizedSvgBeforeArenaCopyAndNeverAliasesBuiltinIconWhenEmpty()
    {
        using var arena = new FrameArena();
        string oversizedString = "M 0 0 " + new string('L', 9_000);
        byte[] oversizedBytes = Encoding.UTF8.GetBytes(oversizedString);

        FrameBuilder b = arena.BeginFrame(200f, 100f, 1f);
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) });

        // Emit 5 bytes of UTF-8 first so _utf8ByteCount == 5 (matches a valid RaviaIcon ID if leaked).
        _ = b.Text(Style.Default, "Hello"u8);
        uint utf8Before = arena.Utf8ByteCount;
        Assert.Equal(5u, utf8Before);

        uint oversizedSpanNode = b.IconPath(Style.Default, oversizedBytes);
        uint oversizedStrNode = b.IconPath(Style.Default, oversizedString);
        uint emptyPathNode = b.IconPath(Style.Default, ReadOnlySpan<byte>.Empty);
        uint trailingText = b.Text(Style.Default, "After"u8);
        b.CloseCol();

        Assert.False(b.Truncated);
        Assert.NotEqual(ElementNode.NoneIndex, oversizedSpanNode);
        Assert.NotEqual(ElementNode.NoneIndex, oversizedStrNode);
        Assert.NotEqual(ElementNode.NoneIndex, emptyPathNode);
        Assert.NotEqual(ElementNode.NoneIndex, trailingText);

        // Neither oversized nor empty paths consumed any arena UTF-8 bytes or aliased built-in RaviaIcon #5.
        Assert.Equal(10u, arena.Utf8ByteCount);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        Assert.Equal(0u, nodes[(int)oversizedSpanNode].TextUtf8Offset);
        Assert.Equal(0u, nodes[(int)oversizedSpanNode].TextUtf8Length);
        Assert.Equal(0u, nodes[(int)oversizedStrNode].TextUtf8Offset);
        Assert.Equal(0u, nodes[(int)oversizedStrNode].TextUtf8Length);
        Assert.Equal(0u, nodes[(int)emptyPathNode].TextUtf8Offset);
        Assert.Equal(0u, nodes[(int)emptyPathNode].TextUtf8Length);
        Assert.Equal("After", Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in nodes[(int)trailingText])));
    }

}
