using Xunit;

// M10 sample routes mutate process-wide budgets, environment variables, and Ravia.Three defaults.
// Keep assembly-level test parallelization off so tests never observe each other's temporary state.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
