// Ported from three.js r186 (examples/jsm/loaders/KTX2Loader.js: detectSupport, load), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10c F3a-3): precompressed KTX2 (ASTC 4×4, BC7, ETC2 RGBA8, RGBA8) and Basis Universal (ETC1S/
// BasisLZ, UASTC raw or Zstd, step 3b). No transcoder workers: the native asset worker validates and repacks a
// precompressed file, or transcodes a Basis file to the first of ASTC 4×4, BC7, ETC2 RGBA8 the device samples (RGBA8
// before the device is ready, then once more for the device); the renderer uploads the chain as is.
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>A KTX2 load failed: <see cref="Code"/> is stable (Malformed, Unsupported, Limit, MissingAsset, HttpDisabled, HttpFailure, LoadFailed, Timeout, InvalidSource, NativeFailure).</summary>
public sealed class Ktx2LoadException : Exception
{
    internal Ktx2LoadException(string code, string location, string pointer = "")
        : base($"KTX2 load failed ({code}) at {location}{pointer}.")
    {
        Code = code;
        Location = location;
        Pointer = pointer;
    }

    /// <summary>Stable failure category.</summary>
    public string Code { get; }

    /// <summary>Sanitized source location.</summary>
    public string Location { get; }

    /// <summary>The KTX2 field that failed validation (for example <c>/levelIndex</c>), when known.</summary>
    public string Pointer { get; }
}

/// <summary>
/// Loads KTX2 textures (three.js <c>KTX2Loader</c>): precompressed ASTC 4×4, BC7, ETC2 RGBA8 and RGBA8 files without
/// supercompression, and Basis Universal files (ETC1S/BasisLZ, UASTC raw or Zstandard), which are transcoded to the
/// first of ASTC 4×4, BC7 and ETC2 RGBA8 the device samples, else RGBA8. Call <see cref="DetectSupport"/> with the renderer that draws the textures; it is
/// safe before the device is ready, when the format decision moves to the first render (a Basis file draws as RGBA8
/// until its device format is transcoded). A texture whose format the
/// device cannot sample keeps sampling the 1 × 1 default (<see cref="CompressedTexture.FallbackReason"/>).
/// Sources: <c>asset://package/path</c> through the <see cref="ModelAssetOpen"/> callback, or http(s) when an
/// <see cref="HttpClient"/> is given. A loaded chain stays in CPU memory only until a renderer uploaded it; after a
/// purge or device change the renderer re-opens the source (a source whose bytes changed fails closed).
/// </summary>
/// <remarks>Use on the loading manager's owner thread.</remarks>
public sealed class KTX2Loader
{
    private readonly LoadingManager _manager;
    private readonly GltfTransport _transport;
    private WeakReference<WebGPURenderer>? _renderer;

    /// <summary>Creates a loader reading through <paramref name="assets"/> and, if given, <paramref name="http"/>.</summary>
    public KTX2Loader(ModelAssetOpen assets, LoadingManager manager, HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
        _transport = new GltfTransport(assets, http);
    }

    /// <summary>Uses the sampling capabilities of <paramref name="renderer"/> (three.js <c>detectSupport</c>); never fails.</summary>
    /// <returns>This loader.</returns>
    public KTX2Loader DetectSupport(WebGPURenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _renderer = new WeakReference<WebGPURenderer>(renderer);
        return this;
    }

    /// <summary>The capability mask for op 10: the device's when known, else pre-ready (plan K8).</summary>
    internal uint Mask
    {
        get
        {
            if (_renderer?.TryGetTarget(out WebGPURenderer? r) == true && r.DeviceReady && !r.AssetCapsMismatch)
                return r.AssetMask & Ktx2Job.AllFormats;
            return Ktx2Job.PreReady | Ktx2Job.AllFormats;
        }
    }

    /// <summary>Loads <paramref name="url"/> as a <see cref="CompressedTexture"/>.</summary>
    /// <exception cref="Ktx2LoadException">The file is missing, malformed, unsupported or over the limits.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> or the manager stopped.</exception>
    public async Task<CompressedTexture> LoadAsync(string url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        _manager.CheckOwner();
        ModelAddress address;
        try
        {
            address = ModelAddress.Resolve(url);
        }
        catch (GltfLoadException error)
        {
            throw new Ktx2LoadException(error.Code, "<invalid>");
        }

        uint mask = Mask;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _manager.Lifetime);
        var recipe = new Recipe(this, address);
        // Precompressed files validate for every format (the renderer decides at submit, so a later device with the
        // format can use it); a Basis file is transcoded for the mask now (RGBA8 before the device is ready, plan K8).
        Ktx2Result result = await Task.Run(() => ReadAsync(address, Ktx2Job.AnyPrecompressed | mask, stop.Token), stop.Token)
            .ConfigureAwait(true);
        recipe.Bind(result);
        var texture = new CompressedTexture(result.ToChain(recipe)) { Name = address.Path };
        if ((mask & Ktx2Job.PreReady) == 0 && (ResourceTracker.CapabilityBit(result.Format) & mask) == 0)
        {
            // Not sampleable here: free the bytes now, a later device with the format re-opens the source.
            texture.Source.Compressed!.Drop();
        }

        return texture;
    }

    /// <summary>Reads and converts one file; failures carry the public codes.</summary>
    private async Task<Ktx2Result> ReadAsync(ModelAddress address, uint mask, CancellationToken token)
    {
        try
        {
            return await ConvertAsync(address, mask, token).ConfigureAwait(false);
        }
        catch (GltfLoadException error)
        {
            throw new Ktx2LoadException(error.Code, address.Location);
        }
        catch (AssetFailure error) when (!token.IsCancellationRequested)
        {
            throw Failure(error, address.Location);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested(); // A cancelled read may break its stream first.
            // A connection that failed or broke while reading, or an asset stream that did (GLTFLoader's LoadFailed).
            throw new Ktx2LoadException(address.Remote is null ? "LoadFailed" : "HttpFailure", address.Location);
        }
    }

    /// <summary>Reads and converts one file on the serialized asset worker; an admission limit stays an <see cref="AssetFailure"/>.</summary>
    private async Task<Ktx2Result> ConvertAsync(ModelAddress address, uint mask, CancellationToken token)
    {
        await AssetWorker.Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var worker = new AssetWorker(token);
            int length = await _transport.ReadAsync(address, worker.Buffer, static _ => { }, token).ConfigureAwait(false);
            return Ktx2Job.Run(worker, length, mask);
        }
        finally
        {
            AssetWorker.Worker.Release();
        }
    }

    /// <summary>Maps a native status to the stable codes; the diagnostic's pointer is kept.</summary>
    internal static Ktx2LoadException Failure(AssetFailure error, string location)
    {
        string code = error.Status switch { 3 => "Malformed", 4 => "Unsupported", 5 => "Limit", _ => "NativeFailure" };
        string pointer = string.Empty;
        int at = error.Message.IndexOf("\"pointer\":\"", StringComparison.Ordinal);
        if (at >= 0)
        {
            at += 11;
            int end = error.Message.IndexOf('"', at);
            if (end > at && end - at <= 64) pointer = error.Message[at..end];
        }

        return new Ktx2LoadException(code, location, pointer);
    }

    /// <summary>The renderer of <see cref="DetectSupport"/>, while it lives.</summary>
    internal WebGPURenderer? Renderer => _renderer?.TryGetTarget(out WebGPURenderer? renderer) == true ? renderer : null;

    /// <summary>The loader's manager (owner-thread delivery of re-opens and retargets).</summary>
    internal LoadingManager Manager => _manager;

    /// <summary>Re-opens an uploaded chain from its file source (plan K12/Q7 recipe): same length and hash, or it fails.</summary>
    private sealed class Recipe(KTX2Loader loader, ModelAddress address) : Ktx2Origin(loader)
    {
        private protected override Task<Ktx2Result> ReadAsync(uint mask, CancellationToken token) =>
            Loader.ConvertAsync(address, mask, token);
    }
}
