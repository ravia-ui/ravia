using Android.Window;

namespace Ravia.Host.Android;

public abstract partial class AndroidRaviaActivity
{
    private void InitializeAndroidBackNavigation()
    {
        if (_controller is null)
        {
            return;
        }

        _controller.CanHandleBackChanged += OnCanHandleBackChanged;
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            _backInvokedCallback = new RaviaBackAnimationCallback(this);
            SyncAndroidBackInvokedRegistration(_controller.CanHandleBack);
        }
        else if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _backInvokedCallback = new RaviaBackInvokedCallback(HandleAndroidBackInvoked);
            SyncAndroidBackInvokedRegistration(_controller.CanHandleBack);
        }
    }

    private void OnCanHandleBackChanged(bool canHandleBack)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            SyncAndroidBackInvokedRegistration(_controller?.CanHandleBack ?? false);
        }
    }

    private void SyncAndroidBackInvokedRegistration(bool canHandleBack)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || _backInvokedCallback is null)
        {
            return;
        }

        if (canHandleBack && !_backCallbackRegistered)
        {
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(
                IOnBackInvokedDispatcher.PriorityDefault,
                _backInvokedCallback);
            _backCallbackRegistered = true;
        }
        else if (!canHandleBack && _backCallbackRegistered)
        {
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backInvokedCallback);
            _backCallbackRegistered = false;
        }
    }

    private void HandleAndroidBackInvoked()
    {
        if (_controller is null || IsDestroyed)
        {
            return;
        }

        if (_controller.BackBlocked) return;
        if (_controller.HandleBack())
        {
            _choreographer?.RequestFrame();
        }
        else
        {
            SyncAndroidBackInvokedRegistration(false);
            Finish();
        }
    }

    private void HandleAndroidPredictiveBackEvent(in PredictiveBackEvent e)
    {
        if (_controller is null || IsDestroyed)
        {
            return;
        }

        bool blocked = _controller.BackBlocked;
        bool handled = _controller.HandlePredictiveBack(in e);
        if (blocked) return;
        if (handled || _controller.IsDirty)
        {
            _choreographer?.RequestFrame();
        }
        else if (e.Phase == PredictiveBackPhase.Committed)
        {
            SyncAndroidBackInvokedRegistration(false);
            Finish();
        }
    }

    [global::System.Runtime.Versioning.SupportedOSPlatform("android34.0")]
    private PredictiveBackEvent TranslateBackEvent(BackEvent backEvent, PredictiveBackPhase phase)
    {
        float scale = _surfaceView?.DpiScale is > 0f and float s ? s : 1f;
        float logicalX = backEvent.TouchX / scale;
        float logicalY = backEvent.TouchY / scale;
        float progress = Math.Clamp(backEvent.Progress, 0f, 1f);
        PredictiveBackEdge edge = backEvent.SwipeEdge == BackEventEdge.Right
            ? PredictiveBackEdge.Right
            : PredictiveBackEdge.Left;
        return new PredictiveBackEvent(phase, progress, logicalX, logicalY, edge);
    }

    private sealed class RaviaBackInvokedCallback(Action onBack) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked() => onBack();
    }

    [global::System.Runtime.Versioning.SupportedOSPlatform("android34.0")]
    private sealed class RaviaBackAnimationCallback(AndroidRaviaActivity owner)
        : Java.Lang.Object, IOnBackAnimationCallback
    {
        public void OnBackStarted(BackEvent backEvent)
        {
            PredictiveBackEvent evt = owner.TranslateBackEvent(backEvent, PredictiveBackPhase.Started);
            owner.HandleAndroidPredictiveBackEvent(in evt);
        }

        public void OnBackProgressed(BackEvent backEvent)
        {
            PredictiveBackEvent evt = owner.TranslateBackEvent(backEvent, PredictiveBackPhase.Progressed);
            owner.HandleAndroidPredictiveBackEvent(in evt);
        }

        public void OnBackInvoked()
        {
            var evt = new PredictiveBackEvent(PredictiveBackPhase.Committed, Progress: 1f);
            owner.HandleAndroidPredictiveBackEvent(in evt);
        }

        public void OnBackCancelled()
        {
            var evt = new PredictiveBackEvent(PredictiveBackPhase.Cancelled, Progress: 0f);
            owner.HandleAndroidPredictiveBackEvent(in evt);
        }
    }
}
