// The app-wide log (AppLog) and the click trace are static. A test that points the log at its own folder (the PRJ-9 privacy
// goal test) races any test running beside it that also logs (fallback voices, click traces): the other test's line can lock
// or land in that folder. Core tests are fast, so they run one class at a time instead.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
