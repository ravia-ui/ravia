using Ravia.Host;
using Ravia.Host.iOS;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.iOS;

/// <summary>Bare net11.0-ios application delegate booting the shared M10 pre-wave seams page.</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : IosRaviaAppDelegate
{
    /// <summary>
    /// Four viewports (two 4x MSAA, one with depth) at 3x scale exceed the 32 MiB mobile default, which would
    /// omit the last one; the seam page needs every viewport resident.
    /// </summary>
    protected override ulong MaxViewportBytes => 64UL * 1024 * 1024;

    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<PrewaveSeams>(new PrewaveSeams());
}
