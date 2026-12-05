using Fisher;
using Fisher.Storage;

using Weasel.Core;
using Weasel.Core.Migrations;

using DataStudio.Database.Services.Schema;
using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Services.Database;

/// <summary>One table a Fisher store declares: its physical name, what it is, and Weasel's description of it (columns, keys, indexes, foreign keys).</summary>
/// <param name="Name">The physical table name, schema prefix folded in.</param>
/// <param name="Kind">What the store means the table to be.</param>
/// <param name="Alias">A document table's alias (the name after <c>doc_</c>), or <see langword="null" />.</param>
/// <param name="Table">Weasel's table.</param>
internal sealed record FisherShapeTable(string Name, StoreObjectKind Kind, string? Alias, ITable Table);

/// <summary>
/// What a Fisher store's options declare for a database file, read with no connection: the tables Weasel would create (<see cref="Tables" />) and every object the store means to be its own
/// (<see cref="Declarations" />), keyed as the database browser keys objects.
/// </summary>
/// <param name="Prefix">The prefix Fisher puts on the store's tables: <c>fi_</c>, or <c>&lt;schema&gt;_fi_</c>.</param>
/// <param name="Declarations">The declared objects, in the shape the database kit classifies against.</param>
/// <param name="Tables">Every declared table, in declaration order.</param>
internal sealed record FisherStoreShape(string Prefix, SchemaDeclarations Declarations, IReadOnlyList<FisherShapeTable> Tables)
{
    /// <summary>The one schema a SQLite file shows, and the one every declared object is keyed under.</summary>
    internal const string Main = "main";

    /// <summary>The prefix of a document table after the store's prefix.</summary>
    internal const string DocumentFamily = "doc_";

    /// <summary>The four tables SQLite's FTS5 keeps behind a virtual table, by suffix.</summary>
    internal static readonly string[] FullTextShadowSuffixes = ["_config", "_data", "_docsize", "_idx"];

    /// <summary>The document tables, in name order.</summary>
    public IEnumerable<FisherShapeTable> Documents => Tables.Where(static x => x.Kind == StoreObjectKind.DocumentTable).OrderBy(static x => x.Name, StringComparer.Ordinal);
}

/// <summary>
/// Reads a store's declared objects from <c>BuildFeatureSchemas()</c>, which builds Weasel objects from the options and opens no connection, creates no file and registers no tenant: never from
/// the names in a file alone, because a flat table has no prefix to be found by.
/// </summary>
/// <remarks>
/// <para>
/// <b>What each declared object is.</b> A table named <c>&lt;prefix&gt;doc_&lt;alias&gt;</c> is a document table; <c>&lt;prefix&gt;events</c> and <c>&lt;prefix&gt;streams</c> are the event store's; every
/// other table with the store's prefix (progression, dead letters, tags, natural keys, parked identities, floors, range marks, the rebuild plan and queue, slice indexes, tag versions, <c>hilo</c>) is
/// the store's bookkeeping; a table <em>without</em> the prefix is declared by a projection (a flat table), the store's and browsable. A view, a trigger and anything else that is not a table (the
/// FTS5 virtual table) is bookkeeping, and so are the four shadow tables FTS5 keeps behind a virtual table.
/// </para>
/// <para>
/// <b>A flat table named like Fisher's.</b> A projection's table whose name starts with the store's own prefix reads as bookkeeping: the wrong answer in the safe direction (its rows are never read raw).
/// </para>
/// </remarks>
internal static class FisherStoreShapeReader
{
    /// <summary>Reads what <paramref name="store" />'s options declare.</summary>
    /// <param name="store">The store.</param>
    public static FisherStoreShape Read(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        string prefix = FisherSqlText.Prefix(store.Options.DatabaseSchemaName);
        Dictionary<string, StoreDeclaredObject> objects = new(StringComparer.OrdinalIgnoreCase);
        List<FisherShapeTable> tables = [];

        foreach (IFeatureSchema feature in store.Database.BuildFeatureSchemas())
        {
            foreach (ISchemaObject schemaObject in feature.Objects)
            {
                string name = schemaObject.Identifier.Name;

                switch (schemaObject)
                {
                    case ITable table:
                        (StoreObjectKind kind, string? alias) = KindOf(name, prefix);
                        tables.Add(new FisherShapeTable(name, kind, alias, table));
                        Add(objects, name, kind, alias);
                        break;

                    case ViewBase or TriggerBase:
                        Add(objects, name, StoreObjectKind.Infrastructure, null);
                        break;

                    default:
                        // The FTS5 virtual table: it and the four shadow tables FTS5 keeps behind it.
                        Add(objects, name, StoreObjectKind.Infrastructure, null);
                        foreach (string suffix in FisherStoreShape.FullTextShadowSuffixes)
                        {
                            Add(objects, name + suffix, StoreObjectKind.Infrastructure, null);
                        }

                        break;
                }
            }
        }

        // A tenant registry that lives in a store's own file under a schema name of its own (tenantsx_fi_tenants) carries no store's prefix and holds connection strings: it is the store's, bookkeeping,
        // and never read raw. Its name is the registry's own pure getter; the registry is never asked to list or build anything.
        if (store.Tenancy is DynamicTenancy { Source: MasterTableTenantSource registry })
        {
            string registryTable = registry.QualifiedTableName.Trim('"');

            if (registryTable.Length > 0)
            {
                Add(objects, registryTable, StoreObjectKind.Infrastructure, null);
            }
        }

        string[] own = [FisherStoreShape.Main];
        HashSet<string> managed = new(StringComparer.OrdinalIgnoreCase);
        foreach (FisherShapeTable table in tables)
        {
            managed.Add(SchemaKey.For(FisherStoreShape.Main, table.Name));
        }

        // Indexes and functions: the database browser reads indexes from the file, SQLite has no functions of a store's, and the Schema page reads Weasel's objects itself.
        SchemaDeclarations declarations = new(own, [], managed, new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase))
        {
            Objects = objects,
        };

        return new FisherStoreShape(prefix, declarations, tables);
    }

    /// <summary>What a declared table is, from its name and the store's prefix.</summary>
    internal static (StoreObjectKind Kind, string? Alias) KindOf(string name, string prefix)
    {
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return (StoreObjectKind.ProjectionOrExtendedTable, null);
        }

        string family = name[prefix.Length..];

        if (family.StartsWith(FisherStoreShape.DocumentFamily, StringComparison.OrdinalIgnoreCase) && family.Length > FisherStoreShape.DocumentFamily.Length)
        {
            return (StoreObjectKind.DocumentTable, family[FisherStoreShape.DocumentFamily.Length..]);
        }

        return family.Equals("events", StringComparison.OrdinalIgnoreCase) || family.Equals("streams", StringComparison.OrdinalIgnoreCase)
            ? (StoreObjectKind.EventTable, null)
            : (StoreObjectKind.Infrastructure, null);
    }

    private static void Add(Dictionary<string, StoreDeclaredObject> objects, string name, StoreObjectKind kind, string? alias)
    {
        StoreDeclaredObject declared = new(FisherStoreShape.Main, name, kind, alias);
        objects.TryAdd(declared.Key, declared);
    }
}
