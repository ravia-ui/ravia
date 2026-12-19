using System.Runtime.InteropServices;

namespace Ravia.Video;

/// <summary>
/// Deterministic, zero-GC unmanaged <see cref="NativeMemory"/> <c>NV12</c> / <c>P010</c> synthetic
/// video player generating animated SMPTE color bars + sweeping scanline for headless CI, offline
/// smoke checks, and cross-platform YUV shader verification (0 B managed GC per frame).
/// </summary>
public sealed unsafe class SyntheticYuvVideoPlayer : IVideoPlayer
{
    /// <summary>Default synthetic clip duration in seconds.</summary>
    public const double DefaultDurationSeconds = 12.0;

    /// <summary>Default synthetic frame width in pixels (16:9).</summary>
    public const uint DefaultWidth = 320;

    /// <summary>Default synthetic frame height in pixels (16:9).</summary>
    public const uint DefaultHeight = 180;

    private readonly VideoPixelFormat _pixelFormat;
    private readonly VideoColorSpace _colorSpace;
    private readonly VideoColorRange _colorRange;
    private readonly VideoTransferFunction _transferFunction;
    private readonly uint _width;
    private readonly uint _height;
    private readonly uint _uvWidth;
    private readonly uint _uvHeight;
    private readonly uint _yStrideBytes;
    private readonly uint _uvStrideBytes;
    private readonly nuint _yByteLen;
    private readonly nuint _uvByteLen;
    private readonly bool _drmProtected;
    private readonly SyntheticUnderlaySurface? _drmUnderlay;

    private byte* _yBuffer;
    private byte* _uvBuffer;
    private IVideoInvalidationHost? _invalidationHost;

    private bool _playing;
    private bool _loop;
    private float _playbackRate = 1f;
    private double _positionSeconds;
    private VideoPlaybackState _state = VideoPlaybackState.Ready;
    private bool _hasNewFrame = true;
    private bool _frameSynthesized;
    private int _lastScanColumn = -1;
    private bool _disposed;

    /// <summary>Creates a <see cref="SyntheticYuvVideoPlayer"/> configured from <paramref name="sourceUri"/>.</summary>
    public SyntheticYuvVideoPlayer(
        string? sourceUri = null,
        bool drmProtected = false,
        uint width = DefaultWidth,
        uint height = DefaultHeight)
    {
        ParseSourceProfile(sourceUri, out _pixelFormat, out _colorSpace, out _colorRange, out _transferFunction);
        _width = Math.Max(16u, (width + 1u) & ~1u);
        _height = Math.Max(16u, (height + 1u) & ~1u);
        _uvWidth = _width / 2u;
        _uvHeight = _height / 2u;

        uint bpc = _pixelFormat == VideoPixelFormat.P010 ? 2u : 1u;
        _yStrideBytes = _width * bpc;
        _uvStrideBytes = _uvWidth * 2u * bpc;
        _yByteLen = (nuint)_yStrideBytes * _height;
        _uvByteLen = (nuint)_uvStrideBytes * _uvHeight;

        _drmProtected = drmProtected;
        if (drmProtected)
        {
            _drmUnderlay = new SyntheticUnderlaySurface();
            _hasNewFrame = false;
        }
        else
        {
            _yBuffer = (byte*)NativeMemory.AllocZeroed(_yByteLen);
            _uvBuffer = (byte*)NativeMemory.AllocZeroed(_uvByteLen);
            SynthesizeFrame(0);
        }
    }

    /// <summary>Finalizer safety net freeing unmanaged YUV staging slabs.</summary>
    ~SyntheticYuvVideoPlayer()
    {
        FreeBuffers();
    }

    /// <inheritdoc />
    public bool WantsTick => !_disposed && _playing && _state == VideoPlaybackState.Playing;

    /// <inheritdoc />
    public bool HasNewFrame => !_disposed && _hasNewFrame;

    /// <inheritdoc />
    public VideoPlaybackState State => _state;

    /// <inheritdoc />
    public double PositionSeconds => _positionSeconds;

    /// <inheritdoc />
    public double DurationSeconds => DefaultDurationSeconds;

    /// <inheritdoc />
    public uint VideoWidth => _width;

    /// <inheritdoc />
    public uint VideoHeight => _height;

    /// <inheritdoc />
    public int LastErrorCode => 0;

    /// <inheritdoc />
    public INativeHostSurface? DrmUnderlaySurface => _drmUnderlay;

    /// <summary>Selected semi-planar pixel format (<see cref="VideoPixelFormat.Nv12"/> or <see cref="VideoPixelFormat.P010"/>).</summary>
    public VideoPixelFormat PixelFormat => _pixelFormat;

    /// <inheritdoc />
    public void AttachInvalidationHost(IVideoInvalidationHost? host) => _invalidationHost = host;

    /// <inheritdoc />
    public void ApplyProps(in VideoProps props)
    {
        if (_disposed)
        {
            return;
        }

        _loop = props.Loop;
        _playbackRate = props.PlaybackRate;
        if (props.Playing)
        {
            if (_state == VideoPlaybackState.Ended)
            {
                _positionSeconds = 0.0;
            }

            _playing = true;
            _state = VideoPlaybackState.Playing;
        }
        else
        {
            _playing = false;
            if (_state == VideoPlaybackState.Playing)
            {
                _state = VideoPlaybackState.Paused;
            }
        }
    }

    /// <inheritdoc />
    public void Seek(double positionSeconds)
    {
        if (_disposed || !double.IsFinite(positionSeconds))
        {
            return;
        }

        _positionSeconds = Math.Clamp(positionSeconds, 0.0, DefaultDurationSeconds);
        if (!_drmProtected)
        {
            int scanCol = ComputeScanColumn(_positionSeconds);
            SynthesizeFrame(scanCol);
            _hasNewFrame = true;
        }

        if (_state == VideoPlaybackState.Ended && _positionSeconds < DefaultDurationSeconds)
        {
            _state = _playing ? VideoPlaybackState.Playing : VideoPlaybackState.Paused;
        }

        _invalidationHost?.RequestVideoRedraw();
    }

    /// <inheritdoc />
    public bool Tick(float deltaTimeSeconds)
    {
        if (_disposed || !_playing || _state != VideoPlaybackState.Playing)
        {
            return false;
        }

        double dt = float.IsFinite(deltaTimeSeconds) && deltaTimeSeconds > 0f
            ? Math.Min(deltaTimeSeconds, 0.25)
            : 1.0 / 60.0;

        _positionSeconds += dt * _playbackRate;
        if (_positionSeconds >= DefaultDurationSeconds)
        {
            if (_loop)
            {
                _positionSeconds %= DefaultDurationSeconds;
            }
            else
            {
                _positionSeconds = DefaultDurationSeconds;
                _playing = false;
                _state = VideoPlaybackState.Ended;
            }
        }

        if (_drmProtected)
        {
            return false;
        }

        int scanCol = ComputeScanColumn(_positionSeconds);
        if (scanCol != _lastScanColumn || !_frameSynthesized)
        {
            SynthesizeFrame(scanCol);
            _hasNewFrame = true;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
    {
        if (_disposed ||
            _drmProtected ||
            _drmUnderlay is not null ||
            backend is null ||
            _yBuffer == null ||
            _uvBuffer == null ||
            !handle.IsValid)
        {
            return false;
        }

        if (!_frameSynthesized)
        {
            SynthesizeFrame(ComputeScanColumn(_positionSeconds));
        }

        var meta = new VideoFrameMeta(
            _width,
            _height,
            _pixelFormat,
            _colorSpace,
            _colorRange,
            _transferFunction);

        var ySpan = new ReadOnlySpan<byte>(_yBuffer, (int)_yByteLen);
        var uvSpan = new ReadOnlySpan<byte>(_uvBuffer, (int)_uvByteLen);
        bool ok = backend.TrySubmitVideoYuvPlanes(handle, in meta, ySpan, uvSpan, _yStrideBytes, _uvStrideBytes);
        if (ok)
        {
            _hasNewFrame = false;
        }

        return ok;
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
        if (!_disposed && !_drmProtected)
        {
            _hasNewFrame = true;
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
        _playing = false;
        _invalidationHost = null;
        FreeBuffers();
        GC.SuppressFinalize(this);
    }

    private int ComputeScanColumn(double seconds)
    {
        double phase = (seconds % DefaultDurationSeconds) / DefaultDurationSeconds;
        return (int)(phase * (_width - 1));
    }

    private void SynthesizeFrame(int scanColumn)
    {
        if (_yBuffer == null || _uvBuffer == null)
        {
            return;
        }

        _lastScanColumn = scanColumn;
        _frameSynthesized = true;

        // 7-bar limited-range BT.709 SMPTE-inspired color bars:
        // White, Yellow, Cyan, Green, Magenta, Red, Blue.
        ReadOnlySpan<byte> barY = [235, 219, 188, 173, 78, 63, 32];
        ReadOnlySpan<byte> barU = [128, 16, 154, 42, 214, 102, 240];
        ReadOnlySpan<byte> barV = [128, 138, 16, 26, 230, 240, 118];

        int w = (int)_width;
        int h = (int)_height;
        int uvW = (int)_uvWidth;
        int uvH = (int)_uvHeight;
        int scanHalfWidth = 3;

        if (_pixelFormat == VideoPixelFormat.Nv12)
        {
            for (int row = 0; row < h; row++)
            {
                byte* yRow = _yBuffer + (row * w);
                bool lowerBand = row >= (h * 3) / 4;
                for (int col = 0; col < w; col++)
                {
                    if (Math.Abs(col - scanColumn) <= scanHalfWidth)
                    {
                        yRow[col] = 235;
                    }
                    else if (lowerBand)
                    {
                        yRow[col] = (byte)(16 + ((col * 219) / Math.Max(1, w - 1)));
                    }
                    else
                    {
                        int bar = Math.Min(6, (col * 7) / w);
                        yRow[col] = barY[bar];
                    }
                }
            }

            for (int row = 0; row < uvH; row++)
            {
                byte* uvRow = _uvBuffer + (row * uvW * 2);
                bool lowerBand = (row * 2) >= (h * 3) / 4;
                for (int col = 0; col < uvW; col++)
                {
                    int srcX = col * 2;
                    if (lowerBand || Math.Abs(srcX - scanColumn) <= scanHalfWidth)
                    {
                        uvRow[col * 2] = 128;
                        uvRow[col * 2 + 1] = 128;
                    }
                    else
                    {
                        int bar = Math.Min(6, (srcX * 7) / w);
                        uvRow[col * 2] = barU[bar];
                        uvRow[col * 2 + 1] = barV[bar];
                    }
                }
            }
        }
        else
        {
            // 10-bit P010 (upper 10 bits of little-endian ushort = sample8 << 8).
            ushort* y16 = (ushort*)_yBuffer;
            ushort* uv16 = (ushort*)_uvBuffer;

            for (int row = 0; row < h; row++)
            {
                ushort* yRow = y16 + (row * w);
                bool lowerBand = row >= (h * 3) / 4;
                for (int col = 0; col < w; col++)
                {
                    ushort sample10;
                    if (Math.Abs(col - scanColumn) <= scanHalfWidth)
                    {
                        sample10 = 940;
                    }
                    else if (lowerBand)
                    {
                        sample10 = (ushort)(64 + ((col * 876) / Math.Max(1, w - 1)));
                    }
                    else
                    {
                        int bar = Math.Min(6, (col * 7) / w);
                        sample10 = (ushort)(barY[bar] << 2);
                    }

                    yRow[col] = (ushort)(sample10 << 6);
                }
            }

            for (int row = 0; row < uvH; row++)
            {
                ushort* uvRow = uv16 + (row * uvW * 2);
                bool lowerBand = (row * 2) >= (h * 3) / 4;
                for (int col = 0; col < uvW; col++)
                {
                    int srcX = col * 2;
                    ushort u10;
                    ushort v10;
                    if (lowerBand || Math.Abs(srcX - scanColumn) <= scanHalfWidth)
                    {
                        u10 = 512;
                        v10 = 512;
                    }
                    else
                    {
                        int bar = Math.Min(6, (srcX * 7) / w);
                        u10 = (ushort)(barU[bar] << 2);
                        v10 = (ushort)(barV[bar] << 2);
                    }

                    uvRow[col * 2] = (ushort)(u10 << 6);
                    uvRow[col * 2 + 1] = (ushort)(v10 << 6);
                }
            }
        }
    }

    private void FreeBuffers()
    {
        if (_yBuffer != null)
        {
            NativeMemory.Free(_yBuffer);
            _yBuffer = null;
        }

        if (_uvBuffer != null)
        {
            NativeMemory.Free(_uvBuffer);
            _uvBuffer = null;
        }
    }

    private static void ParseSourceProfile(
        string? sourceUri,
        out VideoPixelFormat pixelFormat,
        out VideoColorSpace colorSpace,
        out VideoColorRange colorRange,
        out VideoTransferFunction transferFunction)
    {
        pixelFormat = VideoPixelFormat.Nv12;
        colorSpace = VideoColorSpace.Bt709;
        colorRange = VideoColorRange.Limited;
        transferFunction = VideoTransferFunction.Sdr;

        if (string.IsNullOrEmpty(sourceUri))
        {
            return;
        }

        if (sourceUri.Contains("p010", StringComparison.OrdinalIgnoreCase))
        {
            pixelFormat = VideoPixelFormat.P010;
            colorSpace = VideoColorSpace.Bt2020;
            transferFunction = sourceUri.Contains("hlg", StringComparison.OrdinalIgnoreCase)
                ? VideoTransferFunction.Hlg
                : sourceUri.Contains("hdr", StringComparison.OrdinalIgnoreCase)
                    ? VideoTransferFunction.PqHdr10
                    : VideoTransferFunction.Sdr;
        }
        else if (sourceUri.Contains("bt601", StringComparison.OrdinalIgnoreCase))
        {
            colorSpace = VideoColorSpace.Bt601;
        }

        if (sourceUri.Contains("full", StringComparison.OrdinalIgnoreCase))
        {
            colorRange = VideoColorRange.Full;
        }
    }

    private sealed class SyntheticUnderlaySurface : INativeHostSurface
    {
        public NativeHostPlacement LastPlacement { get; private set; }

        public void OnPlacementUpdated(in NativeHostPlacement placement) => LastPlacement = placement;
    }
}
