namespace Ravia.Tests;

/// <summary>Helpers of the <c>Alpha3GapsTests</c> cases, used by more than one suite.</summary>
internal static class Alpha3GapsTestsSupport
{
    internal static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }
}
