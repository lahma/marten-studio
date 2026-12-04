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
| **Overview**: the store, its tenancy, stream identity and the databases behind it | **A document**: its JSON on the left, what its metadata columns say on the right |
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

## Kafka

| | |
|---|---|
| [![Kafka topics](screenshots/kafka-topics.png)](screenshots/kafka-topics.png) | [![Kafka record](screenshots/kafka-record.png)](screenshots/kafka-record.png) |
| **Topics**: the ones the application's own credentials can describe | **A record**: key, headers, attributes and value, with the fields your rules redact masked |
| [![Kafka live tail](screenshots/kafka-tail.png)](screenshots/kafka-tail.png) | [![Kafka related records](screenshots/kafka-related.png)](screenshots/kafka-related.png) |
| **Live tail**: records as they arrive, paused and resumed without losing its place | **Related records**: across topics, by the correlation fields you declare |
