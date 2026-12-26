using System.Buffers.Binary;

namespace Ravia.Web;

public sealed partial class WebTreeDiffer
{
    /// <summary>
    /// Encodes a standalone atomic O(1) <see cref="WebDomPatchOp.SetEnvironmentPrefs"/> command updating
    /// root <c>data-ravia-theme</c>, <c>data-ravia-reduced-motion</c>, <c>data-ravia-reduced-transparency</c>,
    /// <c>data-ravia-high-contrast</c>, <c>data-ravia-invert-colors</c>, <c>data-ravia-system</c>, and
    /// effective root <c>dir</c> in a single binary patch (<c>0 B</c> GC).
    /// </summary>
    public ReadOnlySpan<byte> EncodeEnvironmentPrefsPatch(
        bool isDark,
        in AccessibilityPreferences prefs,
        ReadOnlySpan<byte> designSystemUtf8,
        TextDirection rootDirection = TextDirection.Inherit)
    {
        _commandBytes = PatchHeaderBytes;
        _patchCount = 0;

        ushort envFlags = 0;
        if (isDark) envFlags |= 1 << 0;
        if (prefs.PrefersReducedMotion) envFlags |= 1 << 1;
        if (prefs.PrefersReducedTransparency) envFlags |= 1 << 2;
        if (prefs.PrefersHighContrast) envFlags |= 1 << 3;
        if (prefs.InvertColors) envFlags |= 1 << 4;
        if (!designSystemUtf8.IsEmpty) envFlags |= 1 << 5;
        if (rootDirection is TextDirection.Ltr or TextDirection.Rtl)
        {
            envFlags |= 1 << 6;
            if (rootDirection == TextDirection.Rtl)
            {
                envFlags |= 1 << 7;
            }
        }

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
            designSystemUtf8);
        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(0, 4), (uint)_patchCount);
        return _commandBuffer.AsSpan(0, _commandBytes);
    }

    private void EmitStyleMetadataAttrsOnCreate(WebNodeTree currTree, in WebNode curr, uint parentDomId)
    {
        ReadOnlySpan<byte> target = currTree.GetSlice(curr.StyleTargetUtf8);
        if (!target.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-target"u8, target);
        }

        ReadOnlySpan<byte> partOwner = currTree.GetSlice(curr.StylePartOwnerUtf8);
        if (!partOwner.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-part-owner"u8, partOwner);
        }

        ReadOnlySpan<byte> part = currTree.GetSlice(curr.StylePartUtf8);
        if (!part.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-part"u8, part);
        }

        ReadOnlySpan<byte> variant = currTree.GetSlice(curr.StyleVariantUtf8);
        if (!variant.IsEmpty)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-variant"u8, variant);
        }

        if (curr.IsUnstyled)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "data-ravia-unstyled"u8, "1"u8);
        }

        ReadOnlySpan<byte> scopes = currTree.GetSlice(curr.StyleScopesUtf8);
        if (!scopes.IsEmpty)
        {
            EmitScopeAttrsOnCreate(curr.DomNodeId, parentDomId, in curr, scopes);
        }

        if (curr.TextDirection is TextDirection.Ltr or TextDirection.Rtl)
        {
            EmitAttr(curr.DomNodeId, parentDomId, in curr, "dir"u8, GetTextDirectionAttrUtf8(curr.TextDirection));
        }
    }

    private void EmitStyleMetadataAttrsOnUpdate(
        WebNodeTree prevTree,
        in WebNode prev,
        WebNodeTree currTree,
        in WebNode curr,
        uint parentDomId)
    {
        ReadOnlySpan<byte> prevTarget = prevTree.GetSlice(prev.StyleTargetUtf8);
        ReadOnlySpan<byte> currTarget = currTree.GetSlice(curr.StyleTargetUtf8);
        if (!prevTarget.SequenceEqual(currTarget))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "data-ravia-target"u8, currTarget);
        }

        ReadOnlySpan<byte> prevPartOwner = prevTree.GetSlice(prev.StylePartOwnerUtf8);
        ReadOnlySpan<byte> currPartOwner = currTree.GetSlice(curr.StylePartOwnerUtf8);
        if (!prevPartOwner.SequenceEqual(currPartOwner))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "data-ravia-part-owner"u8, currPartOwner);
        }

        ReadOnlySpan<byte> prevPart = prevTree.GetSlice(prev.StylePartUtf8);
        ReadOnlySpan<byte> currPart = currTree.GetSlice(curr.StylePartUtf8);
        if (!prevPart.SequenceEqual(currPart))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "data-ravia-part"u8, currPart);
        }

        ReadOnlySpan<byte> prevVariant = prevTree.GetSlice(prev.StyleVariantUtf8);
        ReadOnlySpan<byte> currVariant = currTree.GetSlice(curr.StyleVariantUtf8);
        if (!prevVariant.SequenceEqual(currVariant))
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "data-ravia-variant"u8, currVariant);
        }

        if (prev.IsUnstyled != curr.IsUnstyled)
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "data-ravia-unstyled"u8, curr.IsUnstyled ? "1"u8 : ReadOnlySpan<byte>.Empty);
        }

        ReadOnlySpan<byte> prevScopes = prevTree.GetSlice(prev.StyleScopesUtf8);
        ReadOnlySpan<byte> currScopes = currTree.GetSlice(curr.StyleScopesUtf8);
        if (!prevScopes.SequenceEqual(currScopes))
        {
            EmitScopeAttrsOnUpdate(curr.DomNodeId, parentDomId, in curr, prevScopes, currScopes);
        }

        TextDirection prevDir = NormalizeExplicitDirAttr(prev.TextDirection);
        TextDirection currDir = NormalizeExplicitDirAttr(curr.TextDirection);
        if (prevDir != currDir)
        {
            EmitAttrOrRemove(curr.DomNodeId, parentDomId, in curr, "dir"u8, GetTextDirectionAttrUtf8(currDir));
        }
    }

    private static TextDirection NormalizeExplicitDirAttr(TextDirection direction) =>
        direction is TextDirection.Ltr or TextDirection.Rtl ? direction : TextDirection.Inherit;

    private static ReadOnlySpan<byte> GetTextDirectionAttrUtf8(TextDirection direction) => direction switch
    {
        TextDirection.Ltr => "ltr"u8,
        TextDirection.Rtl => "rtl"u8,
        _ => ReadOnlySpan<byte>.Empty,
    };

    private void EmitScopeAttrsOnCreate(uint domNodeId, uint parentDomId, in WebNode curr, ReadOnlySpan<byte> scopes)
    {
        int slot = 0;
        int start = 0;
        while (start < scopes.Length && slot < StyleScopeChain.MaxDepth)
        {
            int rel = scopes.Slice(start).IndexOf((byte)0);
            ReadOnlySpan<byte> seg = rel < 0 ? scopes.Slice(start) : scopes.Slice(start, rel);
            if (!seg.IsEmpty)
            {
                EmitAttr(domNodeId, parentDomId, in curr, GetScopeAttrNameUtf8(slot), seg);
            }

            slot++;
            if (rel < 0)
            {
                break;
            }

            start += rel + 1;
        }
    }

    private void EmitScopeAttrsOnUpdate(
        uint domNodeId,
        uint parentDomId,
        in WebNode curr,
        ReadOnlySpan<byte> prevScopes,
        ReadOnlySpan<byte> currScopes)
    {
        int prevPos = 0;
        int currPos = 0;
        for (int slot = 0; slot < StyleScopeChain.MaxDepth; slot++)
        {
            ReadOnlySpan<byte> prevSeg = ReadNextNulSegment(prevScopes, ref prevPos);
            ReadOnlySpan<byte> currSeg = ReadNextNulSegment(currScopes, ref currPos);
            if (prevSeg.IsEmpty && currSeg.IsEmpty)
            {
                if (prevPos >= prevScopes.Length && currPos >= currScopes.Length)
                {
                    break;
                }

                continue;
            }

            if (!prevSeg.SequenceEqual(currSeg))
            {
                EmitAttrOrRemove(domNodeId, parentDomId, in curr, GetScopeAttrNameUtf8(slot), currSeg);
            }
        }
    }

    private static ReadOnlySpan<byte> ReadNextNulSegment(ReadOnlySpan<byte> packed, ref int pos)
    {
        if (pos >= packed.Length)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        int rel = packed.Slice(pos).IndexOf((byte)0);
        if (rel < 0)
        {
            ReadOnlySpan<byte> tail = packed.Slice(pos);
            pos = packed.Length;
            return tail;
        }

        ReadOnlySpan<byte> seg = packed.Slice(pos, rel);
        pos += rel + 1;
        return seg;
    }

    private static ReadOnlySpan<byte> GetScopeAttrNameUtf8(int slot) => slot switch
    {
        0 => "data-ravia-s0"u8,
        1 => "data-ravia-s1"u8,
        2 => "data-ravia-s2"u8,
        3 => "data-ravia-s3"u8,
        4 => "data-ravia-s4"u8,
        5 => "data-ravia-s5"u8,
        6 => "data-ravia-s6"u8,
        _ => "data-ravia-s7"u8,
    };
}
