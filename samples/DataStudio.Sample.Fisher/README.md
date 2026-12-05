# Data Studio Fisher sample host

A small ASP.NET Core host that registers two [Fisher](https://github.com/JasperFx/fisher) stores of its own (SQLite-backed documents and events), adds Data Studio with the Fisher module, and
mounts it at `/studio`. The studio shows the Fisher module's pages at `/studio/fisher` (the overview, stores, tenants, documents, events, projections, configuration and schema) and the SQLite pages
(`/studio/sqlite`: the database browser, relationships, connection, storage and the SQL console) over the stores' files; [docs/fisher.md](../../docs/fisher.md) describes every page.

- **The primary store** is one file, `orders.db`, with **conjoined** event tenancy and two tenants, `acme` and `globex`. Its configuration (`Domain/SampleStore.cs`) uses Fisher's option
  variety on purpose: a soft-deleted document with optimistic concurrency and a foreign key, numeric revisions, a duplicated field, a hierarchy with two subclasses, a full-text index, every
  optional metadata column on one document type and none on another, a tag type, a natural key, a flat table projection, an inline aggregation, an inline snapshot, and async projections - one of
  them throws on purpose on one event (`POISON`), so the async daemon leaves a dead letter. The async daemon runs for this store alone.
- **The secondary store** (`IAuditStore`, named `Audit`) has **a file per tenant**, found through a directory tenant source: `north.db` and `south.db` exist, and the source also names `west`,
  whose file does not. It has no async daemon.
- The domain (documents, events, the three projections) is a copy of the Marten sample's store-neutral parts, ported to Fisher's projection classes.

```powershell
dotnet run --project samples/DataStudio.Sample.Fisher --urls http://localhost:5214
```

With no `FisherSample:Folder` configured it writes both stores into a new folder under the temporary directory, **through Fisher** (sessions, `StartStream`, the schema Fisher applies; never SQL
of its own), prints a banner naming the folder, and removes it when it stops (only if the folder still carries the sample's own marker file; it deletes nothing it did not create). With
`FisherSample:Folder` configured it opens `orders.db` and `audit/` in that folder **as they are**: no seeding, no schema (`AutoCreate.None`), no daemon, and the studio is read-only
(`FisherOptions.ReadOnly`).

Sign in at `/login` as `admin`, `ops` or `viewer` - the password is the user name.

| User | May open the studio | `BrowseDatabase` | `RunSql` | Change documents and streams | Steer the daemon and the schema |
|---|---|---|---|---|---|
| `admin` | yes | yes | yes | yes | yes |
| `ops` | yes | yes | no | no | yes |
| `viewer` | yes | no | no | no | no |

All the capabilities are on (`FisherCapabilities.All()`); the write policy, `DataStudioCapability`, is asked about each one by name against a `FisherStoreResource` and answers from the
user's scopes. `ViewDefinitions`, which the demo's users hold no scope for, is refused: they read definitions through `BrowseDatabase`, which implies it.

The host references `Fisher` itself, as a host that uses a store does: Fisher's source generator (bundled in its package as an analyzer, which does not flow through the module's reference)
emits the dispatchers of the demo's projections, so they are `partial`.
