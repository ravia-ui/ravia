using System.Buffers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Ravia.Rust.Tests;

public sealed class RustRuntimePrimitivesTests
{
    private static int s_managedReleaseCount;
    private static nuint s_lastReleasedLength;
    private static int s_unmanagedReleaseCount;
    private static int s_gcFinalizerReleaseCount;

    [Fact]
    public void RustFfiException_MapsStatusesAndZeroAllocatesOnOk()
    {
        foreach (RustFfiStatus status in Enum.GetValues<RustFfiStatus>())
        {
            Assert.Equal(status, RustFfiException.MapStatus((int)status));
        }

        Assert.Equal(RustFfiStatus.InternalError, RustFfiException.MapStatus(999));

        RustFfiException.ThrowIfError(0, "ok_op");
        RustFfiException.ThrowIfError(0, "ok_op", "ignored"u8);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            RustFfiException.ThrowIfError(0, "ok_op");
            RustFfiException.ThrowIfError(0, "ok_op", ReadOnlySpan<byte>.Empty);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);

        RustFfiException ex1 = Assert.Throws<RustFfiException>(
            static () => RustFfiException.ThrowIfError((int)RustFfiStatus.Panic, "panic_op"));
        Assert.Equal(RustFfiStatus.Panic, ex1.Status);
        Assert.Equal(255, ex1.RawCode);
        Assert.Equal("panic_op", ex1.Operation);
        Assert.Contains("Panic", ex1.Message, StringComparison.Ordinal);

        RustFfiException ex2 = Assert.Throws<RustFfiException>(
            static () => RustFfiException.ThrowIfError(
                (int)RustFfiStatus.Refused,
                "validate",
                Encoding.UTF8.GetBytes("bad size")));
        Assert.Equal(RustFfiStatus.Refused, ex2.Status);
        Assert.Contains("bad size", ex2.Message, StringComparison.Ordinal);

        RustFfiException ex3 = Assert.Throws<RustFfiException>(
            static () => RustFfiException.ThrowIfError((int)RustFfiStatus.NotFound, "lookup", ReadOnlySpan<byte>.Empty));
        Assert.Equal(RustFfiStatus.NotFound, ex3.Status);
    }

    [Fact]
    public void RustNativeLibraryResolver_SupportsMultiCrateRegistrationAndAllPlatforms()
    {
        Assembly asm = typeof(RustRuntimePrimitivesTests).Assembly;
        RustNativeLibraryResolver.Register(asm, "m6b_test_alpha", "AlphaFw");
        RustNativeLibraryResolver.Register(asm, "m6b_test_beta", "BetaFw");
        int countAfterTwo = RustNativeLibraryResolver.GetRegisteredCount(asm);

        // Idempotent upsert must not throw or duplicate entries.
        RustNativeLibraryResolver.Register(asm, "m6b_test_alpha", "AlphaFw");
        RustNativeLibraryResolver.Register(asm, "m6b_test_alpha", null);
        Assert.Equal(countAfterTwo, RustNativeLibraryResolver.GetRegisteredCount(asm));
        Assert.True(RustNativeLibraryResolver.TryGetRegistration(asm, "m6b_test_alpha", out string? alphaFw));
        Assert.Equal("AlphaFw", alphaFw);

        // Updating framework name on existing entry succeeds.
        RustNativeLibraryResolver.Register(asm, "m6b_test_alpha", "AlphaFwV2");
        Assert.True(RustNativeLibraryResolver.TryGetRegistration(asm, "m6b_test_alpha", out string? alphaFwV2));
        Assert.Equal("AlphaFwV2", alphaFwV2);

        Assert.False(RustNativeLibraryResolver.TryGetRegistration(asm, "does_not_exist", out string? missing));
        Assert.Null(missing);

        string[] macWithFw = RustNativeLibraryResolver.GetProbeCandidates("my_crate", "MyCrate", "/app", RustTargetPlatform.MacOs);
        Assert.Contains("@rpath/MyCrate.framework/MyCrate", macWithFw);
        Assert.Contains("/app/libmy_crate.dylib", macWithFw);

        string[] macNoFw = RustNativeLibraryResolver.GetProbeCandidates("my_crate", null, "/app", RustTargetPlatform.MacOs);
        Assert.Equal("/app/libmy_crate.dylib", macNoFw[0]);

        string[] ios = RustNativeLibraryResolver.GetProbeCandidates("my_crate", "MyCrate", "/app", RustTargetPlatform.Ios);
        Assert.Equal("@rpath/MyCrate.framework/MyCrate", ios[0]);
        Assert.Contains("/app/Frameworks/MyCrate.framework/MyCrate", ios);

        string[] android = RustNativeLibraryResolver.GetProbeCandidates("my_crate", null, "/app", RustTargetPlatform.Android);
        Assert.Equal("libmy_crate.so", android[0]);

        string[] linux = RustNativeLibraryResolver.GetProbeCandidates("my_crate", null, "/app", RustTargetPlatform.Linux);
        Assert.Equal("/app/libmy_crate.so", linux[0]);

        string[] win = RustNativeLibraryResolver.GetProbeCandidates("my_crate", null, "/app", RustTargetPlatform.Windows);
        Assert.Equal("my_crate.dll", win[^1]);

        // CurrentPlatform returns a valid enum value matching host OS.
        Assert.True(Enum.IsDefined(RustNativeLibraryResolver.CurrentPlatform));

        // Fallback resolver chaining is idempotent and validates arguments.
        static nint NoOpFallback(string name, Assembly a, DllImportSearchPath? sp) => 0;
        RustNativeLibraryResolver.RegisterFallbackResolver(asm, NoOpFallback);
        RustNativeLibraryResolver.RegisterFallbackResolver(asm, NoOpFallback);
        Assert.Throws<ArgumentNullException>(() => RustNativeLibraryResolver.RegisterFallbackResolver(null!, NoOpFallback));
        Assert.Throws<ArgumentNullException>(() => RustNativeLibraryResolver.RegisterFallbackResolver(asm, null!));
    }

    [Fact]
    public unsafe void RustSliceLease_ReleasesOnceHandlesBothFunctionPointersAndValidatesBounds()
    {
        Volatile.Write(ref s_managedReleaseCount, 0);
        Volatile.Write(ref s_unmanagedReleaseCount, 0);

        byte* mem1 = (byte*)NativeMemory.Alloc(32);
        mem1[0] = 0x42;
        using (var lease = new RustSliceLease(mem1, 32, &ManagedFree))
        {
            Assert.Equal(32, lease.Length);
            Assert.Equal((nuint)32, lease.NativeLength);
            Assert.False(lease.IsEmpty);
            Assert.False(lease.IsDisposed);
            Assert.Equal(0x42, lease.Span[0]);
            lease.WritableSpan[1] = 0x99;
            Assert.Equal(0x99, lease.Span[1]);

            lease.Dispose();
            Assert.True(lease.IsDisposed);
            // Second dispose is a safe no-op.
            lease.Dispose();
        }

        Assert.Equal(1, Volatile.Read(ref s_managedReleaseCount));
        Assert.Equal((nuint)32, s_lastReleasedLength);

        byte* mem2 = (byte*)NativeMemory.Alloc(16);
        using (var lease2 = RustSliceLease.FromUnmanaged(mem2, 16, &UnmanagedFree))
        {
            Assert.Equal(16, lease2.Span.Length);
        }

        Assert.Equal(1, Volatile.Read(ref s_unmanagedReleaseCount));

        // Empty null slice is valid and never invokes release.
        using (var empty = new RustSliceLease(null, 0, &ManagedFree))
        {
            Assert.True(empty.IsEmpty);
            Assert.True(empty.Span.IsEmpty);
            Assert.True(empty.WritableSpan.IsEmpty);
        }

        Assert.Equal(1, Volatile.Read(ref s_managedReleaseCount));

        // Non-empty null slice throws.
        Assert.Throws<ArgumentNullException>(static () =>
        {
            using var _ = new RustSliceLease(null, 8, &ManagedFree);
        });
        Assert.Throws<ArgumentNullException>(static () =>
        {
            using var _ = RustSliceLease.FromUnmanaged(null, 8, &UnmanagedFree);
        });

        // Overflow guard for > int.MaxValue.
        Assert.Throws<OverflowException>(static () =>
        {
            byte dummy = 0;
            byte* p = &dummy;
            var huge = new RustSliceLease(p, (nuint)int.MaxValue + 1, (delegate*<byte*, nuint, void>)null);
            _ = huge.Length;
        });
    }

    [Fact]
    public async Task RustOwnedBuffer_RefCountsPinAndDisposeSafelyUnderConcurrency()
    {
        Volatile.Write(ref s_managedReleaseCount, 0);
        Volatile.Write(ref s_unmanagedReleaseCount, 0);

        ExerciseOwnedBufferLifecycle();
        await ExerciseConcurrentPinAndDisposeAsync();
    }

    [Fact]
    public unsafe void RustOwnedBuffer_CompareExchangeRetryBranches_AreDeterministic()
    {
        Volatile.Write(ref s_managedReleaseCount, 0);

#if DEBUG
        // 1. Pin() CAS retry (Pin vs Pin) + Unpin() CAS retry (Unpin vs Pin, then Unpin vs Dispose).
        byte* mem1 = (byte*)NativeMemory.Alloc(64);
        mem1[0] = 0x5A;
        mem1[4] = 0xA5;
        var buf1 = new RustOwnedBuffer(mem1, 64, &ManagedFree);
        try
        {
            int pinAttempts = 0;
            bool injectedPin = false;
            MemoryHandle contenderPin = default;
            buf1.OnBeforeCompareExchange = () =>
            {
                pinAttempts++;
                if (!injectedPin)
                {
                    injectedPin = true;
                    Action? saved = buf1.OnBeforeCompareExchange;
                    buf1.OnBeforeCompareExchange = null;
                    try
                    {
                        contenderPin = buf1.Pin(0);
                    }
                    finally
                    {
                        buf1.OnBeforeCompareExchange = saved;
                    }
                }
            };

            MemoryHandle outerPin = buf1.Pin(4);
            buf1.OnBeforeCompareExchange = null;
            Assert.Equal(2, pinAttempts);
            Assert.Equal(0xA5, ((byte*)outerPin.Pointer)[0]);
            Assert.Equal(0x5A, ((byte*)contenderPin.Pointer)[0]);
            Assert.Equal(0, Volatile.Read(ref s_managedReleaseCount));

            // 2a. Unpin() CAS retry (Unpin loses CAS to a concurrent Pin).
            int unpinVsPinAttempts = 0;
            bool injectedExtraPin = false;
            MemoryHandle extraPin = default;
            buf1.OnBeforeCompareExchange = () =>
            {
                unpinVsPinAttempts++;
                if (!injectedExtraPin)
                {
                    injectedExtraPin = true;
                    Action? saved = buf1.OnBeforeCompareExchange;
                    buf1.OnBeforeCompareExchange = null;
                    try
                    {
                        extraPin = buf1.Pin(0);
                    }
                    finally
                    {
                        buf1.OnBeforeCompareExchange = saved;
                    }
                }
            };

            outerPin.Dispose();
            buf1.OnBeforeCompareExchange = null;
            Assert.Equal(2, unpinVsPinAttempts);
            Assert.Equal(0, Volatile.Read(ref s_managedReleaseCount));
            extraPin.Dispose();
            Assert.Equal(0, Volatile.Read(ref s_managedReleaseCount));

            // 2b. Unpin() CAS retry (last Unpin loses CAS to Dispose and performs deferred release on retry).
            int unpinVsDisposeAttempts = 0;
            bool injectedDispose = false;
            buf1.OnBeforeCompareExchange = () =>
            {
                unpinVsDisposeAttempts++;
                if (!injectedDispose)
                {
                    injectedDispose = true;
                    Action? saved = buf1.OnBeforeCompareExchange;
                    buf1.OnBeforeCompareExchange = null;
                    try
                    {
                        ((IDisposable)buf1).Dispose();
                    }
                    finally
                    {
                        buf1.OnBeforeCompareExchange = saved;
                    }
                }
            };

            contenderPin.Dispose();
            buf1.OnBeforeCompareExchange = null;
            Assert.Equal(2, unpinVsDisposeAttempts);
            Assert.True(buf1.IsDisposed);
            Assert.Equal(1, Volatile.Read(ref s_managedReleaseCount));
        }
        finally
        {
            buf1.OnBeforeCompareExchange = null;
            ((IDisposable)buf1).Dispose();
        }

        // 1b. Pin() CAS retry losing to Dispose must throw ObjectDisposedException on retry.
        byte* mem2 = (byte*)NativeMemory.Alloc(16);
        var buf2 = new RustOwnedBuffer(mem2, 16, &ManagedFree);
        try
        {
            int pinVsDisposeAttempts = 0;
            buf2.OnBeforeCompareExchange = () =>
            {
                pinVsDisposeAttempts++;
                buf2.OnBeforeCompareExchange = null;
                ((IDisposable)buf2).Dispose();
            };

            Assert.Throws<ObjectDisposedException>(() => buf2.Pin(0));
            Assert.Equal(1, pinVsDisposeAttempts);
            Assert.True(buf2.IsDisposed);
            Assert.Equal(2, Volatile.Read(ref s_managedReleaseCount));
        }
        finally
        {
            buf2.OnBeforeCompareExchange = null;
            ((IDisposable)buf2).Dispose();
        }

        // 3a. Dispose() CAS retry (Dispose loses CAS to last Unpin and frees native memory on retry).
        byte* mem3 = (byte*)NativeMemory.Alloc(32);
        var buf3 = new RustOwnedBuffer(mem3, 32, &ManagedFree);
        try
        {
            MemoryHandle activePin = buf3.Pin(0);
            int disposeVsUnpinAttempts = 0;
            bool injectedUnpin = false;
            buf3.OnBeforeCompareExchange = () =>
            {
                disposeVsUnpinAttempts++;
                if (!injectedUnpin)
                {
                    injectedUnpin = true;
                    Action? saved = buf3.OnBeforeCompareExchange;
                    buf3.OnBeforeCompareExchange = null;
                    try
                    {
                        activePin.Dispose();
                    }
                    finally
                    {
                        buf3.OnBeforeCompareExchange = saved;
                    }
                }
            };

            ((IDisposable)buf3).Dispose();
            buf3.OnBeforeCompareExchange = null;
            Assert.Equal(2, disposeVsUnpinAttempts);
            Assert.True(buf3.IsDisposed);
            Assert.Equal(3, Volatile.Read(ref s_managedReleaseCount));
        }
        finally
        {
            buf3.OnBeforeCompareExchange = null;
            ((IDisposable)buf3).Dispose();
        }

        // 3b. Dispose() CAS retry losing to another Dispose must exit cleanly without double-free.
        byte* mem4 = (byte*)NativeMemory.Alloc(16);
        var buf4 = new RustOwnedBuffer(mem4, 16, &ManagedFree);
        try
        {
            int disposeVsDisposeAttempts = 0;
            buf4.OnBeforeCompareExchange = () =>
            {
                disposeVsDisposeAttempts++;
                buf4.OnBeforeCompareExchange = null;
                ((IDisposable)buf4).Dispose();
            };

            ((IDisposable)buf4).Dispose();
            Assert.Equal(1, disposeVsDisposeAttempts);
            Assert.True(buf4.IsDisposed);
            Assert.Equal(4, Volatile.Read(ref s_managedReleaseCount));
        }
        finally
        {
            buf4.OnBeforeCompareExchange = null;
            ((IDisposable)buf4).Dispose();
        }
#endif

        // Steady-state zero-GC verification for Pin/Unpin when no test hook is installed.
        byte* memZero = (byte*)NativeMemory.Alloc(32);
        memZero[0] = 0x7E;
        using (var bufZero = new RustOwnedBuffer(memZero, 32, &ManagedFree))
        {
            using (MemoryHandle warm = bufZero.Pin(0))
            {
                Assert.Equal(0x7E, ((byte*)warm.Pointer)[0]);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1_000; i++)
            {
                using MemoryHandle h = bufZero.Pin(0);
                if (((byte*)h.Pointer)[0] != 0x7E)
                {
                    throw new InvalidOperationException("Unexpected byte in pinned buffer.");
                }
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0, after - before);
        }

#if DEBUG
        Assert.Equal(5, Volatile.Read(ref s_managedReleaseCount));
#else
        Assert.Equal(1, Volatile.Read(ref s_managedReleaseCount));
#endif
    }

    private static unsafe void ExerciseOwnedBufferLifecycle()
    {
        byte* mem = (byte*)NativeMemory.Alloc(64);
        mem[0] = 0x5A;
        mem[63] = 0xA5;

        var buffer = new RustOwnedBuffer(mem, 64, &ManagedFree);
        Assert.Equal(64, buffer.Length);
        Assert.False(buffer.IsDisposed);
        Assert.Equal(0x5A, buffer.AsSpan()[0]);
        buffer.AsWritableSpan()[1] = 0x11;
        Assert.Equal(0x11, buffer.AsMemory().Span[1]);
        Assert.Equal(64, buffer.AsWritableMemory().Length);

        // Pin holds the native buffer alive even after owner Dispose().
        MemoryHandle pin = buffer.AsMemory().Pin();
        ((IDisposable)buffer).Dispose();
        Assert.True(buffer.IsDisposed);
        Assert.Equal(0, Volatile.Read(ref s_managedReleaseCount));
        Assert.Equal(0x5A, ((byte*)pin.Pointer)[0]);
        Assert.Equal(0xA5, ((byte*)pin.Pointer)[63]);

        // New Pin/AsSpan/AsMemory after Dispose must fail with ObjectDisposedException.
        Assert.Throws<ObjectDisposedException>(() => buffer.Pin());
        Assert.Throws<ObjectDisposedException>(() => buffer.AsSpan());
        Assert.Throws<ObjectDisposedException>(() => buffer.AsMemory());
        Assert.Throws<ObjectDisposedException>(() => buffer.AsWritableMemory());
        Assert.Throws<ObjectDisposedException>(() => buffer.GetSpan());

        // Double dispose does not underflow or prematurely release.
        ((IDisposable)buffer).Dispose();
        Assert.Equal(0, Volatile.Read(ref s_managedReleaseCount));

        // Unpin releases native memory exactly once.
        pin.Dispose();
        Assert.Equal(1, Volatile.Read(ref s_managedReleaseCount));

        // Unmanaged function pointer overload + bounds validation.
        byte* mem2 = (byte*)NativeMemory.Alloc(8);
        using (var buf2 = RustOwnedBuffer.FromUnmanaged(mem2, 8, &UnmanagedFree))
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => buf2.Pin(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => buf2.Pin(9));
            using MemoryHandle h = buf2.Pin(4);
            Assert.NotEqual(nint.Zero, (nint)h.Pointer);
        }

        Assert.Equal(1, Volatile.Read(ref s_unmanagedReleaseCount));

        Assert.Throws<ArgumentNullException>(static () => new RustOwnedBuffer(null, 4, &ManagedFree));
        Assert.Throws<ArgumentOutOfRangeException>(static () =>
        {
            byte d = 0;
            _ = new RustOwnedBuffer(&d, (nuint)int.MaxValue + 1, (delegate*<byte*, nuint, void>)null);
        });

        // Unbalanced Unpin() must throw and must never release native memory while IsDisposed == false.
        int beforeUnbalanced = Volatile.Read(ref s_managedReleaseCount);
        byte* mem3 = (byte*)NativeMemory.Alloc(16);
        mem3[0] = 0x33;
        using (var buf3 = new RustOwnedBuffer(mem3, 16, &ManagedFree))
        {
            Assert.Throws<InvalidOperationException>(() => buf3.Unpin());
            Assert.False(buf3.IsDisposed);
            Assert.Equal(beforeUnbalanced, Volatile.Read(ref s_managedReleaseCount));
            Assert.Equal(0x33, buf3.AsSpan()[0]);
        }

        Assert.Equal(beforeUnbalanced + 1, Volatile.Read(ref s_managedReleaseCount));
    }

    [Fact]
    public void RustOwnedBuffer_HoldingReadOnlyMemoryPreventsPrematureFinalization()
    {
        Volatile.Write(ref s_gcFinalizerReleaseCount, 0);

        // Must-Fail #4: Drop strong reference to RustOwnedBuffer while holding ReadOnlyMemory<byte>.
        VerifyDetachedOwnedMemoryStaysAliveAcrossGc();

        // Once the NoInlining frame holding ReadOnlyMemory<byte> has returned, GC finalizes the SafeHandle.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(1, Volatile.Read(ref s_gcFinalizerReleaseCount));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VerifyDetachedOwnedMemoryStaysAliveAcrossGc()
    {
        ReadOnlyMemory<byte> heldMemory = CreateDetachedOwnedMemory();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // MemoryManager<byte> must stay alive as long as ReadOnlyMemory<byte> is reachable.
        Assert.Equal(0, Volatile.Read(ref s_gcFinalizerReleaseCount));
        Assert.Equal(24, heldMemory.Length);
        Assert.Equal(0xC3, heldMemory.Span[0]);
        Assert.Equal(0x3C, heldMemory.Span[23]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe ReadOnlyMemory<byte> CreateDetachedOwnedMemory()
    {
        byte* mem = (byte*)NativeMemory.Alloc(24);
        mem[0] = 0xC3;
        mem[23] = 0x3C;
        var owner = new RustOwnedBuffer(mem, 24, &GcFinalizerFree);
        return owner.AsMemory();
    }

    private static async Task ExerciseConcurrentPinAndDisposeAsync()
    {
        // Concurrent Pin + Dispose race: every successful Pin sees valid memory and release runs exactly once.
        for (int round = 0; round < 64; round++)
        {
            int beforeReleases = Volatile.Read(ref s_managedReleaseCount);
            RustOwnedBuffer raceBuf = AllocateRaceBuffer();
            using var start = new ManualResetEventSlim(false);

            Task pinner = Task.Run(() =>
            {
                start.Wait();
                for (int k = 0; k < 20; k++)
                {
                    try
                    {
                        AssertPinnedByte(raceBuf, 0x77);
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
            });

            Task disposer = Task.Run(() =>
            {
                start.Wait();
                ((IDisposable)raceBuf).Dispose();
            });

            start.Set();
            await Task.WhenAll(pinner, disposer);
            Assert.Equal(beforeReleases + 1, Volatile.Read(ref s_managedReleaseCount));
        }
    }

    private static unsafe RustOwnedBuffer AllocateRaceBuffer()
    {
        byte* raceMem = (byte*)NativeMemory.Alloc(32);
        raceMem[0] = 0x77;
        return new RustOwnedBuffer(raceMem, 32, &ManagedFree);
    }

    private static unsafe void AssertPinnedByte(RustOwnedBuffer buffer, byte expected)
    {
        using MemoryHandle mh = buffer.Pin();
        Assert.Equal(expected, ((byte*)mh.Pointer)[0]);
    }

    [Fact]
    public void RustCallbackRegistry_PreventsAbaHandlesExhaustionAndAllocatesZeroBytesOnLookup()
    {
        Assert.Throws<ArgumentOutOfRangeException>(static () => new RustCallbackRegistry<object>(0));

        var registry = new RustCallbackRegistry<string>(capacity: 2);
        Assert.Equal(2, registry.Capacity);
        Assert.False(registry.TryGet(0, out string? zero));
        Assert.Null(zero);
        Assert.False(registry.Return(0));
        Assert.False(registry.TryGet(1UL << 32 | 99UL, out string? oob));
        Assert.Null(oob);

        ulong t1 = registry.Rent("first");
        ulong t2 = registry.Rent("second");
        Assert.Throws<InvalidOperationException>(() => registry.Rent("overflow"));

        // Zero-GC TryGet steady-state verification.
        Assert.True(registry.TryGet(t1, out string? warm));
        Assert.Equal("first", warm);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            if (!registry.TryGet(t1, out string? hit) || !ReferenceEquals(hit, "first"))
            {
                throw new InvalidOperationException("Unexpected lookup failure.");
            }
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);

        // ABA safety: Return t1, Rent t3 (reuses same slot with new generation); stale t1 must fail.
        Assert.True(registry.Return(t1));
        Assert.False(registry.Return(t1));
        ulong t3 = registry.Rent("third");
        Assert.False(registry.TryGet(t1, out string? stale));
        Assert.Null(stale);
        Assert.False(registry.Return(t1));

        Assert.True(registry.TryGet(t3, out string? fresh));
        Assert.Equal("third", fresh);
        Assert.True(registry.Return(t2));
        Assert.True(registry.Return(t3));
    }

    private static unsafe void ManagedFree(byte* ptr, nuint len)
    {
        s_lastReleasedLength = len;
        Interlocked.Increment(ref s_managedReleaseCount);
        NativeMemory.Free(ptr);
    }

    private static unsafe void GcFinalizerFree(byte* ptr, nuint len)
    {
        _ = len;
        Interlocked.Increment(ref s_gcFinalizerReleaseCount);
        NativeMemory.Free(ptr);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void UnmanagedFree(byte* ptr, nuint len)
    {
        Interlocked.Increment(ref s_unmanagedReleaseCount);
        NativeMemory.Free(ptr);
    }
}
