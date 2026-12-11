namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Byte offset of flat <see cref="NodeLayoutExt"/> metadata within a half-arena (<c>1,695,232</c>, 64 B aligned).</summary>
    public const int NodeLayoutExtsSectionOffset = ExtraShadowsSectionOffset + ExtraShadowsSectionBytes;

    /// <summary>Reserved byte span of flat <see cref="NodeLayoutExt"/> metadata (<c>4096 × 12 B = 49,152 B</c>, 64 B aligned).</summary>
    public const int NodeLayoutExtsSectionBytes = MaxNodes * 12;

    private bool _defaultRtl;
    private bool _effectiveFrameRtl;
    private bool _committedDirectionRtl;
    private bool _hasCommittedDirection;
    private uint _baseDirectionEpoch = 1u;

    /// <summary>Persistent root default RTL setting for frames when no host override/localization dictates direction.</summary>
    public bool DefaultRtl => _defaultRtl;

    /// <summary>Effective root RTL flag active for the current frame (emitted as <see cref="FramePacketFlags.DefaultRtl"/>).</summary>
    public bool EffectiveFrameRtl => _effectiveFrameRtl;

    /// <summary>
    /// Monotonic non-zero epoch incremented strictly when the effective frame root direction flips
    /// between frames (<c>0</c> bumps across steady-state LTR or RTL frames).
    /// </summary>
    public uint DirectionEpoch =>
        _hasCommittedDirection && _effectiveFrameRtl != _committedDirectionRtl
            ? NextNonZeroEpoch(_baseDirectionEpoch)
            : _baseDirectionEpoch;

    /// <summary>Updates the persistent <see cref="DefaultRtl"/> direction for future frames (0 B GC).</summary>
    public void SetDefaultRtl(bool isRtl)
    {
        if (_defaultRtl == isRtl)
        {
            return;
        }

        _defaultRtl = isRtl;
        if (_generation == 0)
        {
            _effectiveFrameRtl = isRtl;
            _committedDirectionRtl = isRtl;
            _baseDirectionEpoch = NextNonZeroEpoch(_baseDirectionEpoch);
        }
    }

    /// <summary>
    /// Sets the active frame's effective root direction without clobbering persistent <see cref="DefaultRtl"/> (0 B GC).
    /// </summary>
    internal void SetActiveFrameRtl(bool isRtl) => _effectiveFrameRtl = isRtl;

    /// <summary>Commits the prior frame's final effective direction and seeds the new frame from <paramref name="initialEffectiveRtl"/>.</summary>
    internal void BeginFrameDirection(bool initialEffectiveRtl)
    {
        if (_generation != 0)
        {
            if (_hasCommittedDirection && _effectiveFrameRtl != _committedDirectionRtl)
            {
                _baseDirectionEpoch = NextNonZeroEpoch(_baseDirectionEpoch);
            }

            _committedDirectionRtl = _effectiveFrameRtl;
            _hasCommittedDirection = true;
        }

        _effectiveFrameRtl = initialEffectiveRtl;
    }

    /// <summary>Active half-arena <see cref="NodeLayoutExt"/> span parallel to <see cref="ActiveNodes"/>.</summary>
    public ReadOnlySpan<NodeLayoutExt> ActiveNodeLayoutExts
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<NodeLayoutExt>(GetActiveNodeLayoutExtsPointer(), (int)_nodeCount);
        }
    }

    /// <summary>Reads the <see cref="NodeLayoutExt"/> record for <paramref name="nodeIndex"/> (<c>O(1)</c>, 0 B GC).</summary>
    public bool TryGetNodeLayoutExt(uint nodeIndex, out NodeLayoutExt layoutExt)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            layoutExt = NodeLayoutExt.Default;
            return false;
        }

        layoutExt = GetActiveNodeLayoutExtsPointer()[nodeIndex];
        return !layoutExt.IsDefault;
    }

    /// <summary>
    /// Resolves <paramref name="nodeIndex"/>'s <see cref="NodeLayoutExt"/>, effective ambient RTL state
    /// (<c>O(1)</c> fast path for explicit <see cref="TextDirection.Ltr"/>/<see cref="TextDirection.Rtl"/>,
    /// zero-GC <c>O(depth)</c> ancestor walk for <see cref="TextDirection.Inherit"/>/<see cref="TextDirection.Auto"/>),
    /// and effective per-side logical border widths with <c>0 B</c> GC.
    /// </summary>
    public void ResolveNodeDirectionAndBorders(
        uint nodeIndex,
        out NodeLayoutExt layoutExt,
        out bool ambientRtl,
        out float borderTop,
        out float borderRight,
        out float borderBottom,
        out float borderLeft)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            layoutExt = NodeLayoutExt.Default;
            ambientRtl = _effectiveFrameRtl;
            borderTop = 0f;
            borderRight = 0f;
            borderBottom = 0f;
            borderLeft = 0f;
            return;
        }

        layoutExt = GetActiveNodeLayoutExtsPointer()[nodeIndex];
        TextDirection nodeDir = layoutExt.TextDirection;
        if (nodeDir == TextDirection.Ltr)
        {
            ambientRtl = false;
        }
        else if (nodeDir == TextDirection.Rtl)
        {
            ambientRtl = true;
        }
        else
        {
            ambientRtl = ResolveAncestorAmbientRtl(nodeIndex);
        }

        float uniform = GetActiveNodesPointer()[nodeIndex].Style.BorderWidth;
        layoutExt.ResolveBorderWidths(uniform, out borderTop, out borderRight, out borderBottom, out borderLeft);
    }

    private bool ResolveAncestorAmbientRtl(uint targetNodeIndex)
    {
        uint root = _rootNodeIndex;
        if (root == ElementNode.NoneIndex || root >= _nodeCount || root == targetNodeIndex)
        {
            return _effectiveFrameRtl;
        }

        ElementNode* nodes = GetActiveNodesPointer();
        NodeLayoutExt* layoutExts = GetActiveNodeLayoutExtsPointer();
        Span<uint> stackNextChild = stackalloc uint[FrameBuilder.MaxDepth + 4];
        Span<byte> stackChildRtl = stackalloc byte[FrameBuilder.MaxDepth + 4];

        bool rootChildAmbient = layoutExts[root].TextDirection switch
        {
            TextDirection.Ltr => false,
            TextDirection.Rtl => true,
            _ => _effectiveFrameRtl,
        };

        int sp = 0;
        uint first = nodes[root].FirstChildIndex;
        if (first != ElementNode.NoneIndex && first < _nodeCount)
        {
            stackNextChild[sp] = first;
            stackChildRtl[sp] = rootChildAmbient ? (byte)1 : (byte)0;
            sp++;
        }

        uint visited = 0;
        while (sp > 0 && visited < _nodeCount)
        {
            uint cur = stackNextChild[sp - 1];
            if (cur == ElementNode.NoneIndex || cur >= _nodeCount)
            {
                sp--;
                continue;
            }

            bool curAmbient = stackChildRtl[sp - 1] != 0;
            stackNextChild[sp - 1] = nodes[cur].NextSiblingIndex;
            visited++;

            if (cur == targetNodeIndex)
            {
                return curAmbient;
            }

            uint child = nodes[cur].FirstChildIndex;
            if (child != ElementNode.NoneIndex && child < _nodeCount && sp < stackNextChild.Length)
            {
                bool nextChildAmbient = layoutExts[cur].TextDirection switch
                {
                    TextDirection.Ltr => false,
                    TextDirection.Rtl => true,
                    _ => curAmbient,
                };
                stackNextChild[sp] = child;
                stackChildRtl[sp] = nextChildAmbient ? (byte)1 : (byte)0;
                sp++;
            }
        }

        return _effectiveFrameRtl;
    }

    internal NodeLayoutExt* GetActiveNodeLayoutExtsPointer() =>
        (NodeLayoutExt*)(GetActiveHalfBase() + NodeLayoutExtsSectionOffset);

    internal NodeLayoutExt* GetPreviousNodeLayoutExtsPointer() =>
        (NodeLayoutExt*)(GetPreviousHalfBase() + NodeLayoutExtsSectionOffset);

    private static uint NextNonZeroEpoch(uint current)
    {
        unchecked
        {
            uint next = current + 1u;
            return next == 0u ? 1u : next;
        }
    }
}
