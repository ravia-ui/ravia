using Android.Graphics;
using Android.OS;
using Android.Views;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Verification.Timeout;

internal sealed partial class ProbeSurface : IAndroidNativeHostSurface
{
    public View? NativeView { get; private set; }

    private void CreateMarker()
    {
        if (Layer == NativeHostLayer.Underlay)
        {
            NativeView = new SurfaceMarker(Application.Context);
            return;
        }
        NativeView = new View(Application.Context);
        NativeView.SetBackgroundColor(Color.Yellow);
        NativeView.ContentDescription = "Native";
        NativeView.Click += Press;
    }

    private void Press(object? sender, EventArgs args) => Hit();

    private void ReleaseMarker()
    {
        if (NativeView is null) return;
        if (Layer == NativeHostLayer.InteractiveOverlay) NativeView.Click -= Press;
        NativeView.Dispose();
        NativeView = null;
    }
}

internal sealed class DeferredRedraw(Action redraw) : IDisposable
{
    private readonly Handler _handler = new(Looper.MainLooper!);
    private readonly Java.Lang.Runnable _work = new(redraw);

    internal void Post()
    {
        _handler.RemoveCallbacks(_work);
        _handler.PostDelayed(_work, 250);
    }

    public void Dispose()
    {
        _handler.RemoveCallbacks(_work);
        _work.Dispose();
        _handler.Dispose();
    }
}

internal sealed class SurfaceMarker : SurfaceView, ISurfaceHolderCallback
{
    internal SurfaceMarker(global::Android.Content.Context context) : base(context)
    {
        SetZOrderOnTop(false);
        Holder!.SetFormat(Format.Opaque);
    }

    protected override void OnAttachedToWindow()
    {
        Holder!.AddCallback(this);
        base.OnAttachedToWindow();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        Holder!.RemoveCallback(this);
    }

    public void SurfaceCreated(ISurfaceHolder holder) => PaintMarker(holder);
    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height) => PaintMarker(holder);
    public void SurfaceDestroyed(ISurfaceHolder holder) { }

    private static void PaintMarker(ISurfaceHolder holder)
    {
        if (holder.Surface?.IsValid != true) return;
        var canvas = holder.LockCanvas();
        if (canvas is null) return;
        try { canvas.DrawColor(Color.Magenta); }
        finally { holder.UnlockCanvasAndPost(canvas); }
    }
}
