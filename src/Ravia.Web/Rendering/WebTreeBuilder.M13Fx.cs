using System.Runtime.CompilerServices;
using Ravia.Bridge;

namespace Ravia.Web;

public ref partial struct WebTreeBuilder
{
    /// <summary>
    /// Active <see cref="RenderCapabilities"/> configured on the underlying scratch <see cref="FrameArena"/>
    /// (defaults to <see cref="RenderCapabilities.AllGpu"/> when no arena is bound).
    /// </summary>
    public readonly RenderCapabilities ActiveRenderCapabilities =>
        _scratchFrameBuilder.Arena?.ActiveCapabilities ?? RenderCapabilities.AllGpu;

    /// <summary>
    /// Updates <see cref="RenderCapabilities"/> on the underlying scratch <see cref="FrameArena"/> for
    /// capability-degradation verification and host policy control (0 B GC).
    /// </summary>
    public void SetRenderCapabilities(RenderCapabilities capabilities) =>
        _scratchFrameBuilder.Arena?.SetRenderCapabilities(capabilities);

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with an explicit UTF-8
    /// fallback CSS color value and static UTF-8 CSS classes (0 B steady-state GC).
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ReadOnlySpan<byte> fallbackCssColor,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = BuildSystemMaterialClassSlice(material, cssClass);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(cssClass, fallbackCssColor, default, useCssLiteral: true);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with an explicit UTF-8
    /// fallback CSS color value and zero-GC interpolated CSS classes.
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ReadOnlySpan<byte> fallbackCssColor,
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice userSlice = cssClass.Slice;
        WebUtf8Slice classSlice = BuildSystemMaterialClassSliceFromExisting(material, userSlice);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(_tree.GetSlice(userSlice), fallbackCssColor, default, useCssLiteral: true);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with an explicit UTF-8
    /// fallback CSS color value and a dynamic <see cref="string"/> CSS class expression.
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ReadOnlySpan<byte> fallbackCssColor,
        uint componentId,
        uint stableKey,
        string? cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice userSlice = _tree.AppendString(cssClass);
        WebUtf8Slice classSlice = BuildSystemMaterialClassSliceFromExisting(material, userSlice);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(_tree.GetSlice(userSlice), fallbackCssColor, default, useCssLiteral: true);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with a dynamic
    /// <see cref="ColorToken"/> fallback fill and static UTF-8 CSS classes (0 B steady-state GC).
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ColorToken fallbackColor,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = BuildSystemMaterialClassSlice(material, cssClass);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(cssClass, ReadOnlySpan<byte>.Empty, fallbackColor, useCssLiteral: false);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with a dynamic
    /// <see cref="ColorToken"/> fallback fill and zero-GC interpolated CSS classes.
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ColorToken fallbackColor,
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice userSlice = cssClass.Slice;
        WebUtf8Slice classSlice = BuildSystemMaterialClassSliceFromExisting(material, userSlice);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(_tree.GetSlice(userSlice), ReadOnlySpan<byte>.Empty, fallbackColor, useCssLiteral: false);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>
    /// Opens a region-scoped <c>&lt;SystemMaterial&gt;</c> semantic HTML container with a dynamic
    /// <see cref="ColorToken"/> fallback fill and a dynamic <see cref="string"/> CSS class expression.
    /// </summary>
    public int OpenSystemMaterial(
        WindowMaterial material,
        ColorToken fallbackColor,
        uint componentId,
        uint stableKey,
        string? cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice userSlice = _tree.AppendString(cssClass);
        WebUtf8Slice classSlice = BuildSystemMaterialClassSliceFromExisting(material, userSlice);
        WebUtf8Slice inlineStyleSlice = BuildSystemMaterialInlineStyle(_tree.GetSlice(userSlice), ReadOnlySpan<byte>.Empty, fallbackColor, useCssLiteral: false);
        return CommitSystemMaterialNode(componentId, stableKey, classSlice, inlineStyleSlice, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>Closes the active <see cref="OpenSystemMaterial(WindowMaterial, ReadOnlySpan{byte}, uint, uint, ReadOnlySpan{byte}, ushort, InteractionFlags, string?, string?)"/> container.</summary>
    public void CloseSystemMaterial() => PopParentElement();

    private readonly bool IsSystemMaterialDegraded(WindowMaterial material) =>
        material == WindowMaterial.None ||
        _webHost.AccessibilityPreferences.ShouldDegradeGlass ||
        (ActiveRenderCapabilities & RenderCapabilities.SystemMaterial) == 0;

    private WebUtf8Slice BuildSystemMaterialClassSlice(WindowMaterial material, ReadOnlySpan<byte> userClass)
    {
        int start = _tree.Utf8Length;
        AppendMaterialClassPrefix(material);
        if (!userClass.IsEmpty)
        {
            _ = _tree.AppendUtf8(" "u8);
            _ = _tree.AppendUtf8(userClass);
        }

        return new WebUtf8Slice(start, _tree.Utf8Length - start);
    }

    private WebUtf8Slice BuildSystemMaterialClassSliceFromExisting(WindowMaterial material, WebUtf8Slice userSlice)
    {
        int start = _tree.Utf8Length;
        AppendMaterialClassPrefix(material);
        if (userSlice.HasValue)
        {
            _ = _tree.AppendUtf8(" "u8);
            _ = _tree.AppendUtf8(_tree.GetSlice(userSlice));
        }

        return new WebUtf8Slice(start, _tree.Utf8Length - start);
    }

    private void AppendMaterialClassPrefix(WindowMaterial material)
    {
        _ = _tree.AppendUtf8("ravia-system-material "u8);
        _ = _tree.AppendUtf8(material switch
        {
            WindowMaterial.None => "ravia-material-none"u8,
            WindowMaterial.Glass => "ravia-material-glass"u8,
            WindowMaterial.Header => "ravia-material-header"u8,
            WindowMaterial.Popover => "ravia-material-popover"u8,
            WindowMaterial.HudWindow => "ravia-material-hud-window"u8,
            WindowMaterial.UnderWindowBackground => "ravia-material-under-window-background"u8,
            _ => "ravia-material-sidebar"u8,
        });
        if (IsSystemMaterialDegraded(material))
        {
            _ = _tree.AppendUtf8(" ravia-material-degraded"u8);
        }
    }

    private WebUtf8Slice BuildSystemMaterialInlineStyle(
        ReadOnlySpan<byte> userClass,
        ReadOnlySpan<byte> fallbackCssColor,
        ColorToken fallbackToken,
        bool useCssLiteral)
    {
        WebUtf8Slice bracketStyle = ExtractBracketDimensionStyle(userClass);
        int start = _tree.Utf8Length;
        if (bracketStyle.HasValue)
        {
            _ = _tree.AppendUtf8(_tree.GetSlice(bracketStyle));
        }

        if (useCssLiteral)
        {
            if (!fallbackCssColor.IsEmpty)
            {
                _ = _tree.AppendUtf8("--ravia-material-fallback:"u8);
                _ = _tree.AppendUtf8(fallbackCssColor);
                _ = _tree.AppendUtf8(";"u8);
            }
        }
        else if (fallbackToken.IsVisible)
        {
            _ = _tree.AppendUtf8("--ravia-material-fallback:"u8);
            WebFrameArenaStyleEmitter.AppendColorToken(_tree, fallbackToken, fallbackSurfaceForUnknownSlot: true);
            _ = _tree.AppendUtf8(";"u8);
        }

        int len = _tree.Utf8Length - start;
        return len > 0 ? new WebUtf8Slice(start, len) : WebUtf8Slice.Empty;
    }

    private int CommitSystemMaterialNode(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        WebUtf8Slice inlineStyleSlice,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel,
        string? testId)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Box,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = inlineStyleSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }
}
