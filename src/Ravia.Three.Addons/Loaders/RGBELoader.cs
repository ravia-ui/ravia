namespace Ravia.Three.Addons.Loaders;

/// <summary>Compatibility name for the Radiance HDR loader.</summary>
[Obsolete("Use HDRLoader instead.")]
public sealed class RGBELoader(IImageFetcher? fetcher = null) : HDRLoader(fetcher);
