# Data Studio for Wolverine

The Wolverine module of [Data Studio](https://github.com/lahma/marten-studio#readme): a Wolverine section inside your own ASP.NET
Core application, over the message stores of the application's own [Wolverine](https://wolverinefx.net). See the message stores,
dead letters, stuck and scheduled messages, nodes and handlers, read through Wolverine's own API. A read never sends, runs,
migrates or claims a message.

```shell
dotnet add package DataStudio.Wolverine
```

```csharp
services.AddDataStudio().AddWolverine();

app.MapDataStudio();   // serves the Wolverine pages at /studio/wolverine
```

- It brings the shell (`DataStudio`), at exactly its own version, and `WolverineFx` 7.0.0 or later (below 8.0.0). It references no database
  module and no Kafka package, and registering it connects to nothing and changes nothing of your Wolverine.
- Call it beside `.AddMarten()`, `.AddPostgres()` or `.AddKafka()`, or alone.
- Every mutating capability (`ReplayDeadLetters`, `DiscardDeadLetters`) is off by default and asked of your policies; see the documentation
  for authorization and limits: [docs/wolverine.md](https://github.com/lahma/marten-studio/blob/main/docs/wolverine.md).

Data Studio is not affiliated with or endorsed by the Wolverine project.
