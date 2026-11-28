namespace Ravia.Host;

/// <summary>
/// Declarative UI scene rendered into a zero-GC <see cref="FrameBuilder"/> on demand.
/// </summary>
public interface IRaviaScene
{
    /// <summary>Initial GPU theme palette uploaded before the first frame.</summary>
    ThemePalette InitialPalette { get; }

    /// <summary>Handles a key-down event, optionally marking layout or O(1) theme invalidation.</summary>
    /// <param name="key">Pressed key code.</param>
    /// <param name="invalidation">Zero-allocation invalidation sink.</param>
    /// <returns><c>true</c> if the event was handled.</returns>
    bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation);

    /// <summary>Emits the scene graph into <paramref name="b"/> with 0 managed GC allocations.</summary>
    /// <param name="b">Stack-only frame builder writing into <see cref="FrameArena"/>.</param>
    /// <param name="viewport">Current per-window logical and DPI metrics.</param>
    void Render(ref FrameBuilder b, ViewportMetrics viewport);
}
