namespace Ravia.Tests;

/// <summary>Shared fixtures for the Lane D Wave 3a (WebView + interactive overlay seam) tests.</summary>
internal static class LaneDW3aTestSupport
{
    public static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Repository root (RaviaUi.slnx) not found.");
    }

    public static NativeHostPlacement Placement(
        float x,
        float y,
        float w,
        float h,
        float clipX = float.NaN,
        float clipY = float.NaN,
        float clipW = float.NaN,
        float clipH = float.NaN,
        bool visible = true) =>
        new(
            1u,
            visible,
            x,
            y,
            w,
            h,
            float.IsNaN(clipX) ? x : clipX,
            float.IsNaN(clipY) ? y : clipY,
            float.IsNaN(clipW) ? w : clipW,
            float.IsNaN(clipH) ? h : clipH,
            1f,
            new Corners(6f, 6f, 6f, 6f));
}
