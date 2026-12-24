using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What a table or view uses and what uses it, from its rows of <c>RDB$DEPENDENCIES</c>, its foreign keys and the domains of its columns (which the dependencies do not
/// record), in the browser's terms: a trigger, an index, a check constraint or a computed column is said as the object it belongs to, with which part of it holds the
/// dependency. The relation's own parts that name one of its columns are listed too, for the column cannot be dropped while they do.
/// </summary>
internal static class FirebirdUses
{
    // Firebird's numbers for the kinds of object a dependency names.
    private const int RelationType = 0;
    private const int ViewType = 1;
    private const int TriggerType = 2;
    private const int ComputedType = 3;
    private const int ValidationType = 4;
    private const int ProcedureType = 5;
    private const int IndexType = 6;
    private const int ExceptionType = 7;
    private const int DomainType = 9;
    private const int SequenceType = 14;
    private const int FunctionType = 15;
    private const int PackageHeaderType = 18;
    private const int PackageBodyType = 19;

    /// <summary>Maps the rows of <paramref name="relation" />, at most <paramref name="cap" /> of each way.</summary>
    /// <param name="relation">The table or view.</param>
    /// <param name="rows">Its dependencies, both ways.</param>
    /// <param name="keys">The foreign keys that touch it.</param>
    /// <param name="columns">Its columns.</param>
    /// <param name="constraints">Its primary key and unique constraints, by which their indexes are said.</param>
    /// <param name="segments">The columns of its indexes.</param>
    /// <param name="cap">The most of each list.</param>
    public static CatalogUses Map(
        string relation,
        IReadOnlyList<FirebirdDependencyRow> rows,
        IReadOnlyList<FirebirdForeignKeyRow> keys,
        IReadOnlyList<FirebirdColumnRow> columns,
        IReadOnlyList<FirebirdConstraintRow> constraints,
        IReadOnlyList<FirebirdSegmentRow> segments,
        int cap)
    {
        ArgumentException.ThrowIfNullOrEmpty(relation);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(constraints);
        ArgumentNullException.ThrowIfNull(segments);

        List<CatalogDependency> uses = [];
        List<CatalogDependency> usedBy = [];

        foreach (FirebirdDependencyRow row in rows)
        {
            bool own = BelongsTo(row, relation);
            bool onItself = row.DependedOnType is RelationType or ViewType && row.DependedOn == relation;

            if (own && !onItself && Used(row) is { } used && Holder(row, relation) is var through)
            {
                uses.Add(used with { Through = through });
            }

            // That a trigger is on its own table is not news. Which of the table's columns it names is.
            if (onItself && (!own || row.Column is not null) && User(row) is { } user)
            {
                usedBy.Add(user);
            }
        }

        foreach (IGrouping<(string Table, string Name), FirebirdForeignKeyRow> key in keys.GroupBy(static x => (x.Table, x.Name)))
        {
            foreach (FirebirdForeignKeyRow column in key)
            {
                // A key of the table to itself is something the table uses; it is not listed a second time as something that uses it.
                if (column.Table == relation)
                {
                    uses.Add(new CatalogDependency(
                        DatabaseObjectKind.Table, FirebirdSettings.Schema, column.LinkedTable, column.LinkedColumn, FirebirdWords.ThroughForeignKey(column.Name)));
                }

                if (column.LinkedTable == relation && column.Table != relation)
                {
                    usedBy.Add(new CatalogDependency(
                        DatabaseObjectKind.Table, FirebirdSettings.Schema, column.Table, column.LinkedColumn, FirebirdWords.ThroughForeignKey(column.Name)));
                }
            }
        }

        Dictionary<string, string> constraintOf = constraints
            .Where(static x => x.Index is not null)
            .Select(static x => (x.Index, Through: x.Type == "PRIMARY KEY" ? FirebirdWords.ThroughPrimaryKey(x.Name) : FirebirdWords.ThroughUnique(x.Name)))
            .Concat(keys.Where(x => x.Table == relation && x.Index is not null).Select(static x => (x.Index, Through: FirebirdWords.ThroughForeignKey(x.Name))))
            .DistinctBy(static x => x.Index)
            .ToDictionary(static x => x.Index!, static x => x.Through, StringComparer.Ordinal);

        // The dependencies hold an index's expression and not its columns.
        usedBy.AddRange(segments.Select(x => new CatalogDependency(
            DatabaseObjectKind.Table, FirebirdSettings.Schema, relation, x.Column, constraintOf.GetValueOrDefault(x.Index) ?? FirebirdWords.ThroughIndex(x.Index))));

        uses.AddRange(columns.Where(static x => FirebirdTypes.IsUserDomain(x.Field)).Select(static x => new CatalogDependency(
            DatabaseObjectKind.DomainType, FirebirdSettings.Schema, x.Field, null, FirebirdWords.ThroughColumn(x.Name))));

        return new CatalogUses(CatalogList.Capped(Ordered(uses, relation), cap), CatalogList.Capped(Ordered(usedBy, relation), cap));
    }

    /// <summary>Whether what depends is the relation itself or a part of it.</summary>
    private static bool BelongsTo(FirebirdDependencyRow row, string relation) => row.DependentType switch
    {
        ViewType => row.Dependent == relation,
        TriggerType or ComputedType or IndexType => row.Owner == relation,
        _ => false,
    };

    /// <summary>Which part of the relation holds a dependency; null for the relation itself (a view's query).</summary>
    private static string? Holder(FirebirdDependencyRow row, string relation) => row.DependentType switch
    {
        TriggerType => row.CheckConstraint is { } check ? FirebirdWords.ThroughCheck(check) : FirebirdWords.ThroughTrigger(row.Dependent),
        ComputedType => Column(row, relation),
        IndexType => FirebirdWords.ThroughIndex(row.Dependent),
        _ => null,
    };

    /// <summary>A column that is an expression: a table's is computed, and every column of a view is one of its query.</summary>
    private static string Column(FirebirdDependencyRow row, string unnamed) => row.OwnerIsView
        ? FirebirdWords.ThroughColumn(row.OwnerColumn ?? unnamed)
        : FirebirdWords.ThroughComputedColumn(row.OwnerColumn ?? unnamed);

    /// <summary>The object a dependency of the relation points at; null for one the browser has no place for (a collation, a system object).</summary>
    private static CatalogDependency? Used(FirebirdDependencyRow row)
    {
        // A trigger Firebird made for a foreign key's action is the key's own, and the keys are listed as keys.
        if (row.DependentType == TriggerType && row.TriggerSystemFlag != 0 && row.CheckConstraint is null)
        {
            return null;
        }

        return row.DependedOnType switch
        {
            RelationType or ViewType => row.TargetIsSystem || IsSystem(row.DependedOn)
                ? null
                : new(row.TargetIsView ? DatabaseObjectKind.View : DatabaseObjectKind.Table, FirebirdSettings.Schema, row.DependedOn, row.Column),
            ProcedureType => Routine(DatabaseObjectKind.Procedure, row),
            FunctionType => Routine(DatabaseObjectKind.Function, row),
            PackageHeaderType or PackageBodyType => Named(DatabaseObjectKind.Package, row.DependedOn),
            ExceptionType => Named(DatabaseObjectKind.Exception, row.DependedOn),
            SequenceType => Named(DatabaseObjectKind.Sequence, row.DependedOn),
            DomainType => Named(DatabaseObjectKind.DomainType, row.DependedOn),
            ComputedType when row.TargetTable is { } table =>
                new(DatabaseObjectKind.Table, FirebirdSettings.Schema, table, row.TargetColumn),
            _ => null,
        };
    }

    /// <summary>What depends on the relation, as the object a person knows it by; null for one the browser has no place for.</summary>
    private static CatalogDependency? User(FirebirdDependencyRow row)
    {
        DatabaseObjectKind owner = row.OwnerIsView ? DatabaseObjectKind.View : DatabaseObjectKind.Table;

        switch (row.DependentType)
        {
            case ViewType:
                return new(DatabaseObjectKind.View, FirebirdSettings.Schema, row.Dependent, row.Column);

            case TriggerType when row.TriggerSystemFlag != 0 && row.CheckConstraint is null:
                return null;

            case TriggerType when row.Owner is { } table:
                return new(
                    owner,
                    FirebirdSettings.Schema,
                    table,
                    row.Column,
                    row.CheckConstraint is { } check ? FirebirdWords.ThroughCheck(check) : FirebirdWords.ThroughTrigger(row.Dependent));

            // A trigger on the database or on DDL belongs to no table: it is listed as itself.
            case TriggerType:
                return new(DatabaseObjectKind.Trigger, FirebirdSettings.Schema, row.Dependent, row.Column, null, string.Empty);

            case ComputedType when row.Owner is { } table:
                return new(owner, FirebirdSettings.Schema, table, row.Column, Column(row, row.Dependent));

            case IndexType when row.Owner is { } table:
                return new(owner, FirebirdSettings.Schema, table, row.Column, FirebirdWords.ThroughIndex(row.Dependent));

            case ProcedureType:
                return new(DatabaseObjectKind.Procedure, FirebirdSettings.Schema, row.Dependent, row.Column);

            case FunctionType:
                return new(DatabaseObjectKind.Function, FirebirdSettings.Schema, row.Dependent, row.Column);

            case PackageHeaderType or PackageBodyType:
                return new(DatabaseObjectKind.Package, FirebirdSettings.Schema, row.Dependent, row.Column);

            case ValidationType when !IsSystem(row.Dependent):
                return new(DatabaseObjectKind.DomainType, FirebirdSettings.Schema, row.Dependent, row.Column);

            default:
                return null;
        }
    }

    /// <summary>A routine depended on: a packaged one is its package, with the routine as the part.</summary>
    private static CatalogDependency? Routine(DatabaseObjectKind kind, FirebirdDependencyRow row) =>
        row.Package is { } package
            ? IsSystem(package) ? null : new(DatabaseObjectKind.Package, FirebirdSettings.Schema, package, row.DependedOn)
            : Named(kind, row.DependedOn);

    private static CatalogDependency? Named(DatabaseObjectKind kind, string name) =>
        IsSystem(name) ? null : new(kind, FirebirdSettings.Schema, name, null);

    private static bool IsSystem(string name) =>
        name.StartsWith("RDB$", StringComparison.Ordinal) || name.StartsWith("MON$", StringComparison.Ordinal) || name.StartsWith("SEC$", StringComparison.Ordinal);

    /// <summary>
    /// Each once, by kind and name, the relation's own parts after every other object. Firebird records a row for the object as a whole beside those for its columns,
    /// which adds nothing where a column is named.
    /// </summary>
    private static List<CatalogDependency> Ordered(List<CatalogDependency> entries, string relation)
    {
        HashSet<(DatabaseObjectKind, string, string?)> withPart =
        [
            .. entries.Where(static x => x.Part is not null).Select(static x => (x.Kind, x.Name, x.Through)),
        ];

        return
        [
            .. entries
                .Where(x => x.Part is not null || !withPart.Contains((x.Kind, x.Name, x.Through)))
                .Distinct()
                .OrderBy(x => x.Kind is DatabaseObjectKind.Table or DatabaseObjectKind.View && x.Name == relation)
                .ThenBy(static x => x.Kind)
                .ThenBy(static x => x.Name, StringComparer.Ordinal)
                .ThenBy(static x => x.Through, StringComparer.Ordinal)
                .ThenBy(static x => x.Part, StringComparer.Ordinal),
        ];
    }
}
