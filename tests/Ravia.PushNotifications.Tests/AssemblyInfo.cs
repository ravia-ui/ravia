using Xunit;

// Allocation tests and the process-wide registries need the process for themselves, so the test classes run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
