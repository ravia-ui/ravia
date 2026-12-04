namespace Ravia.Host;

public sealed partial class ComponentScene<TRoot>
{
    /// <inheritdoc />
    public ComponentHost? DiagnosticsComponentHost => _host;

    /// <inheritdoc />
    public InteractionController? DiagnosticsInteractionController => _interaction;

    /// <inheritdoc />
    public bool HasSuppressedMobileGpuText => _host.TextInputStates.HasSuppressedGpuText;

    /// <inheritdoc />
    public void SetUseNativeTextInputOverlayForCapture(bool enabled, ref SceneInvalidation invalidation)
    {
        _host.TextInputStates.SetUseNativeTextInputOverlay(enabled, _host);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }
}
