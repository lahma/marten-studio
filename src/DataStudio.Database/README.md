# DataStudio.Database

The database kit of [Data Studio](https://github.com/lahma/marten-studio#readme): the pages and services every Data Studio database
module shares - the database browser and its rows, the SQL console's page, Relationships, Find, the scope selector, the module's rail
and the authorization, capability and audit services under them. A host does not reference it: a database module
(`DataStudio.Postgres`, `DataStudio.Marten`, `DataStudio.Sqlite`, `DataStudio.Fisher`) brings it.

It has no public API: everything in it is internal, shared with the Data Studio packages that are built on it, and a host's code never
calls it.

Its version is always the one of the Data Studio packages that bring it, and each of them depends on exactly its own build.
