using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Query;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// What every module's row source is: the statements are the kit's builder (<see cref="RowSqlBuilder{TCell}" />), written through the module's dialect, so building one is the
/// same call in every module. What differs from engine to engine is what a module implements.
/// </summary>
/// <typeparam name="TCell">Where one cell's expressions are in the select list.</typeparam>
internal abstract class DatabaseRowSource<TCell> : IDatabaseRowSource
{
    private readonly RowSqlBuilder<TCell> builder;

    /// <summary>Creates the row source over the module's builder.</summary>
    /// <param name="builder">The kit's builder, with the module's dialect.</param>
    protected DatabaseRowSource(RowSqlBuilder<TCell> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        this.builder = builder;
    }

    /// <inheritdoc />
    public IRowStatement BuildList(TableRowListSpec spec) => builder.BuildList(spec);

    /// <inheritdoc />
    public IRowStatement BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps) =>
        builder.BuildRow(schema, name, columns, keyColumns, keyValues, locator, caps);

    /// <inheritdoc />
    public IRowStatement BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap) =>
        builder.BuildCell(schema, name, column, keyColumns, keyValues, locator, cap);

    /// <inheritdoc />
    public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) =>
        builder.BuildCount(schema, name, filter, cap);

    /// <inheritdoc />
    public IRowStatement BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null) =>
        builder.BuildKeyRead(schema, name, keyColumns, keyValues, wanted, locator);

    /// <inheritdoc />
    public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        builder.BuildExists(schema, name, columns, values);

    /// <inheritdoc />
    public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        builder.BuildInboundCount(schema, table, columns, values, DatabaseBrowserLimits.InboundCap);

    /// <inheritdoc />
    public virtual Task<RowReadGuard> GuardAsync(DatabaseRowGrant grant, CancellationToken cancellationToken) => Task.FromResult(new RowReadGuard(this));

    /// <inheritdoc />
    public abstract SqlCellKind KindOf(string? type);

    /// <inheritdoc />
    public abstract RowSizeJudgement JudgeSize(CatalogRelation relation);

    /// <inheritdoc />
    public abstract bool IsReadFailure(Exception exception);

    /// <inheritdoc />
    public abstract TableRowError Describe(Exception exception, CatalogRelation? relation);

    /// <inheritdoc />
    public abstract bool IsExpected(TableRowError error, Exception exception);

    /// <inheritdoc />
    public abstract string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText);

    /// <inheritdoc />
    public abstract Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken);
}
