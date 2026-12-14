# Security policy

## Supported versions

Data Studio's packages ship together, at one version, each pinned exactly to the ones below it: `DataStudio`,
`DataStudio.Database.Core` and `DataStudio.Database` (from 3.0), `DataStudio.Postgres.Diagnostics`, `DataStudio.Postgres`, `DataStudio.Marten`, `DataStudio.Sqlite` (from 3.0), `DataStudio.Kafka.Core`, `DataStudio.Kafka.Confluent` and `DataStudio.Kafka.Dekaf` (from 3.0),
`DataStudio.Kafka` and `DataStudio.Kafka.Wolverine`. Security fixes are made in the latest release line (3.x) and in 2.x, the line for Marten 9 and Wolverine 6, which gets security fixes and little else: no new features.

| Version | Supported |
|---|---|
| 3.x (latest minor) | Yes |
| 2.x (latest minor) | Security fixes only |
| 1.3.x (Marten Studio, Postgres Studio, KStudio) | No: upgrade to 2.x ([docs/upgrading.md](docs/upgrading.md)) |
| 1.2 and earlier | No |
| 0.x | No |

The Marten module's floor on Marten follows the latest release: 9.57.0 in 2.x, 10.0.0 in 3.0. It is well past the first Marten 9 release with
the fixes for GHSA-q4xm-rhx9-xjm4 and GHSA-frqq-p5g3-8jq5 (9.39.0), which was the floor before.

## Reporting a vulnerability

Please do not open a public issue. Report it privately through the repository's
[Security tab](https://github.com/lahma/marten-studio/security) ("Report a vulnerability"), with what you found, the
version, and how to reproduce it. You will get an answer within a week, and a fix, an advisory and a release as soon as one
is ready; you are credited in the advisory unless you ask not to be.

## What Data Studio is, and is not

Data Studio is an admin UI that runs inside your own application, with its data sources, stores, Kafka credentials and
roles. What it guards, and how, is written down in [docs/security.md](docs/security.md), and for the Kafka module in
[docs/kafka.md](docs/kafka.md): each module's three authorization layers, the capabilities (all off by default), the two
read-only switches, the read-only transaction under the Postgres SQL console, the SQLite module's read-only connection (D52, [docs/sqlite.md](docs/sqlite.md#the-guard)) and its console's version refusal, the audit, and what is masked from whom.

A report that the studio lets a visitor do what those documents say a host's configuration allowed (a capability the host
turned on, a policy that admits everybody) is a configuration question rather than a vulnerability. One where the studio
does more than the documents say is a vulnerability, and we want to hear about it.
