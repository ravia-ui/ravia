namespace Ravia.Bridge;

/// <summary>
/// Zero-GC value-type descriptor describing an active mobile software-keyboard / IME session
/// hosted by a custom GPU-rendered editor component implementing <see cref="IMobileTextInputTarget"/>.
/// </summary>
/// <param name="AnchorStableKey">Stable key of the rendered anchor node whose clipped layout box positions the native IME proxy.</param>
/// <param name="LocalX">Logical X offset relative to the anchor node's layout box.</param>
/// <param name="LocalY">Logical Y offset relative to the anchor node's layout box.</param>
/// <param name="Width">Logical width of the native IME target area (clamped to the anchor's visible clip rect).</param>
/// <param name="Height">Logical height of the native IME target area (clamped to the anchor's visible clip rect).</param>
/// <param name="FontSize">Logical font size in points matching the active block typography.</param>
/// <param name="FontWeight">CSS font weight (e.g., <c>400</c> regular, <c>700</c> bold).</param>
/// <param name="IsMultiline">True when pressing <c>Return</c> inserts a newline rather than submitting.</param>
/// <param name="IsReadOnly">True when editing is disabled and the software keyboard must remain hidden.</param>
/// <param name="IsImeProxy">
/// True when the GPU continues rendering formatted text, selection highlights, and caret while the
/// pooled native view acts strictly as a transparent, touch-pass-through OS IME proxy.
/// </param>
/// <param name="SelectionStartUtf16">Active selection start offset in UTF-16 code units within the synchronized native buffer.</param>
/// <param name="SelectionLengthUtf16">Active selection length in UTF-16 code units within the synchronized native buffer.</param>
/// <param name="TextRevision">Monotonic revision incremented whenever the synchronized native buffer must be pushed from C# to the OS control.</param>
public readonly record struct MobileTextInputSessionSpec(
    uint AnchorStableKey,
    float LocalX,
    float LocalY,
    float Width,
    float Height,
    float FontSize,
    ushort FontWeight,
    bool IsMultiline,
    bool IsReadOnly,
    bool IsImeProxy,
    int SelectionStartUtf16,
    int SelectionLengthUtf16,
    uint TextRevision);

/// <summary>
/// Zero-reflection mobile IME integration contract implemented by custom GPU-rendered editable
/// components (such as <c>RichTextEditor</c>) that participate in mobile soft-keyboard input
/// without allocating a <c>TextInputStateTable</c> slot.
/// </summary>
public interface IMobileTextInputTarget
{
    /// <summary>
    /// Queries the active mobile IME session specification for focused node <paramref name="stableKey"/>
    /// with 0 B steady-state GC allocation. Returns <c>false</c> when inactive or read-only.
    /// </summary>
    bool TryGetMobileTextInputSession(uint stableKey, out MobileTextInputSessionSpec session);

    /// <summary>
    /// Materializes the native proxy text buffer and optional placeholder string strictly on target
    /// activation or <see cref="MobileTextInputSessionSpec.TextRevision"/> mismatch (never on steady-state frames).
    /// </summary>
    bool TryGetMobileTextInputBuffer(uint stableKey, out string text, out string? placeholder);

    /// <summary>
    /// Applies a UTF-8 text buffer edit and UTF-16 selection update delivered from the pooled mobile
    /// native <c>UITextView</c> / <c>EditText</c>, outputting the updated <paramref name="newRevision"/>.
    /// </summary>
    bool HandleMobileTextInputEdit(
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision);

    /// <summary>
    /// Applies a selection-only cursor move (such as iOS spacebar trackpad or Gboard cursor scrubbing)
    /// delivered from the pooled mobile native control without a text mutation (0 B GC).
    /// </summary>
    bool HandleMobileTextInputSelectionChanged(
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16)
    {
        _ = stableKey;
        _ = selectionStartUtf16;
        _ = selectionLengthUtf16;
        return false;
    }

    /// <summary>Invoked when the pooled mobile native IME control resigns focus for <paramref name="stableKey"/>.</summary>
    void OnMobileTextInputBlur(uint stableKey);

    /// <summary>Invoked when the mobile software keyboard triggers an explicit submit action for <paramref name="stableKey"/>.</summary>
    bool HandleMobileTextInputSubmit(uint stableKey);
}

/// <summary>
/// Zero-GC registry cascaded by <c>ComponentScene</c> hosts so custom <see cref="IMobileTextInputTarget"/>
/// components register their mounted <c>ComponentId.Value</c> without reflection.
/// </summary>
public interface IMobileTextInputRegistry
{
    /// <summary>Registers or updates <paramref name="target"/> for mounted <paramref name="componentId"/> (0 B steady-state GC).</summary>
    void RegisterMobileTextInputTarget(uint componentId, IMobileTextInputTarget target);

    /// <summary>Unregisters <paramref name="target"/> when unmounted.</summary>
    void UnregisterMobileTextInputTarget(uint componentId, IMobileTextInputTarget target);
}
