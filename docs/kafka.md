# The Kafka module for Apache Kafka®

The Kafka module (the `DataStudio.Kafka` package) is the Kafka section of Data Studio, beside the Marten or Postgres pages
or alone. It shows the clusters and topics your application's own Kafka credentials can describe, and, behind a capability
that is off by default, searches their records. It runs inside your application, with your configuration and your
policies, and it never writes to Kafka. Its four packages (`DataStudio.Kafka`, `DataStudio.Kafka.Core`, `DataStudio.Kafka.Confluent` and
`DataStudio.Kafka.Wolverine`) are versioned with the rest of Data Studio.

Apache Kafka is a trademark of the Apache Software Foundation. Data Studio is not affiliated with or endorsed by the Apache
Software Foundation.

## Registration

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Kafka --prerelease
dotnet add package DataStudio.Kafka.Confluent --prerelease
```

```csharp
using DataStudio;
using DataStudio.Kafka;

builder.Services
    .AddDataStudio()
    .AddMarten()           // or .AddPostgres(), or nothing: the Kafka module needs no database module
    .AddKafka(o =>
    {
        o.AddCluster("primary", consumerConfig, c => c
            .DisplayName("Production")
            .Environment("prod")
            .ConsumerGroup("orders-handler"));      // its lag is shown on each topic it reads
        o.Topic("orders.v1", t => t
            .Description("Orders, as CloudEvents.")
            .Key(KafkaKeyFormat.Utf8String)
            .Value(KafkaDecoders.CloudEvents));
    });

app.MapDataStudio();                // there is no map call for a module: the pages are under the studio's path, at /studio/kafka
```

The Kafka module joins the studio the host registered: `AddKafka()` is called on the same `DataStudioBuilder`, in any order
beside the other modules (the modules appear in the order the calls were written), and there is no `MapKafka…`: the one
`MapDataStudio()` serves its pages. A host with only Kafka is `AddDataStudio().AddKafka(...)`; it references no Postgres
module, no diagnostics engine and no Npgsql, and its output folder holds none of them. The pages are under
`/studio/kafka` (the mount, `/studio` unless the host chose another, and the module's segment): the topics, a topic,
Search, a record, Related records, the Live tail and Settings.

The Kafka module reads Kafka through a driver package, and 3.0 has two: **`DataStudio.Kafka.Confluent`**, over Confluent.Kafka, and **`DataStudio.Kafka.Dekaf`**, over Dekaf (below). A host chooses **one driver per application**, with `UseConfluent()` or `UseDekaf()`, and a second, different one is refused. Add the Confluent driver beside `DataStudio.Kafka` (`dotnet add package
DataStudio.Kafka.Confluent --prerelease` <!-- preview: remove at 3.0.0 -->); `AddCluster`, `OAuthBearerTokenRefresh` and `UseConfluent()` are its calls, extension methods in namespace `DataStudio.Kafka` (a file that calls them needs `using DataStudio.Kafka;`). A host that reads its
clusters another way (`UseWolverineKafka()`) calls `kafka.UseConfluent()` or `kafka.UseDekaf()` once (a Wolverine 7 host can take either: the Dekaf driver reads with the client Wolverine 7 already runs); `kafka.UseConfluent(o => o.GroupIdPrefix = "my-studio-")` is also where the scan consumers' group id prefix is set. With a cluster and
no driver the host fails to start (the Kafka module's startup guard makes this check, and connects nothing), saying "No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf)."

`AddCluster` copies your `ClientConfig` (a `ConsumerConfig` or an `AdminClientConfig` will do) when the options are
first resolved; the Kafka module never writes to your instance. A topic you do not declare is still listed and searchable,
with its key format assumed to be UTF-8 text.

## What it never does

The Kafka module reads and never writes. Its clients are copies of your configuration with these changes: no topic is ever
auto-created, no offset is committed or stored, no consumer group is joined (each search assigns its partitions with
explicit offsets), no statistics or client metrics are sent, and your own handlers, listeners and interceptors are never run (the Dekaf driver runs a Wolverine host's consumer and admin builder callbacks, behind a check: see Wolverine below). The Cluster
settings page lists every change. A search reads at most a budget you set, at a byte rate you set, and stops with its
reason.

The broker tells the module's clients apart by two names. A consumer's group id starts with `data-studio-` (the engine's
`GroupIdPrefix`, then the scan's id; the group is never subscribed, so none is created) and a client id ends with
`.data-studio`. Reading needs no ACL on that group. Without `DESCRIBE` on a `PREFIXED` group `data-studio-` (or the host's
own prefix), the broker's authorizer log shows one refused lookup per scan, and about one a second while a consumer-lag
read's reader is alive (up to `AdminIdleTimeout`). `DESCRIBE` is enough; `READ` is not needed. An exported file is named `data-studio-{cluster}-{part}-{yyyyMMdd-HHmmss}Z.{ext}`.

## Capabilities and policies

Metadata needs no capability: the topic list, partitions, watermarks, configuration and your declared groups' lag.
Reading records does:

| Capability | Default | What it allows |
|---|---|---|
| `SearchRecords` | `false` | Searches by key, header and CloudEvents attribute; the record page; keys, timestamps, headers and attributes. Values need `ReadPayloads`. |
| `ReadPayloads` | `false` | Record values: the value on the record page and in a search's detail, `value` and JSON-path searches, compare, and copying a value as a search. Needs `SearchRecords`. |
| `ExportRecords` | `false` | Saving the records a search or a live tail holds, or one record or its value from the record page, as JSON Lines, CSV or the value alone, masked as the page shows them. Values only where `ReadPayloads` allows. Needs `SearchRecords`. Never on a `Production` cluster. |
| `LiveTail` | `false` | Following topics as records arrive, from the end of each partition. Needs `SearchRecords`. Never on a `Production` cluster. |

A page leaves out the controls of a capability that is off, or that the cluster's profile forbids (no Export, no Live tail topic link
and, while the capability is off, no Live tail rail entry), and a page reached by its address says in one sentence that the feature is not available here. No page's own text
names an option or a builder method except **Cluster settings**, which lists each capability with the option that turns it on and
says how a profile and consumer groups are declared. The header's capabilities list and the audit entries on Activity name the options too: they
are for the people who run the application.

`KafkaOptions.ClusterAuthorizationPolicy` is asked about every cluster and every topic a page or a search touches,
on a `KafkaTopicResource(Cluster, TenantId, Topic, Capability)`; a topic it refuses is absent from every list, and a
search naming one is refused whole. `CapabilityAuthorizationPolicy` is asked for each use of a capability, per topic,
and falls back to the cluster policy. The shell's `DataStudioOptions.AuthorizationPolicy` decides who gets in, and
`DataStudioOptions.ReadOnly` turns every Kafka capability off: the Kafka module has no read-only switch of its own, and the
Marten and Postgres modules' own switches do not reach it. A host that turns a capability on with neither Kafka policy set refuses to start:
every visitor could otherwise read every topic your credentials can read.

## Search

Pick topics and a window, then type a predicate:

```
key = 'order-42'
header.correlation-id = '7f3c2a'
ce.type ^= 'Orders.' and not header.tenant-id = 'test'
header.tenant-id in ('acme', 'globex')
any ~ 'ORD-2026-'
```

With `ReadPayloads`, a search can read values:

    value ~ 'refund'
    $.customer.id = 'customer-042'
    $.items[*].sku in ('A-1', 'B-2')
    $.total >= 100

A JSON path reads the value, or a CloudEvent's data: `$.a.b`, `$.a[0]`, and `$.a[*].b` for any element. Numbers compare as
numbers (`1.5 = 1.50`), and a value of another type never matches. A record whose value cannot be decoded is counted as
undecidable, never as a non-match, and the count stands beside every "no match". With `ReadPayloads`, `any` also reads every
text in the value.

When a topic declares how its producer partitions keys, a search that fixes the key reads only the partitions the key maps to:

    o.Topic("orders.v1", t => t.Partitioner(KafkaPartitioner.Murmur2));   // Java clients, Dekaf; Crc32 for Confluent.Kafka's default; Fnv1a for Sarama

The claim is checked on the window first, on up to 1,000 records; one record in another partition turns pruning off for that
topic, and the page says which. A pruned "no match" offers a search of every partition.

Before reading, the page shows how each clause runs on each topic, what the window cannot cover (retention, open
transactions, compaction, the margin a `CreateTime` topic needs), and an estimate; above your threshold it asks you to
confirm. Results stream in as they are found. A search stops for exactly one reason, which it names, and **Continue**
reads on from exactly where it stopped. The results are per run: **Continue** replaces the table with the next run's
matches, and the page says so ("Showing matches 501-1,000 of this search; the earlier 500 were cleared from the page. Export
before Continue to keep them."), because a scan keeps at most `Limits.MaxMatches` matches and an export holds what is on the
page. Possible duplicates and related records compare the matches on the page. "No match" is always said with the number of
records read and everything that could make it untrue.

A search link keeps the cluster, topics and window in the address and the predicate after `#`, which browsers never send
to a server. A record link (`/studio/kafka/record?cluster=…&topic=…&partition=…&offset=…`) carries no record data.

Limits (`o.Limits`) bound every search: bytes and records per search, duration, matches kept, an hourly allowance per user,
two searches at a time per application and one per user, and a byte rate for the whole application. They can only be
lowered.

## Related records

**Related records** on a record's page searches the topics around it for records that share one of its correlation
values. The values come only from what the page already shows you: a field that is redacted, cut or absent is never
used. By default the Kafka module compares Wolverine's headers (`correlation-id`; `id`, `conversation-id` and `causation-id`;
`saga-id`), the CloudEvents `id` and the record's trace id. Declare more per topic:

```csharp
o.Topic("orders.v1", t => t.Correlation(c =>
{
    c.Key().Document("Order");
    c.JsonPath("$.customer.id").As("customer");
}));
```

Fields of the same kind are compared across topics. A JSON path is read only for a visitor with `ReadPayloads` on that
topic. Without it, the topic is searched by its other fields, and the page says so.

The search runs over the declared topics you may read on this cluster, 30 minutes either side of the record by default.
It is one search: it is estimated before it runs, confirmed above the same thresholds as a search, recorded once in the
audit with every topic and each topic's predicate, and stopped by the same limits. A topic you may not read is not
listed. A topic Kafka refuses shows why. Nothing runs until you press **Search related records**.

## Record index

The Kafka module keeps no index of your topics. If your application already knows where its records went (a document that stored the
partition and offset its producer got back, say), it can tell a search where to look:

```csharp
o.RecordIndex<MyRecordIndex>();

sealed class MyRecordIndex(IDocumentStore store) : IKafkaRecordIndex
{
    public async ValueTask<KafkaIndexAnswer> FindAsync(KafkaIndexQuery query, CancellationToken cancellationToken)
    {
        if (query.Field != KafkaIndexField.Key) return KafkaIndexAnswer.None;
        await using var session = store.QuerySession();
        var sent = await session.Query<SentMessage>().Where(x => x.Key == query.Value && query.Topics.Contains(x.Topic))
            .Take(16).ToListAsync(cancellationToken);
        return KafkaIndexAnswer.Hints(sent.Select(x => new KafkaIndexHint(x.Topic, x.Partition, x.Offset, x.Offset + 1)));
    }
}
```

A search for `key = '…'`, or `header.<name> = '…'` / `ce.<attribute> = '…'`, asks the index once while it is planned, never for a
field a rule redacts. The search then reads only the ranges the index named, inside its window, and judges every record there
as always: a wrong hint finds nothing, never something false. A search narrowed this way says so, its "no match" is said only of
the records that run read, in the ranges the index named (after **Continue**, only of the rest it read, never of the ranges the
first run found a match in), and **Search the whole window** reads the rest. An index that throws or does not answer within the
request timeout is ignored, and the whole window is read, even when it blocks its thread.

The index is created once and shared: take singletons such as `IDocumentStore`, never a session.

## Duplicates

Under search results and related records, **Possible duplicates** groups the records found on one topic that carry the
same identity: the same `id` header, the same CloudEvents source and id, or, when you may read values, the same key and
value as shown. Only the matches on the page are compared (after **Continue**, those of the latest run), and nothing more is
read.

## Export

With `ExportRecords`, **Export** on a search's results, on a live tail and on the record page saves what the page holds as a
file: JSON Lines (one record per line, headers and JSON values nested) or CSV (for a spreadsheet: UTF-8 with a byte-order mark,
and a cell that starts with `=`, `+`, `-`, `@`, a tab or a carriage return gets a leading `'` so the spreadsheet does not run
it). The record page also saves one record, or its value alone. Nothing is read again: the file holds exactly the records on
screen, so a value cut at `Limits.MaxMatchBytes` in a search is cut in the file too (`valueTruncated`), and the record page's
export holds the value whole up to `Limits.MaxDecodeBytes`.

Redaction holds in the file: a masked key, header, attribute or part of a value is written as the page shows it
(`••• (redacted by header authorization)`), and each row lists what was masked in `redacted`. Values are included only for
records you could read the value of. A file is at most `Limits.MaxExportBytes` (32 MiB); records past it are left out and the
page says how many. The file travels to your browser over the page's own connection; the Kafka module maps no download address. Every
export is recorded (event 9606) with the records, the size, the format and the search's predicate, its redacted values replaced
by `<redacted>`.

A record that carries no timestamp has none in the file: `timestamp` is `null` in JSON Lines and an empty cell in CSV, with
`timestampType` `NotAvailable` in both (never 1970).

Export asks everything again when you click it: the capability, the cluster's profile (a `Production` cluster never exports,
and has no Export control), your cluster and capability policies for every topic of the records, and, for records read
with values, your right to read them now. A refusal refuses the whole file, never a part of it, and is recorded. At most two
exports are written at a time in the application; a third is refused, not queued.

## Live tail

With `LiveTail`, **Live tail** follows topics as records arrive. A tail starts at the end of each partition (its last stable
offset when uncommitted records are left out), takes the same predicates as Search, and shows the newest
`Limits.MaxTailMatches` (200) matches, newest first, at most four updates a second. It never starts from an address: only from
Start.

A tail holds one of the process's `Limits.MaxConcurrentScans` and one of your `Limits.MaxConcurrentScansPerOwner` while it reads,
is paced by `Limits.BytesPerSecond` and counts against your `Limits.OwnerBytesPerHour`. It pauses itself after
`Limits.TailPauseAfter` (5 minutes), after `Limits.MaxBytesPerScan` or `Limits.MaxRecordsPerScan` in one stretch, when your
hourly allowance is spent, and while its tab is hidden (it resumes when you come back). A paused tail frees its slot. **Resume**
goes on from exactly where it stopped, so nothing produced meanwhile is missed; **Jump to now** starts again from the end and
says how many offsets it skipped. Every resume asks your policies again, so a change to them takes effect at the next pause.
Each tail is recorded once, when it ends (event 9608), with how long it read, what it read and why it ended; its start is
logged as event 9607.

## Redaction

```csharp
o.Topic("orders.v1", t => t.Redact(r =>
{
    r.Header("customer-email").Searchable();   // masked, but `=` and `in` may still find an exact value
    r.Key();                                     // masks the key
    r.CloudEvent("subject");                     // masks ce.subject, and its ce_subject header in binary mode
}));
```

```csharp
o.Topic("orders.v1", t => t.Redact(r =>
{
    r.JsonPath("$.customer.email").Searchable();     // a leaf or subtree of the value (or of a CloudEvent's data)
    r.Pattern(@"\b[0-9]{16}\b", "card");             // every match in every text of the value
}));
```

A masked part reads `••• (redacted by $.customer.email)` in the value, in compare and nowhere else: it is never copied, never
in a link, and its literal reads `<redacted>` in the audit. A value a rule cannot be applied to (a text value under a JSON-path
rule, a binary value, a pattern that takes too long) is withheld whole. Searches compare what you would see: a masked leaf
only by an exact `=` or `in` on a searchable JSON-path rule, and pattern-masked text never. Patterns run without
backtracking and may not use backreferences or lookarounds. Redaction hides content, not size: a value's length stays visible.

A masked field shows `••• (redacted by …)` everywhere: the results, the record page, chips, "copy as", search links,
the audit and error messages. It is masked inside the engine before anything else sees it, and no copy is kept. The
headers `authorization`, `proxy-authorization`, `cookie`, `set-cookie` and `x-api-key` are always masked unless you opt one
out with `r.AllowHeader(…)`, and can never be searched. A masked field takes only `=` and `in`, so it cannot be read a
character at a time, and a search link leaves its value out.

## Profiles

A cluster can say what kind of cluster it is, and the Kafka module lowers its limits there:

```csharp
o.AddCluster("prod", config, c => c.Profile(KafkaProfile.Production));
```

A profile only lowers limits and forbids; it never turns a capability on and never raises a limit above yours. A cluster with no
profile uses your limits as they are; the Kafka module never guesses one from the host's environment or the cluster's `Environment` text.

| Limit | `Development` | `Test` | `Production` |
|---|---|---|---|
| `MaxBytesPerScan` | yours | 256 MiB | 64 MiB |
| `MaxRecordsPerScan` | yours | 5,000,000 | 1,000,000 |
| `MaxScanDuration` | yours | 2 min | 1 min |
| `MaxMatches` | yours | 500 | 500 |
| `MaxMatchBytes` | yours | 64 KiB | 64 KiB |
| `MaxDecodeBytes` | yours | 1 MiB | 1 MiB |
| `ConfirmAboveBytes` | yours | 64 MiB | 16 MiB |
| `ConfirmAboveRecords` | yours | 1,000,000 | 250,000 |
| `BytesPerSecond` (this cluster's own bucket) | yours | 10 MiB/s | 5 MiB/s |
| `OwnerBytesPerHour` (this cluster's own) | yours | 2 GiB | 512 MiB |
| `MaxExportBytes` | yours | 32 MiB | export forbidden |
| `MaxTailMatches` | yours | 200 | live tail forbidden |
| `TailPauseAfter` | yours | 5 min | live tail forbidden |
| `MaxConcurrentScans`, `MaxConcurrentScansPerOwner`, `QueueKilobytes`, `FetchBytes`, `CreateTimeMargin`, `PartitionStallTimeout` | yours | yours | yours |

Each limit is the smaller of yours and the profile's, so a host that set a limit lower keeps it. The confirmation thresholds are then
capped at the capped budgets. Concurrency and the consumer's sizes guard the application's memory, whichever cluster is read, and stay
yours.

`Production` also forbids export and live tail on that cluster even when `ExportRecords` and `LiveTail` are granted, and its byte
rate and hourly allowance are the cluster's own, on top of the process-wide ones: a scan of a profiled cluster is paced by the slower
of the two buckets and stops when either allowance is spent. They are made only where the profile's value is below yours. `Production`
keeps 5 MiB/s and 512 MiB an hour for each visitor; the rate must stay well below your principal's broker quota, and a host
that bills by egress may want it lower. Lowering your own `BytesPerSecond` or `OwnerBytesPerHour` lowers them for every cluster, not for one.

With Wolverine, a profile is set for each cluster, and for a broker per tenant for each tenant, because each is a broker of its own with its own
quota:

```csharp
k.UseWolverineKafka(w => w.Cluster((tenant, c) => c.Profile(KafkaProfile.Production)));
```

The cluster selector and the Settings page show each cluster's profile and the limits it comes to.

## The Dekaf driver

**`DataStudio.Kafka.Dekaf`** is a second driver, over [Dekaf](https://github.com/thomhurst/Dekaf), the client Wolverine 7 itself uses. Add it beside `DataStudio.Kafka` instead of the Confluent driver (`dotnet add package DataStudio.Kafka.Dekaf --prerelease` <!-- preview: remove at 3.0.0 -->); `UseDekaf()` is its call, an extension method in namespace `DataStudio.Kafka`, and a host chooses one driver.

**Which driver.** Choose Dekaf for a Wolverine 7 host (its own client is Dekaf, so the studio reads with the code and the Dekaf version the application already runs), for a managed image or container where native code is a cost (Dekaf is managed code, with no `librdkafka`), or when you want the studio's reads to never be able to take the process down with a native fault. Choose Confluent when you need what only it reads: the host's own `ClientConfig` (the Dekaf driver reads the neutral connection below, with authentication settings of its own for certificates, OAuth, MSK IAM and GSSAPI), or a broker older than Kafka 3.8. The Kafka module's own rules (a read never writes, no topic created, no offset committed, no group joined, no metrics pushed) hold on both.

**Client telemetry is off.** Dekaf starts a KIP-714 client-telemetry manager in every client unless told not to, and the Kafka module promises that its clients push no metrics. Dekaf 1.30.0 was the first release that can say so (`WithMetricsPush(false)`, [thomhurst/Dekaf#4221](https://github.com/thomhurst/Dekaf/pull/4221)), and every client this driver builds (the admin client and the scan consumers) says it. The floor is 1.31.0, the release whose public views of a built client let the driver check a Wolverine host's builder callbacks without reading anything private ([thomhurst/Dekaf#4268](https://github.com/thomhurst/Dekaf/issues/4268)). A Wolverine 7 host is not raised by adding the driver: `WolverineFx.Kafka` 7.0.0 pins Dekaf 1.32.1, which is above the floor. `UseWolverineKafka()` chooses no driver, and a Wolverine host that wants Dekaf chooses it itself:

```csharp
builder.Services.AddDataStudio().AddKafka(k => k
    .UseDekaf()                               // one driver per application: UseConfluent() beside it is refused
    .AddCluster("primary", new KafkaConnection
    {
        BootstrapServers = "broker-1:9092,broker-2:9092",
        UseTls = true,
        SaslMechanism = KafkaSaslMechanism.ScramSha512,
        SaslUsername = "reader",
        SaslPassword = password,
    })
    .UseWolverineKafka());
```

`KafkaConnection` is the client-neutral cluster (`AddCluster(key, KafkaConnection)` is in `DataStudio.Kafka.Core` and chooses no driver): servers, client id, TLS, and PLAIN or SCRAM. **Both drivers read it**, and the Dekaf driver reads that and the authentication below
(certificates, GSSAPI, OAuth and MSK IAM: see *Authentication beyond PLAIN and SCRAM*; a Wolverine 7 host's builder callbacks carry them: see Wolverine below). The driver reads Kafka 3.8 and later: a topic is described with `DescribeTopicPartitions`, which arrived in 3.8. It was measured on 3.9.2 and 4.4.0 and is tested on 4.4.0 (3.8 itself was not measured); Dekaf's own documented floor, for its group consumers, is Kafka 4.0, which is Dekaf's and not this driver's. A broker older than 3.8 is told "the Dekaf driver needs Kafka 3.8 or later".

**Authentication beyond PLAIN and SCRAM.** A cluster declared without Wolverine that needs a client certificate, OAuth bearer, AWS MSK IAM or GSSAPI takes Dekaf's own settings, given to the driver's `AddCluster` (it also chooses the Dekaf driver, as `UseDekaf()` does):

```csharp
using Dekaf.Security.Sasl;

services.AddDataStudio().AddKafka(kafka =>
    kafka.AddCluster("orders", new KafkaConnection { BootstrapServers = "b-1.example.kafka.eu-west-1.amazonaws.com:9098", UseTls = true },
        new KafkaDekafAuthentication { AwsMskIam = new AwsMskIamConfig { Region = "eu-west-1" } }));
```

`KafkaDekafAuthentication` has five properties, each in Dekaf's own type and each unset by default: `Tls` (a `TlsConfig`: a client certificate, a CA of your own; TLS is on for the cluster whatever `UseTls` says), `OAuthBearer` (an `OAuthBearerConfig`: Dekaf asks its token endpoint and refreshes the token), `OAuthBearerTokenProvider` (a function that returns an `OAuthBearerToken` from your code), `AwsMskIam` (an `AwsMskIamConfig`; `new AwsMskIamConfig()` uses the AWS default credential chain and the region of the broker's name, and MSK's IAM listener is TLS, so set `UseTls`) and `Gssapi` (a `GssapiConfig`, Kerberos). Set at least one, and at most one of the four SASL mechanisms, and none beside a `SaslMechanism` of the connection: a client authenticates one way, and `AddCluster` refuses the rest with a sentence. `Tls` alone may sit beside PLAIN or SCRAM.

The settings are applied to the studio's admin client and to each scan consumer after the connection and before the studio's own settings, which stay the last word, and they are checked as a Wolverine host's builder callbacks are (the cluster is not listed when Dekaf refuses what they build). Nothing connects at startup: each of the studio's clients asks for its own token or credentials when it first connects, so an OAuth token provider is called by several clients, possibly at once. The Cluster settings page names the mechanism and never a value.

A `GssapiConfig` with a `KeytabPath` is refused: Dekaf would set the process's `KRB5_CLIENT_KTNAME` from it, which changes the Kerberos of the application's own code. Set `KRB5_CLIENT_KTNAME` in the application's environment, or use its credential cache, and the studio's clients use it as the application's do. On Windows the client certificate's key must not be ephemeral (a certificate from `X509Certificate2.CreateFromPemFile` fails the handshake): load it from a PFX with `X509CertificateLoader.LoadPkcs12`, or give `ClientCertificatePath` and `ClientKeyPath`. A Wolverine host keeps using its transport's callbacks.

Two things differ from the Confluent driver. A consumer has **no group id at all**: a principal with no ACL on any group reads, with none of the refusal the Confluent consumer reports once. And Dekaf is managed code, so none of librdkafka's native faults applies (the group-offsets read needs no dependent client). A topic with `message.timestamp.type=LogAppendTime` reads with the broker's timestamp on both drivers (Dekaf 1.30.0 gives it, [#4220](https://github.com/thomhurst/Dekaf/pull/4220); 1.25 to 1.29 gave the producer's time under the broker's label, which the driver then reported as no timestamp).
A group's **type** (`Consumer` or `Classic`) is inferred by this driver from what each of Dekaf's two describe calls fills (the group epoch), because Dekaf 1.31.0's `GroupDescription` still has no `GroupType` (only a group listing has one, and the driver lists no groups).

A server may be written as a URI (`plaintext://host:port/`, the form Testcontainers' `GetBootstrapAddress()` returns). The Dekaf driver reads it as Dekaf does: the scheme is only syntax, and TLS and SASL come from `UseTls` and `SaslMechanism`. librdkafka, under the Confluent driver, refuses an entry whose scheme is not the connection's security protocol (`sasl_plaintext://` for SASL without TLS), so write `host:port` for it.

**Connections.** A cluster costs one admin client with its own connections (to the brokers it talks to), created by the first read and disposed when the cluster has been idle for five minutes and with the host,
plus one consumer for each scan that is running (at most two at a time in a process). There is no client per page view. Every client closes a connection of its own that has been idle for three minutes, below the four minutes some managed services cut at, and reconnects after a failure with a backoff that
starts at 500 ms and doubles to 10 s, never longer than the request timeout of a call.

**Logging, for a host.** Data Studio's own Dekaf clients write every line as event 9682 at Debug, under the Kafka engine's category, and never at Error; a routine broker roll or an idle disconnect reaches your logs as at most the engine's own one Warning ("could not reach Kafka cluster", event 9654, once in ten minutes), not
from a client. The Dekaf clients your own Wolverine application runs are yours, and log under `Dekaf.*` as you configure them.

**The Dekaf you run.** `UseDekaf()` runs on the Dekaf your application has loaded (a Wolverine 7 host's own), and refuses with a sentence a Dekaf below 1.34.0 or of a major version other than 1: "Data Studio 3.0.0 reads Kafka with Dekaf 1.34.0 up to, but not including, 2.0.0, and this application uses Dekaf 1.33.0. Use a Dekaf 1.34.0 or later of major version 1 for this Data Studio."

## Wolverine

`DataStudio.Kafka.Wolverine` lists the Kafka clusters and topics of the application's Wolverine configuration:

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Kafka.Wolverine --prerelease
```

```csharp
builder.Services.AddDataStudio().AddKafka(k => k.UseConfluent().UseWolverineKafka());
```

`UseConfluent()` (package `DataStudio.Kafka.Confluent`) chooses the client the module reads Kafka with; the adapter chooses none, and Wolverine 7's own client is Dekaf. It reads `WolverineOptions` once, when the Kafka module first needs its clusters, and starts, connects and writes nothing. Each
Kafka transport becomes a cluster (`wolverine`, or `wolverine-{broker}` for a named broker), and each broker-per-tenant
registration becomes a cluster of its own, `wolverine/{tenant}`, which your policies see as `Cluster = "wolverine"`
with `TenantId` set. Listener and sender endpoints become topics with their direction, message types, serializer and
consumer group, and the native dead-letter topic is listed. A tenant that sets a consumer group of its own
(`ConfigureConsumers(c => c.GroupId = …)`) runs its listeners in that group, so its cluster's topics show the tenant's group wherever the group is the application's default one; a retry tier's group and one a topic sets itself are shown as they are.
A topic Wolverine serializes as CloudEvents is decoded as CloudEvents.

**A serializer of your own.** A custom `IMessageSerializer` that writes structured CloudEvents (with the content type
`application/json`, say) is not recognised by what it writes: the Kafka module guesses nothing from a value, because that would
change what `$.x` means on topics that are not CloudEvents. Declare the serializer, and the topics of every endpoint that
uses it, or a type derived from it, are decoded as CloudEvents, so `ce.type = '…'` and the `ce.*` chips find their records:

```csharp
builder.Services.AddDataStudio().AddKafka(k => k.UseWolverineKafka(w => w
    .CloudEventsSerializer<MyStructuredCloudEventsSerializer>()));
```

**One group per topic.** A listener's consumer group is shown on the topics that listener reads, with its lag, and on no
other: a topic the application only publishes to lists no group of it. A group you declare for the whole cluster with
`c.ConsumerGroup("…")` is shown on every topic, and where it has no committed offset on a topic it is named on one muted line
(*Groups with no committed offset on this topic*) instead of a row with no lag. A topic page reads the groups declared for the whole cluster and the one group of its own listener; of the groups the listeners use, the first 50 by name are read.

**Named brokers on one cluster.** Wolverine can register several named brokers against the same physical Kafka cluster (a
durable broker and a buffered twin, for example), and each is listed as a cluster of its own, `{ClusterKey}-{slug}` (the
cluster key is `wolverine` unless you changed it): the slug is the broker's name lower-cased, with every character outside
letters, digits and hyphens replaced by a hyphen, runs of hyphens collapsed to one and the ends trimmed. It is shown as
`Wolverine · {broker}`. The Kafka module never connects to merge them. Where two listed clusters have the same bootstrap servers
(compared as a set, from configuration, so order, spaces, letter case, a URI form's scheme and a trailing slash do not matter), the selector keeps each name as it is, adds
*(shared servers)* to the text of each such option (a keyboard or touch visitor never sees a tooltip) and puts
*Same servers as …* in the tooltip of each option and of the closed selector, and the Settings page says so, naming only the clusters you may see (it names `ExcludeBroker` only when one of
them is a named broker, which is the only kind it can leave out; otherwise it says to declare the cluster once). Leave a broker out of discovery by its
name, and nothing of it is listed (no cluster, topics, groups or tenants):

```csharp
builder.Services.AddDataStudio().AddKafka(k => k.UseWolverineKafka(w => w.ExcludeBroker("besteffort")));
```

The default transport has no broker name and is always listed.

The Kafka module never reads Wolverine's message store, never consumes with Wolverine's group ids, and never runs Wolverine's builder callbacks itself: with the Confluent driver they are not run at all (pass a token refresh through
`w.Cluster((broker, c) => c.OAuthBearerTokenRefresh(…))`), and the Dekaf driver runs the consumer's and the admin client's, as described below. **Discovery
adds no redaction rule:** declare rules for every topic that carries personal data.

**Key searches and the partitioner.** A search for one key reads only the partitions the topic's producer maps the key to, so the module needs to know how your Wolverine producer
partitions. It reads that from the producer's options, `KafkaProducerOptions.Partitioner` on the topic (or, with no options of its own, on the transport), and where that is unset from
what Wolverine 7 itself will choose when it starts: Dekaf's default (Kafka's murmur2, the Java client's hash) normally, and librdkafka's `ConsistentRandom` (CRC32 of the key) after
`opts.RestoreV6Defaults()`, which is what puts every key back on the partition Wolverine 6 used. So after `RestoreV6Defaults()` a key search reads the one CRC32 partition. `Fnv1A` is read as FNV-1a. `Sticky` is Dekaf's default and is read as murmur2 for a key that is not empty (a record with
no key or an empty key goes to a sticky partition, so a search for an empty key is always read whole). `RoundRobin` and `Random` place a record by nothing about its key, so those
topics are never pruned and a key search reads every partition.

**A producer for each partitioner.** Wolverine 7.0.0-rc.4 gives each distinct set of producer options its own producer, the partitioner included ([JasperFx/wolverine#6091](https://github.com/JasperFx/wolverine/issues/6091)), so a topic that sets only
`ConfigureProducer(p => p.Partitioner = …)` has a producer of its own, and the module claims that partitioner for it: its key searches read the one partition the partitioner maps the key to, and a topic with no options of its own keeps the transport's claim. Two kinds of topic on the application's own clusters get no claim: one that Wolverine's topic routing writes to with another hash than the topic's own (where the application routes messages with `ToKafkaTopics()`; a topic that only receives `BroadcastToTopicAsync` writes keeps its claim, and the check against the window's records below covers them), and a dead-letter topic, which is written with the options of whichever listener failed. A tenant's topics, its dead-letter topic included, take the tenant's claim, because every producer into a tenant's cluster uses the tenant's options. The module never reads your producer builder callbacks, so a partitioner chosen there is not seen; the module checks its claim against
the records of the window before it trusts it, and a mismatch turns pruning off for that topic and says so. A topic with a custom envelope mapper (an `IKafkaEnvelopeMapper` of your own, or a subclass of Wolverine's) gets no claim either, on the application's own cluster and on a tenant's, because Wolverine 7's mapper can choose the partition of a record (`OutgoingKafkaRecord.Partition`); its description says so, and its key searches read every partition. Wolverine's own two mappers, the default one and the raw-JSON one of `PublishRawJson()` and `ReceiveRawJson<T>()`, place nothing and keep the claim. A mapper of your own on the topic-routing endpoint (`ToKafkaTopics().UseInterop(…)`) takes the claim away from every topic, with or without a subscription. A customisation of Wolverine's own mapper (`UseInterop` with an `Action`, such as one that sets `Partition`, `InteropWithCloudEvents` or MassTransit interop) is not seen, because the mapper keeps its type: the check of the claim against the window's records is what catches it. A host that wants pruning for such a topic declares it itself, with `o.Topic("…", t => t.Partitioner(…))`.

**What Wolverine 7's options carry, and what they do not.** The cluster's connection is read from the options Wolverine keeps in plain properties - the bootstrap
servers, the client id, TLS, and a SASL mechanism with its user name and password (PLAIN, SCRAM-SHA-256 or SCRAM-SHA-512) - and Wolverine's other settings (custom
certificates, mutual TLS, credentials you keep out of the options, GSSAPI, OAuth bearer, AWS MSK IAM) live in its builder callbacks.

**Wolverine's builder callbacks, with the Dekaf driver.** If your application calls `UseDekaf()`, the module runs your `ConfigureConsumerBuilders` and `ConfigureAdminClientBuilders` callbacks on its own Dekaf clients (never the producer's), after the options' connection and **before** its own settings, so your credentials, TLS configuration (a custom CA through `UseTls(TlsConfig)`), OAuth bearer or MSK IAM reach the cluster, and the module's own settings (its client id, no topic creation, no group, its fetch and queue sizes, no client metrics, its request timeout and metadata refresh interval) are the last word whatever the callback said: a rebalance listener you set is replaced by the module's own, which does nothing (Dekaf would tell it at the end of every scan that partitions had stopped), a client-state listener you set (on the consumer or the admin client) is replaced by one that does nothing, the largest batch a fetch may decompress to (100 MiB: a batch over it makes the module stop reading that partition, which the search reports as "could not be read", and the batch is neither read nor skipped) and the consumer's queued minimum are Dekaf's defaults whatever the callback said, and adaptive fetch sizing, which `ForHighThroughput()` turns on, is bounded by the module's own fetch sizes. Before anything connects, the module reads what the callback built and **refuses the cluster** if the callback sets a consumer group id, registers an interceptor or a record filter, subscribes to topics, names other servers than the options do, throws, or builds a client this Dekaf does not show it (it reads what a built client shows through Dekaf's public views): the cluster is not listed, the Settings page says which kind of thing and never its value, and nothing of it is created on the broker. A **SOCKS5 proxy** a callback sets with `WithProxy` is allowed and works: the built client carries it to every broker, and the module never prints or words its address or credentials. Callbacks must therefore be safe to run more than once: the module runs them when the cluster list is first built and again for each scan. With the Confluent driver the callbacks are ignored, as before: a cluster whose credentials are only in callbacks is listed and the broker refuses it, so use `UseDekaf()` for such a cluster or declare it yourself with `AddCluster(...)`; a cluster whose options name GSSAPI, OAuth bearer or MSK IAM is not listed by the Confluent driver, with a note. Wolverine 7's listeners use Dekaf, whose group consumers speak only
KIP-848, so they need Kafka 4.0 or later, and their groups are the `consumer` protocol; the module reads those groups, members and lag as it does any other, and the topic page names
each group's protocol and lists its members, with the target the broker has for a member shown where it differs from what the member holds. During a rolling upgrade from Wolverine 6 one group holds classic
and consumer members at once: Kafka 4.4's default migration policy turns it into a consumer-protocol group, which lists its classic members too, with their client ids and assignments. Wolverine 7's
producers partition with Dekaf's murmur2, which is Kafka's own hash, so a search by key reads one partition after the module has sampled the window and verified that.

Wolverine 7 (as 6.61 did) keeps its broker-per-tenant registrations internal. The Kafka module reads them through a guarded probe that lists
nothing when Wolverine's shape differs. A tenant's cluster has no configuration until Wolverine has connected it, which
happens as the application starts, so the Kafka module reads tenants only after the application has started: until then the
Settings page says "Not listed: some clusters, because the application had not started", and the first read after it adds the
tenants Wolverine has connected. A tenant Wolverine had not connected by then is not listed. The same holds for a transport whose
servers Wolverine sets when it starts (`UseKafkaUsingNamedConnection(...)`), with or without `IncludeTenants`: it has none before, so it is
listed after the application has started too, and a transport that still has none then is noted.

The Settings page says what was not listed and why, without names.

A policy that checks only `Cluster` admits every tenant entry of that cluster: check `TenantId` to tell tenants apart.

## Diagnostics API

Your own code can read what the Kafka pages read, without an admin client of its own: resolve `IKafkaDiagnostics`, which
`AddKafka()` registers. It goes through the Kafka module's pooled clients and caches, so an answer may be up to the shell's
`RefreshInterval` old, and it asks no visitor's policy or capability: it reads what the application's credentials may read.
Nothing it returns is served by the studio.

```csharp
public sealed class ConsumerHealthCheck(IKafkaDiagnostics kafka) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        KafkaClusterStatus cluster = await kafka.GetClusterAsync("wolverine", ["orders"], cancellationToken);

        if (cluster.Problem is { } problem || cluster.Topics.Any(static x => !x.Listed))
        {
            return HealthCheckResult.Unhealthy(cluster.Problem?.Sentence ?? "The orders topic is not listed.");
        }

        KafkaGroupStatus group = await kafka.GetGroupAsync("wolverine", "orders-service", ["orders"], cancellationToken);
        KafkaMemberPlace place = group.PlaceOf("orders-service-1");

        return place.HasNothingToRead || place.State == KafkaMemberState.Behind
            ? HealthCheckResult.Healthy($"{place.RecordsWaiting ?? 0} records waiting")
            : HealthCheckResult.Degraded(place.Detail);
    }
}
```

A health check's description is often served without authentication. The sentences above name a topic, a group and a client id:
map the endpoint with a response writer that leaves descriptions out, or return your own words, where that matters.

- `GetClusterAsync(cluster, topics)`: whether the cluster answers, how many brokers its metadata names, and whether it lists each
  topic you name.
- `GetTopicAsync(cluster, topic)`: each partition's first and end offset, and `retention.ms`, `retention.bytes` and
  `cleanup.policy`.
- `GetGroupAsync(cluster, groupId, topics)`: the group's state and protocol (`GroupType`: `Classic`, `Consumer` for Kafka 4's own, or `Unknown` for a
  group Kafka does not know), its members with their client ids, hosts and partitions (and, in a consumer-protocol group, the `TargetAssignment` the broker
  has for each), and the committed offset, end offset, lag and owning member of each partition a member is assigned or the group has committed to on the
  topics you name. Data Studio never lists every committed offset of a cluster, so name the topics the group reads: a group with
  no member shows its position only on those.
- `PlaceOf(clientId)` on a group says where one member stands: `Standby` (it has no partition, and the broker has none in mind for it, because the topics
  have fewer partitions than the group has members), `Assigning` (a member of a consumer-protocol group that has no partition yet but has one it is to take
  over: it waits for the partition's owner to let it go, which is not standing by, so `HasNothingToRead` is false), `CaughtUp`, `Behind`, `NotAMember` (the
  coordinator removed it, or it never joined) or `Unknown` (the group, or the offsets of a partition the member owns, could not be read). It tells a quiet consumer from a stuck
  one. A partition with no committed offset, or one whose committed offset retention has passed, is counted from its first offset
  (`KafkaGroupPartition.FirstOffset`), so records that have expired are not waiting.

A refusal, a missing topic or an unreachable cluster is a `KafkaReadProblem` on the part of the answer it withheld (its outcome,
the client's error code and a sentence such as "Not available: needs `DESCRIBE` on group `orders-service`"), and the rest is still
read. A call throws only for what the caller got wrong or asked for: an unknown cluster key or a blank topic or group id
(`ArgumentException`), and a cancelled token. The cluster keys are in `IKafkaDiagnostics.Clusters`.

### When a broker goes away

Reading a consumer group while its broker is down is not harmless, in any program that uses librdkafka's admin API. A group
request that times out leaves work behind inside the client, and when a broker comes back librdkafka releases it twice
([confluentinc/librdkafka#4605](https://github.com/confluentinc/librdkafka/issues/4605)): the process aborts on Linux and macOS,
and on Windows it dies with an access violation or carries on with a damaged heap. No Confluent.Kafka release fixes it, so a
newer client does not help. It concerns the group reads only: `GetGroupAsync`, and the lag on a topic's page.

Both read the cluster's metadata first and read no group while it does not answer: `GetGroupAsync` then returns the
metadata's problem as the group's `Problem`, with no state, member or partition. So once an outage is under way no group
read is started, and what is exposed is a group read that was running when the broker went, or that started before the
next metadata read (one `RefreshInterval`) found it gone.

Data Studio closes the client a group read timed out on, at once, and builds another for the next read; closing it first is
what avoids the fault. What remains is the time a timed-out client stays open because another read on it is still running:
at most one request timeout, 10 seconds (20 for one kind of offsets read). A broker that returns inside that time can still
bring the process down.

A host that polls groups can make that time rarer still:

- Read all the groups you watch at one cadence, in one pass, so that their reads start and end together.
- Give a read the engine's own time. A caller that gives up early and asks again is answered from the read already
  running, not from a second one.

## Links

In a host with the Marten module, a correlation field declared with `Document("Order")` or `Stream()` links a record to that document
or stream, in the tenant of the record's `tenant-id` header. The document and stream pages offer **Find in Kafka**, which
opens related records for that id. A link grants nothing: the page it opens checks your access again. A record whose
`tenant-id` is redacted has no Marten links.

In a store that keeps each tenant in a database of its own, the link names the tenant and the studio opens the database that holds it
among those you may see. A static tenancy (`MultiTenantedDatabases(...)`) links whether or not the store's documents are tenanted, except where
they are tenanted and you listed `KnownTenantIds`: the studio reads which database serves each tenant from your configuration. A master-table,
sharded or one-server tenancy links only when the store keeps its rows per tenant and you listed no `KnownTenantIds`; where its documents are
single-tenanted it gets no Marten link, because nothing the studio may read without enumerating the tenancy says which database holds a tenant.

When the studio cannot place the tenant a link names - the tenant is not declared, is declared in two databases, or is declared in a database
you may not see - the page says what it says of an id that is not there ("No document with id ... is in ... for tenant ...", "No such stream"),
and reads nothing: it never shows the same id from the database that happens to be on screen. The words are the same whatever the reason, so
they tell you nothing about databases or tenants you may not see. Picking a database or a tenant in the header clears it.

`o.ExternalLink("Traces", "https://tempo.example.com/trace/{traceId}")` adds a link to your tracing or log tool, with
`{traceId}`, `{correlationId}`, `{from}`, `{to}`, `{fromMs}` and `{toMs}`. Never put a credential in a template: it is
shown to every visitor, and the Kafka module refuses user info and credential parameters at start: in the query or the fragment, any parameter named
`key`, `sig`, `auth`, `pwd`, `passwd` or `code`, or ending in `token`, `secret`, `password`, `signature`, `apikey`, `accesskey` or `credential`, whatever
its case and whatever `-`, `_` or `.` it holds (`api-key`, `X-Amz-Signature` and `private_token` are refused; `tokenizer` and `author` are not). A
placeholder goes in the path, the query or the fragment, never in the scheme or the host.

## Audit

Every search, every export, every live tail and every record opened is recorded in the studio's Activity page and in your log (events 9600-9609), with
who, the cluster, the topics, the window, the predicate with every redacted value replaced by `<redacted>`, what was read
and why it stopped. Reading a record's value is recorded separately from the search that found it, once per record per
session. A visitor sees an entry only if your policies would let them make the same read. A policy of yours that throws while the module asks about one cluster or topic
refuses that request, as a `false` would, and a cluster or topic whose question throws is left out of a list; it is written to your log as event 9612 once per ten minutes per cluster and kind of failure, with the exception attached and no topic, tenant or user in the line.
