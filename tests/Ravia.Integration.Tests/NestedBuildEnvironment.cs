using System.Runtime.CompilerServices;

namespace Ravia.Integration.Tests;

/// <summary>
/// Gives the builds that these tests start a NuGet HTTP cache of their own. Without it a restore writes the package
/// and audit indexes of nuget.org into the cache of the user, which other builds on the machine share. Packages still
/// come from the normal packages folder, unless a test sets its own.
/// </summary>
internal static class NestedBuildEnvironment
{
    private const string HttpCache = "NUGET_HTTP_CACHE_PATH";

    [ModuleInitializer]
    internal static void Isolate()
    {
        string folder = Path.Combine(
            Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? Path.GetTempPath(),
            $"ravia-integration-nuget-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable(HttpCache, folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A build node that is still ending holds a file. The folder is in a temporary place.
            }
        };
    }
}
