using System.Runtime.InteropServices;

namespace Ravia.Tests.Fixtures;

/// <summary>The engine library a test project was built with. The build puts it in the test output; nothing else counts.</summary>
internal static class TestEngineLibrary
{
    internal static string FileName =>
        OperatingSystem.IsMacOS() ? "libravia_native.dylib"
        : OperatingSystem.IsWindows() ? "ravia_native.dll"
        : "libravia_native.so";

    /// <summary>
    /// The library in <paramref name="testOutput"/>: next to the assembly (Source mode), else in the runtime folder
    /// (Prebuilt mode). It never looks in <c>native/target</c>, where an older build can be left.
    /// </summary>
    internal static string Resolve(string testOutput)
    {
        string source = Path.Combine(testOutput, FileName);
        return File.Exists(source)
            ? source
            : Path.Combine(testOutput, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", FileName);
    }
}
