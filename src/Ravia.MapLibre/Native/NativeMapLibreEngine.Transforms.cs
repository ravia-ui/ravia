using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private readonly Lock _runtimeLock = new();
    private int _activeHttpHeaderTransformSlot;
    private int _activeResourceTransformSlot;

    internal int ActiveHttpHeaderTransformSlotForTesting => Volatile.Read(ref _activeHttpHeaderTransformSlot);
    internal int ActiveResourceTransformSlotForTesting => Volatile.Read(ref _activeResourceTransformSlot);

    private void ApplyInitialRuntimeTransforms()
    {
        if (_options.HttpHeaderRules is { Count: > 0 } headerRules)
        {
            DispatchStartupTransform("mln_runtime_set_http_header_transform", (compPtr, diagPtr) =>
                DispatchHttpHeaderRulesCore(headerRules, compPtr, diagPtr));
        }
        else if (_options.HttpHeaderTransform is { } headerCb)
        {
            int slot = MapLibreNativeCallbacks.AllocateTransformSlot(_api, headerCb);
            MlnStatus st = DispatchStartupTransform("mln_runtime_set_http_header_transform", (compPtr, diagPtr) =>
            {
                MlnHttpHeaderTransform native = MlnHttpHeaderTransform.Create();
                native.Callback = MapLibreNativeCallbacks.HttpHeaderTransformCallbackPtr;
                native.UserData = (nint)slot;
                native.ReleaseUserData = MapLibreNativeCallbacks.ReleaseTransformSlotCallbackPtr;
                return _api.RuntimeSetHttpHeaderTransform(_runtime, &native, compPtr, diagPtr);
            });
            if (st == MlnStatus.Ok)
            {
                Volatile.Write(ref _activeHttpHeaderTransformSlot, slot);
            }
            else
            {
                MapLibreNativeCallbacks.ReleaseTransformSlot((nint)slot);
            }
        }

        if (_options.UrlQueryRules is { Count: > 0 } queryRules)
        {
            DispatchStartupTransform("mln_runtime_set_resource_transform", (compPtr, diagPtr) =>
                DispatchUrlQueryRulesCore(queryRules, compPtr, diagPtr));
        }
        else if (_options.UrlTransform is { } urlCb)
        {
            int slot = MapLibreNativeCallbacks.AllocateTransformSlot(_api, urlCb);
            MlnStatus st = DispatchStartupTransform("mln_runtime_set_resource_transform", (compPtr, diagPtr) =>
            {
                MlnResourceTransform native = MlnResourceTransform.Create();
                native.Callback = MapLibreNativeCallbacks.ResourceTransformCallbackPtr;
                native.UserData = (nint)slot;
                native.ReleaseUserData = MapLibreNativeCallbacks.ReleaseTransformSlotCallbackPtr;
                return _api.RuntimeSetResourceTransform(_runtime, &native, compPtr, diagPtr);
            });
            if (st == MlnStatus.Ok)
            {
                Volatile.Write(ref _activeResourceTransformSlot, slot);
            }
            else
            {
                MapLibreNativeCallbacks.ReleaseTransformSlot((nint)slot);
            }
        }
    }

    private MlnStatus DispatchStartupTransform(string opName, NativeAsyncCommandDispatch dispatch)
    {
        int compSlot = MapLibreNativeCallbacks.AllocateCompletionSlot(_engineToken, result =>
        {
            if (result.Status != MlnStatus.Ok && result.Status != MlnStatus.Cancelled && Volatile.Read(ref _disposed) == 0)
            {
                EnqueueEvent(MapLibreEngineEventKind.Error, $"{opName} failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}");
            }
        });

        MlnCompletion comp = MlnCompletion.Create(MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr, (nint)compSlot);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus st;
        try
        {
            st = dispatch(&comp, &diag);
        }
        catch
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(compSlot);
            throw;
        }
        if (st != MlnStatus.Ok)
        {
            MapLibreNativeCallbacks.CancelCompletionSlot(compSlot);
            EnqueueEvent(MapLibreEngineEventKind.Error, $"{opName} dispatch failed ({st}): {diag.GetMessage()}");
        }

        return st;
    }

    private void DeactivateTransformSlotsOnDispose()
    {
        int oldHeader = Interlocked.Exchange(ref _activeHttpHeaderTransformSlot, 0);
        if (oldHeader != 0)
        {
            MapLibreNativeCallbacks.DeactivateTransformSlot(oldHeader);
        }

        int oldResource = Interlocked.Exchange(ref _activeResourceTransformSlot, 0);
        if (oldResource != 0)
        {
            MapLibreNativeCallbacks.DeactivateTransformSlot(oldResource);
        }
    }

    /// <inheritdoc />
    public Task SetHttpHeaderRulesAsync(IReadOnlyList<MapHttpHeaderRule> rules, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        MapLibreTier2Validation.ValidateHttpHeaderRules(rules, nameof(rules));
        if (rules.Count == 0)
        {
            return ClearHttpHeaderTransformAsync(ct);
        }

        return RunRuntimeTransformCommand(
            "mln_runtime_set_http_header_transform",
            (compPtr, diagPtr) =>
            {
                MlnStatus st = DispatchHttpHeaderRulesCore(rules, compPtr, diagPtr);
                if (st == MlnStatus.Ok)
                {
                    int oldSlot = Interlocked.Exchange(ref _activeHttpHeaderTransformSlot, 0);
                    if (oldSlot != 0)
                    {
                        MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                    }
                }

                return st;
            },
            ct);
    }

    /// <inheritdoc />
    public Task SetHttpHeaderTransformAsync(MapHttpHeaderTransformCallback callback, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(callback);

        return RunRuntimeTransformCommand(
            "mln_runtime_set_http_header_transform",
            (compPtr, diagPtr) =>
            {
                int newSlot = MapLibreNativeCallbacks.AllocateTransformSlot(_api, callback);
                MlnHttpHeaderTransform native = MlnHttpHeaderTransform.Create();
                native.Callback = MapLibreNativeCallbacks.HttpHeaderTransformCallbackPtr;
                native.UserData = (nint)newSlot;
                native.ReleaseUserData = MapLibreNativeCallbacks.ReleaseTransformSlotCallbackPtr;
                MlnStatus st = _api.RuntimeSetHttpHeaderTransform(_runtime, &native, compPtr, diagPtr);
                if (st != MlnStatus.Ok)
                {
                    // Per base.h:221-222, MapLibre never calls release_user_data on sync dispatch failure.
                    MapLibreNativeCallbacks.ReleaseTransformSlot((nint)newSlot);
                    return st;
                }

                int oldSlot = Interlocked.Exchange(ref _activeHttpHeaderTransformSlot, newSlot);
                if (oldSlot != 0)
                {
                    MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                }

                return st;
            },
            ct);
    }

    /// <inheritdoc />
    public Task ClearHttpHeaderTransformAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunRuntimeTransformCommand(
            "mln_runtime_clear_http_header_transform",
            (compPtr, diagPtr) =>
            {
                MlnStatus st = _api.RuntimeClearHttpHeaderTransform(_runtime, compPtr, diagPtr);
                if (st == MlnStatus.Ok)
                {
                    int oldSlot = Interlocked.Exchange(ref _activeHttpHeaderTransformSlot, 0);
                    if (oldSlot != 0)
                    {
                        MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                    }
                }

                return st;
            },
            ct);
    }

    /// <inheritdoc />
    public Task SetUrlQueryRulesAsync(IReadOnlyList<MapUrlQueryRule> rules, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        MapLibreTier2Validation.ValidateUrlQueryRules(rules, nameof(rules));
        if (rules.Count == 0)
        {
            return ClearUrlTransformAsync(ct);
        }

        return RunRuntimeTransformCommand(
            "mln_runtime_set_resource_transform",
            (compPtr, diagPtr) =>
            {
                MlnStatus st = DispatchUrlQueryRulesCore(rules, compPtr, diagPtr);
                if (st == MlnStatus.Ok)
                {
                    int oldSlot = Interlocked.Exchange(ref _activeResourceTransformSlot, 0);
                    if (oldSlot != 0)
                    {
                        MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                    }
                }

                return st;
            },
            ct);
    }

    /// <inheritdoc />
    public Task SetUrlTransformAsync(MapUrlTransformCallback callback, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(callback);

        return RunRuntimeTransformCommand(
            "mln_runtime_set_resource_transform",
            (compPtr, diagPtr) =>
            {
                int newSlot = MapLibreNativeCallbacks.AllocateTransformSlot(_api, callback);
                MlnResourceTransform native = MlnResourceTransform.Create();
                native.Callback = MapLibreNativeCallbacks.ResourceTransformCallbackPtr;
                native.UserData = (nint)newSlot;
                native.ReleaseUserData = MapLibreNativeCallbacks.ReleaseTransformSlotCallbackPtr;
                MlnStatus st = _api.RuntimeSetResourceTransform(_runtime, &native, compPtr, diagPtr);
                if (st != MlnStatus.Ok)
                {
                    MapLibreNativeCallbacks.ReleaseTransformSlot((nint)newSlot);
                    return st;
                }

                int oldSlot = Interlocked.Exchange(ref _activeResourceTransformSlot, newSlot);
                if (oldSlot != 0)
                {
                    MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                }

                return st;
            },
            ct);
    }

    /// <inheritdoc />
    public Task ClearUrlTransformAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        return RunRuntimeTransformCommand(
            "mln_runtime_clear_resource_transform",
            (compPtr, diagPtr) =>
            {
                MlnStatus st = _api.RuntimeClearResourceTransform(_runtime, compPtr, diagPtr);
                if (st == MlnStatus.Ok)
                {
                    int oldSlot = Interlocked.Exchange(ref _activeResourceTransformSlot, 0);
                    if (oldSlot != 0)
                    {
                        MapLibreNativeCallbacks.DeactivateTransformSlot(oldSlot);
                    }
                }

                return st;
            },
            ct);
    }

    private Task RunRuntimeTransformCommand(string opName, NativeAsyncCommandDispatch dispatch, CancellationToken ct) =>
        RunAsyncCommand(
            opName,
            (compPtr, diagPtr) =>
            {
                lock (_runtimeLock)
                {
                    if (Volatile.Read(ref _disposed) != 0 || _runtime == 0)
                    {
                        return MlnStatus.InvalidState;
                    }

                    return dispatch(compPtr, diagPtr);
                }
            },
            ct);

    private MlnStatus DispatchHttpHeaderRulesCore(
        IReadOnlyList<MapHttpHeaderRule> rules,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        int ruleCount = rules.Count;
        var nativeRules = new MlnHttpHeaderRule[ruleCount];
        var pinnedHandles = new List<GCHandle>(ruleCount * 4);
        try
        {
            for (int r = 0; r < ruleCount; r++)
            {
                MapHttpHeaderRule rule = rules[r];
                byte[] urlBytes = Encoding.UTF8.GetBytes(rule.UrlPattern);
                GCHandle urlHandle = GCHandle.Alloc(urlBytes, GCHandleType.Pinned);
                pinnedHandles.Add(urlHandle);

                int hCount = rule.Headers.Count;
                MlnHttpHeader* headersPtr = null;
                if (hCount > 0)
                {
                    var nativeHeaders = new MlnHttpHeader[hCount];
                    for (int h = 0; h < hCount; h++)
                    {
                        byte[] nameBytes = Encoding.UTF8.GetBytes(rule.Headers[h].Name);
                        byte[] valBytes = Encoding.UTF8.GetBytes(rule.Headers[h].Value);
                        GCHandle nameHandle = GCHandle.Alloc(nameBytes, GCHandleType.Pinned);
                        GCHandle valHandle = GCHandle.Alloc(valBytes, GCHandleType.Pinned);
                        pinnedHandles.Add(nameHandle);
                        pinnedHandles.Add(valHandle);
                        nativeHeaders[h] = new MlnHttpHeader
                        {
                            Name = MlnBufferView.FromPointer((byte*)nameHandle.AddrOfPinnedObject(), nameBytes.Length),
                            Value = MlnBufferView.FromPointer((byte*)valHandle.AddrOfPinnedObject(), valBytes.Length),
                        };
                    }

                    GCHandle arrHandle = GCHandle.Alloc(nativeHeaders, GCHandleType.Pinned);
                    pinnedHandles.Add(arrHandle);
                    headersPtr = (MlnHttpHeader*)arrHandle.AddrOfPinnedObject();
                }

                MlnHttpHeaderRule nr = MlnHttpHeaderRule.Create();
                nr.Kinds = (MlnResourceKindFlags)rule.Kinds;
                nr.Flags = rule.MatchMode == MapUrlMatchMode.Glob ? MlnUrlMatchFlags.Glob : MlnUrlMatchFlags.Exact;
                nr.Url = MlnBufferView.FromPointer((byte*)urlHandle.AddrOfPinnedObject(), urlBytes.Length);
                nr.Headers = headersPtr;
                nr.HeaderCount = (nuint)hCount;
                nativeRules[r] = nr;
            }

            fixed (MlnHttpHeaderRule* rulesPtr = nativeRules)
            {
                MlnHttpHeaderTransform transform = MlnHttpHeaderTransform.Create();
                transform.Rules = rulesPtr;
                transform.RuleCount = (nuint)ruleCount;
                return _api.RuntimeSetHttpHeaderTransform(_runtime, &transform, compPtr, diagPtr);
            }
        }
        finally
        {
            for (int i = 0; i < pinnedHandles.Count; i++)
            {
                if (pinnedHandles[i].IsAllocated)
                {
                    pinnedHandles[i].Free();
                }
            }
        }
    }

    private MlnStatus DispatchUrlQueryRulesCore(
        IReadOnlyList<MapUrlQueryRule> rules,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        int ruleCount = rules.Count;
        var nativeRules = new MlnResourceTransformRule[ruleCount];
        var pinnedHandles = new List<GCHandle>(ruleCount * 4);
        try
        {
            for (int r = 0; r < ruleCount; r++)
            {
                MapUrlQueryRule rule = rules[r];
                byte[] urlBytes = Encoding.UTF8.GetBytes(rule.UrlPattern);
                GCHandle urlHandle = GCHandle.Alloc(urlBytes, GCHandleType.Pinned);
                pinnedHandles.Add(urlHandle);

                int pCount = rule.Parameters.Count;
                MlnUrlQueryParameter* paramsPtr = null;
                if (pCount > 0)
                {
                    var nativeParams = new MlnUrlQueryParameter[pCount];
                    for (int p = 0; p < pCount; p++)
                    {
                        byte[] nameBytes = Encoding.UTF8.GetBytes(rule.Parameters[p].Name);
                        byte[] valBytes = Encoding.UTF8.GetBytes(rule.Parameters[p].Value);
                        GCHandle nameHandle = GCHandle.Alloc(nameBytes, GCHandleType.Pinned);
                        GCHandle valHandle = GCHandle.Alloc(valBytes, GCHandleType.Pinned);
                        pinnedHandles.Add(nameHandle);
                        pinnedHandles.Add(valHandle);
                        nativeParams[p] = new MlnUrlQueryParameter
                        {
                            Name = MlnBufferView.FromPointer((byte*)nameHandle.AddrOfPinnedObject(), nameBytes.Length),
                            Value = MlnBufferView.FromPointer((byte*)valHandle.AddrOfPinnedObject(), valBytes.Length),
                        };
                    }

                    GCHandle arrHandle = GCHandle.Alloc(nativeParams, GCHandleType.Pinned);
                    pinnedHandles.Add(arrHandle);
                    paramsPtr = (MlnUrlQueryParameter*)arrHandle.AddrOfPinnedObject();
                }

                MlnResourceTransformRule nr = MlnResourceTransformRule.Create();
                nr.Kinds = (MlnResourceKindFlags)rule.Kinds;
                nr.Flags = rule.MatchMode == MapUrlMatchMode.Glob ? MlnUrlMatchFlags.Glob : MlnUrlMatchFlags.Exact;
                nr.Url = MlnBufferView.FromPointer((byte*)urlHandle.AddrOfPinnedObject(), urlBytes.Length);
                nr.Parameters = paramsPtr;
                nr.ParameterCount = (nuint)pCount;
                nativeRules[r] = nr;
            }

            fixed (MlnResourceTransformRule* rulesPtr = nativeRules)
            {
                MlnResourceTransform transform = MlnResourceTransform.Create();
                transform.Rules = rulesPtr;
                transform.RuleCount = (nuint)ruleCount;
                return _api.RuntimeSetResourceTransform(_runtime, &transform, compPtr, diagPtr);
            }
        }
        finally
        {
            for (int i = 0; i < pinnedHandles.Count; i++)
            {
                if (pinnedHandles[i].IsAllocated)
                {
                    pinnedHandles[i].Free();
                }
            }
        }
    }
}
