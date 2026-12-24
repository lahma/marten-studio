using DataStudio.Database.Internal.Sql;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// The database kit's SQL text for display (<see cref="DatabaseSqlText" />) in Postgres's dialect. A name goes through <see cref="SqlIdentifier" />, and only after
/// <see cref="MigrationSqlText.IsPrintableName" /> said it may be printed as it is; a value is <see cref="SqlLiteralText.Literal" />'s. The studio never sends any of this text to the
/// database: the console that may run it runs it read-only, under its own gate (D13).
/// </summary>
internal sealed class PostgresSqlText : DatabaseSqlText
{
    /// <summary>The one instance: it holds no state.</summary>
    public static PostgresSqlText Instance { get; } = new();

    /// <inheritdoc />
    protected override string LimitClause => "limit " + RowLimitText;

    /// <inheritdoc />
    public override string? Relation(string schema, string name) =>
        MigrationSqlText.IsPrintableName(schema) && MigrationSqlText.IsPrintableName(name) ? SqlIdentifier.Qualify(schema, name) : null;

    /// <inheritdoc />
    public override string? Column(string name) => MigrationSqlText.IsPrintableName(name) ? SqlIdentifier.Quote(name) : null;

    /// <inheritdoc />
    public override string? Literal(string value) => SqlLiteralText.Literal(value);
}
