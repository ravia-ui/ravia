using Xunit;

// Preserve serial test class execution matching Ravia.Tests collection behavior.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ravia.Navigation.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;
