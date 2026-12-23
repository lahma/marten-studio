using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Internal;
using DataStudio.Marten.Services.Health;
using DataStudio.Marten.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

namespace DataStudio.Marten.Services;

/// <summary>
/// The Marten module's <see cref="IHealthTableSource" /> (issue #8, G1): every ordinary and partitioned table of the store's own
/// schemas and of the schemas the database browser admits, with the store's declarations laid over the catalog.
/// </summary>
/// <remarks>
/// <para>
/// <b>A declared table is judged exactly as before.</b> The tables the store declares (<see cref="MartenTables" />) come
/// from its configuration alone, keep their kind, their origin-aware index rules and their <c>StoreOptions</c> remedies, and
/// stay <see cref="StudioTableOwnership.Owned" /> - Marten's event tables and bookkeeping included - and count toward the
/// cap first: they are always in the set.
/// </para>
/// <para>
/// <b>Every other table is the catalog's</b>, read by one shared, memoised statement through the sweep's own runner
/// (<see cref="HealthTableQueries.UndeclaredTables" />): <c>pg_class</c> and its kin, estimates only, no size function, no
/// per-table query, nothing locked that it lists (D27). It reads the store's own schemas and - only while
/// <c>Capabilities.BrowseDatabase</c> is on and <c>ReadOnly</c> is off - the ones <c>BrowsableSchemas</c> admits, and
/// never a schema the database browser does not. Each table is classified by <see cref="MartenDatabaseTables.Classify" />:
/// the host's own (<see cref="StudioTableKind.Relational" />, judged by every rule and given migration SQL), a recognised
/// library's (exempt from the index-design rules only), or somebody else's in a schema only <c>BrowsableSchemas</c> admits.
/// </para>
/// <para>
/// <b>What it leaves out.</b> A hidden document type's table, which is not even read; another registered store's tables,
/// whose policy a visitor-less sweep cannot ask, so the coverage sentence says they are not judged here; and, past
/// <see cref="TableCap" />, the smallest by estimated size, counted in the same sentence. Fail closed: when another
/// store's declarations cannot be read, nothing here can be told from that store's, and the set is the declared tables
/// alone.
/// </para>
/// </remarks>
internal sealed class MartenHealthTableSource : IHealthTableSource
{
    /// <summary>How many tables a sweep judges at most - the Postgres module's cap (design R5), declared tables first.</summary>
    internal const int TableCap = PostgresHealthTableSource.TableCap;

    /// <summary>The memo key of the one statement that lists the other tables.</summary>
    internal const string UndeclaredTablesKey = "tables.marten-undeclared";

    /// <inheritdoc />
    public async Task<IStudioTableSet> TablesAsync(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MartenTableSet declared = await MartenTables.SetAsync(context).ConfigureAwait(false);

        if (EveryStoresDeclarations(context) is not { } classifier)
        {
            return MartenDatabaseTables.DeclaredOnly(declared, MartenDatabaseTables.UnclassifiedCoverage);
        }

        MartenTableScope scope = MartenTableScope.For(declared, classifier, context.StudioOptions, context.StoreKey, TableCap);

        IReadOnlyList<HealthRelationalTableRow> rows = scope.ReadsCatalog
            ? await context
                .Shared(
                    UndeclaredTablesKey,
                    token => context.Sql.QueryAsync(
                        HealthTableQueries.UndeclaredTables(
                            scope.Names, scope.Everything, scope.Declared, scope.SkipDocumentTables, scope.Cap, own: scope.StoreSchemas),
                        HealthTableQueries.ReadRelationalTable,
                        token))
                .ConfigureAwait(false)
            : [];

        return MartenDatabaseTables.Build(declared, rows, scope, classifier, TableCap);
    }

    /// <summary>
    /// Every registered store's declarations, the swept one's among them - read afresh from their options, touching no
    /// connection (<see cref="IDatabaseDeclarationsSource.ReadUncached" />, as C06 reads them) - or <see langword="null" />
    /// when they cannot be: a store that will not build, a configuration that will not read, or a source that will not
    /// resolve in a scope with no circuit.
    /// </summary>
    internal static IDatabaseObjectClassifier? EveryStoresDeclarations(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            return context.Services.GetService(typeof(IDatabaseDeclarationsSource)) is IDatabaseDeclarationsSource source
                && source.ReadUncached(context.Source) is { Succeeded: true } declared
                    ? declared.Classifier
                    : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>
/// The Marten module's remedy wording (<see cref="IHealthTableRemedies" />): a <c>StoreOptions</c> line for a table the store's
/// configuration declares, worded exactly as the checks have always worded it, and nothing for a table no Marten line
/// changes - never DDL for a Marten table (D29), because the next <c>CreateOrUpdate</c> reconciles whatever the
/// configuration does not declare.
/// </summary>
/// <remarks>
/// <para>
/// <b>A table no Marten store declares</b> (issue #8, G1) - one <see cref="MartenHealthTableSource" /> found beside the
/// store - is nothing an apply reconciles, so it is given the Postgres module's migration SQL
/// (<see cref="PostgresHealthTableRemedies" />, composed rather than copied) where the design is the host's: the host's own
/// relational table in the store's schemas gets every statement. A library's table or somebody else's gets none that
/// changes its design - an index added or dropped, its fillfactor - because that design is not the host's; the
/// maintenance G1 still applies to it, an autovacuum setting or the rebuild of a broken index, is the statement with a
/// sentence that the library's design is left as it is. An undeclared <c>mt_</c> table gets nothing: no store declares it,
/// and a migration on a table named like Marten's is one a store may yet reconcile.
/// </para>
/// </remarks>
internal sealed class MartenHealthRemedyProvider : IHealthTableRemedies
{
    /// <summary>The Postgres module's migration wording, which a table no Marten store declares is given.</summary>
    private static PostgresHealthTableRemedies Migration => PostgresHealthTableRemedies.Instance;

    /// <summary>
    /// A remedy that changes an undeclared table's design: the migration statement for the host's own table, and nothing
    /// for a library's or somebody else's, whose design is theirs.
    /// </summary>
    private static HealthRemedy? Design(StudioTable table, Func<HealthRemedy?> migration) =>
        table.Ownership == StudioTableOwnership.Owned ? migration() : null;

    /// <summary>
    /// A remedy that keeps an undeclared table's design as it is - an autovacuum setting, an invalid index rebuilt - which
    /// G1 applies to a library's table too: the migration statement, and for a library's table a sentence that says the
    /// library's design is left alone.
    /// </summary>
    private static HealthRemedy? Upkeep(StudioTable table, HealthRemedy? migration)
    {
        if (migration is null || table.Ownership != StudioTableOwnership.Library || migration.Kind != HealthRemedyKind.Migration)
        {
            return migration;
        }

        string library = table.Library ?? "a library";
        string explanation = migration.Explanation ?? string.Empty;
        string suffix = " " + HealthRemedy.HandOverNote;

        if (explanation.EndsWith(suffix, StringComparison.Ordinal))
        {
            explanation = explanation[..^suffix.Length];
        }

        return HealthRemedy.ForMigration(
            migration.Code,
            "The table is " + library + "'s: its columns and indexes are that library's design, and this changes neither - only "
            + "how Postgres maintains them. " + explanation);
    }

    /// <summary>What T03's re-apply remedy says, for an invalid index on an ordinary table.</summary>
    internal const string ReapplyCode =
        "// Re-apply the configuration: Weasel reads an invalid index as drift, drops it and builds it again\n"
        + "// (and drops one nobody declares).\n"
        + "await store.Storage.Database.ApplyAllConfiguredChangesToDatabaseAsync();\n"
        + "// or, with app.RunJasperFxCommands(args): dotnet run -- db-patch (review it), then dotnet run -- db-apply";

    /// <summary>What the apply also does, said beside it - hard rule 14's wording half.</summary>
    internal const string ReapplyExplanation =
        "The apply is the whole configuration's, under AutoCreate.CreateOrUpdate, which is not additive: it also drops every "
        + "index on a Marten table that nothing declares, drops extra columns and alters changed ones - read db-patch's script "
        + "(or the Schema screen's preview) first. A unique index whose build failed on duplicate values fails again until the "
        + "duplicates are resolved. Building an index takes a lock that blocks writes to the table for as long as the build runs.";

    /// <summary>The one instance the sweep and the tests use: it holds nothing.</summary>
    public static MartenHealthRemedyProvider Instance { get; } = new();

    /// <summary>
    /// A <c>StoreOptions</c> line that sets one storage parameter of a document table (<c>fillfactor</c>,
    /// <c>autovacuum_*</c>), or <see langword="null" /> for any other table - the shape <see cref="AutovacuumSetting" /> is
    /// worded in.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="parameter">The storage parameter.</param>
    /// <param name="value">Its suggested value, as C# spells it in the line.</param>
    /// <param name="explanation">What it changes and what it costs.</param>
    internal static HealthRemedy? StorageParameter(StudioTable table, string parameter, string value, string explanation)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameter);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return table.TypeName is { } type
            ? new HealthRemedy(
                "opts.Schema.For<" + type + ">().StorageParameter(\"" + parameter + "\", " + value + ");",
                explanation)
            : null;
    }

    /// <inheritdoc />
    public HealthRemedy? IndexTheFilteredMember(StudioTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.IsDeclaredByStore)
        {
            return Design(table, () => Migration.IndexTheFilteredMember(table));
        }

        return table is { Kind: StudioTableKind.DocumentTable, TypeName: { } type }
            ? new HealthRemedy(
                "// The member the slow query filters, sorts or joins on:\n"
                + "opts.Schema.For<" + type + ">().Index(x => x.FilteredMember);\n"
                + "// or, where it is also sorted on or compared as a column:\n"
                + "opts.Schema.For<" + type + ">().Duplicate(x => x.FilteredMember);",
                "Query in Marten mode, on the " + table.Alias + " collection, judges a where clause: its index advice says "
                + "whether an index serves it and names the member. Every write maintains every index, so add the one the slow "
                + "query needs and no other.")
            : null;
    }

    /// <inheritdoc />
    public HealthRemedy? IndexTheUnnamedMember(StudioTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.IsDeclaredByStore)
        {
            return Design(table, () => Migration.IndexTheUnnamedMember(table));
        }

        return table is { TypeName: { } type, Alias: { } alias }
            ? new HealthRemedy(
                "// The member this statement filters on, which pg_stat_statements does not name -\n"
                + "// if no index on that member exists already:\n"
                + "opts.Schema.For<" + type + ">().Index(x => x.FilteredMember);\n"
                + "// or, where it is also sorted on or compared as a column:\n"
                + "opts.Schema.For<" + type + ">().Duplicate(x => x.FilteredMember);",
                "pg_stat_statements records this statement's constants as placeholders - the JSON member names Marten writes into "
                + "its SQL included - so neither the plan nor the advisor can say which member this filters on, nor whether an index "
                + "on it exists already: a generic plan cannot use one for a placeholder key. Query in Marten mode, on the " + alias
                + " collection, judges a where clause and names it; add the line only if it finds no index on that member.")
            : null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A re-apply, for every origin a Marten store gives an index on a table it declares: Weasel reads an invalid index as
    /// drift whether the configuration declares it or not, and drops one nobody declares. On a table no store declares no
    /// apply touches the index, so it is rebuilt by a migration statement.
    /// </remarks>
    public HealthRemedy? RebuildInvalidIndex(StudioTable table, HealthIndexRow index, IndexOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(index);

        if (!table.IsDeclaredByStore)
        {
            return Upkeep(table, Migration.RebuildInvalidIndex(table, index, origin));
        }

        return origin == IndexOrigin.Host ? null : new HealthRemedy(ReapplyCode, ReapplyExplanation);
    }

    /// <inheritdoc />
    public HealthRemedy? RemoveRedundantIndex(StudioTable table, HealthIndexRow index, IndexOrigin origin, HealthIndexRow coveredBy)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(coveredBy);

        // An index built on one partition is invisible to the store: no registration line removes it, whatever the table declares (#178).
        if (!table.IsDeclaredByStore || index.Partition is not null)
        {
            return Design(table, () => Migration.RemoveRedundantIndex(table, index, origin, coveredBy));
        }

        string name = index.Name;

        // Both names are printed into the lines a person pastes: one that could end a comment line or a C# string -
        // a line break, a quote, a control or format character - gets no line at all (MigrationSqlText.IsPrintableName).
        if (!MigrationSqlText.IsPrintableName(name) || !MigrationSqlText.IsPrintableName(coveredBy.Name))
        {
            return null;
        }

        return origin switch
        {
            IndexOrigin.Declared when table.TypeName is { } type => new HealthRemedy(
                "// opts.Schema.For<" + type + ">() declares " + name + ", which " + coveredBy.Name + " already covers:\n"
                + "// remove the .Index(...), .Duplicate(...) or .UniqueIndex(...) that declares it from the registration.",
                "The next apply then drops it. Removing a Duplicate(...) removes its column along with its index, so where a "
                + "query or a sort reads that column, keep it and remove the declaration of the other index instead."),
            IndexOrigin.Managed => new HealthRemedy(
                "// Remove " + name + " from the Weasel table's Indexes where the Marten-managed table is defined.",
                "The next apply then drops it, as it drops any index such a table does not declare."),
            IndexOrigin.Ignored when table.TypeName is { } type => new HealthRemedy(
                "// Stop ignoring it, and the next apply drops it:\n"
                + "// remove opts.Schema.For<" + type + ">().IgnoreIndex(\"" + name + "\") from the registration.",
                "AutoCreate.CreateOrUpdate drops every index on a Marten table that the configuration does not declare, once the "
                + "configuration no longer says to leave it alone."),
            _ => null,
        };
    }

    /// <inheritdoc />
    public HealthRemedy? RemoveUnusedIndex(StudioTable table, HealthIndexRow index, IndexOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(index);

        // An index built on one partition is invisible to the store: no registration line removes it, whatever the table declares (#178).
        if (!table.IsDeclaredByStore || index.Partition is not null)
        {
            return Design(table, () => Migration.RemoveUnusedIndex(table, index, origin));
        }

        if (!MigrationSqlText.IsPrintableName(index.Name))
        {
            return null;
        }

        return origin switch
        {
            IndexOrigin.Declared when table.TypeName is { } type => new HealthRemedy(
                "// opts.Schema.For<" + type + ">() declares " + index.Name + ", and nothing has scanned it:\n"
                + "// remove the .Index(...), .Duplicate(...) or GIN/full-text index that declares it from the registration.",
                "The next apply drops it. Removing a Duplicate(...) removes its column along with its index."),
            IndexOrigin.Managed => new HealthRemedy(
                "// Remove " + index.Name + " from the Weasel table's Indexes where the Marten-managed table is defined.",
                "The next apply then drops it."),
            IndexOrigin.Ignored when table.TypeName is { } type => new HealthRemedy(
                "// Stop ignoring it, and the next apply drops it:\n"
                + "// remove opts.Schema.For<" + type + ">().IgnoreIndex(\"" + index.Name + "\") from the registration.",
                "AutoCreate.CreateOrUpdate drops every index on a Marten table that the configuration does not declare."),
            _ => null,
        };
    }

    /// <inheritdoc />
    public HealthRemedy? LeaveRoomForHotUpdates(StudioTable table, int fillFactor)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.IsDeclaredByStore)
        {
            return Design(table, () => Migration.LeaveRoomForHotUpdates(table, fillFactor));
        }

        return table.TypeName is { } type
            ? new HealthRemedy(
                "opts.Schema.For<" + type + ">().FillFactor(" + fillFactor.ToString(CultureInfo.InvariantCulture) + ");",
                "Leaves a fifth of each page free for an update to stay on. It costs about a quarter more heap, and - in Marten's own "
                + "words - affects only pages written after the change: existing rows are not repacked until the table is rewritten.")
            : null;
    }

    /// <inheritdoc />
    public HealthRemedy? IndexAColumnInPlaceOfAnExpression(StudioTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.IsDeclaredByStore)
        {
            return Design(table, () => Migration.IndexAColumnInPlaceOfAnExpression(table));
        }

        return table.TypeName is { } type
            ? new HealthRemedy(
                "// A computed index reads data, which every upsert rewrites. A duplicated field is a column of its own,\n"
                + "// changed only when the member is, so its index lets the other updates stay HOT:\n"
                + "opts.Schema.For<" + type + ">().Duplicate(x => x.IndexedMember);  // in place of .Index(x => x.IndexedMember)",
                "Worth it only for a member that changes less often than the document does. A GIN index on the whole document "
                + "and IndexLastModified() block HOT by design; keep them only where a query needs them.")
            : null;
    }

    /// <inheritdoc />
    public HealthRemedy? ReenableAutovacuum(StudioTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.IsDeclaredByStore)
        {
            return Upkeep(table, Migration.ReenableAutovacuum(table));
        }

        return table.TypeName is { } type
            ? new HealthRemedy(
                "opts.Schema.For<" + type + ">().StorageParameter(\"autovacuum_enabled\", true);",
                "Autovacuum is switched off for this table (its autovacuum_enabled storage parameter is false). Declaring it true "
                + "lets Marten's next apply switch it back on; Marten manages only the storage parameters it declares.")
            : null;
    }

    /// <inheritdoc />
    public HealthRemedy? AutovacuumSetting(StudioTable table, string parameter, string value, string explanation)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameter);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (!table.IsDeclaredByStore)
        {
            return Upkeep(table, Migration.AutovacuumSetting(table, parameter, value, explanation));
        }

        return StorageParameter(
            table,
            parameter,
            value,
            explanation + " Marten manages only the storage parameters it declares.");
    }

    // ---- W5-V1 ---------------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    /// <remarks>
    /// Words for a table a store declares: Marten's <c>StorageParameter</c> does not manage <c>toast.*</c> parameters (its own
    /// documentation, <c>MartenRegistry.StorageParameter</c> at V9.54.1), so no line sets one - T24 says what a DBA's
    /// <c>ALTER TABLE ... RESET (toast.autovacuum_enabled)</c> does. A table no store declares gets the migration statement.
    /// </remarks>
    public HealthRemedy? ReenableToastAutovacuum(StudioTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return !table.IsDeclaredByStore ? Upkeep(table, Migration.ReenableToastAutovacuum(table)) : null;
    }

    // ---- W5-B1 ---------------------------------------------------------------------------------------------------------

    /// <summary>The prefix of Marten's DCB tag tables, <c>mt_event_tag_&lt;suffix&gt;</c> (<c>EventTagTable</c>, V9.39.0 to V9.54.1).</summary>
    internal const string TagTablePrefix = "mt_event_tag_";

    /// <summary>
    /// What T15 says of a DCB tag table instead of an index (marten#5694, first in v9.51.0 - read at V9.39.0, V9.50.3, v9.51.0
    /// and V9.54.1: <c>EventTagTable</c> declares <c>idx_mt_event_tag_&lt;suffix&gt;_seq_id</c> from 9.51.0, and nothing below).
    /// </summary>
    internal const string TagTableNote =
        "Marten creates this table, and its next apply drops any index its configuration does not declare (AutoCreate.CreateOrUpdate "
        + "is not additive), so none is offered here. marten#5694 declares one leading with seq_id, "
        + "idx_mt_event_tag_<suffix>_seq_id, from Marten 9.51.0: an apply builds it, so a tag table built below 9.51 has it "
        + "once the next apply has run.";

    /// <summary>What T15 says of any other table Marten creates itself - the event store's, a projection's, its bookkeeping.</summary>
    internal const string MartenTableNote =
        "Marten creates this table, and its next apply drops any index its configuration does not declare (AutoCreate.CreateOrUpdate "
        + "is not additive), so none is offered here: an index on it belongs in the table's own declaration, where one exists.";

    /// <inheritdoc />
    /// <remarks>
    /// A document table's key on a duplicated field is indexed by declaring the field with <c>Duplicate(...)</c>, which adds
    /// the column's index (<c>DocumentMapping.Duplicate</c> calls <c>AddIndex(duplicateField.ColumnName)</c> at V9.39.0, v9.51.0
    /// and V9.54.1) - the index <c>ForeignKey&lt;TReference&gt;(...)</c> adds beside its key, and the one
    /// <c>ForeignKey(expression, schema, table, column)</c> does not. Any other table Marten declares gets none: its next apply
    /// drops an index nobody declares (<see cref="ForeignKeyIndexNote" /> says so).
    /// </remarks>
    public HealthRemedy? IndexTheForeignKey(StudioTable table, IReadOnlyList<string> columns, bool partitioned)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);

        if (!table.IsDeclaredByStore)
        {
            return Design(table, () => Migration.IndexTheForeignKey(table, columns, partitioned));
        }

        // A conjoined table's key may end with tenant_id, which an index need not lead with (W5-B1 review F1).
        string[] members = [.. columns.Where(x => !table.TrailingKeyColumns.Contains(x, StringComparer.Ordinal))];
        bool tenantTrailing = members.Length < columns.Count;

        if (table is not { Kind: StudioTableKind.DocumentTable, TypeName: { } type } || members.Length != 1 || table.DocumentType is not { } documentType)
        {
            return null;
        }

        global::Marten.Linq.Members.DuplicatedField? field = MartenDuplicatedFields.Physical(documentType)
            .FirstOrDefault(x => string.Equals(x.ColumnName, members[0], StringComparison.Ordinal));

        if (field is null || field.Members.Length == 0 || field.Members.Any(static x => !MigrationSqlText.IsPrintableName(x.Name)))
        {
            return null;
        }

        string member = string.Join(".", field.Members.Select(static x => x.Name));

        // The key ForeignKey<TRef> made between two conjoined types (DocumentForeignKey: (member, tenant_id)): its own index is
        // the member alone unless its indexConfiguration says PerTenant (DocumentIndex.TenancyScope, V9.39.0 and V9.54.1),
        // which indexes (member, tenant_id) - the whole key.
        if (tenantTrailing
            && table.Mapping?.ForeignKeys.OfType<global::Marten.Schema.DocumentForeignKey>().FirstOrDefault(x => x.ColumnNames.SequenceEqual(columns, StringComparer.Ordinal)) is { } declared
            && DataStudio.Database.Services.Schema.SchemaTypeName.Of(declared.ReferenceDocumentType) is { } reference
            && MigrationSqlText.IsPrintableName(reference))
        {
            return new HealthRemedy(
                "// The key is (" + string.Join(", ", columns) + "): index the pair by giving the ForeignKey declaration a per-tenant index:\n"
                + "opts.Schema.For<" + type + ">().ForeignKey<" + reference + ">(x => x." + member
                + ", indexConfiguration: i => i.TenancyScope = TenancyScope.PerTenant);",
                "Replaces the ForeignKey<" + reference + ">(x => x." + member + ") line already there: TenancyScope.PerTenant indexes "
                + "(" + members[0] + ", tenant_id) under the same name, and the next apply rebuilds it - under a lock that blocks "
                + "writes to the table for as long as the build runs.");
        }

        // DuplicateField(..., notNull) sets NotNull on the field it adds or finds (DocumentMapping, V9.39.0:889-895 and
        // V9.54.1:935-941): a Duplicate(...) without notNull: true would declare the column nullable again (W5-B1 review F9).
        string notNull = field.NotNull ? ", notNull: true" : string.Empty;

        return new HealthRemedy(
            "// The foreign key reads the duplicated column " + members[0] + "; declaring the field indexes it:\n"
            + "opts.Schema.For<" + type + ">().Duplicate(x => x." + member + notNull + ");",
            "Duplicate(...) adds the column's index, as ForeignKey<TReference>(x => x." + member + ") does beside the key it adds, "
            + "and the next apply builds it - under a lock that blocks writes to the table for as long as the build runs."
            + (tenantTrailing ? " The key also carries tenant_id, which the index on " + members[0] + " leaves to a filter: one tenant's share of a value's rows." : string.Empty));
    }

    /// <inheritdoc />
    public string? ForeignKeyIndexNote(StudioTable table, IReadOnlyList<string> columns)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);

        if (!table.IsDeclaredByStore || table.Kind == StudioTableKind.DocumentTable)
        {
            return null;
        }

        return table.Kind == StudioTableKind.EventTable && table.Table.StartsWith(TagTablePrefix, StringComparison.OrdinalIgnoreCase)
            ? TagTableNote
            : MartenTableNote;
    }

    /// <inheritdoc />
    /// <remarks>
    /// None for a table the store declares: <c>REINDEX</c> is not a line of configuration, and the finding says what it does in
    /// words - it keeps the name and the definition, so the next apply sees no change.
    /// </remarks>
    public HealthRemedy? RebuildBloatedIndex(StudioTable table, HealthIndexRow index, IndexOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(index);

        // An index built on one partition is the host's own whatever the table declares: a rebuild is a migration line (#178).
        return !table.IsDeclaredByStore || index.Partition is not null ? Upkeep(table, Migration.RebuildBloatedIndex(table, index, origin)) : null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// None for a table the store declares: none qualifies - <c>mt_events.seq_id</c> and its sequence are <c>bigint</c>, and
    /// HiLo is T11's.
    /// </remarks>
    public HealthRemedy? WidenKey(StudioTable table, HealthIntegerKeyRow key)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(key);

        return !table.IsDeclaredByStore ? Design(table, () => Migration.WidenKey(table, key)) : null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A document table on a rolling range (<c>PartitionOn(..., x =&gt; x.ByRollingRange(...))</c>, a <c>RangePartitioning</c>
    /// whose <c>PartitionManager</c> is a <c>ManagedRangePartitions</c> - Weasel 9.33.0 and 9.46.0) is rolled forward by
    /// <c>Advanced.RollPartitionsForwardAsync(CancellationToken)</c>, present at V9.39.0, v9.51.0 and V9.54.1. One partitioned
    /// by <c>ByExternallyManagedRangePartitions()</c> sets <c>DocumentMapping.IgnorePartitions</c>, which Marten's
    /// <c>DocumentTable</c> passes on as Weasel's <c>IgnorePartitionsInMigration</c> (V9.39.0 and V9.54.1): an apply neither
    /// creates nor drops its partitions, so the next one is the same statement a table Marten does not declare is given. A
    /// static <c>ByRange()</c> is a configuration change, said in a comment; any other table Marten declares, nothing.
    /// </remarks>
    public HealthRemedy? ExtendRangePartitions(StudioTable table, RangePartitionNext next)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(next);

        if (!table.IsDeclaredByStore)
        {
            return Upkeep(table, Migration.ExtendRangePartitions(table, next));
        }

        if (table is not { Kind: StudioTableKind.DocumentTable, TypeName: { } type } || table.Mapping is not { Partitioning: Weasel.Postgresql.Tables.Partitioning.RangePartitioning range } mapping)
        {
            return null;
        }

        if (mapping.IgnorePartitions)
        {
            return MigrationSqlText.CreateRangePartition(table.Schema, table.Table, table.Table + "_" + next.Suffix, next.KeyType, next.From, next.To) is { } sql
                ? HealthRemedy.ForMigration(
                    sql,
                    "The table is partitioned with ByExternallyManagedRangePartitions(), so Marten's apply neither creates nor drops "
                    + "its partitions: the next period is the application's to create, as above or on its own schedule, named "
                    + "as the application names them. "
                    + (next.CatchUp is { } catchUp ? catchUp + " " : string.Empty)
                    + (next.HasDefault
                        ? "Creating it scans the DEFAULT partition under an ACCESS EXCLUSIVE lock for rows of the new range, and "
                          + "fails if there are any."
                        : "With no DEFAULT partition, an insert past the newest bound fails until it exists."))
                : null;
        }

        return range.PartitionManager is Weasel.Postgresql.Tables.Partitioning.ManagedRangePartitions
            ? new HealthRemedy(
                "// Marten creates the rolling window's next periods itself - at startup when the host applies changes on startup,\n"
                + "// and whenever this runs. Run it on a cadence shorter than one period:\n"
                + "await store.Advanced.RollPartitionsForwardAsync(CancellationToken.None);",
                "RollPartitionsForwardAsync creates the current window's partitions that do not exist yet, and the DEFAULT overflow "
                + "partition, and drops nothing. A managed rolling range always has a DEFAULT partition, so rows past the window "
                + "are never rejected - but they stay in the default, and the period they belong to cannot be created while they "
                + "are there. periodsAhead of 2 or more leaves room for a missed run.")
            : StaticRange(table, type, next);
    }

    /// <summary>
    /// A static <c>ByRange()</c>'s next range (X4): the <c>.AddRange(...)</c> line its declaration takes, with the bounds as the
    /// CLR values Weasel's <c>RangePartitioning.AddRange&lt;T&gt;</c> formats - present, with the <c>DEFAULT</c> partition it
    /// always writes, at Weasel 9.33.0 (Marten 9.39.0) and 9.47.0 (Marten 9.54.2).
    /// </summary>
    private static HealthRemedy StaticRange(StudioTable table, string type, RangePartitionNext next)
    {
        string explanation =
            "Marten creates exactly the ranges the configuration declares, so the next one is a line of configuration and an apply, "
            + "which creates " + table.Table + "_" + next.Suffix + ". A static ByRange() always has a DEFAULT partition, so rows past "
            + "the newest range are never rejected - but they stay in the DEFAULT, and creating the range they belong to scans it "
            + "under an ACCESS EXCLUSIVE lock and fails while they are there."
            + (next.PeriodsAfter > 0 ? " The newest bound passed more than a period ago: declare the next range and each period up to now." : string.Empty)
            + (RangePartitionsCheck.IsTimeKey(next.KeyType) ? " ByRollingRange(...) is the declaration Marten keeps ahead by itself." : string.Empty);

        return ClrBound(next.KeyType, next.From) is { } from && ClrBound(next.KeyType, next.To) is { } to
            ? new HealthRemedy(
                "// opts.Schema.For<" + type + ">() declares this table's ranges with ByRange() in its PartitionOn(...): declare the\n"
                + "// next one beside them, then apply the configuration.\n"
                + ".AddRange(\"" + next.Suffix + "\", " + from + ", " + to + ")",
                explanation)
            : new HealthRemedy(
                "// opts.Schema.For<" + type + ">() partitions this table by fixed ranges (ByRange()): add the next period's range\n"
                + "// to that declaration (.AddRange(...)) and apply the configuration - or move it to ByRollingRange(...), which\n"
                + "// Marten keeps ahead by itself.",
                explanation);
    }

    /// <summary>
    /// A range bound as the C# value <c>AddRange&lt;T&gt;</c> takes for <paramref name="keyType" />: <c>3000</c> (<c>3000L</c> for
    /// a <c>bigint</c>), <c>new DateTime(2026, 12, 1, 0, 0, 0)</c> for a <c>date</c> or <c>timestamp</c>, and
    /// <c>new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)</c> for a <c>timestamptz</c> - each the value
    /// <see cref="MigrationSqlText.RangeBoundLiteral" /> would write, and which Weasel compares with what Postgres echoes back by
    /// the instant - or <see langword="null" /> where that writes none.
    /// </summary>
    internal static string? ClrBound(string keyType, double value)
    {
        if (MigrationSqlText.RangeBoundLiteral(keyType, value) is null)
        {
            return null;
        }

        if (RangePartitionsCheck.IsIntegerKey(keyType))
        {
            return ((long) value).ToString(System.Globalization.CultureInfo.InvariantCulture) + (keyType == "bigint" ? "L" : string.Empty);
        }

        DateTime at = DateTimeOffset.FromUnixTimeMilliseconds((long) Math.Round(value * 1000d)).UtcDateTime;
        string parts = string.Join(", ", new[] { at.Year, at.Month, at.Day, at.Hour, at.Minute, at.Second }
            .Select(static x => x.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        return keyType == "timestamp with time zone"
            ? "new DateTimeOffset(" + parts + ", TimeSpan.Zero)"
            : "new DateTime(" + parts + ")";
    }
}

/// <summary>
/// The Marten module's <see cref="IHorizonContributor" />: whether the store runs async projections, whose high-water mark an open
/// writer pins (D01), and whether its HotCold leader holds its lock in a transaction (<c>Events.UseAdvisoryLockTransaction</c>)
/// - both from the store's configuration, read with no I/O.
/// </summary>
internal sealed class MartenHorizonContributor : IHorizonContributor
{
    /// <inheritdoc />
    public HorizonSourceFacts Describe(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return new HorizonSourceFacts(
            DaemonCheckConfiguration.AsyncShardsOf(context.Store).Count > 0,
            context.StoreOptions.Events.UseAdvisoryLockTransaction);
    }
}
