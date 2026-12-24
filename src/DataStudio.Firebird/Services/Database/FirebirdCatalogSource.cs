using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// The Firebird module's <see cref="IDatabaseCatalogSource" />: the <c>RDB$</c> tables in the browser's model. Each member is one read of its own, in one
/// read-only transaction (<see cref="FirebirdReader" />); nothing here writes, and no member but the one that reads a sequence's value names an object in a
/// statement.
/// </summary>
/// <remarks>
/// Firebird 3 to 5 have no schemas, so everything is in <see cref="FirebirdSettings.Schema" />, and a request for another schema answers nothing. Firebird keeps
/// no estimate of a table's rows and no size of one (<see cref="CatalogRelation.EstimatedRows" /> is null).
/// </remarks>
internal sealed class FirebirdCatalogSource(FirebirdReader reader, FirebirdReachSource reach) : IDatabaseCatalogSource
{
    private const string Schema = FirebirdSettings.Schema;

    /// <summary>The most rows of dependencies one object's "Uses" reads: a row each column, so far more than the objects the lists hold.</summary>
    private const int DependencyRows = 20_000;

    private static readonly IReadOnlyList<CatalogSchema> Schemas = [new(Schema, HasUsage: true, OwnedByExtension: false)];

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken) => Task.FromResult(Schemas);

    /// <inheritdoc />
    public Task<CatalogSnapshot> ReadAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        CatalogParts parts,
        string nameFilter,
        int cap,
        CancellationToken cancellationToken)
    {
        if (!HasSchema(schemas))
        {
            return Task.FromResult(CatalogSnapshot.Empty);
        }

        return reader.ReadAsync(
            database,
            async (session, token) =>
            {
                CatalogSnapshot snapshot = CatalogSnapshot.Empty;

                if (parts.HasFlag(CatalogParts.Relations))
                {
                    List<FirebirdRelationCatalogRow> rows = await FirebirdCatalogQueries.ReadRelationsAsync(session, nameFilter, null, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with { Relations = CatalogList.Capped<CatalogRelation>([.. rows.Select(static x => Relation(x, notice: null))], cap) };
                }

                if (parts.HasFlag(CatalogParts.Routines))
                {
                    snapshot = snapshot with { Routines = CatalogList.Capped(await RoutinesAsync(session, nameFilter, cap + 1, token).ConfigureAwait(false), cap) };
                }

                if (parts.HasFlag(CatalogParts.Triggers))
                {
                    List<FirebirdTriggerRow> rows = await FirebirdCatalogQueries
                        .ReadTriggersAsync(session, nameFilter, null, null, withSource: false, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with { Triggers = CatalogList.Capped<CatalogTrigger>([.. rows.Select(Trigger)], cap) };
                }

                if (parts.HasFlag(CatalogParts.Sequences))
                {
                    List<FirebirdSequenceRow> rows = await FirebirdCatalogQueries.ReadSequencesAsync(session, nameFilter, null, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with { Sequences = CatalogList.Capped<CatalogSequence>([.. rows.Select(Sequence)], cap) };
                }

                if (parts.HasFlag(CatalogParts.Types))
                {
                    string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, token).ConfigureAwait(false);
                    List<FirebirdDomainRow> rows = await FirebirdCatalogQueries.ReadDomainsAsync(session, nameFilter, null, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with { Types = CatalogList.Capped<CatalogType>([.. rows.Select(x => Domain(x, characterSet))], cap) };
                }

                // Foreign keys are what a list's rows are annotated with, whatever the list was filtered by, so they are not name-filtered.
                if (parts.HasFlag(CatalogParts.ForeignKeys))
                {
                    List<FirebirdForeignKeyRow> rows = await FirebirdCatalogQueries.ReadForeignKeysAsync(session, null, token).ConfigureAwait(false);
                    snapshot = snapshot with { ForeignKeys = CatalogList.Capped<CatalogForeignKey>([.. Keys(rows).Select(ForeignKey)], cap) };
                }

                if (parts.HasFlag(CatalogParts.Packages))
                {
                    List<FirebirdPackageCatalogRow> rows = await FirebirdCatalogQueries
                        .ReadPackagesAsync(session, nameFilter, null, withSource: false, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with
                    {
                        Packages = CatalogList.Capped<CatalogPackage>([.. rows.Select(static x => new CatalogPackage(Schema, x.Name, x.HasBody, x.Comment))], cap),
                    };
                }

                if (parts.HasFlag(CatalogParts.Exceptions))
                {
                    List<FirebirdExceptionRow> rows = await FirebirdCatalogQueries.ReadExceptionsAsync(session, nameFilter, null, cap + 1, token).ConfigureAwait(false);
                    snapshot = snapshot with
                    {
                        Exceptions = CatalogList.Capped<CatalogException>(
                            [.. rows.Select(static x => new CatalogException(Schema, x.Name, x.Number, x.Message, x.Comment))], cap),
                    };
                }

                return snapshot;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        IReadOnlyList<string> hiddenTables,
        CancellationToken cancellationToken) =>
        !HasSchema(schemas)
            ? Task.FromResult<IReadOnlyList<CatalogObjectCount>>([])
            : reader.ReadAsync<IReadOnlyList<CatalogObjectCount>>(
                database,
                async (session, token) =>
                [
                    .. (await FirebirdCatalogQueries.ReadCountsAsync(session, token).ConfigureAwait(false))
                        .Select(static x => new CatalogObjectCount(x.Kind, Schema, x.Count)),
                ],
                cancellationToken);

    /// <inheritdoc />
    public async Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken)
    {
        if (!Is(schema) || !FirebirdCatalogQueries.CanBeName(name))
        {
            return null;
        }

        // What reading a view or a computed column does: the reach check's map, which it caches, read before this read starts.
        FirebirdReachMap map = await reach.GetAsync(database, cancellationToken).ConfigureAwait(false);

        return await reader.ReadAsync(
            database,
            async (session, token) =>
            {
                List<FirebirdRelationCatalogRow> found = await FirebirdCatalogQueries.ReadRelationsAsync(session, null, name, 1, token).ConfigureAwait(false);

                if (found.Count == 0 || found[0].Name != name)
                {
                    return null;
                }

                FirebirdRelationCatalogRow row = found[0];
                string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, token).ConfigureAwait(false);
                List<FirebirdColumnRow> columns = await FirebirdCatalogQueries.ReadColumnsAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdConstraintRow> constraints = await FirebirdCatalogQueries.ReadConstraintsAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdIndexRow> indexes = await FirebirdCatalogQueries.ReadIndexesAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdSegmentRow> segments = await FirebirdCatalogQueries.ReadSegmentsAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdForeignKeyRow> keys = await FirebirdCatalogQueries.ReadForeignKeysAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdTriggerRow> triggers = await FirebirdCatalogQueries
                    .ReadTriggersAsync(session, null, null, name, withSource: false, int.MaxValue, token).ConfigureAwait(false);

                IReadOnlyDictionary<string, FirebirdReachVerdict> reaching = map.ReachingColumnsOf(name);

                return new CatalogRelationDetail(
                    Relation(row, row.IsView ? Notice(map.OfRelation(name)) : null),
                    // A view's column carries the field of the column it selects: that one is computed, and in the table alone.
                    [.. columns.Select(x => Column(row.IsView ? x with { ComputedSource = null } : x, characterSet, reaching.GetValueOrDefault(x.Name)))],
                    [.. constraints.Select(x => Constraint(x, segments))],
                    [.. indexes.Select(x => Index(x, name, constraints, segments))],
                    [.. triggers.Select(Trigger)],
                    new CatalogList<CatalogForeignKey>([.. Keys(keys).Select(ForeignKey)], false),
                    CatalogList<CatalogViewDependency>.Empty);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
                (await FirebirdCatalogQueries.ReadSequencesAsync(session, null, name, 1, token).ConfigureAwait(false)) is [var found]
                    ? Sequence(found) with { CanReadValue = await FirebirdCatalogQueries.CanReadSequenceAsync(session, name, token).ConfigureAwait(false) }
                    : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
                await FirebirdCatalogQueries.ReadSequenceValueAsync(session, name, token).ConfigureAwait(false) is { } value
                    ? new CatalogSequenceValue(CanReadValue: true, value)
                    : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
            {
                if ((await FirebirdCatalogQueries.ReadRelationsAsync(session, null, name, 1, token).ConfigureAwait(false)) is not [{ IsView: true } view])
                {
                    return null;
                }

                string? source = await FirebirdCatalogQueries.ReadViewSourceAsync(session, name, token).ConfigureAwait(false);
                List<FirebirdColumnRow> columns = await FirebirdCatalogQueries.ReadColumnsAsync(session, name, token).ConfigureAwait(false);

                return Composed(FirebirdDdl.View(view.Name, [.. columns.Select(static x => x.Name)], source, view.Comment));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadTableDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
            {
                if ((await FirebirdCatalogQueries.ReadRelationsAsync(session, null, name, 1, token).ConfigureAwait(false)) is not [{ IsView: false } table])
                {
                    return null;
                }

                FirebirdTableParts parts = new(
                    table,
                    await FirebirdCatalogQueries.ReadColumnsAsync(session, name, token).ConfigureAwait(false),
                    await FirebirdCatalogQueries.ReadConstraintsAsync(session, name, token).ConfigureAwait(false),
                    await FirebirdCatalogQueries.ReadIndexesAsync(session, name, token).ConfigureAwait(false),
                    await FirebirdCatalogQueries.ReadSegmentsAsync(session, name, token).ConfigureAwait(false),
                    await FirebirdCatalogQueries.ReadForeignKeysAsync(session, name, token).ConfigureAwait(false));

                string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, token).ConfigureAwait(false);

                return Composed(FirebirdDdl.Table(parts, session.ServerVersion.Major, characterSet));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        int cap,
        CancellationToken cancellationToken) =>
        !HasSchema(schemas)
            ? Task.FromResult(PhysicalForeignKeyRead.Empty)
            : reader.ReadAsync(
                database,
                async (session, token) =>
                {
                    List<FirebirdForeignKeyRow> rows = await FirebirdCatalogQueries.ReadForeignKeysAsync(session, null, token).ConfigureAwait(false);
                    Dictionary<string, List<string>> primaryKeys = await FirebirdCatalogQueries.ReadPrimaryKeysAsync(session, token).ConfigureAwait(false);

                    CatalogList<PhysicalForeignKey> keys = CatalogList.Capped<PhysicalForeignKey>(
                        [
                            .. Keys(rows).Select(key => new PhysicalForeignKey(
                                Schema,
                                key.Table,
                                key.Columns,
                                Schema,
                                key.LinkedTable,
                                key.LinkedColumns,
                                key.Name,
                                key.OnDelete,
                                key.OnUpdate,
                                Validated: true,
                                PrimaryKey: primaryKeys.GetValueOrDefault(key.Table),
                                LinkedPrimaryKey: primaryKeys.GetValueOrDefault(key.LinkedTable))),
                        ],
                        cap);

                    return new PhysicalForeignKeyRead(keys.Items, keys.Truncated);
                },
                cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadRoutineDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        string identityArguments,
        CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
            {
                List<FirebirdParameterRow> parameters = await FirebirdCatalogQueries.ReadParametersAsync(session, name, token).ConfigureAwait(false);
                string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, token).ConfigureAwait(false);

                // A procedure and a function may share a name: the arguments say which is asked for.
                if ((await FirebirdCatalogQueries.ReadProceduresAsync(session, null, name, withSource: true, 1, token).ConfigureAwait(false)) is [var procedure]
                    && Arguments(Of(parameters, function: false), characterSet) == identityArguments)
                {
                    return Composed(FirebirdDdl.Procedure(procedure, Of(parameters, function: false), characterSet));
                }

                return (await FirebirdCatalogQueries.ReadFunctionsAsync(session, null, name, withSource: true, 1, token).ConfigureAwait(false)) is [var function]
                    && Arguments(Of(parameters, function: true), characterSet) == identityArguments
                        ? Composed(FirebirdDdl.Function(function, Of(parameters, function: true), characterSet))
                        : null;
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadTriggerDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
                (await FirebirdCatalogQueries.ReadTriggersAsync(session, null, name, null, withSource: true, 1, token).ConfigureAwait(false)) is [var trigger]
                && (trigger.Table ?? string.Empty) == table
                    ? Composed(FirebirdDdl.Trigger(trigger))
                    : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadObjectDefinitionAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        CancellationToken cancellationToken) =>
        One(
            database,
            schema,
            name,
            async (session, token) =>
            {
                switch (kind)
                {
                    case DatabaseObjectKind.Package:
                        return (await FirebirdCatalogQueries.ReadPackagesAsync(session, null, name, withSource: true, 1, token).ConfigureAwait(false)) is [var package]
                            ? Composed(FirebirdDdl.Package(package))
                            : null;

                    case DatabaseObjectKind.Exception:
                        return (await FirebirdCatalogQueries.ReadExceptionsAsync(session, null, name, 1, token).ConfigureAwait(false)) is [var exception]
                            ? Composed(FirebirdDdl.Exception(exception))
                            : null;

                    case DatabaseObjectKind.Sequence:
                        return (await FirebirdCatalogQueries.ReadSequencesAsync(session, null, name, 1, token).ConfigureAwait(false)) is [var sequence]
                            ? Composed(FirebirdDdl.Sequence(sequence))
                            : null;

                    case DatabaseObjectKind.DomainType:
                        string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, token).ConfigureAwait(false);
                        return (await FirebirdCatalogQueries.ReadDomainsAsync(session, null, name, 1, token).ConfigureAwait(false)) is [var domain]
                            ? Composed(FirebirdDdl.Domain(domain, characterSet))
                            : null;

                    default:
                        return null;
                }
            },
            cancellationToken);

    /// <inheritdoc />
    /// <remarks>Answered for a table or a view, the objects that have a page; null for anything else.</remarks>
    public Task<CatalogUses?> ReadUsesAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        int cap,
        CancellationToken cancellationToken) =>
        !DatabaseObjectKinds.IsRelation(kind)
            ? Task.FromResult<CatalogUses?>(null)
            : One<CatalogUses>(
                database,
                schema,
                name,
                async (session, token) =>
                {
                    List<FirebirdDependencyRow> rows = await FirebirdCatalogQueries.ReadDependenciesAsync(session, name, DependencyRows, token).ConfigureAwait(false);
                    List<FirebirdForeignKeyRow> keys = await FirebirdCatalogQueries.ReadForeignKeysAsync(session, name, token).ConfigureAwait(false);
                    List<FirebirdColumnRow> columns = [];
                    List<FirebirdConstraintRow> constraints = [];
                    List<FirebirdSegmentRow> segments = [];

                    // A view has no index, and its columns carry the domains of the columns it selects, which is its use of the table and no use of the domain.
                    if (kind == DatabaseObjectKind.Table)
                    {
                        columns = await FirebirdCatalogQueries.ReadColumnsAsync(session, name, token).ConfigureAwait(false);
                        constraints = await FirebirdCatalogQueries.ReadConstraintsAsync(session, name, token).ConfigureAwait(false);
                        segments = await FirebirdCatalogQueries.ReadSegmentsAsync(session, name, token).ConfigureAwait(false);
                    }

                    CatalogUses uses = FirebirdUses.Map(name, rows, keys, columns, constraints, segments, cap);

                    return rows.Count < DependencyRows
                        ? uses
                        : new CatalogUses(uses.Uses with { Truncated = true }, uses.UsedBy with { Truncated = true });
                },
                cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------

    private static bool Is(string schema) => string.Equals(schema, Schema, StringComparison.Ordinal);

    private static bool HasSchema(IReadOnlyList<string> schemas) => schemas.Contains(Schema, StringComparer.Ordinal);

    /// <summary>The read of one object by name: nothing, and no connection, for another schema or a name nothing can have.</summary>
    private Task<T?> One<T>(
        IStudioDatabase database,
        string schema,
        string name,
        Func<FirebirdReadSession, CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken)
        where T : class =>
        !Is(schema) || !FirebirdCatalogQueries.CanBeName(name)
            ? Task.FromResult<T?>(null)
            : reader.ReadAsync(database, read, cancellationToken);

    private static CatalogDefinition Composed(string sql) => new(sql) { Composed = true };

    /// <summary>A relation as a list or a page shows it: an external or a temporary table is a table with a note.</summary>
    internal static CatalogRelation Relation(FirebirdRelationCatalogRow row, string? notice)
    {
        (ColumnTypeNote? note, string? refusal) = row switch
        {
            { ExternalFile: not null } => (new ColumnTypeNote(FirebirdWords.ExternalTableLabel, FirebirdWords.ExternalTableTitle), FirebirdWords.ExternalRowsRefused),
            // What the studio's own connection would read of one is always empty, which "no rows" would not say.
            { Type: 4 } => (new ColumnTypeNote(FirebirdWords.TemporaryTableLabel, FirebirdWords.TemporaryPreserveTitle), FirebirdWords.TemporaryRowsNotSeen("connection")),
            { Type: 5 } => (new ColumnTypeNote(FirebirdWords.TemporaryTableLabel, FirebirdWords.TemporaryDeleteTitle), FirebirdWords.TemporaryRowsNotSeen("transaction")),
            _ => (null, null),
        };

        return new CatalogRelation(
            Oid: null,
            Schema: Schema,
            Name: row.Name,
            Kind: row.IsView ? DatabaseObjectKind.View : DatabaseObjectKind.Table,
            EstimatedRows: null,
            SizeBytes: null,
            RowSecurity: false,
            Populated: true,
            Unlogged: false,
            Readable: true,
            PartitionCount: 0,
            ForeignServer: null,
            Comment: row.Comment,
            HasPrimaryKey: row.HasPrimaryKey,
            Storage: note is null && notice is null
                ? null
                : new RelationStorage(HasRowId: !row.IsView, Strict: false, VirtualModule: null, ShadowOf: null, Internal: false)
                {
                    Note = note,
                    Notice = notice,
                    RowsRefusal = refusal,
                });
    }

    private static string? Notice(FirebirdReachVerdict verdict) => verdict.Kind switch
    {
        FirebirdReachKind.Reaches => FirebirdWords.ViewReaches(verdict.Reason),
        FirebirdReachKind.CannotJudge => FirebirdWords.ViewCannotBeJudged(verdict.Reason),
        _ => null,
    };

    /// <summary>A column: its type in Firebird's words, the domain by its name where the user named it.</summary>
    internal static CatalogColumn Column(FirebirdColumnRow row, string? databaseCharacterSet, FirebirdReachVerdict? verdict)
    {
        bool domain = FirebirdTypes.IsUserDomain(row.Field);
        string type = domain ? row.Field : FirebirdTypes.Declared(row.Type, databaseCharacterSet);

        if ((domain ? row.OwnCollation : FirebirdTypes.Collation(row.Type)) is { } collation)
        {
            type += " COLLATE " + (FirebirdSqlText.Name(collation) ?? collation);
        }

        return new CatalogColumn(
            row.Name,
            row.Position + 1,
            type,
            row.NotNull,
            row.ComputedSource?.Trim() ?? DefaultValue(row.Default ?? row.DomainDefault),
            row.Identity switch
            {
                0 => DatabaseIdentityKind.Always,
                1 => DatabaseIdentityKind.ByDefault,
                _ => DatabaseIdentityKind.None,
            },
            row.ComputedSource is null ? CatalogGeneratedKind.None : CatalogGeneratedKind.Virtual,
            Sortable: row.Type.Type != 261 && row.Type.Dimensions.Count == 0,
            row.Comment)
        {
            TypeNote = verdict?.Kind switch
            {
                FirebirdReachKind.Reaches => new ColumnTypeNote(FirebirdWords.ColumnReachesLabel, FirebirdWords.ColumnReaches(verdict.Reason)),
                FirebirdReachKind.CannotJudge => new ColumnTypeNote(FirebirdWords.ColumnUnjudgedLabel, FirebirdWords.ColumnCannotBeJudged(verdict.Reason)),
                _ => null,
            },
        };
    }

    /// <summary>A default without its keyword, which the catalog keeps with it (<c>default 0</c>, <c>= 0</c>).</summary>
    internal static string? DefaultValue(string? source)
    {
        if (source is null)
        {
            return null;
        }

        string text = source.Trim();

        if (text.StartsWith('='))
        {
            return text[1..].Trim();
        }

        return text.StartsWith("default", StringComparison.OrdinalIgnoreCase) && text.Length > 7 && !char.IsLetterOrDigit(text[7]) && text[7] != '_'
            ? text[7..].Trim()
            : text;
    }

    private static CatalogConstraint Constraint(FirebirdConstraintRow row, IReadOnlyList<FirebirdSegmentRow> segments)
    {
        string columns = string.Join(", ", segments.Where(x => x.Index == row.Index).Select(static x => x.Column));

        return row.Type switch
        {
            "PRIMARY KEY" => new(row.Name, DatabaseConstraintKind.PrimaryKey, "PRIMARY KEY (" + columns + ")"),
            "UNIQUE" => new(row.Name, DatabaseConstraintKind.Unique, "UNIQUE (" + columns + ")"),
            _ => new(row.Name, DatabaseConstraintKind.Check, row.CheckSource?.Trim() ?? FirebirdWords.SourceRemoved),
        };
    }

    private static CatalogIndex Index(
        FirebirdIndexRow row,
        string table,
        IReadOnlyList<FirebirdConstraintRow> constraints,
        IReadOnlyList<FirebirdSegmentRow> segments)
    {
        FirebirdSegmentRow[] own = [.. segments.Where(x => x.Index == row.Name)];
        string[] names = [.. own.Select(static x => x.Column)];

        // The selectivity of an index over an empty table is kept as 0, which says nothing.
        ColumnTypeNote[] notes = row.Selectivity is > 0
            ?
            [
                new ColumnTypeNote(
                    FirebirdWords.SelectivityLabel(row.Selectivity.Value),
                    FirebirdWords.SelectivityTitle([.. own.Where(static x => x.Selectivity is > 0).Select(static x => KeyValuePair.Create(x.Column, x.Selectivity!.Value))])),
            ]
            : [];

        // A condition is text the module does not read, so a partial index is never said to leave out only NULLs (NotNullColumns stays null).
        return new CatalogIndex(
            row.Name,
            FirebirdDdl.IndexDefinition(row, table, names),
            IsPrimary: constraints.Any(x => x.Type == "PRIMARY KEY" && x.Index == row.Name),
            IsUnique: row.Unique,
            IsValid: !row.Inactive,
            HasPredicate: row.Condition is not null,
            HasExpressions: row.Expression is not null,
            KeyColumns: row.Expression is null ? [.. names] : [null])
        {
            Inactive = row.Inactive,
            Notes = notes,
        };
    }

    /// <summary>A trigger of a table, of the database or of DDL statements: the last two belong to no table.</summary>
    internal static CatalogTrigger Trigger(FirebirdTriggerRow row)
    {
        FirebirdTriggerType type = FirebirdTriggerType.Decode(row.Type);
        List<ColumnTypeNote> notes = [new(FirebirdWords.TriggerPositionLabel(row.Position), FirebirdWords.TriggerPositionTitle)];

        if (row.Inactive)
        {
            notes.Add(new ColumnTypeNote(FirebirdWords.InactiveLabel, FirebirdWords.InactiveTriggerTitle));
        }

        return new CatalogTrigger(
            Schema,
            row.Table ?? string.Empty,
            row.Name,
            type.Timing,
            type.Events,
            ForEachRow: row.Table is not null,
            row.Inactive ? DatabaseTriggerState.Disabled : DatabaseTriggerState.Enabled,
            FunctionSchema: string.Empty,
            FunctionName: string.Empty,
            IsConstraintTrigger: false)
        {
            Notes = notes,
        };
    }

    private static CatalogSequence Sequence(FirebirdSequenceRow row) =>
        new(
            Schema,
            row.Name,
            "BIGINT",
            row.InitialValue ?? 0,
            row.Increment ?? 1,
            long.MinValue,
            long.MaxValue,
            Cycles: false,
            CanReadValue: true,
            LastValue: null,
            OwnerSchema: null,
            OwnerTable: null,
            OwnerColumn: null,
            row.Comment);

    private static CatalogType Domain(FirebirdDomainRow row, string? databaseCharacterSet)
    {
        string type = FirebirdTypes.Declared(row.Type, databaseCharacterSet);

        if (FirebirdTypes.Collation(row.Type) is { } collation)
        {
            type += " COLLATE " + (FirebirdSqlText.Name(collation) ?? collation);
        }

        return new CatalogType(
            Schema,
            row.Name,
            DatabaseObjectKind.DomainType,
            type,
            row.NotNull,
            DefaultValue(row.Default),
            [],
            row.Check is { } check ? [check.Trim()] : [],
            [],
            RangeSubtype: null,
            row.UsedByColumns,
            row.Comment);
    }

    private static List<FirebirdParameterRow> Of(IReadOnlyList<FirebirdParameterRow> parameters, bool function) =>
        [.. parameters.Where(x => x.IsFunction == function)];

    /// <summary>The inputs a routine is told apart by: <c>ID INTEGER, TOTAL NUMERIC(10,2)</c>; a legacy external function's have no names.</summary>
    private static string Arguments(IReadOnlyList<FirebirdParameterRow> parameters, string? databaseCharacterSet) =>
        string.Join(", ", parameters.Where(static x => x.Kind == FirebirdParameterKind.Input).OrderBy(static x => x.Position).Select(x => Parameter(x, databaseCharacterSet)));

    private static string Parameter(FirebirdParameterRow parameter, string? databaseCharacterSet)
    {
        string type = FirebirdTypes.IsUserDomain(parameter.Field) ? parameter.Field : FirebirdTypes.Declared(parameter.Type, databaseCharacterSet);

        return parameter.Name.Length == 0 ? type : parameter.Name + " " + type;
    }

    /// <summary>The procedures and functions of no package, in name order, at most <paramref name="limit" />.</summary>
    private static async Task<List<CatalogRoutine>> RoutinesAsync(FirebirdReadSession session, string nameFilter, int limit, CancellationToken cancellationToken)
    {
        List<FirebirdRoutineCatalogRow> procedures = await FirebirdCatalogQueries
            .ReadProceduresAsync(session, nameFilter, null, withSource: false, limit, cancellationToken).ConfigureAwait(false);
        List<FirebirdRoutineCatalogRow> functions = await FirebirdCatalogQueries
            .ReadFunctionsAsync(session, nameFilter, null, withSource: false, limit, cancellationToken).ConfigureAwait(false);

        if (procedures.Count == 0 && functions.Count == 0)
        {
            return [];
        }

        ILookup<(bool, string), FirebirdParameterRow> parameters = (await FirebirdCatalogQueries.ReadParametersAsync(session, null, cancellationToken).ConfigureAwait(false))
            .ToLookup(static x => (x.IsFunction, x.Routine));
        string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, cancellationToken).ConfigureAwait(false);

        return
        [
            .. procedures.Concat(functions)
                .OrderBy(static x => x.Name, StringComparer.Ordinal)
                .ThenBy(static x => x.IsFunction)
                .Take(limit)
                .Select(x => Routine(x, [.. parameters[(x.IsFunction, x.Name)]], characterSet)),
        ];
    }

    internal static CatalogRoutine Routine(FirebirdRoutineCatalogRow row, IReadOnlyList<FirebirdParameterRow> parameters, string? databaseCharacterSet)
    {
        string? result;

        if (row.IsFunction)
        {
            result = parameters.FirstOrDefault(static x => x.Kind == FirebirdParameterKind.Return) is { } returned
                ? FirebirdDdl.Declaration(returned, databaseCharacterSet)
                : null;
        }
        else
        {
            string columns = string.Join(
                ", ",
                parameters.Where(static x => x.Kind == FirebirdParameterKind.Output).OrderBy(static x => x.Position).Select(x => Parameter(x, databaseCharacterSet)));

            // 1 is a procedure that is selected from, 2 one that is executed.
            result = (row.ProcedureType == 1 ? "selectable" : "executable") + (columns.Length > 0 ? " (" + columns + ")" : string.Empty);
        }

        return new CatalogRoutine(
            Schema,
            row.Name,
            Arguments(parameters, databaseCharacterSet),
            row.IsFunction ? DatabaseObjectKind.Function : DatabaseObjectKind.Procedure,
            result,
            row.Engine ?? (row.Module is { } module ? "UDF " + module : "PSQL"),
            row.Deterministic ? CatalogVolatility.Immutable : CatalogVolatility.Volatile,
            SecurityDefiner: row.SqlSecurityDefiner == true,
            Config: [],
            row.Comment)
        {
            // Only a function says whether it is deterministic; a procedure has nothing to say there.
            VolatilityWord = !row.IsFunction ? "—" : row.Deterministic ? FirebirdWords.Deterministic : FirebirdWords.NotDeterministic,
            DefinerNote = row.SqlSecurityDefiner == true ? FirebirdWords.RunsAsDefiner : null,

            // With no SQL SECURITY of its own the database's default decides, so neither word is true of it.
            SecurityUnstated = row.SqlSecurityDefiner is null,
        };
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Foreign keys

    private sealed record Key(
        string Name,
        string Table,
        IReadOnlyList<string> Columns,
        string LinkedTable,
        IReadOnlyList<string> LinkedColumns,
        string OnDelete,
        string OnUpdate);

    /// <summary>The keys of rows that come one a column, in table, key and column order.</summary>
    private static IEnumerable<Key> Keys(IReadOnlyList<FirebirdForeignKeyRow> rows) =>
        rows.GroupBy(static x => (x.Table, x.Name)).Select(static group =>
        {
            FirebirdForeignKeyRow first = group.First();

            return new Key(
                first.Name,
                first.Table,
                [.. group.Select(static x => x.Column)],
                first.LinkedTable,
                [.. group.Select(static x => x.LinkedColumn)],
                Action(first.DeleteRule),
                Action(first.UpdateRule));
        });

    /// <summary>A referential rule as the browser says it. <c>RESTRICT</c> is what Firebird keeps where none was written.</summary>
    internal static string Action(string rule) => rule switch
    {
        "CASCADE" => "cascade",
        "SET NULL" => "set null",
        "SET DEFAULT" => "set default",
        _ => "no action",
    };

    // An index backs every foreign key: Firebird makes it with the constraint.
    private static CatalogForeignKey ForeignKey(Key key) =>
        new(Schema, key.Table, key.Columns, Schema, key.LinkedTable, key.LinkedColumns, key.Name, Validated: true, key.OnDelete, key.OnUpdate) { Covered = true };
}
