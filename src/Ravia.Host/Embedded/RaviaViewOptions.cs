using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Configuration options for brownfield embedded <c>RaviaView</c> instances across macOS, iOS, and Android.
/// </summary>
/// <remarks>
/// <b>Multi-instance memory budget:</b> Each <c>RaviaView</c> owns an isolated 1:1 <c>FrameArena</c> (<c>4.00 MiB</c>),
/// <c>RaviaGpuContext</c>, and GPU texture caches bounded by the defaults below (<c>12 MiB</c> images / <c>16 MiB</c> viewports /
/// <c>16 MiB</c> video). Embed <c>RaviaView</c> for 1–2 panels, sheets, or screens inside a native host — do <b>not</b>
/// instantiate unpooled per-row <c>RaviaView</c> instances inside scrolling <c>UITableView</c> or <c>RecyclerView</c> cells.
/// </remarks>
/// <param name="MaxImageCacheBytes">GPU image cache VRAM byte cap (defaults to <c>12 MiB</c> when <c>0</c>).</param>
/// <param name="MaxViewportBytes">Offscreen <c>&lt;GpuViewport&gt;</c> VRAM byte cap (defaults to <c>16 MiB</c> when <c>0</c>).</param>
/// <param name="MaxVideoBytes">Hardware <c>&lt;Video&gt;</c> texture VRAM byte cap (defaults to <c>16 MiB</c> when <c>0</c>).</param>
/// <param name="MaxExternalTextureStagingBytes">Unmanaged external-texture staging byte cap (defaults to <c>8 MiB</c> when <c>0</c>).</param>
/// <param name="SharedBridge">
/// Optional host-owned <see cref="IRaviaBridge"/> shared with this embedded view. When provided,
/// <c>RaviaView.Dispose()</c> will <b>not</b> dispose <paramref name="SharedBridge"/>.
/// </param>
/// <param name="InstallSynchronizationContext">
/// When <c>false</c> (the default for brownfield hosts), <c>RaviaView</c> never overwrites the native host's
/// thread <see cref="SynchronizationContext"/>.
/// </param>
/// <param name="EnableNativeHostUnderlay">
/// Opt-in flag enabling sibling <c>&lt;NativeHost&gt;</c> transparent swapchain underlay compositing inside
/// this embedded view (defaults to <c>false</c> for maximum opaque compositing efficiency).
/// </param>
public readonly record struct RaviaViewOptions(
    ulong MaxImageCacheBytes = RaviaViewOptions.DefaultImageCacheBytes,
    ulong MaxViewportBytes = RaviaViewOptions.DefaultViewportBytes,
    ulong MaxVideoBytes = RaviaViewOptions.DefaultVideoBytes,
    ulong MaxExternalTextureStagingBytes = RaviaViewOptions.DefaultExternalTextureStagingBytes,
    IRaviaBridge? SharedBridge = null,
    bool InstallSynchronizationContext = false,
    bool EnableNativeHostUnderlay = false)
{
    /// <summary>Default embedded GPU image cache VRAM budget (<c>12 MiB</c>).</summary>
    public const ulong DefaultImageCacheBytes = 12UL * 1024 * 1024;

    /// <summary>Default embedded <c>&lt;GpuViewport&gt;</c> VRAM budget (<c>16 MiB</c>).</summary>
    public const ulong DefaultViewportBytes = 16UL * 1024 * 1024;

    /// <summary>Default embedded <c>&lt;Video&gt;</c> VRAM budget (<c>16 MiB</c>).</summary>
    public const ulong DefaultVideoBytes = 16UL * 1024 * 1024;

    /// <summary>Default embedded unmanaged external-texture staging budget (<c>8 MiB</c>).</summary>
    public const ulong DefaultExternalTextureStagingBytes = 8UL * 1024 * 1024;

    /// <summary>Returns a normalized copy replacing any <c>0</c> byte budgets with embedded defaults.</summary>
    public RaviaViewOptions Normalize() => new(
        MaxImageCacheBytes: MaxImageCacheBytes > 0 ? MaxImageCacheBytes : DefaultImageCacheBytes,
        MaxViewportBytes: MaxViewportBytes > 0 ? MaxViewportBytes : DefaultViewportBytes,
        MaxVideoBytes: MaxVideoBytes > 0 ? MaxVideoBytes : DefaultVideoBytes,
        MaxExternalTextureStagingBytes: MaxExternalTextureStagingBytes > 0
            ? MaxExternalTextureStagingBytes
            : DefaultExternalTextureStagingBytes,
        SharedBridge: SharedBridge,
        InstallSynchronizationContext: InstallSynchronizationContext,
        EnableNativeHostUnderlay: EnableNativeHostUnderlay);
}
