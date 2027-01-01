using System.Text.RegularExpressions;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW3bBoundaryAbiAndZeroGcTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneDW3bBoundaryAbiAndZeroGcTestsSupport
{
    [GeneratedRegex("@_cdecl\\(\"([a-z0-9_]+)\"\\)")]
    internal static partial Regex CdeclRegex();

    [GeneratedRegex("EntryPoint = \"([a-z0-9_]+)\"")]
    internal static partial Regex EntryPointRegex();
}
