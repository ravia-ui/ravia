using Ravia.Navigation;

namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Self-contained Lane B (<c>B6a</c>) showcase demonstrating compile-time tree-shaken Web CSS
/// (responsive breakpoints, RTL logical utilities, gradients, arbitrary opacity), inline SVG/icon assets,
/// and semantic <see cref="Link"/> / <see cref="NavLink"/> SPA History routing.
/// </summary>
public partial class WebCssSpaLinksShowcase
{
    private const string BadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='none' stroke='#38bdf8' stroke-width='2'>" +
        "<polygon points='12 2 19 21 12 17 5 21 12 2'/></svg>";

    private int _clicks;

    [CascadingParameter]
    private INavigator? Navigator { get; set; }

    private string CurrentUrl =>
        !string.IsNullOrEmpty(Navigator?.CurrentPath)
            ? Navigator.CurrentPath
            : !string.IsNullOrEmpty(History?.CurrentUrl)
                ? History.CurrentUrl
                : "/";

    private void BumpClicks()
    {
        _clicks++;
        StateHasChanged();
    }
}
