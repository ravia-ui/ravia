using System.Runtime.CompilerServices;

namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    /// <summary>Number of <see cref="NodeExt"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint NodeExtCount => _state.NodeExtCount;

    /// <summary>Number of <see cref="RichTextSpan"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint RichTextSpanCount => _state.RichTextSpanCount;

    /// <summary>
    /// Computes the deterministic per-span stable key used to bind and dispatch <c>@foreach</c>
    /// captured-key <c>&lt;Span OnClick&gt;</c> lambdas inside a <c>&lt;RichText&gt;</c> node (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ComputeSpanStableKey(uint richTextStableKey, int spanIndex)
    {
        unchecked
        {
            uint hash = richTextStableKey != 0 ? richTextStableKey : 2166136261u;
            hash ^= (uint)(spanIndex + 1);
            hash *= 16777619u;
            hash ^= hash >> 13;
            hash *= 16777619u;
            return hash == 0 ? 1u : hash;
        }
    }

    /// <summary>Attaches a <see cref="NodeExt"/> record to an emitted node index in the active half-arena (0 B GC).</summary>
    public bool TryAttachNodeExt(uint nodeIndex, in NodeExt ext) =>
        _state.TryAttachNodeExt(nodeIndex, in ext);

    /// <summary>Emits a UTF-8 text leaf node with extended <see cref="NodeExt"/> typography metadata (0 B GC).</summary>
    public uint Text(
        in Style style,
        in NodeExt ext,
        scoped ReadOnlySpan<byte> utf8Text,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.TextWithExt(in style, in ext, utf8Text, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Emits a zero-GC interpolated UTF-8 text leaf node with extended <see cref="NodeExt"/> typography metadata.</summary>
    public uint Text(
        in Style style,
        in NodeExt ext,
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.TextWithExt(in style, in ext, handler, componentId, stableKey, interaction, eventSlotId);

    /// <summary>
    /// Begins building an inline attributed <c>&lt;RichText&gt;</c> leaf node. Pair with one or more
    /// <see cref="AddRichTextSpan(ReadOnlySpan{byte}, in RichTextSpan)"/> calls and terminate with
    /// <see cref="EndRichText"/> (0 B GC).
    /// </summary>
    public void BeginRichText(
        in Style style,
        in NodeExt ext = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.BeginRichText(in style, in ext, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Appends a UTF-8 span to the active <c>&lt;RichText&gt;</c> block inheriting all parent styles (<see cref="RichTextSpan.Inherit"/>, 0 B GC).</summary>
    public int AddRichTextSpan(scoped ReadOnlySpan<byte> utf8Text)
    {
        RichTextSpan inherit = RichTextSpan.Inherit;
        return _state.AddRichTextSpan(utf8Text, in inherit);
    }

    /// <summary>Appends a UTF-8 span to the active <c>&lt;RichText&gt;</c> block with explicit <paramref name="spanStyle"/> overrides (0 B GC).</summary>
    public int AddRichTextSpan(
        scoped ReadOnlySpan<byte> utf8Text,
        in RichTextSpan spanStyle) =>
        _state.AddRichTextSpan(utf8Text, in spanStyle);

    /// <summary>Appends an interpolated UTF-8 span to the active <c>&lt;RichText&gt;</c> block inheriting all parent styles (<see cref="RichTextSpan.Inherit"/>, 0 B GC).</summary>
    public int AddRichTextSpan(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler)
    {
        RichTextSpan inherit = RichTextSpan.Inherit;
        return _state.AddRichTextSpan(handler, in inherit);
    }

    /// <summary>Appends an interpolated UTF-8 span to the active <c>&lt;RichText&gt;</c> block with explicit <paramref name="spanStyle"/> overrides (0 B GC).</summary>
    public int AddRichTextSpan(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        in RichTextSpan spanStyle) =>
        _state.AddRichTextSpan(handler, in spanStyle);

    /// <summary>
    /// Appends a clickable UTF-8 span with a captured-key <c>@foreach</c> callback argument bound via
    /// <see cref="ComputeSpanStableKey"/> (0 B steady-state GC, zero boxing).
    /// </summary>
    public int AddRichTextSpan<TArg>(
        scoped ReadOnlySpan<byte> utf8Text,
        in RichTextSpan spanStyle,
        TArg arg,
        KeyedEventThunk<TArg> thunk)
    {
        int spanIndex = _state.AddRichTextSpan(utf8Text, in spanStyle);
        if (spanIndex >= 0 && spanStyle.LinkId != 0 && _state.ActiveRichTextComponentId != 0)
        {
            uint spanKey = ComputeSpanStableKey(_state.ActiveRichTextStableKey, spanIndex);
            _state.BindKeyedEvent(
                new ComponentId(_state.ActiveRichTextComponentId),
                spanKey,
                spanStyle.LinkId,
                UiEventKind.Click,
                arg,
                thunk);
        }

        return spanIndex;
    }

    /// <summary>
    /// Appends a clickable interpolated UTF-8 span with a captured-key <c>@foreach</c> callback argument
    /// bound via <see cref="ComputeSpanStableKey"/> (0 B steady-state GC, zero boxing).
    /// </summary>
    public int AddRichTextSpan<TArg>(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        in RichTextSpan spanStyle,
        TArg arg,
        KeyedEventThunk<TArg> thunk)
    {
        int spanIndex = _state.AddRichTextSpan(handler, in spanStyle);
        if (spanIndex >= 0 && spanStyle.LinkId != 0 && _state.ActiveRichTextComponentId != 0)
        {
            uint spanKey = ComputeSpanStableKey(_state.ActiveRichTextStableKey, spanIndex);
            _state.BindKeyedEvent(
                new ComponentId(_state.ActiveRichTextComponentId),
                spanKey,
                spanStyle.LinkId,
                UiEventKind.Click,
                arg,
                thunk);
        }

        return spanIndex;
    }

    /// <summary>Finalizes the active <c>&lt;RichText&gt;</c> block and emits its <see cref="ElementKind.RichText"/> node.</summary>
    public uint EndRichText() => _state.EndRichText();

    /// <summary>
    /// Attaches a behind-text multi-line selection highlight to a <c>&lt;Text&gt;</c> or <c>&lt;RichText&gt;</c>
    /// node emitted in the current frame (0 B GC).
    /// </summary>
    public bool AddSelectionHighlight(uint targetNodeIndex, int startByte, int endByte, ColorToken color) =>
        _state.AddSelectionHighlight(targetNodeIndex, startByte, endByte, color);

    /// <summary>
    /// Opens a non-<c>Focusable</c> read-only <c>&lt;SelectionArea&gt;</c> container enabling multi-node
    /// text selection, drag highlights behind glyphs, and <c>Cmd/Ctrl+A</c> / <c>Cmd/Ctrl+C</c> copy (0 B GC).
    /// </summary>
    public uint BeginSelectionArea(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        ColorToken highlightColor = default) =>
        _state.BeginSelectionArea(in style, componentId, stableKey, highlightColor);

    /// <summary>Closes the active <c>&lt;SelectionArea&gt;</c> container.</summary>
    public void EndSelectionArea() => _state.EndSelectionArea();

    /// <summary>Marks <paramref name="nodeIndex"/> and all of its descendants as non-selectable (<c>Selectable="false"</c>).</summary>
    public void PushSelectionOptOut(uint nodeIndex, uint componentId = 0) =>
        _state.RecordSelectionOptOut(nodeIndex, componentId);

    /// <summary>Opens a <c>&lt;SelectionOptOut&gt;</c> container whose subtree is skipped during selection and copy (0 B GC).</summary>
    public uint BeginSelectionOptOut(in Style style, uint componentId = 0, uint stableKey = 0) =>
        _state.BeginSelectionOptOut(in style, componentId, stableKey);

    /// <summary>Closes the active <c>&lt;SelectionOptOut&gt;</c> container.</summary>
    public void EndSelectionOptOut() => _state.EndSelectionOptOut();

    /// <summary>
    /// Emits a multi-line wrapped <c>&lt;TextArea&gt;</c> synchronized directly from UTF-8 bytes
    /// with 0 B steady-state GC allocation.
    /// </summary>
    public uint TextAreaUtf8(
        in Style style,
        scoped ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        scoped ReadOnlySpan<byte> placeholderUtf8 = default,
        int rows = 4,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0) =>
        _state.TextAreaUtf8(
            in style,
            syncUtf8,
            applySyncUtf8,
            placeholderUtf8,
            rows,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey);
}
