using System.Diagnostics.CodeAnalysis;
using Ravia.Gpu;
using Ravia.Host.MacOS;

namespace Ravia.Host;

/// <summary>
/// Stack-only, zero-GC platform autorelease pool scope draining Objective-C temporaries on disposal.
/// </summary>
[ExcludeFromCodeCoverage]
public readonly ref struct AutoreleasePoolScope
{
    private readonly nint _pool;

    /// <summary>Creates a scope wrapping a pushed platform autorelease pool token (<c>0</c> = no-op).</summary>
    public AutoreleasePoolScope(nint pool)
    {
        _pool = pool;
    }

    /// <summary>Pops the platform autorelease pool when active.</summary>
    public void Dispose()
    {
        if (_pool != 0 && OperatingSystem.IsMacOS())
        {
            ObjCRuntime.AutoreleasePoolPop(_pool);
        }
    }
}

/// <summary>Zero-GC callback delivering UTF-8 printable text input from the native OS event loop.</summary>
public delegate void TextInputCallback(ReadOnlySpan<byte> utf8);

/// <summary>
/// Thin platform window abstraction implemented natively per OS (AppKit + <c>CAMetalLayer</c> on macOS).
/// </summary>
public interface INativeWindowBackend : IDisposable
{
    /// <summary>Native GPU layer handle (e.g., <c>CAMetalLayer*</c> on macOS).</summary>
    nint NativeSurfaceHandle { get; }

    /// <summary>Surface handle kind passed to <see cref="RaviaSurfaceDesc"/>.</summary>
    RaviaSurfaceKind SurfaceKind { get; }

    /// <summary>Current per-window logical and physical viewport metrics.</summary>
    ViewportMetrics CurrentMetrics { get; }

    /// <summary>True once the user closed the window or requested exit (e.g., Cmd+Q).</summary>
    bool ShouldClose { get; }

    /// <summary>Registers resize/DPI and keyboard callbacks invoked synchronously from the OS event loop.</summary>
    void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown);

    /// <summary>
    /// Registers resize/DPI, keyboard (with modifiers), pointer/scroll, and window-resign-key callbacks
    /// invoked synchronously from the OS event loop.
    /// </summary>
    void SetInputCallbacks(
        Action<ViewportMetrics>? onResize,
        Action<KeyCode, KeyModifiers>? onKeyDown,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null);

    /// <summary>
    /// Registers resize/DPI, consuming key-down (<c>bool consumed</c>), zero-GC UTF-8 text input,
    /// pointer/scroll, and window-resign-key callbacks invoked synchronously from the OS event loop.
    /// </summary>
    void SetInteractiveCallbacks(
        Action<ViewportMetrics>? onResize,
        Func<KeyCode, KeyModifiers, bool>? onKeyDown,
        TextInputCallback? onTextInput,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null)
    {
        _ = onTextInput;
        SetInputCallbacks(
            onResize,
            onKeyDown is null ? null : (k, m) => _ = onKeyDown(k, m),
            onPointer,
            onWindowResignKey);
    }

    /// <summary>
    /// Thread-safely wakes a sleeping <see cref="WaitAndPumpEvents"/> call (used strictly for
    /// cross-thread invalidations and <c>[MetadataUpdateHandler]</c> Hot Reload at 0.0% idle CPU).
    /// </summary>
    void PostWakeup();

    /// <summary>
    /// Blocks in the OS run loop at 0.0% CPU until an input/resize/wakeup event arrives (or until
    /// <paramref name="timeoutSeconds"/> elapses when specified), draining all pending events.
    /// </summary>
    void WaitAndPumpEvents(double? timeoutSeconds);

    /// <summary>Requests window shutdown cleanly.</summary>
    void RequestClose();

    /// <summary>Enters a zero-allocation platform autorelease pool scope (disposed via <c>using</c>).</summary>
    AutoreleasePoolScope EnterAutoreleasePool();
}
