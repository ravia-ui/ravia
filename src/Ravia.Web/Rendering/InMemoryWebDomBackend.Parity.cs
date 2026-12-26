using System.Buffers.Text;
using System.Text;

namespace Ravia.Web;

public sealed partial class InMemoryWebDomBackend
{
    private struct ExtraAttrEntry
    {
        public bool Active;
        public int NameOff;
        public int NameLen;
        public int ValOff;
        public int ValLen;
        public int NextSlot;
    }

    private ExtraAttrEntry[] _extraAttrs = new ExtraAttrEntry[128];
    private int _extraAttrCount;
    private WebViewportSnapshot _viewportSnapshot = WebViewportSnapshot.Default;
    private bool _reducedMotion;
    private bool _reducedTransparency;
    private bool _highContrast;
    private bool _invertColors;
    private byte[] _activeDesignSystemUtf8 = new byte[64];
    private int _activeDesignSystemLen;
    private TextDirection _rootDirection = TextDirection.Inherit;
    private int _environmentPrefsPatchCount;
    private int _syncOverlayCount;
    private int _setScrollOffsetCount;

    /// <summary>True when <c>data-ravia-reduced-motion="1"</c> is active on the root element.</summary>
    public bool IsReducedMotion => _reducedMotion;

    /// <summary>True when <c>data-ravia-reduced-transparency="1"</c> is active on the root element.</summary>
    public bool IsReducedTransparency => _reducedTransparency;

    /// <summary>True when <c>data-ravia-high-contrast="1"</c> is active on the root element.</summary>
    public bool IsHighContrast => _highContrast;

    /// <summary>True when <c>data-ravia-invert-colors="1"</c> is active on the root element.</summary>
    public bool IsInvertColors => _invertColors;

    /// <summary>Current root <c>data-ravia-system</c> value (empty when omitted).</summary>
    public string ActiveDesignSystem =>
        _activeDesignSystemLen > 0
            ? Encoding.UTF8.GetString(_activeDesignSystemUtf8, 0, _activeDesignSystemLen)
            : string.Empty;

    /// <summary>Effective HTML <c>dir</c> attribute active on the root element (<see cref="TextDirection.Inherit"/> when omitted).</summary>
    public TextDirection RootDirection => _rootDirection;

    /// <summary>Total number of <see cref="WebDomPatchOp.SetEnvironmentPrefs"/> patches applied.</summary>
    public int EnvironmentPrefsPatchCount => _environmentPrefsPatchCount;

    /// <summary>Total number of <see cref="WebDomPatchOp.SyncOverlay"/> patches applied.</summary>
    public int SyncOverlayCount => _syncOverlayCount;

    /// <summary>Total number of <see cref="WebDomPatchOp.SetScrollOffset"/> patches applied.</summary>
    public int SetScrollOffsetCount => _setScrollOffsetCount;

    /// <summary>Total number of currently active DOM nodes.</summary>
    public int ActiveNodeCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _nodeCount; i++)
            {
                if (_nodes[i].Active) count++;
            }

            return count;
        }
    }

    /// <summary>Counts active DOM nodes of the specified <see cref="WebNodeKind"/>.</summary>
    public int CountActiveNodes(WebNodeKind kind)
    {
        int count = 0;
        for (int i = 0; i < _nodeCount; i++)
        {
            if (_nodes[i].Active && _nodes[i].Kind == kind) count++;
        }

        return count;
    }

    /// <summary>Finds the first active node carrying a matching <c>role</c> attribute and returns its routing metadata.</summary>
    public bool TryFindNodeByRole(string role, out uint componentId, out uint stableKey, out ushort eventSlotId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (!n.Active) continue;
            int cur = n.FirstExtraAttrSlot;
            while (cur >= 0)
            {
                ref readonly ExtraAttrEntry attr = ref _extraAttrs[cur];
                if (attr.Active &&
                    string.Equals(Decode(attr.NameOff, attr.NameLen), "role", StringComparison.Ordinal) &&
                    string.Equals(Decode(attr.ValOff, attr.ValLen), role, StringComparison.Ordinal))
                {
                    componentId = n.ComponentId;
                    stableKey = n.StableKey;
                    eventSlotId = n.EventSlotId;
                    return true;
                }

                cur = attr.NextSlot;
            }
        }

        componentId = 0u;
        stableKey = 0u;
        eventSlotId = 0;
        return false;
    }

    /// <summary>Counts active text nodes whose primary text starts with <paramref name="prefix"/>.</summary>
    public int CountTextNodesStartingWith(string prefix)
    {
        int count = 0;
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active &&
                n.Kind == WebNodeKind.Text &&
                n.TextLen > 0 &&
                Decode(n.TextOff, n.TextLen).StartsWith(prefix, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Finds the first active node matching <c>data-testid</c> and returns its routing metadata.</summary>
    public bool TryFindNodeByTestId(string testId, out uint componentId, out uint stableKey, out ushort eventSlotId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.TestIdLen > 0 && string.Equals(Decode(n.TestIdOff, n.TestIdLen), testId, StringComparison.Ordinal))
            {
                componentId = n.ComponentId;
                stableKey = n.StableKey;
                eventSlotId = n.EventSlotId;
                return true;
            }
        }

        componentId = 0u;
        stableKey = 0u;
        eventSlotId = 0;
        return false;
    }

    /// <summary>Reads the latest programmatic scroll offset applied to (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool TryGetNodeScrollOffset(uint componentId, uint stableKey, out float scrollLeft, out float scrollTop)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.ComponentId == componentId && n.StableKey == stableKey && n.HasScrollOffset)
            {
                scrollLeft = n.ScrollLeft;
                scrollTop = n.ScrollTop;
                return true;
            }
        }

        scrollLeft = 0f;
        scrollTop = 0f;
        return false;
    }

    /// <summary>Reads an arbitrary attribute stored on (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool TryGetNodeAttribute(uint componentId, uint stableKey, string attrName, out string value)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (!n.Active || n.ComponentId != componentId || n.StableKey != stableKey)
            {
                continue;
            }

            int cur = n.FirstExtraAttrSlot;
            while (cur >= 0)
            {
                ref readonly ExtraAttrEntry attr = ref _extraAttrs[cur];
                if (attr.Active && string.Equals(Decode(attr.NameOff, attr.NameLen), attrName, StringComparison.Ordinal))
                {
                    value = Decode(attr.ValOff, attr.ValLen);
                    return true;
                }

                cur = attr.NextSlot;
            }
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Reads the CSS <c>class</c> attribute stored on (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool TryGetNodeClass(uint componentId, uint stableKey, out string cssClass)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.ComponentId == componentId && n.StableKey == stableKey)
            {
                cssClass = Decode(n.ClassOff, n.ClassLen);
                return true;
            }
        }

        cssClass = string.Empty;
        return false;
    }

    /// <summary>Reads the inline CSS <c>style</c> attribute stored on (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool TryGetNodeInlineStyle(uint componentId, uint stableKey, out string inlineStyle)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.ComponentId == componentId && n.StableKey == stableKey)
            {
                inlineStyle = Decode(n.StyleOff, n.StyleLen);
                return true;
            }
        }

        inlineStyle = string.Empty;
        return false;
    }

    /// <summary>Reads the stable DOM node identifier assigned to (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool TryGetNodeDomId(uint componentId, uint stableKey, out uint domNodeId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.ComponentId == componentId && n.StableKey == stableKey)
            {
                domNodeId = n.DomNodeId;
                return true;
            }
        }

        domNodeId = 0u;
        return false;
    }

    /// <summary>Simulates a browser <c>ResizeObserver</c> viewport update and forwards it to <paramref name="host"/>.</summary>
    public bool SimulateResize(
        RaviaWebHost host,
        float width,
        float height,
        float dpiScale = 1f,
        InputModality modality = InputModality.Pointer,
        SafeAreaInsets safeArea = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        _viewportSnapshot = new WebViewportSnapshot(width, height, dpiScale, modality, safeArea);
        _viewport = _viewportSnapshot.ToLayoutBox();
        return host.UpdateViewport(in _viewportSnapshot);
    }

    /// <summary>Simulates a browser <c>matchMedia</c> preference update and forwards it to <paramref name="host"/>.</summary>
    public bool SimulateMediaPreferences(RaviaWebHost host, in AccessibilityPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.UpdateMediaPreferences(in preferences);
    }

    private void ResetParityState()
    {
        _extraAttrCount = 0;
        _activeDesignSystemLen = 0;
        _rootDirection = TextDirection.Inherit;
    }

    private void ApplyParityOp(WebDomPatchOp op, uint domNodeId, ushort flags, ReadOnlySpan<byte> p1, ReadOnlySpan<byte> p2)
    {
        switch (op)
        {
            case WebDomPatchOp.SetEnvironmentPrefs:
                _environmentPrefsPatchCount++;
                _isDarkTheme = (flags & (1 << 0)) != 0;
                _reducedMotion = (flags & (1 << 1)) != 0;
                _reducedTransparency = (flags & (1 << 2)) != 0;
                _highContrast = (flags & (1 << 3)) != 0;
                _invertColors = (flags & (1 << 4)) != 0;
                if ((flags & (1 << 5)) != 0 && !p2.IsEmpty)
                {
                    if (p2.Length > _activeDesignSystemUtf8.Length)
                    {
                        _activeDesignSystemUtf8 = new byte[Math.Max(p2.Length, _activeDesignSystemUtf8.Length * 2)];
                    }

                    p2.CopyTo(_activeDesignSystemUtf8);
                    _activeDesignSystemLen = p2.Length;
                }
                else
                {
                    _activeDesignSystemLen = 0;
                }

                _rootDirection = (flags & (1 << 6)) != 0
                    ? ((flags & (1 << 7)) != 0 ? TextDirection.Rtl : TextDirection.Ltr)
                    : TextDirection.Inherit;

                return;

            case WebDomPatchOp.SyncOverlay:
                {
                    _syncOverlayCount++;
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        const ushort overlayMask = (ushort)(
                            WebNodeFlags.OverlayOpen |
                            WebNodeFlags.OverlayTooltip |
                            WebNodeFlags.OverlayDismissOnOutsideClick |
                            WebNodeFlags.OverlayModal |
                            WebNodeFlags.OverlayTrapFocus);
                        _nodes[idx].Flags = (ushort)((_nodes[idx].Flags & ~overlayMask) | (flags & overlayMask));
                        StoreSlice(p1, out _nodes[idx].OverlayAnchorOff, out _nodes[idx].OverlayAnchorLen);
                        StoreSlice(p2, out _nodes[idx].OverlayPlacementOff, out _nodes[idx].OverlayPlacementLen);
                    }

                    return;
                }

            case WebDomPatchOp.SetScrollOffset:
                {
                    _setScrollOffsetCount++;
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0 && TryParseScrollOffsetAscii(p1, out float sx, out float sy))
                    {
                        _nodes[idx].HasScrollOffset = true;
                        _nodes[idx].ScrollLeft = sx;
                        _nodes[idx].ScrollTop = sy;
                    }

                    return;
                }
        }
    }

    private static bool TryParseScrollOffsetAscii(ReadOnlySpan<byte> payload, out float sx, out float sy)
    {
        sx = 0f;
        sy = 0f;
        int sep = payload.IndexOf((byte)'|');
        if (sep <= 0 || sep >= payload.Length - 1)
        {
            return false;
        }

        return Utf8Parser.TryParse(payload.Slice(0, sep), out sx, out _) &&
            Utf8Parser.TryParse(payload.Slice(sep + 1), out sy, out _);
    }

    private void SetExtraAttr(int nodeSlot, ReadOnlySpan<byte> name, ReadOnlySpan<byte> val)
    {
        if (name.IsEmpty) return;

        int cur = _nodes[nodeSlot].FirstExtraAttrSlot;
        while (cur >= 0)
        {
            ref ExtraAttrEntry entry = ref _extraAttrs[cur];
            if (entry.Active && _utf8.AsSpan(entry.NameOff, entry.NameLen).SequenceEqual(name))
            {
                StoreSlice(val, out entry.ValOff, out entry.ValLen);
                return;
            }

            cur = entry.NextSlot;
        }

        int slot = AllocateExtraAttrSlot();
        StoreSlice(name, out int nameOff, out int nameLen);
        StoreSlice(val, out int valOff, out int valLen);
        _extraAttrs[slot] = new ExtraAttrEntry
        {
            Active = true,
            NameOff = nameOff,
            NameLen = nameLen,
            ValOff = valOff,
            ValLen = valLen,
            NextSlot = _nodes[nodeSlot].FirstExtraAttrSlot,
        };
        _nodes[nodeSlot].FirstExtraAttrSlot = slot;
    }

    private void RemoveExtraAttr(int nodeSlot, ReadOnlySpan<byte> name)
    {
        if (name.IsEmpty) return;

        int prev = -1;
        int cur = _nodes[nodeSlot].FirstExtraAttrSlot;
        while (cur >= 0)
        {
            int next = _extraAttrs[cur].NextSlot;
            if (_extraAttrs[cur].Active && _utf8.AsSpan(_extraAttrs[cur].NameOff, _extraAttrs[cur].NameLen).SequenceEqual(name))
            {
                if (prev < 0) _nodes[nodeSlot].FirstExtraAttrSlot = next;
                else _extraAttrs[prev].NextSlot = next;
                _extraAttrs[cur] = default;
                _extraAttrs[cur].NextSlot = -1;
                return;
            }

            prev = cur;
            cur = next;
        }
    }

    private void ClearExtraAttrs(int nodeSlot)
    {
        int cur = _nodes[nodeSlot].FirstExtraAttrSlot;
        while (cur >= 0)
        {
            int next = _extraAttrs[cur].NextSlot;
            _extraAttrs[cur] = default;
            _extraAttrs[cur].NextSlot = -1;
            cur = next;
        }

        _nodes[nodeSlot].FirstExtraAttrSlot = -1;
    }

    private int AllocateExtraAttrSlot()
    {
        for (int i = 0; i < _extraAttrCount; i++)
        {
            if (!_extraAttrs[i].Active) return i;
        }

        if (_extraAttrCount == _extraAttrs.Length)
        {
            Array.Resize(ref _extraAttrs, _extraAttrs.Length * 2);
        }

        return _extraAttrCount++;
    }

    private void AppendRootEnvironmentAttrs(StringBuilder sb)
    {
        if (_activeDesignSystemLen > 0)
        {
            sb.Append(" data-ravia-system=\"")
                .Append(Encoding.UTF8.GetString(_activeDesignSystemUtf8, 0, _activeDesignSystemLen))
                .Append('"');
        }

        if (_rootDirection == TextDirection.Rtl) sb.Append(" dir=\"rtl\"");
        else if (_rootDirection == TextDirection.Ltr) sb.Append(" dir=\"ltr\"");
        if (_reducedMotion) sb.Append(" data-ravia-reduced-motion=\"1\"");
        if (_reducedTransparency) sb.Append(" data-ravia-reduced-transparency=\"1\"");
        if (_highContrast) sb.Append(" data-ravia-high-contrast=\"1\"");
        if (_invertColors) sb.Append(" data-ravia-invert-colors=\"1\"");
    }

    private void AppendExtraAttrsHtml(StringBuilder sb, in StoredNode n)
    {
        int cur = n.FirstExtraAttrSlot;
        while (cur >= 0)
        {
            ref readonly ExtraAttrEntry attr = ref _extraAttrs[cur];
            if (attr.Active && attr.NameLen > 0)
            {
                sb.Append(' ').Append(Decode(attr.NameOff, attr.NameLen))
                    .Append("=\"").Append(Decode(attr.ValOff, attr.ValLen)).Append('"');
            }

            cur = attr.NextSlot;
        }
    }

    private void CompactNodeParitySlices(ref StoredNode n, ref int dstCursor)
    {
        CopySlice(ref n.OverlayAnchorOff, n.OverlayAnchorLen, ref dstCursor);
        CopySlice(ref n.OverlayPlacementOff, n.OverlayPlacementLen, ref dstCursor);

        int cur = n.FirstExtraAttrSlot;
        while (cur >= 0)
        {
            ref ExtraAttrEntry attr = ref _extraAttrs[cur];
            if (attr.Active)
            {
                CopySlice(ref attr.NameOff, attr.NameLen, ref dstCursor);
                CopySlice(ref attr.ValOff, attr.ValLen, ref dstCursor);
            }

            cur = attr.NextSlot;
        }
    }
}
