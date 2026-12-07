using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.MapLibre.Native;

internal static unsafe partial class MapLibreNativeCallbacks
{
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
}
