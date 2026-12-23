# Data Studio for Wolverine

The Wolverine module of [Data Studio](https://github.com/lahma/marten-studio#readme): a Wolverine section inside your own ASP.NET
Core application, over the message stores of the application's own [Wolverine](https://wolverinefx.net). See the message stores,
dead letters, stuck and scheduled messages, and handlers, read through Wolverine's own API. A read never sends a message,
runs a handler, migrates a database or claims an envelope.

```shell
dotnet add package DataStudio.Wolverine
```

```csharp
services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Staff")
    .AddWolverine(wolverine => wolverine.StoreAuthorizationPolicy = "MessageStores");

app.MapDataStudio();   // serves the Wolverine pages at /studio/wolverine
```

The shell's `AuthorizationPolicy` decides who gets in, and a mapping that says nothing about who may enter refuses to start.
`StoreAuthorizationPolicy` is asked about each message store and tenant on every read.

- It brings the shell (`DataStudio`), at exactly its own version, and `WolverineFx` 7.0.0 or later (below 8.0.0). It references no database
  module and no Kafka package, and registering it connects to nothing and changes nothing of your Wolverine.
- Call `AddWolverine()` beside `.AddMarten()`, `.AddPostgres()` or `.AddKafka()`, or alone.
- What a host configures: `StoreAuthorizationPolicy`, `WriteAuthorizationPolicy`, `Capabilities`, `ReadOnly` and `QueryTimeout` on `AddWolverine`, and, registered in your own container, an
  `IWolverineAuditSink` (called once per replay, discard and opening of a dead letter, with who, what and the outcome, so your own audit store receives it), an `IWolverineReplayGate` (asked, per
  message type and endpoint, before a replay runs, and able to refuse it with a reason or to ask for a confirmation), an `IWolverineReplayConfirmation` (says what the visitor must read and confirm first) and an
  `IWolverineWriteHook` (runs around the statement, so that your audit record can commit with it).
- `WolverinePage.DeadLetters.GetStudioPath()` gives the path of a page below the studio's, for a link in your own menu.
- Every mutating capability (`ReplayDeadLetters`, `DiscardDeadLetters`) is off by default and asked of your policies; see the documentation
  for authorization and limits: [docs/wolverine.md](https://github.com/lahma/marten-studio/blob/main/docs/wolverine.md).

Data Studio is not affiliated with or endorsed by the Wolverine project.
