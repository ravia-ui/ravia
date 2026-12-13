namespace Ravia.Audio;

/// <summary>
/// Deterministic, hardware-free <see cref="IAudioService"/> for tests and previews. Time only moves through
/// <see cref="AdvanceTime"/>; events are raised synchronously; interruptions, route changes and remote commands are simulated
/// and drive the same <see cref="AudioFocusPolicy"/>/<see cref="NowPlayingBinder"/> rules as the platform adapters.
/// </summary>
public sealed class InMemoryAudioService : IAudioService
{
    private readonly List<InMemoryAudioPlayer> _players = [];

    /// <summary>Creates the service.</summary>
    /// <param name="maxPolyphony">Sound-effect voices (default 8).</param>
    public InMemoryAudioService(int maxPolyphony = 8)
    {
        Session = new InMemoryAudioSession();
        SoundEffects = new InMemorySoundEffects(this, maxPolyphony);
        NowPlaying = new InMemoryNowPlaying();
        Microphone = new InMemoryAudioCapture(this);
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>The simulated session.</summary>
    public InMemoryAudioSession Session { get; }

    /// <summary>The simulated sound effects.</summary>
    public InMemorySoundEffects SoundEffects { get; }

    /// <summary>The simulated Now Playing center.</summary>
    public InMemoryNowPlaying NowPlaying { get; }

    /// <summary>The simulated microphone.</summary>
    public InMemoryAudioCapture Microphone { get; }

    /// <summary>Live (not disposed) players.</summary>
    public IReadOnlyList<InMemoryAudioPlayer> Players => _players;

    /// <summary>Simulated monotonic clock in milliseconds (also the <see cref="AudioUiNotifier"/> clock).</summary>
    public long NowMs { get; private set; }

    /// <summary>When set, <see cref="CreateUiNotifier"/> posts into this queue instead of running inline.</summary>
    public ManualUiPoster? ManualPoster { get; set; }

    /// <summary>Denies the native microphone prompt (used when no <c>IPermissions</c> service decides).</summary>
    public bool DenyMicrophone
    {
        get => Microphone.DenyPermission;
        set => Microphone.DenyPermission = value;
    }

    /// <summary>Auto-activate the session before the first <see cref="IAudioPlayer.Play"/> (mirrors iOS).</summary>
    public bool AutoActivateSession { get; set; } = true;

    IAudioSession IAudioService.Session => Session;

    ISoundEffects IAudioService.SoundEffects => SoundEffects;

    INowPlaying IAudioService.NowPlaying => NowPlaying;

    IAudioCapture IAudioService.Microphone => Microphone;

    /// <inheritdoc cref="IAudioService.CreatePlayer" />
    public InMemoryAudioPlayer CreatePlayer(in AudioPlayerOptions options = default)
    {
        var player = new InMemoryAudioPlayer(this, in options);
        _players.Add(player);
        return player;
    }

    IAudioPlayer IAudioService.CreatePlayer(in AudioPlayerOptions options) => CreatePlayer(in options);

    /// <inheritdoc />
    public AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread)
    {
        ManualUiPoster? poster = ManualPoster;
        Func<Action, bool> post = poster is null ? RunInline : poster.Post;
        return new AudioUiNotifier(owner, onUiThread, post, ClockMs);
    }

    /// <summary>Moves simulated time forward: finishes sound-effect voices, fires the idle stop and advances playing players.</summary>
    public void AdvanceTime(TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero)
        {
            return;
        }

        NowMs += (long)elapsed.TotalMilliseconds;
        SoundEffects.OnClockAdvanced(NowMs);
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            _players[i].AdvanceTime(elapsed.TotalSeconds);
        }
    }

    /// <summary>Raises an interruption and applies <see cref="AudioFocusPolicy"/> to every player.</summary>
    public void SimulateInterruption(in AudioInterruption interruption)
    {
        Session.Raise(in interruption);
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            InMemoryAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnInterruption(in interruption, p.State == AudioPlayerState.Playing));
        }
    }

    /// <summary>Raises an Android-style audio-focus change (code from <see cref="AudioFocusCodes"/>) and applies the policy.</summary>
    public void SimulateFocusChange(int androidFocusCode)
    {
        AudioFocusChange change = AudioFocusCodes.Map(androidFocusCode);
        if (AudioFocusCodes.TryToInterruption(change, out AudioInterruption interruption))
        {
            Session.Raise(in interruption);
        }

        for (int i = _players.Count - 1; i >= 0; i--)
        {
            InMemoryAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnFocusChange(change, p.State == AudioPlayerState.Playing));
        }
    }

    /// <summary>Raises a route change and applies <see cref="AudioFocusPolicy"/> to every player.</summary>
    public void SimulateRouteChange(in AudioRouteChange change)
    {
        Session.Raise(in change);
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            InMemoryAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnRouteChange(in change, p.State == AudioPlayerState.Playing));
        }
    }

    /// <summary>Delivers a remote command (when enabled) through <see cref="INowPlaying.CommandReceived"/>.</summary>
    public bool SimulateRemoteCommand(in RemoteCommandEvent command) => NowPlaying.Raise(in command);

    internal void Remove(InMemoryAudioPlayer player) => _ = _players.Remove(player);

    private static bool RunInline(Action action)
    {
        action();
        return true;
    }

    private long ClockMs() => NowMs;
}

/// <summary>Test UI poster: queues posted actions until <see cref="Drain"/> runs them (simulating the UI thread).</summary>
public sealed class ManualUiPoster
{
    private readonly Queue<Action> _queue = new(4);
    private long _posts;

    /// <summary>Actions waiting for <see cref="Drain"/>.</summary>
    public int PendingCount
    {
        get
        {
            lock (_queue)
            {
                return _queue.Count;
            }
        }
    }

    /// <summary>Total posts accepted.</summary>
    public long PostCount => Interlocked.Read(ref _posts);

    /// <summary>Thread used by the last <see cref="Drain"/> (the simulated UI thread).</summary>
    public int? LastDrainThreadId { get; private set; }

    /// <summary>Queues an action (thread-safe).</summary>
    public bool Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_queue)
        {
            _queue.Enqueue(action);
        }

        _ = Interlocked.Increment(ref _posts);
        return true;
    }

    /// <summary>Runs every queued action on the calling thread; returns how many ran.</summary>
    public int Drain()
    {
        LastDrainThreadId = Environment.CurrentManagedThreadId;
        int ran = 0;
        while (true)
        {
            Action? next;
            lock (_queue)
            {
                if (!_queue.TryDequeue(out next))
                {
                    return ran;
                }
            }

            next();
            ran++;
        }
    }
}

/// <summary>Simulated <see cref="IAudioSession"/>.</summary>
public sealed class InMemoryAudioSession : IAudioSession
{
    /// <inheritdoc />
    public AudioSessionCategory Category { get; private set; } = AudioSessionCategory.SoloAmbient;

    /// <inheritdoc />
    public bool IsActive { get; private set; }

    /// <inheritdoc />
    public AudioOutputPort CurrentOutput { get; set; } = AudioOutputPort.BuiltInSpeaker;

    /// <summary>Options passed to the last activation.</summary>
    public AudioSessionOptions Options { get; private set; }

    /// <summary>Number of successful activations.</summary>
    public int ActivationCount { get; private set; }

    /// <summary>When <c>true</c>, activation fails (another app holds exclusive audio).</summary>
    public bool FailActivation { get; set; }

    /// <inheritdoc />
    public event Action<AudioInterruption>? Interrupted;

    /// <inheritdoc />
    public event Action<AudioRouteChange>? RouteChanged;

    /// <inheritdoc />
    public ValueTask<bool> ActivateAsync(AudioSessionCategory category, AudioSessionOptions options = AudioSessionOptions.None, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (FailActivation)
        {
            return ValueTask.FromResult(false);
        }

        Category = category;
        Options = options;
        IsActive = true;
        ActivationCount++;
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void Deactivate() => IsActive = false;

    internal void Raise(in AudioInterruption interruption) => Interrupted?.Invoke(interruption);

    internal void Raise(in AudioRouteChange change)
    {
        CurrentOutput = change.NewOutput;
        RouteChanged?.Invoke(change);
    }
}

/// <summary>Simulated <see cref="INowPlaying"/> recording the last published metadata.</summary>
public sealed class InMemoryNowPlaying : INowPlaying
{
    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public RemoteCommands EnabledCommands { get; set; }

    /// <summary>Last published metadata, or <c>null</c> after <see cref="Clear"/>.</summary>
    public NowPlayingInfo? Current { get; private set; }

    /// <summary>Number of <see cref="Update"/> calls.</summary>
    public int UpdateCount { get; private set; }

    /// <summary>Number of event subscribers (tests assert unsubscription).</summary>
    public int SubscriberCount => CommandReceived?.GetInvocationList().Length ?? 0;

    /// <inheritdoc />
    public event Action<RemoteCommandEvent>? CommandReceived;

    /// <inheritdoc />
    public void Update(in NowPlayingInfo info)
    {
        Current = info;
        UpdateCount++;
    }

    /// <inheritdoc />
    public void Clear() => Current = null;

    internal bool Raise(in RemoteCommandEvent command)
    {
        if ((EnabledCommands & command.Command) == 0)
        {
            return false;
        }

        CommandReceived?.Invoke(command);
        return true;
    }
}
