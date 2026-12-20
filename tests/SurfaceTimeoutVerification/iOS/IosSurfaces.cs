using CoreAnimation;
using Ravia.Bridge;

namespace Ravia.Verification.Timeout;

internal sealed partial class ProbeSurface
{
    private CALayer? _layer;
    private UIButton? _button;
    public nint NativeLayerHandle => _layer?.Handle.Handle ?? 0;
    public nint NativeViewHandle => _button?.Handle.Handle ?? 0;

    private void CreateMarker()
    {
        if (Layer == NativeHostLayer.Underlay)
        {
            _layer = new CALayer { BackgroundColor = UIColor.Orange.CGColor };
            return;
        }
        _button = new UIButton(UIButtonType.System) { BackgroundColor = UIColor.Yellow };
        _button.SetTitle("Native", UIControlState.Normal);
        _button.TouchUpInside += Press;
    }

    private void Press(object? sender, EventArgs args) => Hit();

    private void ReleaseMarker()
    {
        if (_button is not null) _button.TouchUpInside -= Press;
        _button?.Dispose();
        _button = null;
        _layer?.Dispose();
        _layer = null;
    }
}
