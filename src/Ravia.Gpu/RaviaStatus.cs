namespace Ravia.Gpu;

/// <summary>
/// Structured status codes returned by every <c>ravia_native</c> C ABI function.
/// </summary>
public enum RaviaStatus : uint
{
    /// <summary>Operation succeeded.</summary>
    Ok = 0,

    /// <summary>Invalid scalar argument (e.g., zero dimensions or unsupported mode).</summary>
    InvalidArgument = 1,

    /// <summary>Required native pointer argument was null or misaligned.</summary>
    NullPointer = 2,

    /// <summary><see cref="FramePacket"/> failed structural or bounds validation.</summary>
    InvalidPacket = 3,

    /// <summary>Output buffer capacity or memory allocation check failed.</summary>
    OutOfMemory = 4,

    /// <summary>GPU adapter, device, or render pipeline initialization failed.</summary>
    GpuInitFailed = 5,

    /// <summary>Swapchain surface was lost or outdated.</summary>
    SurfaceLost = 6,

    /// <summary>GPU frame encoding, readback, or submission failed.</summary>
    RenderFailed = 7,

    /// <summary>A text node referenced invalid UTF-8 bytes.</summary>
    InvalidUtf8 = 8,

    /// <summary>Compressed image bytes were malformed or used an unsupported codec.</summary>
    ImageDecodeFailed = 9,

    /// <summary>Image dimensions or decoded byte size exceeded safety guardrails.</summary>
    ImageTooLarge = 10,

    /// <summary>Cached GPU frame instances/batches were invalidated and require a full render.</summary>
    CacheInvalidated = 11,

    /// <summary>Custom WGSL shader compilation or render-pipeline validation failed.</summary>
    ShaderCompileFailed = 12,

    /// <summary>A viewport, pipeline, or GPU buffer handle was unknown or stale.</summary>
    InvalidHandle = 13,

    /// <summary>An offscreen viewport or video texture allocation would exceed the configured VRAM byte budget.</summary>
    BudgetExceeded = 14,

    /// <summary>Requested pixel format, hardware buffer import, or swapchain alpha mode is unsupported on this device.</summary>
    UnsupportedFormat = 15,

    /// <summary>
    /// The operation is not supported by this native build (for example a Ravia.Three producer without the
    /// native <c>three</c> feature) or by the active GPU adapter (for example 4× MSAA viewports).
    /// </summary>
    Unsupported = 16,
    /// <summary>Surface texture acquisition timed out before presentation.</summary>
    SurfaceTimeout = 17,


    /// <summary>An internal Rust panic was safely trapped at the FFI boundary.</summary>
    InternalPanic = 255,
}

/// <summary>
/// Exception thrown when a <c>ravia_native</c> FFI call returns a non-<see cref="RaviaStatus.Ok"/> status.
/// </summary>
public sealed class RaviaNativeException : Exception
{
    /// <summary>Creates an exception carrying the failed native status code.</summary>
    public RaviaNativeException(string operation, RaviaStatus status)
        : base($"ravia_native operation '{operation}' failed with status {status} ({(uint)status}).")
    {
        Operation = operation;
        Status = status;
    }

    /// <summary>Native operation name that failed.</summary>
    public string Operation { get; }

    /// <summary>Structured native status code.</summary>
    public RaviaStatus Status { get; }

    /// <summary>Throws <see cref="RaviaNativeException"/> when <paramref name="status"/> is not <see cref="RaviaStatus.Ok"/>.</summary>
    public static void ThrowIfFailed(string operation, RaviaStatus status)
    {
        if (status != RaviaStatus.Ok)
        {
            throw new RaviaNativeException(operation, status);
        }
    }
}
