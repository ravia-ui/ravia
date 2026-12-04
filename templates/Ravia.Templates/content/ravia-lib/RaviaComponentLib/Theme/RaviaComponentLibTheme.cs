using Ravia;

namespace RaviaComponentLib.Theme;

/// <summary>
/// Optional cascading theme override for <c>RaviaComponentLib</c> components.
/// Libraries use built-in semantic Tailwind tokens by default and expose a typed
/// <see cref="CascadingParameterAttribute"/> record so consuming apps can customize colors
/// without colliding on app-owned GPU palette slots (<c>24..63</c>).
/// </summary>
/// <param name="BannerSurface">Optional override for the banner background <see cref="ColorToken"/>.</param>
/// <param name="BannerBorder">Optional override for the banner border <see cref="ColorToken"/>.</param>
/// <param name="IconTint">Optional override for the banner icon tint <see cref="ColorToken"/>.</param>
public sealed record RaviaComponentLibTheme(
    ColorToken? BannerSurface = null,
    ColorToken? BannerBorder = null,
    ColorToken? IconTint = null);
