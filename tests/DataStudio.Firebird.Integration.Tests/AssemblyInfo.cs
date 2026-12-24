// Three servers at most, one per version, and this machine runs several agent sessions at once.
[assembly: CollectionBehavior(MaxParallelThreads = 3)]
