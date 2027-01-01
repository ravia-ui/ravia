using Xunit;

namespace Ravia.Tools.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;

[CollectionDefinition("LaneEW3bNonParallel", DisableParallelization = true)]
public sealed class LaneEW3bNonParallelCollection;

[CollectionDefinition("M4d1DiagnosticsNonParallel", DisableParallelization = true)]
public sealed class M4d1DiagnosticsNonParallelCollection;
