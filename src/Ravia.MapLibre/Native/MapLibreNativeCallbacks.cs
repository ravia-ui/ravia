using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.MapLibre.Native;

/// <summary>
/// Process-static lock-free callback &amp; acquired-frame retirement bridge for
/// <c>maplibre-native-c</c> <c>v0.202612.2</c>. Uses integer slot indices (never raw GC pointers or
/// truncated handles) so C callbacks and <c>wgpu::Queue::on_submitted_work_done</c> retirements are
/// 0 B steady-state GC and immune to disposal-order UAF.
/// </summary>
internal static unsafe class MapLibreNativeCallbacks
{
    internal const int MaxEngines = 64;
    internal const int MaxRetirementSlots = 64;
    internal const int MaxCompletionSlots = 128;
    internal const int MaxTransformSlots = 128;

    private struct EngineSlot
    {
        public NativeMapLibreEngine? Engine;
        public int Generation;
    }

    private struct RetirementSlot
    {
        public ulong FrameHandle;
        public IMapLibreNativeApi? Api;
        public int[]? InFlightBox;
        public int Generation;
        public int State; // 0 = Free, 1 = Active, 2 = Releasing
    }

    private struct CompletionSlot
    {
        public Action<MlnCompletionResult>? Handler;
        public int EngineToken;
        public int Generation;
        public int State; // 0 = Free, 1 = Active, 2 = Completing
    }

    private struct TransformCallbackSlot
    {
        public IMapLibreNativeApi? Api;
        public Delegate? Callback;
        public int Generation;
        public int State; // 0 = Free, 1 = Active, 2 = Transitioning
    }

    private const int EngineIndexMask = MaxEngines - 1;
    private const int EngineIndexBits = 6;
    private const int EngineGenMask = 0x3FFFF; // 18-bit generation -> 24-bit engine token
    private const int EngineTokenMask = 0x00FF_FFFF;
    private const int RetirementIndexMask = MaxRetirementSlots - 1;
    private const int RetirementIndexBits = 6;
    private const int RetirementGenMask = 0x00FF_FFFF;
    private const int CompletionIndexMask = MaxCompletionSlots - 1;
    private const int CompletionIndexBits = 7;
    private const int CompletionGenMask = 0x00FF_FFFF;
    private const int TransformIndexMask = MaxTransformSlots - 1;
    private const int TransformIndexBits = 7;
    private const int TransformGenMask = 0x00FF_FFFF;

    private static readonly Lock s_engineLock = new();
    private static readonly Lock s_transformLock = new();
    private static readonly EngineSlot[] s_engines = new EngineSlot[MaxEngines];
    private static readonly RetirementSlot[] s_retireSlots = new RetirementSlot[MaxRetirementSlots];
    private static readonly CompletionSlot[] s_completionSlots = new CompletionSlot[MaxCompletionSlots];
    private static readonly TransformCallbackSlot[] s_transformSlots = new TransformCallbackSlot[MaxTransformSlots];
    private static int s_nextEngineGen;
    private static int s_nextRetireCursor;
    private static int s_nextRetireGen;
    private static int s_nextCompletionCursor;
    private static int s_nextCompletionGen;
    private static int s_nextTransformCursor;
    private static int s_nextTransformGen;

    internal static nint ExternalFrameRetiredCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, void>)&OnExternalFrameRetired;

    internal static nint RedrawWakeCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, void>)&OnRedrawWake;

    internal static nint FrameWakeCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, void>)&OnFrameWake;

    internal static nint RuntimeEventCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnEventBatchView*, void>)&OnRuntimeEvent;

    internal static nint MapCreatedCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnMapCreatedCompletion;

    internal static nint SessionAttachedCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnSessionAttachedCompletion;

    internal static nint ReadTextureCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnReadTextureCompletion;

    internal static nint AsyncOpCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnAsyncOpCompletion;

    internal static nint VoidCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnVoidCompletion;

    internal static nint MemoryReliefCompletionCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)&OnMemoryReliefCompletion;

    internal static nint HttpHeaderTransformCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnResourceKind, MlnBufferView, MlnHttpHeaderTransformResponse*, MlnStatus>)&OnHttpHeaderTransform;

    internal static nint ResourceTransformCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, MlnResourceKind, MlnBufferView, ulong, void>)&OnResourceTransform;

    internal static nint ReleaseTransformSlotCallbackPtr =>
        (nint)(delegate* unmanaged[Cdecl]<nint, void>)&OnReleaseTransformSlot;

    internal static int RegisterEngine(NativeMapLibreEngine engine)
    {
        lock (s_engineLock)
        {
            for (int i = 0; i < MaxEngines; i++)
            {
                if (s_engines[i].Engine is null)
                {
                    int gen = NextNonZeroGen(ref s_nextEngineGen, EngineGenMask);
                    Volatile.Write(ref s_engines[i].Generation, gen);
                    Volatile.Write(ref s_engines[i].Engine, engine);
                    return (gen << EngineIndexBits) | i;
                }
            }
        }

        throw new InvalidOperationException($"Exceeded maximum concurrent NativeMapLibreEngine instances ({MaxEngines}).");
    }

    internal static void UnregisterEngine(int token, NativeMapLibreEngine engine)
    {
        if (token <= 0 || (token & ~EngineTokenMask) != 0)
        {
            return;
        }

        int idx = token & EngineIndexMask;
        int gen = (token >> EngineIndexBits) & EngineGenMask;
        lock (s_engineLock)
        {
            if (s_engines[idx].Generation == gen && ReferenceEquals(s_engines[idx].Engine, engine))
            {
                Volatile.Write(ref s_engines[idx].Engine, null);
                Volatile.Write(ref s_engines[idx].Generation, 0);
            }
        }
    }

    internal static nint PackEngineEpochUserData(int engineToken, int epoch) =>
        ((nint)(uint)epoch << 24) | (nint)(engineToken & EngineTokenMask);

    internal static int AllocateRetirementSlot(ulong frameHandle, IMapLibreNativeApi api, int[] inFlightBox)
    {
        int start = Interlocked.Increment(ref s_nextRetireCursor) & RetirementIndexMask;
        for (int offset = 0; offset < MaxRetirementSlots; offset++)
        {
            int idx = (start + offset) & RetirementIndexMask;
            if (Interlocked.CompareExchange(ref s_retireSlots[idx].State, 2, 0) == 0)
            {
                int gen = NextNonZeroGen(ref s_nextRetireGen, RetirementGenMask);
                s_retireSlots[idx].FrameHandle = frameHandle;
                s_retireSlots[idx].Api = api;
                s_retireSlots[idx].InFlightBox = inFlightBox;
                Volatile.Write(ref s_retireSlots[idx].Generation, gen);
                _ = Interlocked.Increment(ref inFlightBox[0]);
                Volatile.Write(ref s_retireSlots[idx].State, 1);
                return (gen << RetirementIndexBits) | idx;
            }
        }

        return -1;
    }

    internal static void CancelRetirementSlot(int token)
    {
        if (token <= 0)
        {
            return;
        }

        int idx = token & RetirementIndexMask;
        int gen = token >> RetirementIndexBits;
        if (Volatile.Read(ref s_retireSlots[idx].Generation) != gen)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref s_retireSlots[idx].State, 2, 1) != 1)
        {
            return;
        }

        if (s_retireSlots[idx].Generation != gen)
        {
            Volatile.Write(ref s_retireSlots[idx].State, 1);
            return;
        }

        int[]? box = s_retireSlots[idx].InFlightBox;
        s_retireSlots[idx].FrameHandle = 0;
        s_retireSlots[idx].Api = null;
        s_retireSlots[idx].InFlightBox = null;
        Volatile.Write(ref s_retireSlots[idx].Generation, 0);
        Volatile.Write(ref s_retireSlots[idx].State, 0);
        if (box is not null)
        {
            _ = Interlocked.Decrement(ref box[0]);
        }
    }

    internal static int AllocateCompletionSlot(int engineToken, Action<MlnCompletionResult> handler)
    {
        int start = Interlocked.Increment(ref s_nextCompletionCursor) & CompletionIndexMask;
        for (int offset = 0; offset < MaxCompletionSlots; offset++)
        {
            int idx = (start + offset) & CompletionIndexMask;
            if (Interlocked.CompareExchange(ref s_completionSlots[idx].State, 2, 0) == 0)
            {
                int gen = NextNonZeroGen(ref s_nextCompletionGen, CompletionGenMask);
                s_completionSlots[idx].Handler = handler;
                s_completionSlots[idx].EngineToken = engineToken;
                Volatile.Write(ref s_completionSlots[idx].Generation, gen);
                Volatile.Write(ref s_completionSlots[idx].State, 1);
                return (gen << CompletionIndexBits) | idx;
            }
        }

        throw new InvalidOperationException($"Exceeded maximum concurrent MapLibre async completions ({MaxCompletionSlots}).");
    }

    internal static void CancelCompletionSlot(int token)
    {
        if (token <= 0)
        {
            return;
        }

        int idx = token & CompletionIndexMask;
        int gen = token >> CompletionIndexBits;
        if (Volatile.Read(ref s_completionSlots[idx].Generation) != gen)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref s_completionSlots[idx].State, 2, 1) != 1)
        {
            return;
        }

        if (s_completionSlots[idx].Generation != gen)
        {
            Volatile.Write(ref s_completionSlots[idx].State, 1);
            return;
        }

        s_completionSlots[idx].Handler = null;
        s_completionSlots[idx].EngineToken = 0;
        Volatile.Write(ref s_completionSlots[idx].Generation, 0);
        Volatile.Write(ref s_completionSlots[idx].State, 0);
    }

    internal static void FailPendingCompletionsForEngine(int engineToken)
    {
        if (engineToken <= 0)
        {
            return;
        }

        var cancelled = new MlnCompletionResult
        {
            Size = (uint)sizeof(MlnCompletionResult),
            Status = MlnStatus.Cancelled,
        };
        for (int idx = 0; idx < MaxCompletionSlots; idx++)
        {
            if (Volatile.Read(ref s_completionSlots[idx].State) != 1 ||
                s_completionSlots[idx].EngineToken != engineToken)
            {
                continue;
            }

            if (Interlocked.CompareExchange(ref s_completionSlots[idx].State, 2, 1) != 1)
            {
                continue;
            }

            if (s_completionSlots[idx].EngineToken != engineToken)
            {
                Volatile.Write(ref s_completionSlots[idx].State, 1);
                continue;
            }

            Action<MlnCompletionResult>? handler = s_completionSlots[idx].Handler;
            s_completionSlots[idx].Handler = null;
            s_completionSlots[idx].EngineToken = 0;
            Volatile.Write(ref s_completionSlots[idx].Generation, 0);
            Volatile.Write(ref s_completionSlots[idx].State, 0);
            handler?.Invoke(cancelled);
        }
    }

    /// <summary>
    /// Managed test helper exercising the exact same retirement release path as the unmanaged
    /// <see cref="OnExternalFrameRetired"/> callback (verifying disposal-order UAF safety offline).
    /// </summary>
    internal static int AllocateTransformSlot(IMapLibreNativeApi api, Delegate callback)
    {
        lock (s_transformLock)
        {
            int start = Interlocked.Increment(ref s_nextTransformCursor) & TransformIndexMask;
            for (int offset = 0; offset < MaxTransformSlots; offset++)
            {
                int idx = (start + offset) & TransformIndexMask;
                if (Volatile.Read(ref s_transformSlots[idx].State) == 0)
                {
                    int gen = NextNonZeroGen(ref s_nextTransformGen, TransformGenMask);
                    Volatile.Write(ref s_transformSlots[idx].State, 2);
                    s_transformSlots[idx].Api = api;
                    Volatile.Write(ref s_transformSlots[idx].Callback, callback);
                    Volatile.Write(ref s_transformSlots[idx].Generation, gen);
                    Volatile.Write(ref s_transformSlots[idx].State, 1);
                    return (gen << TransformIndexBits) | idx;
                }
            }
        }

        throw new InvalidOperationException($"Exceeded maximum concurrent MapLibre transform callback slots ({MaxTransformSlots}).");
    }

    /// <summary>
    /// Atomically clears the managed callback while keeping <c>Api</c> alive so late background
    /// MapLibre callbacks arriving before <c>release_user_data</c> can still release owned
    /// <c>mln_resource_transform_request</c> handles safely (including on offline fake APIs).
    /// Serialized under <see cref="s_transformLock"/> to prevent TOCTOU races against slot reuse.
    /// </summary>
    internal static void DeactivateTransformSlot(int token)
    {
        if (token <= 0)
        {
            return;
        }

        int idx = token & TransformIndexMask;
        int gen = token >> TransformIndexBits;
        lock (s_transformLock)
        {
            if (Volatile.Read(ref s_transformSlots[idx].State) == 1 &&
                Volatile.Read(ref s_transformSlots[idx].Generation) == gen)
            {
                Volatile.Write(ref s_transformSlots[idx].Callback, null);
            }
        }
    }

    /// <summary>
    /// Releases a transform slot immediately when native registration failed synchronously
    /// (per <c>base.h:221-222</c>, MapLibre never calls <c>release_user_data</c> on sync failure)
    /// or inside <c>release_user_data</c>.
    /// </summary>
    internal static void ReleaseTransformSlot(nint userData)
    {
        int token = (int)userData;
        if (token <= 0)
        {
            return;
        }

        int idx = token & TransformIndexMask;
        int gen = token >> TransformIndexBits;
        lock (s_transformLock)
        {
            if (Volatile.Read(ref s_transformSlots[idx].State) != 1 ||
                Volatile.Read(ref s_transformSlots[idx].Generation) != gen)
            {
                return;
            }

            Volatile.Write(ref s_transformSlots[idx].State, 2);
            Volatile.Write(ref s_transformSlots[idx].Callback, null);
            s_transformSlots[idx].Api = null;
            Volatile.Write(ref s_transformSlots[idx].Generation, 0);
            Volatile.Write(ref s_transformSlots[idx].State, 0);
        }
    }

    internal static MlnStatus InvokeHttpHeaderTransformForTesting(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        MlnHttpHeaderTransformResponse* outResponse) =>
        DispatchHttpHeaderTransform(userData, kind, url, outResponse);

    internal static void InvokeResourceTransformForTesting(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        ulong requestHandle) =>
        DispatchResourceTransform(userData, kind, url, requestHandle);

    internal static void InvokeReleaseTransformSlotForTesting(nint userData) =>
        ReleaseTransformSlot(userData);

    internal static void InvokeRetirementForTesting(nint slotContext) =>
        DispatchExternalFrameRetired(slotContext);

    internal static void InvokeCompletionForTesting(int slotIdx, in MlnCompletionResult result) =>
        DispatchAsyncOpCompletion((nint)slotIdx, in result);

    internal static void InvokeRuntimeEventBatchForTesting(int engineToken, MlnEventBatchView* batch) =>
        DispatchRuntimeEvent((nint)engineToken, batch);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnExternalFrameRetired(nint slotContext)
    {
        try
        {
            DispatchExternalFrameRetired(slotContext);
        }
        catch
        {
            // Never allow managed exceptions to unwind across native C/Rust callbacks.
        }
    }

    private static void DispatchExternalFrameRetired(nint slotContext)
    {
        int token = (int)slotContext;
        if (token <= 0)
        {
            return;
        }

        int idx = token & RetirementIndexMask;
        int gen = token >> RetirementIndexBits;
        if (Volatile.Read(ref s_retireSlots[idx].Generation) != gen)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref s_retireSlots[idx].State, 2, 1) != 1)
        {
            return;
        }

        if (s_retireSlots[idx].Generation != gen)
        {
            Volatile.Write(ref s_retireSlots[idx].State, 1);
            return;
        }

        ulong frame = s_retireSlots[idx].FrameHandle;
        IMapLibreNativeApi? api = s_retireSlots[idx].Api;
        int[]? box = s_retireSlots[idx].InFlightBox;
        s_retireSlots[idx].FrameHandle = 0;
        s_retireSlots[idx].Api = null;
        s_retireSlots[idx].InFlightBox = null;
        Volatile.Write(ref s_retireSlots[idx].Generation, 0);
        Volatile.Write(ref s_retireSlots[idx].State, 0);

        try
        {
            if (frame != 0 && api is not null)
            {
                MlnGpuSync sync = MlnGpuSync.CpuComplete();
                _ = api.AcquiredFrameRelease(frame, &sync, null);
            }
        }
        finally
        {
            if (box is not null)
            {
                _ = Interlocked.Decrement(ref box[0]);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRedrawWake(nint userData)
    {
        try
        {
            NativeMapLibreEngine? engine = LookupEngine(userData);
            engine?.HandleRedrawWake();
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnFrameWake(nint userData)
    {
        try
        {
            NativeMapLibreEngine? engine = LookupEngine(userData);
            engine?.HandleFrameWake();
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRuntimeEvent(nint userData, MlnEventBatchView* batch)
    {
        try
        {
            DispatchRuntimeEvent(userData, batch);
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    private static void DispatchRuntimeEvent(nint userData, MlnEventBatchView* batch)
    {
        NativeMapLibreEngine? engine = LookupEngine(userData);
        if (engine is null || batch is null || batch->Events is null || batch->EventCount == 0)
        {
            return;
        }

        nuint stride = batch->EventSize >= (uint)sizeof(MlnRuntimeEvent)
            ? batch->EventSize
            : (uint)sizeof(MlnRuntimeEvent);
        nuint count = batch->EventCount;
        for (nuint i = 0; i < count; i++)
        {
            MlnRuntimeEvent* evPtr = (MlnRuntimeEvent*)(batch->Events + (i * stride));
            engine.HandleRuntimeEvent(in *evPtr);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMapCreatedCompletion(nint userData, MlnCompletionResult* result)
    {
        try
        {
            NativeMapLibreEngine? engine = LookupEngine(userData);
            if (engine is not null && result is not null)
            {
                engine.HandleMapCreatedCompletion(in *result);
            }
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSessionAttachedCompletion(nint userData, MlnCompletionResult* result)
    {
        try
        {
            int engineToken = (int)(userData & EngineTokenMask);
            int attachEpoch = (int)((nuint)userData >> 24);
            NativeMapLibreEngine? engine = LookupEngine((nint)engineToken);
            if (engine is not null && result is not null)
            {
                engine.HandleSessionAttachedCompletion(attachEpoch, in *result);
            }
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnReadTextureCompletion(nint userData, MlnCompletionResult* result)
    {
        try
        {
            int engineToken = (int)(userData & EngineTokenMask);
            int readbackEpoch = (int)((nuint)userData >> 24);
            NativeMapLibreEngine? engine = LookupEngine((nint)engineToken);
            if (engine is not null && result is not null)
            {
                engine.HandleReadTextureCompletion(readbackEpoch, in *result);
            }
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAsyncOpCompletion(nint userData, MlnCompletionResult* result)
    {
        try
        {
            if (result is not null)
            {
                DispatchAsyncOpCompletion(userData, in *result);
            }
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    private static void DispatchAsyncOpCompletion(nint userData, in MlnCompletionResult result)
    {
        int token = (int)userData;
        if (token <= 0)
        {
            return;
        }

        int idx = token & CompletionIndexMask;
        int gen = token >> CompletionIndexBits;
        if (Volatile.Read(ref s_completionSlots[idx].Generation) != gen)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref s_completionSlots[idx].State, 2, 1) != 1)
        {
            return;
        }

        if (s_completionSlots[idx].Generation != gen)
        {
            Volatile.Write(ref s_completionSlots[idx].State, 1);
            return;
        }

        Action<MlnCompletionResult>? handler = s_completionSlots[idx].Handler;
        s_completionSlots[idx].Handler = null;
        s_completionSlots[idx].EngineToken = 0;
        Volatile.Write(ref s_completionSlots[idx].Generation, 0);
        Volatile.Write(ref s_completionSlots[idx].State, 0);
        handler?.Invoke(result);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnVoidCompletion(nint userData, MlnCompletionResult* result)
    {
        _ = userData;
        _ = result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMemoryReliefCompletion(nint userData, MlnCompletionResult* result)
    {
        _ = userData;
        _ = result;
        try
        {
            ReleaseOsMallocPressure();
        }
        catch
        {
            // Never allow managed exceptions to unwind across native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnReleaseTransformSlot(nint userData)
    {
        try
        {
            ReleaseTransformSlot(userData);
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static MlnStatus OnHttpHeaderTransform(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        MlnHttpHeaderTransformResponse* outResponse)
    {
        try
        {
            return DispatchHttpHeaderTransform(userData, kind, url, outResponse);
        }
        catch
        {
            return MlnStatus.NativeError;
        }
    }

    private static MlnStatus DispatchHttpHeaderTransform(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        MlnHttpHeaderTransformResponse* outResponse)
    {
        if (!TryReadTransformSlot(userData, out IMapLibreNativeApi? api, out Delegate? cb) ||
            api is null ||
            cb is not MapHttpHeaderTransformCallback callback)
        {
            // Deactivated or post-dispose callback: do not fail teardown.
            return MlnStatus.Ok;
        }

        try
        {
            string urlText = url.DecodeUtf8();
            IReadOnlyList<MapHttpHeader>? headers = callback((MapResourceKind)kind, urlText);
            if (headers is null || headers.Count == 0 || outResponse is null)
            {
                return MlnStatus.Ok;
            }

            MlnDiagnostic diag = MlnDiagnostic.Create();
            for (int i = 0; i < headers.Count; i++)
            {
                MapHttpHeader h = headers[i];
                MapLibreTier2Validation.ValidateHttpHeader(in h, nameof(headers));
                byte[] nameBytes = Encoding.UTF8.GetBytes(h.Name);
                byte[] valueBytes = Encoding.UTF8.GetBytes(h.Value);
                fixed (byte* namePtr = nameBytes)
                fixed (byte* valuePtr = valueBytes)
                {
                    MlnStatus st = api.HttpHeaderTransformResponseSetHeader(
                        outResponse,
                        MlnBufferView.FromPointer(namePtr, nameBytes.Length),
                        MlnBufferView.FromPointer(valuePtr, valueBytes.Length),
                        &diag);
                    if (st != MlnStatus.Ok)
                    {
                        return st;
                    }
                }
            }

            return MlnStatus.Ok;
        }
        catch
        {
            // Never silently send unauthenticated requests when a header callback throws (runtime.h:826).
            return MlnStatus.NativeError;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnResourceTransform(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        ulong requestHandle)
    {
        try
        {
            DispatchResourceTransform(userData, kind, url, requestHandle);
        }
        catch
        {
            // Never unwind managed exceptions into native C callbacks.
        }
    }

    private static void DispatchResourceTransform(
        nint userData,
        MlnResourceKind kind,
        MlnBufferView url,
        ulong requestHandle)
    {
        if (!TryReadTransformSlot(userData, out IMapLibreNativeApi? api, out Delegate? cb) || api is null)
        {
            if (requestHandle != 0)
            {
                MapLibreNativeApi.Instance.ResourceTransformRequestRelease(requestHandle);
            }

            return;
        }

        if (cb is not MapUrlTransformCallback callback)
        {
            if (requestHandle != 0)
            {
                api.ResourceTransformRequestRelease(requestHandle);
            }

            return;
        }

        MlnDiagnostic diag = MlnDiagnostic.Create();
        try
        {
            string originalUrl = url.DecodeUtf8();
            string? rewritten = callback((MapResourceKind)kind, originalUrl);
            if (string.IsNullOrEmpty(rewritten) || string.Equals(rewritten, originalUrl, StringComparison.Ordinal))
            {
                _ = api.ResourceTransformRequestComplete(requestHandle, url, &diag);
                return;
            }

            byte[] rewrittenBytes = Encoding.UTF8.GetBytes(rewritten);
            fixed (byte* ptr = rewrittenBytes)
            {
                _ = api.ResourceTransformRequestComplete(
                    requestHandle,
                    MlnBufferView.FromPointer(ptr, rewrittenBytes.Length),
                    &diag);
            }
        }
        catch (Exception ex)
        {
            try
            {
                byte[] msgBytes = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(ex.Message) ? "URL transform callback failed." : ex.Message);
                fixed (byte* msgPtr = msgBytes)
                {
                    MlnResourceTransformError err = MlnResourceTransformError.Create(
                        MlnResourceErrorReason.Other,
                        MlnBufferView.FromPointer(msgPtr, msgBytes.Length));
                    _ = api.ResourceTransformRequestFail(requestHandle, &err, &diag);
                }
            }
            catch
            {
                // Swallow secondary failure to keep native boundary exception-free.
            }
        }
    }

    private static bool TryReadTransformSlot(nint userData, out IMapLibreNativeApi? api, out Delegate? callback)
    {
        api = null;
        callback = null;
        int token = (int)userData;
        if (token <= 0)
        {
            return false;
        }

        int idx = token & TransformIndexMask;
        int gen = token >> TransformIndexBits;
        if (Volatile.Read(ref s_transformSlots[idx].State) != 1 ||
            Volatile.Read(ref s_transformSlots[idx].Generation) != gen)
        {
            return false;
        }

        IMapLibreNativeApi? slotApi = Volatile.Read(ref s_transformSlots[idx].Api);
        Delegate? slotCb = Volatile.Read(ref s_transformSlots[idx].Callback);
        if (Volatile.Read(ref s_transformSlots[idx].Generation) != gen)
        {
            return false;
        }

        api = slotApi;
        callback = slotCb;
        return slotApi is not null;
    }

    internal static void ReleaseOsMallocPressure()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
        {
            _ = AppleMallocRelief.malloc_zone_pressure_relief(0, 0);
        }
    }

    private static NativeMapLibreEngine? LookupEngine(nint userData)
    {
        if (userData <= 0 || ((nuint)userData & ~(nuint)EngineTokenMask) != 0)
        {
            return null;
        }

        int token = (int)userData;
        int idx = token & EngineIndexMask;
        int gen = (token >> EngineIndexBits) & EngineGenMask;
        if (Volatile.Read(ref s_engines[idx].Generation) != gen)
        {
            return null;
        }

        NativeMapLibreEngine? engine = Volatile.Read(ref s_engines[idx].Engine);
        return Volatile.Read(ref s_engines[idx].Generation) == gen ? engine : null;
    }

    private static int NextNonZeroGen(ref int counter, int mask)
    {
        while (true)
        {
            int next = Interlocked.Increment(ref counter) & mask;
            if (next != 0)
            {
                return next;
            }
        }
    }
}

[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal static partial class AppleMallocRelief
{
    [LibraryImport("libSystem.B.dylib", EntryPoint = "malloc_zone_pressure_relief")]
    internal static partial nuint malloc_zone_pressure_relief(nint zone, nuint goal);
}
