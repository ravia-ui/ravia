namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    /// <summary>Number of <see cref="ImageCrop"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint ImageCropCount => _state.ImageCropCount;

    /// <summary>Number of <see cref="GradientSpec"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint GradientCount => _state.GradientCount;

    /// <summary>
    /// Attaches an arbitrary positive float aspect ratio (<c>width / height</c>) to <paramref name="nodeIndex"/>
    /// (or clears it when <paramref name="aspectRatio"/> is <c>null</c>; 0 B GC).
    /// </summary>
    public bool TryAttachCustomAspectRatio(uint nodeIndex, float? aspectRatio) =>
        _state.TryAttachCustomAspectRatio(nodeIndex, aspectRatio);

    /// <summary>
    /// Attaches a focal-point/zoom/SourceRect <see cref="ImageCrop"/> side-table entry to
    /// <paramref name="nodeIndex"/> (0 B GC, 0 <c>taffy</c> relayouts).
    /// </summary>
    public bool TryAttachImageCrop(uint nodeIndex, in ImageCrop crop) =>
        _state.TryAttachImageCrop(nodeIndex, in crop);

    /// <summary>
    /// Attaches an analytical GPU <see cref="GradientSpec"/> side-table entry to
    /// <paramref name="nodeIndex"/> (0 B GC, 0 <c>taffy</c> relayouts, <c>O(1)</c> theme switch).
    /// </summary>
    public bool TryAttachGradient(uint nodeIndex, in GradientSpec gradient) =>
        _state.TryAttachGradient(nodeIndex, in gradient);

    /// <summary>
    /// Attaches element-local custom aspect ratio, GPU gradient, and/or desktop mouse cursor metadata
    /// to <paramref name="nodeIndex"/> without affecting inheritable typography scopes (0 B GC).
    /// </summary>
    public void AttachNodeVisuals(
        uint nodeIndex,
        float customAspectRatio,
        bool hasCustomAspectRatio,
        in GradientSpec gradient,
        bool hasGradient,
        bool clearGradient = false,
        CursorStyle cursor = CursorStyle.Auto,
        bool hasCursor = false) =>
        _state.AttachNodeVisuals(nodeIndex, customAspectRatio, hasCustomAspectRatio, in gradient, hasGradient, clearGradient, cursor, hasCursor);

    /// <summary>
    /// Emits an <c>&lt;Image&gt;</c> or <c>&lt;SvgImage&gt;</c> leaf node with explicit physical-pixel
    /// <see cref="ImageDecodeConstraint"/> subsampling ceilings (0 B GC).
    /// </summary>
    public uint Image(
        in Style style,
        in ImageSource source,
        in ImageDecodeConstraint decodeConstraint,
        ImageFit? fitOverride = null,
        ColorToken placeholderBackground = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? altText = null,
        bool gapless = false,
        string? thumbHash = null,
        string? blurHash = null,
        int transitionMs = 0) =>
        _state.Image(
            in style,
            in source,
            fitOverride,
            placeholderBackground,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            altText,
            in decodeConstraint,
            gapless,
            thumbHash,
            blurHash,
            transitionMs);

    /// <summary>
    /// Emits an <c>&lt;Image&gt;</c> or <c>&lt;SvgImage&gt;</c> leaf node with an attached
    /// <see cref="ImageCrop"/> focal-point/zoom/SourceRect descriptor (0 B GC).
    /// </summary>
    public uint Image(
        in Style style,
        in ImageSource source,
        in ImageCrop crop,
        ImageFit? fitOverride = null,
        ColorToken placeholderBackground = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? altText = null,
        in ImageDecodeConstraint decodeConstraint = default,
        bool gapless = false,
        string? thumbHash = null,
        string? blurHash = null,
        int transitionMs = 0)
    {
        uint nodeIdx = _state.Image(
            in style,
            in source,
            fitOverride,
            placeholderBackground,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            altText,
            in decodeConstraint,
            gapless,
            thumbHash,
            blurHash,
            transitionMs);
        if (nodeIdx != ElementNode.NoneIndex && !crop.IsDefault)
        {
            _ = _state.TryAttachImageCrop(nodeIdx, in crop);
        }

        return nodeIdx;
    }
}
