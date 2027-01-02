using Xunit;

// WPF initializes process-wide resources on STA threads. Running independent
// WPF fixtures concurrently can deadlock during that initialization.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
