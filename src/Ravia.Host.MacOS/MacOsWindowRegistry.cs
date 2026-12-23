using System.Diagnostics.CodeAnalysis;

namespace Ravia.Host.MacOS;

/// <summary>
/// Thread-safe, O(1) per-window handle lookup table keyed by native <c>NSWindow</c>, <c>RaviaMetalView</c>,
/// and <c>RaviaWindowDelegate</c> handles, completely eliminating static <c>s_activeInstance</c> cross-talk
/// across multi-window macOS sessions and leaving non-Ravia OS windows (e.g., <c>NSOpenPanel</c>,
/// <c>NSSavePanel</c>, <c>NSPrintPanel</c>, Touch ID sheets) untouched.
/// </summary>
internal sealed class MacOsWindowHandleTable<TWindow>
    where TWindow : class
{
    private readonly Lock _lock = new();
    private readonly Dictionary<nint, TWindow> _byWindow = new(4);
    private readonly Dictionary<nint, TWindow> _byView = new(4);
    private readonly Dictionary<nint, TWindow> _byDelegate = new(4);

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _byWindow.Count;
            }
        }
    }

    public void Register(nint windowHandle, nint viewHandle, nint delegateHandle, TWindow backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        lock (_lock)
        {
            if (windowHandle != 0)
            {
                _byWindow[windowHandle] = backend;
            }

            if (viewHandle != 0)
            {
                _byView[viewHandle] = backend;
            }

            if (delegateHandle != 0)
            {
                _byDelegate[delegateHandle] = backend;
            }
        }
    }

    public void Unregister(nint windowHandle, nint viewHandle, nint delegateHandle, TWindow backend)
    {
        lock (_lock)
        {
            if (windowHandle != 0 && _byWindow.TryGetValue(windowHandle, out TWindow? w) && ReferenceEquals(w, backend))
            {
                _byWindow.Remove(windowHandle);
            }

            if (viewHandle != 0 && _byView.TryGetValue(viewHandle, out TWindow? v) && ReferenceEquals(v, backend))
            {
                _byView.Remove(viewHandle);
            }

            if (delegateHandle != 0 && _byDelegate.TryGetValue(delegateHandle, out TWindow? d) && ReferenceEquals(d, backend))
            {
                _byDelegate.Remove(delegateHandle);
            }
        }
    }

    public bool TryGetByWindow(nint windowHandle, [MaybeNullWhen(false)] out TWindow backend)
    {
        if (windowHandle == 0)
        {
            backend = null;
            return false;
        }

        lock (_lock)
        {
            return _byWindow.TryGetValue(windowHandle, out backend);
        }
    }

    public bool TryGetByView(nint viewHandle, [MaybeNullWhen(false)] out TWindow backend)
    {
        if (viewHandle == 0)
        {
            backend = null;
            return false;
        }

        lock (_lock)
        {
            return _byView.TryGetValue(viewHandle, out backend);
        }
    }

    public bool TryGetByDelegate(nint delegateHandle, [MaybeNullWhen(false)] out TWindow backend)
    {
        if (delegateHandle == 0)
        {
            backend = null;
            return false;
        }

        lock (_lock)
        {
            return _byDelegate.TryGetValue(delegateHandle, out backend);
        }
    }

    /// <summary>
    /// Resolves the target Ravia window for an AppKit <c>NSEvent</c> window handle.
    /// When <paramref name="eventWindowHandle"/> is non-zero and is NOT registered as a Ravia window
    /// (for example <c>NSOpenPanel</c>, <c>NSSavePanel</c>, <c>NSPrintPanel</c>, or a Touch ID prompt sheet),
    /// returns <c>false</c> so the caller forwards the event untouched to <c>[NSApp sendEvent:]</c>.
    /// Only falls back to <paramref name="keyWindowHandle"/> when <paramref name="eventWindowHandle"/> is <c>0</c>.
    /// </summary>
    public bool TryResolveEventTarget(
        nint eventWindowHandle,
        nint keyWindowHandle,
        [MaybeNullWhen(false)] out TWindow target)
    {
        if (eventWindowHandle != 0)
        {
            return TryGetByWindow(eventWindowHandle, out target);
        }

        return TryGetByWindow(keyWindowHandle, out target);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _byWindow.Clear();
            _byView.Clear();
            _byDelegate.Clear();
        }
    }
}

/// <summary>Process-wide O(1) handle registry for active <see cref="MacOsWindowBackend"/> instances.</summary>
internal static class MacOsWindowRegistry
{
    private static readonly MacOsWindowHandleTable<MacOsWindowBackend> s_table = new();

    public static int Count => s_table.Count;

    public static void Register(nint windowHandle, nint viewHandle, nint delegateHandle, MacOsWindowBackend backend) =>
        s_table.Register(windowHandle, viewHandle, delegateHandle, backend);

    public static void Unregister(nint windowHandle, nint viewHandle, nint delegateHandle, MacOsWindowBackend backend) =>
        s_table.Unregister(windowHandle, viewHandle, delegateHandle, backend);

    public static bool TryGetByWindow(nint windowHandle, [MaybeNullWhen(false)] out MacOsWindowBackend backend) =>
        s_table.TryGetByWindow(windowHandle, out backend);

    public static bool TryGetByView(nint viewHandle, [MaybeNullWhen(false)] out MacOsWindowBackend backend) =>
        s_table.TryGetByView(viewHandle, out backend);

    public static bool TryGetByDelegate(nint delegateHandle, [MaybeNullWhen(false)] out MacOsWindowBackend backend) =>
        s_table.TryGetByDelegate(delegateHandle, out backend);

    public static bool TryResolveEventTarget(
        nint eventWindowHandle,
        nint keyWindowHandle,
        [MaybeNullWhen(false)] out MacOsWindowBackend target) =>
        s_table.TryResolveEventTarget(eventWindowHandle, keyWindowHandle, out target);
}
