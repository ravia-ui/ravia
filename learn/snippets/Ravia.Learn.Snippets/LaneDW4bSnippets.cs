using Ravia.Bridge;
using Ravia.Host.MacOS;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Desktop-compilable (<c>net11.0</c>) Learn snippets for Wave 4b Slice D4b:
/// <see cref="NativeViewAdapter{TProps}"/>, <see cref="NativeView{TProps}"/>,
/// <see cref="INativeViewRegistry"/>, <see cref="MacOsNativeViewAdapter{TProps}"/>, and
/// <see cref="InMemoryNativeViewAdapter{TProps}"/>.
/// </summary>
public static class LaneDW4bSnippets
{
    public readonly record struct PayButtonProps(string Label, int AmountCents, bool Enabled);

    public static RaviaAppBuilder ConfigureNativeViews(RaviaAppBuilder builder) =>
        builder
            .UseNativeView<PayButtonProps>(
                "native.pay-button",
                static () => new InMemoryNativeViewAdapter<PayButtonProps>())
            .UseNativeView<PayButtonProps>(
                "native.macos-host",
                static _ => new StubMacOsPayButtonAdapter());

    public static RaviaBridgeServices RegisterOnBridge(RaviaBridgeServices services, IBridgeHostContext context) =>
        services
            .RegisterNativeView<PayButtonProps>("native.pay-button", static () => new InMemoryNativeViewAdapter<PayButtonProps>())
            .RegisterNativeView<PayButtonProps>("native.macos-host", context, static _ => new StubMacOsPayButtonAdapter());

    public sealed class StubMacOsPayButtonAdapter : MacOsNativeViewAdapter<PayButtonProps>
    {
        public PayButtonProps LastProps { get; private set; }

        protected override nint CreateNsView() => 0;

        protected override void OnPropsUpdated(in PayButtonProps previous, in PayButtonProps next, bool isInitial)
        {
            if (isInitial || previous != next)
            {
                LastProps = next;
            }
        }
    }

    public sealed class PayButtonHostComponent : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<bool> s_onOccluded =
            static (owner, occluded) => ((PayButtonHostComponent)owner).HandleOcclusion(occluded);

        private PayButtonProps _payProps = new("Pay $19.99", 1999, true);
        private bool _hideNative;
        private bool _isOccluded;

        public void SetAmount(int cents)
        {
            _payProps = _payProps with { AmountCents = cents };
            StateHasChanged();
        }

        public void SetHidden(bool hidden)
        {
            _hideNative = hidden;
            StateHasChanged();
        }

        private void HandleOcclusion(bool occluded)
        {
            _isOccluded = occluded;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out NativeView<PayButtonProps>? child, out ComponentId childId))
            {
                child = new NativeView<PayButtonProps>();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            child.ViewKey = "native.pay-button";
            child.Props = _payProps;
            child.Hidden = _hideNative;
            child.AccessibilityLabel = _isOccluded ? "Checkout paused" : "Apple Pay / Google Pay checkout button";
            child.Style = StyleOverride.None
                .WithWidth(Dimension.Percent(100f))
                .WithHeight(Dimension.Px(48f));
            child.OnOccludedChanged = new RaviaCallback<bool>(this, s_onOccluded);
            b.RenderChild(child, childId, paramsChanged: true);
        }
    }
}
