namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets for Ravia 0.1.0-alpha.2 APIs (G1, G3, G4).</summary>
public sealed class Alpha2SnippetsComponent : RaviaComponent
{
    private readonly ImageSource[] _thumbs =
    [
        ImageSource.FromBytes("ravia://snippets/thumb0", Array.Empty<byte>()),
        ImageSource.FromBytes("ravia://snippets/thumb1", Array.Empty<byte>()),
    ];

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        _ = b.TryReadCascadingValue(null, out ViewportInfo viewport);
        bool compactHeight = viewport.HeightClass == WindowHeightClass.Compact;

        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
        };
        uint lbNode = b.OpenBox(in rootStyle, selfId.Value, stableKey: 1u);
        LayoutBox bounds = b.BeginLayoutBox(selfId, stableKey: 1u, lbNode);

        if (!compactHeight && bounds.SizeClass == WindowSizeClass.Expanded)
        {
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(120f),
                GapColumn = 8f,
            };
            _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Horizontal, showScrollbar: true, selfId.Value, stableKey: 2u);
            VirtualizeWindow win = b.BeginVirtualize(
                selfId.Value,
                stableKey: 3u,
                itemCount: _thumbs.Length,
                estimatedItemSize: 88f,
                overscan: 2,
                resetKey: 0,
                orientation: Orientation.Horizontal);

            var thumbCap = new ImageDecodeConstraint(decodeWidth: 164, decodeHeight: 232);
            Style thumbStyle = Style.Default with
            {
                Width = Dimension.Px(82f),
                Height = Dimension.Px(116f),
            };
            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                _ = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
                _ = b.Image(in thumbStyle, in _thumbs[i], in thumbCap, ImageFit.Cover, componentId: selfId.Value, stableKey: (uint)(100 + i));
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in win);
            b.CloseScrollView();
        }

        b.CloseBox();
    }
}
