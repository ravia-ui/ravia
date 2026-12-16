using System.Buffers.Binary;
using System.Buffers.Text;

namespace Ravia.Web;

public sealed partial class WebTreeDiffer
{
    private const WebNodeFlags OverlaySyncFlagsMask =
        WebNodeFlags.OverlayOpen |
        WebNodeFlags.OverlayTooltip |
        WebNodeFlags.OverlayDismissOnOutsideClick |
        WebNodeFlags.OverlayModal |
        WebNodeFlags.OverlayTrapFocus;

    /// <summary>
    /// Encodes a standalone O(1) <see cref="WebDomPatchOp.SetEnvironmentPrefs"/> command updating root
    /// <c>data-ravia-theme</c>, <c>data-ravia-reduced-motion</c>, <c>data-ravia-reduced-transparency</c>,
    /// <c>data-ravia-high-contrast</c>, and <c>data-ravia-invert-colors</c> (<c>0 B</c> GC).
    /// </summary>
    public ReadOnlySpan<byte> EncodeEnvironmentPrefsPatch(bool isDark, in AccessibilityPreferences prefs)
    {
        _commandBytes = PatchHeaderBytes;
        _patchCount = 0;

        ushort envFlags = 0;
        if (isDark) envFlags |= 1 << 0;
        if (prefs.PrefersReducedMotion) envFlags |= 1 << 1;
        if (prefs.PrefersReducedTransparency) envFlags |= 1 << 2;
        if (prefs.PrefersHighContrast) envFlags |= 1 << 3;
        if (prefs.InvertColors) envFlags |= 1 << 4;

        WritePatch(
            WebDomPatchOp.SetEnvironmentPrefs,
            domNodeId: 0u,
            parentDomId: 0u,
            beforeDomId: 0u,
            WebNodeKind.Root,
            componentId: 0u,
            stableKey: 0u,
            eventSlotId: 0,
            flags: envFlags,
            isDark ? "dark"u8 : "light"u8,
            ReadOnlySpan<byte>.Empty);
        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(0, 4), (uint)_patchCount);
        return _commandBuffer.AsSpan(0, _commandBytes);
    }

    /// <summary>
    /// Encodes a standalone <see cref="WebDomPatchOp.SetScrollOffset"/> command with zero-GC ASCII
    /// <c>"scrollLeft|scrollTop"</c> payload (<c>0 B</c> GC).
    /// </summary>
    public ReadOnlySpan<byte> EncodeScrollOffsetPatch(uint domNodeId, float scrollX, float scrollY)
    {
        _commandBytes = PatchHeaderBytes;
        _patchCount = 0;

        Span<byte> buf = stackalloc byte[48];
        int len = FormatScrollOffsetAscii(scrollX, scrollY, buf);
        WritePatch(
            WebDomPatchOp.SetScrollOffset,
            domNodeId,
            parentDomId: 0u,
            beforeDomId: 0u,
            WebNodeKind.ScrollView,
            componentId: 0u,
            stableKey: 0u,
            eventSlotId: 0,
            flags: 0,
            buf.Slice(0, len),
            ReadOnlySpan<byte>.Empty);
        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(0, 4), (uint)_patchCount);
        return _commandBuffer.AsSpan(0, _commandBytes);
    }

    private void EmitSemanticAttrsOnCreate(WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        ReadOnlySpan<byte> role = ResolveRoleUtf8(currTree, in curr);
        if (!role.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "role"u8, role);
        }

        if (curr.HeadingLevel > 0)
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-level"u8, curr.HeadingLevel);
        }

        EmitStateAttrs(currTree, currTree, curr.DomNodeId, parentDomId, in curr, hasPrev: false, default);
        EmitTableAttrsOnCreate(in curr, parentDomId);
        EmitRangeAndValueAttrsOnCreate(currTree, in curr, parentDomId);
        EmitExtraAriaAttrsOnCreate(currTree, in curr, parentDomId);

        if (curr.HasTabIndex && !(curr.Kind == WebNodeKind.Anchor && (curr.NodeFlags & WebNodeFlags.AnchorDisabled) != 0))
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "tabindex"u8, curr.TabIndex);
        }

        if (curr.AriaHidden)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-hidden"u8, "true"u8);
        }
    }

    private void EmitSemanticAttrsOnUpdate(WebNodeTree prevTree, in WebNode prev, WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        ReadOnlySpan<byte> prevRole = ResolveRoleUtf8(prevTree, in prev);
        ReadOnlySpan<byte> currRole = ResolveRoleUtf8(currTree, in curr);
        if (!prevRole.SequenceEqual(currRole))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "role"u8, currRole);
        }

        if (prev.HeadingLevel != curr.HeadingLevel)
        {
            if (curr.HeadingLevel > 0) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-level"u8, curr.HeadingLevel);
            else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-level"u8);
        }

        EmitStateAttrs(prevTree, currTree, curr.DomNodeId, parentDomId, in curr, hasPrev: true, in prev);
        EmitTableAttrsOnUpdate(in prev, in curr, parentDomId);
        EmitRangeAndValueAttrsOnUpdate(prevTree, in prev, currTree, in curr, parentDomId);
        EmitExtraAriaAttrsOnUpdate(prevTree, in prev, currTree, in curr, parentDomId);

        bool currDisabledAnchor = curr.Kind == WebNodeKind.Anchor && (curr.NodeFlags & WebNodeFlags.AnchorDisabled) != 0;
        if (!currDisabledAnchor)
        {
            bool prevDisabledAnchor = prev.Kind == WebNodeKind.Anchor && (prev.NodeFlags & WebNodeFlags.AnchorDisabled) != 0;
            bool prevHadTab = prev.HasTabIndex && !prevDisabledAnchor;
            if (prevHadTab != curr.HasTabIndex || (curr.HasTabIndex && prev.TabIndex != curr.TabIndex))
            {
                if (curr.HasTabIndex) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "tabindex"u8, curr.TabIndex);
                else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "tabindex"u8);
            }
        }

        if (prev.AriaHidden != curr.AriaHidden)
        {
            if (curr.AriaHidden) EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-hidden"u8, "true"u8);
            else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-hidden"u8);
        }
    }

    private void EmitStateAttrs(WebNodeTree prevTree, WebNodeTree currTree, uint domNodeId, uint parentDomId, in WebNode curr, bool hasPrev, in WebNode prev)
    {
        AccessibilityStates prevStates = hasPrev ? prev.SemanticStates : AccessibilityStates.None;
        AccessibilityStates currStates = curr.SemanticStates;

        if (curr.Kind != WebNodeKind.Anchor)
        {
            bool prevDis = (prevStates & AccessibilityStates.Disabled) != 0;
            bool currDis = (currStates & AccessibilityStates.Disabled) != 0;
            if (currDis != prevDis)
            {
                if (currDis) EmitAttr(domNodeId, parentDomId, in curr, "aria-disabled"u8, "true"u8);
                else if (hasPrev) EmitRemoveAttr(domNodeId, parentDomId, in curr, "aria-disabled"u8);
            }
        }

        ReadOnlySpan<byte> prevExp = ResolveExpandedUtf8(prevStates);
        ReadOnlySpan<byte> currExp = ResolveExpandedUtf8(currStates);
        if (!prevExp.SequenceEqual(currExp))
        {
            EmitAttrOrRemove(domNodeId, parentDomId, in curr, "aria-expanded"u8, currExp);
        }

        ReadOnlySpan<byte> prevChk = hasPrev ? ResolveCheckedUtf8(prevTree, in prev) : ReadOnlySpan<byte>.Empty;
        ReadOnlySpan<byte> currChk = ResolveCheckedUtf8(currTree, in curr);
        if (!prevChk.SequenceEqual(currChk))
        {
            EmitAttrOrRemove(domNodeId, parentDomId, in curr, "aria-checked"u8, currChk);
        }

        EmitBoolStateAttr(domNodeId, parentDomId, in curr, prevStates, currStates, hasPrev, AccessibilityStates.Selected, "aria-selected"u8);
        EmitBoolStateAttr(domNodeId, parentDomId, in curr, prevStates, currStates, hasPrev, AccessibilityStates.Required, "aria-required"u8);
        EmitBoolStateAttr(domNodeId, parentDomId, in curr, prevStates, currStates, hasPrev, AccessibilityStates.Invalid, "aria-invalid"u8);
        EmitBoolStateAttr(domNodeId, parentDomId, in curr, prevStates, currStates, hasPrev, AccessibilityStates.Modal, "aria-modal"u8);
        EmitBoolStateAttr(domNodeId, parentDomId, in curr, prevStates, currStates, hasPrev, AccessibilityStates.Busy, "aria-busy"u8);

        ReadOnlySpan<byte> prevLive = ResolveLiveUtf8(prevStates);
        ReadOnlySpan<byte> currLive = ResolveLiveUtf8(currStates);
        if (!prevLive.SequenceEqual(currLive))
        {
            EmitAttrOrRemove(domNodeId, parentDomId, in curr, "aria-live"u8, currLive);
        }
    }

    private void EmitBoolStateAttr(
        uint domNodeId,
        uint parentDomId,
        in WebNode curr,
        AccessibilityStates prevStates,
        AccessibilityStates currStates,
        bool hasPrev,
        AccessibilityStates flag,
        ReadOnlySpan<byte> attrName)
    {
        bool had = (prevStates & flag) != 0;
        bool has = (currStates & flag) != 0;
        if (had == has) return;
        if (has) EmitAttr(domNodeId, parentDomId, in curr, attrName, "true"u8);
        else if (hasPrev) EmitRemoveAttr(domNodeId, parentDomId, in curr, attrName);
    }

    private void EmitTableAttrsOnCreate(in WebNode curr, uint parentDomId)
    {
        if (!curr.HasTableInfo) return;
        AccessibilityTableCellInfo info = curr.TableInfo;
        if (info.RowCount > 0) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-rowcount"u8, info.RowCount);
        if (info.ColumnCount > 0) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-colcount"u8, info.ColumnCount);

        bool isRow = curr.HasSemanticRole && curr.SemanticRole == AccessibilityRole.TableRow;
        bool isCell = (curr.HasSemanticRole && curr.SemanticRole == AccessibilityRole.TableCell) ||
            info.IsHeader ||
            (!curr.HasSemanticRole && info.RowCount == 0 && info.ColumnCount == 0);

        if (isRow || isCell)
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-rowindex"u8, Math.Max(0, info.RowIndex) + 1);
        }

        if (isCell)
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-colindex"u8, Math.Max(0, info.ColumnIndex) + 1);
            if (info.RowSpan > 1) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-rowspan"u8, info.RowSpan);
            if (info.ColumnSpan > 1) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "aria-colspan"u8, info.ColumnSpan);
        }
    }

    private void EmitTableAttrsOnUpdate(in WebNode prev, in WebNode curr, uint parentDomId)
    {
        if (!prev.HasTableInfo && !curr.HasTableInfo)
        {
            return;
        }

        GetTableRoleFlags(in prev, out bool prevIsRow, out bool prevIsCell);
        GetTableRoleFlags(in curr, out bool currIsRow, out bool currIsCell);

        if (prev.HasTableInfo == curr.HasTableInfo &&
            prevIsRow == currIsRow &&
            prevIsCell == currIsCell &&
            prev.TableInfo.Equals(curr.TableInfo))
        {
            return;
        }

        int prevRowCount = prev.HasTableInfo && prev.TableInfo.RowCount > 0 ? prev.TableInfo.RowCount : 0;
        int currRowCount = curr.HasTableInfo && curr.TableInfo.RowCount > 0 ? curr.TableInfo.RowCount : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-rowcount"u8, prevRowCount, currRowCount);

        int prevColCount = prev.HasTableInfo && prev.TableInfo.ColumnCount > 0 ? prev.TableInfo.ColumnCount : 0;
        int currColCount = curr.HasTableInfo && curr.TableInfo.ColumnCount > 0 ? curr.TableInfo.ColumnCount : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-colcount"u8, prevColCount, currColCount);

        int prevRowIdx = prev.HasTableInfo && (prevIsRow || prevIsCell) ? Math.Max(0, prev.TableInfo.RowIndex) + 1 : 0;
        int currRowIdx = curr.HasTableInfo && (currIsRow || currIsCell) ? Math.Max(0, curr.TableInfo.RowIndex) + 1 : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-rowindex"u8, prevRowIdx, currRowIdx);

        int prevColIdx = prev.HasTableInfo && prevIsCell ? Math.Max(0, prev.TableInfo.ColumnIndex) + 1 : 0;
        int currColIdx = curr.HasTableInfo && currIsCell ? Math.Max(0, curr.TableInfo.ColumnIndex) + 1 : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-colindex"u8, prevColIdx, currColIdx);

        int prevRowSpan = prev.HasTableInfo && prevIsCell && prev.TableInfo.RowSpan > 1 ? prev.TableInfo.RowSpan : 0;
        int currRowSpan = curr.HasTableInfo && currIsCell && curr.TableInfo.RowSpan > 1 ? curr.TableInfo.RowSpan : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-rowspan"u8, prevRowSpan, currRowSpan);

        int prevColSpan = prev.HasTableInfo && prevIsCell && prev.TableInfo.ColumnSpan > 1 ? prev.TableInfo.ColumnSpan : 0;
        int currColSpan = curr.HasTableInfo && currIsCell && curr.TableInfo.ColumnSpan > 1 ? curr.TableInfo.ColumnSpan : 0;
        DiffPositiveIntAttr(in curr, parentDomId, "aria-colspan"u8, prevColSpan, currColSpan);
    }

    private static void GetTableRoleFlags(in WebNode node, out bool isRow, out bool isCell)
    {
        if (!node.HasTableInfo)
        {
            isRow = false;
            isCell = false;
            return;
        }

        AccessibilityTableCellInfo info = node.TableInfo;
        isRow = node.HasSemanticRole && node.SemanticRole == AccessibilityRole.TableRow;
        isCell = (node.HasSemanticRole && node.SemanticRole == AccessibilityRole.TableCell) ||
            info.IsHeader ||
            (!node.HasSemanticRole && info.RowCount == 0 && info.ColumnCount == 0);
    }

    private void DiffPositiveIntAttr(in WebNode curr, uint parentDomId, ReadOnlySpan<byte> attrName, int prevVal, int currVal)
    {
        if (prevVal == currVal) return;
        if (currVal > 0) EmitIntAttr(curr.DomNodeId, parentDomId, in curr, attrName, currVal);
        else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, attrName);
    }

    private static bool IsRangeAriaRole(in WebNode node) =>
        node.HasAriaRange ||
        (node.HasSemanticRole && node.SemanticRole is AccessibilityRole.Slider or AccessibilityRole.ProgressBar or AccessibilityRole.SpinButton);

    private void EmitRangeAndValueAttrsOnCreate(WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        bool isRange = IsRangeAriaRole(in curr);
        ReadOnlySpan<byte> valText = isRange ? currTree.GetSlice(curr.AriaValueUtf8) : ReadOnlySpan<byte>.Empty;
        if (!valText.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuetext"u8, valText);
        }

        if (curr.HasAriaRange)
        {
            EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemin"u8, curr.AriaValueMin);
            EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemax"u8, curr.AriaValueMax);
            if (float.IsFinite(curr.AriaValueNow))
            {
                EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8, curr.AriaValueNow);
            }
        }
        else if (!valText.IsEmpty && TryParseNumericAriaValue(valText, in curr, out float parsedVal))
        {
            EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8, parsedVal);
        }
    }

    private void EmitRangeAndValueAttrsOnUpdate(WebNodeTree prevTree, in WebNode prev, WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        ReadOnlySpan<byte> prevVal = IsRangeAriaRole(in prev) ? prevTree.GetSlice(prev.AriaValueUtf8) : ReadOnlySpan<byte>.Empty;
        ReadOnlySpan<byte> currVal = IsRangeAriaRole(in curr) ? currTree.GetSlice(curr.AriaValueUtf8) : ReadOnlySpan<byte>.Empty;
        if (!prevVal.SequenceEqual(currVal))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "aria-valuetext"u8, currVal);
        }

        if (curr.HasAriaRange)
        {
            if (!prev.HasAriaRange || BitConverter.SingleToInt32Bits(prev.AriaValueMin) != BitConverter.SingleToInt32Bits(curr.AriaValueMin))
            {
                EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemin"u8, curr.AriaValueMin);
            }

            if (!prev.HasAriaRange || BitConverter.SingleToInt32Bits(prev.AriaValueMax) != BitConverter.SingleToInt32Bits(curr.AriaValueMax))
            {
                EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemax"u8, curr.AriaValueMax);
            }

            bool prevFin = prev.HasAriaRange && float.IsFinite(prev.AriaValueNow);
            bool currFin = float.IsFinite(curr.AriaValueNow);
            if (currFin && (!prevFin || BitConverter.SingleToInt32Bits(prev.AriaValueNow) != BitConverter.SingleToInt32Bits(curr.AriaValueNow)))
            {
                EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8, curr.AriaValueNow);
            }
            else if (!currFin && prevFin)
            {
                EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8);
            }
        }
        else if (prev.HasAriaRange)
        {
            EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemin"u8);
            EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuemax"u8);
            EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8);
        }
        else if (!prevVal.SequenceEqual(currVal))
        {
            if (TryParseNumericAriaValue(currVal, in curr, out float parsedVal))
            {
                EmitFloatAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8, parsedVal);
            }
            else if (TryParseNumericAriaValue(prevVal, in prev, out _))
            {
                EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "aria-valuenow"u8);
            }
        }
    }

    private void EmitExtraAriaAttrsOnCreate(WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        ReadOnlySpan<byte> orient = ResolveOrientationUtf8(curr.AriaOrientation);
        if (!orient.IsEmpty) EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-orientation"u8, orient);

        ReadOnlySpan<byte> popup = currTree.GetSlice(curr.AriaHasPopupUtf8);
        if (!popup.IsEmpty) EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-haspopup"u8, popup);

        ReadOnlySpan<byte> controls = currTree.GetSlice(curr.AriaControlsUtf8);
        if (!controls.IsEmpty) EmitAttr(curr.DomNodeId, parentDomId, in curr, "aria-controls"u8, controls);
    }

    private void EmitExtraAriaAttrsOnUpdate(WebNodeTree prevTree, in WebNode prev, WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        if (prev.AriaOrientation != curr.AriaOrientation)
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "aria-orientation"u8, ResolveOrientationUtf8(curr.AriaOrientation));
        }

        ReadOnlySpan<byte> prevPopup = prevTree.GetSlice(prev.AriaHasPopupUtf8);
        ReadOnlySpan<byte> currPopup = currTree.GetSlice(curr.AriaHasPopupUtf8);
        if (!prevPopup.SequenceEqual(currPopup))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "aria-haspopup"u8, currPopup);
        }

        ReadOnlySpan<byte> prevCtrl = prevTree.GetSlice(prev.AriaControlsUtf8);
        ReadOnlySpan<byte> currCtrl = currTree.GetSlice(curr.AriaControlsUtf8);
        if (!prevCtrl.SequenceEqual(currCtrl))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "aria-controls"u8, currCtrl);
        }
    }

    private void EmitEventMaskAndDnDAttrsOnCreate(in WebNode curr, uint parentDomId)
    {
        if (curr.HasEventMask || curr.EventMask != WebEventMask.None)
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-ev"u8, (ushort)curr.EventMask);
        }

        if ((curr.EventMask & WebEventMask.ScrollSync) != 0 || curr.Kind == WebNodeKind.ScrollView)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-scroll"u8, "1"u8);
        }

        if ((curr.EventMask & WebEventMask.Draggable) != 0)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "draggable"u8, "true"u8);
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-draggable"u8, "1"u8);
        }

        if ((curr.EventMask & WebEventMask.DropTarget) != 0)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-droptarget"u8, "1"u8);
        }

        if ((curr.EventMask & WebEventMask.LayoutMeasure) != 0)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-measure"u8, "1"u8);
        }
    }

    private void EmitEventMaskAndDnDAttrsOnUpdate(in WebNode prev, in WebNode curr, uint parentDomId)
    {
        bool prevHasMask = prev.HasEventMask || prev.EventMask != WebEventMask.None;
        bool currHasMask = curr.HasEventMask || curr.EventMask != WebEventMask.None;
        if (prevHasMask == currHasMask && prev.EventMask == curr.EventMask)
        {
            return;
        }

        if (currHasMask)
        {
            EmitIntAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-ev"u8, (ushort)curr.EventMask);
        }
        else
        {
            EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-ev"u8);
        }

        WebEventMask diff = prev.EventMask ^ curr.EventMask;
        if ((diff & WebEventMask.ScrollSync) != 0 && curr.Kind != WebNodeKind.ScrollView)
        {
            if ((curr.EventMask & WebEventMask.ScrollSync) != 0) EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-scroll"u8, "1"u8);
            else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-scroll"u8);
        }

        if ((diff & WebEventMask.Draggable) != 0)
        {
            if ((curr.EventMask & WebEventMask.Draggable) != 0)
            {
                EmitAttr(curr.DomNodeId, parentDomId, in curr, "draggable"u8, "true"u8);
                EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-draggable"u8, "1"u8);
            }
            else
            {
                EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "draggable"u8);
                EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-draggable"u8);
            }
        }

        if ((diff & WebEventMask.DropTarget) != 0)
        {
            if ((curr.EventMask & WebEventMask.DropTarget) != 0) EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-droptarget"u8, "1"u8);
            else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-droptarget"u8);
        }

        if ((diff & WebEventMask.LayoutMeasure) != 0)
        {
            if ((curr.EventMask & WebEventMask.LayoutMeasure) != 0) EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-measure"u8, "1"u8);
            else EmitRemoveAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-measure"u8);
        }
    }

    private void EmitOverlayOnCreate(in WebNode curr, uint parentDomId)
    {
        if (!IsOverlayKind(curr.Kind))
        {
            return;
        }

        WriteOverlaySyncPatch(in curr, parentDomId);
    }

    private void EmitOverlayStateUpdates(in WebNode prev, in WebNode curr, uint parentDomId)
    {
        if (!IsOverlayKind(curr.Kind))
        {
            return;
        }

        if ((prev.NodeFlags & OverlaySyncFlagsMask) == (curr.NodeFlags & OverlaySyncFlagsMask) &&
            prev.AnchorKey == curr.AnchorKey &&
            prev.OverlayPlacement == curr.OverlayPlacement &&
            prev.OverlayOffsetPx == curr.OverlayOffsetPx)
        {
            return;
        }

        WriteOverlaySyncPatch(in curr, parentDomId);
    }

    private void WriteOverlaySyncPatch(in WebNode curr, uint parentDomId)
    {
        Span<byte> anchorBuf = stackalloc byte[32];
        int anchorLen = 0;
        if (curr.AnchorKey != 0u)
        {
            "--ravia-a-"u8.CopyTo(anchorBuf);
            anchorLen = 10;
            if (Utf8Formatter.TryFormat(curr.AnchorKey, anchorBuf.Slice(anchorLen), out int written))
            {
                anchorLen += written;
            }
        }

        Span<byte> placementBuf = stackalloc byte[24];
        int placementLen = 0;
        if (Utf8Formatter.TryFormat((byte)curr.OverlayPlacement, placementBuf, out int pWritten))
        {
            placementLen = pWritten;
            placementBuf[placementLen++] = (byte)'|';
            if (Utf8Formatter.TryFormat(curr.OverlayOffsetPx, placementBuf.Slice(placementLen), out int oWritten))
            {
                placementLen += oWritten;
            }
        }

        WritePatch(
            WebDomPatchOp.SyncOverlay,
            curr.DomNodeId,
            parentDomId,
            beforeDomId: 0u,
            curr.Kind,
            curr.ComponentId,
            curr.StableKey,
            curr.EventSlotId,
            (ushort)(curr.NodeFlags & OverlaySyncFlagsMask),
            anchorBuf.Slice(0, anchorLen),
            placementBuf.Slice(0, placementLen));
    }

    private void EmitProgrammaticScrollIfNeeded(in WebNode curr, uint parentDomId)
    {
        if (!curr.HasProgrammaticScroll)
        {
            return;
        }

        Span<byte> buf = stackalloc byte[48];
        int len = FormatScrollOffsetAscii(curr.ProgrammaticScrollX, curr.ProgrammaticScrollY, buf);
        WritePatch(
            WebDomPatchOp.SetScrollOffset,
            curr.DomNodeId,
            parentDomId,
            beforeDomId: 0u,
            curr.Kind,
            curr.ComponentId,
            curr.StableKey,
            curr.EventSlotId,
            flags: 0,
            buf.Slice(0, len),
            ReadOnlySpan<byte>.Empty);
    }

    private void EmitAttr(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> name, ReadOnlySpan<byte> value) =>
        WritePatch(WebDomPatchOp.SetAttr, domNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, name, value);

    private void EmitRemoveAttr(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> name) =>
        WritePatch(WebDomPatchOp.RemoveAttr, domNodeId, parentDomId, 0u, curr.Kind, curr.ComponentId, curr.StableKey, curr.EventSlotId, 0, name, ReadOnlySpan<byte>.Empty);

    private void EmitAttrOrRemove(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> name, ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty) EmitRemoveAttr(domNodeId, parentDomId, in curr, name);
        else EmitAttr(domNodeId, parentDomId, in curr, name, value);
    }

    private void EmitIntAttr(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> name, int value)
    {
        Span<byte> buf = stackalloc byte[16];
        if (Utf8Formatter.TryFormat(value, buf, out int written))
        {
            EmitAttr(domNodeId, parentDomId, in curr, name, buf.Slice(0, written));
        }
    }

    private void EmitFloatAttr(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> name, float value)
    {
        float rounded = float.IsFinite(value) ? MathF.Round(value, 2) : 0f;
        if (rounded == 0f) rounded = 0f;
        Span<byte> buf = stackalloc byte[32];
        if (Utf8Formatter.TryFormat(rounded, buf, out int written))
        {
            EmitAttr(domNodeId, parentDomId, in curr, name, buf.Slice(0, written));
        }
    }

    private static int FormatScrollOffsetAscii(float x, float y, Span<byte> dest)
    {
        float sx = float.IsFinite(x) && x > 0f ? MathF.Round(x, 2) : 0f;
        float sy = float.IsFinite(y) && y > 0f ? MathF.Round(y, 2) : 0f;
        if (!Utf8Formatter.TryFormat(sx, dest, out int w1)) return 0;
        dest[w1++] = (byte)'|';
        if (!Utf8Formatter.TryFormat(sy, dest.Slice(w1), out int w2)) return w1;
        return w1 + w2;
    }

    private static bool IsOverlayKind(WebNodeKind kind) =>
        kind is WebNodeKind.Popover or WebNodeKind.Tooltip or WebNodeKind.Dialog or WebNodeKind.BottomSheet;

    private static ReadOnlySpan<byte> ResolveRoleUtf8(WebNodeTree tree, in WebNode node)
    {
        if (node.CustomRoleUtf8.HasValue)
        {
            return tree.GetSlice(node.CustomRoleUtf8);
        }

        if (node.HasTableInfo && node.TableInfo.IsHeader &&
            (!node.HasSemanticRole || node.SemanticRole == AccessibilityRole.TableCell))
        {
            return "columnheader"u8;
        }

        if (!node.HasSemanticRole)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return node.SemanticRole switch
        {
            AccessibilityRole.Group => "group"u8,
            AccessibilityRole.Button => node.Kind == WebNodeKind.Button ? ReadOnlySpan<byte>.Empty : "button"u8,
            AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput =>
                node.Kind is WebNodeKind.TextInput or WebNodeKind.TextArea ? ReadOnlySpan<byte>.Empty : "textbox"u8,
            AccessibilityRole.Image => node.Kind == WebNodeKind.Image ? ReadOnlySpan<byte>.Empty : "img"u8,
            AccessibilityRole.ScrollArea => "region"u8,
            AccessibilityRole.Popover => "region"u8,
            AccessibilityRole.Tooltip => node.Kind == WebNodeKind.Tooltip ? ReadOnlySpan<byte>.Empty : "tooltip"u8,
            AccessibilityRole.CheckBox => "checkbox"u8,
            AccessibilityRole.Switch => "switch"u8,
            AccessibilityRole.Slider => "slider"u8,
            AccessibilityRole.ProgressBar => "progressbar"u8,
            AccessibilityRole.ComboBox => "combobox"u8,
            AccessibilityRole.TabList => "tablist"u8,
            AccessibilityRole.Tab => "tab"u8,
            AccessibilityRole.SpinButton => "spinbutton"u8,
            AccessibilityRole.Status => "status"u8,
            AccessibilityRole.Heading => "heading"u8,
            AccessibilityRole.Link => node.Kind == WebNodeKind.Anchor ? ReadOnlySpan<byte>.Empty : "link"u8,
            AccessibilityRole.Table => "table"u8,
            AccessibilityRole.TableRow => "row"u8,
            AccessibilityRole.TableCell => "cell"u8,
            AccessibilityRole.Dialog => node.Kind is WebNodeKind.Dialog or WebNodeKind.BottomSheet ? ReadOnlySpan<byte>.Empty : "dialog"u8,
            _ => ReadOnlySpan<byte>.Empty,
        };
    }

    private static ReadOnlySpan<byte> ResolveExpandedUtf8(AccessibilityStates states)
    {
        if ((states & AccessibilityStates.Expanded) != 0) return "true"u8;
        if ((states & AccessibilityStates.Collapsed) != 0) return "false"u8;
        return ReadOnlySpan<byte>.Empty;
    }

    private static ReadOnlySpan<byte> ResolveCheckedUtf8(WebNodeTree tree, in WebNode node)
    {
        if ((node.SemanticStates & AccessibilityStates.Mixed) != 0) return "mixed"u8;
        if ((node.SemanticStates & AccessibilityStates.Checked) != 0) return "true"u8;
        if (node.HasSemanticRole && node.SemanticRole is AccessibilityRole.CheckBox or AccessibilityRole.Switch)
        {
            return "false"u8;
        }

        if (node.CustomRoleUtf8.HasValue && tree.GetSlice(node.CustomRoleUtf8).SequenceEqual("radio"u8))
        {
            return "false"u8;
        }

        return ReadOnlySpan<byte>.Empty;
    }

    private static ReadOnlySpan<byte> ResolveLiveUtf8(AccessibilityStates states)
    {
        if ((states & AccessibilityStates.LiveAssertive) != 0) return "assertive"u8;
        if ((states & AccessibilityStates.LivePolite) != 0) return "polite"u8;
        return ReadOnlySpan<byte>.Empty;
    }

    private static ReadOnlySpan<byte> ResolveOrientationUtf8(byte orientation) => orientation switch
    {
        1 => "horizontal"u8,
        2 => "vertical"u8,
        _ => ReadOnlySpan<byte>.Empty,
    };

    private static bool TryParseNumericAriaValue(ReadOnlySpan<byte> valUtf8, in WebNode node, out float value)
    {
        value = 0f;
        if (valUtf8.IsEmpty || !node.HasSemanticRole ||
            node.SemanticRole is not (AccessibilityRole.Slider or AccessibilityRole.ProgressBar or AccessibilityRole.SpinButton))
        {
            return false;
        }

        return Utf8Parser.TryParse(valUtf8, out value, out int consumed) &&
            consumed > 0 &&
            (consumed == valUtf8.Length || (consumed == valUtf8.Length - 1 && valUtf8[consumed] == (byte)'%'));
    }
}
