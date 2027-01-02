using Xunit;

// Allocation tests and process-wide registries require serial execution per assembly.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ravia.Controls.Rendering.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;
