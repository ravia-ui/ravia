namespace Ravia.Host.Android;

/// <summary>
/// Decides when a posted frame callback counts as lost and has to be posted again. Choreographer may drop one: Samsung's
/// build skips the animation callbacks of a frame it still attributes to the background, which includes the first frame
/// after the app returns. Without a retry the driver waits forever for that callback and ignores every later request.
/// Holds no Android types, so the desktop tests link this file.
/// </summary>
internal struct FrameDeliveryWatch
{
    /// <summary>How long a callback may stay out after it was due. A frame normally arrives within one refresh.</summary>
    internal const long TimeoutMilliseconds = 100;

    /// <summary>The longest wait between retries, reached by doubling while callbacks keep getting lost.</summary>
    internal const long MaxTimeoutMilliseconds = 800;

    private long _dueMilliseconds;
    private int _losses;
    private bool _awaiting;
    private bool _checkPosted;

    /// <summary>Records a posted callback. Returns the delay of the check to post, or 0 while an earlier check is still pending.</summary>
    internal long Posted(long nowMilliseconds, long callbackDelayMilliseconds = 0)
    {
        _awaiting = true;
        long wait = callbackDelayMilliseconds + Math.Min(TimeoutMilliseconds << _losses, MaxTimeoutMilliseconds);
        _dueMilliseconds = nowMilliseconds + wait;
        if (_checkPosted) return 0;
        _checkPosted = true;
        return wait;
    }

    /// <summary>Records that the callback arrived. A check that is still pending ends by itself.</summary>
    internal void Delivered()
    {
        _awaiting = false;
        _losses = 0;
    }

    /// <summary>Records that the callback was cancelled. Returns whether a pending check has to be removed.</summary>
    internal bool Cancelled()
    {
        Delivered();
        bool pending = _checkPosted;
        _checkPosted = false;
        return pending;
    }

    /// <summary>
    /// Runs a due check. Returns whether the callback is lost; the caller then posts it again and calls <see cref="Posted"/>.
    /// Otherwise <paramref name="nextCheckMilliseconds"/> is the delay of the next check, or 0 when none is needed.
    /// </summary>
    internal bool Check(long nowMilliseconds, out long nextCheckMilliseconds)
    {
        _checkPosted = false;
        nextCheckMilliseconds = 0;
        if (!_awaiting) return false;
        long left = _dueMilliseconds - nowMilliseconds;
        if (left <= 0)
        {
            _losses = Math.Min(_losses + 1, 3);
            return true;
        }

        _checkPosted = true;
        nextCheckMilliseconds = left;
        return false;
    }
}
