# AGENTS.md: the Kafka module, its engine, its driver and its Wolverine adapter

The [root AGENTS.md](../../AGENTS.md) applies here as everywhere: what the product is, its two constraints, the hard rules and decisions that hold in every directory, and the index of all of them. This file holds what applies only to the Kafka module, its engine, its Confluent.Kafka driver and its Wolverine adapter. Rules and decisions keep their numbers wherever they live; each one's full text is in the topic document it names, which wins where they differ.

**Read first.** The engine (`DataStudio.Kafka.Core`), reads, scans, predicates, decoders, redaction, the seams, the pages, authorization, capabilities and audit: [kafka.md](../../docs/maintainers/kafka.md) (D34-D48, D50); the Kafka suites: [testing.md](../../docs/maintainers/testing.md); [hard-rules.md](../../docs/maintainers/hard-rules.md) rules 5, 6, 7, 16 and 17.

## Hard rules

17. **In the Kafka module, a read never writes.** No client the engine builds may create a topic, commit or store an offset, join
    or subscribe a group, or run a host's builder delegate (the one exception is the Dekaf driver running Wolverine's consumer and admin callbacks on its own builders, behind its read-only check: D37); every assign carries explicit offsets, and the wire seam has
    no produce, commit, delete or alter method. D37 has the overrides; `ConfluentOverridesTests`,
    `ReadNeverWritesMetadataLiveTests` and `ReadNeverWritesScanLiveTests` hold them. Full text: hard rule 17.

## Design decisions

**D35 — The Kafka module is authorized on a resource of its own, by policies of its own.** `KafkaTopicResource(Cluster,
TenantId, Topic, Capability)` is unrelated to `MartenStoreResource` and `PostgresResource`.
`ClusterAuthorizationPolicy` is asked on every call, once per topic; `CapabilityAuthorizationPolicy` is asked for each
capability use, once per topic, and falls back to the cluster policy. Neither ever falls back to the database modules'
policies, which are written for their resources. The shell's `AuthorizationPolicy` decides who gets in, and
its `ReadOnly` turns every Kafka capability off (the Kafka module has no switch of its own). `KafkaCapabilities` default to `false`, metadata needs none, and
a startup guard refuses a capability that no policy answers. A request naming a refused topic is refused whole, never
silently narrowed. Full text: [kafka.md](../../docs/maintainers/kafka.md#d35).

**D36 — `DataStudio.Kafka.Core` is the Kafka engine and references no Kafka client; a driver package, `DataStudio.Kafka.Confluent` (Confluent.Kafka) or `DataStudio.Kafka.Dekaf` (Dekaf), brings its client behind a wire seam that exists for the fake.** The engine holds
the catalog, window resolution, the scan engine, predicates, decoders, the governor and redaction, with no ASP.NET Core
and no studio type, and no `Confluent.*`, `Dekaf*` or librdkafka reference of any kind (`KafkaCoreFenceTests`). The client sits behind the engine's internal `IKafkaDriver`
(`CreateWireFactory`, `CreateSettingsReader`, and the validation of the driver's options and of each cluster's connection), granted by `InternalsVisibleTo` to the driver package, which checks its own
build against the engine's (`KafkaConfluentVersionGuard`, `KafkaDekafVersionGuard`), and `DekafClientGuard` refuses a loaded Dekaf below the build's floor or of a major other than 1, with the version found and the range accepted. A host chooses **one driver per application**, with `UseConfluent()`, `UseDekaf()` or the Confluent package's `AddCluster`: a second, different one is refused at once,
naming both, and a host with a cluster or a cluster source and no driver fails its options validation with "No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf)."
A cluster is reached through an internal `KafkaClusterConnection`: the **neutral** form (servers, client id, TLS, a SASL mechanism of PLAIN or SCRAM with its credentials, for the scan side and the metadata side), which every driver accepts, a cluster
source contributes and a host adds with `AddCluster(key, KafkaConnection)` (public, and it chooses no driver), or a driver's **native** form (the Confluent driver's two property dictionaries), which every other driver refuses; what the driver stores beyond that on a cluster's builder (the OAuth hook) the engine carries untouched, and so it does the two internal members a cluster source may add to a neutral side: the host's own builder callback for that side's client (`KafkaNeutralEndpoint.ClientCallback`, a `Delegate` that only the Dekaf driver reads, the consumer endpoint carrying the consumer's and the admin endpoint the admin client's) and the name of a mechanism only a callback completes (`MechanismInCallbacks`), which a driver that runs the callback accepts and every other refuses in `Validate`. Two drivers (plan K2 superseded): Confluent.Kafka (floor 2.14.0), and Dekaf (floor 1.34.0: Dekaf 1.34.0 is the first release whose consumer bounds the size of a decompressed batch (MaxDecompressedBatchBytes) and the first with a client-state listener (ClientStateListener); the driver sets both itself, which it can only do from that release on; the public views of a built client that D37's check reads have been there since 1.31.0; reads Kafka 3.8 and later and is tested on 4.4, Dekaf's own documented floor being 4.0, managed code, the neutral connection, and for a cluster it adds itself its own `KafkaDekafAuthentication`). Every broker call goes through the
internal `IKafkaWire`, whose only other implementation is the fast suite's hand-written fake broker; one contract suite
runs on the fake and on real brokers (Kafka 3.9 and 4.x), so the fake cannot drift from Kafka. No Confluent type crosses
the seam, and errors are values. Nothing connects at startup and nothing is a hosted service: one admin client per
cluster, created on first use and disposed when idle, and one consumer per scan, on a thread of its own. Engine log events
are 9650 to 9699 (9682 is the Dekaf driver's own client log line, as 9656 is librdkafka's). The lag read (group offsets) uses a per-cluster consumer that is never subscribed, through a dependent admin client
drained before and after each read, because an admin handle has no consumer group and librdkafka 2.16.0 and earlier crash
(#5040) on `NOT_COORDINATOR` in `ListConsumerGroupOffsets`; remove it once the Confluent.Kafka floor contains librdkafka's fix
(PR #5611). A group call that timed out while the broker was away is a different bug, not fixed by any librdkafka release or merged change (issue #97, upstream
#4605: a double release on the timeout path, read from librdkafka's source: an assertion on Linux and macOS, a use-after-free on Windows, where 2.14.0 died with `0xC0000005` and
2.16.0 kept timing out); the engine replaces the client it ran on (D50) and the snapshot cache shares a read that is still running instead of doubling it (one read per key at
a time). That narrows the window and does not close it: a timed-out client stays open up to one request timeout (two for a list-offsets read that falls back to metadata).
Remove the retire only once the floor has upstream's fix of the timeout path. Full text: [kafka.md](../../docs/maintainers/kafka.md#d36).

**D37 — In the Kafka module, a read never writes.** Every client the engine builds is a clone of the host's configuration with the
engine's overrides: no topic auto-creation, no commit and no offset store, explicit offsets on every assign, a group id of
its own that is never subscribed, `auto.offset.reset=error`, an explicit isolation level, the engine's own fetch and queue
sizes, no statistics, no metrics push, and the engine's own log and error handlers (the Dekaf driver keeps the same rules in Dekaf's terms, with no group id at all, and turns KIP-714 client telemetry off in every client it builds with Dekaf's `WithMetricsPush(false)`, thomhurst/Dekaf#4221, and builds both clients through Dekaf's builders alone). The host's handlers are
never run or inherited, and the Confluent driver runs no host delegate: the one hook a host may give it is OAuth token refresh, applied to the engine's own clients only. The Dekaf driver's own authentication (`KafkaDekafAuthentication`, given to its `AddCluster`) runs no host builder delegate: it is five values in Dekaf's own types, which the driver applies with Dekaf's `UseTls(TlsConfig)`, `WithOAuthBearer`, `WithAwsMskIam` and `WithGssapi` and nothing else, on the same path and behind the same check as a callback; the only host code it lets run is what a mechanism calls to authenticate (an OAuth token provider, an AWS credentials provider), and a `GssapiConfig` with a keytab path is refused, because Dekaf would set `KRB5_CLIENT_KTNAME` for the whole process. **The Dekaf driver runs Wolverine's admin and consumer builder callbacks** on its own
builders, in the order that makes its settings last (the neutral connection, then the callback, then the driver's overrides, so the driver's SASL is never applied after a callback's OAuth or MSK IAM), and **checks what the callback built before anything connects, through Dekaf's public views of the built client** (`IAdminClientConfigurationInfo`, `IConsumerConfigurationInfo`, Dekaf 1.31.0): a group id or a consumer in a group, an interceptor, a record filter, servers other than the cluster's (or bootstrap controllers), a subscription, a callback that throws, a Dekaf that refuses to build what it made (an offset reset for new partitions, KIP-1327) a built client that shows no view, or an admin client that still allows topic auto-creation leaves the cluster unlisted with a sentence that names a kind and never a value. Every setting of Dekaf's `ConsumerOptions` and `AdminClientOptions` is classified in a test (neutralized by an override set last, shown by a view, harmless, refused by Dekaf's `Build()`, or connection), so that a setting of a later Dekaf that is in none fails a test (`DekafCallbackClassificationTests`, a tripwire at the floor and at the latest Dekaf). What a callback sets and no builder call can turn off is replaced last instead of refused: its rebalance listener (Dekaf calls one that implements `IPartitionStopListener` from the close of any consumer, which would run the host's code at the end of every scan, so the driver sets its own no-op one) and its client-state listener (Dekaf 1.34.0, on both clients: the driver's own no-op one, so no host code runs on a connectivity change), the largest batch one fetch may decompress to (`MaxDecompressedBatchBytes`, Dekaf's own default of 100 MiB, which a callback cannot raise; a batch over it is a partition the driver stops reading, named `BatchTooLarge`, which the scan reports as could not be read; the batch is neither read nor skipped) and its prefetch floor (`QueuedMinMessages`, Dekaf's default, which a callback cannot lower to turn prefetch off), its adaptive fetch sizing (bounded by the engine's own fetch sizes, so D41's bound holds under `ForHighThroughput()`), its metadata refresh interval and its group instance id, and the admin client's request timeout, auto-creation and refresh interval are the driver's last word too. **A proxy a callback sets (SOCKS5) is allowed and carried by the built client itself**; its address and credentials are secrets and nothing prints or words them. The driver reaches no private member of Dekaf, and a cluster without a callback is built on the same builder path. The producer's callback is never read. The engine sends no single-topic metadata request, lists no consumer groups, and has no produce, commit,
delete or alter call at all: the seam does not have one. Live tests prove on the broker that scans created no topic,
committed no offset and left no group. Full text: [kafka.md](../../docs/maintainers/kafka.md#d37).

**D38 — The Kafka module's windows and negatives are truthful.** A window is `[from, to)`. Per partition, its start is
offsets-for-times at `from`, which is exact; its end is offsets-for-times at `to` plus a margin under `CreateTime`, and at
`to` under `LogAppendTime`; a record matches only if its own timestamp is in the window (a record with no timestamp, one of an old format, counts undecidable), so the margin widens the scan,
never the window. Under `read_committed` a partition stops at its last stable offset and says so. Records lost to
retention before or during a scan, records past the margin, undecidable records, pruned partitions, a partition the driver stopped reading for good (`Unreadable`, "could not be read", logged as 9683) and every stop are
reported as values, so "no match" is said only of what was read. A scan stops for exactly one `KafkaScanStopReason` and
keeps an exact per-partition cursor. Full text: [kafka.md](../../docs/maintainers/kafka.md#d38).

**D39 — The Kafka module's search predicates are one hand-written grammar, three-valued, and compared as bytes where they can
be.** The engine parses the grammar itself (no package and no expression escape hatch): `key`, `header.<name>`, `ce.<attribute>`
and `any`, then, behind `ReadPayloads`, `value` and JSON paths (`$.a.b`, `$.a[0]`, `$.a[*].b`), which read a CloudEvent's
data. A key literal is compiled to bytes through the topic's key format and compared without decoding; numbers compare as
decimals and a type mismatch is false. A clause that needs a decode it cannot make is undecidable, never false, and
undecidable records are counted. Clauses run cheapest first and short-circuit, which a decode counter proves. A key search
reads only the partitions a declared partitioner maps the key to, and only after sampling the window verified the claim;
one mismatch turns pruning off for that topic. An error names a position and never repeats a literal. Nothing is
deserialized into a CLR type. Full text: [kafka.md](../../docs/maintainers/kafka.md#d39).

**D40 — The Kafka module redacts inside the engine, before any sink.** A record leaves the engine only as a `KafkaMatch`, built by
one factory after the topic's rules and the built-in header deny-list (`authorization`, `proxy-authorization`, `cookie`,
`set-cookie`, `x-api-key`) have run; the wire record never leaves `DataStudio.Kafka.Core`. A rule that cannot be applied withholds
the value. JSON-path and pattern rules mask parts of a value; a value they cannot be applied to is withheld, and value clauses compare
what the visitor would see. A redacted field takes only `=` and `in`, `any` never reads one, and every text the engine writes for a sink -
the audit's predicate, a permalink's predicate, an error - shows a literal on a redacted field as `<redacted>`. Full
text: [kafka.md](../../docs/maintainers/kafka.md#d40).

**D41 — The Kafka module bounds the cost of a scan in the engine.** Concurrency (two scans per process, one per owner), a byte rate
(10 MiB/s per process, paced by consumption), per-scan bytes, records, duration and matches, and an owner's rolling
hourly byte budget. Memory is stated, about $S(C + 2mc)$: $C \approx 64$ MiB per consumer (measured on librdkafka; about 45 MiB on Dekaf, measured on Windows and inside the same ceiling; Linux is measured on CI), and a kept match holds at most $c$ bytes of key, headers, attributes and value together, kept as UTF-16 text; about 253 MiB at the defaults, as private memory (`RssAnon` on Linux, where .NET's
`PrivateMemorySize64` counts untouched mappings); one decompressed batch of up to 100 MiB (the Dekaf driver's bound, Dekaf's own default) is outside that figure. A record read holds at most 21 matches and the value of the record asked for, up to MaxDecodeBytes; masking never grows a value past twice that. A scan above the confirmation
threshold starts only with a confirmation the engine checks. A profile or a visitor can only lower a limit. An export peaks at twice its file, so two in flight add $4 \cdot$ `MaxExportBytes` (D45), and a live tail holds at most $2 \cdot$ `TailCapacity` matches, its ring and one batch (D46), so the statement holds with tails counted in $S$. Full text:
[kafka.md](../../docs/maintainers/kafka.md#d41).

**D42 — The Kafka module correlates by declared fields, in one audited scan.** A topic's correlation fields (headers,
CloudEvents attributes, the key, JSON paths under `ReadPayloads`) each have a kind, and fields of one kind are compared
across topics. Wolverine's and CloudEvents' fields are the defaults. Keys come only from an anchor's literal,
unmasked fields. Related records are one scan over the declared topics the visitor may read, each topic with its own
predicate and grant (`KafkaTopicQuery`), estimated, confirmed, audited once with every topic's predicate, and refused
whole when the visitor names a refused topic. Duplicates are found among the matches already held, and read nothing.
Full text: [kafka.md](../../docs/maintainers/kafka.md#d42).

**D43 — `DataStudio.Kafka.Wolverine` discovers configuration and nothing else.** `UseWolverineKafka()` reads the built
`WolverineOptions` when the cluster registry is first built, through `DataStudio.Kafka.Core`'s internal `IKafkaClusterSource`
(`InternalsVisibleTo`, an exact pin and a version guard), and, once more after the host has started, its tenants and any transport whose servers Wolverine sets at start. It starts,
connects and writes nothing, runs no builder callback itself (it hands the consumer and admin ones, unrun, to the Dekaf driver, which runs them behind its check, and never reads the producer's), and reads no message store or handler graph. Broker-per-tenant
clusters (`{cluster}/{tenant}`, `TenantId` on the resource, listed only under their listed cluster) come from a
reflection probe of three members that fails closed, and list the tenant's own consumer group for every topic whose group is the parent's when the tenant sets one, as Wolverine 7 runs its listeners (from 7.0.0-rc.5); a Wolverine whose transport does not keep Wolverine 7's own option types (a later Wolverine
that changed them; a Wolverine 6 is refused at restore, NU1605) gets one note and no cluster. Wolverine 7's connection (servers, TLS, PLAIN or SCRAM) is read from its options' getters into the engine's neutral connection, which the driver turns into its own configuration (a Wolverine host calls `UseDekaf()` or `UseConfluent()`: the adapter chooses no driver), a
mechanism it keeps in callbacks (GSSAPI, OAuth, MSK IAM) is listed and authenticated through the Dekaf driver, which runs the callbacks behind its check (the Confluent driver cannot run them: it lists the cluster and shows the broker's refusal, and refuses with a note only options that name the mechanism), and the partitioner claim is the one Wolverine 7's own options choose (the topic's producer options, else the transport's, a tenant's from its own transport; unset, `ConsistentRandom` under `WolverineOptions.V6DefaultsRestored`, else Dekaf's default), mapped to the engine's Murmur2, Crc32 or Fnv1a (Dekaf's default and Sticky as a murmur2 for which an empty key decides no partition), with no claim for a partitioner that does not place by key (round-robin, random), each topic claimed by its own effective options (Wolverine's producer pool keys a producer by the partitioner, from 7.0.0-rc.4) except three: a topic whose claim differs from that of Wolverine's topic-routing endpoint (`ToKafkaTopics()`, `BroadcastToTopicAsync`), where that endpoint has a subscription, because the endpoint writes into any topic with its own options, and a dead-letter topic, which is produced with the options of whichever listener failed (both on the application's own clusters: a tenant's topics, its dead letters included, take the tenant transport's claim, because every producer into a tenant's cluster uses the tenant's options), and, on every cluster, a topic one of whose endpoints has an envelope mapper that may choose a record's partition (`OutgoingKafkaRecord.Partition`): any mapper but Wolverine's own default and raw-JSON ones (a subclass of either is not one of them), while a mapper of your own on the topic-routing endpoint removes every claim, with or without a subscription (a customised Wolverine mapper keeps its type and is checked by D39's sampling alone), and verified by D39's sampling. A discovered topic never replaces a host's descriptor, and
discovery adds no redaction. Full text: [kafka.md](../../docs/maintainers/kafka.md#d43).

**D45 — The Kafka module exports what the visitor holds, redacted, through the circuit.** `ExportRecords` (off by default, needs
`SearchRecords`) writes the matches a search, a live tail or the record page already holds, as JSON Lines, CSV or one value, from
`KafkaMatch` alone, so every mask is the engine's and nothing is read again; a JSON value is written compact on one line, and a CSV
cell a spreadsheet would run is prefixed with `'`. The file is at most `MaxExportBytes`, written before it is sent, two at a time,
and streamed to the browser with `DotNetStreamReference`: no endpoint, no token, nothing kept. The service asks the capability, the
profile, every policy per topic and the payload grant again, refuses whole, is bound to the run on screen, and audits once however
it ends (9606, 9609). `JsonView`'s Download stays off in the Kafka module, because a `data:` link cannot be gated or audited. Full text:
[kafka.md](../../docs/maintainers/kafka.md#d45).

**D46 — The Kafka module's live tail is a scan with no end.** `LiveTail` (off by default, needs `SearchRecords`) starts at each
partition's end (the last stable offset under `read_committed`), keeps the newest `TailCapacity` matches in a ring, renders at most
four times a second, and holds a scan slot and pays the owner's budgets while it reads. It pauses by ending its segment - after
`TailPauseAfter`, a segment's byte or record budget, an owner's budget, a hidden tab, or a cluster that stopped answering - and
resumes from its exact cursor, the gate and the planned grant asked again. It never stops for silence and a caught-up partition is
never stalled. A tail whose circuit loses its connection pauses (`ConnectionLost`, an ordinary pause) through the module's own
scoped `CircuitHandler`, a no-op on a circuit with no tail and the only thing `AddKafka` adds to the host's circuits; on
reconnect it resumes only if still paused for the drop and the browser, asked once, says the tab is shown, through the full
gate with the identity the circuit held when the connection returned, so a changed identity takes effect at the next pause. One audit entry per tail session however it ends (9608), its start logged (9607). Full text:
[kafka.md](../../docs/maintainers/kafka.md#d46).

**D47 — The Kafka module's profiles lower limits per cluster, explicitly, and never grant.** `KafkaClusterBuilder.Profile(KafkaProfile.
Development | Test | Production)` caps a cluster's per-scan limits from a fixed table, gives a profiled cluster its own byte rate
and hourly owner budget (planning reads included), and under `Production` forbids export and live tail even when granted; the
pages leave those controls out and Cluster settings names the setting (#74). A cluster with no profile uses the host's limits, and the Settings page says so; the profile
is never inferred from `IHostEnvironment` or `Environment`. Concurrency and consumer sizes stay process-wide. The ceilings apply in
the engine's plan, and tests prove no profile raises a limit or grants a capability. Full text:
[kafka.md](../../docs/maintainers/kafka.md#d47).

**D48 — The record-index seam narrows a search and proves nothing.** `IKafkaRecordIndex` (public, registered with
`RecordIndex<T>()`, no implementation shipped, none in the sample: K6) is asked once per plain search for one unredacted
equality on the key, a header or a CloudEvents attribute, about the visitor's authorized topics only. Its hints narrow each
partition's range inside the window; every record there is still judged, a hint about another topic is dropped unseen, a failure
reads the whole window (9679, kind only), and a negative is said only of the ranges read, with "Search the whole window" beside it.
Full text: [kafka.md](../../docs/maintainers/kafka.md#d48).

**D50 — The Kafka diagnostics API: what the engine reads, for the host's own code, and never served by the studio.** `IKafkaDiagnostics`
(public, in `DataStudio.Kafka.Core`, registered by `AddKafka()`) answers a cluster's broker count and listed topics, a topic's offsets and retention, and a group's
members, assignments, committed and end offsets and lag (`PlaceOf` says where one member stands; a member of a consumer-protocol group with a target assignment and no partition yet is `Assigning`, not `Standby`), through the pages' cached reads and pooled clients, with every
refusal a value and no visitor's policy asked. `GetGroupAsync` reads the metadata first and makes no group call while it does not answer. Of the two group calls, one answered `NotCoordinatorForGroup` or `GroupCoordinatorNotAvailable` retires the client it ran on at most once per 30 seconds, and one that timed out (`Local_TimedOut`, the client's own timeout, not the broker's `RequestTimedOut` reply) retires it every time (9680); a
call is event 9681 at Debug and is never audited or served. Full text: [kafka.md](../../docs/maintainers/kafka.md#d50).
