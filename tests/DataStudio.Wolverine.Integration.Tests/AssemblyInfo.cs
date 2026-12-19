using DataStudio.Wolverine.Integration.Tests;

// One postgres:17-alpine for the whole assembly, as in the other live suites: the isolation that matters is a database of each test class's own, so one server is enough. It is never another suite's
// container - see WolverineFixture.ReuseLabel.
[assembly: AssemblyFixture(typeof(WolverineFixture))]

// Two at a time: every class starts a real Wolverine (with its own agents), and this machine runs several agent sessions at once.
[assembly: CollectionBehavior(MaxParallelThreads = 2)]
