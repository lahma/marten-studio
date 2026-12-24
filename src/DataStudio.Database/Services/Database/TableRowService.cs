using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Services;
using DataStudio.Database.Services.Sources;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The database browser's row reads, over the module's <see cref="IDatabaseRowSource" />, behind
/// <see cref="DatabaseAccess.RequireRowAccessAsync" />.
/// </summary>
/// <remarks>
/// <para>
/// <b>The order of every method.</b> The row gate first - capability, the tenant-less scope with the
/// capability named, <c>BrowsableSchemas</c>, the catalog's judgement of the relation - and nothing is
/// built, opened or read until it has said yes; its refusals are audited there. Then the request is
/// checked against what the catalog said (the filter's columns, the sort column, the cursor, the key), and
/// a request that cannot be used is a value, not an exception. Only then is the engine's session opened
/// (<see cref="IDatabaseRowSource.BeginReadAsync" />), and every statement runs inside its read-only guard under the studio's
/// <c>QueryTimeout</c> option.
/// </para>
/// <para>
/// <b>Only the grant's names reach SQL.</b> The schema and name a page passes are compared by the gate and
/// never quoted; the builder is handed the catalog's spelling of the relation and of every column, and a
/// filter's column is resolved to the catalog's spelling before it is.
/// </para>
/// <para>
/// <b>The engine's answers are values.</b> A statement timeout, a privilege the role lacks, a filter
/// value that does not fit its column - each is a <see cref="TableRowError" /> with the engine's code and a
/// sentence, logged at Debug (event 9237). Anything else is an anomaly, logged through
/// <see cref="StudioLogThrottle" />.
/// </para>
/// <para>
/// <b>What the engine said is masked like everything else it prints.</b> Its message can name a withheld
/// schema, so it is masked through the gate the grant carries (<see cref="IDatabaseRowSource.RedactMessage" />) before a page
/// sees it, with the values the statement bound left as the visitor typed them.
/// </para>
/// </remarks>
internal sealed class TableRowService : ITableRowService
{
    /// <summary>What the audit ring calls a filter change on a relation's rows.</summary>
    internal const string FilterAction = "Filter database rows";

    /// <summary>What the audit ring calls opening one row.</summary>
    internal const string RowAction = "Open database row";

    /// <summary>What the audit ring calls reading a row's references (refusals only).</summary>
    internal const string ReferencesAction = "Read database row references";

    /// <summary>What the audit ring calls expanding one cell (refusals only).</summary>
    internal const string CellAction = "Read database cell";

    /// <summary>What the audit ring calls an exact count: its refusals, and a filtered count that ran.</summary>
    internal const string CountAction = "Count database rows";

    /// <summary>
    /// The longest one reference check may run: the lesser of this and
    /// the studio's <c>QueryTimeout</c> option.
    /// </summary>
    internal static readonly TimeSpan ReferenceStatementCap = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long all of one row's reference checks together may take before the rest are left unchecked: the
    /// lesser of this and the studio's <c>QueryTimeout</c> option.
    /// </summary>
    internal static readonly TimeSpan ReferenceBudgetCap = TimeSpan.FromSeconds(10);

    private const char Separator = '\u001f';

    private readonly DatabaseAccess access;
    private readonly DatabaseCatalog catalog;
    private readonly IDatabaseRowSource rowSource;
    private readonly IDatabaseEngine engine;
    private readonly StudioActionLog audit;
    private readonly IDatabaseSettings settings;
    private readonly ILogger<TableRowService> logger;
    private readonly StudioLogThrottle throttle;
    private readonly AuthenticationStateProvider authentication;

    /// <summary>
    /// What this circuit last recorded per store, database and relation: the filter, sort and paging a read
    /// was made with. A read with the same signature - a page turn, a refresh - is not a new opening.
    /// </summary>
    private readonly TableRowAuditLedger ledger = new();

    public TableRowService(
        DatabaseAccess access,
        DatabaseCatalog catalog,
        IDatabaseRowSource rowSource,
        IDatabaseEngine engine,
        StudioActionLog audit,
        IDatabaseSettings settings,
        ILogger<TableRowService> logger,
        StudioLogThrottle throttle,
        AuthenticationStateProvider authentication)
    {
        this.access = access;
        this.catalog = catalog;
        this.rowSource = rowSource;
        this.engine = engine;
        this.audit = audit;
        this.settings = settings;
        this.logger = logger;
        this.throttle = throttle;
        this.authentication = authentication;
    }

    // ---------------------------------------------------------------------------------------------------
    // Pages
    // ---------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<TableRowPage> ListRowsAsync(
        StudioScope scope,
        string schema,
        string name,
        TableRowRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        DatabaseRowAccessResult result = await RequireRowsAsync(scope, schema, name, DatabaseAccess.RowsAction, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return TableRowPage.Refused(result.Refusal, result.Reason ?? "Refused.");
        }

        DatabaseRowGrant grant = result.Grant;
        IDatabaseRowSource source = SourceOf(grant);
        CatalogRelation relation = grant.Relation.Relation;

        List<TableRowColumn> available = Columns(grant, Detail(grant).ForeignKeysOut);

        var page = new TableRowPage
        {
            Schema = relation.Schema,
            Name = relation.Name,
            Kind = relation.Kind,
            Ownership = grant.Ownership,
            RowKey = grant.RowKey,
            EstimatedRows = relation.EstimatedRows,
            RowSecurity = relation.RowSecurity,
            AvailableColumns = available,
        };

        RowFilterParse parse = RowFilterGrammar.Parse(request.Filter, grant.Columns, settings.Text);
        (string? sortColumn, string? sortProblem) = ResolveSort(grant, request.SortColumn);
        bool descending = request.Direction == SortDirection.Descending;

        List<TableRowColumn> shown = SelectColumns(available, grant, request.Columns);
        page = page with { Columns = shown };

        if (sortProblem is not null)
        {
            return page with
            {
                State = TableRowPageState.Invalid,
                Reason = sortProblem,
                Verdict = BuildVerdict(grant.Relation, grant.RowKey, parse, null, TableRowPagingMode.Key, settings.Text),
            };
        }

        if (parse.HasErrors)
        {
            return page with
            {
                State = TableRowPageState.Invalid,
                Reason = "The filter cannot be used as it is; the marked terms say why.",
                Verdict = BuildVerdict(grant.Relation, grant.RowKey, parse, sortColumn, TableRowPagingMode.Key, settings.Text),
            };
        }

        // Checked whatever paging was asked for: a keyset request against a view still pages by offset.
        if (request.Offset is < 0 or > DatabaseBrowserLimits.MaxOffset)
        {
            return page with
            {
                State = TableRowPageState.Invalid,
                Reason = "An offset of " + request.Offset.ToString("N0", CultureInfo.InvariantCulture) + " is outside the " +
                         DatabaseBrowserLimits.MaxOffset.ToString("N0", CultureInfo.InvariantCulture) +
                         " rows the studio will page to by offset. Filter the rows, or page by key.",
                Verdict = BuildVerdict(grant.Relation, grant.RowKey, parse, sortColumn, TableRowPagingMode.Offset, settings.Text),
            };
        }

        IDatabaseSettings value = settings;
        // As many rows as were asked for, up to the option (which startup holds to 5,000); the one row read past them only says there is a
        // next page. The page's memory is bounded by the read's own budget for its cells (TableRowCaps.List), not by a smaller page.
        int pageSize = Math.Clamp(request.PageSize <= 0 ? value.DefaultPageSize : request.PageSize, 1, Math.Max(1, value.MaxPageSize));

        IRowStatement? statement = null;

        try
        {
            await using IDatabaseRowSession session = await source.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false);

            // What the engine can walk by is learned from the connection the read is already on, after the gate, so asking costs nothing
            // and needs no statement.
            TableRowPlan plan = Plan(relation, grant.Columns, grant.RowKey, request.Paging, sortColumn, descending, session.WalkCapabilities, engine, settings.Text);

            if (!plan.Accepts(request.Cursor) || !IsEngineCursor(request.Cursor))
            {
                return page with
                {
                    State = TableRowPageState.Invalid,
                    Reason = "This page's cursor belongs to a different sort or order of this relation. Go back to the first page.",
                    Verdict = BuildVerdict(grant.Relation, grant.RowKey, parse, plan.SortColumn, plan.Mode, settings.Text, session.WalkCapabilities, descending),
                    Paging = plan.Describe(request.Offset),
                };
            }

            var spec = new TableRowListSpec
            {
                Schema = relation.Schema,
                Name = relation.Name,
                Columns = [.. shown.Select(static x => new TableRowColumnRead(x.Name, x.Type))],
                Paging = plan.Mode,
                KeyColumns = plan.KeyColumns,
                SelectLocator = plan.SelectLocator,
                TieBreakColumns = plan.TieBreakColumns,
                StoredOrder = plan.StoredOrder,
                SortColumn = plan.SortColumn,
                Descending = descending,
                Cursor = plan.Mode == TableRowPagingMode.Offset ? null : request.Cursor,
                Offset = plan.Mode == TableRowPagingMode.Offset ? request.Offset : 0,
                PageSize = pageSize,
                Filter = parse.Terms,
                Caps = TableRowCaps.List,
            };

            statement = source.BuildList(spec);
            IRowStatement read = statement;
            RowFilterVerdict verdict = BuildVerdict(
                grant.Relation, grant.RowKey, parse, plan.SortColumn, plan.Mode, settings.Text, session.WalkCapabilities, descending);

            page = page with
            {
                Sql = statement.Sql,
                ParameterNames = statement.ParameterNames,
                Paging = plan.Describe(spec.Offset),
                Verdict = verdict,
                LocatorOpensRows = plan.SelectLocator && engine.LocatorFor(relation)?.OpensRows == true,
            };

            // The withhold decision is made on the page's own call (REVIEW-2E F8): what the catalog already says decides it before any statement runs, and only an engine that
            // sizes a relation by a probe asks one, inside the same guarded call that then reads the page - one connection, one budget, one transaction.
            WithholdPlan withhold = request.RunAnyway ? default : PlanWithhold(grant, verdict, value.ExactCountThreshold);

            if (withhold.Reason is { } early)
            {
                return page with { State = TableRowPageState.Withheld, Reason = early };
            }

            (string? probed, List<TableRow> rows, List<string?> sortValues, bool shortened) = await session
                .InTransactionAsync<(string?, List<TableRow>, List<string?>, bool)>(
                    pageSize + 1,
                    null,
                    async (transaction, token) =>
                    {
                        if (withhold.NeedsProbe)
                        {
                            bool large = await transaction
                                .IsAboveThresholdAsync(grant.Relation.Relation.Schema, grant.Relation.Relation.Name, ProbeThreshold(value.ExactCountThreshold), token)
                                .ConfigureAwait(false);

                            if (ShouldWithhold(grant.Relation.Relation, verdict, value.ExactCountThreshold, settings.Text, large) is { } reason)
                            {
                                return (reason, [], [], false);
                            }
                        }

                        RowPageRead batch = await transaction.ReadRowsAsync(read, TableRowCaps.List, token).ConfigureAwait(false);
                        return (null, batch.Rows, batch.SortValues, batch.Shortened);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (probed is not null)
            {
                return page with { State = TableRowPageState.Withheld, Reason = probed };
            }

            bool hasMore = rows.Count > pageSize;

            if (hasMore)
            {
                // The row past the page was read only to know there is one. The cursor is the last row
                // kept - its key and its own sort value, never the extra row's, which would skip it.
                rows.RemoveRange(pageSize, rows.Count - pageSize);
                sortValues.RemoveRange(pageSize, sortValues.Count - pageSize);
            }

            page = page with
            {
                State = TableRowPageState.Loaded,
                Rows = rows,
                HasMore = hasMore,
                NextCursor = hasMore && plan.Mode != TableRowPagingMode.Offset ? plan.CursorAfter(rows[^1], sortValues[^1], descending) : null,
                NextOffset = hasMore && plan.Mode == TableRowPagingMode.Offset && spec.Offset + pageSize <= DatabaseBrowserLimits.MaxOffset
                    ? spec.Offset + pageSize
                    : null,
                Shortened = shortened,
            };

            // A locator that names no row has done its work in the cursor: no row carries it to a cell's read or a link. The page still says
            // of a relation with no key what that locator is, however it was walked.
            if (engine.LocatorFor(relation) is { NamesRows: false } unnaming)
            {
                page = page with
                {
                    Rows = plan.SelectLocator ? [.. page.Rows.Select(static x => x with { Locator = null })] : page.Rows,
                    UnnamingLocatorNote = grant.RowKey is null ? unnaming.Note : null,
                };
            }

            // Every read that returned rows, whatever position it started from: a cursor or an offset is
            // in the URL, so a pasted link is a first contact that never saw a first page.
            AuditRead(grant, request, parse, plan);

            return page;
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            return page with
            {
                State = TableRowPageState.Failed,
                Error = Fail(exception, grant, DatabaseAccess.RowsAction, statement),
            };
        }
    }

    /// <summary>
    /// The gate, then the engine's own guard for the relation it granted (<see cref="IDatabaseRowSource.GuardAsync" />): a relation the guard does not read is refused and
    /// recorded, the columns it leaves out are taken out of every statement, and the source it answers is the one the read builds and runs with.
    /// </summary>
    private async Task<DatabaseRowAccessResult> RequireRowsAsync(
        StudioScope scope,
        string schema,
        string name,
        string action,
        CancellationToken cancellationToken)
    {
        DatabaseRowAccessResult result = await access
            .RequireRowAccessAsync(scope, schema, name, action, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return result;
        }

        DatabaseRowGrant grant = result.Grant;
        RowReadGuard guard;

        try
        {
            guard = await rowSource.GuardAsync(grant, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            TableRowError error = Fail(exception, grant, action, null);
            audit.Record(action, Target(grant.Relation.Relation, grant.Gate.Text), StudioActionOutcome.Failed, error.Sentence, StudioCapability.BrowseDatabase, grant.Resolved.Scope);

            return DatabaseRowAccessResult.Refused(DatabaseRefusal.Unavailable, error.Sentence);
        }

        if (guard.Refusal is { } reason)
        {
            audit.Record(action, Target(grant.Relation.Relation, grant.Gate.Text), StudioActionOutcome.Refused, reason, StudioCapability.BrowseDatabase, grant.Resolved.Scope);

            return DatabaseRowAccessResult.Refused(DatabaseRefusal.NotReadable, reason);
        }

        DatabaseRowGrant guarded = LeaveOut(grant, guard.LeftOut);

        return result with { Grant = guarded with { Columns = NotSearched(guarded.Columns, guard.NotSearched), Source = guard.Source } };
    }

    /// <summary><paramref name="columns" /> with what a <c>~</c> search is refused on said of them.</summary>
    /// <param name="columns">The granted columns.</param>
    /// <param name="notSearched">The guard's refusals, by name.</param>
    internal static IReadOnlyList<DatabaseColumnInfo> NotSearched(
        IReadOnlyList<DatabaseColumnInfo> columns,
        IReadOnlyDictionary<string, string>? notSearched) =>
        notSearched is not { Count: > 0 }
            ? columns
            : [.. columns.Select(column => notSearched.TryGetValue(column.Name, out string? reason) ? column with { NotSearched = reason } : column)];

    /// <summary>
    /// <paramref name="grant" /> with <paramref name="leftOut" />'s columns made unreadable: neither quotable nor sortable, and a row key that needs one of them gone.
    /// </summary>
    private static DatabaseRowGrant LeaveOut(DatabaseRowGrant grant, IReadOnlyDictionary<string, string>? leftOut)
    {
        if (leftOut is not { Count: > 0 })
        {
            return grant;
        }

        return grant with
        {
            Columns = [.. grant.Columns.Select(column => leftOut.TryGetValue(column.Name, out string? reason)
                ? column with { Quotable = false, Sortable = false, LeftOut = reason }
                : column)],
            RowKey = grant.RowKey is { } key && key.Columns.Any(leftOut.ContainsKey) ? null : grant.RowKey,
        };
    }

    /// <summary>The source that builds and runs a granted relation's statements.</summary>
    private IDatabaseRowSource SourceOf(DatabaseRowGrant grant) => grant.Source ?? rowSource;

    /// <summary>Whether every value of <paramref name="cursor" /> is one the engine's row source writes: a cursor from another version, or typed by hand, names no position.</summary>
    private bool IsEngineCursor(TableRowCursor? cursor) =>
        cursor is null || (cursor.Key.All(engine.IsKeyValue) && (cursor.SortValue is null || engine.IsKeyValue(cursor.SortValue)));

    // ---------------------------------------------------------------------------------------------------
    // One row
    // ---------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<TableRowDetail> GetRowAsync(
        StudioScope scope,
        string schema,
        string name,
        IReadOnlyDictionary<string, string> key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(key);

        DatabaseRowAccessResult result = await RequireRowsAsync(scope, schema, name, RowAction, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return TableRowDetail.Refused(result.Refusal, result.Reason ?? "Refused.");
        }

        DatabaseRowGrant grant = result.Grant;
        IDatabaseRowSource source = SourceOf(grant);
        CatalogRelation relation = grant.Relation.Relation;

        bool opensByLocator = engine.LocatorFor(relation)?.OpensRows == true;

        if (KeyOf(grant.RowKey, engine.LocatorFor(relation), key, opensByLocator, engine.IsQuotable, engine.IsKeyValue) is not { } matched)
        {
            return TableRowDetail.Refused(DatabaseRefusal.NotApplicable, KeyProblem(grant, opensByLocator, engine));
        }

        List<TableRowColumn> described = Columns(grant, Detail(grant).ForeignKeysOut);
        List<TableRowColumn> columns = [.. described.Where(static x => x.Shown)];

        IRowStatement statement = source.BuildRow(
            relation.Schema,
            relation.Name,
            [.. columns.Select(static x => new TableRowColumnRead(x.Name, x.Type))],
            matched.Columns,
            matched.Values,
            matched.Locator,
            TableRowCaps.Detail);

        var shell = new TableRowDetail
        {
            LocatorNote = matched.Locator is null ? null : engine.LocatorFor(relation)?.Note,
            Schema = relation.Schema,
            Name = relation.Name,
            Ownership = grant.Ownership,
            RowKey = grant.RowKey,
            Columns = columns,
            LeftOut = [.. described.Where(static x => x.LeftOut is not null)],
            RowSecurity = relation.RowSecurity,
            Sql = statement.Sql,
            ParameterNames = statement.ParameterNames,
        };

        try
        {
            await using IDatabaseRowSession session = await source.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false);

            RowPageRead read = await session
                .InTransactionAsync(2, null, (transaction, token) => transaction.ReadRowsAsync(statement, TableRowCaps.Detail, token), cancellationToken)
                .ConfigureAwait(false);

            List<TableRow> rows = read.Rows;
            bool shortened = read.Shortened;

            string target = Target(relation, settings.Text);
            audit.Record(RowAction, target, StudioActionOutcome.Succeeded, rows.Count == 0 ? "No row with that key." : "Row opened.",
                StudioCapability.BrowseDatabase, grant.Resolved.Scope);
            LogKey(grant, RowAction, matched);

            return rows.Count == 0
                ? shell with { Found = false, Reason = "There is no row with that key - it may have been deleted or changed." }
                : shell with { Found = true, Key = rows[0].Key, Cells = rows[0].Cells, Shortened = shortened };
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            return shell with { Error = Fail(exception, grant, RowAction, statement) };
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // One cell
    // ---------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<TableCellValue> GetCellAsync(
        StudioScope scope,
        string schema,
        string name,
        IReadOnlyDictionary<string, string> key,
        string column,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(key);

        DatabaseRowAccessResult result = await RequireRowsAsync(scope, schema, name, CellAction, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return TableCellValue.Refused(result.Refusal, result.Reason ?? "Refused.");
        }

        DatabaseRowGrant grant = result.Grant;
        IDatabaseRowSource source = SourceOf(grant);
        CatalogRelation relation = grant.Relation.Relation;

        if (KeyOf(grant.RowKey, engine.LocatorFor(relation), key, allowLocator: true, engine.IsQuotable, engine.IsKeyValue) is not { } matched)
        {
            return TableCellValue.Refused(DatabaseRefusal.NotApplicable, KeyProblem(grant, allowLocator: true, engine));
        }

        DatabaseColumnInfo? info = ResolveColumn(grant.Columns, column);

        if (info is null || !info.Quotable)
        {
            return TableCellValue.Refused(
                DatabaseRefusal.NotFound,
                info is null
                    ? "There is no column '" + column + "' in " + Target(relation, settings.Text) + "."
                    : info.LeftOut ?? "'" + info.Name + "' cannot be put into SQL safely, so it is never read.");
        }

        TableRowColumn described = Columns(grant, []).First(x => string.Equals(x.Name, info.Name, StringComparison.Ordinal));

        // Bytes, as the option says: the server sends one character past the cap and the reader cuts that
        // to the cap in UTF-8 bytes, on a character boundary. The builder binds one past the cap, so the
        // cap leaves room for it.
        int cap = Math.Clamp(settings.MaxInlineValueBytes, 1, int.MaxValue - 1);

        IRowStatement statement = source.BuildCell(
            relation.Schema,
            relation.Name,
            new TableRowColumnRead(info.Name, info.Type),
            matched.Columns,
            matched.Values,
            matched.Locator,
            cap);

        var shell = new TableCellValue
        {
            Column = described,
            Cap = cap,
            Sql = statement.Sql,
            ParameterNames = statement.ParameterNames,
        };

        try
        {
            await using IDatabaseRowSession session = await source.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false);

            TableCellValue value = await session
                .InTransactionAsync(
                    500,
                    null,
                    (transaction, token) => transaction.ReadCellAsync(statement, shell, cap, token),
                    cancellationToken)
                .ConfigureAwait(false);

            LogKey(grant, CellAction, matched);

            return value;
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            return shell with { Error = Fail(exception, grant, CellAction, statement) };
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Counts
    // ---------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<TableRowCount> CountExactAsync(
        StudioScope scope,
        string schema,
        string name,
        string? filter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        DatabaseRowAccessResult result = await RequireRowsAsync(scope, schema, name, CountAction, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return TableRowCount.Refused(result.Refusal, result.Reason ?? "Refused.");
        }

        DatabaseRowGrant grant = result.Grant;
        IDatabaseRowSource source = SourceOf(grant);
        CatalogRelation relation = grant.Relation.Relation;

        if (relation.Kind == DatabaseObjectKind.View)
        {
            return TableRowCount.Refused(
                DatabaseRefusal.NotApplicable,
                "A view has no rows of its own to count: counting it runs its whole query, so the studio does not offer it.");
        }

        RowFilterParse parse = RowFilterGrammar.Parse(filter, grant.Columns, settings.Text);
        RowFilterVerdict verdict = BuildVerdict(grant.Relation, grant.RowKey, parse, null, TableRowPagingMode.Key, settings.Text);

        if (parse.HasErrors)
        {
            return new TableRowCount
            {
                Reason = "The filter cannot be used as it is; the marked terms say why.",
                Verdict = verdict,
            };
        }

        IDatabaseSettings value = settings;
        long threshold = Math.Max(value.ExactCountThreshold, 0);

        // One past the threshold, so "more than" is a fact - and a threshold at long.MaxValue is its own cap.
        long cap = threshold == long.MaxValue ? threshold : threshold + 1;

        IRowStatement statement = source.BuildCount(relation.Schema, relation.Name, parse.Terms, cap);

        var shell = new TableRowCount
        {
            Verdict = verdict,
            Sql = statement.Sql,
            ParameterNames = statement.ParameterNames,
            Cap = parse.Terms.Count > 0 ? cap : null,
        };

        try
        {
            await using IDatabaseRowSession session = await source.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false);

            TableRowCount answer = await session
                .InTransactionAsync(
                    500,
                    null,
                    async (transaction, token) =>
                    {
                        if (parse.Terms.Count == 0)
                        {
                            // The documents list's "=" rule, word for word: an estimate above the threshold
                            // declines without touching the table, and a table with no estimate is settled
                            // by the bounded probe - never by the count it stands in front of.
                            DocumentCount estimate = relation.EstimatedRows is { } rows
                                ? DocumentCount.Estimate(rows)
                                : DocumentCount.Unknown;

                            if (!await DatabaseCountPolicy
                                    .MayCountExactlyAsync(
                                        estimate,
                                        threshold,
                                        () => transaction.IsAboveThresholdAsync(relation.Schema, relation.Name, threshold, token))
                                    .ConfigureAwait(false))
                            {
                                return shell with
                                {
                                    Count = DocumentCount.RefusedAbove(estimate, threshold, value.OptionName("ExactCountThreshold")),
                                };
                            }
                        }

                        long counted = await transaction.ScalarAsync<long>(statement, token).ConfigureAwait(false);

                        return parse.Terms.Count > 0 && counted >= cap
                            ? shell with { Count = DocumentCount.Exact(threshold), Bounded = true }
                            : shell with { Count = DocumentCount.Exact(counted) };
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // A filtered count answers "how many rows match this", which is a question about the rows: it is
            // audited like a read with that filter. An unfiltered one is the relation's size.
            if (parse.Terms.Count > 0)
            {
                AuditCount(grant, filter, parse);
            }

            return answer;
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            return shell with { Error = Fail(exception, grant, CountAction, statement) };
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // References
    // ---------------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<TableRowReferences> GetReferencesAsync(
        StudioScope scope,
        string schema,
        string name,
        IReadOnlyDictionary<string, string> key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(key);

        DatabaseRowAccessResult result = await RequireRowsAsync(scope, schema, name, ReferencesAction, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Allowed)
        {
            return TableRowReferences.Refused(result.Refusal, result.Reason ?? "Refused.");
        }

        DatabaseRowGrant grant = result.Grant;
        IDatabaseRowSource source = SourceOf(grant);
        CatalogRelation relation = grant.Relation.Relation;

        bool opensByLocator = engine.LocatorFor(relation)?.OpensRows == true;

        if (KeyOf(grant.RowKey, engine.LocatorFor(relation), key, opensByLocator, engine.IsQuotable, engine.IsKeyValue) is not { } matched)
        {
            return TableRowReferences.Refused(DatabaseRefusal.NotApplicable, KeyProblem(grant, opensByLocator, engine));
        }

        // The gate the grant was decided by: the far ends of the keys are judged by the same answer, and read
        // no second time.
        DatabaseGate gate = grant.Gate;
        DatabaseObjectDetail detail = DatabaseObjectAssembler.Detail(gate, grant.Relation);

        // Every far end is judged before a connection is opened for this row: the catalog lookups are cached
        // reads of their own, and a far end the gate refuses is never named in a statement below.
        List<OutboundCheck> outbound = [];
        foreach (DatabaseForeignKeyInfo foreignKey in detail.ForeignKeysOut)
        {
            outbound.Add(await JudgeOutboundAsync(grant, gate, foreignKey, cancellationToken).ConfigureAwait(false));
        }

        List<InboundCheck> inbound = [];
        foreach (DatabaseForeignKeyInfo foreignKey in detail.ForeignKeysIn)
        {
            inbound.Add(await JudgeInboundAsync(grant, gate, foreignKey, cancellationToken).ConfigureAwait(false));
        }

        List<string> wanted = [];
        foreach (string column in outbound.SelectMany(static x => x.Key.Columns).Concat(inbound.SelectMany(static x => x.Key.LinkedColumns)))
        {
            if (!wanted.Contains(column, StringComparer.Ordinal) && engine.IsQuotable(column) && ResolveColumn(grant.Columns, column)?.LeftOut is null)
            {
                wanted.Add(column);
            }
        }

        IRowStatement keyRead = source.BuildKeyRead(relation.Schema, relation.Name, matched.Columns, matched.Values, wanted, matched.Locator);
        List<string> statements = [keyRead.Sql];

        try
        {
            await using IDatabaseRowSession session = await source.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false);

            // One row's references are 1 + N statements, run one after another: each is held to a short
            // statement timeout of its own, and all of them to one budget, past which the rest are left
            // unchecked rather than queued - a row with forty inbound keys is not forty QueryTimeouts.
            var budget = new ReferenceBudget(
                ReferenceStatementTimeout(settings.QueryTimeout),
                ReferenceBudgetFor(settings.QueryTimeout),
                settings.Text.OptionName("QueryTimeout"),
                settings.Text);

            TableRowReferences references = await session
                .InTransactionAsync(
                    500,
                    budget.PerStatement,
                    (transaction, token) => ReadReferencesAsync(transaction, grant, keyRead, wanted, outbound, inbound, statements, budget, token),
                    cancellationToken)
                .ConfigureAwait(false);

            LogKey(grant, ReferencesAction, matched);

            return references;
        }
        catch (Exception exception) when (rowSource.IsReadFailure(exception))
        {
            // A module's guard may give up on a read that is still running, so the answer takes a copy and not the list that read writes to.
            lock (statements)
            {
                return new TableRowReferences { Error = Fail(exception, grant, ReferencesAction, keyRead), Statements = [.. statements] };
            }
        }
    }

    private static void Say(List<string> statements, string sql)
    {
        lock (statements)
        {
            statements.Add(sql);
        }
    }

    internal async Task<TableRowReferences> ReadReferencesAsync(
        IDatabaseRowTransaction transaction,
        DatabaseRowGrant grant,
        IRowStatement keyRead,
        List<string> wanted,
        List<OutboundCheck> outbound,
        List<InboundCheck> inbound,
        List<string> statements,
        ReferenceBudget budget,
        CancellationToken cancellationToken)
    {
        budget.Start();

        IReadOnlyDictionary<string, string?>? values = await transaction.ReadKeyAsync(keyRead, wanted, cancellationToken).ConfigureAwait(false);

        if (values is null)
        {
            return new TableRowReferences { Found = false, Reason = "There is no row with that key.", Statements = statements };
        }

        List<RowOutboundReference> resolvedOut = [];

        // A column that could not be quoted was never read, and a value that was never read is not a NULL:
        // such a key keeps the verdict its judgement gave it.
        foreach (OutboundCheck check in outbound)
        {
            IReadOnlyList<string?> own = [.. check.Key.Columns.Select(column => values.GetValueOrDefault(column))];
            bool read = check.Key.Columns.All(values.ContainsKey);
            resolvedOut.Add(await ResolveOutboundAsync(SourceOf(grant), transaction, grant.Gate, check, own, read, statements, budget, cancellationToken).ConfigureAwait(false));
        }

        List<RowInboundReference> resolvedIn = [];

        foreach (InboundCheck check in inbound)
        {
            IReadOnlyList<string?> own = [.. check.Key.LinkedColumns.Select(column => values.GetValueOrDefault(column))];
            bool read = check.Key.LinkedColumns.All(values.ContainsKey);
            resolvedIn.Add(await ResolveInboundAsync(SourceOf(grant), transaction, grant.Gate, check, own, read, statements, budget, cancellationToken).ConfigureAwait(false));
        }

        return new TableRowReferences
        {
            Found = true,
            Outbound = resolvedOut,
            Inbound = resolvedIn,
            Statements = statements,
        };
    }

    /// <summary>What a reference check says of a key whose referenced columns the database cannot name: the far end is a key it does not have, or one of another width.</summary>
    internal const string UnresolvedKeyReason = "Its far end names no key this database can resolve (the table it references has no matching key), so it cannot be followed.";

    /// <summary>What an outbound key's own facts decide before any catalog is read, or <see langword="null" /> when the far end has to be looked at.</summary>
    /// <param name="key">The key.</param>
    internal OutboundCheck? JudgeOutboundBeforeTheCatalog(DatabaseForeignKeyInfo key)
    {
        if (!key.LinkedVisible || key.LinkedSchema is null || key.LinkedTable is null)
        {
            return new OutboundCheck(key, RowReferenceState.NotVisible, null, null,
                "It points into a schema the studio does not show you.");
        }

        if (key.OtherEndOwnership is { Owner: DatabaseObjectOwner.StoreDocument } document)
        {
            return new OutboundCheck(key, RowReferenceState.StoreDocument, null, document,
                settings.Text.OutboundStoreDocumentReason);
        }

        if (!key.Columns.All(engine.IsQuotable) || !key.LinkedColumns.All(engine.IsQuotable))
        {
            return new OutboundCheck(key, RowReferenceState.NotChecked, null, null, "Its column names cannot be put into SQL safely.");
        }

        // A key whose referenced columns are not as many as its own - the far end has no matching key - is a statement that cannot be written: it says so and the row's other
        // references still show.
        return key.Columns.Count != key.LinkedColumns.Count
            ? new OutboundCheck(key, RowReferenceState.NotChecked, null, null, UnresolvedKeyReason)
            : null;
    }

    private async Task<OutboundCheck> JudgeOutboundAsync(
        DatabaseRowGrant grant,
        DatabaseGate gate,
        DatabaseForeignKeyInfo key,
        CancellationToken cancellationToken)
    {
        if (JudgeOutboundBeforeTheCatalog(key) is { } early)
        {
            return early;
        }

        try
        {
            CatalogRelationDetail? parent = await catalog
                .RelationAsync(grant.Resolved.Target, key.LinkedSchema!, key.LinkedTable!, cancellationToken)
                .ConfigureAwait(false);

            if (parent is null || gate.Classifier.ClassifyRelation(key.LinkedSchema!, key.LinkedTable!) is not { } ownership)
            {
                return new OutboundCheck(key, RowReferenceState.NotVisible, null, null, "The table it points at is not one the studio shows you.");
            }

            DatabaseRowAccess rows = gate.RowsFor(parent.Relation, ownership, dependsOnHidden: false);

            return rows.Allowed
                ? new OutboundCheck(key, RowReferenceState.Present, parent, ownership, null)
                : new OutboundCheck(key, RowReferenceState.NotChecked, parent, ownership, rows.Reason);
        }
        catch (Exception exception) when (access.IsCatalogFailure(exception))
        {
            return new OutboundCheck(key, RowReferenceState.Failed, null, null, access.CatalogFailure(exception, gate));
        }
    }

    /// <summary>What an inbound key's own facts decide before any catalog is read, or <see langword="null" /> when the pointing table has to be looked at.</summary>
    /// <param name="key">The key.</param>
    internal InboundCheck? JudgeInboundBeforeTheCatalog(DatabaseForeignKeyInfo key)
    {
        if (key.OtherEndOwnership is { Owner: DatabaseObjectOwner.StoreDocument } document)
        {
            return new InboundCheck(key, RowInboundState.StoreDocument, document,
                settings.Text.InboundStoreDocumentReason);
        }

        if (!key.Columns.All(engine.IsQuotable) || !key.LinkedColumns.All(engine.IsQuotable))
        {
            return new InboundCheck(key, RowInboundState.NotChecked, null, "Its column names cannot be put into SQL safely.");
        }

        return key.Columns.Count != key.LinkedColumns.Count
            ? new InboundCheck(key, RowInboundState.NotChecked, null, UnresolvedKeyReason)
            : null;
    }

    private async Task<InboundCheck> JudgeInboundAsync(
        DatabaseRowGrant grant,
        DatabaseGate gate,
        DatabaseForeignKeyInfo key,
        CancellationToken cancellationToken)
    {
        if (JudgeInboundBeforeTheCatalog(key) is { } early)
        {
            return early;
        }

        try
        {
            CatalogRelationDetail? child = await catalog
                .RelationAsync(grant.Resolved.Target, key.Schema, key.Table, cancellationToken)
                .ConfigureAwait(false);

            if (child is null || gate.Classifier.ClassifyRelation(key.Schema, key.Table) is not { } ownership)
            {
                return new InboundCheck(key, RowInboundState.NotChecked, null, "The pointing table is not one the studio shows you.");
            }

            DatabaseRowAccess rows = gate.RowsFor(child.Relation, ownership, dependsOnHidden: false);

            if (!rows.Allowed)
            {
                return new InboundCheck(key, RowInboundState.NotChecked, ownership, rows.Reason);
            }

            return SettleSize(key, ownership, child);
        }
        catch (Exception exception) when (access.IsCatalogFailure(exception))
        {
            return new InboundCheck(key, RowInboundState.Failed, null, access.CatalogFailure(exception, gate));
        }
    }

    /// <summary>
    /// Whether the rows of a pointing table that point at a row may be counted, as far as the catalog can say: a bounded count still reads every row of a
    /// large table when no index finds the pointing rows - "limit 1000" stops at the thousandth match, and a table with none scans to the end. What the
    /// catalog says decides it here; a relation the engine can only size by a probe is left to the guarded call, where the probe runs on the open
    /// session, charged to the budget - never a connection of its own, never before the budget starts.
    /// </summary>
    /// <param name="key">The inbound key.</param>
    /// <param name="ownership">Whose the pointing table is.</param>
    /// <param name="child">The pointing table's catalog detail.</param>
    internal InboundCheck SettleSize(DatabaseForeignKeyInfo key, DatabaseObjectOwnership ownership, CatalogRelationDetail child)
    {
        RowSizeJudgement judgement = rowSource.JudgeSize(child.Relation);

        // An index that leads with the key decides it whatever the table's size, so the size is never asked: a probe would walk up to the threshold's rows for nothing.
        if (IsIndexed(child, key.Columns))
        {
            return new InboundCheck(key, RowInboundState.Counted, ownership, null);
        }

        if (child.Relation.EstimatedRows is null && judgement == RowSizeJudgement.Probe)
        {
            return new InboundCheck(key, RowInboundState.Counted, ownership, null) { Pending = child };
        }

        return UnindexedInboundCount(child, key.Columns, settings.ExactCountThreshold, settings.Text, judgement == RowSizeJudgement.Large) is { } unindexed
            ? new InboundCheck(key, RowInboundState.NotChecked, ownership, unindexed)
            : new InboundCheck(key, RowInboundState.Counted, ownership, null);
    }

    private async Task<RowOutboundReference> ResolveOutboundAsync(
        IDatabaseRowSource source,
        IDatabaseRowTransaction transaction,
        DatabaseGate gate,
        OutboundCheck check,
        IReadOnlyList<string?> own,
        bool read,
        List<string> statements,
        ReferenceBudget budget,
        CancellationToken cancellationToken)
    {
        DatabaseForeignKeyInfo key = check.Key;
        bool anyNull = read && (own.Count == 0 || own.Any(static x => x is null));

        RowOutboundReference reference = new(
            key.Name,
            key.Columns,
            own,
            key.LinkedSchema,
            key.LinkedTable,
            key.LinkedColumns,
            key.Validated,
            anyNull ? RowReferenceState.NoReference : check.State,
            false,
            null,
            null,
            null,
            null,
            null,
            anyNull ? "A key column is NULL, so this row points at nothing." : check.Reason);

        if (!read || anyNull || check.State is RowReferenceState.NotVisible or RowReferenceState.NotChecked or RowReferenceState.Failed)
        {
            return reference;
        }

        string[] values = [.. own.Select(static x => x!)];

        if (check.State == RowReferenceState.StoreDocument)
        {
            int idIndex = Math.Max(0, IndexOf(key.LinkedColumns, "id", StringComparison.OrdinalIgnoreCase));

            return reference with
            {
                DocumentAlias = check.Ownership?.Alias,
                DocumentId = idIndex < values.Length ? values[idIndex] : values[0],
                StoreKey = check.Ownership?.StoreKey,
            };
        }

        DatabaseRowKey? parentKey = check.Parent is null ? null : DatabaseObjectAssembler.RowKey(check.Parent);
        bool targetsKey = parentKey is not null
            && parentKey.Columns.Count == key.LinkedColumns.Count
            && parentKey.Columns.All(column => key.LinkedColumns.Contains(column, StringComparer.Ordinal));

        Dictionary<string, string>? parentKeyValues = null;

        if (targetsKey)
        {
            parentKeyValues = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (string column in parentKey!.Columns)
            {
                parentKeyValues[column] = values[IndexOf(key.LinkedColumns, column, StringComparison.Ordinal)];
            }
        }

        reference = reference with
        {
            TargetsRowKey = targetsKey,
            ParentKey = parentKeyValues,
            ParentFilter = RowFilterGrammar.Format(key.LinkedColumns.Select((column, i) =>
            {
                KeyPresentation shown = engine.PresentKey(values[i]);
                return (column, RowFilterOperator.Equal, (string?) shown.Text, shown.Quote);
            })),
        };

        if (budget.Spent)
        {
            return reference with { State = RowReferenceState.NotChecked, Reason = budget.Sentence };
        }

        IRowStatement exists = source.BuildExists(key.LinkedSchema!, key.LinkedTable!, key.LinkedColumns, values);
        Say(statements, exists.Sql);

        (bool ok, bool present, TableRowError? error) = await transaction.TryScalarAsync<bool>(exists, gate, budget, cancellationToken)
            .ConfigureAwait(false);

        return ok
            ? reference with
            {
                State = present ? RowReferenceState.Present : RowReferenceState.Missing,
                Reason = present
                    ? null
                    : key.Validated
                        ? "The row it names does not exist."
                        : settings.Text.RowNamedByUnvalidatedKeyMissing,
            }
            : reference with { State = error!.NotRun ? RowReferenceState.NotChecked : RowReferenceState.Failed, Reason = error.Sentence };
    }

    private async Task<RowInboundReference> ResolveInboundAsync(
        IDatabaseRowSource source,
        IDatabaseRowTransaction transaction,
        DatabaseGate gate,
        InboundCheck check,
        IReadOnlyList<string?> own,
        bool read,
        List<string> statements,
        ReferenceBudget budget,
        CancellationToken cancellationToken)
    {
        DatabaseForeignKeyInfo key = check.Key;
        // A key with no columns on this side is one the database could not resolve (its check already says so), not a NULL.
        bool anyNull = read && own.Any(static x => x is null);

        RowInboundReference reference = new(
            key.Name,
            key.Schema,
            key.Table,
            key.Columns,
            key.LinkedColumns,
            own,
            anyNull ? RowInboundState.NoReference : check.State,
            null,
            false,
            anyNull || !read || own.Count != key.Columns.Count
                ? null
                : RowFilterGrammar.Format(key.Columns.Select((column, i) =>
                {
                    KeyPresentation shown = engine.PresentKey(own[i]!);
                    return (column, RowFilterOperator.Equal, (string?) shown.Text, shown.Quote);
                })),
            check.State == RowInboundState.StoreDocument ? check.Ownership?.Alias : null,
            key.OnDelete,
            anyNull ? "A referenced column of this row is NULL, so nothing can point at it through this key." : check.Reason);

        if (!read || anyNull || check.State != RowInboundState.Counted)
        {
            return reference;
        }

        if (budget.Spent)
        {
            return reference with { State = RowInboundState.NotChecked, Reason = budget.Sentence };
        }

        // The size of a pointing table the catalog cannot size, settled here: on the open session, under the budget, and a probe that fails is this
        // check's alone.
        if (check.Pending is { } child)
        {
            long limit = ProbeThreshold(settings.ExactCountThreshold);

            (bool probed, bool above, TableRowError? probeError) = await transaction
                .TryIsAboveThresholdAsync(child.Relation.Schema, child.Relation.Name, limit, gate, budget, cancellationToken)
                .ConfigureAwait(false);

            if (!probed)
            {
                return reference with { State = RowInboundState.NotChecked, Reason = probeError!.Sentence };
            }

            if (UnindexedInboundCount(child, key.Columns, settings.ExactCountThreshold, settings.Text, above) is { } unindexed)
            {
                return reference with { State = RowInboundState.NotChecked, Reason = unindexed };
            }

            if (budget.Spent)
            {
                return reference with { State = RowInboundState.NotChecked, Reason = budget.Sentence };
            }
        }

        IRowStatement count = source.BuildInboundCount(
            key.Schema, key.Table, key.Columns, [.. own.Select(static x => x!)]);
        Say(statements, count.Sql);

        (bool ok, long counted, TableRowError? error) = await transaction.TryScalarAsync<long>(count, gate, budget, cancellationToken)
            .ConfigureAwait(false);

        if (!ok)
        {
            return reference with { State = error!.NotRun ? RowInboundState.NotChecked : RowInboundState.Failed, Reason = error.Sentence };
        }

        bool more = counted >= DatabaseBrowserLimits.InboundCap;

        return reference with { Count = more ? DatabaseBrowserLimits.InboundCap - 1 : counted, More = more };
    }

    /// <summary>
    /// A text-form cell from what the server sent - at most one character past the cap - cut to
    /// <paramref name="cap" /> UTF-8 bytes on a character boundary, with the value's full size in bytes.
    /// </summary>
    internal static SqlCell TextCell(string probe, int fullBytes, int cap, SqlCellKind kind)
    {
        ArgumentNullException.ThrowIfNull(probe);

        (string text, bool truncated) = CutToUtf8Bytes(probe, cap);

        return new SqlCell(truncated ? text + "…" : text, kind, truncated, fullBytes);
    }

    /// <summary>A binary cell: the first bytes as hex between the engine's own prefix and suffix (Postgres: <c>\x</c> and nothing; SQLite: <c>x'</c> and <c>'</c>), and the length.</summary>
    /// <param name="prefix">The bytes kept.</param>
    /// <param name="fullBytes">The value's whole length.</param>
    /// <param name="cap">The most bytes shown.</param>
    /// <param name="hexPrefix">What the engine writes before a binary value's hex digits.</param>
    /// <param name="hexSuffix">What it writes after them - the closing quote of a blob literal - after the cut mark and before the length.</param>
    internal static SqlCell BinaryCell(byte[] prefix, int fullBytes, int cap, string hexPrefix, string hexSuffix = "")
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(hexPrefix);
        ArgumentNullException.ThrowIfNull(hexSuffix);

        int shown = Math.Min(prefix.Length, cap);
        bool truncated = fullBytes > shown;
        var text = new StringBuilder(hexPrefix.Length + (shown * 2) + 24).Append(hexPrefix);

        for (int i = 0; i < shown; i++)
        {
            text.Append(prefix[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        if (truncated)
        {
            text.Append('…');
        }

        text.Append(hexSuffix).Append(" (").Append(fullBytes.ToString(CultureInfo.InvariantCulture)).Append(" bytes)");

        return new SqlCell(text.ToString(), SqlCellKind.Binary, truncated, fullBytes);
    }

    /// <summary>
    /// The first <paramref name="cap" /> code points of <paramref name="probe" />, and whether there were
    /// more. Postgres' <c>substring</c> counts code points; a .NET string counts UTF-16 units, and cutting
    /// between a surrogate pair would leave half a character on screen.
    /// </summary>
    internal static (string Text, bool Truncated) CutToCodePoints(string probe, int cap)
    {
        ArgumentNullException.ThrowIfNull(probe);

        int index = 0;
        int codePoints = 0;

        while (index < probe.Length)
        {
            if (codePoints == cap)
            {
                return (probe[..index], true);
            }

            index += char.IsHighSurrogate(probe[index]) && index + 1 < probe.Length && char.IsLowSurrogate(probe[index + 1]) ? 2 : 1;
            codePoints++;
        }

        return (probe, false);
    }

    /// <summary>
    /// The longest prefix of <paramref name="probe" /> that is at most <paramref name="cap" /> bytes of UTF-8,
    /// cut between characters, and whether anything was left out.
    /// </summary>
    /// <remarks>
    /// The server sends one character more than the cap, and a character is never less than one byte: so a
    /// probe that fits is the whole value, and one that does not was cut - whatever the database's own
    /// encoding makes of <c>octet_length</c>. A surrogate pair is one four-byte character and is never split;
    /// a lone surrogate counts as the three bytes of the replacement character it would be sent as.
    /// </remarks>
    internal static (string Text, bool Truncated) CutToUtf8Bytes(string probe, int cap)
    {
        ArgumentNullException.ThrowIfNull(probe);

        int index = 0;
        long bytes = 0;

        while (index < probe.Length)
        {
            char c = probe[index];
            bool pair = char.IsHighSurrogate(c) && index + 1 < probe.Length && char.IsLowSurrogate(probe[index + 1]);
            int width = pair ? 4 : c < 0x80 ? 1 : c < 0x800 ? 2 : 3;

            if (bytes + width > cap)
            {
                return (probe[..index], true);
            }

            bytes += width;
            index += pair ? 2 : 1;
        }

        return (probe, false);
    }

    // ---------------------------------------------------------------------------------------------------
    // Planning
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// How a page of <paramref name="relation" /> is walked: keyset on the row key; keyset on the engine's locator for a relation with no
    /// key where the engine can range-scan by it; offset otherwise.
    /// </summary>
    /// <param name="relation">The relation, as the catalog has it.</param>
    /// <param name="columns">Its columns.</param>
    /// <param name="rowKey">Its row key, or <see langword="null" />.</param>
    /// <param name="preference">What the page asked for.</param>
    /// <param name="sortColumn">The resolved sort column, or <see langword="null" />.</param>
    /// <param name="descending">The direction.</param>
    /// <param name="walk">What the engine says about walking the relation, learned from the connection the read is on.</param>
    /// <param name="engine">The engine, for the relation's locator.</param>
    /// <param name="text">The module's words.</param>
    internal static TableRowPlan Plan(
        CatalogRelation relation,
        IReadOnlyList<DatabaseColumnInfo> columns,
        DatabaseRowKey? rowKey,
        TableRowPagingPreference preference,
        string? sortColumn,
        bool descending,
        RowWalkCapabilities walk,
        IDatabaseEngine engine,
        DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(text);

        Dictionary<string, DatabaseColumnInfo> byName = columns.ToDictionary(static x => x.Name, StringComparer.Ordinal);

        IReadOnlyList<string> key = rowKey is not null
            && rowKey.Columns.All(column => byName.TryGetValue(column, out DatabaseColumnInfo? info) && info.Quotable)
            ? rowKey.Columns
            : [];

        RowLocator? rowLocator = engine.LocatorFor(relation);

        // A locator that only walks orders nothing, so it is read by the unsorted, forward keyset walk and by no other page.
        bool locator = key.Count == 0 && rowLocator is not null
            && (!walk.LocatorWalksOnly
                || (walk.KeysetOnLocator && preference != TableRowPagingPreference.Offset && sortColumn is null && !descending));

        // The key alone, in either direction, is a plain row-value walk: a sort by the one key column is the
        // same walk, written the simple way.
        if (key.Count == 1 && string.Equals(sortColumn, key[0], StringComparison.Ordinal))
        {
            sortColumn = null;
        }

        TableRowPagingMode mode;
        string? note = null;

        // A cursor holds a place only where the engine's order and its comparisons agree. Where the engine says an order has none, offset pages of the same order return
        // every row once.
        string? unplaced = sortColumn is null ? walk.UnplacedKeyOrder : walk.UnplacedSorts?.GetValueOrDefault(sortColumn);

        if (preference == TableRowPagingPreference.Offset)
        {
            mode = TableRowPagingMode.Offset;
        }
        else if (key.Count > 0 && unplaced is null)
        {
            mode = TableRowPagingMode.Key;
        }
        else if (key.Count > 0)
        {
            mode = TableRowPagingMode.Offset;
            note = unplaced;
        }
        else if (locator && walk.KeysetOnLocator)
        {
            mode = TableRowPagingMode.Locator;
            // A relation with a primary key that is no row key (one that may hold NULL) is not "no key", where the module has the words for why.
            string why = (rowKey is null && relation.HasPrimaryKey ? walk.UnusedPrimaryKeyReason : null) ?? "No key";

            note = why + ", so it pages by " + text.LocatorNoun + " (" + rowLocator!.Name + ")." +
                   (string.IsNullOrEmpty(rowLocator.Note) ? string.Empty : " " + rowLocator.Note);
        }
        else
        {
            mode = TableRowPagingMode.Offset;
            note = relation.Kind switch
            {
                DatabaseObjectKind.View => "A view has no key, so it pages by offset - each page runs the view's query - up to " +
                       DatabaseBrowserLimits.MaxOffset.ToString("N0", CultureInfo.InvariantCulture) + " rows in.",
                DatabaseObjectKind.PartitionedTable => text.PartitionedPagingNote(engine.LocatorName),
                _ => walk.NoLocatorNote ?? text.NoLocatorPagingNote,
            };
        }

        // A table (it has a locator) with no key, unsorted and read forwards, is in an order of its own where the engine says so: nothing is sorted, nor selected to sort by.
        bool stored = walk.UnkeyedInStoredOrder && key.Count == 0 && !locator && rowLocator is not null && sortColumn is null && !descending;

        List<string> tieBreak = key.Count == 0 && !locator && !stored
            ? [.. columns.Where(static x => x.Sortable && x.Quotable).OrderBy(static x => x.Position).Select(static x => x.Name)]
            : [];

        if (mode == TableRowPagingMode.Offset && key.Count == 0 && !locator && !stored && tieBreak.Count == 0 && sortColumn is null)
        {
            note = (note is null ? string.Empty : note + " ") +
                   "None of its columns can be ordered, so pages may repeat or skip rows.";
        }

        return new TableRowPlan(mode, key, locator, tieBreak, sortColumn, descending, note, engine.LocatorName)
        {
            StoredOrder = stored,
            KeysetUnavailable = mode == TableRowPagingMode.Offset && preference != TableRowPagingPreference.Offset,
        };
    }

    private (string? Column, string? Problem) ResolveSort(DatabaseRowGrant grant, string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return (null, null);
        }

        DatabaseColumnInfo? column = ResolveColumn(grant.Columns, requested);

        if (column is null)
        {
            return (null, "There is no column '" + requested + "' to sort by.");
        }

        if (!column.Quotable)
        {
            return (null, column.LeftOut ?? "'" + column.Name + "' cannot be put into SQL safely, so it cannot be sorted by.");
        }

        return column.Sortable
            ? (column.Name, null)
            : (null, "'" + column.Name + "' is " + column.Type + ", " + settings.Text.UnsortableColumnClause + ", so it cannot be sorted by.");
    }

    /// <summary>A column by name: exactly, or case-insensitively when that is unambiguous.</summary>
    internal static DatabaseColumnInfo? ResolveColumn(IReadOnlyList<DatabaseColumnInfo> columns, string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        DatabaseColumnInfo? exact = columns.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));

        if (exact is not null)
        {
            return exact;
        }

        List<DatabaseColumnInfo> folded = [.. columns.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))];

        return folded.Count == 1 ? folded[0] : null;
    }

    /// <summary>
    /// The page's verdict strip: a chip per term, an error chip per error, and the sort's chip - each with
    /// whether a valid index leads with its column.
    /// </summary>
    /// <param name="detail">The relation's catalog detail, whose indexes are read.</param>
    /// <param name="rowKey">Its row key, or <see langword="null" />.</param>
    /// <param name="parse">The filter.</param>
    /// <param name="sortColumn">The sort column, or <see langword="null" /> for the key order.</param>
    /// <param name="mode">How the page is walked.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="walk">What the engine says about walking the relation, where a connection has said it: which orders and operators an index serves.</param>
    /// <param name="descending">The direction.</param>
    internal static RowFilterVerdict BuildVerdict(
        CatalogRelationDetail detail,
        DatabaseRowKey? rowKey,
        RowFilterParse parse,
        string? sortColumn,
        TableRowPagingMode mode,
        DatabaseText text,
        RowWalkCapabilities? walk = null,
        bool descending = false)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(text);

        List<SearchChip> chips = [];
        IndexVerdictLevel filterLevel = IndexVerdictLevel.Green;

        // The columns the filter compares with an operator that never matches a NULL: what a partial index that leaves out only NULLs of them still serves. A positive list: a future
        // operator stays out of it until someone decides it never matches NULL.
        HashSet<string> compared =
        [
            .. parse.Terms
                .Where(static x => x.Operator is RowFilterOperator.Equal or RowFilterOperator.NotEqual or RowFilterOperator.LessThan or RowFilterOperator.LessThanOrEqual
                    or RowFilterOperator.GreaterThan or RowFilterOperator.GreaterThanOrEqual or RowFilterOperator.IsNotNull)
                .Select(static x => x.Column),
        ];

        foreach (RowFilterTerm term in parse.Terms)
        {
            (IndexVerdictLevel level, string reason) = term.Operator switch
            {
                _ when walk?.UnservedOperators?.GetValueOrDefault(term.Operator) is { } unserved => (IndexVerdictLevel.Red, unserved),
                RowFilterOperator.Contains => (IndexVerdictLevel.Red, "A substring match reads the text of every row; no index serves it."),
                RowFilterOperator.NotEqual => (IndexVerdictLevel.Red, "A not-equal comparison matches all but one value; no index serves it, so it reads every row."),
                _ => IndexVerdict(detail, term.Column, text, compared),
            };

            chips.Add(new SearchChip(SearchChipKind.Predicate, RowFilterGrammar.Describe(term, text.FilterValuesHaveKinds), level, reason, null));
            filterLevel = level > filterLevel ? level : filterLevel;
        }

        foreach (SearchGrammarError error in parse.Errors)
        {
            chips.Add(new SearchChip(SearchChipKind.Error, error.Message, IndexVerdictLevel.Red, error.Message, null));
        }

        // An engine that says which orders an index serves is believed over the list of indexes: an index that leads with a column is not an order it can walk.
        (IndexVerdictLevel sortLevel, string sortReason) = walk?.ServedOrders is { } served && !Serves(walk, served, rowKey, sortColumn, mode, descending)
            ? (IndexVerdictLevel.Red, served.Unserved)
            : sortColumn is { } sorted
            ? IndexVerdict(detail, sorted, text, compared, sorts: true)
            : mode switch
            {
                TableRowPagingMode.Key => (IndexVerdictLevel.Green, "The row key's index serves this order."),
                TableRowPagingMode.Locator => (IndexVerdictLevel.Green, "Physical order: no index is needed."),
                _ => rowKey is null
                    ? (IndexVerdictLevel.Amber, "No key: pages by offset, over every row before the page.")
                    : (IndexVerdictLevel.Green, "The row key's index serves this order."),
            };

        chips.Add(new SearchChip(SearchChipKind.Sort, "sort", sortLevel, sortReason, null));

        return new RowFilterVerdict
        {
            Terms = parse.Terms,
            Errors = parse.Errors,
            Chips = chips,
            FilterLevel = parse.HasErrors ? IndexVerdictLevel.Red : filterLevel,
            SortLevel = sortLevel,
        };
    }

    /// <summary>
    /// Whether a page's order needs no sort, for an engine that says which orders an index serves: a locator walk; the key's own order in a direction an index serves; and a
    /// table with no key in the order its rows are stored.
    /// </summary>
    private static bool Serves(
        RowWalkCapabilities walk,
        RowServedOrders served,
        DatabaseRowKey? rowKey,
        string? sortColumn,
        TableRowPagingMode mode,
        bool descending) =>
        mode == TableRowPagingMode.Locator
        || (sortColumn is null
            && (rowKey is null ? walk.UnkeyedInStoredOrder && !descending : descending ? served.KeyDescending : served.KeyAscending));

    /// <summary>Whether a valid index leads with <paramref name="column" />, and the sentence.</summary>
    /// <param name="detail">The relation's catalog detail, whose indexes are read.</param>
    /// <param name="column">The column searched or sorted on.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="compared">
    /// The columns the search compares with an operator that never matches a NULL (<c>=</c>, <c>!=</c>, the orderings, <c>is:notnull</c>), or <see langword="null" /> for none: a partial
    /// index that leaves out only the NULLs of them serves the search.
    /// </param>
    /// <param name="sorts">Whether the column is sorted on, which an index that keeps no order never serves, and not compared, which it may.</param>
    internal static (IndexVerdictLevel Level, string Reason) IndexVerdict(
        CatalogRelationDetail detail,
        string column,
        DatabaseText text,
        IReadOnlyCollection<string>? compared = null,
        bool sorts = false)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentNullException.ThrowIfNull(text);

        if (detail.Relation.Kind == DatabaseObjectKind.View)
        {
            return (IndexVerdictLevel.Amber, "A view has no indexes of its own; whether its query can use one is up to " + text.EngineName + ".");
        }

        CatalogIndex? leading = detail.Indexes.FirstOrDefault(index => index.IsValid && !index.HasPredicate && LeadsInOrder(index, column));

        if (leading is not null)
        {
            return (IndexVerdictLevel.Green, leading.ShownName is { } shown ? column + " is " + shown + "." : column + " leads the index " + leading.Name + ".");
        }

        CatalogIndex? notNull = detail.Indexes.FirstOrDefault(index => index.IsValid
            && LeadsInOrder(index, column)
            && ServesComparisonsOn(index, compared ?? []));

        if (notNull is { NotNullColumns: { } tested })
        {
            return (IndexVerdictLevel.Green, tested.Count == 1
                ? column + " leads the index " + notNull.Name + ", which leaves out only rows where " + tested[0] + " is NULL - and a comparison on " + tested[0] + " never matches NULL."
                : column + " leads the index " + notNull.Name + ", which leaves out only rows where one of " + string.Join(", ", tested) + " is NULL - and this filter compares each of them, which never matches NULL.");
        }

        CatalogIndex? partial = detail.Indexes.FirstOrDefault(index => index.IsValid && LeadsInOrder(index, column));

        if (partial is not null)
        {
            return (IndexVerdictLevel.Amber, column + " leads the partial index " + partial.Name + ", which serves only the rows its predicate matches.");
        }

        CatalogIndex? inside = detail.Indexes.FirstOrDefault(index => index is { IsValid: true, Use: CatalogIndexUse.Ordered }
            && index.KeyColumns.Select((key, position) => (key, position))
                .Any(x => string.Equals(x.key, column, StringComparison.Ordinal) && InColumnCollation(index, x.position)));

        if (inside is not null)
        {
            return (IndexVerdictLevel.Amber, column + " is in the index " + inside.Name + ", but does not lead it.");
        }

        CatalogIndex? unordered = detail.Indexes.FirstOrDefault(index => index.IsValid && index.Use != CatalogIndexUse.Ordered && index.KeyColumns.Contains(column, StringComparer.Ordinal));

        if (unordered is not null)
        {
            string keepsNoOrder = column + " is in the " + unordered.AccessMethod + " index " + unordered.Name + ", which keeps no order: ";

            return sorts
                ? (IndexVerdictLevel.Red, keepsNoOrder + "a sort on " + column + " reads every row.")
                : (IndexVerdictLevel.Amber, keepsNoOrder + "a comparison on " + column + " may read every row.");
        }

        // A comparison or a sort on the column uses the column's own collation, and the planner uses an index column only in that one.
        CatalogIndex? otherCollation = detail.Indexes.FirstOrDefault(index => index.IsValid
            && index.KeyColumns.Count > 0 && string.Equals(index.KeyColumns[0], column, StringComparison.Ordinal));

        return otherCollation is not null
            ? (IndexVerdictLevel.Red, column + " leads the index " + otherCollation.Name + ", but in another collation than the column's own, which a comparison or a sort on " + column + " does not use; filtering or sorting on it reads every row.")
            : (IndexVerdictLevel.Red, "No index covers " + column + "; filtering or sorting on it reads every row.");
    }

    /// <summary>Whether <paramref name="index" /> holds its key column at <paramref name="position" /> in the column's own collation; an index whose collations were not read does.</summary>
    private static bool InColumnCollation(CatalogIndex index, int position) =>
        index.KeyInColumnCollation is not { } collations || position >= collations.Count || collations[position];

    /// <summary>
    /// Whether <paramref name="column" /> is the first key column of <paramref name="index" />, in the column's own collation - the one a comparison or a sort on it uses, which is the only
    /// one the planner uses an index column in.
    /// </summary>
    private static bool LeadsInCollation(CatalogIndex index, string column) =>
        index.KeyColumns.Count > 0 && string.Equals(index.KeyColumns[0], column, StringComparison.Ordinal)
        && (index.KeyInColumnCollation is not { Count: > 0 } collations || collations[0]);

    /// <summary>Whether an ordinary comparison or a sort on <paramref name="column" /> can walk <paramref name="index" />.</summary>
    private static bool LeadsInOrder(CatalogIndex index, string column) => index.Use == CatalogIndexUse.Ordered && LeadsInCollation(index, column);

    /// <summary>What the catalog's facts alone say of a withheld read: its reason, or that only a probe can tell.</summary>
    /// <param name="Reason">Why the read is withheld, or <see langword="null" /> for nothing yet.</param>
    /// <param name="NeedsProbe">Whether the engine can size the relation only by the bounded probe, which then runs on the read's own call.</param>
    internal readonly record struct WithholdPlan(string? Reason, bool NeedsProbe);

    /// <summary>
    /// Why a read is withheld until "Run anyway", decided from the catalog's facts without a statement: a filter or sort column no index serves over a relation that is above the
    /// studio's <c>ExactCountThreshold</c> option or - with no estimate - judged large by the engine. A relation the engine can size only by a probe is neither: the plan says so and the
    /// probe runs inside the call that reads the page (it is never a call of its own).
    /// </summary>
    /// <param name="grant">The grant the read runs under.</param>
    /// <param name="verdict">The filter's and sort's verdict.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c> option.</param>
    internal WithholdPlan PlanWithhold(DatabaseRowGrant grant, RowFilterVerdict verdict, long threshold)
    {
        CatalogRelation relation = grant.Relation.Relation;

        if (verdict.FilterLevel != IndexVerdictLevel.Red && verdict.SortLevel != IndexVerdictLevel.Red)
        {
            return default;
        }

        if (relation.Kind is not (DatabaseObjectKind.Table or DatabaseObjectKind.PartitionedTable or DatabaseObjectKind.MaterializedView))
        {
            return default;
        }

        if (relation.EstimatedRows is not null)
        {
            return new WithholdPlan(ShouldWithhold(relation, verdict, threshold, settings.Text, largeWithoutEstimate: true), false);
        }

        return rowSource.JudgeSize(relation) switch
        {
            RowSizeJudgement.Large => new WithholdPlan(ShouldWithhold(relation, verdict, threshold, settings.Text, largeWithoutEstimate: true), false),
            RowSizeJudgement.Small => default,
            _ => new WithholdPlan(null, true),
        };
    }

    /// <summary>
    /// Whether a relation with no row estimate is large: what the engine judges from the catalog facts in hand, or - only where it says
    /// <see cref="RowSizeJudgement.Probe" /> - the bounded probe.
    /// </summary>
    /// <param name="rowSource">The module's row source.</param>
    /// <param name="relation">The relation.</param>
    /// <param name="probe">
    /// The bounded probe, on a session that is already open: asked only for <see cref="RowSizeJudgement.Probe" />, and never a read of its own.
    /// </param>
    internal static async Task<bool> NoEstimateIsLargeAsync(IDatabaseRowSource rowSource, CatalogRelation relation, Func<Task<bool>> probe)
    {
        ArgumentNullException.ThrowIfNull(rowSource);
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(probe);

        return rowSource.JudgeSize(relation) switch
        {
            RowSizeJudgement.Large => true,
            RowSizeJudgement.Small => false,
            _ => await probe().ConfigureAwait(false),
        };
    }

    /// <summary>
    /// The withheld sentence for a relation, or <see langword="null" />: a filter or sort column no index serves over a relation that is above
    /// <paramref name="threshold" /> rows or - with no estimate - was judged large.
    /// </summary>
    /// <param name="relation">The relation.</param>
    /// <param name="verdict">The filter's and sort's verdict.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c> option.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="largeWithoutEstimate">What the engine judged of a relation with no estimate; ignored when it has one.</param>
    internal static string? ShouldWithhold(CatalogRelation relation, RowFilterVerdict verdict, long threshold, DatabaseText text, bool largeWithoutEstimate)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(text);

        if (verdict.FilterLevel != IndexVerdictLevel.Red && verdict.SortLevel != IndexVerdictLevel.Red)
        {
            return null;
        }

        bool large = relation.Kind is DatabaseObjectKind.Table or DatabaseObjectKind.PartitionedTable or DatabaseObjectKind.MaterializedView
            && (relation.EstimatedRows is { } rows
                ? rows > Math.Max(threshold, 0)
                : largeWithoutEstimate);

        if (!large)
        {
            return null;
        }

        string what = verdict.FilterLevel == IndexVerdictLevel.Red ? "a filter" : "the sort";

        return "Not read yet: " + Target(relation, text) + " " + SizeClause(relation, threshold, text) + ", and " + what +
               " no index serves would read every one of " + (relation.EstimatedRows is null ? "its rows" : "them") +
               ". Run anyway to read it, or filter on an indexed column.";
    }

    /// <summary>
    /// How big a relation judged large is, against the threshold, as a clause about it: its estimate where it has one, and otherwise only what
    /// judging it found - why there is none is the engine's affair, and no sentence of the kit's.
    /// </summary>
    private static string SizeClause(CatalogRelation relation, long threshold, DatabaseText text)
    {
        string limit = "(more than " + text.OptionName("ExactCountThreshold") + ", " + Math.Max(threshold, 0).ToString("N0", CultureInfo.InvariantCulture);

        return relation.EstimatedRows is { } estimate
            ? "holds about " + estimate.ToString("N0", CultureInfo.InvariantCulture) + " rows " + limit + ")"
            : "is a large table " + limit + " rows)";
    }

    // ---------------------------------------------------------------------------------------------------
    // Columns and keys
    // ---------------------------------------------------------------------------------------------------

    private List<TableRowColumn> Columns(DatabaseRowGrant grant, IReadOnlyList<DatabaseForeignKeyInfo> outbound) =>
        BuildColumns(grant.Columns, grant.RowKey, grant.Relation, outbound, rowSource.KindOf, settings.Text);

    /// <summary>The page's columns: what the gate handed over, with each one's key position, references, index verdict and type note.</summary>
    internal static List<TableRowColumn> BuildColumns(
        IReadOnlyList<DatabaseColumnInfo> source,
        DatabaseRowKey? rowKey,
        CatalogRelationDetail relation,
        IReadOnlyList<DatabaseForeignKeyInfo> outbound,
        Func<string?, Query.SqlCellKind> kindOf,
        DatabaseText text)
    {
        List<TableRowColumn> columns = [];

        foreach (DatabaseColumnInfo column in source.OrderBy(static x => x.Position))
        {
            int keyIndex = rowKey is { } key ? IndexOf(key.Columns, column.Name, StringComparison.Ordinal) : -1;
            // The header's verdict is the sort button's tooltip: an ORDER BY with no filter on the column compares nothing, so a partial index that leaves out the NULL rows cannot serve it
            // (the planner would have to prove the column non-null) and no column is passed as compared.
            (IndexVerdictLevel level, string reason) = IndexVerdict(relation, column.Name, text, sorts: true);

            columns.Add(new TableRowColumn(
                column.Name,
                column.Position,
                column.Type,
                column.Nullable,
                column.Sortable,
                column.Quotable,
                kindOf(column.Type),
                keyIndex >= 0 ? keyIndex + 1 : null,
                [
                    .. outbound
                        .Where(foreignKey => foreignKey.Columns.Contains(column.Name, StringComparer.Ordinal))
                        .Select(static foreignKey => new TableRowColumnReference(foreignKey.Name, foreignKey.LinkedSchema, foreignKey.LinkedTable)),
                ],
                level,
                reason,
                column.Comment,
                column.Vector)
            {
                TypeNote = column.TypeNote,
                LeftOut = column.LeftOut,
            });
        }

        return columns;
    }

    private static List<TableRowColumn> SelectColumns(
        IReadOnlyList<TableRowColumn> available,
        DatabaseRowGrant grant,
        IReadOnlyList<string>? requested)
    {
        List<TableRowColumn> readable = [.. available.Where(static x => x.Shown)];

        if (requested is null)
        {
            return readable;
        }

        HashSet<string> wanted = new(StringComparer.Ordinal);

        foreach (string name in requested)
        {
            if (ResolveColumn(grant.Columns, name) is { } column)
            {
                wanted.Add(column.Name);
            }
        }

        if (wanted.Count == 0 && grant.RowKey is { } key)
        {
            wanted.UnionWith(key.Columns);
        }

        List<TableRowColumn> chosen = [.. readable.Where(x => wanted.Contains(x.Name))];

        return chosen.Count > 0 ? chosen : readable;
    }

    /// <summary>
    /// The key a caller passed, matched to the row key's columns in key order - or the engine's locator for a
    /// relation with no key, where <paramref name="allowLocator" /> says a cell may be read that way - or
    /// <see langword="null" /> when it does not name exactly one row key.
    /// </summary>
    /// <remarks>
    /// A column is matched by its exact name, or by a name that differs only in case when exactly one entry
    /// does. Two entries that could both be one column (<c>?key.REGION_CODE=SE&amp;key.Region_Code=SE</c>) name
    /// nothing, and neither does an entry used for two columns: the key comes from a URL, and an ambiguous
    /// one is a refusal the page can say, never an exception.
    /// </remarks>
    /// <param name="rowKey">The relation's row key, or <see langword="null" />.</param>
    /// <param name="relationLocator">The locator the engine walks the relation by when it has no key, or <see langword="null" /> when it has none.</param>
    /// <param name="key">What the caller passed.</param>
    /// <param name="allowLocator">Whether the locator may stand in for a key.</param>
    /// <param name="isQuotable">The engine's test of a name it can put into SQL.</param>
    /// <param name="isKeyValue">The engine's test of a value as its row source writes one; a value that fails it names nothing. Every value passes when it is <see langword="null" />.</param>
    internal static MatchedKey? KeyOf(
        DatabaseRowKey? rowKey,
        RowLocator? relationLocator,
        IReadOnlyDictionary<string, string> key,
        bool allowLocator,
        Func<string?, bool> isQuotable,
        Func<string, bool>? isKeyValue = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(isQuotable);

        isKeyValue ??= static _ => true;

        if (rowKey is not null && key.Count == rowKey.Columns.Count)
        {
            List<string> values = [];
            HashSet<string> used = new(StringComparer.Ordinal);

            foreach (string column in rowKey.Columns)
            {
                if (!isQuotable(column))
                {
                    return null;
                }

                string? entry = key.ContainsKey(column) ? column : OnlyCaseVariant(key, column);

                if (entry is null || !used.Add(entry) || !key.TryGetValue(entry, out string? value) || value is null || !isKeyValue(value))
                {
                    return null;
                }

                values.Add(value);
            }

            return new MatchedKey(rowKey.Columns, values, null);
        }

        if (allowLocator && rowKey is null && relationLocator is { NamesRows: true }
            && key.Count == 1 && key.TryGetValue(relationLocator.Name, out string? locator) && !string.IsNullOrEmpty(locator) && isKeyValue(locator))
        {
            return new MatchedKey([], [], locator);
        }

        return null;
    }

    /// <summary>The one entry whose name is <paramref name="column" /> but for case, or <see langword="null" /> for none or several.</summary>
    private static string? OnlyCaseVariant(IReadOnlyDictionary<string, string> key, string column)
    {
        string? found = null;

        foreach (string candidate in key.Keys)
        {
            if (!string.Equals(candidate, column, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = candidate;
        }

        return found;
    }

    private static string KeyProblem(DatabaseRowGrant grant, bool allowLocator, IDatabaseEngine engine)
    {
        if (grant.RowKey is { } key)
        {
            return "A row of " + Target(grant.Relation.Relation, grant.Gate.Text) + " is named by its key: one value for each of " +
                   string.Join(", ", key.Columns) + ".";
        }

        RowLocator? locator = engine.LocatorFor(grant.Relation.Relation);

        if (locator?.OpensRows == true)
        {
            return Target(grant.Relation.Relation, grant.Gate.Text) + " has no key that names every row; a row of it is named by its " + engine.LocatorName + ".";
        }

        return allowLocator && locator is { NamesRows: true }
            ? Target(grant.Relation.Relation, grant.Gate.Text) + " has no key that names every row; a cell of one of its rows is read by that row's " + engine.LocatorName + "."
            : Target(grant.Relation.Relation, grant.Gate.Text) + " has no key that names every row, so a row of it cannot be opened on its own; its rows are shown inline.";
    }

    // ---------------------------------------------------------------------------------------------------
    // Audit, logging, failures
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// What a read of a relation's rows is recorded by: its filter, its sort and how it is walked - never
    /// where in the walk it starts, how many rows it asks for or which columns it shows. Two reads with one
    /// signature are one opening: the second is a page turn or a refresh.
    /// </summary>
    /// <param name="request">
    /// What was asked. Its <see cref="TableRowRequest.Cursor" />, <see cref="TableRowRequest.Offset" />,
    /// <see cref="TableRowRequest.PageSize" />, <see cref="TableRowRequest.Columns" /> and
    /// <see cref="TableRowRequest.RunAnyway" /> are deliberately not part of it.
    /// </param>
    /// <param name="parse">The filter, parsed against the catalog's columns.</param>
    /// <param name="plan">The walk: the resolved sort, its direction and the paging mode.</param>
    internal static string AuditSignature(TableRowRequest request, RowFilterParse parse, TableRowPlan plan)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(plan);

        return FilterSignature(parse) + Separator + SortText(plan) + Separator + plan.Mode;
    }

    private static string FilterSignature(RowFilterParse parse) => string.Join(' ', parse.Terms.Select(RowFilterGrammar.Describe));

    private static string SortText(TableRowPlan plan) => (plan.SortColumn ?? "(key)") + (plan.Descending ? " desc" : " asc");

    /// <summary>
    /// One ring entry, and event 9235, for every first contact with a relation's rows under a filter, sort
    /// and walk this circuit has not recorded for that store, database and relation - whatever page the read
    /// starts on, because a cursor or an offset in a pasted URL is a first contact that never saw a first
    /// page. A page turn and a refresh repeat the last signature and record nothing. Values go to event 9235
    /// only.
    /// </summary>
    private void AuditRead(DatabaseRowGrant grant, TableRowRequest request, RowFilterParse parse, TableRowPlan plan)
    {
        CatalogRelation relation = grant.Relation.Relation;
        string target = Target(relation, settings.Text);
        string filter = FilterSignature(parse);
        string sort = SortText(plan);
        string signature = AuditSignature(request, parse, plan);

        if (!ledger.TryRecord(LedgerKey(grant, "rows"), signature, out string? previous))
        {
            return;
        }

        bool filterChanged = previous is not null && !previous.StartsWith(filter + Separator, StringComparison.Ordinal);
        string action = filterChanged ? FilterAction : DatabaseAccess.RowsAction;

        // Column names and the sort, never a value: the ring is readable by anyone with the read policy.
        string message = (parse.Terms.Count == 0
                             ? "Rows read, sorted by " + sort
                             : "Rows read with " + parse.Terms.Count.ToString(CultureInfo.InvariantCulture) + " filter term(s) on " +
                               string.Join(", ", parse.Terms.Select(static x => x.Column).Distinct(StringComparer.Ordinal)) + ", sorted by " + sort)
                         + (request.IsFirstPage ? "." : ", starting past the first page.");

        audit.Record(action, target, StudioActionOutcome.Succeeded, message, StudioCapability.BrowseDatabase, grant.Resolved.Scope);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        logger.TableRowsRead(
            UserName(),
            action,
            target,
            grant.Resolved.Source.Key,
            grant.Resolved.Target.Identity,
            request.Filter ?? string.Empty,
            sort);
    }

    /// <summary>
    /// One ring entry, and event 9235 with the filter as typed, for a filtered count this circuit has not
    /// recorded with that filter for that store, database and relation.
    /// </summary>
    private void AuditCount(DatabaseRowGrant grant, string? filter, RowFilterParse parse)
    {
        if (!ledger.TryRecord(LedgerKey(grant, "count"), FilterSignature(parse), out _))
        {
            return;
        }

        string target = Target(grant.Relation.Relation, grant.Gate.Text);

        audit.Record(
            CountAction,
            target,
            StudioActionOutcome.Succeeded,
            "Rows counted with " + parse.Terms.Count.ToString(CultureInfo.InvariantCulture) + " filter term(s) on " +
            string.Join(", ", parse.Terms.Select(static x => x.Column).Distinct(StringComparer.Ordinal)) + ".",
            StudioCapability.BrowseDatabase,
            grant.Resolved.Scope);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        logger.TableRowsRead(
            UserName(),
            CountAction,
            target,
            grant.Resolved.Source.Key,
            grant.Resolved.Target.Identity,
            filter ?? string.Empty,
            "(a count)");
    }

    /// <summary>What the ledger remembers a read under: the store, the database and the relation, and which kind of read.</summary>
    private static string LedgerKey(DatabaseRowGrant grant, string kind) =>
        TableRowAuditLedger.Key(
            grant.Resolved.Source.Key,
            grant.Resolved.Target.Identity,
            grant.Relation.Relation.Schema,
            grant.Relation.Relation.Name,
            kind);

    private void LogKey(DatabaseRowGrant grant, string action, MatchedKey key)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        string text = key.Locator is { } locator
            ? engine.LocatorName + "=" + locator
            : string.Join(", ", key.Columns.Select((column, i) => column + "=" + key.Values[i]));

        logger.TableRowOpened(
            UserName(),
            action,
            Target(grant.Relation.Relation, grant.Gate.Text),
            grant.Resolved.Source.Key,
            grant.Resolved.Target.Identity,
            text);
    }

    /// <summary>
    /// A failed read as the page shows it - Postgres' own words masked through the visitor's gate - logged at
    /// the level its kind deserves.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <param name="grant">The grant the read ran under; its gate is the visitor's.</param>
    /// <param name="action">What the read was, for the log.</param>
    /// <param name="statement">The statement that failed, when it had been built: the values it bound are the visitor's own and stay as typed.</param>
    private TableRowError Fail(Exception exception, DatabaseRowGrant grant, string action, IRowStatement? statement)
    {
        TableRowError error = Redact(rowSource, rowSource.Describe(exception, grant.Relation.Relation), grant.Gate, statement);

        LogLevel level = rowSource.IsExpected(error, exception)
            ? LogLevel.Debug
            : throttle.WarningOrDebug(
                "TableRowService.Read",
                grant.Resolved.Source.Key,
                grant.Resolved.Target.Identity,
                StudioLogThrottle.KindOf(exception));

        if (logger.IsEnabled(level))
        {
            logger.TableRowReadFailed(
                level,
                exception,
                action,
                Target(grant.Relation.Relation, grant.Gate.Text),
                grant.Resolved.Source.Key,
                grant.Resolved.Target.Identity,
                error.SqlState.Length > 0 ? error.SqlState : null);
        }

        return error;
    }

    /// <summary>
    /// <paramref name="error" /> with the engine's message masked through <paramref name="gate" />'s withheld schemas - every value
    /// <paramref name="statement" /> bound left as the visitor typed it, so a masked echo cannot answer whether a name they guessed is a
    /// schema being withheld.
    /// </summary>
    /// <param name="rowSource">The engine's row source, which knows how it phrases a schema in a message.</param>
    /// <param name="error">The failure as the engine said it.</param>
    /// <param name="gate">The visitor's gate.</param>
    /// <param name="statement">The statement that failed, when it had been built.</param>
    internal static TableRowError Redact(IDatabaseRowSource rowSource, TableRowError error, DatabaseGate gate, IRowStatement? statement)
    {
        ArgumentNullException.ThrowIfNull(rowSource);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(gate);

        return error with
        {
            EngineMessage = rowSource.RedactMessage(error.EngineMessage, gate.WithheldSchemas, statement?.BoundText ?? []),
        };
    }

    /// <summary>
    /// The <c>statement_timeout</c> each of one row's reference checks runs under: the lesser of
    /// <paramref name="queryTimeout" /> and <see cref="ReferenceStatementCap" />.
    /// </summary>
    internal static TimeSpan ReferenceStatementTimeout(TimeSpan queryTimeout) =>
        queryTimeout > TimeSpan.Zero && queryTimeout < ReferenceStatementCap ? queryTimeout : ReferenceStatementCap;

    /// <summary>
    /// How long one row's reference checks may take together before the rest are left unchecked: the lesser
    /// of <paramref name="queryTimeout" /> and <see cref="ReferenceBudgetCap" />.
    /// </summary>
    internal static TimeSpan ReferenceBudgetFor(TimeSpan queryTimeout) =>
        queryTimeout > TimeSpan.Zero && queryTimeout < ReferenceBudgetCap ? queryTimeout : ReferenceBudgetCap;

    /// <summary>The threshold a probe is asked about: the studio's <c>ExactCountThreshold</c>, never below zero.</summary>
    /// <param name="exactCountThreshold">The option's value.</param>
    internal static long ProbeThreshold(long exactCountThreshold) => Math.Max(exactCountThreshold, 0);

    /// <summary>
    /// Whether <paramref name="index" /> is partial only on IS NOT NULL of columns that are all in <paramref name="compared" />: a comparison on one of them never matches a NULL,
    /// so the rows the index leaves out cannot answer the search. The names are in catalog spelling on both sides, so the comparison is ordinal for every engine.
    /// </summary>
    private static bool ServesComparisonsOn(CatalogIndex index, IReadOnlyCollection<string> compared) =>
        index.NotNullColumns is { Count: > 0 } tested && tested.All(x => compared.Contains(x, StringComparer.Ordinal));

    /// <summary>
    /// Whether a valid index of <paramref name="child" /> leads with one of <paramref name="columns" /> in that column's own collation, unconditional or partial only on IS NOT NULL of the key's
    /// columns: the count compares every key column with <c>=</c>, which never matches a NULL.
    /// </summary>
    private static bool IsIndexed(CatalogRelationDetail child, IReadOnlyList<string> columns) =>
        child.Indexes.Any(index => index.IsValid && index.Use != CatalogIndexUse.Other
            && (!index.HasPredicate || ServesComparisonsOn(index, columns))
            && columns.Any(column => LeadsInCollation(index, column)));

    /// <summary>
    /// Why the rows of <paramref name="child" /> that point at a row are not counted - it is larger than
    /// <paramref name="threshold" /> (or, with no estimate, was judged large) and no valid index leads with one of
    /// <paramref name="columns" />, unconditional or partial only on IS NOT NULL of the key's columns - or <see langword="null" /> when counting them is cheap enough to do.
    /// </summary>
    /// <param name="child">The pointing table's catalog detail, indexes included.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c> option.</param>
    /// <param name="text">The module's words, for the option's name.</param>
    /// <param name="largeWithoutEstimate">What the engine judged of a relation with no estimate; ignored when it has one.</param>
    internal static string? UnindexedInboundCount(
        CatalogRelationDetail child,
        IReadOnlyList<string> columns,
        long threshold,
        DatabaseText text,
        bool largeWithoutEstimate)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(text);

        CatalogRelation relation = child.Relation;
        long limit = Math.Max(threshold, 0);

        bool large = relation.EstimatedRows is { } rows
            ? rows > limit
            : largeWithoutEstimate;

        if (!large)
        {
            return null;
        }

        if (IsIndexed(child, columns))
        {
            return null;
        }

        return "Not counted: " + Target(relation, text) + " " + SizeClause(relation, threshold, text) +
               " and no index leads with " + string.Join(", ", columns) +
               ", so counting the rows that point here would read every one of " + (relation.EstimatedRows is null ? "its rows" : "them") +
               ". Filter its rows by the key instead.";
    }

    /// <summary>
    /// The relation's detail through the gate the grant was decided by - what names the far ends of its
    /// foreign keys - with no second read of the gate.
    /// </summary>
    private static DatabaseObjectDetail Detail(DatabaseRowGrant grant) => DatabaseObjectAssembler.Detail(grant.Gate, grant.Relation);

    private string UserName() => StudioVisitor.NameOf(authentication);

    /// <summary>The relation as a sentence, the audit and the log name it (<see cref="DatabaseAccess.Target" />).</summary>
    private static string Target(CatalogRelation relation, DatabaseText text) => DatabaseAccess.Target(relation.Schema, relation.Name, text);

    private static int IndexOf(IReadOnlyList<string> list, string value, StringComparison comparison)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], value, comparison))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>A row key matched to its columns, or a ctid.</summary>
    /// <param name="Columns">The row key's columns, in key order - empty for a ctid.</param>
    /// <param name="Values">The caller's values for them, in the same order.</param>
    /// <param name="Locator">The ctid, for a relation with no key.</param>
    internal sealed record MatchedKey(IReadOnlyList<string> Columns, IReadOnlyList<string> Values, string? Locator);

    /// <summary>
    /// The bytes of cell text one read has kept so far, against <see cref="TableRowCaps.Budget" />, and
    /// whether the budget cut any cell short.
    /// </summary>
    internal sealed class CellBudget(TableRowCaps caps)
    {
        private long spent;

        /// <summary>Whether the budget is spent, so every further cell keeps <see cref="TableRowCaps.OverBudget" /> bytes.</summary>
        public bool OverBudget => spent >= caps.Budget;

        /// <summary>Whether any cell was cut because the budget was spent.</summary>
        public bool Shortened { get; private set; }

        /// <summary>Counts <paramref name="cell" /> against the budget and hands it back.</summary>
        public SqlCell Keep(SqlCell cell)
        {
            if (OverBudget && cell.IsTruncated)
            {
                Shortened = true;
            }

            spent += Encoding.UTF8.GetByteCount(cell.Text);
            return cell;
        }
    }

    /// <summary>An outbound key, judged before the row is read.</summary>
    internal sealed record OutboundCheck(
        DatabaseForeignKeyInfo Key,
        RowReferenceState State,
        CatalogRelationDetail? Parent,
        DatabaseObjectOwnership? Ownership,
        string? Reason);

    /// <summary>An inbound key, judged before the row is read.</summary>
    internal sealed record InboundCheck(
        DatabaseForeignKeyInfo Key,
        RowInboundState State,
        DatabaseObjectOwnership? Ownership,
        string? Reason)
    {
        /// <summary>
        /// The pointing table, when the catalog could not say whether it is large and the engine must probe: the check is counted only once the probe, on
        /// the open session and under the budget, says it is cheap enough.
        /// </summary>
        public CatalogRelationDetail? Pending { get; init; }
    }
}

/// <summary>
/// The time one row's reference checks are given: a statement timeout for each, and a budget for
/// all of them, measured from the first.
/// </summary>
/// <param name="perStatement">Each check's statement timeout.</param>
/// <param name="total">All of them together.</param>
/// <param name="timeoutOption">The query-timeout option as the host's registration spells it.</param>
/// <param name="text">The module's words, for the engine's name.</param>
internal sealed class ReferenceBudget(TimeSpan perStatement, TimeSpan total, string timeoutOption, DatabaseText text)
{
    private readonly System.Diagnostics.Stopwatch clock = new();

    /// <summary>Each check's statement timeout.</summary>
    public TimeSpan PerStatement { get; } = perStatement;

    /// <summary>All of them together.</summary>
    public TimeSpan Total { get; } = total;

    private TimeSpan charged;

    /// <summary>
    /// Whether the budget is gone, so no further check starts: the time the checks took, or the time
    /// their timeouts are charged, whichever is more.
    /// </summary>
    public bool Spent => clock.IsRunning && (clock.Elapsed >= Total || charged >= Total);

    /// <summary>Charges a check the engine cancelled on its statement timeout its whole limit.</summary>
    public void ChargeTimeout() => charged += PerStatement;

    /// <summary>What a check left unchecked for want of time says.</summary>
    public string Sentence =>
        "Not checked: this row's reference checks had " + Seconds(Total) + " between them (the lesser of " +
        timeoutOption + " and " + Seconds(TableRowService.ReferenceBudgetCap) + "), and the checks before this one used it.";

    /// <summary>What a check its own statement timeout stopped says.</summary>
    public string TimeoutSentence =>
        "The check took longer than the " + Seconds(PerStatement) + " each reference check is given (the lesser of " +
        timeoutOption + " and " + Seconds(TableRowService.ReferenceStatementCap) + "), and " + text.EngineName + " cancelled it.";

    /// <summary>Starts the clock, once.</summary>
    public void Start()
    {
        if (!clock.IsRunning)
        {
            clock.Start();
        }
    }

    private static string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
}

/// <summary>How one page is walked, as decided from the relation and the request.</summary>
/// <param name="Mode">Keyset on the key, keyset on the engine's locator, or offset.</param>
/// <param name="KeyColumns">The row key, when it can be quoted.</param>
/// <param name="SelectLocator">Whether each row's locator is read - a relation with no key that has one.</param>
/// <param name="TieBreakColumns">The deterministic order after the sort, for a relation with neither.</param>
/// <param name="SortColumn">The sort column, or <see langword="null" /> for the key order.</param>
/// <param name="Descending">The direction.</param>
/// <param name="Note">Why this mode, when it is not the obvious one.</param>
/// <param name="LocatorName">The engine's name for its locator, as the paging note and a cell's key spell it.</param>
internal sealed record TableRowPlan(
    TableRowPagingMode Mode,
    IReadOnlyList<string> KeyColumns,
    bool SelectLocator,
    IReadOnlyList<string> TieBreakColumns,
    string? SortColumn,
    bool Descending,
    string? Note,
    string LocatorName)
{
    /// <summary>Whether the offset page comes in the order the rows are stored (<see cref="TableRowListSpec.StoredOrder" />).</summary>
    public bool StoredOrder { get; init; }

    /// <summary>Whether no keyset walk serves this read (<see cref="TableRowPaging.KeysetUnavailable" />).</summary>
    public bool KeysetUnavailable { get; init; }

    /// <summary>Whether <paramref name="cursor" /> is a position in this walk (or there is none).</summary>
    public bool Accepts(TableRowCursor? cursor)
    {
        if (cursor is null || Mode == TableRowPagingMode.Offset)
        {
            return true;
        }

        bool locator = Mode == TableRowPagingMode.Locator;

        return cursor.IsLocator == locator
            && cursor.Key.Count == (locator ? 1 : KeyColumns.Count)
            && string.Equals(cursor.SortColumn, SortColumn, StringComparison.Ordinal)
            && cursor.Descending == Descending;
    }

    /// <summary>The cursor after <paramref name="last" />.</summary>
    public TableRowCursor CursorAfter(TableRow last, string? lastSort, bool descending)
    {
        ArgumentNullException.ThrowIfNull(last);

        IReadOnlyList<string> key = Mode == TableRowPagingMode.Locator
            ? [last.Locator!]
            : [.. KeyColumns.Select(column => last.Key![column])];

        return new TableRowCursor(SortColumn, descending, SortColumn is null ? null : lastSort, key, Mode == TableRowPagingMode.Locator);
    }

    /// <summary>The paging note's facts.</summary>
    public TableRowPaging Describe(int offset) => new(
        Mode,
        Mode == TableRowPagingMode.Locator || (Mode == TableRowPagingMode.Offset && KeyColumns.Count == 0 && SelectLocator)
            ? [LocatorName]
            : KeyColumns.Count > 0 ? KeyColumns : TieBreakColumns,
        SortColumn,
        Descending ? SortDirection.Descending : SortDirection.Ascending,
        Mode == TableRowPagingMode.Offset ? offset : 0,
        Note)
    {
        KeysetUnavailable = KeysetUnavailable,
    };
}

/// <summary>
/// What one circuit has already written to the audit ring about row reads: per store, database, relation
/// and kind of read, the signature of the last read recorded.
/// </summary>
/// <remarks>
/// <para>
/// <b>Keyed by where the rows are, not by their name.</b> <c>legacy.orders</c> in another store or in
/// another database of a multi-database store is other rows, so a read of it is a first contact of its
/// own - a key of the relation's name alone let the second one pass unrecorded.
/// </para>
/// <para>
/// <b>Bounded.</b> A circuit that visits more than <see cref="Capacity" /> relations forgets them all and
/// starts again, which can only ever record a read twice - never skip one.
/// </para>
/// </remarks>
internal sealed class TableRowAuditLedger
{
    /// <summary>How many keys the ledger holds before it forgets them all.</summary>
    internal const int Capacity = 512;

    private const char Separator = '\u001f';

    private readonly Dictionary<string, string> signatures = new(StringComparer.Ordinal);
    private readonly Lock gate = new();

    /// <summary>How many keys are remembered - for a test.</summary>
    internal int Count
    {
        get
        {
            lock (gate)
            {
                return signatures.Count;
            }
        }
    }

    /// <summary>The ledger key for one kind of read of one relation, in one database of one store.</summary>
    /// <param name="storeKey">The store's registration key.</param>
    /// <param name="databaseIdentity">The database's identity (<see cref="IStudioDatabase.Identity" />).</param>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    /// <param name="kind">Which kind of read: <c>rows</c> or <c>count</c>.</param>
    public static string Key(string storeKey, string databaseIdentity, string schema, string name, string kind) =>
        storeKey + Separator + databaseIdentity + Separator + schema + Separator + name + Separator + kind;

    /// <summary>
    /// Whether a read under <paramref name="key" /> with <paramref name="signature" /> is one to record - it
    /// is, unless the last one recorded under that key had the same signature - and remembers it if so.
    /// </summary>
    /// <param name="key">From <see cref="Key" />.</param>
    /// <param name="signature">The read's signature.</param>
    /// <param name="previous">The last signature recorded under the key, or <see langword="null" /> on a first contact.</param>
    public bool TryRecord(string key, string signature, out string? previous)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(signature);

        lock (gate)
        {
            if (signatures.TryGetValue(key, out previous) && string.Equals(previous, signature, StringComparison.Ordinal))
            {
                return false;
            }

            if (previous is null && signatures.Count >= Capacity)
            {
                signatures.Clear();
            }

            signatures[key] = signature;
            return true;
        }
    }
}
