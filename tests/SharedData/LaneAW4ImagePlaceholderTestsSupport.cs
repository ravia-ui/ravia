namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneAW4ImagePlaceholderTests</c> cases, used by more than one suite.</summary>
internal static class LaneAW4ImagePlaceholderTestsSupport
{
    internal const string LandscapeThumbHash = "4CcGbJaAh4dyiIh4eHeGgKcHiA==";

    internal sealed class MockPlaceholderDecoderBackend : IImageDecoderBackend
    {
        private uint _nextId = 1;
        public bool AllowStage { get; set; } = true;
        public int StageCount { get; private set; }
        public int ReleaseCount { get; private set; }
        public List<ImageHandle> ReleasedHandles { get; } = [];

        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public void FreeDecoded(nint decodedPtr) { }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = ImageHandle.None;
            return false;
        }

        public bool TryStageRawRgba8OnUiThread(ReadOnlySpan<byte> rgba8, uint width, uint height, out ImageHandle handle)
        {
            if (!AllowStage || rgba8.Length < (int)(width * height * 4))
            {
                handle = ImageHandle.None;
                return false;
            }

            StageCount++;
            handle = new ImageHandle(_nextId++, 1u);
            return true;
        }

        public void ReleaseImage(ImageHandle handle)
        {
            if (handle.IsValid)
            {
                ReleaseCount++;
                ReleasedHandles.Add(handle);
            }
        }

        public int DrainEvictedImages(Span<ImageHandle> destination) => 0;
    }
}
