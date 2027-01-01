using System.Runtime.CompilerServices;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW2MultiWindowAndFileDropTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneDW2MultiWindowAndFileDropTestsSupport
{
    internal static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        DirectoryInfo? dir = Directory.GetParent(callerPath);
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
