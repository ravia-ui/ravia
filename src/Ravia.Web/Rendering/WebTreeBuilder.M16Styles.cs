using System.Diagnostics.CodeAnalysis;

namespace Ravia.Web;

/// <summary>
/// Stack-only RAII scope handle returned by <see cref="WebTreeBuilder.PushStyleScope(ReadOnlySpan{byte}, StyleScopeId)"/>.
/// Unwinds both the <see cref="WebNodeTree"/> <c>@scope</c> stack and the scratch <see cref="FrameBuilder"/>
/// <see cref="StyleScopeChain"/> safely and idempotently with <c>0 B</c> GC.
/// </summary>
public ref struct WebStyleScopeHandle
{
    private WebNodeTree? _tree;
    private int _expectedLogicalDepth;
    private StyleScopeHandle _scratchHandle;

    internal WebStyleScopeHandle(WebNodeTree? tree, int expectedLogicalDepth, StyleScopeHandle scratchHandle)
    {
        _tree = tree;
        _expectedLogicalDepth = expectedLogicalDepth;
        _scratchHandle = scratchHandle;
    }

    /// <summary>Pops this placement scope from both the Web tree and scratch <see cref="FrameBuilder"/>.</summary>
    public void Dispose()
    {
        if (_tree is not null)
        {
            _tree.PopWebStyleScope(_expectedLogicalDepth);
            _tree = null;
            _expectedLogicalDepth = 0;
        }

        _scratchHandle.Dispose();
    }
}

/// <summary>
/// Stack-only RAII scope handle returned by <see cref="WebTreeBuilder.PushDirection(TextDirection)"/>.
/// Unwinds both the child explicit <c>dir</c> stamp target on <see cref="WebNodeTree"/> and the scratch
/// <see cref="FrameBuilder"/> direction stack safely and idempotently with <c>0 B</c> GC.
/// </summary>
public ref struct WebDirectionScope
{
    private WebNodeTree? _tree;
    private TextDirection _previousChildDir;
    private DirectionScope _scratchScope;

    internal WebDirectionScope(WebNodeTree? tree, TextDirection previousChildDir, DirectionScope scratchScope)
    {
        _tree = tree;
        _previousChildDir = previousChildDir;
        _scratchScope = scratchScope;
    }

    /// <summary>Pops this direction scope from both the Web tree and scratch <see cref="FrameBuilder"/>.</summary>
    public void Dispose()
    {
        if (_tree is not null)
        {
            _tree.ActiveChildExplicitDirection = _previousChildDir;
            _tree = null;
            _previousChildDir = TextDirection.Inherit;
        }

        _scratchScope.Dispose();
    }
}

public ref partial struct WebTreeBuilder
{
    /// <summary>
    /// True when either an active design system is bound on the host or at least one <c>&lt;StyleScope&gt;</c>
    /// is open on the current Web tree (<c>0 B</c> GC). Used by Option A primitive metadata emission so
    /// unstyled apps emit zero extra DOM attributes while precompiled libraries and programmatic providers
    /// inside <c>&lt;StyleScope&gt;</c> always receive full M16 hooks.
    /// </summary>
    public readonly bool HasActiveStyleContext => _webHost.HasActiveDesignSystem || _tree.StyleScopeLogicalDepth > 0;

    /// <summary>Active <see cref="IStyleProvider"/> bound on the owning <see cref="ComponentHost"/>.</summary>
    public readonly IStyleProvider? ActiveStyleProvider
    {
        get
        {
            _webHost.MarkFrameReadStyleProvider();
            return _componentHost.ActiveStyleProvider;
        }
    }

    /// <summary>Returns the active responsive breakpoint bucket matching native <see cref="FrameBuilder"/>.</summary>
    public readonly StyleBreakpointBucket GetActiveBreakpointBucket() => _scratchFrameBuilder.GetActiveBreakpointBucket();

    /// <summary>
    /// Pushes a compile-time known <c>@scope</c> name and <see cref="StyleScopeId"/> onto both the Web
    /// node tree and the scratch <see cref="FrameBuilder"/> without emitting any DOM wrapper node (<c>0 B</c> GC).
    /// </summary>
    [UnscopedRef]
    public WebStyleScopeHandle PushStyleScope(ReadOnlySpan<byte> scopeNameUtf8, StyleScopeId scopeId)
    {
        if (scopeNameUtf8.IsEmpty && !scopeId.IsValid)
        {
            return default;
        }

        WebUtf8Slice nameSlice = scopeNameUtf8.IsEmpty
            ? (RaviaWebCssRegistry.TryGetStyleScopeNameUtf8(scopeId, out ReadOnlySpan<byte> registered)
                ? _tree.AppendUtf8(registered)
                : WebUtf8Slice.Empty)
            : _tree.AppendUtf8(scopeNameUtf8);

        int depth = _tree.PushWebStyleScope(nameSlice);
        StyleScopeHandle scratchHandle = scopeId.IsValid
            ? _scratchFrameBuilder.PushStyleScope(scopeId)
            : default;
        return new WebStyleScopeHandle(_tree, depth, scratchHandle);
    }

    /// <summary>
    /// Pushes a dynamic <c>@scope</c> name onto both the Web node tree and the scratch <see cref="FrameBuilder"/>
    /// without emitting any DOM wrapper node (<c>0 B</c> GC).
    /// </summary>
    [UnscopedRef]
    public WebStyleScopeHandle PushStyleScope(string? scopeName)
    {
        if (string.IsNullOrWhiteSpace(scopeName))
        {
            return default;
        }

        ReadOnlySpan<char> trimmed = scopeName.AsSpan().Trim();
        var scopeId = new StyleScopeId(StyleIdentityHash.Compute("scope:", trimmed));
        WebUtf8Slice nameSlice = _tree.AppendCharsAsUtf8(trimmed);
        int depth = _tree.PushWebStyleScope(nameSlice);
        StyleScopeHandle scratchHandle = _scratchFrameBuilder.PushStyleScope(scopeId);
        return new WebStyleScopeHandle(_tree, depth, scratchHandle);
    }

    /// <summary>
    /// Pushes a hashed <see cref="StyleScopeId"/> onto both the Web node tree (resolving its UTF-8 name
    /// from <see cref="RaviaWebCssRegistry"/>) and the scratch <see cref="FrameBuilder"/> (<c>0 B</c> GC).
    /// </summary>
    [UnscopedRef]
    public WebStyleScopeHandle PushStyleScope(StyleScopeId scopeId)
    {
        if (!scopeId.IsValid)
        {
            return default;
        }

        WebUtf8Slice nameSlice = RaviaWebCssRegistry.TryGetStyleScopeNameUtf8(scopeId, out ReadOnlySpan<byte> registered)
            ? _tree.AppendUtf8(registered)
            : WebUtf8Slice.Empty;
        int depth = _tree.PushWebStyleScope(nameSlice);
        StyleScopeHandle scratchHandle = _scratchFrameBuilder.PushStyleScope(scopeId);
        return new WebStyleScopeHandle(_tree, depth, scratchHandle);
    }

    /// <summary>
    /// Attaches M16 style target, optional variant, unstyled flag, and currently active <c>@scope</c>
    /// chain onto <paramref name="nodeIndex"/> (<c>0 B</c> GC).
    /// </summary>
    public void SetNodeStyleMetadata(
        int nodeIndex,
        ReadOnlySpan<byte> targetUtf8,
        ReadOnlySpan<byte> variantUtf8 = default,
        bool unstyled = false)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.NodesMutable[nodeIndex];
        if (!targetUtf8.IsEmpty)
        {
            node.StyleTargetUtf8 = _tree.AppendUtf8(targetUtf8);
        }

        if (!variantUtf8.IsEmpty)
        {
            node.StyleVariantUtf8 = _tree.AppendUtf8(variantUtf8);
        }

        node.IsUnstyled = unstyled;
        if (_tree.StyleScopeLogicalDepth > 0)
        {
            node.StyleScopesUtf8 = _tree.AppendActiveScopesSlice();
        }
    }

    /// <summary>
    /// Attaches M16 style target, optional string variant, unstyled flag, and active <c>@scope</c>
    /// chain onto <paramref name="nodeIndex"/> (<c>0 B</c> GC).
    /// </summary>
    public void SetNodeStyleMetadata(
        int nodeIndex,
        ReadOnlySpan<byte> targetUtf8,
        string? variant,
        bool unstyled = false)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.NodesMutable[nodeIndex];
        if (!targetUtf8.IsEmpty)
        {
            node.StyleTargetUtf8 = _tree.AppendUtf8(targetUtf8);
        }

        if (!string.IsNullOrWhiteSpace(variant))
        {
            node.StyleVariantUtf8 = _tree.AppendCharsAsUtf8(variant.AsSpan().Trim());
        }

        node.IsUnstyled = unstyled;
        if (_tree.StyleScopeLogicalDepth > 0)
        {
            node.StyleScopesUtf8 = _tree.AppendActiveScopesSlice();
        }
    }

    /// <summary>
    /// Attaches M16 style target, hashed <see cref="StyleVariantId"/> (resolved via <see cref="RaviaWebCssRegistry"/>),
    /// unstyled flag, and active <c>@scope</c> chain onto <paramref name="nodeIndex"/> (<c>0 B</c> GC).
    /// </summary>
    public void SetNodeStyleMetadata(
        int nodeIndex,
        ReadOnlySpan<byte> targetUtf8,
        StyleVariantId variantId,
        bool unstyled = false)
    {
        ReadOnlySpan<byte> variantUtf8 = variantId.IsValid &&
            RaviaWebCssRegistry.TryGetStyleVariantNameUtf8(variantId, out ReadOnlySpan<byte> registered)
            ? registered
            : ReadOnlySpan<byte>.Empty;
        SetNodeStyleMetadata(nodeIndex, targetUtf8, variantUtf8, unstyled);
    }

    /// <summary>
    /// Attaches M16 named sub-part metadata (<c>data-ravia-part-owner</c>, <c>data-ravia-part</c>),
    /// optional variant, unstyled flag, and active <c>@scope</c> chain onto <paramref name="nodeIndex"/> (<c>0 B</c> GC).
    /// </summary>
    public void SetNodePartMetadata(
        int nodeIndex,
        ReadOnlySpan<byte> partOwnerTargetUtf8,
        ReadOnlySpan<byte> partNameUtf8,
        ReadOnlySpan<byte> variantUtf8 = default,
        bool unstyled = false)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.NodesMutable[nodeIndex];
        if (!partOwnerTargetUtf8.IsEmpty)
        {
            node.StylePartOwnerUtf8 = _tree.AppendUtf8(partOwnerTargetUtf8);
        }

        if (!partNameUtf8.IsEmpty)
        {
            node.StylePartUtf8 = _tree.AppendUtf8(partNameUtf8);
        }

        if (!variantUtf8.IsEmpty)
        {
            node.StyleVariantUtf8 = _tree.AppendUtf8(variantUtf8);
        }

        node.IsUnstyled = unstyled;
        if (_tree.StyleScopeLogicalDepth > 0)
        {
            node.StyleScopesUtf8 = _tree.AppendActiveScopesSlice();
        }
    }

    /// <summary>
    /// Attaches an explicit HTML <c>dir</c> attribute (<c>rtl</c> or <c>ltr</c>) onto
    /// <paramref name="nodeIndex"/> so browser CSS <c>:dir(ltr)</c>/<c>:dir(rtl)</c> selectors match
    /// Ravia layout directionality (<c>dir-rtl</c>, <c>dir-ltr</c>, <c>PushDirection</c>) (<c>0 B</c> GC).
    /// When <paramref name="nodeIndex"/> is the currently open container element, also pushes
    /// <paramref name="direction"/> onto the scratch <see cref="FrameBuilder"/> until the container closes so
    /// <see cref="IsRtl"/> and Tier-3 fallback children resolve the exact subtree direction.
    /// <see cref="TextDirection.Auto"/> is text-only (<c>unicode-bidi: plaintext</c>) in Ravia and never
    /// emits an HTML <c>dir="auto"</c> attribute that would flip Flexbox layout direction on Web.
    /// </summary>
    public void SetNodeDirection(int nodeIndex, TextDirection direction)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount ||
            direction is not (TextDirection.Ltr or TextDirection.Rtl))
        {
            return;
        }

        _tree.NodesMutable[nodeIndex].TextDirection = direction;
        if (nodeIndex == _tree.CurrentParentIndex)
        {
            if (_tree.MarkCurrentParentPushedDirection())
            {
                _scratchFrameBuilder.PushDirectionRaw(direction);
            }
            else
            {
                _scratchFrameBuilder.PopDirectionRaw();
                _scratchFrameBuilder.PushDirectionRaw(direction);
            }
        }
    }

    internal void SetTranslatedNodeDirection(int nodeIndex, TextDirection direction)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount ||
            direction is not (TextDirection.Ltr or TextDirection.Rtl))
        {
            return;
        }

        _tree.NodesMutable[nodeIndex].TextDirection = direction;
    }

    internal void PopParentElement()
    {
        if (_tree.PopParent(out bool poppedDirection) && poppedDirection)
        {
            _scratchFrameBuilder.PopDirectionRaw();
        }
    }

    internal static void RenderStyleScopeAdapter(StyleScope component, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        _ = selfId;
        if (!component.ChildContent.HasValue)
        {
            return;
        }

        StyleScopeId scopeId = component.EffectiveScopeId;
        if (!scopeId.IsValid)
        {
            b.InvokeFragment(component.ChildContent);
            return;
        }

        if (component.ScopeId.IsValid)
        {
            if (RaviaWebCssRegistry.TryGetStyleScopeNameUtf8(component.ScopeId, out ReadOnlySpan<byte> registered))
            {
                using WebStyleScopeHandle scope = b.PushStyleScope(registered, component.ScopeId);
                b.InvokeFragment(component.ChildContent);
            }
            else if (!string.IsNullOrWhiteSpace(component.Name) &&
                     new StyleScopeId(StyleIdentityHash.Compute("scope:", component.Name.AsSpan().Trim())) == component.ScopeId)
            {
                using WebStyleScopeHandle scope = b.PushStyleScope(component.Name);
                b.InvokeFragment(component.ChildContent);
            }
            else
            {
                using WebStyleScopeHandle scope = b.PushStyleScope(component.ScopeId);
                b.InvokeFragment(component.ChildContent);
            }

            return;
        }

        using WebStyleScopeHandle nameScope = b.PushStyleScope(component.Name);
        b.InvokeFragment(component.ChildContent);
    }

    /// <summary>
    /// Pushes a zero-GC <see cref="TextDirection"/> scope onto both the scratch <see cref="FrameBuilder"/>
    /// (so <see cref="IsRtl"/>, <see cref="StyleOverride"/> logical edge resolution, and Tier-3 fallback children
    /// match native <see cref="FrameBuilder.PushDirection(TextDirection)"/>) and the active child-root <c>dir</c>
    /// attribute stamp target (<c>Ltr</c>/<c>Rtl</c> only; <see cref="TextDirection.Auto"/> never stamps HTML
    /// <c>dir="auto"</c>).
    /// </summary>
    [UnscopedRef]
    public WebDirectionScope PushDirection(TextDirection direction)
    {
        if (direction == TextDirection.Inherit)
        {
            return default;
        }

        TextDirection previousChildDir = _tree.ActiveChildExplicitDirection;
        _tree.ActiveChildExplicitDirection = direction is TextDirection.Ltr or TextDirection.Rtl
            ? direction
            : TextDirection.Inherit;
        DirectionScope scratchScope = _scratchFrameBuilder.PushDirection(direction);
        return new WebDirectionScope(_tree, previousChildDir, scratchScope);
    }
}
