using Xunit;

// These tests build in place, start apps and check frame allocations. Run the test classes one at a time, as in Ravia.Tests.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ravia.Integration.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;

[CollectionDefinition("M4d1DiagnosticsNonParallel", DisableParallelization = true)]
public sealed class M4d1DiagnosticsNonParallelCollection;

[CollectionDefinition("MacOsHostRegistry", DisableParallelization = true)]
public sealed class MacOsHostRegistryCollection;
