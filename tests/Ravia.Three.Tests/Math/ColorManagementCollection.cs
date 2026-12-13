using Xunit;

namespace Ravia.Three.Tests.Math;

/// <summary>
/// Serializes tests that read or toggle the process-wide <see cref="ColorManagement"/> state (three.js keeps it
/// global too), so color tests never observe another test's <c>ColorManagement.Enabled = false</c>.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ColorManagementCollection
{
    public const string Name = "ColorManagement";
}
