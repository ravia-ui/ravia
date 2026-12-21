using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only, exclusively guarded 2D vector drawing scope opened via
/// <see cref="FrameBuilder.Canvas(in Style, InteractionMode, uint)"/> (0 B steady-state GC).
/// </summary>
/// <remarks>
/// Hold in a mutable local variable and dispose in <c>finally</c> (avoid <c>readonly</c> or
/// <c>using</c> copies that prevent mutable cursor updates). While open, competing mutations on
/// the owning <see cref="FrameBuilder"/> or stale copied handles throw
/// <see cref="InvalidOperationException"/> before mutating arena cursors.
/// </remarks>
public unsafe ref partial struct CanvasScope
{
    private ref FrameBuilderState _state;
    private readonly FrameArena? _arena;
    private CanvasDrawContext _ctx;
    private readonly uint _generation;
    private readonly uint _scopeSeq;
    private uint _revision;
    private readonly uint _nodeIndex;
    private readonly float _width;
    private readonly float _height;
    private readonly bool _isOpen;
    private readonly bool _closeContainerOnDispose;
    private bool _active;

    internal CanvasScope(
        ref FrameBuilderState state,
        FrameArena? arena,
        CanvasDrawContext ctx,
        uint generation,
        uint scopeSeq,
        uint revision,
        uint nodeIndex,
        float width,
        float height,
        bool isOpen,
        bool closeContainerOnDispose)
    {
        _state = ref state;
        _arena = arena;
        _ctx = ctx;
        _generation = generation;
        _scopeSeq = scopeSeq;
        _revision = revision;
        _nodeIndex = nodeIndex;
        _width = width;
        _height = height;
        _isOpen = isOpen;
        _closeContainerOnDispose = closeContainerOnDispose;
        _active = true;
    }

    /// <summary>Settled logical width of the canvas node in points (<c>0</c> if not yet settled or failed open).</summary>
    public readonly float Width => _isOpen ? _width : 0f;

    /// <summary>Settled logical height of the canvas node in points (<c>0</c> if not yet settled or failed open).</summary>
    public readonly float Height => _isOpen ? _height : 0f;

    /// <summary>Emitted <see cref="ElementNode"/> index, or <see cref="ElementNode.NoneIndex"/> when the open failed due to truncation.</summary>
    public readonly uint NodeIndex => _isOpen ? _nodeIndex : ElementNode.NoneIndex;

    /// <summary>
    /// True when the canvas container opened successfully (distinguishing an empty successful canvas
    /// from a failed open at node or nesting depth capacity).
    /// </summary>
    public readonly bool IsOpen => _isOpen;

    /// <summary>True when opening this canvas failed or any drawing operation exceeded <see cref="FrameArena"/> capacity.</summary>
    public readonly bool Truncated => !_isOpen || _ctx.Truncated;

    /// <summary>Number of 2D draw commands emitted so far inside this scope.</summary>
    public readonly uint EmittedCommandCount => _isOpen ? _ctx.EmittedCommandCount : 0u;

    /// <summary>
    /// Remaining live <see cref="FrameArena"/> drawing capacity for commands, points, gradients, and UTF-8 bytes
    /// (returns <c>default</c> all-zero budget when inactive, stale/copied, or failed open).
    /// </summary>
    public readonly CanvasBudget RemainingBudget =>
        _active && _isOpen && _state.IsCanvasScopeCurrent(_arena, _generation, _scopeSeq, _revision)
            ? _ctx.RemainingBudget
            : default;

    /// <summary>Fills an axis-aligned rectangle (optionally rounded with uniform <paramref name="radius"/>).</summary>
    public void FillRect(
        float x,
        float y,
        float width,
        float height,
        ColorToken fill,
        float radius = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillRect(x, y, width, height, fill, radius, blendMode);
    }

    /// <summary>Draws UTF-8 text inside this canvas using the native BiDi / OS-fallback glyph atlas (0 B GC).</summary>
    public void DrawText(
        float x,
        float y,
        float maxWidth,
        float fontSizePx,
        ColorToken color,
        scoped ReadOnlySpan<byte> text,
        ushort fontFamilyId = 0,
        ushort fontWeight = 400,
        bool italic = false,
        TextAlign align = TextAlign.Start,
        bool rtl = false,
        float lineHeightMultiplier = 1.25f,
        float letterSpacingPx = 0f,
        float opacity = 1f,
        bool ignoreOsTextScale = false,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawText(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            text,
            fontFamilyId,
            fontWeight,
            italic,
            align,
            rtl,
            lineHeightMultiplier,
            letterSpacingPx,
            opacity,
            ignoreOsTextScale,
            blendMode);
    }

    /// <summary>Draws zero-GC interpolated UTF-8 text inside this canvas using the native BiDi / OS-fallback glyph atlas.</summary>
    public void DrawText(
        float x,
        float y,
        float maxWidth,
        float fontSizePx,
        ColorToken color,
        [InterpolatedStringHandlerArgument("")] scoped CanvasUtf8InterpolatedStringHandler text,
        ushort fontFamilyId = 0,
        ushort fontWeight = 400,
        bool italic = false,
        TextAlign align = TextAlign.Start,
        bool rtl = false,
        float lineHeightMultiplier = 1.25f,
        float letterSpacingPx = 0f,
        float opacity = 1f,
        bool ignoreOsTextScale = false,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!ReferenceEquals(text.Arena, _arena) ||
            text.Generation != _generation ||
            text.ExpectedScopeSeq != _scopeSeq ||
            text.ExpectedScopeRevision != _revision ||
            (_isOpen && (_arena is null || text.ExpectedHandlerSeq == 0u || _arena.ActiveCanvasTextHandlerSeq != text.ExpectedHandlerSeq)))
        {
            throw new InvalidOperationException(
                "CanvasUtf8InterpolatedStringHandler is stale, superseded, or does not match the active CanvasScope.");
        }

        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawText(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            text,
            fontFamilyId,
            fontWeight,
            italic,
            align,
            rtl,
            lineHeightMultiplier,
            letterSpacingPx,
            opacity,
            ignoreOsTextScale,
            blendMode);
    }

    /// <summary>
    /// Commits emitted commands (when <see cref="IsOpen"/> is <c>true</c>), releases exclusive builder ownership,
    /// and balances the canvas container close exactly once.
    /// </summary>
    /// <remarks>
    /// Safe to call on a default-initialized value and idempotent when called twice on the same live variable.
    /// Calling <see cref="Dispose"/> on a copied or stale handle throws <see cref="InvalidOperationException"/>
    /// without double-committing or corrupting a later scope.
    /// </remarks>
    public void Dispose()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        _state.EndCanvasScopeState(_arena, _generation, _scopeSeq, _revision, _nodeIndex, _ctx, commit: _isOpen, closeContainer: _closeContainerOnDispose);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureLiveAndAdvanceRevision()
    {
        if (!_active)
        {
            throw new InvalidOperationException("CanvasScope is closed or default-initialized.");
        }

        _revision = _state.ValidateAndAdvanceCanvasScope(_arena, _generation, _scopeSeq, _revision);
    }

    internal readonly void ValidateActiveForInterpolatedText(
        out FrameArena? arena,
        out byte* utf8Base,
        out uint generation,
        out uint currentUtf8ByteCount,
        out uint scopeSeq,
        out uint scopeRevision,
        out uint handlerSeq,
        out bool canAcceptText)
    {
        if (!_active)
        {
            throw new InvalidOperationException("CanvasScope is closed or default-initialized.");
        }

        _state.ValidateCanvasScopeToken(_arena, _generation, _scopeSeq, _revision);
        arena = _arena;
        generation = _generation;
        scopeSeq = _scopeSeq;
        scopeRevision = _revision;
        if (!_isOpen)
        {
            utf8Base = null;
            currentUtf8ByteCount = 0u;
            handlerSeq = 0u;
            canAcceptText = false;
            return;
        }

        utf8Base = _ctx.Utf8BasePointer;
        currentUtf8ByteCount = _ctx.CurrentUtf8ByteCount;
        handlerSeq = _arena is not null ? _arena.AcquireCanvasTextHandlerSeq() : 0u;
        canAcceptText = _ctx.CanAcceptText;
    }
}

public unsafe ref partial struct FrameBuilder
{
    /// <summary>
    /// Opens an exclusively guarded <see cref="ElementKind.Canvas"/> scope owned by the current
    /// <see cref="OwnerId"/> and resolved local <paramref name="key"/> (0 B steady-state GC).
    /// </summary>
    /// <param name="style">Flexbox and visual style for the canvas container.</param>
    /// <param name="mode">Input routing preset (<see cref="InteractionMode.None"/>, <see cref="InteractionMode.Click"/>, or <see cref="InteractionMode.Drag"/>).</param>
    /// <param name="key">Non-zero component-local key (defaults to <c>1</c>; pass distinct keys for multiple canvases under one owner).</param>
    /// <returns>Stack-only <see cref="CanvasScope"/> that must be disposed in a <c>finally</c> block.</returns>
    [UnscopedRef]
    public CanvasScope Canvas(
        in Style style,
        InteractionMode mode = InteractionMode.None,
        uint key = 1u)
    {
        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);

        InteractionFlags flags;
        ushort slotId;
        switch (mode)
        {
            case InteractionMode.None:
                flags = InteractionFlags.None;
                slotId = ElementNode.NoEventSlot;
                break;
            case InteractionMode.Click:
                flags = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable;
                slotId = ElementNode.SimpleEventSlot;
                break;
            case InteractionMode.Drag:
                flags = InteractionFlags.PointerCapture |
                        InteractionFlags.PointerMove |
                        InteractionFlags.Focusable |
                        InteractionFlags.KeyInput |
                        InteractionFlags.Hoverable;
                slotId = ElementNode.SimpleEventSlot;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported InteractionMode value.");
        }

        if (!_state.HasFreeNodeExtSlot)
        {
            _state.MarkTruncated();
            _state.AcquireCanvasScopeToken(out uint failedSeq, out uint failedRev);
            return new CanvasScope(
                ref _state,
                _state.Arena,
                default,
                _state.Generation,
                failedSeq,
                failedRev,
                ElementNode.NoneIndex,
                0f,
                0f,
                isOpen: false,
                closeContainerOnDispose: false);
        }

        CanvasDrawContext ctx = _state.BeginCanvasCore(
            in style,
            out uint nodeIndex,
            out float settledWidth,
            out float settledHeight,
            owner.Value,
            effectiveKey,
            flags,
            slotId);

        bool isOpen = nodeIndex != ElementNode.NoneIndex;
        _state.AcquireCanvasScopeToken(out uint scopeSeq, out uint revision);
        return new CanvasScope(
            ref _state,
            _state.Arena,
            isOpen ? ctx.WithScopeOwner(scopeSeq) : default,
            _state.Generation,
            scopeSeq,
            revision,
            nodeIndex,
            isOpen ? settledWidth : 0f,
            isOpen ? settledHeight : 0f,
            isOpen,
            closeContainerOnDispose: true);
    }
}
