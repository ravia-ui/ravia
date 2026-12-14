using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.WebGpu;

/// <summary>
/// Browser <see cref="IImageFetcher"/> decoding remote HTTP(S) and relative web asset URLs
/// via JS <c>fetch</c> → <c>createImageBitmap</c> and returning a compact 24-byte <c>"RVBM"</c>
/// descriptor inside <see cref="UnmanagedByteBuffer"/> (zero raw pixel copy across WASM).
/// Marshals <c>[JSImport]</c> calls onto the UI <see cref="SynchronizationContext"/> when invoked
/// from a background pthread worker under <c>WasmEnableThreads=true</c>.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebGpuImageFetcher : IImageFetcher
{
    private const string ModuleName = "ravia-webgpu";

    private readonly SynchronizationContext? _uiContext;
    private readonly int _uiThreadId;

    /// <summary>Creates a <see cref="BrowserWebGpuImageFetcher"/> capturing the active UI thread context.</summary>
    public BrowserWebGpuImageFetcher()
    {
        _uiContext = SynchronizationContext.Current;
        _uiThreadId = Environment.CurrentManagedThreadId;
    }

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        if (ct.IsCancellationRequested ||
            source.Kind is not (ImageSourceKind.Uri or ImageSourceKind.File) ||
            string.IsNullOrWhiteSpace(source.Location))
        {
            return null;
        }

        string url = source.Location;
        string? rawDescriptor = await InvokeFetchOnUiThreadAsync(url, maxBytes, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(rawDescriptor))
        {
            return null;
        }

        if (!TryParseDescriptorString(
                rawDescriptor,
                out uint stagingId,
                out uint natW,
                out uint natH,
                out uint decW,
                out uint decH))
        {
            return null;
        }

        if (ct.IsCancellationRequested)
        {
            ReleaseStagedBitmapOnUiThread(stagingId);
            return null;
        }

        var buffer = new UnmanagedByteBuffer(WebGpuImageTable.DecodedBitmapDescriptorBytes);
        Span<byte> descBytes = stackalloc byte[WebGpuImageTable.DecodedBitmapDescriptorBytes];
        WebGpuImageTable.WriteDecodedBitmapDescriptor(descBytes, stagingId, natW, natH, decW, decH);
        if (!buffer.TryAppend(descBytes, WebGpuImageTable.DecodedBitmapDescriptorBytes))
        {
            buffer.Dispose();
            ReleaseStagedBitmapOnUiThread(stagingId);
            return null;
        }

        return buffer;
    }

    private Task<string?> InvokeFetchOnUiThreadAsync(string url, int maxBytes, CancellationToken ct)
    {
        if (Environment.CurrentManagedThreadId == _uiThreadId || _uiContext is null)
        {
            return FetchAndDecodeImageJs(url, maxBytes);
        }

        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(
            static state =>
            {
                var (targetUrl, limit, token, completion) =
                    ((string, int, CancellationToken, TaskCompletionSource<string?>))state!;
                if (token.IsCancellationRequested)
                {
                    completion.TrySetResult(null);
                    return;
                }

                _ = FetchAndForwardAsync(targetUrl, limit, completion);
            },
            (url, maxBytes, ct, tcs));
        return tcs.Task;
    }

    private static async Task FetchAndForwardAsync(string url, int maxBytes, TaskCompletionSource<string?> tcs)
    {
        try
        {
            string? result = await FetchAndDecodeImageJs(url, maxBytes).ConfigureAwait(false);
            tcs.TrySetResult(result);
        }
        catch
        {
            tcs.TrySetResult(null);
        }
    }

    /// <summary>Parses a pipe-delimited <c>"stagingId|natW|natH|decW|decH"</c> response from JS.</summary>
    internal static bool TryParseDescriptorString(
        ReadOnlySpan<char> raw,
        out uint stagingId,
        out uint natW,
        out uint natH,
        out uint decW,
        out uint decH)
    {
        stagingId = natW = natH = decW = decH = 0u;
        Span<uint> parts = stackalloc uint[5];
        int idx = 0;
        int start = 0;
        for (int i = 0; i <= raw.Length && idx < 5; i++)
        {
            if (i == raw.Length || raw[i] == '|')
            {
                if (!uint.TryParse(raw[start..i], out parts[idx]))
                {
                    return false;
                }

                idx++;
                start = i + 1;
            }
        }

        if (idx != 5 || parts[0] == 0 || parts[1] == 0 || parts[2] == 0)
        {
            return false;
        }

        stagingId = parts[0];
        natW = parts[1];
        natH = parts[2];
        decW = parts[3] > 0 ? parts[3] : natW;
        decH = parts[4] > 0 ? parts[4] : natH;
        return true;
    }

    private void ReleaseStagedBitmapOnUiThread(uint stagingId)
    {
        if (stagingId == 0)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId == _uiThreadId || _uiContext is null)
        {
            ReleaseStagedBitmapJs(unchecked((int)stagingId));
            return;
        }

        _uiContext.Post(
            static state => ReleaseStagedBitmapJs((int)state!),
            unchecked((int)stagingId));
    }

    [JSImport("fetchAndDecodeImage", ModuleName)]
    private static partial Task<string?> FetchAndDecodeImageJs(string url, int maxBytes);

    [JSImport("releaseStagedBitmap", ModuleName)]
    private static partial void ReleaseStagedBitmapJs(int stagingBitmapId);
}
