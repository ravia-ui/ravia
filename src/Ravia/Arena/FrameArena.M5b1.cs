using System.Runtime.CompilerServices;

namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Maximum number of <see cref="CanvasCommand"/> entries per half-arena (<c>2048 × 64 B = 131,072 B</c>).</summary>
    public const int MaxCanvasCommands = 2048;

    /// <summary>Maximum number of <see cref="CanvasPoint"/> entries per half-arena (<c>8192 × 8 B = 65,536 B</c>).</summary>
    public const int MaxCanvasPoints = 8192;

    /// <summary>Maximum nested clip depth permitted inside a single <c>&lt;Canvas&gt;</c> command slice.</summary>
    public const int MaxCanvasClipDepth = 16;

    /// <summary>Maximum nested affine transform depth permitted inside a single <c>&lt;Canvas&gt;</c> command slice.</summary>
    public const int MaxCanvasTransformDepth = 16;

    /// <summary>Byte offset of <see cref="CanvasCommand"/> storage within a half-arena (<c>1,461,760</c>, 64-byte aligned).</summary>
    public const int CanvasCommandsSectionOffset = GradientsSectionOffset + GradientsSectionBytes;

    /// <summary>Reserved byte span of <see cref="CanvasCommand"/> storage (<c>2048 × 64 B = 131,072 B</c>, 64-byte aligned).</summary>
    public const int CanvasCommandsSectionBytes = MaxCanvasCommands * 64;

    /// <summary>Byte offset of <see cref="CanvasPoint"/> storage within a half-arena (<c>1,592,832</c>, 64-byte aligned).</summary>
    public const int CanvasPointsSectionOffset = CanvasCommandsSectionOffset + CanvasCommandsSectionBytes;

    /// <summary>Reserved byte span of <see cref="CanvasPoint"/> storage (<c>8192 × 8 B = 65,536 B</c>, 64-byte aligned).</summary>
    public const int CanvasPointsSectionBytes = MaxCanvasPoints * 8;

    private uint _canvasCommandCount;
    private uint _canvasPointCount;
    private uint _previousCanvasCommandCount;
    private uint _previousCanvasPointCount;
    private uint _canvasScopeNextSeq;
    private uint _activeCanvasScopeSeq;
    private uint _activeCanvasScopeRevision;
    private uint _canvasTextHandlerNextSeq;
    private uint _activeCanvasTextHandlerSeq;

    /// <summary>Number of populated <see cref="CanvasCommand"/> entries in the active frame.</summary>
    public uint CanvasCommandCount => _canvasCommandCount;

    /// <summary>Number of populated <see cref="CanvasPoint"/> entries in the active frame.</summary>
    public uint CanvasPointCount => _canvasPointCount;

    /// <summary>Number of <see cref="CanvasCommand"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousCanvasCommandCount => _previousCanvasCommandCount;

    /// <summary>Number of <see cref="CanvasPoint"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousCanvasPointCount => _previousCanvasPointCount;

    /// <summary>Read-only span over active <see cref="CanvasCommand"/> entries.</summary>
    public ReadOnlySpan<CanvasCommand> ActiveCanvasCommands
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<CanvasCommand>(GetActiveCanvasCommandsPointer(), (int)_canvasCommandCount);
        }
    }

    /// <summary>Read-only span over active <see cref="CanvasPoint"/> entries.</summary>
    public ReadOnlySpan<CanvasPoint> ActiveCanvasPoints
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<CanvasPoint>(GetActiveCanvasPointsPointer(), (int)_canvasPointCount);
        }
    }

    /// <summary>Returns the optional explicit <see cref="CursorStyle"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CursorStyle GetNodeCursorStyle(uint nodeIndex) =>
        TryGetNodeExt(nodeIndex, out NodeExt ext) ? ext.CursorStyle : CursorStyle.Auto;

    internal CanvasCommand* GetActiveCanvasCommandsPointer() => (CanvasCommand*)(GetActiveHalfBase() + CanvasCommandsSectionOffset);
    internal CanvasCommand* GetPreviousCanvasCommandsPointer() => (CanvasCommand*)(GetPreviousHalfBase() + CanvasCommandsSectionOffset);
    internal CanvasPoint* GetActiveCanvasPointsPointer() => (CanvasPoint*)(GetActiveHalfBase() + CanvasPointsSectionOffset);
    internal CanvasPoint* GetPreviousCanvasPointsPointer() => (CanvasPoint*)(GetPreviousHalfBase() + CanvasPointsSectionOffset);

    internal void SyncM5b1Counts(uint canvasCommandCount, uint canvasPointCount)
    {
        _canvasCommandCount = canvasCommandCount;
        _canvasPointCount = canvasPointCount;
    }

    internal uint ActiveCanvasScopeSeq => _activeCanvasScopeSeq;
    internal uint ActiveCanvasScopeRevision => _activeCanvasScopeRevision;
    internal uint ActiveCanvasTextHandlerSeq => _activeCanvasTextHandlerSeq;

    internal uint NextCanvasScopeSeq()
    {
        uint nextSeq = unchecked(_canvasScopeNextSeq + 1u);
        if (nextSeq == 0u)
        {
            nextSeq = 1u;
        }

        _canvasScopeNextSeq = nextSeq;
        return nextSeq;
    }

    internal uint AcquireCanvasTextHandlerSeq()
    {
        uint nextSeq = unchecked(_canvasTextHandlerNextSeq + 1u);
        if (nextSeq == 0u)
        {
            nextSeq = 1u;
        }

        _canvasTextHandlerNextSeq = nextSeq;
        _activeCanvasTextHandlerSeq = nextSeq;
        return nextSeq;
    }

    internal void SyncCanvasScopeToken(uint scopeSeq, uint revision)
    {
        _activeCanvasScopeSeq = scopeSeq;
        _activeCanvasScopeRevision = revision;
        _activeCanvasTextHandlerSeq = 0u;
    }

    internal void ResetCanvasScopeTokens()
    {
        _canvasScopeNextSeq = 0u;
        _activeCanvasScopeSeq = 0u;
        _activeCanvasScopeRevision = 0u;
        _canvasTextHandlerNextSeq = 0u;
        _activeCanvasTextHandlerSeq = 0u;
    }

    internal bool IsCanvasScopeCurrent(uint generation, uint scopeSeq, uint revision) =>
        IsBuilderActive(generation) &&
        scopeSeq != 0u &&
        _activeCanvasScopeSeq == scopeSeq &&
        _activeCanvasScopeRevision == revision;
}
