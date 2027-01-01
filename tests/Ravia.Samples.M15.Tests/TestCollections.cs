using Xunit;

namespace Ravia.Samples.M15.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;

[CollectionDefinition("M4d1DiagnosticsNonParallel", DisableParallelization = true)]
public sealed class M4d1DiagnosticsNonParallelCollection;
