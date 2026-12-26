using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>What a model that was refused for lack of room waits for (plan m10c F3a-4 D8).</summary>
internal static partial class DecodeScheduler
{
    /// <summary>
    /// Called when room for reading models may have become free, or when new pixels take it. It runs on any thread, also
    /// inside a frame and on the finalizer thread: it must return at once and not throw.
    /// </summary>
    internal static Action? RoomChanged { get; set; }

    /// <summary>Raises <see cref="RoomChanged"/>.</summary>
    internal static void SignalRoom()
    {
        Loaders.GltfImageOrigin.WakeCrowded();
        RoomChanged?.Invoke();
    }

    /// <summary>
    /// Whether a model can be read now that was refused with <see cref="Loaders.AssetFailure.Awaits"/>. With 0 bytes it needs
    /// the memory for its file, which undrawn imported pixels take; otherwise also the decoder for so many bytes of its own
    /// PNG and JPEG pixels. After a failed release the memory never comes back: then the answer is yes, and the try fails.
    /// </summary>
    internal static bool HasRoom(long bytes)
    {
        if (Loaders.GltfImageStorage.Current.Faulted) return true;
        if (!PixelsFit(bytes)) return false;
        if (bytes == 0) return true;
        lock (s_lock) return s_recovery is null && s_recoveries.Count == 0 && s_inFlight == 0;
    }

    /// <summary>
    /// Drops undrawn pixels, newest first, until <paramref name="bytes"/> fit (UI thread). They are decoded again when they
    /// are drawn. Pixels that could not come back, or that are not in the way, stay.
    /// </summary>
    internal static void MakeRoom(long bytes)
    {
        for (int i = s_decoded.Count - 1; i >= 0 && !PixelsFit(bytes); i--)
        {
            if (s_decoded[i].TryGetTarget(out TextureSource? source) && source.HasPixels && !source.HasClaims &&
                (source.Imported is { } origin ? origin.CanRecover : bytes != 0))
            {
                FreeDecoded(source, unload: true);
            }
        }
    }

    // A file alone does not need the budget for pixels, which ordinary textures may exceed until they are drawn.
    private static bool PixelsFit(long bytes) => Loaders.AssetWorker.Transient.Used == 0 && (bytes == 0 || FitsPending(bytes));

    private static bool FitsPending(long bytes) => bytes <= PendingBytesCap - DecodedImageHandle.LiveBytes - RadiancePixels.LiveBytes;
}
