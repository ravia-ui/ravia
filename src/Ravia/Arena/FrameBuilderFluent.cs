using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC fluent view over a <see cref="FrameBuilder"/> bound to an optional
/// <see cref="ComponentId"/>, enabling chained declarative calls without repeating
/// <c>b.</c> or <c>selfId.Value</c> on every element.
/// </summary>
public readonly ref struct FluentFrameBuilder
{
    private readonly ref FrameBuilderState _state;
    private readonly uint _componentId;

    internal FluentFrameBuilder(ref FrameBuilderState state, uint componentId)
    {
        _state = ref state;
        _componentId = componentId;
    }

    /// <summary>True when this fluent view was default-initialized and has no backing <see cref="FrameBuilder"/>.</summary>
    internal bool IsNull => Unsafe.IsNullRef(ref Unsafe.AsRef(in _state));

    /// <summary>Underlying <see cref="FrameBuilderState"/> reference for <see cref="ArenaInterpolatedStringHandler"/>.</summary>
    internal ref FrameBuilderState State => ref RequireState();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref FrameBuilderState RequireState()
    {
        if (Unsafe.IsNullRef(ref Unsafe.AsRef(in _state)))
        {
            throw new InvalidOperationException("FluentFrameBuilder was not initialized from a valid FrameBuilder.");
        }

        return ref _state;
    }

    /// <summary>Opens a horizontal row container.</summary>
    public FluentFrameBuilder OpenRow(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().OpenRow(in style, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Opens a vertical column container.</summary>
    public FluentFrameBuilder OpenCol(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().OpenCol(in style, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Opens a vertical column container (alias for <see cref="OpenCol"/>).</summary>
    public FluentFrameBuilder OpenColumn(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().OpenCol(in style, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Opens a generic box container preserving <paramref name="style"/>'s Flexbox direction.</summary>
    public FluentFrameBuilder OpenBox(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().OpenBox(in style, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Opens an interactive button container.</summary>
    public FluentFrameBuilder OpenButton(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true)
    {
        RequireState().OpenButton(in style, _componentId, stableKey, interaction, eventSlotId, applyDefaultFocusRing);
        return this;
    }

    /// <summary>Closes the most recently opened container.</summary>
    public FluentFrameBuilder Close()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Closes the most recently opened box container.</summary>
    public FluentFrameBuilder CloseBox()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Closes the most recently opened row container.</summary>
    public FluentFrameBuilder CloseRow()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Closes the most recently opened column container.</summary>
    public FluentFrameBuilder CloseCol()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Closes the most recently opened column container (alias for <see cref="CloseCol"/>).</summary>
    public FluentFrameBuilder CloseColumn()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Closes the most recently opened button container.</summary>
    public FluentFrameBuilder CloseButton()
    {
        RequireState().CloseContainer();
        return this;
    }

    /// <summary>Emits a leaf box node.</summary>
    public FluentFrameBuilder Box(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().Box(in style, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Emits a UTF-8 text leaf node from a pre-encoded byte span.</summary>
    public FluentFrameBuilder Text(
        in Style style,
        ReadOnlySpan<byte> utf8Text,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().Text(in style, utf8Text, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Emits a UTF-8 text leaf node formatted zero-GC via <see cref="ArenaInterpolatedStringHandler"/>.</summary>
    public FluentFrameBuilder Text(
        in Style style,
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        RequireState().Text(in style, handler, _componentId, stableKey, interaction, eventSlotId);
        return this;
    }

    /// <summary>Opens a <c>using</c>-scoped generic box container that automatically closes on dispose.</summary>
    public FrameContainerScope ScopeBox(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenBox(in style, _componentId, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref state);
    }

    /// <summary>Opens a <c>using</c>-scoped horizontal row container that automatically closes on dispose.</summary>
    public FrameContainerScope ScopeRow(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenRow(in style, _componentId, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref state);
    }

    /// <summary>Opens a <c>using</c>-scoped vertical column container that automatically closes on dispose.</summary>
    public FrameContainerScope ScopeCol(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenCol(in style, _componentId, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref state);
    }

    /// <summary>Opens a <c>using</c>-scoped vertical column container (alias for <see cref="ScopeCol"/>).</summary>
    public FrameContainerScope ScopeColumn(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenCol(in style, _componentId, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref state);
    }

    /// <summary>Opens a <c>using</c>-scoped button container that automatically closes on dispose.</summary>
    public FrameContainerScope ScopeButton(
        in Style style,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenButton(in style, _componentId, stableKey, interaction, eventSlotId, applyDefaultFocusRing);
        return new FrameContainerScope(ref state);
    }

    /// <summary>Opens a <c>using</c>-scoped <c>&lt;GpuViewport&gt;</c> container that automatically closes on dispose.</summary>
    public FrameContainerScope ScopeGpuViewport(
        in Style style,
        IGpuViewport? viewport,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null)
    {
        ref FrameBuilderState state = ref RequireState();
        state.OpenGpuViewport(in style, viewport, _componentId, stableKey, interaction, eventSlotId, ariaLabel);
        return new FrameContainerScope(ref state);
    }
}

/// <summary>
/// Stack-only zero-GC disposable scope that closes an opened <see cref="FrameBuilder"/> container
/// when exited via a <c>using</c> statement or block.
/// </summary>
public ref struct FrameContainerScope
{
    private ref FrameBuilderState _state;
    private bool _active;

    internal FrameContainerScope(ref FrameBuilderState state)
    {
        _state = ref state;
        _active = true;
    }

    /// <summary>Closes the associated container (idempotent if called more than once).</summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.CloseContainer();
        }
    }
}

/// <summary>
/// Zero-GC fluent and <c>using</c>-scope extensions for <see cref="FrameBuilder"/>.
/// </summary>
public static class FrameBuilderFluentExtensions
{
    /// <summary>Creates a stack-only fluent view over <paramref name="builder"/> with default component ID (<c>0</c>).</summary>
    public static FluentFrameBuilder Fluent(this ref FrameBuilder builder) =>
        new(ref builder._state, 0u);

    /// <summary>Creates a stack-only fluent view over <paramref name="builder"/> bound to <paramref name="componentId"/>.</summary>
    public static FluentFrameBuilder Fluent(this ref FrameBuilder builder, ComponentId componentId) =>
        new(ref builder._state, componentId.Value);

    /// <summary>Opens a <c>using</c>-scoped generic box container.</summary>
    public static FrameContainerScope ScopeBox(
        this ref FrameBuilder builder,
        in Style style,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        builder._state.OpenBox(in style, componentId.Value, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref builder._state);
    }

    /// <summary>Opens a <c>using</c>-scoped horizontal row container.</summary>
    public static FrameContainerScope ScopeRow(
        this ref FrameBuilder builder,
        in Style style,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        builder._state.OpenRow(in style, componentId.Value, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref builder._state);
    }

    /// <summary>Opens a <c>using</c>-scoped vertical column container.</summary>
    public static FrameContainerScope ScopeCol(
        this ref FrameBuilder builder,
        in Style style,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        builder._state.OpenCol(in style, componentId.Value, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref builder._state);
    }

    /// <summary>Opens a <c>using</c>-scoped vertical column container (alias for <see cref="ScopeCol"/>).</summary>
    public static FrameContainerScope ScopeColumn(
        this ref FrameBuilder builder,
        in Style style,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        builder._state.OpenCol(in style, componentId.Value, stableKey, interaction, eventSlotId);
        return new FrameContainerScope(ref builder._state);
    }

    /// <summary>Opens a <c>using</c>-scoped button container.</summary>
    public static FrameContainerScope ScopeButton(
        this ref FrameBuilder builder,
        in Style style,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true)
    {
        builder._state.OpenButton(in style, componentId.Value, stableKey, interaction, eventSlotId, applyDefaultFocusRing);
        return new FrameContainerScope(ref builder._state);
    }

    /// <summary>Emits a zero-GC leaf <c>&lt;Image&gt;</c> node with <see cref="ComponentId"/> ergonomics.</summary>
    public static uint Image(
        this ref FrameBuilder builder,
        in Style style,
        in ImageSource source,
        ImageFit? fitOverride = null,
        ColorToken placeholderBackground = default,
        ComponentId componentId = default,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? altText = null,
        bool gapless = false,
        string? thumbHash = null,
        string? blurHash = null,
        int transitionMs = 0) =>
        builder._state.Image(
            in style,
            in source,
            fitOverride,
            placeholderBackground,
            componentId.Value,
            stableKey,
            interaction,
            eventSlotId,
            altText,
            gapless: gapless,
            thumbHash: thumbHash,
            blurHash: blurHash,
            transitionMs: transitionMs);
}
