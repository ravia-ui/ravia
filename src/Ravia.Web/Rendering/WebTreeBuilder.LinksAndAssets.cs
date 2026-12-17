using System.Buffers.Text;
using System.Runtime.CompilerServices;

namespace Ravia.Web;

public ref partial struct WebTreeBuilder
{
    /// <summary>
    /// Sets a single-hop CSS class hint for the immediately following <see cref="RenderChild"/> call
    /// (zero GC; consumed and cleared atomically inside <see cref="RenderChild"/> so ancestor classes
    /// never bleed into nested child components).
    /// </summary>
    public void SetNextChildClassHint(ReadOnlySpan<byte> cssClass) =>
        _nextChildClassHint = _tree.AppendUtf8(cssClass);

    /// <summary>Sets a single-hop interpolated CSS class hint for the next <see cref="RenderChild"/> call (0 B GC).</summary>
    public void SetNextChildClassHint([InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass) =>
        _nextChildClassHint = cssClass.Slice;

    /// <summary>Sets a single-hop dynamic CSS class hint for the next <see cref="RenderChild"/> call.</summary>
    public void SetNextChildClassHint(string? cssClass) =>
        _nextChildClassHint = _tree.AppendString(cssClass);

    /// <summary>
    /// Gets the raw UTF-8 CSS class hint passed by the direct parent component for the currently
    /// rendering child (empty when omitted or inside a <see cref="RenderFragment"/>).
    /// </summary>
    public readonly ReadOnlySpan<byte> CurrentChildClassHint => _tree.GetSlice(_currentChildClassHint);

    /// <summary>
    /// Opens a semantic <c>&lt;a href="..."&gt;</c> element for SPA or external navigation (<c>0 B</c> steady-state GC).
    /// </summary>
    public int OpenAnchor(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        string? href,
        bool isSpaLink = true,
        bool replace = false,
        bool isActive = false,
        bool isDisabled = false,
        ushort eventSlotId = 0,
        string? target = null,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        return OpenAnchorWithClassSlice(
            componentId,
            stableKey,
            classSlice,
            href,
            isSpaLink,
            replace,
            isActive,
            isDisabled,
            eventSlotId,
            target,
            ariaLabel,
            testId);
    }

    internal int OpenAnchorWithClassSlice(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        string? href,
        bool isSpaLink,
        bool replace,
        bool isActive,
        bool isDisabled,
        ushort eventSlotId,
        string? target,
        string? ariaLabel,
        string? testId)
    {
        WebNodeFlags nodeFlags = WebNodeFlags.None;
        if (isSpaLink) nodeFlags |= WebNodeFlags.AnchorSpaLink;
        if (replace) nodeFlags |= WebNodeFlags.AnchorReplace;
        if (isActive) nodeFlags |= WebNodeFlags.AnchorActive;
        if (isDisabled) nodeFlags |= WebNodeFlags.AnchorDisabled;

        InteractionFlags interaction = isDisabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable;

        WebUtf8Slice safeHrefSlice = WebLinkAdapters.IsSafeHref(href)
            ? _tree.AppendString(href)
            : WebUtf8Slice.Empty;

        var node = new WebNode
        {
            Kind = WebNodeKind.Anchor,
            InteractionFlags = interaction,
            NodeFlags = nodeFlags,
            EventSlotId = isDisabled ? (ushort)0 : eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = safeHrefSlice,
            SecondaryPayloadUtf8 = _tree.AppendString(target),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>
    /// Emits a semantic <c>&lt;img&gt;</c> element from a typed <see cref="ImageSource"/> (resolving
    /// <c>asset://</c>, embedded assembly resources, HTTP(S) URIs, and inline <see cref="ImageSourceKind.SvgMarkup"/>
    /// with <c>0 B</c> steady-state GC).
    /// </summary>
    public void Image(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        in ImageSource source,
        string? alt = null,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        WebUtf8Slice resolvedSrc = RaviaWebAssetRegistry.ResolveImageSourceToUtf8Slice(_tree, in source);
        EmitImageCore(componentId, stableKey, classSlice, resolvedSrc, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    /// <summary>Emits a semantic <c>&lt;img&gt;</c> from an <see cref="ImageSource"/> with an interpolated class.</summary>
    public void Image(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        in ImageSource source,
        string? alt = null,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice resolvedSrc = RaviaWebAssetRegistry.ResolveImageSourceToUtf8Slice(_tree, in source);
        EmitImageCore(componentId, stableKey, cssClass.Slice, resolvedSrc, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    /// <summary>Emits a semantic <c>&lt;img&gt;</c> from an <see cref="ImageSource"/> with a dynamic class.</summary>
    public void Image(
        uint componentId,
        uint stableKey,
        string? cssClass,
        in ImageSource source,
        string? alt = null,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        WebUtf8Slice resolvedSrc = RaviaWebAssetRegistry.ResolveImageSourceToUtf8Slice(_tree, in source);
        EmitImageCore(componentId, stableKey, classSlice, resolvedSrc, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    private void EmitImageCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        WebUtf8Slice resolvedSrc,
        string? alt,
        ushort eventSlotId,
        float focalX,
        float focalY,
        float zoom,
        string? ariaLabel = null,
        string? testId = null)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Image,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = BuildImageInlineStyle(classSlice, focalX, focalY, zoom),
            PrimaryPayloadUtf8 = resolvedSrc,
            SecondaryPayloadUtf8 = _tree.AppendString(alt),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    private WebUtf8Slice BuildImageInlineStyle(WebUtf8Slice classSlice, float focalX, float focalY, float zoom)
    {
        WebUtf8Slice baseStyle = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice));
        float fx = float.IsFinite(focalX) ? Math.Clamp(focalX, 0f, 1f) : 0.5f;
        float fy = float.IsFinite(focalY) ? Math.Clamp(focalY, 0f, 1f) : 0.5f;
        float z = float.IsFinite(zoom) ? Math.Clamp(zoom, 1f, 16f) : 1f;
        bool hasFocal = MathF.Abs(fx - 0.5f) > 0.0005f || MathF.Abs(fy - 0.5f) > 0.0005f;
        bool hasZoom = z > 1.0005f;
        if (!hasFocal && !hasZoom)
        {
            return baseStyle;
        }

        int start = _tree.Utf8Length;
        if (baseStyle.Length > 0)
        {
            // Copy existing bracket-dimension style into the combined slice before appending crop styles.
            int baseLen = baseStyle.Length;
            Span<byte> copy = baseLen <= 256 ? stackalloc byte[baseLen] : new byte[baseLen];
            _tree.GetSlice(baseStyle).CopyTo(copy);
            _ = _tree.AppendUtf8(copy);
        }

        Span<byte> numBuf = stackalloc byte[32];
        _ = _tree.AppendUtf8("object-position:"u8);
        AppendCompactFloatUtf8(fx * 100f, numBuf);
        _ = _tree.AppendUtf8("% "u8);
        AppendCompactFloatUtf8(fy * 100f, numBuf);
        _ = _tree.AppendUtf8("%;"u8);

        if (hasZoom)
        {
            // Match WebGpuImageFit.FocalClampedWindow so HTML zoom-crop aligns with GPU UV crop
            // and clip-path:inset(...) prevents zoomed <img> pixels from bleeding outside its layout box.
            float invZ = 1f / z;
            float margin = MathF.Max(1e-4f, 1f - invZ);
            float ox = Math.Clamp(fx - (0.5f * invZ), 0f, margin) / margin;
            float oy = Math.Clamp(fy - (0.5f * invZ), 0f, margin) / margin;
            float insetScale = (1f - invZ) * 100f;

            _ = _tree.AppendUtf8("transform:scale("u8);
            AppendCompactFloatUtf8(z, numBuf);
            _ = _tree.AppendUtf8(");transform-origin:"u8);
            AppendCompactFloatUtf8(ox * 100f, numBuf);
            _ = _tree.AppendUtf8("% "u8);
            AppendCompactFloatUtf8(oy * 100f, numBuf);
            _ = _tree.AppendUtf8("%;clip-path:inset("u8);
            AppendCompactFloatUtf8(oy * insetScale, numBuf);
            _ = _tree.AppendUtf8("% "u8);
            AppendCompactFloatUtf8((1f - ox) * insetScale, numBuf);
            _ = _tree.AppendUtf8("% "u8);
            AppendCompactFloatUtf8((1f - oy) * insetScale, numBuf);
            _ = _tree.AppendUtf8("% "u8);
            AppendCompactFloatUtf8(ox * insetScale, numBuf);
            _ = _tree.AppendUtf8("%);"u8);
        }

        return new WebUtf8Slice(start, _tree.Utf8Length - start);
    }

    private void AppendCompactFloatUtf8(float value, scoped Span<byte> numBuf)
    {
        float rounded = MathF.Round(value, 2);
        if (rounded == 0f)
        {
            rounded = 0f;
        }

        if (MathF.Abs(rounded) < 1e13f)
        {
            int written = WebNodeTree.WriteFloat2DecimalsAscii(rounded, numBuf);
            _ = _tree.AppendUtf8(numBuf.Slice(0, written));
            return;
        }

        if (Utf8Formatter.TryFormat(rounded, numBuf, out int fallbackWritten))
        {
            _ = _tree.AppendUtf8(numBuf.Slice(0, fallbackWritten));
        }
    }

    /// <summary>Emits a monochrome SVG mask icon from a resolved static asset URL (<c>0 B</c> steady-state GC).</summary>
    public void IconSrc(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ReadOnlySpan<byte> resolvedUrlUtf8,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitIconSrcCore(componentId, stableKey, _tree.AppendUtf8(cssClass), RaviaWebAssetRegistry.ResolveUtf8ToUtf8Slice(_tree, resolvedUrlUtf8), eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a resolved static asset URL with an interpolated class.</summary>
    public void IconSrc(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ReadOnlySpan<byte> resolvedUrlUtf8,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitIconSrcCore(componentId, stableKey, cssClass.Slice, RaviaWebAssetRegistry.ResolveUtf8ToUtf8Slice(_tree, resolvedUrlUtf8), eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a resolved static asset URL with a dynamic class.</summary>
    public void IconSrc(
        uint componentId,
        uint stableKey,
        string? cssClass,
        ReadOnlySpan<byte> resolvedUrlUtf8,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitIconSrcCore(componentId, stableKey, _tree.AppendString(cssClass), RaviaWebAssetRegistry.ResolveUtf8ToUtf8Slice(_tree, resolvedUrlUtf8), eventSlotId, ariaLabel, testId);
    }

    /// <summary>
    /// Emits a monochrome SVG mask icon directly from a <see cref="RaviaIconAsset"/>'s parsed
    /// <see cref="RaviaIconAsset.PathUtf8"/> into a percent-encoded <c>data:image/svg+xml;utf8,...</c>
    /// UTF-8 slab slice (<c>0 B</c> steady-state GC).
    /// </summary>
    public void IconAsset(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        RaviaIconAsset? asset,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = asset is not null && asset.IsValid
            ? RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, asset.PathUtf8, asset.ViewBox, asset.DefaultStrokeWidth)
            : WebUtf8Slice.Empty;
        EmitIconSrcCore(componentId, stableKey, _tree.AppendUtf8(cssClass), srcSlice, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a <see cref="RaviaIconAsset"/> with an interpolated class.</summary>
    public void IconAsset(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        RaviaIconAsset? asset,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = asset is not null && asset.IsValid
            ? RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, asset.PathUtf8, asset.ViewBox, asset.DefaultStrokeWidth)
            : WebUtf8Slice.Empty;
        EmitIconSrcCore(componentId, stableKey, cssClass.Slice, srcSlice, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a <see cref="RaviaIconAsset"/> with a dynamic class.</summary>
    public void IconAsset(
        uint componentId,
        uint stableKey,
        string? cssClass,
        RaviaIconAsset? asset,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = asset is not null && asset.IsValid
            ? RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, asset.PathUtf8, asset.ViewBox, asset.DefaultStrokeWidth)
            : WebUtf8Slice.Empty;
        EmitIconSrcCore(componentId, stableKey, _tree.AppendString(cssClass), srcSlice, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a raw SVG <c>d</c> path string (<c>0 B</c> steady-state GC).</summary>
    public void IconPath(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        string? svgPath,
        float viewBox = 24f,
        float strokeWidth = 0f,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = BuildIconPathDataUrl(svgPath, viewBox, strokeWidth);
        EmitIconSrcCore(componentId, stableKey, _tree.AppendUtf8(cssClass), srcSlice, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a raw SVG <c>d</c> path with an interpolated class.</summary>
    public void IconPath(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        string? svgPath,
        float viewBox = 24f,
        float strokeWidth = 0f,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = BuildIconPathDataUrl(svgPath, viewBox, strokeWidth);
        EmitIconSrcCore(componentId, stableKey, cssClass.Slice, srcSlice, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a monochrome SVG mask icon from a raw SVG <c>d</c> path with a dynamic class.</summary>
    public void IconPath(
        uint componentId,
        uint stableKey,
        string? cssClass,
        string? svgPath,
        float viewBox = 24f,
        float strokeWidth = 0f,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = BuildIconPathDataUrl(svgPath, viewBox, strokeWidth);
        EmitIconSrcCore(componentId, stableKey, _tree.AppendString(cssClass), srcSlice, eventSlotId, ariaLabel, testId);
    }

    private WebUtf8Slice BuildIconPathDataUrl(string? svgPath, float viewBox, float strokeWidth)
    {
        if (string.IsNullOrWhiteSpace(svgPath))
        {
            return WebUtf8Slice.Empty;
        }

        // Convert UTF-16 path onto stackalloc (<= 512 B) or slab without heap allocation in steady state.
        int maxBytes = System.Text.Encoding.UTF8.GetMaxByteCount(svgPath.Length);
        if (maxBytes <= 1024)
        {
            Span<byte> stackBuf = stackalloc byte[maxBytes];
            int written = System.Text.Encoding.UTF8.GetBytes(svgPath.AsSpan(), stackBuf);
            return RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, stackBuf.Slice(0, written), viewBox, strokeWidth);
        }

        WebUtf8Slice rawSlice = _tree.AppendString(svgPath);
        return RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, _tree.GetSlice(rawSlice), viewBox, strokeWidth);
    }

    private void EmitIconSrcCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        WebUtf8Slice srcSlice,
        ushort eventSlotId,
        string? ariaLabel,
        string? testId)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Icon,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = srcSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }
}
