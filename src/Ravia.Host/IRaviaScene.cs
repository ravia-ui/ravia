namespace Ravia.Host;

/// <summary>
/// Declarative UI scene rendered into a zero-GC <see cref="FrameBuilder"/> on demand.
/// </summary>
public interface IRaviaScene
{
    /// <summary>Initial GPU theme palette uploaded before the first frame.</summary>
    ThemePalette InitialPalette { get; }

    /// <summary>True when the scene has dirty components, pending Hot Reload edits, or cross-thread invalidations.</summary>
    bool HasPendingUpdates => false;

    /// <summary>True while at least one vsync-driven spring animation is active.</summary>
    bool HasActiveAnimations => false;

    /// <summary>
    /// Returns <c>true</c> when the scene contains post-layout reactive controls (<c>&lt;ScrollView&gt;</c>,
    /// <c>&lt;Virtualize&gt;</c>, or <c>OverlayPortal</c>) that benefit from a bounded Frame-1 pre-present settle pass.
    /// </summary>
    bool NeedsInitialLayoutSettle(FrameArena arena)
    {
        _ = arena;
        return false;
    }

    /// <summary>Handles a key-down event, optionally marking layout or O(1) theme invalidation.</summary>
    /// <param name="key">Pressed key code.</param>
    /// <param name="invalidation">Zero-allocation invalidation sink.</param>
    /// <returns><c>true</c> if the event was handled.</returns>
    bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation);

    /// <summary>
    /// Handles a key-down event with modifier flags and active <see cref="FrameArena"/> access
    /// (defaults to forwarding to <see cref="OnKeyDown(KeyCode, ref SceneInvalidation)"/>).
    /// </summary>
    bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena)
    {
        _ = modifiers;
        _ = arena;
        return OnKeyDown(key, ref invalidation);
    }

    /// <summary>Handles printable UTF-8 text input routed to a focused <c>&lt;TextInput&gt;</c>.</summary>
    bool OnTextInput(ReadOnlySpan<byte> utf8, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = utf8;
        _ = arena;
        return false;
    }

    /// <summary>Attaches platform text-metrics and clipboard services owned by the active host.</summary>
    void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard)
    {
        _ = textMetrics;
        _ = clipboard;
    }

    /// <summary>Handles a pointer or scroll event against the active laid-out <see cref="FrameArena"/>.</summary>
    bool OnPointerEvent(in PointerInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = e;
        _ = arena;
        return false;
    }

    /// <summary>Invoked when the host window resigns key focus (cancels pointer capture and blurs focus).</summary>
    void OnWindowResignKey(ref SceneInvalidation invalidation)
    {
    }

    /// <summary>Advances active vsync spring animations by <paramref name="deltaTimeSeconds"/>.</summary>
    /// <returns><c>true</c> if any animation stepped.</returns>
    bool TickAnimations(float deltaTimeSeconds, ref SceneInvalidation invalidation)
    {
        _ = deltaTimeSeconds;
        return false;
    }

    /// <summary>Invoked immediately after <c>RenderFrame</c> completes layout on <paramref name="arena"/>.</summary>
    void OnAfterRender(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>Attaches a thread-safe host wakeup callback for Hot Reload and cross-thread invalidations.</summary>
    void AttachWakeup(Action? postWakeup)
    {
        _ = postWakeup;
    }

    /// <summary>Detaches any previously registered host wakeup and Hot Reload registration.</summary>
    void DetachWakeup()
    {
    }

    /// <summary>Emits the scene graph into <paramref name="b"/> with 0 managed GC allocations.</summary>
    /// <param name="b">Stack-only frame builder writing into <see cref="FrameArena"/>.</param>
    /// <param name="viewport">Current per-window logical and DPI metrics.</param>
    void Render(ref FrameBuilder b, ViewportMetrics viewport);
}
