using Ravia.Host;
using Ravia.Host.iOS;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.iOS;

/// <summary>Bare net11.0-ios application delegate booting the shared M10 route switcher (pre-wave seams, projected wireframes, creating a scene, 1,000 meshes).</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : IosRaviaAppDelegate
{
    /// <summary>
    /// Four viewports (two 4x MSAA, one with depth) at 3x scale exceed the 32 MiB mobile default, which would
    /// omit the last one; the seam route needs every viewport resident (Ravia.Three scene targets have their own 80 MiB mobile budget).
    /// </summary>
    protected override ulong MaxViewportBytes => 64UL * 1024 * 1024;

    /// <inheritdoc />
    protected override IRaviaScene CreateScene()
    {
        HelmetBench.Probe = MemoryProbe.Read;
        HelmetBench.Gpu = Metal.MTLDevice.SystemDefault?.Name ?? "unknown";
        return new ComponentScene<M10Routes>(new M10Routes());
    }
}
