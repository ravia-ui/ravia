namespace Ravia.Tests;

/// <summary>Helpers of the <c>PreWave9M16SyncTests</c> cases, used by more than one suite.</summary>
internal static class PreWave9M16SyncTestsSupport
{
    internal static string FindRepoRoot()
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

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
