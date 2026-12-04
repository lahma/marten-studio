using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The database kit's SQL text for display (<see cref="IDatabaseSqlText" />) in Postgres's dialect: a thin pass-through to <see cref="SqlLiteralText" />,
/// which holds every character of it (AGENTS.md hard rule 4). No SQL is written here.
/// </summary>
internal sealed class PostgresSqlText : IDatabaseSqlText
{
    /// <summary>The one instance: it holds no state.</summary>
    public static PostgresSqlText Instance { get; } = new();

    /// <inheritdoc />
    public int ConsoleRowLimit => SqlLiteralText.ConsoleRowLimit;

    /// <inheritdoc />
    public string? SelectStatement(string schema, string name) => SqlLiteralText.SelectStatement(schema, name);

    /// <inheritdoc />
    public string? RowStatement(string schema, string name, IReadOnlyList<KeyValuePair<string, string?>> key) =>
        SqlLiteralText.RowStatement(schema, name, key);

    /// <inheritdoc />
    public string? WhereClause(IReadOnlyList<KeyValuePair<string, string?>> columns) => SqlLiteralText.WhereClause(columns);
}
