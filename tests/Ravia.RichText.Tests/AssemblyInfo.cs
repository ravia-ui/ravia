using Xunit;

// Preserve serial test class execution matching Ravia.Tests collection behavior.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ravia.RichText.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;
