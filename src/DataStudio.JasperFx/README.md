# DataStudio.JasperFx

The store kit of [Data Studio](https://github.com/lahma/marten-studio#readme): the pages and services every Data Studio event-store module
shares - documents, streams and events, projections and the async daemon, tenants and stores. A host does not reference it: a store module
(`DataStudio.Marten`, `DataStudio.Fisher`) brings it.

It has no public API: everything in it is internal, shared with the Data Studio packages that are built on it, and a host's code never
calls it.

Its version is always the one of the Data Studio packages that bring it, and each of them depends on exactly its own build.
