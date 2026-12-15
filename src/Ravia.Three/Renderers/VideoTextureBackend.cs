using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Forwards a single synchronous player submission. Plane bytes never cross a managed allocation.</summary>
internal sealed class VideoTextureBackend : IVideoSurfaceBackend
{
    private nint _bridge;
    private VideoHandle _handle;
    private uint _generation;
    private DynamicRequest _request;
    private ThreeNativeStatus _status;

    internal ThreeNativeStatus Submit(nint bridge, ref DynamicRequest request, IVideoPlayer player)
    {
        _bridge = bridge;
        _status = ThreeNativeStatus.Unsupported;
        _request = request;
        if (++_generation == 0) ++_generation;
        _handle = new VideoHandle(1, _generation);
        try
        {
            bool accepted = player.SubmitLatestFrame(this, _handle);
            if (accepted && _request.Ordinal != 0) request = _request;
            else if (_status == ThreeNativeStatus.Ok) return ThreeNativeStatus.InvalidArgument;
            return _status;
        }
        finally
        {
            _bridge = 0;
            _handle = default;
        }
    }

    private bool Active(VideoHandle handle) => _bridge != 0 && _handle.Equals(handle) && _request.Ordinal == 0;

    public unsafe bool TrySubmitVideoYuvPlanes(VideoHandle handle, in VideoFrameMeta meta, ReadOnlySpan<byte> yPlane,
        ReadOnlySpan<byte> uvPlane, uint yStrideBytes, uint uvStrideBytes)
    {
        if (!Active(handle)) return false;
        fixed (VideoFrameMeta* metadata = &meta)
        fixed (byte* y = yPlane)
        fixed (byte* uv = uvPlane)
        {
            _status = ThreeNative.DynamicPlanes(_bridge, ref _request, metadata, y, (ulong)yPlane.Length,
                yStrideBytes, uv, (ulong)uvPlane.Length, uvStrideBytes);
        }
        return _status == ThreeNativeStatus.Ok;
    }

    public unsafe bool TryImportApplePixelBuffer(VideoHandle handle, nint cvPixelBufferRef, in VideoFrameMeta overrideMeta)
    {
        if (!Active(handle)) return false;
        fixed (VideoFrameMeta* metadata = &overrideMeta)
        {
            _status = ThreeNative.DynamicApple(_bridge, ref _request, cvPixelBufferRef, metadata);
        }
        return _status == ThreeNativeStatus.Ok;
    }

    public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr) => false;
    public void SetVideoBudget(ulong maxBytes) { }
    public VideoHandle CreateVideo() => _handle;
    public void DestroyVideo(VideoHandle handle) { }
    public void PurgeVideos(bool aggressive) { }
    public VideoGpuStats GetVideoStats() => default;
}
