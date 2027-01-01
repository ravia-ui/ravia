namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW4aWebViewAssetsAndRpcTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW4aWebViewAssetsAndRpcTestsSupport
{
    internal sealed class RecordingRawImageDecoder : IImageDecoderBackend
    {
        private uint _nextId = 1;

        public int StagedCount { get; private set; }
        public int ReleasedCount { get; private set; }
        public uint LastStagedWidth { get; private set; }
        public uint LastStagedHeight { get; private set; }

        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public bool TryStageRawRgba8OnUiThread(ReadOnlySpan<byte> rgba8, uint width, uint height, out ImageHandle handle)
        {
            StagedCount++;
            LastStagedWidth = width;
            LastStagedHeight = height;
            handle = new ImageHandle(_nextId++, 1);
            return true;
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = ImageHandle.None;
            return false;
        }

        public void ReleaseImage(ImageHandle handle)
        {
            if (handle.IsValid)
            {
                ReleasedCount++;
            }
        }

        public Queue<ImageHandle> Evictions { get; } = new();

        public int DrainEvictedImages(Span<ImageHandle> destination)
        {
            int n = 0;
            while (n < destination.Length && Evictions.TryDequeue(out ImageHandle h))
            {
                destination[n++] = h;
            }

            return n;
        }
    }
}
