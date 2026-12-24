using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Acme.ExternalConsumer;

internal static class AssertEx
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"ASSERT FAILED: {message}");
        }
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"ASSERT FAILED: {message} (expected={expected}, actual={actual})");
        }
    }

    public static void NotNull<T>([NotNull] T? value, string message)
        where T : class
    {
        if (value is null)
        {
            throw new InvalidOperationException($"ASSERT FAILED (null): {message}");
        }
    }
}

internal sealed class StubMacContext(nint nsWindow, nint nsView, long generation) : IMacOsWindowContext
{
    public nint NsWindowHandle => nsWindow;
    public nint NsViewHandle => nsView;
    public long WindowGeneration => generation;
}

internal sealed class StubWindowsContext(nint hwnd, nint hInstance, long generation) : IWindowsHostContext
{
    public nint Hwnd => hwnd;
    public nint HInstance => hInstance;
    public long WindowGeneration => generation;
}

internal sealed class StubLinuxContext(
    LinuxDisplayBackend backend,
    nint primaryHandle,
    nint displayHandle,
    long generation,
    bool supportsNativeViewEmbedding) : ILinuxHostContext
{
    public LinuxDisplayBackend Backend => backend;
    public nint PrimaryHandle => primaryHandle;
    public nint DisplayHandle => displayHandle;
    public long WindowGeneration => generation;
    public bool SupportsNativeViewEmbedding => supportsNativeViewEmbedding;
}

internal sealed class StubPermissions : IPermissions
{
    private AppPermissionStatus _status;
    private readonly AppPermissionStatus _requestResult;

    public StubPermissions(AppPermissionStatus initialStatus, AppPermissionStatus requestResult)
    {
        _status = initialStatus;
        _requestResult = requestResult;
    }

    public int CheckCount { get; private set; }
    public int RequestCount { get; private set; }
    public bool IsSupported => true;

    public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default)
    {
        _ = permission;
        cancellationToken.ThrowIfCancellationRequested();
        CheckCount++;
        return ValueTask.FromResult(_status);
    }

    public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default)
    {
        _ = permission;
        cancellationToken.ThrowIfCancellationRequested();
        RequestCount++;
        _status = _requestResult;
        return ValueTask.FromResult(_requestResult);
    }

    public bool ShouldShowRationale(AppPermission permission)
    {
        _ = permission;
        return false;
    }
}

internal sealed class ConsumerHostContext : IBridgeHostContext, IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _queueLock = new();
    private readonly Queue<Action> _actions = new();
    private readonly SemaphoreSlim _queuedSignal = new(0);
    private readonly object? _osContext;
    private readonly HostWindowLifecycleCoordinator _lifecycle;
    private IExternalTextureHost? _externalTextures;
    private int _disposed;

    public ConsumerHostContext(long generation, object? osContext)
    {
        _osContext = osContext;
        _lifecycle = new HostWindowLifecycleCoordinator(generation);
        _ = _lifecycle.Publish(HostWindowLifecycleEvent.Created);
    }

    public HostWindowLifecycleCoordinator Lifecycle => _lifecycle;

    public void AttachExternalTextures(IExternalTextureHost host) => _externalTextures = host;

    public nint WindowHandle => 0;
    public nint ViewHandle => 0;
    public nint ApplicationHandle => 0;
    public string ApplicationTitle => "AcmeExternalConsumer";
    public bool IsMainThread => true;
    public CancellationToken ShutdownToken => _cts.Token;

    public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);

    public bool TryPostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_queueLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _cts.IsCancellationRequested || _lifecycle.IsClosed)
            {
                return false;
            }

            _actions.Enqueue(action);
            _ = _queuedSignal.Release();
            return true;
        }
    }

    public async Task WaitForQueuedActionAsync(TimeSpan timeout)
    {
        bool signaled = await _queuedSignal.WaitAsync(timeout).ConfigureAwait(false);
        AssertEx.True(signaled, $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for queued main-thread action");
    }

    public int Drain(bool executeEvenIfClosed = false)
    {
        int executed = 0;
        while (true)
        {
            Action? next;
            lock (_queueLock)
            {
                if ((!executeEvenIfClosed && _cts.IsCancellationRequested) || _actions.Count == 0)
                {
                    break;
                }

                next = _actions.Dequeue();
            }

            next();
            executed++;
        }

        return executed;
    }

    public void RequestClose() => RequestClose(clearQueue: true);

    public void RequestClose(bool clearQueue)
    {
        if (clearQueue)
        {
            lock (_queueLock)
            {
                _actions.Clear();
            }
        }

        if (!_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }

        _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
        _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closed);
    }

    public void GetLogicalContentSize(out float width, out float height)
    {
        width = 480f;
        height = 320f;
    }

    public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
        where TExtension : class
    {
        if (_osContext is TExtension osExt)
        {
            extension = osExt;
            return true;
        }

        if (_lifecycle is TExtension life)
        {
            extension = life;
            return true;
        }

        if (_externalTextures is TExtension extTex)
        {
            extension = extTex;
            return true;
        }

        extension = null;
        return false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        RequestClose();
        _lifecycle.Dispose();
        _cts.Dispose();
        lock (_queueLock)
        {
            _queuedSignal.Dispose();
        }
    }
}

internal sealed class RecordingOverlayBackend : INativeHostBackend
{
    public int AttachCount { get; private set; }
    public int UpdateCount { get; private set; }
    public int DetachCount { get; private set; }

    public void SetUnderlayModeActive(bool active) => _ = active;

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        _ = hostId;
        AttachCount++;
        surface.OnAttached((nint)0x0000BEEF);
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
    {
        _ = hostId;
        _ = surface;
        _ = placement;
        UpdateCount++;
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        _ = hostId;
        DetachCount++;
        surface.OnDetached();
    }
}

internal sealed class StubFrameRenderer : IFrameRenderer
{
    private RaviaRendererInfo _info;
    private float _layoutWidth = 480f;

    public StubFrameRenderer(RaviaRendererInfo info)
    {
        _info = info;
    }

    public RaviaRendererInfo RendererInfo => _info;

    public void SetInfo(RaviaRendererInfo info) => _info = info;

    public void SetLayoutWidth(float width) => _layoutWidth = width;

    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        _ = physicalWidth;
        _ = physicalHeight;
    }

    public void SetTheme(in ThemePalette palette) => _ = palette;

    public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
    {
        PopulateBoxes(arena, _layoutWidth);
        return new RaviaRenderStats(1, 4, 0, 0);
    }

    public unsafe bool ComputeLayoutOnly(FrameArena arena)
    {
        PopulateBoxes(arena, _layoutWidth);
        return true;
    }

    public RaviaRenderStats RedrawCached() => new(1, 4, 0, 0);

    private static unsafe void PopulateBoxes(FrameArena arena, float width)
    {
        FramePacket packet = arena.BuildPacket();
        for (uint i = 0; i < packet.NodeCount; i++)
        {
            packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, width, 320f, width, 320f);
        }
    }
}
