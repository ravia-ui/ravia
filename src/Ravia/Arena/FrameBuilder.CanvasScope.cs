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
    private readonly InteractionState _stateSnapshot;
    private readonly uint _stableKey;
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
        InteractionState stateSnapshot,
        uint stableKey,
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
        _stateSnapshot = stateSnapshot;
        _stableKey = stableKey;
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
    /// Live interaction snapshot captured when this canvas scope opened (<c>default</c> when
    /// <see cref="InteractionMode.None"/>, interaction-suppressed, or failed open).
    /// </summary>
    public readonly InteractionState State => _isOpen ? _stateSnapshot : default;

    /// <summary>
    /// Resolved non-zero stable key emitted on this canvas node (incorporating any enclosing
    /// <see cref="RenderFragment"/> key scope), or <c>0</c> when failed open or default-initialized.
    /// </summary>
    public readonly uint StableKey => _isOpen ? _stableKey : 0u;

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
    public void FillRect(float x, float y, float width, float height, ColorToken fill, float radius = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.FillRect(x, y, width, height, fill, radius, blendMode);
    }

    /// <summary>Strokes an axis-aligned rectangle outline (optionally rounded with uniform <paramref name="radius"/>).</summary>
    public void StrokeRect(float x, float y, float width, float height, ColorToken stroke, float strokeWidth, float radius = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.StrokeRect(x, y, width, height, stroke, strokeWidth, radius, blendMode);
    }

    /// <summary>Draws a sharp rectangle with optional <paramref name="fill"/> and/or <paramref name="stroke"/>.</summary>
    public void DrawRect(float x, float y, float width, float height, ColorToken fill = default, ColorToken stroke = default, float strokeWidth = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawRect(x, y, width, height, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws a rounded rectangle with uniform <paramref name="radius"/> and optional fill and/or stroke.</summary>
    public void DrawRoundedRect(float x, float y, float width, float height, float radius, ColorToken fill = default, ColorToken stroke = default, float strokeWidth = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawRoundedRect(x, y, width, height, radius, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws an asymmetric rounded rectangle with optional fill and/or stroke in a single GPU command.</summary>
    public void DrawRoundedRect(float x, float y, float width, float height, Corners radii, ColorToken fill = default, ColorToken stroke = default, float strokeWidth = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawRoundedRect(x, y, width, height, radii, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws an axis-aligned oval/ellipse inscribed in (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/>, <paramref name="height"/>).</summary>
    public void DrawOval(float x, float y, float width, float height, ColorToken fill = default, ColorToken stroke = default, float strokeWidth = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawOval(x, y, width, height, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws a circle centered at (<paramref name="cx"/>, <paramref name="cy"/>) with optional fill and border stroke.</summary>
    public void DrawCircle(float cx, float cy, float radius, ColorToken fill = default, ColorToken stroke = default, float strokeWidth = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawCircle(cx, cy, radius, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws a solid line segment from (<paramref name="x0"/>, <paramref name="y0"/>) to (<paramref name="x1"/>, <paramref name="y1"/>).</summary>
    public void DrawLine(float x0, float y0, float x1, float y1, float strokeWidth, ColorToken color, bool roundCaps = true)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawLine(x0, y0, x1, y1, strokeWidth, color, roundCaps);
    }

    /// <summary>Draws a dashed line segment with optional contrast halo (<paramref name="haloColor"/>).</summary>
    public void DrawDashedLine(float x0, float y0, float x1, float y1, float strokeWidth, float dashLength, float gapLength, float phase, ColorToken color, bool roundCaps = false, ColorToken haloColor = default, float haloWidth = 0f)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawDashedLine(x0, y0, x1, y1, strokeWidth, dashLength, gapLength, phase, color, roundCaps, haloColor, haloWidth);
    }

    /// <summary>Draws a dashed rounded-rectangle outline with optional contrast halo (<paramref name="haloColor"/>).</summary>
    public void DrawDashedRect(float x, float y, float width, float height, float radius, float strokeWidth, float dashLength, float gapLength, float phase, ColorToken color, ColorToken haloColor = default)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawDashedRect(x, y, width, height, radius, strokeWidth, dashLength, gapLength, phase, color, haloColor);
    }

    /// <summary>Draws a stroked polyline atomically with round or butt caps/joins (optionally closed or dashed).</summary>
    public void DrawPolyline(scoped ReadOnlySpan<CanvasPoint> points, float strokeWidth, ColorToken color, bool roundCapsAndJoins = true, bool closed = false, float dashLength = 0f, float gapLength = 0f, float phase = 0f)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawPolyline(points, strokeWidth, color, roundCapsAndJoins, closed, dashLength, gapLength, phase);
    }

    /// <summary>
    /// Blits a normalized sub-rectangle (<paramref name="srcX"/>, <paramref name="srcY"/>, <paramref name="srcWidth"/>, <paramref name="srcHeight"/>)
    /// of a resident <see cref="ImageHandle"/> into destination bounds with optional corner rounding and opacity.
    /// </summary>
    public void DrawImageRect(ImageHandle handle, float dstX, float dstY, float dstWidth, float dstHeight, float srcX = 0f, float srcY = 0f, float srcWidth = 1f, float srcHeight = 1f, float cornerRadius = 0f, float opacity = 1f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.DrawImageRect(handle, dstX, dstY, dstWidth, dstHeight, srcX, srcY, srcWidth, srcHeight, cornerRadius, opacity, blendMode);
    }

    /// <summary>Pushes a local axis-aligned clip rectangle onto the canvas clip stack.</summary>
    public void PushClipRect(float x, float y, float width, float height)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.PushClipRect(x, y, width, height);
    }

    /// <summary>Pushes a local rounded clip rectangle with uniform <paramref name="radius"/> onto the canvas clip stack.</summary>
    public void PushClipRoundedRect(float x, float y, float width, float height, float radius)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.PushClipRoundedRect(x, y, width, height, radius);
    }

    /// <summary>Pushes a local asymmetric rounded clip rectangle onto the canvas clip stack.</summary>
    public void PushClipRoundedRect(float x, float y, float width, float height, Corners radii)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.PushClipRoundedRect(x, y, width, height, radii);
    }

    /// <summary>Pops the innermost clip rectangle or rounded clip from the canvas clip stack.</summary>
    public void PopClip()
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen) return;
        _ctx.PopClip();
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
        scoped in Style style,
        InteractionMode mode = InteractionMode.None,
        uint key = 1u)
    {
        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);
        InteractionFlags flags = InteractionPresets.FromMode(mode);
        ushort slotId = mode == InteractionMode.None
            ? ElementNode.NoEventSlot
            : ElementNode.SimpleEventSlot;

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
                default,
                0u,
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
        InteractionState interactionState = !isOpen || mode == InteractionMode.None || _state.IsInteractionSuppressed
            ? default
            : new InteractionState(
                isHovered: _state.IsHovered(owner.Value, effectiveKey),
                isPressed: _state.IsPressed(owner.Value, effectiveKey),
                isFocused: _state.IsFocused(owner.Value, effectiveKey),
                showFocusRing: _state.ShouldShowFocusRing(owner.Value, effectiveKey));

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
            interactionState,
            isOpen ? effectiveKey : 0u,
            isOpen,
            closeContainerOnDispose: true);
    }
}
