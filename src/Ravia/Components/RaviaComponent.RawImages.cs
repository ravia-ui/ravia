namespace Ravia;

public abstract partial class RaviaComponent
{
    /// <summary>
    /// Optional bounded <see cref="ImageCacheManager"/> attached to the owning host (<c>null</c> when unmounted or
    /// headless without an image backend). Enables components such as <c>&lt;WebView&gt;</c> to stage and release
    /// transient raw RGBA8 textures outside <see cref="Render"/> without referencing <c>Ravia.Gpu</c>.
    /// </summary>
    protected ImageCacheManager? Images => _host?.Images;
}
