# DataStudio.Database.Core

The database-neutral core under [Data Studio](https://github.com/lahma/marten-studio#readme)'s database modules: the store,
database and tenant scope, the source seam over ADO.NET and the bounded log values. It has no ASP.NET Core and no database
driver. A host does not reference it: `DataStudio.Postgres.Diagnostics` and the database kit (`DataStudio.Database`, which every database module brings) bring it.

It has no public API: everything in it is internal, shared with the Data Studio packages that are built on it, and a host's
code never calls it.

Its version is always the one of the Data Studio packages that bring it, and each of them depends on exactly its own build.
