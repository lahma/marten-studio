# Testing

This is the full text of D16, D19, the description of the seven kinds of test and the culture the fast suites run in. `tests/AGENTS.md` states each rule in brief; this document holds the detail and wins where they differ.

## D16

**D16 — xunit.v3 3.2.2, fourteen test projects all matching `*.Tests`.** Nine are fast and need no Docker:
`tests/DataStudio.Tests` (the shell, over fake modules and with no database), `tests/DataStudio.Postgres.Tests` and
`tests/DataStudio.Marten.Tests` (the two database modules; the Postgres suite has no Marten anywhere in its graph, and holds the database core's and kit's tests: their fences, version guards and empty public API),
`tests/DataStudio.Sqlite.Tests` (the SQLite module: its read guard on real SQLite files in a temporary folder per test, its sources and its fence; no Docker, in `fi-FI` like the others; its `Browser/` folder drives the SQLite sample in Chromium, which needs no Docker and, as every browser suite, skips locally with a reason when Chromium is missing and throws on CI, D19),
`tests/DataStudio.Firebird.Tests` (the Firebird module: its connection strings, its statement and reach checks, its sources, words and fence, with no server; what only a server can show is its live suite's),
`tests/DataStudio.Fisher.Tests` (the Fisher module: its registry, tenancy, reads, Schema page and sample on real Fisher-made files in a temporary folder per test, the rule that a read leaves the file alone (D54) and its fence; no Docker, in `fi-FI` like the others; its `Browser/` folder drives the Fisher sample in Chromium, which needs no Docker and, as every browser suite, skips locally with a reason when Chromium is missing and throws on CI, D19),
`tests/DataStudio.Kafka.Tests` (the Kafka module and engine: a Kafka-only host, with no Npgsql and no `DataStudio.Postgres*` in its
output folder), `tests/DataStudio.Kafka.Wolverine.Tests` (the Wolverine adapter, no Docker) and `tests/DataStudio.Wolverine.Tests` (the Wolverine module: its store catalog, authorization, pages and the allow-list over its IL, with no database). Five need Testcontainers:
`tests/DataStudio.Marten.Integration.Tests`, `tests/DataStudio.Postgres.Integration.Tests` and `tests/DataStudio.Wolverine.Integration.Tests` also need Playwright (the Postgres one with no Marten
in its graph; the Wolverine one walks its sample host), `tests/DataStudio.Firebird.Integration.Tests` starts Firebird 3.0, 4.0 and 5.0 servers for the guard's matrix (D58) and walks its sample host, and `tests/DataStudio.Kafka.Integration.Tests` starts Kafka brokers. All fourteen match the glob in `ITest.TestProjects`, so one
`dotnet fallout Test` runs everything. The pins are load-bearing — see *Package budget changes*.

## D19

**D19 — Playwright browsers are installed by a Fallout `Browsers` target; locally the browser suite skips
with a reason, on CI a missing browser throws.** A developer should not pay a 150 MB Chromium download for
`dotnet fallout Test`, and CI must never report a green run whose browser tests quietly did not happen. The
skip message names the exact command that would install them.

## The seven kinds of test

There are seven kinds of test. Each kind below names the Marten module's projects; the Postgres module's two
mirror them for the Postgres pages - its fast suite (public API baseline, the assembly fence, the pages, the services and evaluators, the
diagnostics API) and its live suite - with no Marten anywhere in their graph; the shell's fast suite, the SQLite module's, the Fisher module's and the Kafka module's hold
the shell's, the SQLite module's, the Fisher module's and the Kafka module's own:

1. **Unit** (the folder of the area, `tests/DataStudio.Marten.Tests/Sql/`, `Documents/`, `Services/`, …) — SQL builder quoting and parameters, the read-only SQL
   guard theory, id parsing per column type, JSON path and Postgres-expression generation, the search
   grammar and its index verdict, the route table, options validation, the capability × `ReadOnly` truth
   table, the C# record generator, the round-trip differ.
2. **Component** (`tests/DataStudio.Marten.Tests/Components/`) — bUnit over `StudioComponentContext`
   (`JSInterop.Mode = Loose`, UTC time zone, a pinned serializer, real services except hand-written
   `Fake*DataService`s); the Postgres suite's is `PostgresComponentContext` and the Kafka suite's `KafkaShellContext`. The JSON viewer, document list,
   dialogs, layout authorization and read-only states, selectors.
3. **Endpoint and metadata** (`tests/DataStudio.Marten.Tests/Endpoints/`, the Postgres, shell and Kafka suites' `Endpoints/`) — the authorization matrix,
   sub-path re-rooting (`MapDataStudioTests`, in the shell suite, maps at a path of its own), the startup guard (it throws; each of four mappings
   satisfies it), and real `TestServer` requests for the page, its CSS and `blazor.web.js`. The shell's front page, which redirects to the module's home
   when there is one module and draws a tile for each when there are more, and the 404 of a 1.x address are `ShellFrontEndpointTests`.
4. **Public API snapshot** (`PublicApiTest.cs` in each fast suite, one baseline per package) — PublicApiGenerator and `Baseline`, `ComponentBase` types
   excluded (D20). Hard rule 7 governs the baseline.
5. **Conventions** (`tests/DataStudio.Marten.Tests/Conventions/` and each fast suite's own) — rules too easy to break silently to leave to
   review: the workflows are the generated ones and still carry the permissions they need; the layout tree
   (`docs/maintainers/layout.md`) matches disk; no `async void` in `src/`; README snippets equal the `#region`
   bodies in the sample's `Program.cs`; every `.ms-table` in `src/` is inside a scroll region (D25); the stylesheet
   still carries the shell rules the 0.2.0 UX pass measured (`StylesheetTests` and its `.Shell` part);
   `DataStudio.Marten.dll`, `DataStudio.JasperFx.dll` and `DataStudio.Fisher.dll` carry no `JasperFxSourceGeneratorApplied` marker while the Marten test assembly does
   wherever JasperFx stamps one (`JasperFxSourceGeneratorTests`, D3).
   `NoAsyncVoidTests` and `TablesAreScrollableTests` both strip comments before scanning, which is
   exactly what makes them capable of being silently vacuous, so each carries an anti-vacuity theory that
   proves the scanner still catches a synthetic offender and still ignores one in prose. What each conventions test holds:
   - **The fences** (hard rule 16): `ShellFenceTests` (`DataStudio.Tests`: the shell references ASP.NET Core and nothing else);
     `PostgresFenceTests` (`DataStudio.Postgres.Tests`: the Postgres module and the engine, and the engine's own no-ASP.NET-Core fence) and
     `CoreFenceTests` (the text half); `SharedStudioReferenceTests` (the Marten module references the Postgres module, never the reverse);
     `PostgresKafkaFenceTests` (`DataStudio.Postgres.Tests`) and `KafkaFenceTests` (`DataStudio.Marten.Tests`) with `ModuleNeutralityTests` (no Kafka in the shell, the Postgres module,
     the engine or the Marten module, in project files or text); `KafkaFenceTests`, `KafkaCoreFenceTests` (`DataStudio.Kafka.Tests`) and
     `KafkaWolverineFenceTests` (`DataStudio.Kafka.Wolverine.Tests`) for the Kafka three; `DatabaseCoreFenceTests` and `DatabaseFenceTests` (`DataStudio.Postgres.Tests`: the core and the kit, D51) and
     `SqliteFenceTests` (`DataStudio.Sqlite.Tests`: the SQLite module, no bundle, driver, store or other module), `StoreKitFenceTests` (`DataStudio.Marten.Tests`: the store kit, D53) and
     `FisherFenceTests` (`DataStudio.Fisher.Tests`: the Fisher module, which may reference Fisher and what it brings and nothing else). Each fence test carries a theory that proves its
     name list catches what it forbids and lets through what it must (the shell, a module and its own engine are all named `DataStudio…`).
   - **Words and names** (D49): `WordsTests` in each module's suite, one baseline of every sentence a module's words hold
     (`WordsTests_DataStudioMarten`, `…Postgres`, `…PostgresDiagnostics` for the engine alone, `…Kafka`), and one of each Kafka package that has no module's words
     (`KafkaEngineWordsTests`: `WordsTests_DataStudioKafkaCore`, `…KafkaConfluent`, `…KafkaDekaf`; `KafkaWolverineWordsTests` in `DataStudio.Kafka.Wolverine.Tests`:
     `…KafkaWolverine`), with `KafkaEngineWordsScanTests` refusing a startup, guard or note sentence, or any sentence-shaped literal, spelled anywhere but its assembly's words type (all the engine's own text, a visitor's and a host's, is in `KafkaEngineText` and pinned; the scan has no debt list, and a sink that matches nothing in the real source fails it); `ProductNamesTests`, which holds every module's
     words and every string literal and Razor text of `src/` free of a removed product name, with `ProductNameScan`'s reasoned allow-list;
     `PostgresWordsTests`, which renders every shared health check in the Postgres module's words and fails on a store word outside its reasoned
     allow-list, with an anti-vacuity fact in Marten's words (`PostgresWordsRenderTests` for the pages'). A words method is sampled one distinct value a parameter
     (a string is its name in angle brackets, the second int, `TimeSpan` or date of a method is not the first), so a baseline shows a sentence that swaps, repeats or
     drops an argument; `WordsSnapshotSampleTests` holds that.
   - **The log scans** (D49): `LogEventConventionsTests` (the Marten module), `PostgresLogEventConventionsTests`, `ShellLogEventConventionsTests` and
     `KafkaLogEventConventionsTests`, over one `LogEventScan`, hold that each event id is declared once across `src/` and that no template
     names a removed product; `EngineLogEventsTests` pins the Kafka engine's ids and levels; `LogLevelsTests` reads every partial of `StudioLog` and `MartenLog` and names
     every Warning, Error and Critical with its reason (a throttled event has no dispatcher, because the level must be the throttle's at the call);
     `RefusalLogValuesTests` holds every audit and refusal log value, and every direct Warning that names a route value, to `StudioLogValue`, and holds 9204 to
     the whole statement that ran (`KafkaRefusalLogValuesTests` for the Kafka module's, `KafkaLogValueParityTests` holds its copy of `StudioLogValue` equal to the
     original); `MuteKeyHashTests` holds the mute list to the HMAC.
   - **Composition** (D30, D34): `StudioModuleCompositionTests` (the composed descriptor, its refusals and its order, over fake modules in the Postgres suite),
     `MartenModuleCompositionTests` (the Marten module's two page roots and its seams), `StudioRouteTableModuleTests` and `StudioRouteTableTests` (the route table: roots, collisions and
     the 404), `KafkaOnlyRailRoutesTests`, `PostgresRailRoutesTests`, `MartenRailRoutesTests` and `KafkaRailRoutesTests` (every rail route and link constant of a module is a
     page below the module's segment, and no 1.x address is one; `MartenAndKafkaRailRoutesTests` in the Kafka live suite holds the two modules composed in either order), `KafkaOnlyHostTests` and `KafkaOnlyShellTests` (a host with only Kafka), and the live `Composition/` folder of the Kafka integration suite
     (Kafka beside Postgres, the audit beside it, anonymous). The shell's prerendered chrome of each module's front pages is held by `ShellGoldenTests`
     (golden files, in the Postgres, Marten and Kafka suites).
   - **Versions and packages**: `PostgresDiagnosticsVersionGuardTests` (`DataStudio.Postgres.Tests`: the engine's version guard, which refuses a newer or
     differently built `DataStudio.Postgres.Diagnostics` (a missing or older one fails in the loader first), and an IL scan that keeps `AddPostgres`'s own body
     free of engine types so that a newer engine whose members moved still reaches the guard, as `DataStudio.Marten.Tests`' `PostgresVersionGuardTests` does for
     the Postgres module, the engine and the shell one package up; `KafkaCoreVersionGuardTests` and `KafkaWolverineVersionGuardTests` for the Kafka three);
     `HealthCodesTests` (hard rule 7's codes table); `PublicApiShapeTests` and `DiagnosticsApiIsNotServedTests` (D31); `NpgsqlVersionTests`,
     `MartenVersionTests` and `PostgresSolutionFilterTests` (*Build*); `PackReadinessTests` (one version for every package, no label); `VersionFallbackTests`;
     `WorkflowGenerationTests` (each CI workflow's jobs against the generator's own answer), `TestShardPlanTests` (the shard plan's functions on synthetic tables) and `VersionSwitchReachTests` (the version reach, pinned and checked against each test project's restore graph); and `ReleasePushOrderTests` (*Release engineering*).
   - **Others**: `ReadmeSnippetTests` holds both READMEs to their samples: `README.md` to `samples/DataStudio.Sample.Marten/Program.cs` and
     `src/DataStudio.Postgres/README.md` to `samples/DataStudio.Sample.Postgres/Program.cs`. `NoUnboundedGateAwaitTests` holds every awaited gate to a bound. A
     singleton cache never resolves a scoped, authorization-bearing service: it is handed the scope the caller resolved
     under its own visitor (`DeadLetterGroupCache`, `EventTypeListingCache`), because the rigs share one
     `AuthenticationStateProvider` across DI scopes and so cannot catch a fresh scope with no user; a regression test of
     such a cache registers the real scoped `ServerAuthenticationStateProvider`.
6. **Marten API surface** (`tests/DataStudio.Marten.Tests/Marten/MartenApiSurfaceTest.cs`) — the contract with
   Marten at its floor, pinned two ways at once. A `CompileOnlyAsync` method that is never executed puts every
   member the design depends on into real C#, so the *compiler* checks signatures, generic constraints and
   optional-argument shapes; reflection facts then assert member by member, so a failure names the one
   member that moved rather than producing forty CS1061s. `Marten` is a floor, not a pin — this test is
   what makes that safe. Its doc comments also record the corrections found while verifying the design
   against the real assemblies (2026-09-14), which is why they are worth reading before calling a Marten
   API you have not used here yet. **Marten sources: sibling checkout `D:\Work\marten`** (fetch
   `upstream` tags, then read the tag matching `Directory.Packages.props` with `git show <tag>:<path>`) — with JasperFx at
   `D:\Work\jasperfx` and Wolverine, a current consumer, at `D:\Work\wolverine`; read them before
   decompiling. All three are read-only and shared with other sessions: never modify them, nor check out a tag in one.
7. **Integration and browser** (`tests/DataStudio.Marten.Integration.Tests/`) — one `postgres:17-alpine` via an assembly
   fixture (reuse enabled locally unless `MARTENSTUDIO_PG_REUSE=false`; `PostgresFixtureTests` pins the variable's
   name, which is the one the repository started with and still governs every container the suites start), one Marten schema per collection, everything driven *through* the studio's own services so the gating is
   exercised, not bypassed. A class that needs a server setting of its own (`pg_stat_statements` preloaded, a lowered
   `autovacuum_freeze_max_age`, `max_connections`, `wal_level=logical`, data checksums) starts a `postgres:17-alpine` of
   its own, never reused. `PgVectorLiveTests` starts `pgvector/pgvector:0.8.1-pg17` (`PgVectorServerFixture.Image`), the
   release whose defaults the studio quotes; an image that cannot be pulled skips the class locally, naming the
   `docker pull` command, and fails on CI (D19's rule). `PostgresVersionMatrix`
   (`tests/DataStudio.Postgres.Integration.Tests/Versions/`, an assembly fixture) starts one never-reused server per major on
   first use, `postgres:15.19-alpine` to `18.6-alpine` and `19.0-alpine` (19 is a supported leg that fails a run; `MatrixVersion`
   says outright whether a leg is a `Preview`, one that reports and never fails - none is today; 14 is no longer in the matrix, its code paths untested, and below the supported floor since 3.0.0-preview.9), with
   `pg_stat_statements` and B0's `app`/`probe`/`stats`/`mon` roles; `VersionMatrixLiveTests` runs the Postgres module's
   checks, every `MatrixReads` read, the held-lock read and the gate table on each (cost: decision-notes.md, *Testing*).
   A W5 packet appends its facts reads to `MatrixReads`. A test that creates, grants or alters a role on the matrix
   takes `PostgresVersionMatrix.IsolatedServerAsync`, never `ServerAsync`: roles are the cluster's, and the matrix's
   no-DDL fingerprint lists them. VERS's Aurora shim (`Versions/AuroraShim.cs`, Aurora's functions from AWS's signatures
   in `pg_catalog`) goes only into a database of its own on the matrix's PostgreSQL 17, never one a self-hosted test
   reads, which the detector would call Aurora; `Aurora/AuroraShimLiveTests` proves A1-A8 on it, and the marker rule D29
   states. `tests/DataStudio.Postgres.Integration.Tests/` is this suite's Postgres twin: the same rules (D19's gate,
   wait on the condition, `MARTENSTUDIO_PG_REUSE`), a container labelled
   `marten-studio.tests=DataStudio.Postgres.Integration.Tests` so it never attaches to this suite's.
   A live test whose assertion needs a `VACUUM` to remove rows works in a database of its own, as `IndexLintLiveTests`'
   T25 test does: a snapshot or transaction id that any other session of the database holds keeps the rows dead but not
   removable (from PostgreSQL 14, sessions of other databases do not count). It also runs `VACUUM (FREEZE)`, not a plain
   one: a plain VACUUM skips a heap page another backend has pinned at that instant (a checkpoint writing out the pages
   the delete dirtied) and leaves its deleted rows' index entries, while an aggressive one waits for the page's cleanup lock.
   A test that needs a `VACUUM` to mark pages all-visible (or frozen) loads with `set synchronous_commit = on`: the
   matrix and the shared container run with it off, a row cannot be hinted committed until the WAL writer has flushed its
   commit, and a VACUUM within that moment sets no page (`BaselineLiveTests`, measured on 14 to 18).
   A live test that resets statistics (`pg_stat_reset()`, `pg_stat_reset_shared()`, and `pg_stat_reset_single_table_counters()`
   too, which moves the database's `stats_reset` from null to a time) works in a database of its own, or on a server of its
   own, as `MaintenanceLiveTests`' T08 test and `SinceRestartLiveTests` do: the statistics window reads a reset time that
   moves between two sweeps as a reset, and every usage verdict (T01, T05, T06) of a class judging the shared `postgres`
   database withholds itself.
   Waits are always wait-on-condition, **never `Task.Delay`**. A bUnit condition wait (`WaitForAssertion`, `WaitForState`, `WaitForElement`) that
   names no timeout waits ten seconds, not bUnit's one: on a shared machine one second is a timing assertion in effect, and a correct render that
   came back late failed at exactly 1 s. `BunitConventionTests` sets the default in a module initializer, is linked into every project that
   references bUnit, and fails on a project that does not compile it and on any other file that sets the default; a test that means to prove
   something happens quickly passes its own timeout and says why. An interaction is awaited (`await button.ClickAsync()`): bUnit's `Click()` and
   `Change()` only queue the event while a render or a load still runs on another thread, and a lookup in the next line then sees the page before
   it, so `BunitConventionTests` fails on a call of any synchronous one. A test that holds the handler open keeps the task, waits for what the click opens,
   and awaits the task once it has released the handler. While something redraws the page on its own, such as a run in flight, the lookup and the event
   are one step: `await page.InvokeAsync(() => page.Find(…).ClickAsync())`. A test that holds a gate shut awaits it through `Bounded()`
   (`TestBounds`, one copy per fast suite); `NoUnboundedGateAwaitTests` fails on an unbounded await of a gate in the Marten and Kafka
   fast suites (`KafkaNoUnboundedGateAwaitTests`), and CI runs the fast suites and the live Firebird one with a ten-minute blame-hang
   timeout, so a hang fails with a dump naming the test.
   The Playwright scenarios live in `Browser/`
   (and the Health page's first one in `Health/`), over the addresses of 2.0 (`{mount}/postgres/…`, `{mount}/marten/…`): locally they skip with the install command in the
   reason when Chromium is missing; on CI a missing browser throws (D19). The browser suites record enhanced
   navigations (`StudioPage.EnhancedNavigations`) and assert none (`AssertNoPageFetch`).

## The fast suites run in fi-FI

The nine fast suites run in `fi-FI`, wherever they run: `SuiteCultureTests`, linked into all nine, makes it the process's default
culture from a module initializer before the first test, under `dotnet test`, the Fallout `Test` target and an IDE alike. A process default
and not xunit's `culture` setting, because that reaches only the test's own flow, and a `TestServer` request runs on a thread that does
not carry it, so a page's prerendered markup and the shell's golden files would still render in the machine's culture. The culture is
built without the machine's regional overrides, so it is ICU's `fi-FI` everywhere. It groups thousands with a no-break space and writes
its minus sign as U+2212, so a number the studio formats in the server's culture instead of the invariant one fails a test. #99 found 12
such faults that every English-culture run had passed: counts in tooltips (`50 000 events behind`) and `tabindex="−1"`, which a browser
drops. `SuiteCultureTests` fails if the culture stops reaching a test, a thread without the test's context or (in the three suites
with `TestServer`) a request. A test that needs another culture sets `CultureInfo.CurrentCulture` and restores it, as
`UpgradeHazardChecksTests` does with `tr-TR`. An expected value is written out, never formatted in the current culture: `$"{1234:N0} …"`
in a test passes whatever the product does. The three integration suites run in the machine's culture.

The suites catch only what some test renders, and the build catches what it can see. Every project under `src/` compiles with DS1305,
the analyzer in `analyzers/DataStudio.Analyzers` (`src/Directory.Build.props`), an error wherever a number or a date becomes text in the
server's culture where CA1305 does not look: an interpolation hole, a concatenation, `StringBuilder.Append`, `TextWriter.Write`,
`string.Concat` and `string.Join`, Blazor's `AddContent` and `AddAttribute` (markup, attributes and `@bind`), and, in a `.razor` file only,
`ToString`, `string.Format` and `Convert.ToString` without a provider, which CA1305 covers in a `.cs` file. It goes by type: a fractional
number or a date with any format but the invariant `O`, `R`, `s` and `u`, a `TimeSpan` written with `g`, an integer written with a
grouping, decimal, percent or currency format (`N0`, `F1`, `P`, `#,0`), and an integer the code shows to be negative
(`Focused ? 0 : -1`). The fix is the studio's usual one: `string.Create(CultureInfo.InvariantCulture, $"…")`,
`ToString(CultureInfo.InvariantCulture)`, or a string such as `"-1"`. `CurrentCultureTextAnalyzerTests` holds each shape, the `.razor` ones as
the code the Razor compiler generates for them.

Run over `src/` on 2026-11-22, it reported nothing, so it allows no false positive there. The review's first version of it (2026-11-21)
also took every difference for negative, and flagged seven, each non-negative by construction: a count past a limit it was just compared
with (`routes.Count - MaxRoutesNamed` in `StudioEndpointAuthorizationGuard`, `projection.Isolated.Count - IsolatedLimit` in
`Relationships.razor`, `unread.Count - UnconsumedLimit` in `EventFlow.razor`, `distinct.Length - SentenceLimit` in `EventFlow.cs`), a part
taken from its whole (`entries.Count - problems` in `EventShapePanel.razor`, `attempted - couldNot` in `Stores.razor`) and an SVG
coordinate (`Y(frame) + RowHeight - 6` in `PlanIcicle.razor`). So a difference is not taken for negative, and that is the gap the rule
leaves: an integer negative at run time with no minus sign in the code. It also misses a value of a type it does not know (an
`IFormattable` of the host's), a value a message template logs (the logger formats it), and code Razor writes in another shape than the
one the tests pin. The fi-FI suites stay behind all of these.

## The Kafka suites

`tests/DataStudio.Kafka.Tests` runs the engine on `FakeKafkaCluster`, a hand-written in-memory broker (D36), with no Docker (a negative timestamp given to its `Produce` is a record with no timestamp, `NotAvailable`: a pre-0.10 message, which a live 3.9 or 4.4 broker cannot be made to serve, so the knob has no contract test; a `LogAppendTime` record has the broker's time on both drivers, and `DekafScanReaderLiveTests` proves it live), and the Kafka module's pages over the
shell: **a Kafka-only host**. It references the shell, the Kafka module and its engine and no database project, so its output folder holds no `Npgsql.dll` and no
`DataStudio.Postgres*.dll` (`KafkaFenceTests`, `KafkaOnlyHostTests`). `tests/DataStudio.Kafka.Integration.Tests` runs the engine on `apache/kafka:3.9.2` and `apache/kafka:4.4.0`, one broker per image for the whole run (the collections `kafka-3.9` and `kafka-4`), and the module's pages
(`Shell/`, `Composition/`) beside the Postgres and Marten modules. Each broker is KRaft with SASL/PLAIN on the mapped listener, the `StandardAuthorizer`, `allow.everyone.if.no.acl.found=false` and topic auto-creation on, so "no topic created" is proved against a principal that could have created one. The fixture creates its ACLs from the host with `CreateAclsAsync` as `admin` (`kafka-acls.sh` inside the container cannot reach the advertised listener): `reader` has `READ` on topics `ks.` and groups `data-studio-`, `configreader` adds `DESCRIBE_CONFIGS`, `nogroup` has `READ` on `ks.` and no group ACL, and `describeonly` has `DESCRIBE` on `ks.` and `READ` on the groups but no `READ` on a topic. `[KafkaFact]` and `DockerAvailability` skip with a reason locally and fail on CI, as the Postgres suites do. `DescribeCluster` is allowed for every principal on these brokers, so a cluster refusal is proved on the fake only.

**The SCRAM broker (360-C).** `ScramKafka4Fixture` is a Kafka 4.4 broker of its own (never reused) whose one SASL listener speaks PLAIN and SCRAM-SHA-256: the environment spells a `-` in a listener's mechanism name `___` (`KAFKA_LISTENER_NAME_PLAINTEXT_SCRAM___SHA___256_SASL_JAAS_CONFIG`; `__` crashes the broker with "Could not find a 'KafkaServer'"), and `scramuser` is created with `kafka-configs.sh` inside the container once the broker answers (`KafkaFixture.OnStartedAsync`). `scramuser` is a **super user**, so "no topic and no group was created" (`BrokerInventory`, before and after) is proved against a principal that could have created either. `WolverineCallbackLiveTests.cs` has four classes: the SCRAM one (credentials only in the callbacks, with a control that fails without them and a key deserializer that throws), the hostile matrix on the plain broker (group id, interceptor, record filter, other servers), the mechanism kept in callbacks (no broker: Wolverine refuses a curated OAuth mechanism when it starts), and TLS with the fixture's CA through `UseTls(TlsConfig)`. The host is a sender only, so it opens no group of its own.

**The OAuth and client-certificate brokers (#187).** `OAuthKafka4Fixture` and `MutualTlsKafka4Fixture` are Kafka 4.4 brokers of their own, never reused, each in a collection of its own (`kafka-4-oauth`, `kafka-4-mtls`). The first's one SASL listener speaks PLAIN and OAUTHBEARER with Kafka's own unsecured JWS validator (`OAuthBearerUnsecuredValidatorCallbackHandler`): the fixture hands out a token provider whose `alg: none` tokens carry the principal in `sub`, and counts its calls. The second is an `SSL` listener with `ssl.client.auth=required`, a PEM keystore and truststore of the CA `TlsTestCertificates` generates, and `ssl.principal.mapping.rules` taking a certificate's CN as the principal; the base fixture's own admin calls run as `admin` with its certificate. In both a token's `sub` and a certificate's CN are the principal, so the plain broker's ACLs apply (`reader` reads `ks.` and a topic outside it is not listed). On Windows a Dekaf client certificate must come from a PKCS#12 round trip (`X509CertificateLoader.LoadPkcs12`): a key from `CreateFromPemFile` or `CopyWithPrivateKey` is ephemeral and SChannel cannot use it for client authentication (measured, `AuthenticationException`). Without its authentication neither broker answers before the deadline, so those tests assert only that the metadata is not OK. MSK IAM and GSSAPI have no broker here (AWS, and a KDC) and are unit-tested only (`DekafAuthenticationTests`).

**The contract suites.** `WireContract`, `WindowContract` and `ReaderAclContract` (`tests/DataStudio.Kafka.Tests/Contract/`) are abstract classes over `IContractCluster`, a wire plus a seeder; `ReaderAclContract` runs the reader as `nogroup` and as `describeonly`. The fast suite runs them on the fake; the live suite compiles the same files by link (`<Compile Include="../DataStudio.Kafka.Tests/Contract/…" Link="Contract/…" />`), links no fake, and runs them on both images (`WireContractLiveTests`, `WindowResolutionLiveTests`, `ReaderAclLiveTests`). The fake is trusted only where a contract test holds on both images: a fast test that relies on a Kafka behaviour relies on the contract test that proves it, and a fake behaviour the contract does not prove is not one a fast test may lean on. A new fake behaviour comes with its contract test in the same pull request. Seeding is test code, as `admin`; every timestamp is in the past, because Kafka 4 refuses a record stamped more than an hour ahead; topics are named `ks.{label}.{runId}.{n}` and deleted when the cluster is disposed. A transaction's markers reach the partition a moment after `CommitTransaction` or `AbortTransaction` returns, so `LiveContractCluster` waits, bounded at 30 s, until the last stable offset equals the high watermark before the test reads on.

**No live proof of "no metrics push" (310-F, measured).** A stock `apache/kafka` 4.4.0 broker advertises neither `GetTelemetrySubscriptions` (71) nor `PushTelemetry` (72) in its `ApiVersions` response unless a `ClientTelemetry` plugin is configured on the broker (the image carries none, and a test has no Java compiler to build one), and Dekaf, like the Java client, then disables its own telemetry and sends nothing, so a client left on Dekaf's defaults sends nothing there either: a live count of those requests (the broker's request log at DEBUG, `KAFKA_LOG4J_LOGGERS=kafka.request.logger=DEBUG`, names every request) would read zero for the driver and for the control, and prove nothing. The proof is at the client, without a broker: `DekafOverridesTests` (the setting per client kind, and the telemetry manager inside a built `AdminClient` and inside a built consumer, `ConsumerBuilder.Build()`, which constructs it without connecting, each read as disabled, with a default client of the same kind as the positive control) and the IL rule in `ForbiddenDekafCallsTests`. The day a broker with a telemetry plugin is available to the live suite, the live test counts the driver's client ids in its request log.

**Per driver (3.1).** The contract is one, and it runs on each driver (D36). The live classes take a `KafkaDriverKind` (`Confluent` or `Dekaf`, in `EngineHarness.cs`; `Wolverine7LiveTests` also asserts that the Dekaf the process loads is the driver's floor, 1.34, or later (`WolverineFx.Kafka` 7.0.0 asks for 1.32.1 or later, as rc.6 to rc.9 did, rc.5 asked for 1.31, and rc.4 1.25, which the driver raised), so a Wolverine 7 host on Dekaf 1.34 or later is proven, 310-F, 400-W, 940-K; `WolverineCodecRegistryTests` shows that Wolverine's registration of the three codecs and the driver's replace nothing of each other's, in either order): `WireContractLiveTests`, `ReaderAclLiveTests`, `ReadNeverWritesScanLiveTests`, `ScanMemoryCeilingLiveTests` and `Wolverine7LiveTests` each have a Dekaf subclass (`...Dekaf4`) in the Kafka 4.4 collection only, because Dekaf documents Kafka 4.0 as its own floor (the driver reads 3.8 and later, measured on 3.9.2 by `DekafKafka39LiveTests`), and Confluent keeps both images. What the contract cannot say for both clients is a virtual member the Dekaf subclass overrides (`RepositionNotAssignedCode`, `RefusedWithoutGroupAcl`: a consumer with no group id has no group to be refused; `SupportsConsumerProtocol`, false on Kafka 3.9, where the consumer-protocol group tests skip). The group tests (`A_group_on_the_consumer_protocol_...`, the mixed classic and consumer group in either order, and `PlaceOf`'s `Standby`, `Assigning` and `NotAMember`) run on the fake and on both drivers through `IContractCluster.JoinGroupMemberAsync`, whose members keep polling until one is told to `StopPolling` (310-E). `WireContractLiveTestsTls4` and `WireContractLiveTestsTlsDekaf4` run the whole contract on a broker with a TLS listener (`TlsKafka4Fixture`, the collection `kafka-4-tls`; `TlsTrustLiveTests` beside them), and `BrokerRestartGroupReadLiveTestsDekaf4` the broker restart through Dekaf. `DekafScanReaderLiveTests` holds what only Dekaf does (a deleted offset kills the consumer and the reader rebuilds it, a partition's end follows every one of its records for a slow consumer, a reposition delivers nothing from before the new offset, a `LogAppendTime` record has the broker's timestamp, a pause holds); `DekafReadNeverWritesLiveTests` the metadata twin of hard rule 17; `DekafKafka39LiveTests` pins what Dekaf does on a 3.9 broker. The fast twins are `DekafOverridesTests`, `DekafErrorMappingTests`, `DekafScanReaderRulesTests`, `ForbiddenDekafCallsTests`, `KafkaDekafFenceTests`, `KafkaDekafVersionGuardTests` and `KafkaDekafDriverTests`.

**`KSTUDIO_PACKET` and reuse.** Reuse follows `MARTENSTUDIO_PG_REUSE`, as in the Postgres suites: on locally, off on CI and when the variable is `false` or `0`. The label `marten-studio.tests=DataStudio.Kafka.Integration.Tests.{image tag}` gives each image a reuse identity of its own. An agent run also sets `KSTUDIO_PACKET` to its packet id; the fixture then labels the broker `kstudio.packet={id}`, and labels are part of Testcontainers' reuse hash, so two packets never attach to each other's broker (`KafkaFixtureTests` proves the hashes differ). With the variable unset, on CI or for a developer, nothing changes. Agent runs set `MARTENSTUDIO_PG_REUSE=false` as well, so the broker and its volumes go when the run ends.

**The loopback listener.** Testcontainers.Kafka 4.15.0's startup script ends `KAFKA_ADVERTISED_LISTENERS` with a comma when the container has no additional listener. Kafka 3.9 ignores the empty entry; 4.4 refuses to start ("advertised.listeners values must not be empty"). The fixture therefore adds `.WithListener("localhost:9095")`, a `PLAINTEXT` listener bound to the container's own loopback and mapped to no host port, which fills the empty slot. No test connects to it. Testcontainers 4.16.0 fixes the script ([testcontainers-dotnet#1772](https://github.com/testcontainers/testcontainers-dotnet/pull/1772)): drop the listener in the same pull request that moves the repository's Testcontainers rows to 4.16.0 or later.

**Volumes.** The `apache/kafka` image declares six anonymous volumes, and removing the container with `docker rm -f` leaves them behind. The fixture records the container's volumes when it starts and removes them with the container when it does not reuse it. `KafkaFixtureTests.A_disposed_broker_leaves_no_volume_of_ours` starts and disposes a throwaway 4.4 broker and asserts that none of its volumes is left; it skips, saying why, while reuse is on, because a reused broker keeps its volumes by design. Remove a reused broker by hand with `docker rm -f -v <container>`, which takes its volumes too. Never prune volumes by filter on a shared machine: the other sessions' volumes match the same filter.

**`DataStudio.Kafka.Wolverine.Tests`.** It is fast and runs no Wolverine host: the adapter over a `WolverineOptions` built in the test (Wolverine's fluent endpoint configuration is deferred until its runtime compiles it, so the tests shape the endpoints through their public members, which is what the adapter reads), the tenant probe against the real 6.61 types and against fakes with the probe's three member names, an IL scan of every method of the adapter for what it must never call, and the fences, with an output folder that holds no studio. The live Wolverine test is in `DataStudio.Kafka.Integration.Tests/Wolverine` and starts a real host on the 3.9 and 4.x brokers together (the collection `kafka-wolverine-pair` holds both fixtures): 3.9 for the application's own cluster and 4.x for its tenant `acme`, so a scan of `wolverine/acme` that finds the 4.x broker's record and not the 3.9 broker's proves which broker was read. Wolverine 6.61 does not start in its dynamic code mode without a runtime compiler package, so that host has no handler and runs in `TypeLoadMode.Static`.
