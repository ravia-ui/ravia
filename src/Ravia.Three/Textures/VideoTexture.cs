namespace Ravia.Three;

/// <summary>A clear-content video map with a dedicated, initially paused player.</summary>
/// <remarks>Control and dispose on the UI thread. One renderer at a time may consume the player.
/// Each new frame converts once on the GPU. Reflection updates require an explicit PMREM refresh.</remarks>
public sealed class VideoTexture : Texture, IVideoInvalidationHost
{
    private readonly IVideoPlayerFactory _factory;
    private readonly string _source;
    private WeakReference<WebGPURenderer>? _owner;
    private bool _playing;
    private bool _loop;
    private bool _muted;
    private bool _suspended;
    private int _pausedTicks;
    private int _wake;
    private double? _seek;
    private readonly bool _releasePausedFile;
    private double _seekTarget;
    private bool _openTimedOut;
    private int _publishedSeek = -1;
    internal int SeekVersion { get; private set; }
    internal bool FileClosed { get; private set; }

    /// <summary>Opens a non-DRM source using the supplied Ravia player factory.</summary>
    public VideoTexture(IVideoPlayerFactory factory, string source)
        : this(factory, source, OperatingSystem.IsAndroid() && source is not null && Path.IsPathFullyQualified(source))
    {
    }

    internal VideoTexture(IVideoPlayerFactory factory, string source, bool releasePausedFile)
    {
        _releasePausedFile = releasePausedFile;
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        _factory = factory;
        _source = source;
        if (_releasePausedFile) _seek = 0;
        Player = factory.CreatePlayer(source, drmProtected: false);
        GenerateMipmaps = false;
        ColorSpace = ColorSpace.SRGB;
        MinFilter = MagFilter = ThreeConstants.LinearFilter;
        Apply();
    }

    internal IVideoPlayer Player { get; }
    internal VideoTextureBackend Backend { get; } = new();

    /// <summary>Whether playback restarts after the last frame.</summary>
    public bool Loop
    {
        get => _loop;
        set { if (_loop != value) { _loop = value; Apply(); } }
    }

    /// <summary>Whether the dedicated player is muted.</summary>
    public bool Muted
    {
        get => _muted;
        set { if (_muted != value) { _muted = value; Apply(); } }
    }

    /// <summary>Current decoder state.</summary>
    public VideoPlaybackState State => _openTimedOut ? VideoPlaybackState.Error : FileClosed ? VideoPlaybackState.Paused : Player.State;

    /// <summary>Number of frames published to this texture.</summary>
    public long FrameVersion { get; internal set; }

    /// <summary>Number of published frames using Apple pixel buffer import.</summary>
    public long ZeroCopyImportCount { get; internal set; }

    /// <summary>Starts or resumes playback.</summary>
    public void Play()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_playing && !_openTimedOut && State != VideoPlaybackState.Ended) return;
        _openTimedOut = false;
        _playing = true;
        Apply();
    }

    /// <summary>Retains the last accepted image and stops continuous ticks.</summary>
    public void Pause()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!_playing) return;
        _playing = false;
        Apply();
        ReleasePausedFile();
    }

    /// <summary>Seeks to a nonnegative position in seconds, including while paused.</summary>
    public void Seek(double seconds)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        // The player has no frame timestamps. Discard a pending paused image before
        // issuing a second seek so the old frame cannot satisfy the new request.
        if (_releasePausedFile && !_playing && !FileClosed && !_seek.HasValue &&
            _publishedSeek != SeekVersion && Player.State == VideoPlaybackState.Paused)
            CloseFile();
        _openTimedOut = false;
        _seek = seconds;
        if (FileClosed && !_suspended)
        {
            RestoreFile();
            return;
        }
        if (!_suspended) TrySeek();
        Wake();
    }

    private WebGPURenderer? Owner => _owner is not null && _owner.TryGetTarget(out WebGPURenderer? renderer) ? renderer : null;

    private void Apply()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (FileClosed && (!_playing || _suspended || _openTimedOut)) return;
        FileClosed = false;
        bool deferPlay = _releasePausedFile && _seek.HasValue;
        Player.ApplyProps(new VideoProps(_source, playing: _playing && !_suspended && !deferPlay, muted: _muted, loop: _loop));
        if (!_suspended) TrySeek();
        Wake();
    }

    // Android ignores seeks before asynchronous preparation finishes. A file opened
    // paused supplies no frame notification until the initial seek is issued.
    private void TrySeek()
    {
        if (_seek is not double seconds || (_releasePausedFile && Player.State == VideoPlaybackState.Loading)) return;
        _seek = null;
        SeekVersion++;
        _seekTarget = seconds;
        Player.Seek(seconds);
        if (_releasePausedFile && _playing)
            Player.ApplyProps(new VideoProps(_source, playing: true, muted: _muted, loop: _loop));
    }

    internal bool WaitForFile()
    {
        if (!_releasePausedFile || FileClosed || !_seek.HasValue) return false;
        TrySeek();
        return _seek.HasValue;
    }

    // Android can keep dispatching Binder traffic indefinitely on a paused decoder.
    // The converted GPU image is independent of the decoder once publication succeeds.
    internal void OnFramePublished(int stagedSeek)
    {
        FrameVersion++;
        _publishedSeek = stagedSeek;
        ReleasePausedFile();
    }

    private void ReleasePausedFile()
    {
        if (!_releasePausedFile || IsDisposed || FileClosed) return;
        if (!_suspended && (_playing || _publishedSeek != SeekVersion || _seek.HasValue)) return;
        if (Player.State != VideoPlaybackState.Paused || !(Player.DurationSeconds > 0)) return;

        CloseFile();
    }

    private void CloseFile()
    {
        _seek ??= _publishedSeek != SeekVersion ? _seekTarget : Player.PositionSeconds;
        FileClosed = true;
        Player.ApplyProps(new VideoProps(source: null));
    }

    internal void RestoreFile()
    {
        if (!FileClosed || _openTimedOut) return;
        FileClosed = false;
        Apply();
    }

    internal int Intent { get; private set; }

    private void Wake()
    {
        Intent++;
        _pausedTicks = 120;
        if (Owner is { } renderer && renderer.View?.FrameLoop != FrameLoop.Never) renderer.RequestRedraw();
    }

    void IVideoInvalidationHost.RequestVideoRedraw()
    {
        if (Interlocked.Exchange(ref _wake, 1) == 0 && Owner?.View is { FrameLoop: not FrameLoop.Never } view)
            view.InvalidateFromAnyThread();
    }

    internal bool Attach(WebGPURenderer renderer)
    {
        if (IsDisposed) return false;
        if (Interlocked.Exchange(ref _wake, 0) != 0 && !_releasePausedFile) _pausedTicks = 120;
        if (Owner is { } existing) return ReferenceEquals(renderer, existing);
        if (_owner is null) _owner = new(renderer);
        else _owner.SetTarget(renderer);
        Player.AttachInvalidationHost(this);
        if (_suspended)
        {
            _suspended = false;
            if (FileClosed) RestoreFile();
            else Apply();
        }
        return true;
    }

    internal void Suspend()
    {
        if (IsDisposed || _suspended) return;
        _suspended = true;
        _owner?.SetTarget(null!);
        Player.AttachInvalidationHost(null);
        if (FileClosed) return;
        if (_releasePausedFile && Player.State == VideoPlaybackState.Loading)
        {
            CloseFile();
            return;
        }
        if (!_releasePausedFile && !_playing && Player.DurationSeconds > 0) _seek ??= Player.PositionSeconds;
        Apply();
        ReleasePausedFile();
        if (!FileClosed) Player.NotifySurfacePurged();
    }

    private bool WaitingForFile => _releasePausedFile &&
        (_seek.HasValue || (!_playing && _publishedSeek != SeekVersion));

    internal bool WantsTick => !IsDisposed && !_suspended && !FileClosed &&
        State is not (VideoPlaybackState.Ended or VideoPlaybackState.Error) &&
        (WaitingForFile ? _pausedTicks > 0 : Player.WantsTick && (_playing || _pausedTicks > 0));

    internal bool Tick(float delta)
    {
        if (!WantsTick) return false;
        if (WaitingForFile)
        {
            // A successful seek request does not guarantee a frame. Keep the same
            // deadline through GPU publication, even if the player sends spurious wakes.
            if (_seek.HasValue && !WaitForFile()) return true;
            if (--_pausedTicks > 0) return false;
            _openTimedOut = true;
            CloseFile();
            return true;
        }
        if (!_playing) --_pausedTicks;
        VideoPlaybackState before = State;
        return Player.Tick(delta) || Player.HasNewFrame || before != State;
    }

    /// <summary>Copies settings to an independent player paused at the start.</summary>
    public override VideoTexture Clone()
    {
        var clone = new VideoTexture(_factory, _source) { Loop = Loop, Muted = Muted };
        TextureSource source = clone.Source;
        clone.Copy(this);
        clone.Source = source;
        return clone;
    }

    /// <summary>Disconnects wakeups, releases the owned player and queues the texture release.</summary>
    public override void Dispose()
    {
        if (IsDisposed) return;
        _owner?.SetTarget(null!);
        Player.AttachInvalidationHost(null);
        Player.Dispose();
        base.Dispose();
    }
}
