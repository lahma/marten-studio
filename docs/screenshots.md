# Screenshots

The [README](../README.md) shows two screens of each module; these are the rest, taken from the sample hosts and their
demo data. What every page shows is in [screens.md](screens.md).

## The shell

| | |
|---|---|
| [![Front page](screenshots/front-page.png)](screenshots/front-page.png) | [![Overview, dark](screenshots/overview-dark.png)](screenshots/overview-dark.png) |
| **The front page**: one tile per module, in the order the host added them | **The dark theme**, from the picker behind the gear button |

## Marten

| | |
|---|---|
| [![Marten overview](screenshots/overview-light.png)](screenshots/overview-light.png) | [![Document detail](screenshots/document-detail.png)](screenshots/document-detail.png) |
| **Overview**: what needs attention, the store at a glance and its projections | **A document**: its JSON on the left, what its metadata columns say on the right |
| [![Projections](screenshots/projections.png)](screenshots/projections.png) | [![Dead letters](screenshots/dead-letters.png)](screenshots/dead-letters.png) |
| **Projections and the async daemon**: shard state, progress and the high-water mark | **Dead letters**, expanded to the failing event and its exception |
| [![Schema drift](screenshots/schema-drift.png)](screenshots/schema-drift.png) | [![Relationships](screenshots/relationships.png)](screenshots/relationships.png) |
| **Schema**: what Marten would change, before anything is applied | **Relationships**: the foreign keys `StoreOptions` declares, checked against the ones Postgres holds |

## Postgres

| | |
|---|---|
| [![Database browser](screenshots/database-browser.png)](screenshots/database-browser.png) | [![Sessions](screenshots/postgres-sessions.png)](screenshots/postgres-sessions.png) |
| **Database**: every table, view, function, trigger, sequence and type; here a Quartz.NET job store | **Sessions**: who is connected, what they run and what they wait for |
| [![Table rows](screenshots/database-rows.png)](screenshots/database-rows.png) | [![Row detail](screenshots/database-row-detail.png)](screenshots/database-row-detail.png) |
| **A table's rows**: a filter with its index verdict, keyset paging and typed headers | **One row**: every column, what it points at and what points at it |
| [![Relationships over tables](screenshots/relationships-quartz.png)](screenshots/relationships-quartz.png) | [![Postgres overview](screenshots/postgres-overview.png)](screenshots/postgres-overview.png) |
| **Relationships** over plain tables, beside the document types | **The Postgres module alone**, in a host with no Marten |

## Firebird

| | |
|---|---|
| [![Firebird overview](screenshots/firebird-overview.png)](screenshots/firebird-overview.png) | [![Firebird tables](screenshots/firebird-tables.png)](screenshots/firebird-tables.png) |
| **Overview**: what needs attention, the database's settings and what it holds | **Tables**: every object by kind, with its columns, indexes and size |
| [![Firebird rows](screenshots/firebird-rows.png)](screenshots/firebird-rows.png) | [![Firebird uses](screenshots/firebird-object.png)](screenshots/firebird-object.png) |
| **A table's rows**: a filter with its index verdict, and typed headers | **What uses what**: the views, triggers, routines and constraints that depend on a table, column by column |
| [![Firebird query reads](screenshots/firebird-query-reads.png)](screenshots/firebird-query-reads.png) | [![Firebird health](screenshots/firebird-health.png)](screenshots/firebird-health.png) |
| **After a query**: the rows, and how many records each table read for them, by index and in sequence | **Health**: a finding with its evidence and the statement to put in a migration |
| [![Firebird storage](screenshots/firebird-storage.png)](screenshots/firebird-storage.png) | |
| **Storage**: each table's data pages, large blobs and indexes, as the server's statistics service counts them | |

## Kafka

| | |
|---|---|
| [![Kafka topics](screenshots/kafka-topics.png)](screenshots/kafka-topics.png) | [![Kafka record](screenshots/kafka-record.png)](screenshots/kafka-record.png) |
| **Topics**: the ones the application's own credentials can describe | **A record**: key, headers, attributes and value, with the fields your rules redact masked |
| [![Kafka live tail](screenshots/kafka-tail.png)](screenshots/kafka-tail.png) | [![Kafka related records](screenshots/kafka-related.png)](screenshots/kafka-related.png) |
| **Live tail**: records as they arrive, paused and resumed without losing its place | **Related records**: across topics, by the correlation fields you declare |

## Wolverine

| | |
|---|---|
| [![Wolverine message stores](screenshots/wolverine-stores.png)](screenshots/wolverine-stores.png) | [![Wolverine dead letter queue](screenshots/wolverine-dead-letters.png)](screenshots/wolverine-dead-letters.png) |
| **Message stores**: each store the application's Wolverine holds, with its counts | **Dead letter queue**: one line a dead letter, its exception and the address it came in on cut to fit |
| [![One Wolverine dead letter](screenshots/wolverine-dead-letter.png)](screenshots/wolverine-dead-letter.png) | [![Wolverine stuck messages](screenshots/wolverine-stuck.png)](screenshots/wolverine-stuck.png) |
| **A dead letter**: its message body on the left, the exception, the envelope and the headers on the right | **Stuck messages**: what no node is handling, a finding that opens to the messages |
| [![Wolverine message handlers](screenshots/wolverine-handlers.png)](screenshots/wolverine-handlers.png) | |
| **Message handlers**: each message type and the methods that handle it, with the endpoints folded below | |
