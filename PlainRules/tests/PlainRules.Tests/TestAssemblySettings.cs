// RuleEngine.DefaultTimeout is static and one test lowers it to 50 ms: run classes one at a time so no other rule test
// runs under that limit.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
