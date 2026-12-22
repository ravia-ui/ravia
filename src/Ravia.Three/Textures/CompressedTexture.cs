// Ported from three.js r186 (src/textures/CompressedTexture.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10c F3a-3 K5/K11/K12): the level chain stays in one retained unmanaged buffer (ChainBytes) only
// until a renderer uploaded it, when its origin can be re-opened (asset or HTTP source); the renderer re-opens it after
// a purge or a device change. Not ported: the JavaScript `mipmaps` array (the chain is internal), `isCompressedTexture`.
using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>The GPU format of a <see cref="CompressedTexture"/>'s level chain.</summary>
public enum CompressedTextureFormat
{
    /// <summary>Uncompressed RGBA8 levels (a KTX2 RGBA8 file).</summary>
    Rgba8 = 0,

    /// <summary>ASTC 4×4 blocks (Apple GPUs, most Android GPUs).</summary>
    Astc4x4 = 1,

    /// <summary>BC7 blocks (desktop GPUs).</summary>
    Bc7 = 2,

    /// <summary>ETC2 RGBA8 blocks (Android and some Apple GPUs).</summary>
    Etc2Rgba8 = 3,
}

/// <summary>Why a <see cref="CompressedTexture"/> samples the 1 × 1 default instead of its levels.</summary>
public enum CompressedTextureFallback
{
    /// <summary>The levels are (or will be) uploaded.</summary>
    None = 0,

    /// <summary>The renderer's device cannot sample <see cref="CompressedTexture.CompressedFormat"/>.</summary>
    UnsupportedFormat = 1,

    /// <summary>The native engine predates compressed textures (a mismatched managed and native build).</summary>
    NativeMismatch = 2,

    /// <summary>Re-opening the source after a purge or device change failed or returned different bytes.</summary>
    ReopenFailed = 3,
}

/// <summary>
/// A texture whose image is a precompressed level chain (three.js <c>CompressedTexture</c>), created by
/// <c>KTX2Loader</c>. <see cref="LevelCount"/>, <see cref="CompressedFormat"/> and <see cref="FallbackReason"/> are
/// read-only; changing <see cref="Texture.ColorSpace"/> creates the other view of the same GPU texture without a
/// re-upload. <see cref="Texture.FlipY"/>, <see cref="Texture.GenerateMipmaps"/> and
/// <see cref="Texture.PremultiplyAlpha"/> do not apply (KTX2 files carry their own orientation and levels).
/// </summary>
/// <remarks>Not thread-safe: use it on the UI thread like the rest of the scene graph.</remarks>
public sealed class CompressedTexture : Texture
{
    internal CompressedTexture(CompressedChain chain)
        : base(new TextureImage(chain.Width, chain.Height))
    {
        Source.Compressed = chain;
        FlipY = false;
        GenerateMipmaps = false;
        ColorSpace = chain.Srgb ? ColorSpace.SRGB : ColorSpace.NoColorSpace;
        MinFilter = chain.Levels > 1 || chain.Format == ThreeAbi.TexRgba8
            ? ThreeConstants.LinearMipmapLinearFilter : ThreeConstants.LinearFilter;
    }

    // A clone: Copy shares the source, which may hold an ordinary image by now.
    private CompressedTexture()
    {
    }

    /// <summary>Resident mip levels: 1, the full chain, or the generated chain of an RGBA8 file without levels.</summary>
    public int LevelCount => Source.Compressed is { } c
        ? (c.Format == ThreeAbi.TexRgba8 ? MipLevels(c.Width, c.Height) : c.Levels) : 0;

    /// <summary>
    /// A Basis Universal texture loaded before the device was ready that is still to be transcoded once more for the
    /// device (<see cref="CompressedFormat"/> then changes from <see cref="CompressedTextureFormat.Rgba8"/>).
    /// </summary>
    public bool IsUpgrading => Source.Compressed is { } c && (c.UpgradePending || c.Retargeting);

    /// <summary>The format of the level chain (for a Basis Universal file, the format it was transcoded to).</summary>
    public CompressedTextureFormat CompressedFormat => Source.Compressed?.Format switch
    {
        ThreeAbi.TexAstc4x4 => CompressedTextureFormat.Astc4x4,
        ThreeAbi.TexBc7 => CompressedTextureFormat.Bc7,
        ThreeAbi.TexEtc2Rgba8 => CompressedTextureFormat.Etc2Rgba8,
        _ => CompressedTextureFormat.Rgba8,
    };

    /// <summary>Why the texture samples the default (<see cref="CompressedTextureFallback.None"/> while it uploads).</summary>
    public CompressedTextureFallback FallbackReason => Source.Compressed?.Fallback ?? CompressedTextureFallback.None;

    /// <summary>Returns a texture sharing this texture's <see cref="Texture.Source"/> (setup-time, allocates).</summary>
    public override Texture Clone() => new CompressedTexture().Copy(this);

    internal static int MipLevels(int width, int height) => 32 - int.LeadingZeroCount(Math.Max(width, height));
}

/// <summary>Re-opens a compressed chain from its original source (plan K12 recipe); implemented by the loader.</summary>
internal abstract class CompressedOrigin
{
    /// <summary>Starts re-reading the source; completes through <see cref="CompressedChain.Supply"/> on the owner thread.</summary>
    internal abstract void Reopen(CompressedChain chain);

    /// <summary>
    /// Transcodes a Basis chain again for <paramref name="mask"/> and delivers it through
    /// <see cref="CompressedChain.Retarget"/> on the owner thread (plan F3a-3 K8); an origin that cannot re-read keeps
    /// the current format.
    /// </summary>
    internal virtual void Retarget(CompressedChain chain, uint mask) => chain.RetargetFailed();
}

/// <summary>
/// The level chain of a <see cref="CompressedTexture"/>'s source: format, size and the retained bytes (charged to the
/// F3 retained partition) while no renderer holds them, or the re-open recipe once uploaded.
/// </summary>
internal sealed class CompressedChain(uint format, bool srgb, int width, int height, int levels, CompressedOrigin? origin)
{
    private readonly Lock _gate = new();
    private ChainBytes? _data;
    private long _charged;
    private List<WeakReference<WebGPURenderer>>? _waiters;

    // The renderer that asked for the bytes of the last re-open and has not uploaded them yet.
    private WeakReference<WebGPURenderer>? _wantedBy;
    private bool _closed;
    private long _retryAt;
    private int _deferred;
    private int _upgradeDeferred;
    private long _upgradeAt;

    /// <summary>The <c>TEX_*</c> format; changes only when a Basis chain is retargeted (owner thread).</summary>
    internal uint Format { get; private set; } = format;
    internal bool Srgb { get; } = srgb;
    internal int Width { get; } = width;
    internal int Height { get; } = height;

    /// <summary>Stored levels; changes with <see cref="Format"/>.</summary>
    internal int Levels { get; private set; } = levels;

    /// <summary>Transcoded from Basis Universal (the format follows the device, not the file).</summary>
    internal bool Transcoded { get; init; }

    /// <summary>Levels stored in the file (a Basis chain transcoded to RGBA8 keeps one level when the file has one).</summary>
    internal int FileLevels { get; init; } = levels;

    /// <summary>A Basis chain transcoded to RGBA8 before the device was ready: one retarget is still owed (plan K8).</summary>
    internal bool UpgradePending { get; set; }

    /// <summary>The device mask of the last retarget request.</summary>
    internal uint RetargetedFor { get; private set; }

    // Device masks a retarget was delivered for and failed for (one bit per mask of the four format bits), and the
    // formats every delivered mask can sample.
    private uint _delivered, _refused, _common = uint.MaxValue;

    /// <summary>
    /// The mask to transcode for on a device with <paramref name="mask"/>: its own, so it gets its best format, until
    /// a chain comes back to a mask it was already transcoded for. Then two devices share it, and only a format that
    /// every one of them samples (RGBA8 at worst) ends the exchange.
    /// </summary>
    internal uint RetargetMask(uint mask) => (_delivered & MaskBit(mask)) != 0 ? mask & _common : mask;

    /// <summary>Whether a retarget for <paramref name="mask"/> may be asked for: its last one did not fail for good.</summary>
    internal bool MayRetarget(uint mask) => (_refused & MaskBit(mask)) == 0;

    private static uint MaskBit(uint mask) => 1u << (int)(mask & 15);

    /// <summary>When a retarget refused by admission may be asked for again, else 0.</summary>
    internal long UpgradeWaitsUntil
    {
        get
        {
            lock (_gate) return UpgradePending && !_closed && Environment.TickCount64 < _upgradeAt ? _upgradeAt : 0;
        }
    }

    /// <summary>A retarget is in flight.</summary>
    internal bool Retargeting { get; private set; }
    internal CompressedOrigin? Origin { get; } = origin;
    internal long ContentHash { get; init; }
    internal CompressedTextureFallback Fallback { get; set; }
    internal bool Reopening { get; private set; }

    /// <summary>Incremented when new bytes arrive (renderers re-upload when it moves).</summary>
    internal int Generation { get; private set; }

    /// <summary>The retained bytes, if any (read on the owner thread).</summary>
    internal ChainBytes? Data
    {
        get
        {
            lock (_gate) return _data;
        }
    }

    /// <summary>Bytes counted in the retained partition (tests).</summary>
    internal long Charged
    {
        get
        {
            lock (_gate) return _charged;
        }
    }

    /// <summary>Takes ownership of <paramref name="data"/>, whose <paramref name="charge"/> is already reserved.</summary>
    internal void Supply(ChainBytes data, long charge)
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        lock (_gate)
        {
            Reopening = false;
            _deferred = 0;
            _retryAt = 0;
            if (_closed)
            {
                data.Dispose();
                Return(charge);
            }
            else
            {
                ReleaseLocked();
                _data = data;
                _charged = charge;
                // A re-opened chain is hash-verified identical: renderers holding it stay resident (no re-upload).
                if (Generation == 0) Generation = 1;
            }

            // Also after a close: a renderer re-opens one chain at a time, so another chain may be waiting for this one.
            waiters = TakeWaitersLocked();
        }

        Wake(waiters);
    }

    /// <summary>
    /// Asks the origin once for this chain in <paramref name="target"/>, the best format of <paramref name="mask"/>
    /// (plan F3a-3 K8). The resident chain keeps drawing until <see cref="Retarget"/> delivers.
    /// <paramref name="shared"/> replaces the mask to transcode for (<see cref="RetargetMask"/>).
    /// </summary>
    internal void RequestUpgrade(WebGPURenderer renderer, uint mask, uint target, uint? shared = null)
    {
        lock (_gate)
        {
            if (!UpgradePending || Retargeting || _closed || Environment.TickCount64 < _upgradeAt) return;
            UpgradePending = false;
            RetargetedFor = mask;
            if (target == Format || Origin is null) return;
            Retargeting = true;
            _ = AddWaiterLocked(renderer);
        }

        Origin.Retarget(this, shared ?? mask);
    }

    /// <summary>
    /// <paramref name="renderer"/> cannot sample the current format and found a retarget in flight: its end wakes this
    /// renderer too, to draw the new chain or to ask for its own format.
    /// </summary>
    internal void AwaitRetarget(WebGPURenderer? renderer)
    {
        if (renderer is null) return;
        lock (_gate)
        {
            if (Retargeting) _ = AddWaiterLocked(renderer);
        }
    }

    /// <summary>Lists <paramref name="renderer"/> once and returns its entry (allocation-free when it is listed).</summary>
    private WeakReference<WebGPURenderer> AddWaiterLocked(WebGPURenderer renderer)
    {
        _waiters ??= [];
        foreach (var weak in _waiters)
        {
            if (weak.TryGetTarget(out WebGPURenderer? known) && ReferenceEquals(known, renderer)) return weak;
        }

        var added = new WeakReference<WebGPURenderer>(renderer);
        _waiters.Add(added);
        return added;
    }

    /// <summary>Replaces the chain with a transcode in another format: a new generation, so every renderer uploads it.</summary>
    internal void Retarget(uint format, int levels, ChainBytes data, long charge)
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        lock (_gate)
        {
            if (_closed)
            {
                Retargeting = false;
                data.Dispose();
                Return(charge);
                return;
            }

            ReleaseLocked();
            _data = data;
            _charged = charge;
            Format = format;
            Levels = levels;
            Generation++;
            Retargeting = false;
            _upgradeDeferred = 0;
            _upgradeAt = 0;
            _delivered |= MaskBit(RetargetedFor);
            _common &= RetargetedFor;
            waiters = TakeWaitersLocked();
        }

        Wake(waiters);
    }

    /// <summary>
    /// A failed retarget keeps the current format (and its resident upload). The waiting renderers draw once more: one
    /// with another device mask may ask for its own format.
    /// </summary>
    internal void RetargetFailed(bool ownerThread = true)
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        lock (_gate)
        {
            Retargeting = false;
            _upgradeDeferred = 0;
            _upgradeAt = 0;
            _refused |= MaskBit(RetargetedFor);
            waiters = TakeWaitersLocked();
        }

        Wake(waiters, ownerThread);
    }

    /// <summary>
    /// The retarget could not get its memory grant: the chain keeps its format and asks again like a deferred re-open
    /// (<see cref="Deferred"/>: the same delays, and one wake-up per waiting renderer).
    /// </summary>
    internal void RetargetDeferred()
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        long retryAt;
        lock (_gate)
        {
            Retargeting = false;
            UpgradePending = true;
            _upgradeAt = retryAt = NextRetry(ref _upgradeDeferred);
            waiters = TakeWaitersLocked();
        }

        WakeAt(waiters, retryAt);
    }

    /// <summary>
    /// The renderers to wake. They stay listed while the chain's other read (re-open or retarget) is in flight: the caller
    /// then gets a copy, because it walks the list outside the lock.
    /// </summary>
    private List<WeakReference<WebGPURenderer>>? TakeWaitersLocked()
    {
        List<WeakReference<WebGPURenderer>>? waiters = _waiters;
        if (Reopening || Retargeting) return waiters is null ? null : [.. waiters];
        _waiters = null;
        return waiters;
    }

    /// <summary>Off the owner thread (the manager is gone) only the views are woken.</summary>
    private static void Wake(List<WeakReference<WebGPURenderer>>? waiters, bool ownerThread = true)
    {
        if (waiters is null) return;
        foreach (var weak in waiters)
        {
            if (!weak.TryGetTarget(out WebGPURenderer? renderer)) continue;
            if (ownerThread) renderer.RequestRedraw();
            else renderer.WakeFromAnyThread();
        }
    }

    /// <summary>
    /// The re-open failed: the texture keeps sampling the default. The waiting renderers draw once more, because they
    /// re-open one chain at a time and may hold back another. A re-open asked for in another <paramref name="format"/>
    /// than the chain has now is obsolete: its failure says nothing about the newer chain.
    /// </summary>
    internal void Failed(bool ownerThread, uint format)
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        lock (_gate)
        {
            Reopening = false;
            if (format == Format) Fallback = CompressedTextureFallback.ReopenFailed;
            waiters = TakeWaitersLocked();
        }

        Wake(waiters, ownerThread);
    }

    /// <summary>
    /// A re-open arrived in a format the chain no longer has (a retarget won the race): the next frame asks again, and
    /// is requested because another chain may be waiting for this one.
    /// </summary>
    internal void Stale()
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        lock (_gate)
        {
            Reopening = false;
            waiters = TakeWaitersLocked();
        }

        Wake(waiters);
    }

    /// <summary>
    /// The re-open could not get its memory grant (admission <c>Limit</c>), which is transient: the texture keeps the
    /// default and asks again after <see cref="RetryDelayMs"/>, doubled by every further refusal up to
    /// <see cref="MaxRetryDelayMs"/>. Each waiting renderer schedules one wake-up for it, so a static scene recovers by
    /// itself; a file that changed or can never fit is terminal (<see cref="Failed"/>).
    /// </summary>
    internal void Deferred()
    {
        List<WeakReference<WebGPURenderer>>? waiters;
        long retryAt;
        lock (_gate)
        {
            Reopening = false;
            _retryAt = retryAt = NextRetry(ref _deferred);
            Deferrals++;
            waiters = TakeWaitersLocked();
        }

        WakeAt(waiters, retryAt);
    }

    private static long NextRetry(ref int refusals)
    {
        long at = Environment.TickCount64 + Math.Min(MaxRetryDelayMs, RetryDelayMs << refusals);
        if (refusals < 16) refusals++;
        return at;
    }

    private static void WakeAt(List<WeakReference<WebGPURenderer>>? waiters, long retryAt)
    {
        if (waiters is null) return;
        foreach (var weak in waiters)
        {
            if (weak.TryGetTarget(out WebGPURenderer? renderer)) renderer.ReopenDeferred(retryAt);
        }
    }

    /// <summary>Delay between the first deferred re-open and the next attempt.</summary>
    internal const long RetryDelayMs = 250;

    /// <summary>Longest delay between two attempts while the memory stays taken.</summary>
    internal const long MaxRetryDelayMs = 8000;

    /// <summary>When this chain may ask again if it is waiting after a deferral, else 0.</summary>
    internal long WaitsUntil
    {
        get
        {
            lock (_gate)
            {
                bool waits = _retryAt != 0 && !Reopening && !_closed && _data is null &&
                    Fallback != CompressedTextureFallback.ReopenFailed && Environment.TickCount64 < _retryAt;
                return waits ? _retryAt : 0;
            }
        }
    }

    /// <summary>Re-opens deferred by a transient Limit (tests).</summary>
    internal int Deferrals { get; private set; }

    /// <summary>When a deferred re-open may be asked again (<see cref="Environment.TickCount64"/>; tests).</summary>
    internal long RetryAt
    {
        get
        {
            lock (_gate) return _retryAt;
        }
    }

    /// <summary>Lets the next request retry at once (tests).</summary>
    internal void RetryNow()
    {
        lock (_gate) _retryAt = _upgradeAt = 0;
    }

    /// <summary>
    /// A renderer committed the upload of generation <paramref name="generation"/>: a re-openable chain frees its CPU
    /// bytes (plan K12/Q7) unless newer bytes arrived meanwhile (a retarget between the submit and the commit).
    /// </summary>
    internal void Uploaded(int generation)
    {
        if (Origin is null) return;
        lock (_gate)
        {
            if (Generation != generation) return;
            _wantedBy = null;
            ReleaseLocked();
        }
    }

    /// <summary>
    /// The owner of the chain is gone (the glTF asset was disposed): frees the bytes and their charge now, and any
    /// re-open or retarget still in flight returns its charge on delivery instead of retaining it.
    /// </summary>
    internal void Close()
    {
        lock (_gate)
        {
            _closed = true;
            if (!Reopening) _waiters = null;
            ReleaseLocked();
        }
    }

    /// <summary>
    /// <paramref name="renderer"/> cannot sample the chain: frees its bytes, unless another live renderer asked for them
    /// and still has to upload them (freeing those would make it read the source again and again).
    /// </summary>
    internal void DropUnwanted(WebGPURenderer? renderer)
    {
        lock (_gate)
        {
            if (_wantedBy is { } wanted && wanted.TryGetTarget(out WebGPURenderer? other) && !ReferenceEquals(other, renderer) &&
                !other.IsDisposed)
            {
                return;
            }

            ReleaseLocked();
        }
    }

    /// <summary>Frees the retained bytes and their charge.</summary>
    internal void Drop()
    {
        lock (_gate) ReleaseLocked();
    }

    /// <summary>
    /// Asks the origin for the bytes again on behalf of <paramref name="renderer"/>; returns whether a re-open is (now)
    /// pending. A chain without origin, or one whose last re-open failed, cannot be re-opened.
    /// </summary>
    internal bool RequestReopen(WebGPURenderer? renderer)
    {
        lock (_gate)
        {
            if (Origin is null || _closed || Fallback == CompressedTextureFallback.ReopenFailed || _data is not null) return false;
            if (!Reopening && _retryAt != 0 && Environment.TickCount64 < _retryAt) return false;
            if (renderer is not null) _wantedBy = AddWaiterLocked(renderer);
            if (Reopening) return true;
            Reopening = true;
        }

        Origin.Reopen(this);
        return true;
    }

    private void ReleaseLocked()
    {
        _data?.Dispose();
        _data = null;
        if (_charged == 0) return;
        Return(_charged);
        _charged = 0;
    }

    /// <summary>Returns a retained charge to both partitions (mirrors the loader's reservation).</summary>
    internal static void Return(long bytes)
    {
        AssetWorker.Retained.Release(bytes);
        F3Admission.Assets.Release(bytes);
    }

    ~CompressedChain()
    {
        if (_charged == 0) return;
        try
        {
            Return(_charged);
        }
        catch (InvalidOperationException)
        {
            // A finalizer never throws: an underflow means the charge was already returned.
        }
    }
}
