using Fisher;

using Weasel.Core;
using Weasel.Core.Migrations;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>One foreign key a document type declares: the column that holds the referenced id, and the table it points at.</summary>
/// <param name="Column">The column that holds the referenced document's id.</param>
/// <param name="TargetTable">The referenced document table's name.</param>
internal sealed record FisherForeignKey(string Column, string TargetTable);

/// <summary>
/// The foreign keys the options declare for a document table, read from the tables Fisher builds from them (<c>BuildFeatureSchemas</c> builds objects from the options and opens nothing, D54): the mapping's
/// own list is internal.
/// </summary>
internal static class FisherForeignKeys
{
    /// <summary>The keys of <paramref name="table" />, in declaration order.</summary>
    /// <param name="store">The built store.</param>
    /// <param name="table">The physical table's name.</param>
    public static IReadOnlyList<FisherForeignKey> Of(IDocumentStore store, string table)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(table);

        List<FisherForeignKey> keys = [];

        foreach (IFeatureSchema feature in store.Database.BuildFeatureSchemas())
        {
            foreach (ISchemaObject schemaObject in feature.Objects)
            {
                if (schemaObject is not Weasel.Sqlite.Tables.Table declared || !string.Equals(declared.Identifier.Name, table, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (Weasel.Sqlite.Tables.ForeignKey key in declared.ForeignKeys)
                {
                    // Between conjoined types the key is composite and the tenant comes first: the tenant half is the scope, the other half is the document's reference.
                    if (key.LinkedTable is { } linked && key.ColumnNames.Length > 0)
                    {
                        keys.Add(new FisherForeignKey(key.ColumnNames[^1], linked.Name));
                    }
                }
            }
        }

        return keys;
    }
}
