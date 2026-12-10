# Data Studio for Apache Kafka®

The second line is the Confluent.Kafka driver the module reads with, or `DataStudio.Kafka.Dekaf` (a managed-code client, the one Wolverine 7 uses) in its place: one driver to an application. For a Wolverine
application's clusters and topics, run the last line as well.

<!-- preview: remove at 3.0.0 -->
```shell
dotnet add package DataStudio.Kafka --prerelease
dotnet add package DataStudio.Kafka.Confluent --prerelease
dotnet add package DataStudio.Kafka.Wolverine --prerelease
```

The Kafka module of [Data Studio](https://github.com/lahma/marten-studio#readme): a Kafka section inside your own ASP.NET
Core application and over its own Kafka credentials, beside the Marten or Postgres pages or alone. Find a record by key,
header, CloudEvents attribute or value; read it with redaction applied; see the records related to it across topics; and
jump to the Marten document it refers to and back. A read never writes: no topic is created, no offset committed and no
group joined.

- `DataStudio.Kafka`: the pages. `services.AddDataStudio().AddKafka(k => k.AddCluster("orders", consumerConfig))`, beside
  `.AddMarten()` or `.AddPostgres()` or alone; `app.MapDataStudio()` serves the pages, at `/studio/kafka`. It brings the shell
  (`DataStudio`) and the engine, and references no database module, no diagnostics engine and no Npgsql.
- `DataStudio.Kafka.Core`: the engine, with no ASP.NET Core and no Kafka client (it comes with `DataStudio.Kafka`).
- `DataStudio.Kafka.Confluent`: the Confluent.Kafka driver, the client the module reads with: `AddCluster`, `OAuthBearerTokenRefresh` and `UseConfluent()`, extension methods in namespace `DataStudio.Kafka` (add `using DataStudio.Kafka;` where you call them). Add the package beside `DataStudio.Kafka`.
- `DataStudio.Kafka.Dekaf`: the Dekaf driver, over Dekaf 1.31.0 or later: `UseDekaf()` and `AddCluster(key, connection, KafkaDekafAuthentication)` (a client certificate, OAuth bearer, AWS MSK IAM or GSSAPI), extension methods in namespace `DataStudio.Kafka`. Add it beside `DataStudio.Kafka` instead of the Confluent package; it reads the client-neutral connection (servers, TLS, PLAIN or SCRAM) and that authentication, with client telemetry off.
- `DataStudio.Kafka.Wolverine`: `k.UseWolverineKafka()` lists a Wolverine application's clusters and topics; a Wolverine host also calls `k.UseDekaf()` or `k.UseConfluent()`.

Every capability is off by default (`SearchRecords`, `ReadPayloads`, `ExportRecords`, `LiveTail`), and each is asked of
your policies per topic. See the documentation for authorization, redaction and limits.

Apache Kafka is a trademark of the Apache Software Foundation. Data Studio is not affiliated with or endorsed by the Apache
Software Foundation.
