using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.OS;

namespace Ravia.Audio.Android;

/// <summary>
/// Pure C# Android <see cref="INowPlaying"/> implementation over built-in <see cref="MediaSession"/>,
/// <see cref="MediaMetadata"/>, <see cref="PlaybackState"/>, and <see cref="RaviaMediaPlaybackService"/>
/// (zero AndroidX, zero Media3/ExoPlayer, zero Kotlin).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidNowPlaying : INowPlaying, IDisposable
{
    private const int MaxArtworkDimensionPx = 512;

    private readonly AndroidAudioService _service;
    private readonly Context _context;
    private MediaSession? _session;
    private SessionCallback? _callback;
    private IAudioPlayer? _boundPlayer;
    private RemoteCommands _enabledCommands;
    private NowPlayingInfo _lastInfo;
    private string? _cachedArtworkPath;
    private Bitmap? _cachedArtwork;
    private bool _isActive;
    private bool _hasStartedService;
    private bool _isServiceForegrounded;
    private bool _isActivityForeground = true;
    private bool _disposed;

    public AndroidNowPlaying(AndroidAudioService service, Context context)
    {
        _service = service;
        _context = context;
    }

    public bool IsSupported => !_disposed;

    public bool IsActive => _isActive && !_disposed;

    public IAudioPlayer? BoundPlayer => _boundPlayer;

    public MediaSession.Token? SessionToken => _session?.SessionToken;

    public NowPlayingInfo CurrentInfo => _lastInfo;

    public Bitmap? CurrentArtwork => _cachedArtwork;

    public RemoteCommands EnabledCommands
    {
        get => _enabledCommands;
        set
        {
            if (_disposed)
            {
                return;
            }

            _enabledCommands = value;
            if (_isActive)
            {
                ApplyPlaybackStateAndService(isStoppingOrClearing: false);
            }
        }
    }

    public event Action<RemoteCommandEvent>? CommandReceived;

    public void BindPlayer(IAudioPlayer? player)
    {
        _boundPlayer = _disposed ? null : player;
    }

    public void Update(in NowPlayingInfo info)
    {
        if (_disposed)
        {
            return;
        }

        EnsureSession();
        _lastInfo = info;
        _isActive = true;

        Bitmap? previousArtwork = UpdateArtworkCache(info.ArtworkPath);
        try
        {
            UpdateSessionMetadata(in info);
            ApplyPlaybackStateAndService(isStoppingOrClearing: false);
        }
        finally
        {
            DisposeBitmapSafe(previousArtwork);
        }
    }

    public void Clear()
    {
        if (!_isActive && !_hasStartedService && !_isServiceForegrounded && _session is null)
        {
            _boundPlayer = null;
            return;
        }

        _isActive = false;
        _isServiceForegrounded = false;
        _boundPlayer = null;
        _lastInfo = default;
        Bitmap? previousArtwork = DetachCachedArtwork();

        if (_session is not null)
        {
            try
            {
                _session.SetMetadata(null);
                using var stoppedBuilder = new PlaybackState.Builder();
                stoppedBuilder.SetState(PlaybackStateCode.Stopped, 0L, 0f);
                stoppedBuilder.SetActions(0L);
                using PlaybackState? stoppedState = stoppedBuilder.Build();
                _session.SetPlaybackState(stoppedState);
                _session.Active = false;
            }
            catch
            {
                // Best-effort MediaSession deactivation during teardown.
            }
        }

        if (_hasStartedService)
        {
            _hasStartedService = false;
            DispatchServiceTransition(AndroidNowPlayingTransition.StopAndClear);
        }

        try
        {
            var mgr = _context.GetSystemService(Context.NotificationService) as NotificationManager;
            mgr?.Cancel(RaviaMediaPlaybackService.NotificationId);
        }
        catch
        {
            // Best-effort cancellation of any detached paused media notification.
        }

        RaviaMediaPlaybackService.DetachOwner(this);
        DisposeBitmapSafe(previousArtwork);
    }

    public void OnActivityForegroundChanged(bool isForeground)
    {
        _isActivityForeground = isForeground;
        if (_isActive && !_disposed && _lastInfo.PlaybackRate <= 0f)
        {
            ApplyPlaybackStateAndService(isStoppingOrClearing: false);
        }
    }

    internal void DispatchNotificationAction(AndroidNotificationActionKind kind)
    {
        if (_disposed)
        {
            return;
        }

        if (kind == AndroidNotificationActionKind.Stop)
        {
            EmitCommandAndClear(new RemoteCommandEvent(RemoteCommands.Stop));
            return;
        }

        RemoteCommands cmd = AndroidMediaSessionMapping.ToRemoteCommand(kind);
        if (cmd != RemoteCommands.None)
        {
            EmitCommand(new RemoteCommandEvent(cmd));
        }
    }

    internal void HandleServiceDismiss()
    {
        if (_disposed)
        {
            return;
        }

        bool emitStop = (_enabledCommands & RemoteCommands.Stop) != 0;
        _service.MainThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (emitStop)
            {
                CommandReceived?.Invoke(new RemoteCommandEvent(RemoteCommands.Stop));
            }

            Clear();
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Clear();
        _disposed = true;

        if (_session is not null)
        {
            try
            {
                _session.SetCallback(null);
                _session.Release();
                _session.Dispose();
            }
            catch
            {
                // Best-effort release.
            }

            _session = null;
        }

        _callback?.Dispose();
        _callback = null;
        DisposeArtwork();
    }

    private void EnsureSession()
    {
        if (_session is not null)
        {
            return;
        }

        _session = new MediaSession(_context, "RaviaAudio");
        _callback = new SessionCallback(this);
        _session.SetCallback(_callback);
        RaviaMediaPlaybackService.AttachOwner(this);
    }

    private void UpdateSessionMetadata(in NowPlayingInfo info)
    {
        if (_session is null)
        {
            return;
        }

        using var builder = new MediaMetadata.Builder();
        builder.PutString(MediaMetadata.MetadataKeyTitle, info.Title ?? string.Empty);
        if (!string.IsNullOrEmpty(info.Artist))
        {
            builder.PutString(MediaMetadata.MetadataKeyArtist, info.Artist);
        }

        if (!string.IsNullOrEmpty(info.Album))
        {
            builder.PutString(MediaMetadata.MetadataKeyAlbum, info.Album);
        }

        long durationMs = info.DurationSeconds > 0 && double.IsFinite(info.DurationSeconds)
            ? (long)(info.DurationSeconds * 1000.0)
            : -1L;
        builder.PutLong(MediaMetadata.MetadataKeyDuration, durationMs);

        if (_cachedArtwork is not null)
        {
            builder.PutBitmap(MediaMetadata.MetadataKeyArt, _cachedArtwork);
        }

        using MediaMetadata? metadata = builder.Build();
        _session.SetMetadata(metadata);
    }

    private void ApplyPlaybackStateAndService(bool isStoppingOrClearing)
    {
        if (_session is null)
        {
            return;
        }

        bool isPlaying = _lastInfo.PlaybackRate > 0f;
        long actions = (long)AndroidMediaSessionMapping.ToAndroidActions(_enabledCommands);
        long positionMs = _lastInfo.ElapsedSeconds >= 0 && double.IsFinite(_lastInfo.ElapsedSeconds)
            ? (long)(_lastInfo.ElapsedSeconds * 1000.0)
            : 0L;
        PlaybackStateCode code = isStoppingOrClearing
            ? PlaybackStateCode.Stopped
            : isPlaying ? PlaybackStateCode.Playing : PlaybackStateCode.Paused;

        using var stateBuilder = new PlaybackState.Builder();
        stateBuilder.SetActions(actions);
        stateBuilder.SetState(code, positionMs, isPlaying ? _lastInfo.PlaybackRate : 0f, SystemClock.ElapsedRealtime());
        using PlaybackState? state = stateBuilder.Build();
        _session.SetPlaybackState(state);
        _session.Active = _isActive && !isStoppingOrClearing;

        RaviaMediaPlaybackService.AttachOwner(this);
        AndroidNowPlayingTransition transition = AndroidNowPlayingPolicy.ComputeTransition(
            isActive: _isActive,
            isPlaying: isPlaying,
            isActivityForeground: _isActivityForeground,
            isStoppingOrClearing: isStoppingOrClearing,
            isServiceForegrounded: _isServiceForegrounded);

        if (transition == AndroidNowPlayingTransition.None)
        {
            return;
        }

        if (transition == AndroidNowPlayingTransition.StartOrUpdateForeground ||
            (transition == AndroidNowPlayingTransition.UpdatePausedForeground && _isServiceForegrounded) ||
            _hasStartedService)
        {
            DispatchServiceTransition(transition);
        }
    }

    private void DispatchServiceTransition(AndroidNowPlayingTransition transition)
    {
        try
        {
            using var intent = new Intent(_context, typeof(RaviaMediaPlaybackService));
            intent.SetAction(RaviaMediaPlaybackService.ActionForTransition(transition));
            if (transition == AndroidNowPlayingTransition.StartOrUpdateForeground)
            {
                _context.StartForegroundService(intent);
                _hasStartedService = true;
                _isServiceForegrounded = true;
            }
            else if (transition == AndroidNowPlayingTransition.UpdatePausedForeground)
            {
                if (!_isServiceForegrounded)
                {
                    return;
                }

                _context.StartForegroundService(intent);
                _hasStartedService = true;
                _isServiceForegrounded = true;
            }
            else if (transition == AndroidNowPlayingTransition.StopAndClear)
            {
                _isServiceForegrounded = false;
                _hasStartedService = false;
                _ = _context.StopService(intent);
            }
            else
            {
                _context.StartService(intent);
                _isServiceForegrounded = false;
            }
        }
        catch
        {
            // Never crash playback if OS restricts foreground start on an unsupported configuration.
        }
    }

    private void EmitCommand(RemoteCommandEvent evt)
    {
        if (_disposed)
        {
            return;
        }

        _service.MainThread.Post(() =>
        {
            if (!_disposed)
            {
                CommandReceived?.Invoke(evt);
            }
        });
    }

    private void EmitCommandAndClear(RemoteCommandEvent evt)
    {
        if (_disposed)
        {
            return;
        }

        _service.MainThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            CommandReceived?.Invoke(evt);
            Clear();
        });
    }

    private Bitmap? UpdateArtworkCache(string? artworkPath)
    {
        if (string.Equals(_cachedArtworkPath, artworkPath, StringComparison.Ordinal))
        {
            return null;
        }

        Bitmap? previous = DetachCachedArtwork();
        _cachedArtworkPath = artworkPath;
        if (string.IsNullOrWhiteSpace(artworkPath) || !File.Exists(artworkPath))
        {
            return previous;
        }

        try
        {
            using var boundsOpts = new BitmapFactory.Options { InJustDecodeBounds = true };
            _ = BitmapFactory.DecodeFile(artworkPath, boundsOpts);
            int width = boundsOpts.OutWidth;
            int height = boundsOpts.OutHeight;
            if (width <= 0 || height <= 0)
            {
                return previous;
            }

            int sampleSize = 1;
            while ((width / sampleSize) > MaxArtworkDimensionPx || (height / sampleSize) > MaxArtworkDimensionPx)
            {
                sampleSize *= 2;
            }

            using var decodeOpts = new BitmapFactory.Options { InSampleSize = sampleSize };
            _cachedArtwork = BitmapFactory.DecodeFile(artworkPath, decodeOpts);
        }
        catch
        {
            DisposeArtwork();
        }

        return previous;
    }

    private Bitmap? DetachCachedArtwork()
    {
        Bitmap? existing = _cachedArtwork;
        _cachedArtwork = null;
        _cachedArtworkPath = null;
        return existing;
    }

    private void DisposeArtwork()
    {
        DisposeBitmapSafe(DetachCachedArtwork());
    }

    private static void DisposeBitmapSafe(Bitmap? bitmap)
    {
        if (bitmap is null)
        {
            return;
        }

        try
        {
            bitmap.Dispose();
        }
        catch
        {
            // Best-effort bitmap cleanup.
        }
    }

    private sealed class SessionCallback(AndroidNowPlaying owner) : MediaSession.Callback
    {
        public override void OnPlay() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.Play));

        public override void OnPause() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.Pause));

        public override void OnStop() => owner.EmitCommandAndClear(new RemoteCommandEvent(RemoteCommands.Stop));

        public override void OnSkipToNext() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.NextTrack));

        public override void OnSkipToPrevious() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.PreviousTrack));

        public override void OnFastForward() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.SkipForward));

        public override void OnRewind() => owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.SkipBackward));

        public override void OnSeekTo(long pos) =>
            owner.EmitCommand(new RemoteCommandEvent(RemoteCommands.ChangePlaybackPosition, PositionSeconds: Math.Max(0L, pos) / 1000.0));
    }
}
