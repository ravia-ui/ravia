using Xunit;

// Many tests here check that a frame allocates 0 bytes or count cached renders. They failed at random, each time in a
// different test, when other test classes ran beside them in the same process. Run the test classes one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
