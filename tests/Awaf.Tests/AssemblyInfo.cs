using Xunit;

// AwAUI's SingleViewApplicationLifetime uses a process-wide Application.Current singleton,
// so UI tests and store tests that share reactive defaults run sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
