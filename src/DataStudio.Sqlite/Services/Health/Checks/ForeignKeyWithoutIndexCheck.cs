using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>A foreign key no index serves, and what may be said to do about it.</summary>
/// <param name="Key">The key.</param>
/// <param name="Statement">The index that would serve it; <see langword="null" /> for a table a store owns, and when a name cannot be quoted.</param>
/// <param name="Store">What a finding says when the table is a store's, or may be; <see langword="null" /> for the application's own.</param>
internal sealed record SqliteUnservedKey(CatalogForeignKey Key, string? Statement, SqliteStoreTable? Store);

/// <summary>
/// L01: a foreign key whose pointing columns no index leads with. Whether one does is the browser's own answer (<c>CatalogForeignKey.Covered</c>, the core's
/// <c>ForeignKeyNameCoverage</c>), so the Health page and a table's page never disagree.
/// </summary>
[SqliteHealthCheck("L01", HealthCostTier.Catalog, "Foreign key without an index")]
internal sealed class ForeignKeyWithoutIndexCheck : SqliteHealthCheck<IReadOnlyList<SqliteUnservedKey>>
{
    /// <inheritdoc />
    public override async Task<IReadOnlyList<SqliteUnservedKey>> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        CatalogForeignKey[] unserved = [.. (await context.ForeignKeysAsync().ConfigureAwait(false)).Where(static x => x.Covered == false)];

        if (unserved.Length == 0)
        {
            return [];
        }

        SqliteTableOwners owners = await context.TableOwnersAsync().ConfigureAwait(false);

        return await context.ReadAsync<IReadOnlyList<SqliteUnservedKey>>(
            connection =>
            {
                HashSet<string> taken = SqliteHealthQueries.ReadNames(connection);
                List<SqliteUnservedKey> keys = new(unserved.Length);
                Dictionary<string, string> composed = new(StringComparer.OrdinalIgnoreCase);

                foreach (CatalogForeignKey key in unserved)
                {
                    SqliteStoreTable? store = owners.Of(key.Table);
                    string? statement = null;

                    if (store is null)
                    {
                        IReadOnlyList<string?> collations = SqliteCatalogSource.LookupCollations(connection, key);
                        string alike = string.Join('\0', [key.Table, .. key.Columns, .. collations]);

                        // One index serves every key over the same columns in the same collations: a second one would be its duplicate (L02).
                        if (!composed.TryGetValue(alike, out statement)
                            && SqliteHealthQueries.CreateIndexStatement(key.Table, key.Columns, collations, taken) is { } index)
                        {
                            // Its name is taken for the statements after it: they are meant to be run together.
                            taken.Add(index.Name);
                            composed[alike] = statement = index.Statement;
                        }
                    }

                    keys.Add(new SqliteUnservedKey(key, statement, store));
                }

                return keys;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(IReadOnlyList<SqliteUnservedKey> facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        List<HealthFinding> findings = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach ((CatalogForeignKey key, string? statement, SqliteStoreTable? store) in facts)
        {
            string columns = string.Join(", ", key.Columns);
            string subject = key.Schema + "." + key.Table + " (" + columns + ") -> " + key.LinkedTable;

            // Two declarations of the same key are one missing index.
            if (!seen.Add(subject))
            {
                continue;
            }

            findings.Add(new HealthFinding
            {
                Code = "L01",
                Severity = HealthSeverity.Warning,
                Title = key.Table + "." + columns + " has no index that serves its foreign key",
                WhyItMatters =
                    "Deleting a row of the referenced table, or changing its key, makes SQLite look for the rows that point at it. With no index that leads with "
                    + "these columns that is a scan of the whole pointing table, for every such row, while the writer holds the database. SQLite does this only "
                    + "where foreign keys are enforced."
                    + store?.Sentence,
                Subject = subject,
                Evidence =
                [
                    new HealthEvidence("Table", key.Table),
                    new HealthEvidence("Columns", columns),
                    new HealthEvidence("References", key.LinkedTable + (key.LinkedColumns.Count == 0 ? string.Empty : " (" + string.Join(", ", key.LinkedColumns) + ")")),
                    .. store?.Evidence ?? [],
                ],
                Remedy = statement is null
                    ? null
                    : HealthRemedy.ForMigration(statement, "Creating the index reads the whole table once and holds the write lock while it does."),
            });
        }

        return new HealthVerdict(findings, null);
    }
}
