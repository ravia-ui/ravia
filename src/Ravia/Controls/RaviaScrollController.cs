namespace Ravia;

internal enum ScrollCommandKind : byte
{
    None = 0,
    ScrollTo = 1,
    ScrollBy = 2,
    ScrollToStart = 3,
    ScrollToEnd = 4,
    EnsureRectVisible = 5,
    EnsureTestIdVisible = 6,
    EnsureKeyVisible = 7,
}

internal readonly struct ScrollPendingCommand
{
    public readonly uint Version;
    public readonly ScrollCommandKind Kind;
    public readonly float X;
    public readonly float Y;
    public readonly float Width;
    public readonly float Height;
    public readonly float Margin;
    public readonly bool HasX;
    public readonly bool HasY;
    public readonly uint TargetStableKey;
    public readonly string? TargetTestId;

    public ScrollPendingCommand(
        uint version,
        ScrollCommandKind kind,
        float x = 0f,
        float y = 0f,
        float width = 0f,
        float height = 0f,
        float margin = 0f,
        bool hasX = false,
        bool hasY = false,
        uint targetStableKey = 0u,
        string? targetTestId = null)
    {
        Version = version;
        Kind = kind;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Margin = margin;
        HasX = hasX;
        HasY = hasY;
        TargetStableKey = targetStableKey;
        TargetTestId = targetTestId;
    }
}

/// <summary>
/// Zero-GC imperative scroll controller bound declaratively via <c>&lt;ScrollView Controller="@_scroll"&gt;</c>.
/// Supports programmatic offset jumps, relative scrolling, and minimal scroll-into-view for rectangles,
/// <c>TestId</c> descendants, and <c>StableKey</c> nodes while preserving 0.0% idle CPU.
/// </summary>
public sealed class RaviaScrollController
{
    private readonly Lock _sync = new();
    private ScrollPendingCommand _pendingCommand;
    private uint _nextVersion;

    private IComponentHost? _attachedHost;
    private ComponentId _attachedOwnerId;
    private float _offsetX;
    private float _offsetY;
    private float _viewportWidth;
    private float _viewportHeight;
    private float _contentWidth;
    private float _contentHeight;

    /// <summary>True while this controller is actively bound to a mounted <c>&lt;ScrollView&gt;</c>.</summary>
    public bool IsAttached
    {
        get
        {
            lock (_sync)
            {
                return _attachedHost is not null;
            }
        }
    }

    /// <summary>Current horizontal scroll offset in logical points.</summary>
    public float OffsetX
    {
        get
        {
            lock (_sync)
            {
                return _offsetX;
            }
        }
    }

    /// <summary>Current vertical scroll offset in logical points.</summary>
    public float OffsetY
    {
        get
        {
            lock (_sync)
            {
                return _offsetY;
            }
        }
    }

    /// <summary>Current inner viewport width in logical points.</summary>
    public float ViewportWidth
    {
        get
        {
            lock (_sync)
            {
                return _viewportWidth;
            }
        }
    }

    /// <summary>Current inner viewport height in logical points.</summary>
    public float ViewportHeight
    {
        get
        {
            lock (_sync)
            {
                return _viewportHeight;
            }
        }
    }

    /// <summary>Current scrollable content width in logical points.</summary>
    public float ContentWidth
    {
        get
        {
            lock (_sync)
            {
                return _contentWidth;
            }
        }
    }

    /// <summary>Current scrollable content height in logical points.</summary>
    public float ContentHeight
    {
        get
        {
            lock (_sync)
            {
                return _contentHeight;
            }
        }
    }

    /// <summary>Maximum horizontal scroll offset (<c>max(0, ContentWidth - ViewportWidth)</c>).</summary>
    public float MaxOffsetX
    {
        get
        {
            lock (_sync)
            {
                return MathF.Max(0f, _contentWidth - _viewportWidth);
            }
        }
    }

    /// <summary>Maximum vertical scroll offset (<c>max(0, ContentHeight - ViewportHeight)</c>).</summary>
    public float MaxOffsetY
    {
        get
        {
            lock (_sync)
            {
                return MathF.Max(0f, _contentHeight - _viewportHeight);
            }
        }
    }

    /// <summary>
    /// Scrolls to absolute logical offsets (<paramref name="x"/>, <paramref name="y"/>), clamping to
    /// <c>[0, MaxOffset]</c> on enabled scroll axes (0 B GC).
    /// </summary>
    public void ScrollTo(float? x = null, float? y = null)
    {
        if (!x.HasValue && !y.HasValue)
        {
            return;
        }

        EnqueueCommand(
            ScrollCommandKind.ScrollTo,
            x: x ?? 0f,
            y: y ?? 0f,
            hasX: x.HasValue,
            hasY: y.HasValue);
    }

    /// <summary>
    /// Scrolls relatively by (<paramref name="dx"/>, <paramref name="dy"/>) logical points along enabled axes (0 B GC).
    /// </summary>
    public void ScrollBy(float dx, float dy) =>
        EnqueueCommand(ScrollCommandKind.ScrollBy, x: dx, y: dy, hasX: true, hasY: true);

    /// <summary>Scrolls to the leading edge (<c>0</c>) along enabled scroll axes (0 B GC).</summary>
    public void ScrollToStart() =>
        EnqueueCommand(ScrollCommandKind.ScrollToStart);

    /// <summary>Scrolls to the trailing edge (<c>MaxOffset</c>) along enabled scroll axes (0 B GC).</summary>
    public void ScrollToEnd() =>
        EnqueueCommand(ScrollCommandKind.ScrollToEnd);

    /// <summary>
    /// Performs the minimal scroll adjustment required to bring the content-space rectangle
    /// (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/>, <paramref name="height"/>)
    /// padded by <paramref name="marginPx"/> into view (0 B GC). Does not move if already visible.
    /// </summary>
    public void EnsureRectVisible(float x, float y, float width, float height, float marginPx = 0f) =>
        EnqueueCommand(
            ScrollCommandKind.EnsureRectVisible,
            x: x,
            y: y,
            width: MathF.Max(0f, float.IsFinite(width) ? width : 0f),
            height: MathF.Max(0f, float.IsFinite(height) ? height : 0f),
            margin: MathF.Max(0f, float.IsFinite(marginPx) ? marginPx : 0f));

    /// <summary>
    /// Performs the minimal scroll adjustment required to bring the descendant node carrying
    /// <c>TestId="<paramref name="testId"/>"</c> padded by <paramref name="marginPx"/> into view (0 B GC).
    /// </summary>
    public void EnsureTestIdVisible(string testId, float marginPx = 0f)
    {
        if (string.IsNullOrEmpty(testId))
        {
            return;
        }

        EnqueueCommand(
            ScrollCommandKind.EnsureTestIdVisible,
            margin: MathF.Max(0f, float.IsFinite(marginPx) ? marginPx : 0f),
            targetTestId: testId);
    }

    /// <summary>
    /// Performs the minimal scroll adjustment required to bring the descendant node with
    /// <paramref name="stableKey"/> padded by <paramref name="marginPx"/> into view (0 B GC).
    /// Intended for direct C# <see cref="FrameBuilder"/> code; prefer <see cref="EnsureTestIdVisible"/>
    /// from <c>.ravia</c> markup.
    /// </summary>
    public void EnsureKeyVisible(uint stableKey, float marginPx = 0f)
    {
        if (stableKey == 0u)
        {
            return;
        }

        EnqueueCommand(
            ScrollCommandKind.EnsureKeyVisible,
            margin: MathF.Max(0f, float.IsFinite(marginPx) ? marginPx : 0f),
            targetStableKey: stableKey);
    }

    internal uint CurrentCommandVersion
    {
        get
        {
            lock (_sync)
            {
                return _pendingCommand.Version;
            }
        }
    }

    internal ScrollPendingCommand PeekPendingCommand()
    {
        lock (_sync)
        {
            return _pendingCommand;
        }
    }

    internal void Attach(
        IComponentHost host,
        ComponentId ownerId,
        float offsetX,
        float offsetY,
        float viewportWidth,
        float viewportHeight,
        float contentWidth,
        float contentHeight)
    {
        lock (_sync)
        {
            _attachedHost = host;
            _attachedOwnerId = ownerId;
            _offsetX = offsetX;
            _offsetY = offsetY;
            _viewportWidth = viewportWidth;
            _viewportHeight = viewportHeight;
            _contentWidth = contentWidth;
            _contentHeight = contentHeight;
        }
    }

    internal void SyncMetrics(
        float offsetX,
        float offsetY,
        float viewportWidth,
        float viewportHeight,
        float contentWidth,
        float contentHeight)
    {
        lock (_sync)
        {
            _offsetX = offsetX;
            _offsetY = offsetY;
            _viewportWidth = viewportWidth;
            _viewportHeight = viewportHeight;
            _contentWidth = contentWidth;
            _contentHeight = contentHeight;
        }
    }

    internal void Detach(IComponentHost? expectedHost, ComponentId expectedOwnerId)
    {
        lock (_sync)
        {
            if (expectedHost is null ||
                (ReferenceEquals(_attachedHost, expectedHost) && _attachedOwnerId.Value == expectedOwnerId.Value))
            {
                _attachedHost = null;
                _attachedOwnerId = default;
            }
        }
    }

    internal void ConsumeCommand(uint appliedVersion)
    {
        if (appliedVersion == 0u)
        {
            return;
        }

        lock (_sync)
        {
            if (_pendingCommand.Version == appliedVersion)
            {
                _pendingCommand = default;
            }
        }
    }

    private void EnqueueCommand(
        ScrollCommandKind kind,
        float x = 0f,
        float y = 0f,
        float width = 0f,
        float height = 0f,
        float margin = 0f,
        bool hasX = false,
        bool hasY = false,
        uint targetStableKey = 0u,
        string? targetTestId = null)
    {
        IComponentHost? host;
        ComponentId ownerId;
        lock (_sync)
        {
            uint version = ++_nextVersion;
            if (version == 0u)
            {
                version = ++_nextVersion;
            }

            _pendingCommand = new ScrollPendingCommand(
                version,
                kind,
                x,
                y,
                width,
                height,
                margin,
                hasX,
                hasY,
                targetStableKey,
                targetTestId);
            host = _attachedHost;
            ownerId = _attachedOwnerId;
        }

        if (host is not null && ownerId.Value != 0u)
        {
            host.MarkComponentDirty(ownerId);
        }
    }
}
