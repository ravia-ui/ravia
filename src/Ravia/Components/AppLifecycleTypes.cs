namespace Ravia;

/// <summary>Host application foreground/background lifecycle state.</summary>
public enum AppLifecycleState : byte
{
    /// <summary>Application is in the foreground and actively receiving input.</summary>
    Active = 0,

    /// <summary>Application is visible or transitioning but not actively focused (e.g., iOS app switcher / split screen).</summary>
    Inactive = 1,

    /// <summary>Application is backgrounded; GPU image caches are aggressively trimmed and animations pause.</summary>
    Background = 2,
}

/// <summary>OS memory-pressure notification severity.</summary>
public enum MemoryPressureLevel : byte
{
    /// <summary>Memory pressure returned to normal levels.</summary>
    Normal = 0,

    /// <summary>Moderate OS memory pressure (evict offscreen GPU image cache entries).</summary>
    Warning = 1,

    /// <summary>Critical OS memory pressure (purge 100% of GPU image cache textures and reset shelf atlas).</summary>
    Critical = 2,
}
