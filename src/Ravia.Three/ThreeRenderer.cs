using System.Diagnostics.CodeAnalysis;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Pre-wave handle to a native <c>ravia_three</c> renderer that draws into a <c>&lt;GpuViewport&gt;</c> as a
/// <see cref="GpuNativeProducerKind.Three"/> producer. Internal until <c>M10a</c> ships the public
/// <c>WebGLRenderer</c>.
/// </summary>
/// <remarks>
/// A renderer attaches to one viewport at a time. Disposing it while attached is safe: the viewport keeps
/// rendering the native renderer until it detaches.
/// </remarks>
internal sealed class ThreeRenderer : IDisposable
{
    private readonly ThreeRendererHandle _handle;

    private ThreeRenderer(ThreeRendererHandle handle) => _handle = handle;

    /// <summary>Whether <see cref="Dispose"/> has run.</summary>
    internal bool IsDisposed => _handle.IsClosed;

    /// <summary>
    /// Creates a renderer. Returns <c>false</c> when the loaded engine isn't the three flavour (JIT only, for
    /// example a <c>[RaviaPreview]</c> in the CLI): under NativeAOT and on iOS a missing flavour fails the link.
    /// </summary>
    internal static unsafe bool TryCreate([NotNullWhen(true)] out ThreeRenderer? renderer) =>
        TryCreate(&ThreeNative.Create, out renderer);

    /// <summary>
    /// <see cref="TryCreate(out ThreeRenderer?)"/> over an injectable create export, so tests can stand in for the
    /// default engine (missing export) or a missing library without loading a second native engine.
    /// </summary>
    internal static unsafe bool TryCreate(
        delegate*<out nint, ThreeNativeStatus> create,
        [NotNullWhen(true)] out ThreeRenderer? renderer)
    {
        renderer = null;
        ThreeNativeStatus status;
        nint raw;
        try
        {
            status = create(out raw);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }

        if (status != ThreeNativeStatus.Ok || raw == nint.Zero)
        {
            return false;
        }

        renderer = new ThreeRenderer(new ThreeRendererHandle(raw));
        return true;
    }

    /// <summary>Sets the linear RGBA clear color (three.js <c>renderer.setClearColor</c>). Thread-safe; allocation-free.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A component is NaN or infinite.</exception>
    /// <exception cref="ObjectDisposedException">The renderer was disposed.</exception>
    internal void SetClearColor(float r, float g, float b, float a)
    {
        if (!float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b) || !float.IsFinite(a))
        {
            ThrowNonFinite();
        }

        ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            ThreeNativeStatus status = ThreeNative.SetClearColor(_handle.DangerousGetHandle(), r, g, b, a);
            if (status != ThreeNativeStatus.Ok)
            {
                ThrowNativeFailure(status);
            }
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNonFinite() =>
        throw new ArgumentOutOfRangeException("color", "Clear color components must be finite.");

    /// <summary>
    /// Attaches this renderer as the viewport's native producer. Returns <c>false</c> when the backend or
    /// engine can't host it, or another viewport already holds this renderer. Allocation-free.
    /// </summary>
    /// <remarks>
    /// The handle is only borrowed for the synchronous attach: the engine takes its own reference to the
    /// renderer inside the call, so a later <see cref="Dispose"/> can't free a renderer a viewport still uses.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The renderer was disposed.</exception>
    internal bool TryAttach(ref GpuViewportRenderContext context)
    {
        ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            GpuNativeProducerArgs args = GpuNativeProducerArgs.FromHandle(_handle.DangerousGetHandle());
            return context.AttachNativeProducer(GpuNativeProducerKind.Three, in args);
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    /// <summary>Releases this handle to the native renderer.</summary>
    public void Dispose() => _handle.Dispose();

    [DoesNotReturn]
    private static void ThrowNativeFailure(ThreeNativeStatus status) =>
        throw new InvalidOperationException($"ravia_three native call failed with status {status}.");
}
