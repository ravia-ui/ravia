using Xunit;

// Preserve serial execution for exact 0-byte GC assertions and native library identity probes.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ravia.Engine.Tests;

[CollectionDefinition("EngineHeadlessAndZeroGc", DisableParallelization = true)]
public sealed class EngineHeadlessAndZeroGcCollection;
