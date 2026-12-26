using Ravia;

namespace RaviaNativePlugin;

/// <summary>Value-equatable props passed to <see cref="PluginIdentPreview"/> with 0 B steady-state GC.</summary>
/// <param name="Active">Whether the native preview surface is actively running.</param>
/// <param name="ShowOverlay">Whether optional native overlay guides are visible.</param>
public readonly record struct PluginIdentPreviewProps(bool Active = true, bool ShowOverlay = false);

/// <summary>
/// Portable <see cref="RaviaComponent"/> hosting a platform <see cref="NativeViewAdapter{TProps}"/>
/// under <see cref="ViewKey"/> with an automatic portable fallback when no adapter is registered.
/// </summary>
public sealed class PluginIdentPreview : RaviaComponent
{
    /// <summary>Logical <see cref="INativeViewRegistry"/> key for this preview control.</summary>
    public const string ViewKey = "RaviaNativePlugin.Preview";

    /// <summary>Current preview props.</summary>
    public PluginIdentPreviewProps Props { get; set; } = new(Active: true);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
        if (Bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? registry) &&
            registry.Contains<PluginIdentPreviewProps>(ViewKey))
        {
            if (!b.TryGetChild(id, callSiteId: 1u, stableKey: 1u, out NativeView<PluginIdentPreviewProps>? nativeView, out ComponentId childId))
            {
                nativeView = new NativeView<PluginIdentPreviewProps> { ViewKey = ViewKey };
                childId = b.MountChild(id, callSiteId: 1u, stableKey: 1u, nativeView);
            }

            nativeView.ViewKey = ViewKey;
            nativeView.Props = Props;
            b.RenderChild(nativeView, childId, paramsChanged: true);
            return;
        }

        b.Text(Style.Default, "Preview unavailable on this platform"u8, id.Value, 2u);
    }
}
