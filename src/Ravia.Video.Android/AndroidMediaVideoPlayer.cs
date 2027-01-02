using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Runtime;
using Android.Views;
using Java.Nio;

namespace Ravia.Host.Android;

/// <summary>
/// Android media player implementing <see cref="IVideoPlayer"/> with:
/// <list type="bullet">
/// <item><description>Clear video via <see cref="MediaPlayer"/> + <see cref="ImageReader"/> (<c>YUV_420_888</c>) submitting direct-buffer semi-planar NV12 planes with 0 B managed GC per frame. Decoder frames that the CPU cannot read are converted by <see cref="AndroidVideoFrameConverter"/> first.</description></item>
/// <item><description>DRM-protected video (<c>DrmProtected="true"</c>) via a secure <see cref="SurfaceView"/> (<c>SetSecure(true)</c>) sibling underlay behind the transparent Vulkan swapchain.</description></item>
/// </list>
/// </summary>
[ExcludeFromCodeCoverage]
public sealed unsafe class AndroidMediaVideoPlayer : IVideoPlayer
{
    private const int ConversionFailedCode = -2;

    private readonly Context _context;
    private readonly bool _drmProtected;
    private IVideoInvalidationHost? _invalidationHost;
    private MediaPlayer? _mediaPlayer;
    private ImageReader? _imageReader;
    private SecureSurfaceUnderlay? _drmUnderlay;
    private ImageListener? _imageListener;
    private string? _source;
    private bool _prepared;
    private AndroidPendingSeekState _pendingSeek;
    private bool _playing;
    private bool _muted;
    private bool _loop;
    private float _volume = 1f;
    private float _playbackRate = 1f;
    private float _appliedPlaybackRate = 1f;
    private volatile bool _hasPendingImage;
    private byte* _uvStagingBuffer;
    private nuint _uvStagingCapacity;
    private AndroidVideoFrameConverter? _converter;
    private bool _conversionFailed;
    private bool _disposed;

    /// <summary>Creates an <see cref="AndroidMediaVideoPlayer"/> bound to <paramref name="context"/>.</summary>
    public AndroidMediaVideoPlayer(Context context, bool drmProtected)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _drmProtected = drmProtected;
        State = VideoPlaybackState.Idle;
        if (drmProtected)
        {
            _drmUnderlay = new SecureSurfaceUnderlay(context, OnSecureSurfaceReady, OnSecureSurfaceDestroyed);
        }
    }

    /// <inheritdoc />
    public bool WantsTick => !_disposed && _playing && State is VideoPlaybackState.Playing or VideoPlaybackState.Loading;

    /// <inheritdoc />
    public bool HasNewFrame => !_drmProtected && !_conversionFailed && _hasPendingImage;

    /// <inheritdoc />
    public VideoPlaybackState State { get; private set; }

    /// <inheritdoc />
    public double PositionSeconds { get; private set; }

    /// <inheritdoc />
    public double DurationSeconds { get; private set; }

    /// <inheritdoc />
    public uint VideoWidth { get; private set; }

    /// <inheritdoc />
    public uint VideoHeight { get; private set; }

    /// <inheritdoc />
    public int LastErrorCode { get; private set; }

    /// <inheritdoc />
    public INativeHostSurface? DrmUnderlaySurface => _drmUnderlay;

    /// <inheritdoc />
    public void AttachInvalidationHost(IVideoInvalidationHost? host) => _invalidationHost = host;

    /// <inheritdoc />
    public void ApplyProps(in VideoProps props)
    {
        if (_disposed)
        {
            return;
        }

        if (!string.Equals(_source, props.Source, StringComparison.Ordinal))
        {
            LoadSource(props.Source);
        }

        _loop = props.Loop;
        _muted = props.Muted;
        _volume = props.Volume;
        _playbackRate = props.PlaybackRate;
        _playing = props.Playing;

        if (_mediaPlayer is not null)
        {
            _mediaPlayer.Looping = _loop;
            float gain = _muted ? 0f : _volume;
            _mediaPlayer.SetVolume(gain, gain);
            if (_prepared)
            {
                ApplyPlaybackRate();
                ApplyPlaybackState();
            }
        }
    }

    /// <inheritdoc />
    public void Seek(double positionSeconds)
    {
        if (_pendingSeek.TryPrepareSeek(
                _disposed,
                _mediaPlayer is not null,
                _prepared,
                positionSeconds,
                DurationSeconds,
                out double clamped,
                out long seekMilliseconds))
        {
            ApplySeekToPreparedPlayer(clamped, seekMilliseconds);
        }
    }

    private void ApplySeekToPreparedPlayer(double clampedSeconds, long seekMilliseconds)
    {
        // The one-argument overload jumps back to a sync frame, losing the paused
        // image when a purged surface seeks back to its saved presentation time.
        _mediaPlayer!.SeekTo(seekMilliseconds, MediaPlayerSeekMode.Closest);
        PositionSeconds = clampedSeconds;
        _hasPendingImage = !_drmProtected;
        _invalidationHost?.RequestVideoRedraw();
    }

    /// <inheritdoc />
    public bool Tick(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;
        if (_disposed || _mediaPlayer is null || !_prepared)
        {
            return false;
        }

        PositionSeconds = Math.Max(0.0, _mediaPlayer.CurrentPosition / 1000.0);
        return !_drmProtected && _hasPendingImage;
    }

    /// <inheritdoc />
    public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
    {
        if (_disposed || _drmProtected || _conversionFailed || _imageReader is null || !handle.IsValid)
        {
            return false;
        }

        _hasPendingImage = false;
        using Image? image = _imageReader.AcquireLatestImage();
        if (image is null)
        {
            return false;
        }

        Image.Plane[]? planes = null;
        ByteBuffer? yBuf = null;
        ByteBuffer? uBuf = null;
        ByteBuffer? vBuf = null;
        try
        {
            int width = image.Width;
            int height = image.Height;
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            VideoWidth = (uint)width;
            VideoHeight = (uint)height;

            // GetPlanes() aborts the process on a frame without CPU-readable planes, so such frames must not reach it.
            if (TrySubmitUnreadableFrame(backend, handle, image, width, height, out bool submitted))
            {
                return submitted;
            }

            planes = image.GetPlanes();
            if (planes is null || planes.Length < 3 || planes[0] is null || planes[1] is null || planes[2] is null)
            {
                return false;
            }

            yBuf = planes[0].Buffer;
            uBuf = planes[1].Buffer;
            vBuf = planes[2].Buffer;
            if (yBuf is null || uBuf is null || vBuf is null || !yBuf.IsDirect || !uBuf.IsDirect || !vBuf.IsDirect)
            {
                return false;
            }

            byte* yPtr = (byte*)JNIEnv.GetDirectBufferAddress(yBuf.Handle);
            byte* uPtr = (byte*)JNIEnv.GetDirectBufferAddress(uBuf.Handle);
            byte* vPtr = (byte*)JNIEnv.GetDirectBufferAddress(vBuf.Handle);
            if (yPtr == null || uPtr == null || vPtr == null)
            {
                return false;
            }

            int yStride = planes[0].RowStride;
            int yCap = yBuf.Capacity();
            int uvRows = (height + 1) / 2;
            int uvCols = (width + 1) / 2;

            // Hardware Android decoders expose semi-planar NV12 (uPlane.PixelStride == 2, vPtr == uPtr + 1).
            // Android slices uBuf to end at the last U byte (1 byte short of V_last), so include the trailing V byte
            // verified by vBuf.Capacity() before passing the interleaved UV plane zero-copy to Rust.
            if (planes[1].PixelStride == 2 && planes[2].PixelStride == 2 && vPtr == uPtr + 1 && vBuf.Capacity() > 0)
            {
                int uvStride = planes[1].RowStride;
                int uvSpanLen = Math.Max(uBuf.Capacity(), vBuf.Capacity() + 1);
                int requiredUvBytes = ((uvRows - 1) * uvStride) + (uvCols * 2);
                if (uvSpanLen >= requiredUvBytes)
                {
                    var meta = new VideoFrameMeta(
                        (uint)width,
                        (uint)height,
                        VideoPixelFormat.Nv12,
                        VideoColorSpace.Bt709,
                        VideoColorRange.Limited,
                        VideoTransferFunction.Sdr);
                    return backend.TrySubmitVideoYuvPlanes(
                        handle,
                        in meta,
                        new ReadOnlySpan<byte>(yPtr, yCap),
                        new ReadOnlySpan<byte>(uPtr, uvSpanLen),
                        (uint)yStride,
                        (uint)uvStride);
                }
            }

            // Software planar fallback: interleave U/V into reusable unmanaged NativeMemory (0 B managed GC).
            int packedUvStride = uvCols * 2;
            nuint uvByteCount = (nuint)(packedUvStride * uvRows);
            EnsureUvStagingCapacity(uvByteCount);
            int uRowStride = planes[1].RowStride;
            int vRowStride = planes[2].RowStride;
            int uPixelStride = planes[1].PixelStride;
            int vPixelStride = planes[2].PixelStride;

            for (int row = 0; row < uvRows; row++)
            {
                byte* dst = _uvStagingBuffer + (row * packedUvStride);
                byte* srcU = uPtr + (row * uRowStride);
                byte* srcV = vPtr + (row * vRowStride);
                for (int col = 0; col < uvCols; col++)
                {
                    dst[col * 2] = srcU[col * uPixelStride];
                    dst[(col * 2) + 1] = srcV[col * vPixelStride];
                }
            }

            var fallbackMeta = new VideoFrameMeta(
                (uint)width,
                (uint)height,
                VideoPixelFormat.Nv12,
                VideoColorSpace.Bt709,
                VideoColorRange.Limited,
                VideoTransferFunction.Sdr);
            return backend.TrySubmitVideoYuvPlanes(
                handle,
                in fallbackMeta,
                new ReadOnlySpan<byte>(yPtr, yCap),
                new ReadOnlySpan<byte>(_uvStagingBuffer, (int)uvByteCount),
                (uint)yStride,
                (uint)packedUvStride);
        }
        finally
        {
            try
            {
                // Return the decoder buffer after the synchronous upload. Disposing the JNI
                // wrapper alone leaves the image acquired and stalls playback at maxImages.
                image.Close();
            }
            finally
            {
                yBuf?.Dispose();
                uBuf?.Dispose();
                vBuf?.Dispose();
                if (planes is not null)
                {
                    foreach (Image.Plane plane in planes)
                    {
                        plane?.Dispose();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Handles a frame that the CPU cannot read by converting it on the GPU. Returns <c>false</c> when the frame is readable
    /// and still has to be submitted.
    /// </summary>
    private bool TrySubmitUnreadableFrame(
        IVideoSurfaceBackend backend,
        VideoHandle handle,
        Image image,
        int width,
        int height,
        out bool submitted)
    {
        submitted = false;
        bool inspected = AndroidHardwareFrame.TryOpen(image, out AndroidHardwareFrame frame);
        try
        {
            VideoFramePath path = AndroidVideoFrameRules.PathOf(inspected, frame.Format, frame.Usage);
            if (path == VideoFramePath.Planes)
            {
                return false;
            }

            // Android may drop an OpenGL context at any time. Retry with a new one now, because a paused player gets no
            // other frame.
            PackedNv12Layout layout = default;
            if (path == VideoFramePath.Unusable ||
                !AndroidHardwareFrame.WaitForDecoder(image) ||
                (!TryConvert(in frame, width, height, out layout) && !TryConvert(in frame, width, height, out layout)))
            {
                StopAfterFailedConversion(frame.Format);
                return true;
            }

            var meta = new VideoFrameMeta(
                (uint)width,
                (uint)height,
                VideoPixelFormat.Nv12,
                VideoColorSpace.Bt709,
                VideoColorRange.Limited,
                VideoTransferFunction.Sdr);
            submitted = backend.TrySubmitVideoYuvPlanes(
                handle,
                in meta,
                new ReadOnlySpan<byte>(_uvStagingBuffer, layout.LumaBytes),
                new ReadOnlySpan<byte>(_uvStagingBuffer + layout.LumaBytes, layout.ChromaBytes),
                (uint)layout.Stride,
                (uint)layout.Stride);
            return true;
        }
        finally
        {
            frame.Close();
        }
    }

    /// <summary>Converts a frame into the staging buffer. A failure drops the converter, so the next call starts afresh.</summary>
    private bool TryConvert(in AndroidHardwareFrame frame, int width, int height, out PackedNv12Layout layout)
    {
        layout = default;
        _converter ??= AndroidVideoFrameConverter.TryCreate();
        if (_converter is not null && _converter.TryLayout(width, height, out layout))
        {
            EnsureUvStagingCapacity((nuint)(layout.LumaBytes + layout.ChromaBytes));
            if (_converter.TryConvert(frame.Buffer, width, height, in layout, _uvStagingBuffer))
            {
                return true;
            }
        }

        _converter?.Dispose();
        _converter = null;
        return false;
    }

    /// <summary>Stops playback with an error that lasts until another source is loaded.</summary>
    private void StopAfterFailedConversion(uint format)
    {
        _conversionFailed = true;
        if (_mediaPlayer is { IsPlaying: true })
        {
            _mediaPlayer.Pause();
        }

        State = VideoPlaybackState.Error;
        LastErrorCode = ConversionFailedCode;
        _ = global::Android.Util.Log.Warn("Ravia", $"Video frames in format 0x{format:x} can be neither read nor converted on this device.");
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
        if (!_drmProtected && _prepared)
        {
            _hasPendingImage = true;
            _invalidationHost?.RequestVideoRedraw();
        }
    }

    /// <summary>Finalizer safety net freeing the unmanaged planar UV staging buffer.</summary>
    ~AndroidMediaVideoPlayer()
    {
        if (_uvStagingBuffer != null)
        {
            NativeMemory.Free(_uvStagingBuffer);
            _uvStagingBuffer = null;
            _uvStagingCapacity = 0;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleasePlayer();
        // Not disposed: a frame notification may still be queued. Without this peer the runtime would answer it with a proxy
        // that calls back into Java without end. The listener ignores calls once the player is disposed.
        _imageListener = null;
        _drmUnderlay?.Dispose();
        _drmUnderlay = null;
        if (_uvStagingBuffer != null)
        {
            NativeMemory.Free(_uvStagingBuffer);
            _uvStagingBuffer = null;
            _uvStagingCapacity = 0;
        }

        GC.SuppressFinalize(this);
    }

    private void LoadSource(string? source)
    {
        ReleasePlayer();
        _source = source;
        _prepared = false;
        LastErrorCode = 0;
        PositionSeconds = 0.0;
        DurationSeconds = 0.0;

        if (string.IsNullOrWhiteSpace(source))
        {
            State = VideoPlaybackState.Idle;
            return;
        }

        MediaPlayer? player = null;
        try
        {
            State = VideoPlaybackState.Loading;
            player = new MediaPlayer();
            player.Prepared += OnPrepared;
            player.Completion += OnCompletion;
            player.Error += OnError;
            player.VideoSizeChanged += OnVideoSizeChanged;

            if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("content://", StringComparison.OrdinalIgnoreCase))
            {
                player.SetDataSource(_context, global::Android.Net.Uri.Parse(source)!);
            }
            else
            {
                player.SetDataSource(source);
            }

            if (_drmProtected)
            {
                if (_drmUnderlay?.HolderSurface is { IsValid: true } secureSurface)
                {
                    player.SetSurface(secureSurface);
                }
            }
            else
            {
                SwapImageReader(player, 640, 360);
            }

            _mediaPlayer = player;
            player = null;
            _mediaPlayer.PrepareAsync();
        }
        catch
        {
            State = VideoPlaybackState.Error;
            LastErrorCode = -1;
            if (player is not null)
            {
                player.Prepared -= OnPrepared;
                player.Completion -= OnCompletion;
                player.Error -= OnError;
                player.VideoSizeChanged -= OnVideoSizeChanged;
                try
                {
                    player.Release();
                }
                catch
                {
                    // Ignore native teardown races.
                }

                player.Dispose();
            }

            ReleasePlayer();
        }
    }

    private void SwapImageReader(MediaPlayer player, int width, int height)
    {
        _imageListener ??= new ImageListener(this);
        ImageReader nextReader = ImageReader.NewInstance(Math.Max(2, width), Math.Max(2, height), ImageFormatType.Yuv420888, 3);
        nextReader.SetOnImageAvailableListener(_imageListener, null);

        // Attach the new Surface BEFORE closing the previous ImageReader so MediaCodec never writes to an abandoned BufferQueue.
        if (nextReader.Surface is not null)
        {
            player.SetSurface(nextReader.Surface);
        }

        ImageReader? previous = _imageReader;
        _imageReader = nextReader;
        if (previous is not null)
        {
            previous.SetOnImageAvailableListener(null, null);
            previous.Close();
            previous.Dispose();
        }
    }

    private void OnPrepared(object? sender, EventArgs e)
    {
        if (_disposed || _mediaPlayer is null)
        {
            return;
        }

        _prepared = true;
        DurationSeconds = Math.Max(0.0, _mediaPlayer.Duration / 1000.0);
        VideoWidth = (uint)Math.Max(0, _mediaPlayer.VideoWidth);
        VideoHeight = (uint)Math.Max(0, _mediaPlayer.VideoHeight);
        _mediaPlayer.Looping = _loop;
        float gain = _muted ? 0f : _volume;
        _mediaPlayer.SetVolume(gain, gain);
        _appliedPlaybackRate = 1f;
        ApplyPlaybackRate();
        if (_pendingSeek.TryConsumeOnPrepared(DurationSeconds, out double pendingClamped, out long pendingSeekMs))
        {
            ApplySeekToPreparedPlayer(pendingClamped, pendingSeekMs);
        }

        ApplyPlaybackState();
    }

    private void OnVideoSizeChanged(object? sender, MediaPlayer.VideoSizeChangedEventArgs e)
    {
        if (_disposed || _drmProtected || _mediaPlayer is null || e.Width <= 0 || e.Height <= 0)
        {
            return;
        }

        VideoWidth = (uint)e.Width;
        VideoHeight = (uint)e.Height;
        if (_imageReader is null || _imageReader.Width != e.Width || _imageReader.Height != e.Height)
        {
            SwapImageReader(_mediaPlayer, e.Width, e.Height);
        }
    }

    private void ApplyPlaybackRate()
    {
        // Setting PlaybackParams starts a paused MediaPlayer, so a player stopped by a failed conversion must not get here.
        if (_mediaPlayer is null || !_prepared || _conversionFailed || MathF.Abs(_playbackRate - _appliedPlaybackRate) <= 0.001f)
        {
            return;
        }

        try
        {
            using PlaybackParams? parms = _mediaPlayer.PlaybackParams;
            if (parms is not null)
            {
                parms.SetSpeed(_playbackRate);
                _mediaPlayer.PlaybackParams = parms;
                _appliedPlaybackRate = _playbackRate;
            }
        }
        catch
        {
            // Ignore unsupported playback speeds on specific hardware codecs.
        }
    }

    private void OnCompletion(object? sender, EventArgs e)
    {
        if (_disposed || _conversionFailed)
        {
            return;
        }

        if (!_loop)
        {
            State = VideoPlaybackState.Ended;
            _playing = false;
        }
    }

    private void OnError(object? sender, MediaPlayer.ErrorEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _pendingSeek.Clear();
        State = VideoPlaybackState.Error;
        LastErrorCode = (int)e.What;
        e.Handled = true;
    }

    private void ApplyPlaybackState()
    {
        if (_mediaPlayer is null || !_prepared || _conversionFailed)
        {
            return;
        }

        if (_playing)
        {
            if (!_mediaPlayer.IsPlaying)
            {
                _mediaPlayer.Start();
            }

            State = VideoPlaybackState.Playing;
        }
        else
        {
            if (_mediaPlayer.IsPlaying)
            {
                _mediaPlayer.Pause();
            }

            State = VideoPlaybackState.Paused;
        }
    }

    private void OnSecureSurfaceReady(Surface surface)
    {
        if (!_disposed && _drmProtected && _mediaPlayer is not null && surface.IsValid)
        {
            _mediaPlayer.SetSurface(surface);
        }
    }

    private void OnSecureSurfaceDestroyed()
    {
        if (!_disposed && _drmProtected && _mediaPlayer is not null)
        {
            _mediaPlayer.SetSurface(null);
        }
    }

    private void OnImageAvailable()
    {
        if (!_disposed && !_drmProtected)
        {
            _hasPendingImage = true;
            _invalidationHost?.RequestVideoRedraw();
        }
    }

    private void EnsureUvStagingCapacity(nuint requiredBytes)
    {
        if (_uvStagingCapacity >= requiredBytes && _uvStagingBuffer != null)
        {
            return;
        }

        if (_uvStagingBuffer != null)
        {
            NativeMemory.Free(_uvStagingBuffer);
        }

        _uvStagingBuffer = (byte*)NativeMemory.Alloc(requiredBytes);
        _uvStagingCapacity = requiredBytes;
    }

    private void ReleasePlayer()
    {
        _pendingSeek.Clear();
        if (_mediaPlayer is not null)
        {
            _mediaPlayer.Prepared -= OnPrepared;
            _mediaPlayer.Completion -= OnCompletion;
            _mediaPlayer.Error -= OnError;
            _mediaPlayer.VideoSizeChanged -= OnVideoSizeChanged;
            try
            {
                _mediaPlayer.SetSurface(null);
                _mediaPlayer.Reset();
                _mediaPlayer.Release();
            }
            catch
            {
                // Ignore native teardown races on destroyed surfaces.
            }

            _mediaPlayer.Dispose();
            _mediaPlayer = null;
        }

        if (_imageReader is not null)
        {
            _imageReader.SetOnImageAvailableListener(null, null);
            _imageReader.Close();
            _imageReader.Dispose();
            _imageReader = null;
        }

        _converter?.Dispose();
        _converter = null;
        _conversionFailed = false;
    }

    private sealed class ImageListener(AndroidMediaVideoPlayer owner)
        : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) => owner.OnImageAvailable();
    }

    private sealed class SecureSurfaceUnderlay : IAndroidNativeHostSurface, IDisposable
    {
        private readonly SurfaceView _surfaceView;
        private readonly HolderCallback _callback;
        private bool _disposed;

        public SecureSurfaceUnderlay(Context context, Action<Surface> onReady, Action onDestroyed)
        {
            _surfaceView = new SurfaceView(context);
            _surfaceView.SetSecure(true);
            _callback = new HolderCallback(onReady, onDestroyed);
            _surfaceView.Holder?.AddCallback(_callback);
        }

        public View? NativeView => _disposed ? null : _surfaceView;

        public nint NativeLayerHandle => _disposed ? 0 : _surfaceView.Handle;

        public Surface? HolderSurface => _disposed ? null : _surfaceView.Holder?.Surface;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _surfaceView.Holder?.RemoveCallback(_callback);
            if (_surfaceView.Parent is ViewGroup parent)
            {
                parent.RemoveView(_surfaceView);
            }

            _surfaceView.Dispose();
            _callback.Dispose();
        }

        private sealed class HolderCallback(Action<Surface> onReady, Action onDestroyed)
            : Java.Lang.Object, ISurfaceHolderCallback
        {
            public void SurfaceCreated(ISurfaceHolder holder)
            {
                if (holder.Surface is { IsValid: true } surface)
                {
                    onReady(surface);
                }
            }

            public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
            {
            }

            public void SurfaceDestroyed(ISurfaceHolder holder) => onDestroyed();
        }
    }
}
