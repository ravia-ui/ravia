using Xunit;

namespace Ravia.Web.Tests;

[CollectionDefinition("WebZeroGc", DisableParallelization = true)]
public sealed class WebZeroGcCollection;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;
