// FilterRegistry (custom filters) is static: a test that adds a custom filter races tests that read the registry
// (ids, groups). The project is small, so its classes run one at a time.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
