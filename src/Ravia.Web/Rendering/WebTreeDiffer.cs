using System.Buffers.Binary;
using System.Text;

namespace Ravia.Web;

/// <summary>
/// Linear keyed virtual-DOM differ that compares the previous and current <see cref="WebNodeTree"/>
/// and encodes minimal binary <see cref="WebDomPatchOp"/> commands directly into a reusable pre-allocated
/// <c>byte[]</c> staging buffer (<c>0 B</c> steady-state GC).
/// </summary>
public sealed partial class WebTreeDiffer
{
    private const int PatchHeaderBytes = 4;
    internal const int RecordHeaderBytes = 30;

    private byte[] _commandBuffer = new byte[32 * 1024];
    private int _commandBytes;
    private int _patchCount;
    private uint _nextDomNodeId = 1u;

    private bool[] _prevMatched = new bool[256];
    private int[] _currToPrev = new int[256];
    private int[] _orderScratch = new int[128];

    /// <summary>Number of patches encoded during the last <see cref="Diff"/> call.</summary>
    public int LastPatchCount => _patchCount;

    /// <summary>Read-only span over the binary command buffer produced by the last <see cref="Diff"/> call.</summary>
    public ReadOnlySpan<byte> CommandBuffer => _commandBuffer.AsSpan(0, _commandBytes);

    /// <summary>Resets all DOM node ID tracking (used on full remount).</summary>
    public void Reset()
    {
        _nextDomNodeId = 1u;
        _commandBytes = 0;
        _patchCount = 0;
    }

    /// <summary>
    /// Encodes a standalone <see cref="WebDomPatchOp.SetTheme"/> command into the staging buffer (0 B GC).
    /// </summary>
    public ReadOnlySpan<byte> EncodeThemePatch(bool isDark)
    {
        _commandBytes = PatchHeaderBytes;
        _patchCount = 0;
        WritePatch(
            WebDomPatchOp.SetTheme,
            domNodeId: 0u,
            parentDomId: 0u,
            beforeDomId: 0u,
            WebNodeKind.Root,
            componentId: 0u,
            stableKey: 0u,
            eventSlotId: 0,
            flags: 0,
            isDark ? "dark"u8 : "light"u8,
            ReadOnlySpan<byte>.Empty);
        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(0, 4), (uint)_patchCount);
        return _commandBuffer.AsSpan(0, _commandBytes);
    }

    /// <summary>
    /// Diffs <paramref name="previous"/> against <paramref name="current"/> and encodes the minimal
    /// binary patch stream into <see cref="CommandBuffer"/> (0 B steady-state GC).
    /// </summary>
    /// <returns>The number of patches encoded (<c>0</c> when trees are identical).</returns>
    public int Diff(WebNodeTree previous, WebNodeTree current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        _commandBytes = PatchHeaderBytes;
        _patchCount = 0;

        int prevCount = previous.NodeCount;
        int currCount = current.NodeCount;

        EnsureScratchCapacity(prevCount, currCount);
        Array.Clear(_prevMatched, 0, prevCount);
        for (int i = 0; i < currCount; i++)
        {
            _currToPrev[i] = -1;
        }

        ReadOnlySpan<WebNode> prevNodes = previous.Nodes;
        Span<WebNode> currNodes = current.NodesMutable;

        // Pass 1: Match current nodes to previous nodes by (ParentDomId, ComponentId, StableKey, Kind).
        for (int ci = 0; ci < currCount; ci++)
        {
            ref WebNode curr = ref currNodes[ci];
            uint parentDomId = curr.ParentIndex >= 0 ? currNodes[curr.ParentIndex].DomNodeId : 0u;
            int matchedPrev = FindMatch(prevNodes, prevCount, parentDomId, in curr);
            if (matchedPrev >= 0)
            {
                _prevMatched[matchedPrev] = true;
                _currToPrev[ci] = matchedPrev;
                curr.DomNodeId = prevNodes[matchedPrev].DomNodeId;
            }
            else
            {
                curr.DomNodeId = _nextDomNodeId++;
            }
        }

        // Pass 2: Emit RemoveNode for unmatched previous nodes (reverse order so children detach cleanly).
        for (int pi = prevCount - 1; pi >= 0; pi--)
        {
            if (!_prevMatched[pi])
            {
                ref readonly WebNode oldNode = ref prevNodes[pi];
                uint oldParentDomId = oldNode.ParentIndex >= 0 ? prevNodes[oldNode.ParentIndex].DomNodeId : 0u;
                WritePatch(
                    WebDomPatchOp.RemoveNode,
                    oldNode.DomNodeId,
                    oldParentDomId,
                    beforeDomId: 0u,
                    oldNode.Kind,
                    oldNode.ComponentId,
                    oldNode.StableKey,
                    oldNode.EventSlotId,
                    flags: (ushort)oldNode.NodeFlags,
                    ReadOnlySpan<byte>.Empty,
                    ReadOnlySpan<byte>.Empty);
            }
        }

        // Pass 3: Emit CreateElement for new nodes (with ordered beforeDomId) and minimal property updates for matched nodes.
        for (int ci = 0; ci < currCount; ci++)
        {
            ref readonly WebNode curr = ref currNodes[ci];
            uint parentDomId = curr.ParentIndex >= 0 ? currNodes[curr.ParentIndex].DomNodeId : 0u;
            int prevIdx = _currToPrev[ci];

            if (prevIdx < 0)
            {
                uint beforeDomId = FindNextAlreadyMountedSiblingDomId(currNodes, curr.NextSiblingIndex);
                EmitCreateAndInitialAttrs(current, in curr, parentDomId, beforeDomId);
            }
            else
            {
                EmitUpdates(previous, in prevNodes[prevIdx], current, in curr);
            }
        }

        // Pass 4: Ordered sibling reconciliation for any reordered matched children (0 patches when order is unchanged).
        EmitSiblingMovesIfReordered(prevNodes, currNodes, currCount);

        if (_patchCount == 0)
        {
            _commandBytes = 0;
            return 0;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(0, 4), (uint)_patchCount);
        return _patchCount;
    }

    private uint FindNextAlreadyMountedSiblingDomId(Span<WebNode> currNodes, int nextSiblingIdx)
    {
        int cursor = nextSiblingIdx;
        while (cursor >= 0)
        {
            if (_currToPrev[cursor] >= 0)
            {
                return currNodes[cursor].DomNodeId;
            }

            cursor = currNodes[cursor].NextSiblingIndex;
        }

        return 0u;
    }

    private void EmitSiblingMovesIfReordered(ReadOnlySpan<WebNode> prevNodes, Span<WebNode> currNodes, int currCount)
    {
        // Check root-level siblings (parentIndex == -1), then each container's direct children.
        ReconcileChildListOrder(prevNodes, currNodes, parentIdx: -1, parentDomId: 0u, currCount);
        for (int ci = 0; ci < currCount; ci++)
        {
            if (currNodes[ci].FirstChildIndex >= 0 && currNodes[ci].FirstChildIndex != currNodes[ci].LastChildIndex)
            {
                ReconcileChildListOrder(prevNodes, currNodes, parentIdx: ci, parentDomId: currNodes[ci].DomNodeId, currCount);
            }
        }
    }

    private void ReconcileChildListOrder(
        ReadOnlySpan<WebNode> prevNodes,
        Span<WebNode> currNodes,
        int parentIdx,
        uint parentDomId,
        int currCount)
    {
        int childCount = 0;
        int lastMatchedPrevOrder = -1;
        bool outOfOrder = false;

        if (parentIdx < 0)
        {
            for (int i = 0; i < currCount; i++)
            {
                if (currNodes[i].ParentIndex != -1) continue;
                AppendOrderEntry(i, ref childCount, ref lastMatchedPrevOrder, ref outOfOrder);
            }
        }
        else
        {
            int cur = currNodes[parentIdx].FirstChildIndex;
            while (cur >= 0)
            {
                AppendOrderEntry(cur, ref childCount, ref lastMatchedPrevOrder, ref outOfOrder);
                cur = currNodes[cur].NextSiblingIndex;
            }
        }

        _ = prevNodes;
        if (!outOfOrder || childCount <= 1)
        {
            return;
        }

        // Walk from second-to-last child back to first and place each before its successor.
        for (int i = childCount - 2; i >= 0; i--)
        {
            ref readonly WebNode node = ref currNodes[_orderScratch[i]];
            uint beforeDomId = currNodes[_orderScratch[i + 1]].DomNodeId;
            WritePatch(
                WebDomPatchOp.MoveNode,
                node.DomNodeId,
                parentDomId,
                beforeDomId,
                node.Kind,
                node.ComponentId,
                node.StableKey,
                node.EventSlotId,
                (ushort)node.NodeFlags,
                ReadOnlySpan<byte>.Empty,
                ReadOnlySpan<byte>.Empty);
        }
    }

    private void AppendOrderEntry(int currIdx, ref int childCount, ref int lastMatchedPrevOrder, ref bool outOfOrder)
    {
        if (childCount == _orderScratch.Length)
        {
            Array.Resize(ref _orderScratch, _orderScratch.Length * 2);
        }

        _orderScratch[childCount++] = currIdx;
        int prevIdx = _currToPrev[currIdx];
        if (prevIdx >= 0)
        {
            if (prevIdx < lastMatchedPrevOrder)
            {
                outOfOrder = true;
            }

            lastMatchedPrevOrder = prevIdx;
        }
    }

    private int FindMatch(ReadOnlySpan<WebNode> prevNodes, int prevCount, uint parentDomId, in WebNode curr)
    {
        for (int pi = 0; pi < prevCount; pi++)
        {
            if (_prevMatched[pi])
            {
                continue;
            }

            ref readonly WebNode candidate = ref prevNodes[pi];
            if (candidate.Kind != curr.Kind ||
                candidate.ComponentId != curr.ComponentId ||
                candidate.StableKey != curr.StableKey)
            {
                continue;
            }

            uint candParentDomId = candidate.ParentIndex >= 0 ? prevNodes[candidate.ParentIndex].DomNodeId : 0u;
            if (candParentDomId == parentDomId)
            {
                return pi;
            }
        }

        return -1;
    }

    private void EmitCreateAndInitialAttrs(WebNodeTree currTree, in WebNode curr, uint parentDomId, uint beforeDomId)
    {
        ReadOnlySpan<byte> cls = currTree.GetSlice(curr.ClassUtf8);
        ReadOnlySpan<byte> style = currTree.GetSlice(curr.InlineStyleUtf8);
        WritePatch(
            WebDomPatchOp.CreateElement,
            curr.DomNodeId,
            parentDomId,
            beforeDomId,
            curr.Kind,
            curr.ComponentId,
            curr.StableKey,
            curr.EventSlotId,
            (ushort)curr.NodeFlags,
            cls,
            style);

        ReadOnlySpan<byte> primary = currTree.GetSlice(curr.PrimaryPayloadUtf8);
        ReadOnlySpan<byte> secondary = currTree.GetSlice(curr.SecondaryPayloadUtf8);

        switch (curr.Kind)
        {
            case WebNodeKind.Text:
                if (!primary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetText, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, primary, ReadOnlySpan<byte>.Empty);
                }

                break;

            case WebNodeKind.TextInput:
            case WebNodeKind.TextArea:
                if (!primary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetInputValue, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, primary, ReadOnlySpan<byte>.Empty);
                }

                if (!secondary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "placeholder"u8, secondary);
                }

                break;

            case WebNodeKind.Image:
                if (!primary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "src"u8, primary);
                }

                if (!secondary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "alt"u8, secondary);
                }

                break;

            case WebNodeKind.Icon:
                if (curr.IconId != RaviaIcon.None)
                {
                    EmitIconAttr(curr.DomNodeId, parentDomId, in curr);
                }

                if (!primary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-ravia-icon-src"u8, primary);
                }

                break;

            case WebNodeKind.Anchor:
                if (!primary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "href"u8, primary);
                }

                if (!secondary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "target"u8, secondary);
                }

                break;

            case WebNodeKind.Video:
                WritePatch(WebDomPatchOp.SyncVideo, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, primary, ReadOnlySpan<byte>.Empty);
                break;

            case WebNodeKind.MapView:
                WritePatch(WebDomPatchOp.SyncMap, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, secondary, ReadOnlySpan<byte>.Empty);
                break;

            case WebNodeKind.Canvas:
                if (!secondary.IsEmpty)
                {
                    WritePatch(WebDomPatchOp.SyncCanvas, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, secondary, ReadOnlySpan<byte>.Empty);
                }

                break;
        }

        ReadOnlySpan<byte> aria = currTree.GetSlice(curr.AriaLabelUtf8);
        if (!aria.IsEmpty)
        {
            WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "aria-label"u8, aria);
        }

        ReadOnlySpan<byte> testId = currTree.GetSlice(curr.TestIdUtf8);
        if (!testId.IsEmpty)
        {
            WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-testid"u8, testId);
        }

        EmitSemanticAttrsOnCreate(currTree, in curr, parentDomId);
        EmitStyleMetadataAttrsOnCreate(currTree, in curr, parentDomId);
        EmitEventMaskAndDnDAttrsOnCreate(in curr, parentDomId);
        EmitOverlayOnCreate(in curr, parentDomId);
        EmitProgrammaticScrollIfNeeded(in curr, parentDomId);
    }

    private void EmitUpdates(WebNodeTree prevTree, in WebNode prev, WebNodeTree currTree, in WebNode curr)
    {
        uint parentDomId = 0u;
        if (prev.EventSlotId != curr.EventSlotId)
        {
            WritePatch(WebDomPatchOp.SetEventSlot, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
        }

        ReadOnlySpan<byte> prevCls = prevTree.GetSlice(prev.ClassUtf8);
        ReadOnlySpan<byte> currCls = currTree.GetSlice(curr.ClassUtf8);
        if (!prevCls.SequenceEqual(currCls))
        {
            WritePatch(WebDomPatchOp.SetClass, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, currCls, ReadOnlySpan<byte>.Empty);
        }

        ReadOnlySpan<byte> prevStyle = prevTree.GetSlice(prev.InlineStyleUtf8);
        ReadOnlySpan<byte> currStyle = currTree.GetSlice(curr.InlineStyleUtf8);
        if (!prevStyle.SequenceEqual(currStyle))
        {
            WritePatch(WebDomPatchOp.SetStyle, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, currStyle, ReadOnlySpan<byte>.Empty);
        }

        ReadOnlySpan<byte> prevPrimary = prevTree.GetSlice(prev.PrimaryPayloadUtf8);
        ReadOnlySpan<byte> currPrimary = currTree.GetSlice(curr.PrimaryPayloadUtf8);
        ReadOnlySpan<byte> prevSecondary = prevTree.GetSlice(prev.SecondaryPayloadUtf8);
        ReadOnlySpan<byte> currSecondary = currTree.GetSlice(curr.SecondaryPayloadUtf8);

        switch (curr.Kind)
        {
            case WebNodeKind.Text:
                if (!prevPrimary.SequenceEqual(currPrimary))
                {
                    WritePatch(WebDomPatchOp.SetText, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, currPrimary, ReadOnlySpan<byte>.Empty);
                }

                break;

            case WebNodeKind.TextInput:
            case WebNodeKind.TextArea:
                if (!prevPrimary.SequenceEqual(currPrimary))
                {
                    WritePatch(WebDomPatchOp.SetInputValue, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, currPrimary, ReadOnlySpan<byte>.Empty);
                }

                if (!prevSecondary.SequenceEqual(currSecondary))
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "placeholder"u8, currSecondary);
                }

                break;

            case WebNodeKind.Image:
                if (!prevPrimary.SequenceEqual(currPrimary))
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "src"u8, currPrimary);
                }

                if (!prevSecondary.SequenceEqual(currSecondary))
                {
                    WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "alt"u8, currSecondary);
                }

                break;

            case WebNodeKind.Icon:
                if (prev.IconId != curr.IconId)
                {
                    EmitIconAttr(curr.DomNodeId, parentDomId, in curr);
                }

                if (!prevPrimary.SequenceEqual(currPrimary))
                {
                    if (currPrimary.IsEmpty)
                    {
                        WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-ravia-icon-src"u8, ReadOnlySpan<byte>.Empty);
                    }
                    else
                    {
                        WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-ravia-icon-src"u8, currPrimary);
                    }
                }

                break;

            case WebNodeKind.Anchor:
                EmitAnchorUpdates(parentDomId, in prev, in curr, prevPrimary, currPrimary, prevSecondary, currSecondary);
                break;

            case WebNodeKind.Video:
                if (prev.DeclarativeHash != curr.DeclarativeHash || !prevPrimary.SequenceEqual(currPrimary))
                {
                    WritePatch(WebDomPatchOp.SyncVideo, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, currPrimary, ReadOnlySpan<byte>.Empty);
                }

                break;

            case WebNodeKind.MapView:
                if (prev.DeclarativeHash != curr.DeclarativeHash || !prevSecondary.SequenceEqual(currSecondary))
                {
                    WritePatch(WebDomPatchOp.SyncMap, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, currSecondary, ReadOnlySpan<byte>.Empty);
                }

                break;

            case WebNodeKind.Canvas:
                if (prev.DeclarativeHash != curr.DeclarativeHash || !prevSecondary.SequenceEqual(currSecondary))
                {
                    WritePatch(WebDomPatchOp.SyncCanvas, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, currSecondary, ReadOnlySpan<byte>.Empty);
                }

                break;
        }

        ReadOnlySpan<byte> prevAria = prevTree.GetSlice(prev.AriaLabelUtf8);
        ReadOnlySpan<byte> currAria = currTree.GetSlice(curr.AriaLabelUtf8);
        if (!prevAria.SequenceEqual(currAria))
        {
            WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "aria-label"u8, currAria);
        }

        ReadOnlySpan<byte> prevTestId = prevTree.GetSlice(prev.TestIdUtf8);
        ReadOnlySpan<byte> currTestId = currTree.GetSlice(curr.TestIdUtf8);
        if (!prevTestId.SequenceEqual(currTestId))
        {
            WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-testid"u8, currTestId);
        }

        EmitSemanticAttrsOnUpdate(prevTree, in prev, currTree, in curr, parentDomId);
        EmitStyleMetadataAttrsOnUpdate(prevTree, in prev, currTree, in curr, parentDomId);
        EmitEventMaskAndDnDAttrsOnUpdate(in prev, in curr, parentDomId);
        EmitOverlayStateUpdates(in prev, in curr, parentDomId);
        EmitProgrammaticScrollIfNeeded(in curr, parentDomId);
    }

    private void EmitAnchorUpdates(
        uint parentDomId,
        in WebNode prev,
        in WebNode curr,
        ReadOnlySpan<byte> prevHref,
        ReadOnlySpan<byte> currHref,
        ReadOnlySpan<byte> prevTarget,
        ReadOnlySpan<byte> currTarget)
    {
        if (!prevHref.SequenceEqual(currHref))
        {
            if (currHref.IsEmpty)
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "href"u8, ReadOnlySpan<byte>.Empty);
            }
            else
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "href"u8, currHref);
            }
        }

        if (!prevTarget.SequenceEqual(currTarget))
        {
            if (currTarget.IsEmpty)
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "target"u8, ReadOnlySpan<byte>.Empty);
            }
            else
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "target"u8, currTarget);
            }
        }

        WebNodeFlags diffFlags = prev.NodeFlags ^ curr.NodeFlags;
        if ((diffFlags & WebNodeFlags.AnchorActive) != 0)
        {
            if ((curr.NodeFlags & WebNodeFlags.AnchorActive) != 0)
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "aria-current"u8, "page"u8);
            }
            else
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "aria-current"u8, ReadOnlySpan<byte>.Empty);
            }
        }

        if ((diffFlags & WebNodeFlags.AnchorDisabled) != 0)
        {
            if ((curr.NodeFlags & WebNodeFlags.AnchorDisabled) != 0)
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "aria-disabled"u8, "true"u8);
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "tabindex"u8, "-1"u8);
            }
            else
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "aria-disabled"u8, ReadOnlySpan<byte>.Empty);
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "tabindex"u8, ReadOnlySpan<byte>.Empty);
            }
        }

        if ((diffFlags & WebNodeFlags.AnchorReplace) != 0)
        {
            if ((curr.NodeFlags & WebNodeFlags.AnchorReplace) != 0)
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "data-ravia-replace"u8, "1"u8);
            }
            else
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "data-ravia-replace"u8, ReadOnlySpan<byte>.Empty);
            }
        }

        if ((diffFlags & WebNodeFlags.AnchorSpaLink) != 0)
        {
            if ((curr.NodeFlags & WebNodeFlags.AnchorSpaLink) != 0)
            {
                WritePatch(WebDomPatchOp.SetAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "data-ravia-link"u8, "1"u8);
            }
            else
            {
                WritePatch(WebDomPatchOp.RemoveAttr, curr.DomNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, (ushort)curr.NodeFlags, "data-ravia-link"u8, ReadOnlySpan<byte>.Empty);
            }
        }
    }

    private void EmitIconAttr(uint domNodeId, uint parentDomId, in WebNode curr)
    {
        Span<byte> idBuf = stackalloc byte[20];
        int written = WebNodeTree.WriteUInt64Ascii((uint)curr.IconId, idBuf);
        WritePatch(WebDomPatchOp.SetAttr, domNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, "data-ravia-icon"u8, idBuf.Slice(0, written));
    }

    private void WritePatch(
        WebDomPatchOp op,
        uint domNodeId,
        uint parentDomId,
        uint beforeDomId,
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        ushort flags,
        ReadOnlySpan<byte> payload1,
        ReadOnlySpan<byte> payload2)
    {
        int p1Len = Math.Min(payload1.Length, ushort.MaxValue);
        int p2Len = Math.Min(payload2.Length, ushort.MaxValue);
        int recordSize = RecordHeaderBytes + p1Len + p2Len;
        EnsureCommandCapacity(_commandBytes + recordSize);

        Span<byte> dst = _commandBuffer.AsSpan(_commandBytes, recordSize);
        dst[0] = (byte)op;
        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(1, 4), domNodeId);
        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(5, 4), parentDomId);
        dst[9] = (byte)kind;
        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(10, 4), componentId);
        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(14, 4), stableKey);
        BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(18, 2), eventSlotId);
        BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(20, 2), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(22, 2), (ushort)p1Len);
        BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(24, 2), (ushort)p2Len);
        BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(26, 4), beforeDomId);

        if (p1Len > 0)
        {
            payload1.Slice(0, p1Len).CopyTo(dst.Slice(RecordHeaderBytes, p1Len));
        }

        if (p2Len > 0)
        {
            payload2.Slice(0, p2Len).CopyTo(dst.Slice(RecordHeaderBytes + p1Len, p2Len));
        }

        _commandBytes += recordSize;
        _patchCount++;
    }

    /// <summary>Decodes a binary command buffer into managed <see cref="WebDomPatch"/> records for testing/diagnostics.</summary>
    public static List<WebDomPatch> DecodePatches(ReadOnlySpan<byte> commandBuffer)
    {
        var result = new List<WebDomPatch>();
        if (commandBuffer.Length < PatchHeaderBytes)
        {
            return result;
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(0, 4));
        int offset = PatchHeaderBytes;
        for (uint i = 0; i < count && offset + RecordHeaderBytes <= commandBuffer.Length; i++)
        {
            WebDomPatchOp op = (WebDomPatchOp)commandBuffer[offset];
            uint domNodeId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 1, 4));
            uint parentDomId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 5, 4));
            WebNodeKind kind = (WebNodeKind)commandBuffer[offset + 9];
            uint componentId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 10, 4));
            uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 14, 4));
            ushort eventSlotId = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 18, 2));
            ushort p1Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 22, 2));
            ushort p2Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 24, 2));
            offset += RecordHeaderBytes;

            if (offset + p1Len + p2Len > commandBuffer.Length)
            {
                break;
            }

            string p1 = p1Len > 0 ? Encoding.UTF8.GetString(commandBuffer.Slice(offset, p1Len)) : string.Empty;
            offset += p1Len;
            string p2 = p2Len > 0 ? Encoding.UTF8.GetString(commandBuffer.Slice(offset, p2Len)) : string.Empty;
            offset += p2Len;

            result.Add(new WebDomPatch(op, domNodeId, parentDomId, kind, componentId, stableKey, eventSlotId, p1, p2));
        }

        return result;
    }

    private void EnsureCommandCapacity(int required)
    {
        if (required <= _commandBuffer.Length) return;
        int next = _commandBuffer.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _commandBuffer, next);
    }

    private void EnsureScratchCapacity(int prevCount, int currCount)
    {
        if (_prevMatched.Length < prevCount)
        {
            _prevMatched = new bool[Math.Max(prevCount, _prevMatched.Length * 2)];
        }

        if (_currToPrev.Length < currCount)
        {
            _currToPrev = new int[Math.Max(currCount, _currToPrev.Length * 2)];
        }
    }
}
