using System.Diagnostics.CodeAnalysis;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Handle to a native <c>ravia_three</c> renderer that draws into a <c>&lt;GpuViewport&gt;</c> as a
/// <see cref="GpuNativeProducerKind.Three"/> producer: the internal handle owner behind the public
/// <see cref="WebGPURenderer"/> (plan F1b B8).
/// </summary>
/// <remarks>
/// A renderer attaches to one viewport at a time. Disposing it while attached is safe: the viewport keeps
/// rendering the native renderer until it detaches.
/// </remarks>
internal sealed unsafe class ThreeRenderer : IDisposable
{
    private readonly ThreeRendererHandle _handle;

    internal System.Runtime.InteropServices.SafeHandle DynamicHandle => _handle;

    private ThreeRenderer(ThreeRendererHandle handle) => _handle = handle;

    /// <summary>Whether <see cref="Dispose"/> has run.</summary>
    internal bool IsDisposed => _handle.IsClosed;

    /// <summary>
    /// Creates a renderer. Returns <c>false</c> when the native <c>ravia_native</c> engine library is unavailable
    /// (for example in <c>ManagedOnly</c> hosts or a <c>[RaviaPreview]</c> in the CLI): under NativeAOT and on iOS
    /// a missing native library fails the link.
    /// </summary>
    internal static unsafe bool TryCreate([NotNullWhen(true)] out ThreeRenderer? renderer) =>
        TryCreate(&ThreeNative.Create, out renderer);

    /// <summary>
    /// <see cref="TryCreate(out ThreeRenderer?)"/> over an injectable create export, so tests can stand in for an
    /// engine without the export or a missing library without loading a second native engine.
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

        var handle = new ThreeRendererHandle(raw);
        RaviaThreeAbiSizes sizes = default;
        if (ThreeNative.AbiSizes(&sizes) != ThreeNativeStatus.Ok || sizes.FrameDesc != sizeof(RaviaThreeFrameDesc)
            || sizes.Info != sizeof(RaviaThreeInfo) || sizes.Texture != sizeof(RaviaThreeTexture))
        {
            handle.Dispose();
            System.Diagnostics.Debug.WriteLine("Ravia.Three requires native ABI v5 (360-byte frame). Update both binaries.");
            return false;
        }

        renderer = new ThreeRenderer(handle);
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

    /// <summary>
    /// Flushes one frame description (<c>ravia_three_renderer_submit</c>). Returns the native status;
    /// <see cref="ThreeNativeStatus.NullPointer"/> when the handle was disposed. Allocation-free.
    /// </summary>
    internal unsafe ThreeNativeStatus Submit(RaviaThreeFrameDesc* desc)
    {
        if (_handle.IsClosed)
        {
            return ThreeNativeStatus.NullPointer;
        }

        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            return ThreeNative.Submit(_handle.DangerousGetHandle(), desc);
        }
        catch (ObjectDisposedException)
        {
            return ThreeNativeStatus.NullPointer;
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    /// <summary>Sets this renderer's own scene-target cap (0 = none). Returns the native status. Allocation-free.</summary>
    internal ThreeNativeStatus SetMaxTargetBytes(ulong bytes) => Call(bytes, &SetMaxTargetBytesCore);

    /// <summary>Drops the native GPU state and bumps the resync epoch. Returns the native status. Allocation-free.</summary>
    internal ThreeNativeStatus ResetGpuState() => Call(0, &ResetGpuStateCore);

    /// <summary>
    /// Drops every native GPU texture, texture bind group and sampler of this renderer (plan F2b D9/D10). Returns the
    /// native status. Allocation-free.
    /// </summary>
    internal ThreeNativeStatus PurgeTextures() => Call(0, &PurgeTexturesCore);

    /// <summary>Writes the native state snapshot into <paramref name="info"/>. Returns the native status.</summary>
    internal unsafe ThreeNativeStatus QueryInfo(RaviaThreeInfo* info) => Call((ulong)info, &QueryInfoCore);

    /// <summary>
    /// Writes the precompressed sampling mask and its resync epoch (plan F3a-3 K7/K9); a native engine without the
    /// export fails closed with <see cref="ThreeNativeStatus.Unsupported"/>. Allocation-free.
    /// </summary>
    internal unsafe ThreeNativeStatus AssetCaps(out uint mask, out uint epoch)
    {
        uint* values = stackalloc uint[2];
        values[0] = 0;
        values[1] = 0;
        ThreeNativeStatus status;
        try
        {
            status = Call((ulong)values, &AssetCapsCore);
        }
        catch (EntryPointNotFoundException)
        {
            status = ThreeNativeStatus.Unsupported;
        }

        mask = values[0];
        epoch = values[1];
        return status;
    }

    private static unsafe ThreeNativeStatus AssetCapsCore(nint handle, ulong values) =>
        ThreeNative.AssetCaps((ulong)handle, (uint*)values, (uint*)values + 1);

    private static ThreeNativeStatus SetMaxTargetBytesCore(nint handle, ulong bytes) =>
        ThreeNative.SetMaxTargetBytes(handle, bytes);

    private static ThreeNativeStatus ResetGpuStateCore(nint handle, ulong unused) => ThreeNative.ResetGpuState(handle);

    private static ThreeNativeStatus PurgeTexturesCore(nint handle, ulong unused) => ThreeNative.PurgeTextures(handle);

    private static unsafe ThreeNativeStatus QueryInfoCore(nint handle, ulong info) =>
        ThreeNative.QueryInfo(handle, (RaviaThreeInfo*)info);

    /// <summary>Runs a native call with the handle add-ref'd; <see cref="ThreeNativeStatus.NullPointer"/> once disposed.</summary>
    private unsafe ThreeNativeStatus Call(ulong argument, delegate*<nint, ulong, ThreeNativeStatus> call)
    {
        if (_handle.IsClosed)
        {
            return ThreeNativeStatus.NullPointer;
        }

        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            return call(_handle.DangerousGetHandle(), argument);
        }
        catch (ObjectDisposedException)
        {
            return ThreeNativeStatus.NullPointer;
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
