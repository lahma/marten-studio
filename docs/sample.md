# The sample applications

The demo hosts in `samples/`, and what they seed.

## Sample application

```shell
dotnet run --project samples/DataStudio.Sample.Marten
```

Then open <http://localhost:5210>. With no connection string configured, the sample starts a throwaway
PostgreSQL container, prints a loud banner saying it did, and seeds a demo domain chosen to make the
studio's screens worth looking at: a duplicated unique column, a soft-deleted type with a foreign key and
optimistic concurrency, a strong-typed id, a subclass hierarchy in one table, application-assigned string
keys, one type with every optional metadata column on and one with all of them off, a two-megabyte
document, conjoined multi-tenant invoices, and an event store with three projections, one archived stream
and one deliberately poisoned stream that the async daemon turns into dead letters. It never falls back
to `localhost` silently; without Docker it throws with guidance. Set `ConnectionStrings:Marten` to point
it at a database of your own. On its throwaway database (or one `--allow-data-generation` names) it creates a
narrowed role, `studio_sample_reader`, and sets `SqlConsoleRole` to it, so the SQL console, the database browser and
the health checks read as that role; it creates no role and grants nothing anywhere else.

The Postgres module has a sample of its own, with no Marten: `dotnet run --project samples/DataStudio.Sample.Postgres`, then
<http://localhost:5211> - an admin database and three tenant databases listed through the host's own
`IPostgresDatabaseSource`; see [`samples/DataStudio.Sample.Postgres/README.md`](../samples/DataStudio.Sample.Postgres/README.md).

Sign in as `admin`, `ops` or `viewer` — the password is the user name. They differ by claim: `admin` has
read, write and destroy, `ops` read and write, `viewer` read only, which is how you can see what each
layer of the authorization contract does.

| Switch | |
|---|---|
| `--anonymous` | Map the studio with `AllowAnonymous()` instead of a policy, to show what an unauthenticated studio looks like. The landing page draws a red banner saying so. Never do this anywhere real. |
| `--readonly` | Set `DataStudioOptions.ReadOnly`, which turns every mutating capability off however they were configured. |
| `--path /ops` | Mount the studio somewhere other than `/studio`, which is what exercises the sub-path re-rooting. |
| `--no-daemon` | Host no async daemon (`AddAsyncDaemon(DaemonMode.Disabled)`), the shape of a production host whose projections run elsewhere. The studio shows progress from the database and logs nothing about it above Debug. |

> **Argument order does not matter.** The sample's boolean switches — `--anonymous`, `--readonly`,
> `--allow-data-generation`, `--no-daemon` — are switches, not `--key value` pairs: writing one means `true` and the
> token after it is left alone, so `dotnet run -- --anonymous --urls http://localhost:5000` and
> `dotnet run -- --urls http://localhost:5000 --anonymous` do the same thing. An explicit value is
> still accepted where a script wants to pass a variable (`--readonly false`, `--readonly=false`), and
> only a literal `true` or `false` counts as one. `--path /ops` is a pair and does take the
> token after it. This needs saying because .NET's own command-line configuration provider does *not*
> work that way — it reads `--key value` pairs, so a bare switch would otherwise swallow your `--urls`
> and then drop the URL without a word; `SampleOptions.HostArguments` reconciles the two before the
> host sees the arguments.

### Demo data generator

In the `Development` environment (or with `--allow-data-generation` elsewhere) the sample's landing page
carries a **Demo data** panel for the `admin` user — presets **Small**, **Medium** (about 100 k documents
and 100 k events), **Large** (about 1.2 M documents, 1.25 M events across 250 k streams) and **Custom** —
that runs as a cancellable background job with a progress bar, rows per second, an ETA and the async
daemon's lag, plus a truncate that removes exactly what was generated. Documents go in through a binary
`COPY`; order streams go through Marten sessions so the inline projection runs and the async ones have
something to catch up on, with one poisoned stream per 10 000 so the dead-letter screen has real content.
The studio's own services are measured against the Medium set in every integration run; the Large set
runs under `MARTENSTUDIO_LARGE=1`. See [`samples/DataStudio.Sample.Marten/README.md`](../samples/DataStudio.Sample.Marten/README.md).
The same panel has **Make it unhealthy** switches - a pinned gap, a session idle in a transaction, a bloated
table, a hogged pool - each turning itself off after ten minutes; see the sample's README.

## Wolverine sample

```shell
dotnet run --project samples/DataStudio.Sample.Wolverine
```

Then open <http://localhost:5215>. Marten and Wolverine 7 run in one host on one PostgreSQL, with the Marten and Wolverine modules of Data Studio
mounted at `/studio`. With no `ConnectionStrings:Postgres` the sample starts a throwaway `postgres:17-alpine` container, prints a loud banner saying it did, and
never falls back to `localhost`; without Docker it throws with guidance. A database of your own is used only with `--allow-data-generation`, because Wolverine
builds its tables there (the schemas `orders`, `billing`, `wolverine` and `wolverine_billing`) and the sample sends messages through them.

What it runs: Marten with conjoined multi-tenancy (`acme`, `globex`, `initech`) integrated with Wolverine, a second Marten store (`IBillingStore`) integrated
the same way, so the store selector has two stores, durable inbox and outbox with inbox partitioning, an `InboxStaleTime` and an `OutboxStaleTime` of ten minutes,
`UnknownMessageBehavior.DeadLetterQueue`, Wolverine-managed event subscription distribution and the `Balanced` durability mode. A hosted sender publishes a
few messages every few seconds through Wolverine itself (nothing writes a `wolverine_*` table by hand), and some of them fail:

- `PlaceOrder` fails by the customer's name, with three exception types: a declined card, an item out of stock, a blocked customer. With the timeout of
  `NotifyPartner`, Wolverine's unknown-message exception and, about an hour in, `SyncInventory`'s, the dead letters carry six exception types and all three tenants.
- `NotifyPartner` always times out and carries an `Authorization` header, which the dead letter page shows masked.
- `RemindCustomer` is scheduled two minutes, seven minutes, twenty-five minutes, two hours, nine hours and two days ahead, which the Scheduled messages page lists.
- `SyncInventory` always fails with a transient exception, and the error policy `OnException<…>().Requeue().AndPauseProcessing(30 minutes)` pauses its durable local
  queue: the messages sent to it meanwhile are released to the inbox with no owner, where Wolverine's recovery leaves them alone while the listener is not
  accepting, and Wolverine's own read counts an incoming row that no node owns as stuck at once, at any stale time. `Requeue()` is three attempts, so after two
  pauses the third failure dead-letters a `SyncInventory`, about an hour in.
- `UnknownNotice` has no handler: Wolverine dead-letters it as an unknown message.
- `WebhookEvent` goes to a queue whose address, `local://webhooks?code=abc123`, carries a secret in its query, as an HTTP endpoint's address does. The Message
  handlers page shows it as `local://webhooks?code=•••`.

Sign in as `staff`, `operator` or `acme`; the password is the user name.

| User | Wolverine module | Marten module |
|---|---|---|
| `staff` | reads every store and tenant; replay and discard are off for this user | read-only |
| `operator` | reads everything, and may replay and discard dead letters (`WolverineCapabilities.All()` with `WriteAuthorizationPolicy`) | read-only |
| `acme` | reads the tenant `acme` only: the store as a whole is refused, so no store is listed until the address names it with `mtenant=acme`, and the pages of a store its tenants share say that they need the whole store | read-only, the tenant `acme` only |

What each page shows in it:

| Page | In this sample |
|---|---|
| Message stores | the main store and the billing store, with the counts of the inbox, scheduled messages, outbox, dead letters and handled messages growing as the sender runs |
| Dead letter queue | dead letters of three exception types and all three tenants, and the unknown-message dead letter; filter by type, group by exception, replay and discard as `operator` |
| One dead letter | the exception, the envelope, the headers with `authorization` masked and the body in the JSON viewer |
| Stuck messages | the `SyncInventory` messages of the paused queue, under "Incoming messages no node is handling", as soon as the queue has paused; outgoing and past-due scheduled stay at none, because a healthy one-node host has none |
| Scheduled messages | the six `RemindCustomer` messages, with their due times and tenants |
| Nodes and agents | the one node, the leader, its agents and the node's records |
| Message handlers | the six handled message types and the endpoints, with the webhook queue's address masked |

| Switch | |
|---|---|
| `--allow-data-generation` | Use the database in `ConnectionStrings:Postgres`, creating the schemas `orders`, `billing`, `wolverine` and `wolverine_billing` in it and sending messages through them. Without it a configured database is refused. |

See [`samples/DataStudio.Sample.Wolverine/README.md`](../samples/DataStudio.Sample.Wolverine/README.md). The Wolverine module's live suite and its browser checks
(`tests/DataStudio.Wolverine.Integration.Tests`) run this host in Chromium.
