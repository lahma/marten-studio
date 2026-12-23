# AGENTS.md: the Wolverine module

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the Wolverine module. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** The module's rule and decision: [wolverine.md](../../docs/maintainers/wolverine.md) (D57); the module seam it joins the shell through: [kafka.md](../../docs/maintainers/kafka.md#d34) (D34) and [the shell's file](../DataStudio/AGENTS.md); authorization: [authorization.md](../../docs/maintainers/authorization.md) (D4, D5); [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 5, 6, 7, 16 and 18; its one package: [build/AGENTS.md](../../build/AGENTS.md) (the package budget).

## Hard rules

18. **In the Wolverine module, a read never sends, runs, migrates or claims.** The module reads a message store only through the members of
    Wolverine's store API on the allow-list of `WolverineCallAllowListTests`: never `MessageStoreCollection.FindAllAsync()` or a tenancy's
    refresh (which migrates a newly found tenant database), never a member of `IMessageBus`, `IMessageInbox` or `IMessageOutbox`, never a read
    that deserializes a body. Its only writes are replay and discard of dead letters, capability-gated and audited. Full text: hard rule 18.

## Design decisions

**D57 — The Wolverine module reads a message store only through Wolverine's own store API, on a resource of its own, and a read never sends,
runs, migrates or claims.** No SQL and no driver: it references the shell and `WolverineFx` only (`WolverineFenceTests`). It lists the stores
`IWolverineRuntime.Stores` already holds and refreshes nothing, and every read is bounded and runs under `QueryTimeout`.
`WolverineStoreResource(Store, TenantId, Capability)` is asked of `StoreAuthorizationPolicy` on every data call and of
`WriteAuthorizationPolicy` for replay and discard (`ReplayDeadLetters`, `DiscardDeadLetters`, both off by default). A body is shown by `JsonView`,
as text or as its size, never deserialized into a CLR type. A host may add its own audit sink, replay gate, confirmation and write hook, and none of them can
allow what a capability or a policy refused. Events 9700 to 9749. Full text: [wolverine.md](../../docs/maintainers/wolverine.md#d57).
