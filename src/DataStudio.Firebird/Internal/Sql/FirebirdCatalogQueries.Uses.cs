namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// One row of <c>RDB$DEPENDENCIES</c>, with what says which object of the user's each side belongs to: a trigger's, an index's or a computed column's table.
/// </summary>
/// <param name="Dependent">What depends.</param>
/// <param name="DependentType">What it is, as Firebird numbers it; a partial index's condition is numbered as the index's expression is.</param>
/// <param name="DependedOn">What it depends on.</param>
/// <param name="DependedOnType">What that is.</param>
/// <param name="Column">The column of what is depended on, where the row is about one.</param>
/// <param name="Package">The package of the routine depended on, where it is packaged.</param>
/// <param name="Owner">The table or view a trigger, a computed column or an index that depends belongs to; null for a trigger of the database.</param>
/// <param name="OwnerIsView">Whether that owner is a view.</param>
/// <param name="OwnerColumn">The computed column, for a computed column that depends.</param>
/// <param name="TriggerSystemFlag">For a trigger: 0 for one the user wrote.</param>
/// <param name="CheckConstraint">For a trigger Firebird made for a check constraint: the constraint.</param>
/// <param name="TargetIsView">Whether a relation depended on is a view.</param>
/// <param name="TargetIsSystem">Whether a relation depended on is the database's own.</param>
/// <param name="TargetTable">The table of a computed column depended on.</param>
/// <param name="TargetColumn">The computed column depended on.</param>
internal sealed record FirebirdDependencyRow(
    string Dependent,
    int DependentType,
    string DependedOn,
    int DependedOnType,
    string? Column = null,
    string? Package = null,
    string? Owner = null,
    bool OwnerIsView = false,
    string? OwnerColumn = null,
    int TriggerSystemFlag = 0,
    string? CheckConstraint = null,
    bool TargetIsView = false,
    bool TargetIsSystem = false,
    string? TargetTable = null,
    string? TargetColumn = null);

internal static partial class FirebirdCatalogQueries
{
    /// <summary>
    /// The dependencies of one table or view, both ways, direct only: what it, its triggers, computed columns and indexes depend on, and what depends on it.
    /// </summary>
    public static Task<List<FirebirdDependencyRow>> ReadDependenciesAsync(FirebirdReadSession session, string relation, int limit, CancellationToken cancellationToken)
    {
        string name = NameParameter("@name");

        // Firebird's numbers for what depends: 1 a view, 2 a trigger, 3 a computed column's field, 6 an index's expression and, from 5.0, 37 its condition.
        // A column of a view carries the field of the column it selects, computed ones included: only a column with no view context owns its field.
        string own =
            "(d.rdb$dependent_type = 1 and d.rdb$dependent_name = " + name + ")"
            + " or (d.rdb$dependent_type = 2 and d.rdb$dependent_name in (select x.rdb$trigger_name from rdb$triggers x where x.rdb$relation_name = " + NameParameter("@triggers") + "))"
            + " or (d.rdb$dependent_type = 3 and d.rdb$dependent_name in (select x.rdb$field_source from rdb$relation_fields x where x.rdb$view_context is null and x.rdb$relation_name = " + NameParameter("@fields") + "))"
            + " or (d.rdb$dependent_type in (6, 37) and d.rdb$dependent_name in (select x.rdb$index_name from rdb$indices x where x.rdb$relation_name = " + NameParameter("@indexes") + "))";

        string sql =
            "select d.rdb$dependent_name, case d.rdb$dependent_type when 37 then 6 else d.rdb$dependent_type end, d.rdb$depended_on_name, d.rdb$depended_on_type, d.rdb$field_name, d.rdb$package_name, "
            + "coalesce(t.rdb$relation_name, c.rdb$relation_name, i.rdb$relation_name), case when o.rdb$view_blr is null then 0 else 1 end, c.rdb$field_name, "
            + "coalesce(t.rdb$system_flag, 0), "
            + "(select first 1 k.rdb$constraint_name from rdb$check_constraints k join rdb$relation_constraints n on n.rdb$constraint_name = k.rdb$constraint_name "
            + "where k.rdb$trigger_name = t.rdb$trigger_name and n.rdb$constraint_type = 'CHECK'), "
            + "case when r.rdb$view_blr is null then 0 else 1 end, coalesce(r.rdb$system_flag, 0), y.rdb$relation_name, y.rdb$field_name "
            + "from rdb$dependencies d "
            + "left join rdb$triggers t on d.rdb$dependent_type = 2 and t.rdb$trigger_name = d.rdb$dependent_name "
            + "left join rdb$relation_fields c on d.rdb$dependent_type = 3 and c.rdb$field_source = d.rdb$dependent_name and c.rdb$view_context is null "
            + "left join rdb$indices i on d.rdb$dependent_type in (6, 37) and i.rdb$index_name = d.rdb$dependent_name "
            + "left join rdb$relations o on o.rdb$relation_name = coalesce(t.rdb$relation_name, c.rdb$relation_name, i.rdb$relation_name) "
            + "left join rdb$relations r on d.rdb$depended_on_type in (0, 1) and r.rdb$relation_name = d.rdb$depended_on_name "
            + "left join rdb$relation_fields y on d.rdb$depended_on_type = 3 and y.rdb$field_source = d.rdb$depended_on_name and y.rdb$view_context is null "
            + "where " + own + " or (d.rdb$depended_on_type in (0, 1) and d.rdb$depended_on_name = " + NameParameter("@used") + ") "
            + "order by d.rdb$dependent_type, d.rdb$dependent_name, d.rdb$depended_on_name, d.rdb$field_name rows @limit";

        return session.CreateCommand(sql)
                .AddParameter("@name", relation)
                .AddParameter("@triggers", relation)
                .AddParameter("@fields", relation)
                .AddParameter("@indexes", relation)
                .AddParameter("@used", relation)
                .AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdDependencyRow(
                Name(r, 0),
                Number(r, 1) ?? -1,
                Name(r, 2),
                Number(r, 3) ?? -1,
                NameOrNull(r, 4),
                NameOrNull(r, 5),
                NameOrNull(r, 6),
                Flag(r, 7),
                NameOrNull(r, 8),
                Number(r, 9) ?? 0,
                NameOrNull(r, 10),
                Flag(r, 11),
                Flag(r, 12),
                NameOrNull(r, 13),
                NameOrNull(r, 14)),
            cancellationToken);
    }
}
