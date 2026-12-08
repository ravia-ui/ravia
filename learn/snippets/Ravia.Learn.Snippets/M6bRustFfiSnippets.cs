using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Rust;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn documentation snippets for <c>Ravia.Rust</c> (<c>M6b</c>).
/// </summary>
public static class M6bRustFfiSnippets
{
    // #region m6b-slice-and-owned-buffer
    public static unsafe byte ReadZeroGcScopedSlice(byte* nativePtr, nuint nativeLength)
    {
        using var lease = new RustSliceLease(nativePtr, nativeLength, &ReleaseNativeBuffer);
        ReadOnlySpan<byte> pixels = lease.Span; // 0 B GC; deterministically freed on Dispose
        return pixels.IsEmpty ? (byte)0 : pixels[0];
    }

    public static unsafe RustOwnedBuffer WrapOwnedBuffer(byte* nativePtr, nuint nativeLength)
        => new(nativePtr, nativeLength, &ReleaseNativeBuffer);

    public static async Task<int> ProcessOwnedBufferAsync(RustOwnedBuffer owned)
    {
        using (owned)
        {
            ReadOnlyMemory<byte> memory = owned.AsMemory(); // Zero LOH copy across await
            using MemoryHandle pin = memory.Pin();
            await Task.Yield();
            return memory.Length;
        }
    }

    private static unsafe void ReleaseNativeBuffer(byte* ptr, nuint len)
    {
        if (ptr != null)
        {
            NativeMemory.Free(ptr);
        }
    }
    // #endregion m6b-slice-and-owned-buffer

    // #region m6b-callback-registry
    public sealed class ExportProgressState
    {
        public double Fraction;
        public uint Step;
    }

    private static readonly RustCallbackRegistry<ExportProgressState> s_progress = new(capacity: 64);

    public static ulong BeginProgressTracking(ExportProgressState state) => s_progress.Rent(state);

    public static void EndProgressTracking(ulong token) => s_progress.Return(token);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static void OnProgressTick(double fraction, uint step, ulong token)
    {
        if (s_progress.TryGet(token, out ExportProgressState? state))
        {
            state.Fraction = fraction;
            state.Step = step;
        }
    }
    // #endregion m6b-callback-registry

    // #region m6b-resolver-and-errors
    public static string[] RegisterAndInspectProbes()
    {
        RustNativeLibraryResolver.Register(
            typeof(M6bRustFfiSnippets).Assembly,
            libraryName: "my_engine_ffi",
            frameworkName: "MyEngineFfi");

        RustFfiException.ThrowIfError((int)RustFfiStatus.Ok, "engine_init");
        return RustNativeLibraryResolver.GetProbeCandidates(
            "my_engine_ffi",
            "MyEngineFfi",
            AppContext.BaseDirectory,
            RustNativeLibraryResolver.CurrentPlatform);
    }
    // #endregion m6b-resolver-and-errors
}
