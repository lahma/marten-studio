# Data Studio Wolverine sample host

A small ASP.NET Core host of issue #220: Marten and Wolverine 7 in one application on one PostgreSQL, with Data Studio's Marten and Wolverine modules mounted
at `/studio`. The front page has a tile for each, the Marten pages are at `/studio/marten` and the Wolverine pages at `/studio/wolverine`.

```powershell
dotnet run --project samples/DataStudio.Sample.Wolverine
```

With no `ConnectionStrings:Postgres` it starts a throwaway `postgres:17-alpine` through Testcontainers and logs a banner at Warning:

> Data Studio Wolverine sample: started a throwaway PostgreSQL at {host:port}; it is deleted when this process stops. Set ConnectionStrings:Postgres (and start with --allow-data-generation) to use your own.

It never falls back to `localhost`. With Docker absent and nothing configured it stops with:

> Data Studio Wolverine sample: no ConnectionStrings:Postgres is configured and Docker is not available to start a throwaway PostgreSQL. Start Docker, or set ConnectionStrings:Postgres to a database you own (the sample creates tables and sends messages there only with --allow-data-generation).

Open `http://localhost:5215` and sign in at `/login` as `staff`, `operator` or `acme` (the password is the user name). The traffic starts with the host, and every
page of the Wolverine module has data within a few seconds.

| Switch or variable | What it does |
|---|---|
| `--allow-data-generation` | Uses the database in `ConnectionStrings:Postgres` (the schemas `orders`, `billing`, `wolverine` and `wolverine_billing` are created in it, and messages are sent through them). Without it a configured database is refused. |
| `ConnectionStrings:Postgres` | A PostgreSQL of your own. |

## What is configured

`SampleWolverine.Configure` is the host of #220: Wolverine 7 with `IntegrateWithWolverine()` on one database, Marten's conjoined multi-tenancy, durable inbox and
outbox with inbox partitioning (`EnableInboxPartitioning`), an `InboxStaleTime` and an `OutboxStaleTime` of ten minutes, `UnknownMessageBehavior.DeadLetterQueue`,
`UseWolverineManagedEventSubscriptionDistribution`, the `Balanced` durability mode, and an ancillary Marten store (`IBillingStore`). `WolverineFx.RuntimeCompilation`
generates the handlers when the host starts.

`WolverineFx.Marten` 7.0.0 asks for Marten 10.0.1, one patch above the floor the Marten module is built at, so this project (like the Wolverine module's live suite)
raises the Marten it restores to 10.0.1, only when it is lower. The Marten module's own floor stays 10.0.0.

## The traffic

`SampleTraffic` sends through Wolverine's `IMessageBus` (no `wolverine_*` table is written by hand): a burst at start and then a few messages every four seconds.

| Message | What happens to it |
|---|---|
| `PlaceOrder` | stored as a Marten `Order` in the message's tenant; fails for customers named `Declined…` (a card declined), `Backorder…` (no stock) and `Blocked…` (an `InvalidOperationException`) |
| `ChargeInvoice` | stored as an `Invoice` in the billing store |
| `NotifyPartner` | always times out; carries `Authorization: Bearer …`, which the Wolverine module masks |
| `RemindCustomer` | scheduled 2 minutes, 7 minutes, 25 minutes, 2 hours, 9 hours and 2 days ahead |
| `SyncInventory` | always fails with a transient exception; `OnException<…>().Requeue().AndPauseProcessing(30 minutes)` pauses its durable local queue, and the messages sent to it wait in the inbox, unowned, which Wolverine's recovery leaves alone while the listener is paused: Wolverine's own read counts an incoming row that no node owns as stuck at once, at any stale time, so the Stuck messages page shows them as incoming messages no node is handling. `Requeue()` is three attempts: after two pauses the third failure dead-letters a `SyncInventory`, about an hour in |
| `UnknownNotice` | has no handler: dead-lettered as an unknown message |
| `WebhookEvent` | sent to the queue `local://webhooks?code=abc123`, whose address carries a secret the module masks (`code=•••`) |

## The three users

| User | Wolverine module | Marten module |
|---|---|---|
| `staff` | every store and tenant, read only | read only |
| `operator` | every store and tenant; may replay and discard dead letters | read only |
| `acme` | the tenant `acme` only: the whole store is refused, so no store is listed until an address names it (`?mstore=…&mtenant=acme`) | read only, tenant `acme` only |

The Marten module's capabilities are not set, so nobody changes a document or a stream through it.
