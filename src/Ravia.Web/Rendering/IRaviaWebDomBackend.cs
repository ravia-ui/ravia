using System.Buffers.Binary;
using System.Text;

namespace Ravia.Web;

/// <summary>
/// Transport abstraction receiving binary DOM patch streams encoded by <see cref="WebTreeDiffer"/>.
/// Implemented by <see cref="BrowserWebDomBackend"/> (via <c>[JSImport]</c> <c>MemoryView</c>) and
/// <see cref="InMemoryWebDomBackend"/> (for deterministic headless unit tests and CLI self-checks).
/// </summary>
public interface IRaviaWebDomBackend : IDisposable
{
    /// <summary>Mounts the Ravia root container into the target DOM element identifier.</summary>
    void MountRootElement(string rootElementId);

    /// <summary>Applies a contiguous binary patch buffer with zero managed allocations in steady state.</summary>
    void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer);

    /// <summary>Gets the current logical viewport bounds reported by the browser or test harness.</summary>
    LayoutBox GetViewportBounds();

    /// <summary>Gets the current live browser viewport snapshot (logical dimensions, DPR, modality, safe area).</summary>
    WebViewportSnapshot GetViewportSnapshot()
    {
        LayoutBox bounds = GetViewportBounds();
        return new WebViewportSnapshot(bounds.Width, bounds.Height);
    }

    /// <summary>Injects or replaces the compile-time generated Web CSS stylesheet (<c>&lt;style id="ravia-generated-css"&gt;</c>).</summary>
    void SetGeneratedCss(string css)
    {
    }
}

/// <summary>
/// Zero-GC steady-state in-memory <see cref="IRaviaWebDomBackend"/> for unit testing, benchmarks,
/// and <c>--self-check</c> verification without a live browser. Supports ordered sibling insertion/move
/// and dual-slab zero-GC UTF-8 compaction.
/// </summary>
public sealed partial class InMemoryWebDomBackend : IRaviaWebDomBackend
{
    private struct StoredNode
    {
        public bool Active;
        public uint DomNodeId;
        public uint ParentDomId;
        public int FirstChildSlot;
        public int NextSiblingSlot;
        public WebNodeKind Kind;
        public uint ComponentId;
        public uint StableKey;
        public ushort EventSlotId;
        public ushort Flags;
        public int ClassOff;
        public int ClassLen;
        public int StyleOff;
        public int StyleLen;
        public int TextOff;
        public int TextLen;
        public int ValueOff;
        public int ValueLen;
        public int PlaceholderOff;
        public int PlaceholderLen;
        public int AriaOff;
        public int AriaLen;
        public int TestIdOff;
        public int TestIdLen;
        public int SrcOff;
        public int SrcLen;
        public int AltOff;
        public int AltLen;
        public int IconOff;
        public int IconLen;
        public int IconSrcOff;
        public int IconSrcLen;
        public int HrefOff;
        public int HrefLen;
        public int TargetOff;
        public int TargetLen;
        public int MapPayloadOff;
        public int MapPayloadLen;
        public int FirstExtraAttrSlot;
        public int OverlayAnchorOff;
        public int OverlayAnchorLen;
        public int OverlayPlacementOff;
        public int OverlayPlacementLen;
        public bool HasScrollOffset;
        public float ScrollLeft;
        public float ScrollTop;
    }

    private StoredNode[] _nodes = new StoredNode[256];
    private int _nodeCount;
    private int _rootFirstChildSlot = -1;
    private byte[] _utf8 = new byte[64 * 1024];
    private byte[] _utf8Alt = new byte[64 * 1024];
    private int _utf8Cursor;

    private string _rootElementId = "app";
    private string _generatedCss = string.Empty;
    private int _generatedCssUpdateCount;
    private bool _isDarkTheme = true;
    private int _totalPatchBatches;
    private int _totalPatchesApplied;
    private int _syncMapCount;
    private int _syncVideoCount;
    private int _syncCanvasCount;
    private int _lastBatchPatchCount;
    private int _compactionCount;
    private LayoutBox _viewport = new(0f, 0f, 1280f, 720f, 1280f, 720f);

    /// <summary>Target root DOM element identifier passed to <see cref="MountRootElement"/>.</summary>
    public string RootElementId => _rootElementId;

    /// <summary>Latest compile-time generated CSS stylesheet injected via <see cref="SetGeneratedCss"/>.</summary>
    public string GeneratedCss => _generatedCss;

    /// <summary>Total number of <see cref="SetGeneratedCss"/> updates applied.</summary>
    public int GeneratedCssUpdateCount => _generatedCssUpdateCount;

    /// <summary>True when <c>data-ravia-theme="dark"</c> is active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Total number of non-empty binary patch batches received.</summary>
    public int TotalPatchBatches => _totalPatchBatches;

    /// <summary>Total number of individual binary patches applied.</summary>
    public int TotalPatchesApplied => _totalPatchesApplied;

    /// <summary>Number of patches applied in the most recent batch.</summary>
    public int LastBatchPatchCount => _lastBatchPatchCount;

    /// <summary>Total number of <see cref="WebDomPatchOp.SyncMap"/> patches applied.</summary>
    public int SyncMapCount => _syncMapCount;

    /// <summary>Total number of <see cref="WebDomPatchOp.SyncVideo"/> patches applied.</summary>
    public int SyncVideoCount => _syncVideoCount;

    /// <summary>Total number of <see cref="WebDomPatchOp.SyncCanvas"/> patches applied.</summary>
    public int SyncCanvasCount => _syncCanvasCount;

    /// <summary>Total number of zero-GC dual-slab UTF-8 compactions performed.</summary>
    public int CompactionCount => _compactionCount;

    /// <summary>Updates the simulated viewport bounds.</summary>
    public void SetViewport(float width, float height)
    {
        _viewport = new LayoutBox(0f, 0f, width, height, width, height);
        _viewportSnapshot = new WebViewportSnapshot(width, height, _viewportSnapshot.DpiScale, _viewportSnapshot.InputModality, _viewportSnapshot.SafeArea);
    }

    /// <inheritdoc />
    public void MountRootElement(string rootElementId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootElementId);
        _rootElementId = rootElementId;
        _rootFirstChildSlot = -1;
        _nodeCount = 0;
        _utf8Cursor = 0;
        ResetParityState();
    }

    /// <inheritdoc />
    public LayoutBox GetViewportBounds() => _viewport;

    /// <inheritdoc />
    public WebViewportSnapshot GetViewportSnapshot() => _viewportSnapshot;

    /// <inheritdoc />
    public void SetGeneratedCss(string css)
    {
        _generatedCss = css ?? string.Empty;
        _generatedCssUpdateCount++;
    }

    /// <inheritdoc />
    public void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer)
    {
        if (commandBuffer.Length < 4)
        {
            _lastBatchPatchCount = 0;
            return;
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(0, 4));
        if (count == 0)
        {
            _lastBatchPatchCount = 0;
            return;
        }

        _totalPatchBatches++;
        _lastBatchPatchCount = (int)count;
        _totalPatchesApplied += (int)count;

        if (_utf8Cursor > (_utf8.Length * 3) / 4)
        {
            CompactUtf8Slab();
        }

        int offset = 4;
        for (uint i = 0; i < count && offset + WebTreeDiffer.RecordHeaderBytes <= commandBuffer.Length; i++)
        {
            WebDomPatchOp op = (WebDomPatchOp)commandBuffer[offset];
            uint domNodeId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 1, 4));
            uint parentDomId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 5, 4));
            WebNodeKind kind = (WebNodeKind)commandBuffer[offset + 9];
            uint componentId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 10, 4));
            uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 14, 4));
            ushort eventSlotId = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 18, 2));
            ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 20, 2));
            ushort p1Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 22, 2));
            ushort p2Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 24, 2));
            uint beforeDomId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 26, 4));
            offset += WebTreeDiffer.RecordHeaderBytes;

            if (offset + p1Len + p2Len > commandBuffer.Length)
            {
                break;
            }

            ReadOnlySpan<byte> p1 = commandBuffer.Slice(offset, p1Len);
            offset += p1Len;
            ReadOnlySpan<byte> p2 = commandBuffer.Slice(offset, p2Len);
            offset += p2Len;

            ApplySingleOp(op, domNodeId, parentDomId, beforeDomId, kind, componentId, stableKey, eventSlotId, flags, p1, p2);
        }
    }

    private void ApplySingleOp(
        WebDomPatchOp op,
        uint domNodeId,
        uint parentDomId,
        uint beforeDomId,
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        ushort flags,
        ReadOnlySpan<byte> p1,
        ReadOnlySpan<byte> p2)
    {
        switch (op)
        {
            case WebDomPatchOp.SetTheme:
                _isDarkTheme = p1.SequenceEqual("dark"u8);
                return;

            case WebDomPatchOp.CreateElement:
                {
                    int idx = AllocateOrFindSlot(domNodeId);
                    ref StoredNode n = ref _nodes[idx];
                    n = default;
                    n.Active = true;
                    n.DomNodeId = domNodeId;
                    n.ParentDomId = parentDomId;
                    n.FirstChildSlot = -1;
                    n.NextSiblingSlot = -1;
                    n.FirstExtraAttrSlot = -1;
                    n.Kind = kind;
                    n.ComponentId = componentId;
                    n.StableKey = stableKey;
                    n.EventSlotId = eventSlotId;
                    n.Flags = flags;
                    StoreSlice(p1, out n.ClassOff, out n.ClassLen);
                    StoreSlice(p2, out n.StyleOff, out n.StyleLen);
                    LinkChild(parentDomId, idx, beforeDomId);
                    return;
                }

            case WebDomPatchOp.RemoveNode:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        ClearExtraAttrs(idx);
                        UnlinkChild(_nodes[idx].ParentDomId, idx);
                        _nodes[idx].Active = false;
                    }

                    return;
                }

            case WebDomPatchOp.MoveNode:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        UnlinkChild(_nodes[idx].ParentDomId, idx);
                        _nodes[idx].ParentDomId = parentDomId;
                        LinkChild(parentDomId, idx, beforeDomId);
                    }

                    return;
                }

            case WebDomPatchOp.SetEventSlot:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        _nodes[idx].EventSlotId = eventSlotId;
                    }

                    return;
                }

            case WebDomPatchOp.SetText:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0) StoreSlice(p1, out _nodes[idx].TextOff, out _nodes[idx].TextLen);
                    return;
                }

            case WebDomPatchOp.SetClass:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0) StoreSlice(p1, out _nodes[idx].ClassOff, out _nodes[idx].ClassLen);
                    return;
                }

            case WebDomPatchOp.SetStyle:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        _nodes[idx].Flags = flags;
                        StoreSlice(p1, out _nodes[idx].StyleOff, out _nodes[idx].StyleLen);
                    }

                    return;
                }

            case WebDomPatchOp.SetInputValue:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0) StoreSlice(p1, out _nodes[idx].ValueOff, out _nodes[idx].ValueLen);
                    return;
                }

            case WebDomPatchOp.SetAttr:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx < 0) return;
                    if (p1.SequenceEqual("placeholder"u8)) StoreSlice(p2, out _nodes[idx].PlaceholderOff, out _nodes[idx].PlaceholderLen);
                    else if (p1.SequenceEqual("aria-label"u8)) StoreSlice(p2, out _nodes[idx].AriaOff, out _nodes[idx].AriaLen);
                    else if (p1.SequenceEqual("data-testid"u8)) StoreSlice(p2, out _nodes[idx].TestIdOff, out _nodes[idx].TestIdLen);
                    else if (p1.SequenceEqual("src"u8)) StoreSlice(p2, out _nodes[idx].SrcOff, out _nodes[idx].SrcLen);
                    else if (p1.SequenceEqual("alt"u8)) StoreSlice(p2, out _nodes[idx].AltOff, out _nodes[idx].AltLen);
                    else if (p1.SequenceEqual("data-ravia-icon"u8)) StoreSlice(p2, out _nodes[idx].IconOff, out _nodes[idx].IconLen);
                    else if (p1.SequenceEqual("data-ravia-icon-src"u8)) StoreSlice(p2, out _nodes[idx].IconSrcOff, out _nodes[idx].IconSrcLen);
                    else if (p1.SequenceEqual("href"u8)) StoreSlice(p2, out _nodes[idx].HrefOff, out _nodes[idx].HrefLen);
                    else if (p1.SequenceEqual("target"u8)) StoreSlice(p2, out _nodes[idx].TargetOff, out _nodes[idx].TargetLen);
                    else if (p1.SequenceEqual("aria-current"u8))
                    {
                        if (p2.SequenceEqual("page"u8)) _nodes[idx].Flags |= (ushort)WebNodeFlags.AnchorActive;
                        else _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorActive);
                    }
                    else if (p1.SequenceEqual("aria-disabled"u8) && _nodes[idx].Kind == WebNodeKind.Anchor)
                    {
                        if (p2.SequenceEqual("true"u8)) _nodes[idx].Flags |= (ushort)WebNodeFlags.AnchorDisabled;
                        else _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorDisabled);
                    }
                    else if (p1.SequenceEqual("data-ravia-replace"u8))
                    {
                        if (p2.SequenceEqual("1"u8)) _nodes[idx].Flags |= (ushort)WebNodeFlags.AnchorReplace;
                        else _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorReplace);
                    }
                    else if (p1.SequenceEqual("data-ravia-link"u8))
                    {
                        if (p2.SequenceEqual("1"u8)) _nodes[idx].Flags |= (ushort)WebNodeFlags.AnchorSpaLink;
                        else _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorSpaLink);
                    }
                    else
                    {
                        SetExtraAttr(idx, p1, p2);
                    }

                    return;
                }

            case WebDomPatchOp.RemoveAttr:
                {
                    int idx = FindSlot(domNodeId);
                    if (idx < 0) return;
                    if (p1.SequenceEqual("placeholder"u8)) { _nodes[idx].PlaceholderOff = 0; _nodes[idx].PlaceholderLen = 0; }
                    else if (p1.SequenceEqual("aria-label"u8)) { _nodes[idx].AriaOff = 0; _nodes[idx].AriaLen = 0; }
                    else if (p1.SequenceEqual("data-testid"u8)) { _nodes[idx].TestIdOff = 0; _nodes[idx].TestIdLen = 0; }
                    else if (p1.SequenceEqual("src"u8)) { _nodes[idx].SrcOff = 0; _nodes[idx].SrcLen = 0; }
                    else if (p1.SequenceEqual("alt"u8)) { _nodes[idx].AltOff = 0; _nodes[idx].AltLen = 0; }
                    else if (p1.SequenceEqual("data-ravia-icon"u8)) { _nodes[idx].IconOff = 0; _nodes[idx].IconLen = 0; }
                    else if (p1.SequenceEqual("data-ravia-icon-src"u8)) { _nodes[idx].IconSrcOff = 0; _nodes[idx].IconSrcLen = 0; }
                    else if (p1.SequenceEqual("href"u8)) { _nodes[idx].HrefOff = 0; _nodes[idx].HrefLen = 0; }
                    else if (p1.SequenceEqual("target"u8)) { _nodes[idx].TargetOff = 0; _nodes[idx].TargetLen = 0; }
                    else if (p1.SequenceEqual("aria-current"u8)) _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorActive);
                    else if (p1.SequenceEqual("aria-disabled"u8) && _nodes[idx].Kind == WebNodeKind.Anchor) _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorDisabled);
                    else if (p1.SequenceEqual("data-ravia-replace"u8)) _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorReplace);
                    else if (p1.SequenceEqual("data-ravia-link"u8)) _nodes[idx].Flags &= unchecked((ushort)~(ushort)WebNodeFlags.AnchorSpaLink);
                    else RemoveExtraAttr(idx, p1);
                    return;
                }

            case WebDomPatchOp.SyncVideo:
                {
                    _syncVideoCount++;
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0)
                    {
                        _nodes[idx].Flags = flags;
                        StoreSlice(p1, out _nodes[idx].SrcOff, out _nodes[idx].SrcLen);
                    }

                    return;
                }

            case WebDomPatchOp.SyncMap:
                {
                    _syncMapCount++;
                    int idx = FindSlot(domNodeId);
                    if (idx >= 0) StoreSlice(p1, out _nodes[idx].MapPayloadOff, out _nodes[idx].MapPayloadLen);
                    return;
                }

            case WebDomPatchOp.SyncCanvas:
                {
                    _syncCanvasCount++;
                    return;
                }

            case WebDomPatchOp.SetEnvironmentPrefs:
            case WebDomPatchOp.SyncOverlay:
            case WebDomPatchOp.SetScrollOffset:
                ApplyParityOp(op, domNodeId, flags, p1, p2);
                return;
        }
    }

    private void LinkChild(uint parentDomId, int childSlot, uint beforeDomId)
    {
        int parentSlot = parentDomId == 0u ? -1 : FindSlot(parentDomId);
        ref int head = ref (parentSlot < 0 ? ref _rootFirstChildSlot : ref _nodes[parentSlot].FirstChildSlot);

        if (beforeDomId != 0u)
        {
            int prev = -1;
            int cur = head;
            while (cur >= 0)
            {
                if (_nodes[cur].DomNodeId == beforeDomId)
                {
                    _nodes[childSlot].NextSiblingSlot = cur;
                    if (prev < 0) head = childSlot;
                    else _nodes[prev].NextSiblingSlot = childSlot;
                    return;
                }

                prev = cur;
                cur = _nodes[cur].NextSiblingSlot;
            }
        }

        _nodes[childSlot].NextSiblingSlot = -1;
        if (head < 0)
        {
            head = childSlot;
            return;
        }

        int tail = head;
        while (_nodes[tail].NextSiblingSlot >= 0)
        {
            tail = _nodes[tail].NextSiblingSlot;
        }

        _nodes[tail].NextSiblingSlot = childSlot;
    }

    private void UnlinkChild(uint parentDomId, int childSlot)
    {
        int parentSlot = parentDomId == 0u ? -1 : FindSlot(parentDomId);
        ref int head = ref (parentSlot < 0 ? ref _rootFirstChildSlot : ref _nodes[parentSlot].FirstChildSlot);
        int prev = -1;
        int cur = head;
        while (cur >= 0)
        {
            if (cur == childSlot)
            {
                if (prev < 0) head = _nodes[cur].NextSiblingSlot;
                else _nodes[prev].NextSiblingSlot = _nodes[cur].NextSiblingSlot;
                _nodes[cur].NextSiblingSlot = -1;
                return;
            }

            prev = cur;
            cur = _nodes[cur].NextSiblingSlot;
        }
    }

    /// <summary>Serializes the current in-memory DOM tree into semantic HTML markup in exact DOM order.</summary>
    public string RenderHtmlSnapshot()
    {
        var sb = new StringBuilder(1024);
        sb.Append("<div id=\"").Append(_rootElementId).Append("\" data-ravia-theme=\"")
            .Append(_isDarkTheme ? "dark" : "light").Append('"');
        AppendRootEnvironmentAttrs(sb);
        sb.Append('>');
        AppendChildrenHtml(sb, _rootFirstChildSlot);
        sb.Append("</div>");
        return sb.ToString();
    }

    /// <summary>Finds the first active node matching <paramref name="kind"/> and returns its routing metadata.</summary>
    public bool TryFindFirstNode(WebNodeKind kind, out uint componentId, out uint stableKey, out ushort eventSlotId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (n.Active && n.Kind == kind)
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

    /// <summary>Finds the first active node matching <paramref name="kind"/> whose text or descendant text contains <paramref name="needle"/>.</summary>
    public bool TryFindNodeByText(WebNodeKind kind, string needle, out uint componentId, out uint stableKey, out ushort eventSlotId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (!n.Active || n.Kind != kind) continue;
            if (NodeOrChildContainsText(i, needle))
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

    /// <summary>Finds the first active semantic <c>&lt;a&gt;</c> anchor matching <paramref name="href"/> and returns its routing metadata.</summary>
    public bool TryFindAnchorByHref(
        string href,
        out uint componentId,
        out uint stableKey,
        out ushort eventSlotId,
        out bool isSpaLink,
        out bool replace,
        out bool disabled)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            ref readonly StoredNode n = ref _nodes[i];
            if (!n.Active || n.Kind != WebNodeKind.Anchor) continue;
            if (string.Equals(Decode(n.HrefOff, n.HrefLen), href, StringComparison.Ordinal))
            {
                componentId = n.ComponentId;
                stableKey = n.StableKey;
                eventSlotId = n.EventSlotId;
                isSpaLink = (n.Flags & (ushort)WebNodeFlags.AnchorSpaLink) != 0;
                replace = (n.Flags & (ushort)WebNodeFlags.AnchorReplace) != 0;
                disabled = (n.Flags & (ushort)WebNodeFlags.AnchorDisabled) != 0;
                return true;
            }
        }

        componentId = 0u;
        stableKey = 0u;
        eventSlotId = 0;
        isSpaLink = false;
        replace = false;
        disabled = false;
        return false;
    }

    private bool NodeOrChildContainsText(int slot, string needle)
    {
        ref readonly StoredNode node = ref _nodes[slot];
        if (node.TextLen > 0 && Decode(node.TextOff, node.TextLen).Contains(needle, StringComparison.Ordinal))
        {
            return true;
        }

        int child = node.FirstChildSlot;
        while (child >= 0)
        {
            if (_nodes[child].Active && NodeOrChildContainsText(child, needle))
            {
                return true;
            }

            child = _nodes[child].NextSiblingSlot;
        }

        return false;
    }

    private void AppendChildrenHtml(StringBuilder sb, int firstChildSlot)
    {
        int cur = firstChildSlot;
        while (cur >= 0)
        {
            ref readonly StoredNode n = ref _nodes[cur];
            int next = n.NextSiblingSlot;
            if (!n.Active)
            {
                cur = next;
                continue;
            }

            string tag = n.Kind switch
            {
                WebNodeKind.Text or WebNodeKind.Icon => "span",
                WebNodeKind.Button => "button",
                WebNodeKind.TextInput => "input",
                WebNodeKind.TextArea => "textarea",
                WebNodeKind.Image => "img",
                WebNodeKind.Video => "video",
                WebNodeKind.Canvas or WebNodeKind.GpuViewport => "canvas",
                WebNodeKind.RichText => "p",
                WebNodeKind.Anchor => "a",
                WebNodeKind.Dialog or WebNodeKind.BottomSheet => "dialog",
                WebNodeKind.LineBreak => "br",
                _ => "div",
            };

            sb.Append('<').Append(tag);
            if (n.Kind == WebNodeKind.Button) sb.Append(" type=\"button\"");
            if (n.Kind == WebNodeKind.Tooltip) sb.Append(" role=\"tooltip\"");
            if (n.Kind == WebNodeKind.Popover)
            {
                bool autoDismiss = (n.Flags & (ushort)WebNodeFlags.OverlayDismissOnOutsideClick) != 0;
                sb.Append(autoDismiss ? " popover=\"auto\"" : " popover=\"manual\"");
            }

            if (n.Kind is WebNodeKind.Dialog or WebNodeKind.BottomSheet && (n.Flags & (ushort)WebNodeFlags.OverlayOpen) != 0)
            {
                sb.Append(" open");
            }
            if (n.Kind == WebNodeKind.MapView) sb.Append(" data-ravia-map=\"1\"");
            if (n.Kind == WebNodeKind.Anchor)
            {
                if (n.HrefLen > 0) sb.Append(" href=\"").Append(Decode(n.HrefOff, n.HrefLen)).Append('"');
                if (n.TargetLen > 0) sb.Append(" target=\"").Append(Decode(n.TargetOff, n.TargetLen)).Append('"');
                if ((n.Flags & (ushort)WebNodeFlags.AnchorSpaLink) != 0) sb.Append(" data-ravia-link=\"1\"");
                if ((n.Flags & (ushort)WebNodeFlags.AnchorReplace) != 0) sb.Append(" data-ravia-replace=\"1\"");
                if ((n.Flags & (ushort)WebNodeFlags.AnchorActive) != 0) sb.Append(" aria-current=\"page\"");
                if ((n.Flags & (ushort)WebNodeFlags.AnchorDisabled) != 0) sb.Append(" aria-disabled=\"true\" tabindex=\"-1\"");
            }

            if (n.ClassLen > 0) sb.Append(" class=\"").Append(Decode(n.ClassOff, n.ClassLen)).Append('"');
            if (n.StyleLen > 0) sb.Append(" style=\"").Append(Decode(n.StyleOff, n.StyleLen)).Append('"');
            if (n.AriaLen > 0) sb.Append(" aria-label=\"").Append(Decode(n.AriaOff, n.AriaLen)).Append('"');
            if (n.TestIdLen > 0) sb.Append(" data-testid=\"").Append(Decode(n.TestIdOff, n.TestIdLen)).Append('"');
            if (n.IconLen > 0) sb.Append(" data-ravia-icon=\"").Append(Decode(n.IconOff, n.IconLen)).Append('"');
            if (n.IconSrcLen > 0) sb.Append(" data-ravia-icon-src=\"").Append(Decode(n.IconSrcOff, n.IconSrcLen)).Append('"');
            if (n.PlaceholderLen > 0) sb.Append(" placeholder=\"").Append(Decode(n.PlaceholderOff, n.PlaceholderLen)).Append('"');
            if (n.Kind == WebNodeKind.TextInput && n.ValueLen > 0) sb.Append(" value=\"").Append(Decode(n.ValueOff, n.ValueLen)).Append('"');
            if (n.Kind == WebNodeKind.Image)
            {
                if (n.SrcLen > 0) sb.Append(" src=\"").Append(Decode(n.SrcOff, n.SrcLen)).Append('"');
                if (n.AltLen > 0) sb.Append(" alt=\"").Append(Decode(n.AltOff, n.AltLen)).Append('"');
            }
            else if (n.Kind == WebNodeKind.Video)
            {
                if (n.SrcLen > 0) sb.Append(" src=\"").Append(Decode(n.SrcOff, n.SrcLen)).Append('"');
                if ((n.Flags & (ushort)WebNodeFlags.VideoControls) != 0) sb.Append(" controls");
                if ((n.Flags & (ushort)WebNodeFlags.VideoAutoPlay) != 0) sb.Append(" autoplay");
                if ((n.Flags & (ushort)WebNodeFlags.VideoMuted) != 0) sb.Append(" muted");
                if ((n.Flags & (ushort)WebNodeFlags.VideoLoop) != 0) sb.Append(" loop");
            }

            if (n.MapPayloadLen > 0)
            {
                sb.Append(" data-map-sync=\"").Append(Decode(n.MapPayloadOff, n.MapPayloadLen)).Append('"');
            }

            AppendExtraAttrsHtml(sb, in n);

            if (tag is "input" or "img" or "br")
            {
                sb.Append(" />");
                cur = next;
                continue;
            }

            sb.Append('>');
            if (n.TextLen > 0) sb.Append(Decode(n.TextOff, n.TextLen));
            else if (n.Kind == WebNodeKind.TextArea && n.ValueLen > 0) sb.Append(Decode(n.ValueOff, n.ValueLen));

            AppendChildrenHtml(sb, n.FirstChildSlot);
            sb.Append("</").Append(tag).Append('>');
            cur = next;
        }
    }

    private string Decode(int off, int len) =>
        len <= 0 || off < 0 || off + len > _utf8.Length ? string.Empty : Encoding.UTF8.GetString(_utf8, off, len);

    private int FindSlot(uint domNodeId)
    {
        for (int i = 0; i < _nodeCount; i++)
        {
            if (_nodes[i].Active && _nodes[i].DomNodeId == domNodeId) return i;
        }

        return -1;
    }

    private int AllocateOrFindSlot(uint domNodeId)
    {
        int freeSlot = -1;
        for (int i = 0; i < _nodeCount; i++)
        {
            if (_nodes[i].Active && _nodes[i].DomNodeId == domNodeId) return i;
            if (!_nodes[i].Active && freeSlot < 0) freeSlot = i;
        }

        if (freeSlot >= 0) return freeSlot;
        if (_nodeCount == _nodes.Length) Array.Resize(ref _nodes, _nodes.Length * 2);
        return _nodeCount++;
    }

    private void StoreSlice(ReadOnlySpan<byte> bytes, out int offset, out int length)
    {
        if (bytes.IsEmpty)
        {
            offset = 0;
            length = 0;
            return;
        }

        if (_utf8Cursor + bytes.Length > _utf8.Length)
        {
            CompactUtf8Slab();
            if (_utf8Cursor + bytes.Length > _utf8.Length)
            {
                int next = _utf8.Length * 2;
                while (next < _utf8Cursor + bytes.Length) next *= 2;
                Array.Resize(ref _utf8, next);
                Array.Resize(ref _utf8Alt, next);
            }
        }

        offset = _utf8Cursor;
        length = bytes.Length;
        bytes.CopyTo(_utf8.AsSpan(offset));
        _utf8Cursor += length;
    }

    private void CompactUtf8Slab()
    {
        if (_utf8Alt.Length < _utf8.Length)
        {
            _utf8Alt = new byte[_utf8.Length];
        }

        int dstCursor = 0;
        for (int i = 0; i < _nodeCount; i++)
        {
            ref StoredNode n = ref _nodes[i];
            if (!n.Active) continue;
            CopySlice(ref n.ClassOff, n.ClassLen, ref dstCursor);
            CopySlice(ref n.StyleOff, n.StyleLen, ref dstCursor);
            CopySlice(ref n.TextOff, n.TextLen, ref dstCursor);
            CopySlice(ref n.ValueOff, n.ValueLen, ref dstCursor);
            CopySlice(ref n.PlaceholderOff, n.PlaceholderLen, ref dstCursor);
            CopySlice(ref n.AriaOff, n.AriaLen, ref dstCursor);
            CopySlice(ref n.TestIdOff, n.TestIdLen, ref dstCursor);
            CopySlice(ref n.SrcOff, n.SrcLen, ref dstCursor);
            CopySlice(ref n.AltOff, n.AltLen, ref dstCursor);
            CopySlice(ref n.IconOff, n.IconLen, ref dstCursor);
            CopySlice(ref n.IconSrcOff, n.IconSrcLen, ref dstCursor);
            CopySlice(ref n.HrefOff, n.HrefLen, ref dstCursor);
            CopySlice(ref n.TargetOff, n.TargetLen, ref dstCursor);
            CopySlice(ref n.MapPayloadOff, n.MapPayloadLen, ref dstCursor);
            CompactNodeParitySlices(ref n, ref dstCursor);
        }

        (_utf8, _utf8Alt) = (_utf8Alt, _utf8);
        _utf8Cursor = dstCursor;
        _compactionCount++;
    }

    private void CopySlice(ref int offset, int length, ref int dstCursor)
    {
        if (length <= 0)
        {
            offset = 0;
            return;
        }

        _utf8.AsSpan(offset, length).CopyTo(_utf8Alt.AsSpan(dstCursor));
        offset = dstCursor;
        dstCursor += length;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _nodeCount = 0;
        _rootFirstChildSlot = -1;
        _utf8Cursor = 0;
    }
}
