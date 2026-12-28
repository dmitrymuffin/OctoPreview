using Xunit;

// One at a time. The suite runs in well under a second, so parallelism buys
// nothing, and several of these tests reach the same process-wide things: the
// deferred config writer has one pending slot, and anything that saves settings
// without being told where writes to the one path the tool really uses.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
