using Xunit;

// VideoTexture tests share process-wide texture budgets and zero-GC measurements.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
