# Versioning and stability

Data Studio 2.0 is a stable release, and it is still being shaped: a design that turns out wrong is corrected in the next
release, not carried along. So a release of any size (patch, minor or major) may break what a host compiles against. This page says what little is promised, and
[docs/upgrading.md](upgrading.md) names every break of a release, with what to write instead.

<!-- preview: remove at 3.0.0 -->
**3.0 is in preview** (`3.0.0-preview.8`), for Marten 10 and Wolverine 7 on their release candidates. A preview is published for
trial in real projects: the safety promises below hold for it, and everything else, names and options included, may still move before
`3.0.0`. Its packages are prereleases, so `dotnet add package` needs `--prerelease` and a central `PackageVersion` names the preview,
`3.0.0-preview.8`, exactly. Data Studio 2.0.x stays the line for Marten 9 and Wolverine 6.

The packages always ship together, at one version, each depending on exactly its own version of the ones below it, and
each checks at startup that the others are that version. Upgrade them together, and pin the version you tested.

## What holds

These are about safety, not about compatibility, and no release trades them away:

- **Capabilities are off until the host turns them on.** Every capability is off by default, a new one arrives off, and no
  release turns one on for you. `ReadOnly` keeps meaning that nothing writes.
- **Authorization is never widened.** A release never widens who may see or do something without a setting the host
  changes. A fix that narrows it (a gap closed) can arrive in any release.
- **A finding code keeps its meaning.** A code in [docs/health/codes.md](health/codes.md) is a letter and two digits,
  never reused for another check; a retired check keeps its row, marked with the release that retired it. New checks
  arrive in any release, so a new finding can appear and the opt-in ASP.NET Core health check can report `Degraded`
  where it did not before: accept a check you do not want (`AcceptedChecks`).
- **A log event id keeps its meaning.** An id is never reused for another event. Filter on the id, not on the message
  or the category.

## What may change in any release

- **The public API**: package ids, assembly names, namespaces, type and member names, registration calls and options.
  The approved baselines (`PublicApiTest*.verified.txt` in the test projects) make every such change deliberate and
  reviewed, not rare.
- **The snapshot JSON** ([docs/diagnostics.md](diagnostics.md#snapshot-json)) and the diagnostics read model: a change
  that is not an addition moves `schemaVersion`; a reader should ignore keys it does not know.
- **Capability names**, and which operations a capability covers, as long as nothing is turned on that was off.
- **Log categories**, which follow the names of internal types, and the event id ranges a package uses for new events.
- **Page addresses** (`/studio/marten/...`, `/studio/postgres/...`, `/studio/sqlite/...`, `/studio/fisher/...`, `/studio/kafka/...`): a page can move. A pasted link is kept working where that is
  cheap.
- **Markup and CSS**: the studio's HTML, its `ms-` classes and its design tokens are not a theming surface. A host must
  not style the studio from its own stylesheet; the studio never styles the host.
- **Wording**: a finding's title, detail and remedy, a page's sentences, a log message's text and how evidence is spelt.
  Match on codes and event ids, never on text.
- **The studio's own SQL** - what "Show SQL" shows - within the rules in [docs/security.md](security.md) (catalog reads
  lock nothing they list; the console's transaction is read-only).
- **Internal types and Razor components**: the pages and their parts are public types only because Razor makes them so.
  A host renders the studio by mapping it, never by placing one of its components.

## What it runs on

| | Supported | Tested |
|---|---|---|
| .NET | `net10.0` | .NET 10; on .NET 11.0 (GA, 11.0.0) the studio runs in a Release build of the host and in a Debug build with the 11 SDK. On .NET 11 the circuit starts only for a visitor the `FallbackPolicy` admits; an `AllowAnonymous()` mapping under a fail-closed policy is the usual case (dotnet/aspnetcore#69624, open): see [Hosting notes](setup.md#hosting-notes) |
| Marten (the Marten module) | 10.x from 10.0.0-rc.6 (Marten 9 needs Data Studio 2) | 10.0.0-rc.6 on every build |
| Npgsql (the Postgres module, Diagnostics) | from 9.0.4 | 9.0.4 and 11.0.0 (a Marten 10 host runs 11.0.0) |
| Microsoft.Data.Sqlite.Core (the SQLite module) | from 8.0.0, with no native SQLite of its own; the database browser needs a SQLite 3.37 or later (below it the browser's pages say so, and the Overview, Connection and Storage pages keep working), the console 3.50.2 or later | 8.0.0, 9.0.0, 10.0.0 and 10.0.15 |
| Fisher (the Fisher module) | `[2.0.0-rc.6, 3.0.0)`: a release candidate until Fisher 2.0.0, and one build of the module cannot run on two majors; Fisher brings the native SQLite | 2.0.0-rc.6 |
| Confluent.Kafka (the Kafka module) | from 2.14.0 | 2.14.0 and 2.16.0; no version is free of librdkafka's fault with a consumer group read across a broker restart ([kafka.md](kafka.md#when-a-broker-goes-away)) |
| Dekaf (`DataStudio.Kafka.Dekaf`) | 1.x from 1.31.0; `UseDekaf()` refuses an older one and another major. A Wolverine 7 host keeps the Dekaf `WolverineFx.Kafka` brings (1.32.1 for 7.0.0-rc.9) | 1.31.0 on every build, and 1.33.0 in a pass of its own |
| Apache Kafka | 3.9 and 4.x | `apache/kafka` 3.9.2 and 4.4.0, the classic consumer protocol on both and Kafka 4's own on 4.4.0 |
| WolverineFx.Kafka (`DataStudio.Kafka.Wolverine`) | 7.x from 7.0.0-rc.9 (Wolverine 6 needs Data Studio 2); a Wolverine 7 listener needs Kafka 4.0 or later | 7.0.0-rc.9 |
| PostgreSQL | 15 to 19; 14 and older are below the floor | every major from 15 to 19, 19 on its release candidate until its general availability |

PostgreSQL 14 reached its upstream end of life on 2026-11-12, and the supported floor is 15 since 3.0.0-preview.9 and 2.0.7. 14 is out
of the test matrix: every read the studio makes on 14 is still there, and health check S01 and the Overview say it is below the
floor, but no release is tested against it, and a minor release may stop supporting it outright. PostgreSQL 19 is supported on its release
candidate, and the matrix moves to its general-availability image in a later patch.

[docs/postgres-versions.md](postgres-versions.md) says what each version adds.

Any release may raise the Marten and Npgsql floors (they are Marten 10.0.0-rc.6 and Npgsql 9.0.4 today): a host that is
on an older one upgrades it before it upgrades the studio.

## Security fixes

In the latest release line only: see [SECURITY.md](../SECURITY.md).