// Ravia addition (plan m10b F2b D7/D9): three.js decodes images in the browser; Ravia fetches the encoded bytes and
// decodes them on a worker with the engine's ravia_image_decode_fit, keeping the pixels native.
using System.Collections.Concurrent;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Process-wide image decoding for <see cref="TextureLoader"/> (plan m10b F2b D7/D9): at most
/// <see cref="MaxInFlight"/> decodes run at once, and a decode waits while the live decoded bytes exceed
/// <see cref="PendingBytesCap"/> (unclaimed images are freed first, oldest first). Results are applied on the UI thread
/// only: through the <see cref="SynchronizationContext"/> captured when the load started (when it runs the callback on
/// that thread), otherwise from a completion queue drained at the start of every <see cref="WebGPURenderer.Render"/>.
/// </summary>
/// <remarks>
/// Also owns the decoded-image lifetime rules of D9: a renderer that staged a decoded image claims it until its next
/// non-deferred submit; the image is freed once every claimant uploaded it, when nobody staged it for
/// <see cref="TextureBudget.IdleRenders"/> renders, on an over-budget skip, and at memory pressure when unclaimed.
/// Everything except the worker body runs on the UI thread.
/// </remarks>
internal static partial class DecodeScheduler
{
    /// <summary>Most decodes running at once in the process.</summary>
    internal const int MaxInFlight = 2;

    /// <summary>Largest encoded payload fetched (the native decode cap, 128 MiB).</summary>
    internal const int MaxEncodedBytes = 128 * 1024 * 1024;

    private const long MiB = 1024 * 1024;

    private static readonly Lock s_lock = new();
    private static readonly Queue<DecodeJob> s_queue = new();
    private static readonly ConcurrentQueue<DecodeJob> s_completions = new();
    private static readonly List<WeakReference<TextureSource>> s_decoded = [];
    private static readonly List<WeakReference<TextureSource>> s_failed = [];
    private static int s_inFlight;
    private static int s_peakInFlight;
    private static bool s_batch;
    private static long s_incoming;

    private static readonly LinkedList<Loaders.GltfImageOrigin> s_recoveries = new();
    private static Loaders.GltfImageOrigin? s_recovery;
    private static bool s_ordinaryTurn;

    internal static void QueueRecovery(Loaders.GltfImageOrigin origin)
    {
        lock (s_lock) s_recoveries.AddLast(origin.Ticket);
        StartQueued();
    }

    internal static bool RemoveRecovery(Loaders.GltfImageOrigin origin)
    {
        lock (s_lock)
        {
            if (origin.Ticket.List is null) return false;
            s_recoveries.Remove(origin.Ticket);
            return true;
        }
    }

    internal static void FinishRecovery(Loaders.GltfImageOrigin origin)
    {
        lock (s_lock)
        {
            if (ReferenceEquals(s_recovery, origin)) s_recovery = null;
            s_ordinaryTurn = true;
        }

        StartQueued();
        SignalRoom();
    }

    internal static void PublishImported(TextureSource source)
    {
        source.LastClaimRender = TextureBudget.RenderCounter;
        TrackDecoded(source);
        source.Imported?.NotifyWaiters(redraw: false);
    }

    // Imports can be published and released repeatedly without a render sweep.
    private static void TrackDecoded(TextureSource source)
    {
        s_decoded.RemoveAll(static weak => !weak.TryGetTarget(out TextureSource? value) || !value.HasPixels);
        if (!ContainsSource(source))
        {
            s_decoded.Add(new WeakReference<TextureSource>(source));
        }

        SignalRoom();
    }

    internal static int BeginBatch(long bytes, Loaders.GltfImageOrigin? recovery, Loaders.GltfImageStorage storage)
    {
        lock (s_lock)
        {
            if (storage.Faulted) return 7;
            if (!ReferenceEquals(recovery, s_recovery) || s_inFlight != 0 || !FitsPending(bytes))
                return 5;
            s_inFlight = 1;
            s_peakInFlight = Math.Max(1, s_peakInFlight);
            s_batch = true;
            s_incoming = bytes;
            return 0;
        }
    }

    internal static bool Adopt(DecodedImageHandle image, nint pointer, long charge, Loaders.GltfImageStorage storage)
    {
        lock (s_lock)
        {
            if (!s_batch || s_incoming < image.ByteCount) return false;
            image.Adopt(pointer, charge, storage);
            s_incoming -= image.ByteCount;
            return true;
        }
    }

    internal static void EndBatch()
    {
        lock (s_lock)
        {
            s_batch = false;
            s_incoming = 0;
            s_inFlight = 0;
        }

        StartQueued();
        SignalRoom();
    }

    private static int s_pumpRequested;

    static DecodeScheduler() => DecodedImageHandle.Released = static () =>
    {
        StartQueued();
        SignalRoom();
    };

    /// <summary>Live decoded bytes above which a decode waits (64 MiB desktop, 32 MiB mobile).</summary>
    internal static long PendingBytesCap { get; set; } = (WebGPURenderer.IsMobilePlatform ? 32 : 64) * MiB;

    /// <summary>Longest decoded edge (4096 desktop, 2048 mobile); larger images are downscaled by the decoder.</summary>
    internal static uint MaxDecodeEdge { get; set; } = WebGPURenderer.IsMobilePlatform ? 2048u : 4096u;

    /// <summary>UI-thread decoded registrations, including stale weak entries (tests).</summary>
    internal static int TrackedSources => s_decoded.Count;

    /// <summary>Decodes running now (tests).</summary>
    internal static int InFlight
    {
        get
        {
            lock (s_lock)
            {
                return s_inFlight;
            }
        }
    }

    /// <summary>Most decodes that ever ran at once (tests; reset with <see cref="ResetPeak"/>).</summary>
    internal static int PeakInFlight => Volatile.Read(ref s_peakInFlight);

    /// <summary>Decodes waiting for a slot or the pending-bytes gate (tests).</summary>
    internal static int Queued
    {
        get
        {
            lock (s_lock)
            {
                return s_queue.Count;
            }
        }
    }

    /// <summary>Whether nothing is queued, running or waiting to be applied (tests).</summary>
    internal static bool IsIdle
    {
        get
        {
            lock (s_lock)
            {
                return s_queue.Count == 0 && s_inFlight == 0 && s_completions.IsEmpty && s_recovery is null && s_recoveries.Count == 0;
            }
        }
    }

    /// <summary>Resets <see cref="PeakInFlight"/> (tests).</summary>
    internal static void ResetPeak()
    {
        lock (s_lock)
        {
            s_peakInFlight = s_inFlight;
        }
    }

    /// <summary>Queues a decode (UI thread): the source becomes <c>Loading</c> (first load) or <c>Reloading</c>.</summary>
    internal static void Enqueue(DecodeJob job)
    {
        EnqueueLoad(job);
        Pump();
    }

    /// <summary>
    /// Queues the decode of a new loader texture (<see cref="TextureLoader"/>; any thread): only the queue (locked)
    /// and the job's own, not yet shared, source are touched, and a decode starts when a slot and the gate allow.
    /// Freeing unclaimed images for a blocked gate is UI-thread work: it is requested from the loading context (when
    /// there is one) and runs at the next <see cref="DrainCompletions"/> (every render).
    /// </summary>
    internal static void EnqueueLoad(DecodeJob job)
    {
        job.Serial = ++job.Source.LoadSerial;
        job.Source.LoadState = job.Source.Data is null ? TextureLoadState.Loading : TextureLoadState.Reloading;
        lock (s_lock)
        {
            s_queue.Enqueue(job);
        }

        if (job.Token.IsCancellationRequested)
        {
            CancelQueued(job);
            job.Registration.Dispose();
            return;
        }

        StartQueued();
        if (!IsGateBlocked())
        {
            return;
        }

        // The pending-bytes gate blocks it: freeing unclaimed images is UI-thread work. Ask the UI thread for it, through
        // the loading context when there is one, and in any case at the next drain (every render, every test wait).
        Volatile.Write(ref s_pumpRequested, 1);
        job.Context?.Post(static state => DrainOnLoadThread((DecodeJob)state!), job);
    }

    /// <summary>Whether a blocked gate asked the UI thread to free unclaimed images (tests).</summary>
    internal static bool PumpRequested => Volatile.Read(ref s_pumpRequested) != 0;

    /// <summary>
    /// The loading context's callback for a blocked gate: drains only on the loading (UI) thread. A context that runs
    /// callbacks elsewhere (a thread pool context) leaves it to the next render's drain (<c>s_pumpRequested</c> stays set).
    /// </summary>
    internal static void DrainOnLoadThread(DecodeJob job)
    {
        if (Environment.CurrentManagedThreadId == job.LoadThread)
        {
            DrainCompletions();
        }
    }

    private static bool IsGateBlocked()
    {
        lock (s_lock)
        {
            return s_queue.Count > 0 && s_inFlight < MaxInFlight && !GateOpen();
        }
    }

    /// <summary>
    /// A <c>LoadAsync</c> token was cancelled (any thread): a job still queued is removed and its task cancelled at
    /// once; a running one is cancelled when it finishes (<see cref="Apply"/> frees its result).
    /// </summary>
    internal static void CancelQueued(DecodeJob job)
    {
        bool removed = false;
        lock (s_lock)
        {
            for (int i = 0, n = s_queue.Count; i < n; i++)
            {
                DecodeJob queued = s_queue.Dequeue();
                if (ReferenceEquals(queued, job))
                {
                    removed = true;
                }
                else
                {
                    s_queue.Enqueue(queued);
                }
            }
        }

        if (removed)
        {
            // The source belongs to the cancelled task's texture only (never returned): no other thread uses it.
            job.Source.LoadState = TextureLoadState.Unloaded;
            _ = job.Completion?.TrySetCanceled(job.Token);
            job.TypedCompletion?.Cancel(job.Token);
        }
    }

    /// <summary>
    /// Start of every render (UI thread): applies finished decodes, frees decoded images nobody staged for
    /// <see cref="TextureBudget.IdleRenders"/> renders and starts waiting decodes. Allocation-free when idle.
    /// </summary>
    internal static void OnRender()
    {
        DrainCompletions();
        SweepStale();
        Pump();
    }

    /// <summary>Applies every finished decode queued for the UI thread (UI thread).</summary>
    internal static void DrainCompletions()
    {
        while (s_completions.TryDequeue(out DecodeJob? job))
        {
            Apply(job);
        }

        if (Interlocked.Exchange(ref s_pumpRequested, 0) != 0)
        {
            Pump();
        }
    }

    /// <summary>
    /// A renderer drew a loader texture without usable pixels (UI thread): records it for the texture-ready event and
    /// starts a (re-)fetch unless one is running or the last one failed.
    /// </summary>
    internal static void Request(TextureSource source, WebGPURenderer? renderer,
        LinkedListNode<WeakReference<WebGPURenderer>>? waiter = null)
    {
        if (source.Imported is { } originImage)
        {
            originImage.Request(waiter ?? renderer?.Tracker.ImageWaiter);
            return;
        }

        AddWaiter(source, renderer);

        if (source.LoadState is TextureLoadState.Loading or TextureLoadState.Reloading or TextureLoadState.Failed ||
            source.Origin is not { } origin)
        {
            return;
        }

        Enqueue(new DecodeJob(source, origin, source.EnvironmentDecode?.Fetcher ?? source.Loader?.Fetcher, CancellationToken.None));
    }

    /// <summary>A renderer staged the decoded image of <paramref name="source"/> (D9 pending-renderer set).</summary>
    internal static void Claim(TextureSource source, ResourceTracker tracker)
    {
        // Imported views can independently defer in the same renderer.
        if (source.Imported is not null)
        {
            source.ImportedClaims++;
            source.LastClaimRender = TextureBudget.RenderCounter;
            return;
        }

        List<ResourceTracker> pending = source.PendingRenderers ??= [];
        if (!pending.Contains(tracker))
        {
            pending.Add(tracker);
        }

        source.LastClaimRender = TextureBudget.RenderCounter;
    }

    /// <summary>A claimant's submit consumed the decoded image: freed once nobody else waits for it.</summary>
    internal static void Uploaded(TextureSource source, ResourceTracker tracker)
    {
        source.UploadedOnce = true;
        Unclaim(source, tracker);
    }

    /// <summary>
    /// Removes a claim (upload done, or the renderer was disposed) and frees the image when it was the last one. When no
    /// renderer ever uploaded it (its only claimant was disposed), the source returns to <c>Unloaded</c>, so the next
    /// renderer drawing it re-fetches.
    /// </summary>
    internal static void Unclaim(TextureSource source, ResourceTracker tracker)
    {
        if (source.Imported is not null)
        {
            if (source.ImportedClaims > 0 && --source.ImportedClaims == 0)
                FreeDecoded(source, unload: !source.UploadedOnce);
            return;
        }

        if (source.PendingRenderers is not { } pending || !pending.Remove(tracker))
        {
            return;
        }

        if (pending.Count == 0)
        {
            FreeDecoded(source, unload: !source.UploadedOnce);
        }
    }

    /// <summary>
    /// Frees the decoded image of <paramref name="source"/>. With <paramref name="unload"/> the source returns to
    /// <c>Unloaded</c> (re-fetch + re-decode on its next draw), otherwise it stays <c>Ready</c> (its GPU copies stand).
    /// </summary>
    internal static void FreeDecoded(TextureSource source, bool unload)
    {
        if (source.ImportedClaims != 0) return;
        DecodedImageHandle? handle = source.DecodedImage;
        source.DecodedImage = null;
        EnvironmentPixels? pixels = source.EnvironmentPixels;
        source.EnvironmentPixels = null;
        pixels?.Dispose();
        source.PendingRenderers?.Clear();
        handle?.Dispose();
        if (unload && source.LoadState == TextureLoadState.Ready)
        {
            source.LoadState = TextureLoadState.Unloaded;
        }
    }

    /// <summary>Memory warning/critical (plan D9): frees every decoded image no renderer has claimed.</summary>
    internal static int ReleaseUnclaimed()
    {
        int freed = 0;
        for (int i = s_decoded.Count - 1; i >= 0; i--)
        {
            if (s_decoded[i].TryGetTarget(out TextureSource? source) && source.HasPixels &&
                !source.HasClaims)
            {
                FreeDecoded(source, unload: true);
                freed++;
            }

            if (source?.HasPixels != true)
            {
                s_decoded.RemoveAt(i);
            }
        }

        return freed;
    }

    /// <summary>
    /// The app became active again (plan D10): sources whose fetch failed return to <c>Unloaded</c>, so their next draw
    /// retries once, and every renderer that drew one of them is asked to redraw (UI thread). Returns how many.
    /// </summary>
    internal static int RetryFailed()
    {
        int count = 0;
        foreach (WeakReference<TextureSource> weak in s_failed)
        {
            if (weak.TryGetTarget(out TextureSource? source) && source.LoadState == TextureLoadState.Failed)
            {
                source.LoadState = TextureLoadState.Unloaded;
                count++;
                if (TakeWaiters(source) is { } waiters)
                {
                    foreach (WeakReference<WebGPURenderer> w in waiters)
                    {
                        if (w.TryGetTarget(out WebGPURenderer? renderer))
                        {
                            renderer.RequestRedraw();
                        }
                    }
                }
            }
        }

        s_failed.Clear();
        return count + Loaders.GltfImageOrigin.RetryFailed();
    }

    /// <summary>Runs on a worker: fetches the encoded bytes and decodes them, then hands the job to the UI thread.</summary>
    internal static async Task RunAsync(DecodeJob job)
    {
        try
        {
            if (job.Recipe is { } recipe)
            {
                job.DecodedEnvironment = await recipe.ReadAsync(job.Token).ConfigureAwait(false);
                job.DecodeThread = Environment.CurrentManagedThreadId;
                return;
            }

            using UnmanagedByteBuffer buffer = await ImageBytesReader.ReadAsync(job.Origin, job.Fetcher, MaxEncodedBytes, job.Token)
                .ConfigureAwait(false);
            job.Token.ThrowIfCancellationRequested();
            job.DecodeThread = Environment.CurrentManagedThreadId;
            job.Result = Decode(buffer, MaxDecodeEdge, out RaviaThreeDecodedImageInfo info);
            job.Info = info;
        }
        catch (Exception ex)
        {
            job.Error = ex;
        }
        finally
        {
            lock (s_lock)
            {
                s_inFlight--;
            }

            StartQueued();
            SignalRoom();
            Complete(job);
        }
    }

    internal static unsafe DecodedImageHandle Decode(UnmanagedByteBuffer buffer, uint maxEdge, out RaviaThreeDecodedImageInfo info)
    {
        nint decoded = 0;
        RaviaThreeDecodedImageInfo meta = default;
        uint maxWidth = 0;
        uint maxHeight = 0;
        if (LooksLikeSvg(buffer.WrittenSpan))
        {
            // The decoder fits vector images to the box (it scales them up); a browser <img> (r186) rasterises an SVG
            // at its intrinsic size. Probe the intrinsic size with a 1 × 1 box, then rasterise at that size.
            if (ThreeNative.ImageDecodeFit(buffer.Pointer, (nuint)buffer.Length, 1, 1, 0, 0, &decoded, &meta) == ThreeNativeStatus.Ok)
            {
                maxWidth = meta.NaturalWidth;
                maxHeight = meta.NaturalHeight;
            }

            _ = ThreeNative.DecodedImageFree(decoded);
            decoded = 0;
        }

        ThreeNativeStatus status = ThreeNative.ImageDecodeFit(buffer.Pointer, (nuint)buffer.Length, maxWidth, maxHeight, maxEdge, 0, &decoded, &meta);
        info = meta;
        if (status != ThreeNativeStatus.Ok || decoded == 0)
        {
            _ = ThreeNative.DecodedImageFree(decoded);
            throw new InvalidDataException($"The image could not be decoded (native status {(uint)status}).");
        }

        return new DecodedImageHandle(decoded, (int)meta.DecodedWidth, (int)meta.DecodedHeight);
    }

    /// <summary>Whether the payload is SVG markup (first non-whitespace byte after an optional UTF-8 BOM is <c>&lt;</c>).</summary>
    private static bool LooksLikeSvg(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            bytes = bytes[3..];
        }

        bytes = bytes.TrimStart((ReadOnlySpan<byte>)[(byte)' ', (byte)'\t', (byte)'\r', (byte)'\n']);
        return !bytes.IsEmpty && bytes[0] == (byte)'<';
    }

    /// <summary>Hands a finished job to the UI thread.</summary>
    private static void Complete(DecodeJob job)
    {
        if (job.Context is { } context)
        {
            context.Post(
                static state =>
                {
                    var j = (DecodeJob)state!;
                    if (Environment.CurrentManagedThreadId == j.LoadThread)
                    {
                        Apply(j);
                    }
                    else
                    {
                        // The context does not run on the loading (UI) thread: the next render applies it.
                        QueueForRender(j);
                    }
                },
                job);
            return;
        }

        QueueForRender(job);
    }

    /// <summary>
    /// Queues a finished job for the next render (any thread) and wakes the views of the renderers waiting on its
    /// source, so a <c>Demand</c> canvas renders, drains the queue and shows the image (plan D7 ready → redraw).
    /// </summary>
    private static void QueueForRender(DecodeJob job)
    {
        s_completions.Enqueue(job);
        WebGPURenderer?[]? wake = null;
        lock (s_lock)
        {
            if (job.Source.Waiters is { Count: > 0 } waiters)
            {
                wake = new WebGPURenderer?[waiters.Count];
                for (int i = 0; i < waiters.Count; i++)
                {
                    wake[i] = waiters[i].TryGetTarget(out WebGPURenderer? r) ? r : null;
                }
            }
        }

        if (wake is not null)
        {
            foreach (WebGPURenderer? renderer in wake)
            {
                renderer?.WakeFromAnyThread();
            }
        }
    }

    /// <summary>Applies a finished decode on the UI thread (plan D7 ready → redraw).</summary>
    private static void Apply(DecodeJob job)
    {
        TextureSource source = job.Source;
        if (source.LoadSerial != job.Serial || (job.Recipe is not null && job.Texture is { } original &&
            (original.IsDisposed || !ReferenceEquals(original.Source, source))))
        {
            job.Result?.Dispose();
            job.DecodedEnvironment?.Dispose();
            if (source.LoadSerial == job.Serial)
            {
                source.LoadState = TextureLoadState.Unloaded;
                // The original wrapper may be gone while a clone is waiting on this source.
                if (TakeWaiters(source) is { } retry)
                {
                    foreach (var weak in retry)
                        if (weak.TryGetTarget(out WebGPURenderer? renderer)) renderer.RequestRedraw();
                }
            }

            job.TypedCompletion?.Cancel(job.Token);
            _ = job.Completion?.TrySetCanceled(job.Token);
            return;
        }

        if (job.Token.IsCancellationRequested)
        {
            job.Result?.Dispose();
            job.DecodedEnvironment?.Dispose();
            source.LoadState = !source.HasPixels ? TextureLoadState.Unloaded : TextureLoadState.Ready;
            _ = TakeWaiters(source);
            _ = job.Completion?.TrySetCanceled(job.Token);
            job.TypedCompletion?.Cancel(job.Token);
            return;
        }

        if (job.DecodedEnvironment is { } candidate && (!Admit(candidate.Bytes) ||
            (source.DecodeGeneration > 0 && source.DecodedType != candidate.Type)))
        {
            candidate.Dispose();
            job.DecodedEnvironment = null;
            job.Error = new InvalidDataException("Insufficient pending image capacity or changed environment encoding.");
        }

        if (job.Result is null && job.DecodedEnvironment is null)
        {
            Exception error = job.Error ?? new InvalidDataException("The image could not be decoded.");
            source.LoadState = TextureLoadState.Failed;
            source.LoadError = error;

            // The waiters stay: RetryFailed redraws every one of them when the app becomes active again.
            s_failed.Add(new WeakReference<TextureSource>(source));
            job.OnError?.Invoke(error);
            _ = job.Completion?.TrySetException(error);
            job.TypedCompletion?.Fail(error);
            return;
        }

        // A re-decode of the same origin to the same size holds the same pixels: resident copies stay valid (moving the
        // generation would make every renderer re-upload, and with two renderers alternating, re-decode forever).
        TextureImage image;
        if (job.DecodedEnvironment is { } result)
        {
            image = result.Images[0];
        }
        else
        {
            DecodedImageHandle handle = job.Result!;
            image = new TextureImage(handle.Width, handle.Height)
            {
                NaturalWidth = (int)job.Info.NaturalWidth,
                NaturalHeight = (int)job.Info.NaturalHeight,
            };
        }

        bool samePixels = source.DecodeGeneration > 0 && source.Data is { } previous &&
            previous.Width == image.Width && previous.Height == image.Height;
        FreeDecoded(source, unload: false);
        source.DecodedImage = job.Result;
        source.EnvironmentPixels = job.DecodedEnvironment;
        if (job.DecodedEnvironment is { } environment)
        {
            source.DecodedType = environment.Type;
            if (environment.Images.Length == 6)
            {
                source.Faces = environment.Images;
                if (source.DecodeGeneration == 0)
                {
                    if (job.Texture is CubeTexture cube)
                    {
                        cube.ApplyDecodeDefaults();
                    }

                    if (source.PendingCubes is { } clones)
                    {
                        foreach (WeakReference<CubeTexture> weak in clones)
                        {
                            if (weak.TryGetTarget(out CubeTexture? clone) && ReferenceEquals(clone.Source, source))
                            {
                                clone.ApplyDecodeDefaults();
                            }
                        }

                        source.PendingCubes = null;
                    }
                }
            }
        }

        source.Data = image;
        if (!samePixels)
        {
            source.DecodeGeneration++;
        }

        source.UploadedOnce = false;
        source.LastClaimRender = TextureBudget.RenderCounter;
        source.LoadError = null;
        source.DecodeThread = job.DecodeThread;
        source.LoadState = TextureLoadState.Ready;
        TrackDecoded(source);

        if (job.Texture is { } texture)
        {
            texture.NeedsUpdate = true;
        }
        else
        {
            source.NeedsUpdate = true;
        }

        List<WeakReference<WebGPURenderer>>? waiters = TakeWaiters(source);
        if (waiters is not null)
        {
            foreach (WeakReference<WebGPURenderer> weak in waiters)
            {
                if (weak.TryGetTarget(out WebGPURenderer? renderer))
                {
                    renderer.OnTextureReady();
                }
            }
        }

        if (job.Texture is { } loaded)
        {
            job.OnLoad?.Invoke(loaded);
            _ = job.Completion?.TrySetResult(loaded);
            job.TypedCompletion?.Succeed(loaded);
        }
    }

    /// <summary>Removes and returns the waiters of <paramref name="source"/> (locked: a worker may snapshot them).</summary>
    private static List<WeakReference<WebGPURenderer>>? TakeWaiters(TextureSource source)
    {
        lock (s_lock)
        {
            List<WeakReference<WebGPURenderer>>? waiters = source.Waiters;
            source.Waiters = null;
            return waiters;
        }
    }

    private static void AddWaiter(TextureSource source, WebGPURenderer? renderer)
    {
        if (renderer is null)
        {
            return;
        }

        lock (s_lock)
        {
            List<WeakReference<WebGPURenderer>> waiters = source.Waiters ??= [];
            foreach (WeakReference<WebGPURenderer> weak in waiters)
            {
                if (weak.TryGetTarget(out WebGPURenderer? existing) && ReferenceEquals(existing, renderer))
                {
                    return;
                }
            }

            waiters.Add(new WeakReference<WebGPURenderer>(renderer));
        }

        // A worker enqueues before taking the waiter lock. If its snapshot missed this
        // registration, a completion is already waiting for the UI thread to drain it.
        if (!s_completions.IsEmpty) renderer.WakeFromAnyThread();
    }

    /// <summary>Frees decoded images that no renderer staged for <see cref="TextureBudget.IdleRenders"/> renders (D9).</summary>
    private static void SweepStale()
    {
        for (int i = s_decoded.Count - 1; i >= 0; i--)
        {
            if (!s_decoded[i].TryGetTarget(out TextureSource? source) || !source.HasPixels)
            {
                s_decoded.RemoveAt(i);
            }
            else if (source.ImportedClaims == 0 && TextureBudget.RenderCounter - source.LastClaimRender >= TextureBudget.IdleRenders)
            {
                FreeDecoded(source, unload: true);
                s_decoded.RemoveAt(i);
            }
        }
    }

    /// <summary>UI thread: frees unclaimed images (oldest first) while the gate blocks a queued decode, then starts decodes.</summary>
    private static void Pump()
    {
        bool blocked = IsGateBlocked();

        while (blocked && FreeOldestUnclaimed())
        {
            blocked = !GateOpen();
        }

        StartQueued();
    }

    // Pending claims are published on the UI thread only. Active workers retain their independent
    // per-job limit, so two simultaneous jobs cannot deadlock waiting for each other's partial results.
    private static bool Admit(long bytes)
    {
        while (true)
        {
            long retained = 0;
            lock (s_lock)
            {
                foreach (WeakReference<TextureSource> weak in s_decoded)
                {
                    if (weak.TryGetTarget(out TextureSource? source))
                    {
                        retained += source.EnvironmentPixels?.Bytes ?? source.DecodedImage?.ByteCount ?? 0;
                    }
                }

                if (retained + bytes <= PendingBytesCap)
                {
                    return true;
                }
            }

            if (!FreeOldestUnclaimed())
            {
                return false;
            }
        }
    }

    private static bool GateOpen() => DecodedImageHandle.LiveBytes + RadiancePixels.LiveBytes <= PendingBytesCap;

    private static bool ContainsSource(TextureSource source)
    {
        foreach (WeakReference<TextureSource> weak in s_decoded)
        {
            if (weak.TryGetTarget(out TextureSource? existing) && ReferenceEquals(existing, source))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FreeOldestUnclaimed()
    {
        TextureSource? oldest = null;
        foreach (WeakReference<TextureSource> weak in s_decoded)
        {
            if (weak.TryGetTarget(out TextureSource? source) && source.HasPixels &&
                !source.HasClaims && (oldest is null || source.LastClaimRender < oldest.LastClaimRender))
            {
                oldest = source;
            }
        }

        if (oldest is null)
        {
            return false;
        }

        FreeDecoded(oldest, unload: true);
        return true;
    }

    /// <summary>Starts queued decodes while a slot is free and the gate is open (any thread).</summary>
    private static void StartQueued()
    {
        while (true)
        {
            DecodeJob job;
            lock (s_lock)
            {
                if (s_batch || s_recovery is not null) return;
                if (s_inFlight == 0 && s_recoveries.First is { } next &&
                    (!s_ordinaryTurn || s_queue.Count == 0 || !GateOpen()))
                {
                    s_recoveries.RemoveFirst();
                    s_recovery = next.Value;
                    s_recovery.Signal();
                    return;
                }

                if (s_queue.Count == 0 || s_inFlight >= MaxInFlight || !GateOpen() ||
                    !s_ordinaryTurn && s_recoveries.Count != 0)
                {
                    return;
                }

                s_ordinaryTurn = false;
                job = s_queue.Dequeue();
                s_inFlight++;
                s_peakInFlight = Math.Max(s_peakInFlight, s_inFlight);
            }

            Start(job);
        }
    }

    // Separate method: a closure in StartQueued's loop would allocate its display class on every call (0 B per render).
    private static void Start(DecodeJob job)
    {
        // Running: cancellation is now observed by the worker and Apply.
        job.Registration.Dispose();
        _ = Task.Run(() => RunAsync(job));
    }
}

/// <summary>One fetch + decode of a <see cref="TextureSource"/> (plan F2b D9), applied on the UI thread.</summary>
internal sealed class DecodeJob(TextureSource source, ImageSource origin, IImageFetcher? fetcher, CancellationToken token)
{
    internal EnvironmentDecode? Recipe { get; } = source.EnvironmentDecode;
    internal EnvironmentPixels? DecodedEnvironment { get; set; }
    internal EnvironmentCompletion? TypedCompletion { get; init; }
    internal int Serial { get; set; }

    /// <summary>The source receiving the decoded image.</summary>
    public TextureSource Source { get; } = source;

    /// <summary>Where the encoded bytes come from.</summary>
    public ImageSource Origin { get; } = origin;

    /// <summary>The fetcher for <see cref="ImageSourceKind.Uri"/> sources (from the loader).</summary>
    public IImageFetcher? Fetcher { get; } = fetcher;

    /// <summary>Cancels the fetch/decode (<c>LoadAsync</c>).</summary>
    public CancellationToken Token { get; } = token;

    /// <summary>The context of the thread that started the load (results are applied through it on that thread).</summary>
    public SynchronizationContext? Context { get; } = SynchronizationContext.Current;

    /// <summary>The managed thread that started the load.</summary>
    public int LoadThread { get; } = Environment.CurrentManagedThreadId;

    /// <summary>The texture returned by <see cref="TextureLoader.Load(ImageSource, Action{Texture}?, Action{Exception}?)"/> (null for a re-fetch).</summary>
    public Texture? Texture { get; init; }

    /// <summary>three.js <c>onLoad</c>.</summary>
    public Action<Texture>? OnLoad { get; init; }

    /// <summary>three.js <c>onError</c>.</summary>
    public Action<Exception>? OnError { get; init; }

    /// <summary>The <c>LoadAsync</c> task source.</summary>
    public TaskCompletionSource<Texture>? Completion { get; init; }

    /// <summary>The decoded image (worker result).</summary>
    public DecodedImageHandle? Result { get; set; }

    /// <summary>The decoded image metadata (worker result).</summary>
    public RaviaThreeDecodedImageInfo Info { get; set; }

    /// <summary>The fetch or decode failure (worker result).</summary>
    public Exception? Error { get; set; }

    /// <summary>The managed thread that ran the native decode (test hook: never the loading thread).</summary>
    public int DecodeThread { get; set; } = -1;

    /// <summary>The <c>LoadAsync</c> token registration that removes the job while it is queued.</summary>
    public CancellationTokenRegistration Registration { get; set; }
}
