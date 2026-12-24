using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;


using Npgsql;

using NpgsqlTypes;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Marten.Services.Query;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>
/// The outcome of turning a typed-in id into the CLR value its column expects.
/// </summary>
/// <remarks>
/// A failure here is an ordinary thing — somebody pasted half a GUID into the address bar — and the page
/// has to be able to say so. It is therefore a value and never an exception (plan §4.4).
/// </remarks>
/// <param name="Success">Whether the id parsed.</param>
/// <param name="Value">The value to bind, when it did.</param>
/// <param name="Error">Why it did not, phrased for the person who typed it.</param>
internal readonly record struct IdParseResult(bool Success, object? Value, string? Error)
{
    /// <summary>A parsed id.</summary>
    public static IdParseResult Ok(object value) => new(true, value, null);

    /// <summary>An id that could not be parsed against its column type.</summary>
    public static IdParseResult Failed(string error) => new(false, null, error);
}

/// <summary>
/// A document read the builder will not assemble because the request does not fit the collection.
/// </summary>
/// <remarks>
/// <para>
/// This is the difference between "the page asked for something this collection cannot do" —
/// <c>is:deleted</c> on a collection that is not soft-deleted, <c>tenant:</c> on a single-tenant one, an
/// <c>id:</c> that is not a GUID — and "the studio built a query wrong", which stays an ordinary
/// <see cref="ArgumentException"/>. Only the first kind belongs on screen beside the search box, and
/// <see cref="DocumentQueryBuilder.TryBuildList"/> is what turns it into a message rather than a stack
/// trace under a green badge.
/// </para>
/// <para>
/// It derives from <see cref="ArgumentException"/> so that nothing which already catches one changes
/// behaviour, and it is constructed <em>without</em> a parameter name on purpose: the framework appends
/// <c>(Parameter 'query')</c> to <see cref="Exception.Message"/>, and the name of a C# parameter is not
/// something to show the person who typed a search term.
/// </para>
/// </remarks>
internal sealed class DocumentQueryRefusedException(string message, bool isFilter = true) : ArgumentException(message), IStudioSentence
{
    /// <summary>
    /// Whether this is about the <em>filter</em> — a search term, a column or a sort key — rather than
    /// about paging.
    /// </summary>
    /// <remarks>
    /// The two belong in different places on screen. A filter this collection cannot answer is a chip in
    /// the parse strip, beside the terms that did parse; an offset past the studio's cap, or a cursor whose
    /// id does not fit the id column, is not something anybody typed into the search box, and putting it
    /// there would attach a red badge to a search that is perfectly good.
    /// </remarks>
    public bool IsFilter { get; } = isFilter;
}

/// <summary>Why a document read could not be built, and where the page should say so.</summary>
/// <param name="Message">The reason, phrased for the person who caused it.</param>
/// <param name="IsFilter">Whether it belongs in the parse strip rather than in the page's error region.</param>
internal readonly record struct DocumentQueryRefusal(string Message, bool IsFilter);

/// <summary>Whether a single-document read locks the row it reads.</summary>
internal enum DocumentRowLock
{
    /// <summary>A plain read. Every page uses this.</summary>
    None,

    /// <summary>
    /// <c>for update</c>: the row stays as it was read until the reading transaction ends. Only the
    /// write service uses this, and only inside the transaction that is about to write.
    /// </summary>
    ForUpdate,
}

/// <summary>Which optional columns a find probe's rows carry after the constant (<see cref="DocumentQueryBuilder.TryBuildFind" />).</summary>
/// <param name="Tenant">The conjoined collection's <c>tenant_id</c>.</param>
/// <param name="Type"><c>mt_doc_type</c>, the subclass discriminator.</param>
/// <param name="Deleted"><c>mt_deleted</c>.</param>
internal readonly record struct DocumentFindShape(bool Tenant, bool Type, bool Deleted);

/// <summary>
/// Builds the two document reads: the list and the single document. Every identifier is quoted, every
/// value is a parameter, and every sort key and column comes from the allow-list that
/// <see cref="DocumentColumn"/> is (AGENTS.md hard rule 4).
/// </summary>
/// <remarks>
/// <para>
/// <b>What is interpolated.</b> Quoted identifiers, and keywords the builder itself chooses (<c>desc</c>,
/// <c>nulls last</c>, the comparison operators, the casts). A JSON key is written into the SQL only for a member
/// the store's mapping declares, taken from Marten's own expression for it (<see cref="MartenMemberLocator"/>), never
/// from the search box's text, and only when it holds no quote, no backslash and no control character. Any other
/// JSON path travels as a <c>text[]</c> parameter to <c>#&gt;&gt;</c>, which is what makes a property called
/// <c>'); drop table</c> a property name rather than an incident.
/// </para>
/// <para>
/// <b>Why the id tiebreaker is mandatory.</b> <c>order by mt_last_modified desc</c> has no total order, so
/// two pages of a keyset walk can repeat a row and skip another. Every sort therefore ends in
/// <c>, id</c> and every cursor carries both halves.
/// </para>
/// <para>
/// <b>Errors.</b> A request the builder cannot honour — a sort key the table has no column for, an offset
/// past <see cref="MaxOffset"/>, <c>is:deleted</c> on a collection with no soft delete, a filter on a
/// malformed id — throws <see cref="DocumentQueryRefusedException"/>, which is an
/// <see cref="ArgumentException"/> carrying a message fit to render. Read paths call
/// <see cref="TryBuildList"/> and turn it into a chip beside the search box; a genuine programming error
/// (a column case the builder has no SQL for) stays a plain <see cref="ArgumentException"/>. The
/// single-document id is typed by a human and comes back as an <see cref="IdParseResult"/> instead.
/// </para>
/// </remarks>
internal static class DocumentQueryBuilder
{
    /// <summary>
    /// The largest offset the builder will emit. Beyond this Postgres is counting past ten thousand rows
    /// to throw them away, and the page must use the keyset cursor instead. The kit's documents page says the same number.
    /// </summary>
    public const int MaxOffset = DocumentLimits.MaxOffset;

    private const string Alias = DocumentTableInfo.SqlAlias;
    private const string AsAlias = " as " + Alias;

    private static readonly string DataRef = Alias + "." + SqlIdentifier.Quote(DocumentTableInfo.DataColumn);
    private static readonly string IdRef = Alias + "." + SqlIdentifier.Quote(DocumentTableInfo.IdColumn);

    /// <summary>
    /// Builds the document list query, or says why the collection cannot answer this request.
    /// </summary>
    /// <remarks>
    /// The <c>Try</c> form is what a page calls. A request that does not fit the collection is an ordinary
    /// thing — somebody typed <c>is:deleted</c> into a collection that is not soft-deleted — and it has to
    /// be a message beside the search box, in the same place as every other thing the parser could not do,
    /// rather than an exception thrown after the verdict strip has already been drawn green.
    /// </remarks>
    /// <param name="table">The collection.</param>
    /// <param name="query">The request.</param>
    /// <param name="command">The read, when it could be built.</param>
    /// <param name="refusal">Why it could not, and where the page should say so.</param>
    /// <param name="members">The members of the search the store's mapping declares, as Marten compares them, keyed by <see cref="MemberKey"/>; or <see langword="null"/>.</param>
    /// <param name="sortMember">The member a JSON-path sort orders by, as Marten compares it, or <see langword="null"/> for the JSON text.</param>
    public static bool TryBuildList(
        DocumentTableInfo table,
        DocumentListQuery query,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        out DocumentQueryRefusal refusal,
        IReadOnlyDictionary<string, SearchMember>? members = null,
        SortMember? sortMember = null)
    {
        try
        {
            command = BuildList(table, query, members, sortMember);
            refusal = default;
            return true;
        }
        catch (DocumentQueryRefusedException refused)
        {
            command = null;
            refusal = new DocumentQueryRefusal(refused.Message, refused.IsFilter);
            return false;
        }
    }

    /// <summary>Builds the document list query.</summary>
    /// <exception cref="DocumentQueryRefusedException">
    /// The request does not fit the collection. Prefer <see cref="TryBuildList"/> on a read path.
    /// </exception>
    public static NpgsqlCommand BuildList(
        DocumentTableInfo table,
        DocumentListQuery query,
        IReadOnlyDictionary<string, SearchMember>? members = null,
        SortMember? sortMember = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(query);

        if (query.Offset < 0)
        {
            throw new DocumentQueryRefusedException("An offset cannot be negative.", isFilter: false);
        }

        if (query.Offset > MaxOffset)
        {
            throw new DocumentQueryRefusedException(
                $"An offset of {query.Offset.ToString(CultureInfo.InvariantCulture)} is past the " +
                $"{MaxOffset.ToString(CultureInfo.InvariantCulture)} the studio will page to. Use the keyset cursor.",
                isFilter: false);
        }

        var command = NewCommand(query.CommandTimeoutSeconds);

        try
        {
            var builder = new ParameterBuilder(command);
            var sql = new StringBuilder();

            AppendListSelect(sql, table, query, builder);

            sql.Append("from ").Append(table.QualifiedName).Append(AsAlias).Append('\n');

            AppendWhere(sql, table, query, builder, members);
            AppendOrderAndPaging(sql, table, query, builder, sortMember);

            command.CommandText = sql.ToString();
            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Builds the single-document read. Returns <see langword="false"/> with a message when the id does not
    /// parse against its column type, which is a thing a link can say and not a thing to throw about.
    /// </summary>
    /// <remarks>
    /// The single read has no soft-delete predicate, deliberately: a document page reached by a link has
    /// to be able to show a deleted row (and to undelete it), and the tri-state that hides them belongs
    /// to the list.
    /// </remarks>
    public static bool TryBuildSingle(
        DocumentTableInfo table,
        string rawId,
        string? tenantId,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        [NotNullWhen(false)] out string? error) =>
        TryBuildSingle(table, rawId, tenantId, DocumentRowLock.None, out command, out error);

    /// <summary>
    /// The same read, with the option of taking a row lock — which is what makes a write's concurrency
    /// check an actual check rather than a hopeful one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="DocumentRowLock.ForUpdate"/> appends <c>for update</c>, so the row the studio just read
    /// the version of cannot be changed by anybody else until the transaction that read it ends. Without
    /// it, read committed lets another session commit between the studio's version check and its upsert,
    /// and the studio overwrites an edit it told the user about — the lost update this check exists to
    /// prevent.
    /// </para>
    /// <para>
    /// Only ever used inside a Marten session's own transaction. A <c>for update</c> outside one takes a
    /// lock and drops it on the next statement, which costs a lock and buys nothing.
    /// </para>
    /// </remarks>
    public static bool TryBuildSingle(
        DocumentTableInfo table,
        string rawId,
        string? tenantId,
        DocumentRowLock rowLock,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        [NotNullWhen(false)] out string? error) =>
        TryBuildSingle(table, rawId, tenantId, rowLock, 0, out command, out error);

    /// <summary>
    /// The single-document read, with a row lock and a command timeout.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A conjoined collection read with no tenant in scope is made deterministic here.</b> The same id
    /// exists once per tenant on such a table, so <c>where id = @id</c> alone matches several rows and the
    /// reader takes whichever one Postgres happened to return — which means the same link shows a different
    /// tenant's document on different days, and, with <see cref="DocumentRowLock.ForUpdate"/>, locks a row
    /// nobody named. The read is therefore ordered by <c>tenant_id</c> and limited to one row, and the SQL
    /// says so in a comment, because the "Show SQL" disclosure is where that has to be visible.
    /// </para>
    /// </remarks>
    /// <param name="table">The collection.</param>
    /// <param name="rawId">The id as typed.</param>
    /// <param name="tenantId">The tenant in scope, or <see langword="null"/> for all of them.</param>
    /// <param name="rowLock">Whether to take a row lock.</param>
    /// <param name="commandTimeoutSeconds">The command timeout; zero leaves Npgsql's own default.</param>
    /// <param name="command">The read, when the id parsed.</param>
    /// <param name="error">Why it did not, otherwise.</param>
    public static bool TryBuildSingle(
        DocumentTableInfo table,
        string rawId,
        string? tenantId,
        DocumentRowLock rowLock,
        int commandTimeoutSeconds,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(table);

        var parsed = ParseId(table.IdColumnType, rawId);

        if (!parsed.Success)
        {
            command = null;
            error = parsed.Error ?? "That id cannot be used against this collection.";
            return false;
        }

        var built = NewCommand(commandTimeoutSeconds);

        try
        {
            var builder = new ParameterBuilder(built);
            var sql = new StringBuilder();

            sql.Append("select ").Append(DataRef).Append("::text as data,\n");
            sql.Append("       octet_length(").Append(DataRef).Append("::text) as data_bytes");

            foreach (var metadata in table.MetadataColumns)
            {
                sql.Append(",\n       ").Append(Column(metadata.ColumnName));
            }

            // The duplicated columns as well as the metadata, which plan §3.2's "duplicated-field agreement
            // dots" need: the detail page compares each column with the value inside the JSON and shows
            // where the two have drifted, which it cannot do without reading both.
            foreach (var duplicated in table.DuplicatedColumns)
            {
                sql.Append(",\n       ").Append(Column(duplicated.ColumnName));
            }

            sql.Append('\n');
            sql.Append("from ").Append(table.QualifiedName).Append(AsAlias).Append('\n');
            sql.Append("where ").Append(IdRef).Append(" = ")
                .Append(builder.Add(DocumentIdColumnTypes.DbType(table.IdColumnType), parsed.Value!, "id"))
                .Append('\n');

            AppendTenantFilter(sql, table, tenantId, builder);

            if (tenantId is null && table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined &&
                table.MetadataColumnName(DocumentMetadataColumn.TenantId) is { } tenantColumn)
            {
                sql.Append("-- conjoined, and no tenant is in scope: this id exists once per tenant, so the\n");
                sql.Append("-- first by tenant_id is read rather than whichever row came back first\n");
                sql.Append("order by ").Append(Column(tenantColumn)).Append('\n');
                sql.Append("limit 1\n");
            }

            if (rowLock == DocumentRowLock.ForUpdate)
            {
                sql.Append("for update\n");
            }

            built.CommandText = sql.ToString();
            command = built;
            error = null;
            return true;
        }
        catch
        {
            built.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Builds the many-document read: one <c>id = any(@ids)</c> statement instead of one statement per id.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>No <c>data</c> column.</b> The only caller is the bulk delete, which needs to know which of the
    /// requested ids are actually there and — for a hierarchy — what each row's <c>mt_doc_type</c> says;
    /// it does not need the documents. Selecting five hundred JSON bodies to throw them all away is the
    /// difference between a bulk delete that is one cheap index scan and one that moves megabytes.
    /// </para>
    /// <para>
    /// <b>The array parameter is typed from <see cref="DocumentTableInfo.IdColumnType"/></b>, so the
    /// comparison is <c>uuid = any(uuid[])</c> and can use the primary key. The one exception is a column
    /// the studio could not identify — a domain, a <c>citext</c>, an enum — where there is no array type
    /// to send: those compare <c>id::text = any(text[])</c>, which is correct but cannot use the index.
    /// </para>
    /// <para>
    /// Ids that do not parse against the column type are not an error for the whole batch:
    /// <paramref name="idErrors"/> carries one entry per requested id, and the caller reports that id as
    /// refused while the rest of the batch goes ahead. The method returns <see langword="false"/> only
    /// when <em>no</em> id parsed, because then there is nothing to read.
    /// </para>
    /// </remarks>
    /// <param name="table">The table to read.</param>
    /// <param name="rawIds">The ids as they arrived, in the order the caller wants them answered.</param>
    /// <param name="tenantId">The tenant in scope, when the collection is conjoined.</param>
    /// <param name="command">The read, when at least one id parsed.</param>
    /// <param name="idErrors">
    /// One entry per requested id: <see langword="null"/> when it parsed, the reason when it did not.
    /// Always the same length as <paramref name="rawIds"/>, whatever the method returns.
    /// </param>
    public static bool TryBuildMany(
        DocumentTableInfo table,
        IReadOnlyList<string> rawIds,
        string? tenantId,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        out IReadOnlyList<string?> idErrors) =>
        TryBuildMany(table, rawIds, tenantId, 0, out command, out idErrors);

    /// <summary>The many-document read, with a command timeout.</summary>
    /// <param name="table">The table to read.</param>
    /// <param name="rawIds">The ids as they arrived, in the order the caller wants them answered.</param>
    /// <param name="tenantId">The tenant in scope, when the collection is conjoined.</param>
    /// <param name="commandTimeoutSeconds">The command timeout; zero leaves Npgsql's own default.</param>
    /// <param name="command">The read, when at least one id parsed.</param>
    /// <param name="idErrors">One entry per requested id: <see langword="null"/> when it parsed.</param>
    public static bool TryBuildMany(
        DocumentTableInfo table,
        IReadOnlyList<string> rawIds,
        string? tenantId,
        int commandTimeoutSeconds,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        out IReadOnlyList<string?> idErrors)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(rawIds);

        var errors = new string?[rawIds.Count];
        List<object> parsed = [];

        for (var i = 0; i < rawIds.Count; i++)
        {
            var result = ParseId(table.IdColumnType, rawIds[i]);

            if (result.Success)
            {
                parsed.Add(result.Value!);
            }
            else
            {
                errors[i] = result.Error ?? "That id cannot be used against this collection.";
            }
        }

        idErrors = errors;

        if (parsed.Count == 0)
        {
            command = null;
            return false;
        }

        var built = NewCommand(commandTimeoutSeconds);

        try
        {
            var builder = new ParameterBuilder(built);
            var sql = new StringBuilder();

            sql.Append("select ").Append(IdRef);

            foreach (var metadata in table.MetadataColumns)
            {
                sql.Append(",\n       ").Append(Column(metadata.ColumnName));
            }

            sql.Append('\n');
            sql.Append("from ").Append(table.QualifiedName).Append(AsAlias).Append('\n');
            sql.Append("where ").Append(IdRef);

            if (table.IdColumnType == DocumentIdColumnType.Unknown)
            {
                sql.Append("::text");
            }

            sql.Append(" = any(")
                .Append(builder.Add(IdArrayDbType(table.IdColumnType), IdArray(table.IdColumnType, parsed), "ids"))
                .Append(")\n");

            AppendTenantFilter(sql, table, tenantId, builder);

            built.CommandText = sql.ToString();
            command = built;
            return true;
        }
        catch
        {
            built.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Builds the cheapest possible "is this id in this collection" read: <c>select 1 … limit 1</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately not a one-row <see cref="BuildList"/>. The list's select is
    /// <c>octet_length(data::text)</c> on every row it touches, which detoasts and decompresses the whole
    /// document — so probing twenty-five collections for an id, or checking a related document's existence,
    /// moved megabytes to answer a yes/no question. This reads no column of the row at all and stops at the
    /// first match.
    /// </para>
    /// <para>
    /// Soft-deleted rows count as present: the detail page links to them, and "the row you are pointing at
    /// has been deleted" is a different and more useful answer than "there is nothing there".
    /// </para>
    /// </remarks>
    /// <param name="table">The collection to probe.</param>
    /// <param name="rawId">The id as typed.</param>
    /// <param name="tenantId">The tenant in scope, when the collection is conjoined.</param>
    /// <param name="commandTimeoutSeconds">The command timeout; zero leaves Npgsql's own default.</param>
    /// <param name="command">The probe, when the id parsed against this collection's id column.</param>
    public static bool TryBuildExists(
        DocumentTableInfo table,
        string rawId,
        string? tenantId,
        int commandTimeoutSeconds,
        [NotNullWhen(true)] out NpgsqlCommand? command)
    {
        ArgumentNullException.ThrowIfNull(table);

        var parsed = ParseId(table.IdColumnType, rawId);

        if (!parsed.Success)
        {
            command = null;
            return false;
        }

        var built = NewCommand(commandTimeoutSeconds);

        try
        {
            var builder = new ParameterBuilder(built);
            var sql = new StringBuilder();

            sql.Append("select 1\n");
            sql.Append("from ").Append(table.QualifiedName).Append(AsAlias).Append('\n');
            sql.Append("where ").Append(IdRef).Append(" = ")
                .Append(builder.Add(DocumentIdColumnTypes.DbType(table.IdColumnType), parsed.Value!, "id"))
                .Append('\n');

            AppendTenantFilter(sql, table, tenantId, builder);

            sql.Append("limit 1");

            built.CommandText = sql.ToString();
            command = built;
            return true;
        }
        catch
        {
            built.Dispose();
            throw;
        }
    }

    /// <summary>The most rows one find probe reads: a hit names at most five tenants, and one more shows there are others.</summary>
    public const int FindLimit = 21;

    /// <summary>
    /// The find probe (1.2): which rows of a collection have this id, with the tenant, the subclass discriminator and the soft-delete
    /// flag of each - <c>select 1[, tenant_id][, mt_doc_type][, mt_deleted] from &lt;table&gt; where id = @id [and tenant_id = @tenant]
    /// limit 21</c>. Each optional column is selected only when the physical table has it (hard rule 10); the tenant predicate is
    /// <see cref="TryBuildExists" />'s own; the id is a parameter.
    /// </summary>
    /// <param name="table">The collection to probe.</param>
    /// <param name="rawId">The id as typed.</param>
    /// <param name="tenantId">The tenant in scope, when the collection is conjoined.</param>
    /// <param name="tenants">
    /// With no tenant in scope, the only tenants a conjoined collection is read for (<c>tenant_id = any(@tenants)</c>), so that rows of
    /// tenants the visitor may not address cannot fill the row limit; <see langword="null" /> reads them all.
    /// </param>
    /// <param name="commandTimeoutSeconds">The command timeout; zero leaves Npgsql's own default.</param>
    /// <param name="command">The probe, when the id parsed against this collection's id column.</param>
    /// <param name="shape">Which of the optional columns follow the constant in each row, in that order.</param>
    public static bool TryBuildFind(
        DocumentTableInfo table,
        string rawId,
        string? tenantId,
        IReadOnlyList<string>? tenants,
        int commandTimeoutSeconds,
        [NotNullWhen(true)] out NpgsqlCommand? command,
        out DocumentFindShape shape)
    {
        ArgumentNullException.ThrowIfNull(table);

        var parsed = ParseId(table.IdColumnType, rawId);
        shape = default;

        if (!parsed.Success)
        {
            command = null;
            return false;
        }

        string? tenantColumn = table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined
            ? table.MetadataColumnName(DocumentMetadataColumn.TenantId)
            : null;
        string? typeColumn = table.MetadataColumnName(DocumentMetadataColumn.DocumentType);
        string? deletedColumn = table.MetadataColumnName(DocumentMetadataColumn.IsSoftDeleted);

        shape = new DocumentFindShape(tenantColumn is not null, typeColumn is not null, deletedColumn is not null);

        var built = NewCommand(commandTimeoutSeconds);

        try
        {
            var builder = new ParameterBuilder(built);
            var sql = new StringBuilder("select 1");

            if (tenantColumn is not null)
            {
                sql.Append(", ").Append(Column(tenantColumn));
            }

            if (typeColumn is not null)
            {
                sql.Append(", ").Append(Column(typeColumn));
            }

            if (deletedColumn is not null)
            {
                sql.Append(", ").Append(Column(deletedColumn));
            }

            sql.Append('\n');
            sql.Append("from ").Append(table.QualifiedName).Append(AsAlias).Append('\n');
            sql.Append("where ").Append(IdRef).Append(" = ")
                .Append(builder.Add(DocumentIdColumnTypes.DbType(table.IdColumnType), parsed.Value!, "id"))
                .Append('\n');

            AppendTenantFilter(sql, table, tenantId, builder);

            if (tenantId is null && tenants is not null && tenantColumn is not null)
            {
                sql.Append("  and ").Append(Column(tenantColumn)).Append(" = any(")
                    .Append(builder.Add(NpgsqlDbType.Array | NpgsqlDbType.Varchar, tenants.ToArray(), "tenants")).Append(")\n");
            }

            sql.Append("limit ").Append(FindLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));

            built.CommandText = sql.ToString();
            command = built;
            return true;
        }
        catch
        {
            built.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A command with the studio's timeout on it, which is the one property every read here must set.
    /// </summary>
    /// <remarks>
    /// Npgsql's own default is thirty seconds and is not the studio's <c>QueryTimeout</c>; a command that
    /// forgot to set it is a read that outlives the option the host configured to bound it. Zero means
    /// "leave Npgsql's default", for the callers that set the timeout themselves after building.
    /// </remarks>
    internal static NpgsqlCommand NewCommand(int commandTimeoutSeconds)
    {
        var command = new NpgsqlCommand();

        if (commandTimeoutSeconds > 0)
        {
            command.CommandTimeout = commandTimeoutSeconds;
        }

        return command;
    }

    /// <summary>
    /// Builds the statement that caps how long the next statement in this transaction will wait for a row
    /// lock.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>set_config(…, true)</c> rather than <c>SET LOCAL</c> because the third argument is what makes it
    /// local to the transaction <em>and</em> because a <c>SET</c> takes a literal, not a parameter — and
    /// the one rule this file has is that values are parameters (AGENTS.md hard rule 4).
    /// </para>
    /// <para>
    /// Without it a save that meets a row somebody else is holding waits for as long as the other
    /// transaction lives, which from a browser looks exactly like the studio having hung. With it, the
    /// wait ends in <c>55P03</c> and the write service can say "somebody else is editing this" — an
    /// answer instead of a spinner.
    /// </para>
    /// </remarks>
    /// <param name="timeout">How long to wait. Rounded up to whole milliseconds, and at least one.</param>
    public static NpgsqlCommand BuildLockTimeout(TimeSpan timeout)
    {
        var milliseconds = (int) Math.Clamp(Math.Ceiling(timeout.TotalMilliseconds), 1d, int.MaxValue);
        var command = new NpgsqlCommand();

        try
        {
            var builder = new ParameterBuilder(command);

            command.CommandText = "select set_config('lock_timeout', " +
                builder.Add(NpgsqlDbType.Text, milliseconds.ToString(CultureInfo.InvariantCulture), "lockTimeout") +
                ", true)";

            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Builds the statement that caps how long the next statement in this transaction may run.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same <c>set_config(…, true)</c> shape as <see cref="BuildLockTimeout"/>, and for the same two
    /// reasons: the third argument is what makes it local to the transaction, and a <c>SET</c> takes a
    /// literal where this file's one rule is that values are parameters.
    /// </para>
    /// <para>
    /// <b>Why a server-side timeout rather than <see cref="NpgsqlCommand.CommandTimeout"/>.</b> Npgsql's
    /// timeout gives up on the client and issues a cancellation request, which surfaces as an exception
    /// about the socket; Postgres' own <c>statement_timeout</c> ends the query with <c>57014</c> and a
    /// message, which is the difference between a region that can say "this collection is too large to
    /// scan" and one that can only say something went wrong. Callers set both — the client one a little
    /// longer, so the server's is what fires.
    /// </para>
    /// <para>
    /// <c>0ms</c> means <em>disabled</em> to Postgres, so a caller asking for less than a millisecond
    /// means "immediately" and gets one millisecond rather than no timeout at all.
    /// </para>
    /// </remarks>
    /// <param name="timeout">How long a statement may run. Rounded up to whole milliseconds, at least one.</param>
    public static NpgsqlCommand BuildStatementTimeout(TimeSpan timeout)
    {
        var milliseconds = (int) Math.Clamp(Math.Ceiling(timeout.TotalMilliseconds), 1d, int.MaxValue);
        var command = new NpgsqlCommand();

        try
        {
            var builder = new ParameterBuilder(command);

            command.CommandText = "select set_config('statement_timeout', " +
                builder.Add(NpgsqlDbType.Text, milliseconds.ToString(CultureInfo.InvariantCulture), "statementTimeout") +
                ", true)";

            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Parses an id against the type of the column it will be compared with — the column type, not the CLR
    /// <c>IdType</c>, so strong-typed ids, <c>UseIdentityKey</c> and F# unions all work without unwrapping.
    /// </summary>
    public static IdParseResult ParseId(DocumentIdColumnType columnType, string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return IdParseResult.Failed("An id is required.");
        }

        var trimmed = rawId.Trim();

        switch (columnType)
        {
            case DocumentIdColumnType.Uuid:
                return Guid.TryParse(trimmed, CultureInfo.InvariantCulture, out var guid)
                    ? IdParseResult.Ok(guid)
                    : IdParseResult.Failed($"'{StudioLogValue.Cap(trimmed)}' is not a GUID, and this collection's id column is uuid.");

            case DocumentIdColumnType.Int4:
                return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
                    ? IdParseResult.Ok(i)
                    : IdParseResult.Failed($"'{StudioLogValue.Cap(trimmed)}' is not a 32-bit integer, and this collection's id column is int4.");

            case DocumentIdColumnType.Int8:
                return long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)
                    ? IdParseResult.Ok(l)
                    : IdParseResult.Failed($"'{StudioLogValue.Cap(trimmed)}' is not a 64-bit integer, and this collection's id column is int8.");

            default:
                // text, varchar and anything the studio could not identify: the id is whatever was typed,
                // and Postgres decides whether it fits.
                return IdParseResult.Ok(trimmed);
        }
    }

    private static void AppendListSelect(
        StringBuilder sql,
        DocumentTableInfo table,
        DocumentListQuery query,
        ParameterBuilder builder)
    {
        var maxInline = builder.Add(NpgsqlDbType.Integer, Math.Max(query.MaxInlineValueBytes, 0), "maxInline");

        sql.Append("select ").Append(IdRef).Append(",\n");
        sql.Append("       case when octet_length(").Append(DataRef).Append("::text) <= ").Append(maxInline)
            .Append(" then ").Append(DataRef).Append("::text end as data,\n");
        sql.Append("       octet_length(").Append(DataRef).Append("::text) as data_bytes");

        var jsonColumn = 0;

        foreach (var column in SelectedColumns(table, query))
        {
            switch (column)
            {
                case DocumentColumn.Id:
                    // Already the first column of every list.
                    break;

                case DocumentColumn.Metadata metadata:
                    sql.Append(",\n       ").Append(Column(MetadataColumnName(table, metadata.Column)));
                    break;

                case DocumentColumn.Duplicated duplicated:
                    sql.Append(",\n       ").Append(Column(DuplicatedColumnName(table, duplicated.ColumnName)));
                    break;

                case DocumentColumn.JsonPath path:
                    sql.Append(",\n       (").Append(DataRef).Append(" #>> ").Append(JsonPathParameter(builder, path.Path))
                        .Append(") as json_").Append(jsonColumn.ToString(CultureInfo.InvariantCulture));
                    jsonColumn++;
                    break;

                default:
                    throw new ArgumentException($"{column.GetType().Name} is not a column the studio can select.", nameof(query));
            }
        }

        sql.Append('\n');
    }

    private static IEnumerable<DocumentColumn> SelectedColumns(DocumentTableInfo table, DocumentListQuery query)
    {
        // `null`, not "empty". An empty list is a caller saying "the id and nothing else", which is a
        // real answer for a table whose every other column the page chose not to show; the two were the
        // same value until it became reachable, and the select list then carried columns the grid never
        // rendered. See DocumentListQuery.Columns.
        if (query.Columns is { } chosen)
        {
            return chosen;
        }

        // No preference: every metadata column the store kept, and every duplicated field.
        List<DocumentColumn> columns = [];

        foreach (var metadata in table.MetadataColumns)
        {
            columns.Add(new DocumentColumn.Metadata(metadata.Column));
        }

        foreach (var duplicated in table.DuplicatedColumns)
        {
            columns.Add(new DocumentColumn.Duplicated(duplicated.ColumnName));
        }

        return columns;
    }

    private static void AppendWhere(
        StringBuilder sql,
        DocumentTableInfo table,
        DocumentListQuery query,
        ParameterBuilder builder,
        IReadOnlyDictionary<string, SearchMember>? members)
    {
        // `where 1 = 1` so that every filter below is an `and`, and the shape of the SQL does not change
        // with the number of terms - which is what makes the "Show SQL" disclosure readable.
        sql.Append("where 1 = 1\n");

        AppendTenantFilter(sql, table, query.TenantId, builder);

        // An explicit `is:deleted` in the search wins over the tri-state. Emitting both would produce
        // `mt_deleted = false and mt_deleted = true`, which is a page that is always empty and never says
        // why - and the search box is the more specific of the two things the user touched.
        var statedExplicitly = false;

        foreach (var predicate in query.Predicates)
        {
            statedExplicitly |= predicate is DocumentPredicate.IsDeleted;
        }

        if (!table.SoftDeleteEnabled && query.IncludeDeleted == DeletedFilter.Only)
        {
            throw new DocumentQueryRefusedException(
                $"'{table.Alias}' is not soft-deleted, so it has no deleted documents to show.");
        }

        if (table.SoftDeleteEnabled && !statedExplicitly)
        {
            var deleted = MetadataColumnName(table, DocumentMetadataColumn.IsSoftDeleted);

            switch (query.IncludeDeleted)
            {
                case DeletedFilter.Exclude:
                    sql.Append("  and ").Append(Column(deleted)).Append(" = false\n");
                    break;
                case DeletedFilter.Only:
                    sql.Append("  and ").Append(Column(deleted)).Append(" = true\n");
                    break;
                default:
                    break;
            }
        }

        foreach (var predicate in query.Predicates)
        {
            sql.Append("  and ").Append(Predicate(table, predicate, builder, members)).Append('\n');
        }
    }

    private static void AppendTenantFilter(
        StringBuilder sql,
        DocumentTableInfo table,
        string? tenantId,
        ParameterBuilder builder)
    {
        // A single-tenant collection is not filtered by the scope's tenant: there is nothing to filter on,
        // and refusing to show it would hide a collection that is genuinely shared.
        if (tenantId is null || table.TenancyStyle != JasperFx.MultiTenancy.TenancyStyle.Conjoined)
        {
            return;
        }

        var column = MetadataColumnName(table, DocumentMetadataColumn.TenantId);

        sql.Append("  and ").Append(Column(column)).Append(" = ")
            .Append(builder.Add(NpgsqlDbType.Varchar, tenantId, "tenant")).Append('\n');
    }

    private static void AppendOrderAndPaging(
        StringBuilder sql,
        DocumentTableInfo table,
        DocumentListQuery query,
        ParameterBuilder builder,
        SortMember? sortMember)
    {
        var descending = query.Direction == SortDirection.Descending;
        var sortIsId = query.Sort is DocumentColumn.Id;
        var typed = sortMember is not null && query.Sort is DocumentColumn.JsonPath ? sortMember : null;
        var sortExpression = sortIsId
            ? IdRef
            : typed is not null ? typed.Locator.Sql(typed.UseFunction) : SortExpression(table, query.Sort, builder);

        var nullsFirst = SortsNullsFirst(table, query.Sort, query.Direction);

        if (query.Cursor is { } cursor)
        {
            sql.Append("  and ").Append(Keyset(table, query, cursor, sortExpression, sortIsId, descending, nullsFirst, builder, typed))
                .Append('\n');
        }

        sql.Append("order by ").Append(sortExpression);

        if (descending)
        {
            sql.Append(" desc");
        }

        if (!sortIsId)
        {
            // A descending order that puts a NULL first is the one a default b-tree index (ASC NULLS LAST) serves read backwards;
            // `desc nulls last` is served by no index Marten declares (REVIEW-PL-7 F1).
            sql.Append(nullsFirst ? ", " : " nulls last, ").Append(IdRef);
        }

        sql.Append('\n');
        sql.Append("limit ").Append(builder.Add(
            NpgsqlDbType.Integer, Math.Clamp(query.PageSize, 1, DocumentListQuery.MaxRows), "limit"));

        if (query.Cursor is null)
        {
            sql.Append(" offset ").Append(builder.Add(NpgsqlDbType.Integer, query.Offset, "offset"));
        }
    }

    private static string Keyset(
        DocumentTableInfo table,
        DocumentListQuery query,
        DocumentKeysetCursor cursor,
        string sortExpression,
        bool sortIsId,
        bool descending,
        bool nullsFirst,
        ParameterBuilder builder,
        SortMember? typed)
    {
        var lastId = ParseId(table.IdColumnType, cursor.LastId);

        if (!lastId.Success)
        {
            throw new DocumentQueryRefusedException(
                $"The page cursor's id is not usable: {lastId.Error}", isFilter: false);
        }

        var idParameter = builder.Add(DocumentIdColumnTypes.DbType(table.IdColumnType), lastId.Value!, "i");
        var after = descending ? "<" : ">";

        if (sortIsId)
        {
            return sortExpression + " " + after + " " + idParameter;
        }

        // The sort column may be null, and `(a, b) > (x, y)` is null the moment a is - which would drop
        // every null-sorted row out of the walk instead of putting it at the end where `nulls last` says it
        // goes. So the comparison is written out, in the one form that matches the order it pages through.
        if (cursor.SortValue is null)
        {
            // Under `nullsFirst` the NULL group comes first, by id, and every value follows it.
            return nullsFirst
                ? "((" + sortExpression + " is null and " + IdRef + " > " + idParameter + ") or " + sortExpression + " is not null)"
                : "(" + sortExpression + " is null and " + IdRef + " > " + idParameter + ")";
        }

        var sortParameter = builder.Add(
            SortDbType(table, query.Sort),
            ConvertCursorValue(table, query.Sort, cursor.SortValue),
            "k");

        // A typed sort compares with the cursor's JSON text read the way the sort expression reads the member: the same function on both sides, so the
        // keyset agrees with the order bit for bit.
        var bound = typed is null ? sortParameter : typed.Locator.Apply(sortParameter, typed.UseFunction);

        if (nullsFirst)
        {
            // The NULL group is already behind the cursor, and the values are walked descending, `id` ascending on ties.
            return "(" + sortExpression + " < " + bound +
                   " or (" + sortExpression + " = " + bound + " and " + IdRef + " > " + idParameter + "))";
        }

        return "(" + sortExpression + " " + after + " " + bound +
               " or " + sortExpression + " is null" +
               " or (" + sortExpression + " = " + bound + " and " + IdRef + " > " + idParameter + "))";
    }

    /// <summary>
    /// Whether a descending sort by <paramref name="sort" /> is written with the NULLs first (<c>order by col desc, id</c>), the order a
    /// default b-tree index (<c>ASC NULLS LAST</c>) serves read backwards (REVIEW-PL-7 F1). That is so where the column never holds a NULL
    /// - the catalog says <c>NOT NULL</c> - or holds one only in a row Marten did not write: <c>mt_last_modified</c> and <c>mt_created_at</c>,
    /// which Marten fills on every write. Any other column, the id and every JSON member keep <c>nulls last</c>. Ascending is never.
    /// </summary>
    /// <param name="table">The collection.</param>
    /// <param name="sort">The column sorted by.</param>
    /// <param name="direction">The sort's direction.</param>
    internal static bool SortsNullsFirst(DocumentTableInfo table, DocumentColumn sort, SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (direction != SortDirection.Descending)
        {
            return false;
        }

        switch (sort)
        {
            case DocumentColumn.Metadata { Column: DocumentMetadataColumn.LastModified or DocumentMetadataColumn.CreatedAt }:
                return true;
            case DocumentColumn.Metadata metadata:
                foreach (var column in table.MetadataColumns)
                {
                    if (column.Column == metadata.Column)
                    {
                        return column.NotNull;
                    }
                }

                return false;
            case DocumentColumn.Duplicated duplicated:
                foreach (var column in table.DuplicatedColumns)
                {
                    if (string.Equals(column.ColumnName, duplicated.ColumnName, StringComparison.Ordinal))
                    {
                        return column.NotNull;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static string Predicate(DocumentTableInfo table, DocumentPredicate predicate, ParameterBuilder builder, IReadOnlyDictionary<string, SearchMember>? members)
    {
        switch (predicate)
        {
            case DocumentPredicate.IdEquals id:
            {
                var parsed = ParseId(table.IdColumnType, id.Id);

                if (!parsed.Success)
                {
                    throw new DocumentQueryRefusedException(
                        parsed.Error ?? "That id cannot be used against this collection.");
                }

                return IdRef + " = " + builder.Add(DocumentIdColumnTypes.DbType(table.IdColumnType), parsed.Value!);
            }

            case DocumentPredicate.Tenant tenant:
            {
                if (table.TenancyStyle != JasperFx.MultiTenancy.TenancyStyle.Conjoined)
                {
                    throw new DocumentQueryRefusedException(
                        $"'{table.Alias}' is not conjoined-tenanted, so it has no tenant_id to filter on.");
                }

                return Column(MetadataColumnName(table, DocumentMetadataColumn.TenantId)) + " = " +
                       builder.Add(NpgsqlDbType.Varchar, tenant.TenantId);
            }

            case DocumentPredicate.IsDeleted deleted:
            {
                if (!table.SoftDeleteEnabled)
                {
                    throw new DocumentQueryRefusedException(
                        $"'{table.Alias}' is not soft-deleted, so it has no mt_deleted column to filter on.");
                }

                return Column(MetadataColumnName(table, DocumentMetadataColumn.IsSoftDeleted)) + " = " +
                       builder.Add(NpgsqlDbType.Boolean, deleted.Value);
            }

            case DocumentPredicate.SubclassIs subclass:
            {
                var column = table.MetadataColumnName(DocumentMetadataColumn.DocumentType)
                    ?? throw new DocumentQueryRefusedException(
                        $"'{table.Alias}' is not a hierarchy, so it has no mt_doc_type column to filter on.");

                // Marten writes the discriminator lower-cased, and compares it the same way.
                return Column(column) + " = " +
                       builder.Add(NpgsqlDbType.Varchar, subclass.Alias.ToLowerInvariant());
            }

            case DocumentPredicate.Contains contains:
                return DataRef + " @> " + builder.Add(NpgsqlDbType.Text, contains.Json) + "::jsonb";

            case DocumentPredicate.FreeText free:
                return DataRef + "::text ilike " + builder.Add(NpgsqlDbType.Text, LikePattern(free.Text));

            case DocumentPredicate.FieldLike like:
            {
                var duplicated = table.FindDuplicated(like.Path);
                var target = duplicated is not null && IsTextual(duplicated.DbType)
                    ? Column(duplicated.ColumnName)
                    : duplicated is null && Member(members, like.Path) is { } likeMember
                        ? likeMember.Locator.Chain()
                        : "(" + DataRef + " #>> " + JsonPathParameter(builder, like.Path) + ")";

                return target + " ilike " + builder.Add(NpgsqlDbType.Text, LikePattern(like.Text));
            }

            case DocumentPredicate.FieldCompare compare:
                return Comparison(table, compare, builder, members);

            default:
                throw new ArgumentException(
                    $"{predicate.GetType().Name} is not a predicate the studio can build SQL for.", nameof(predicate));
        }
    }

    /// <summary>
    /// The terms whose text form reads a stored value as a type (<c>::numeric</c>, <c>::timestamptz</c>, <c>::boolean</c>), in order: what
    /// <see cref="Comparison" /> writes with no <c>members</c>, which is the statement a page answers when a stored value does not convert. A term a
    /// duplicated column or a metadata column answers is not one, as there.
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="predicates">The search's terms.</param>
    internal static IReadOnlyList<DocumentPredicate.FieldCompare> CastingTerms(DocumentTableInfo table, IReadOnlyList<DocumentPredicate> predicates)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(predicates);

        List<DocumentPredicate.FieldCompare> terms = [];

        foreach (DocumentPredicate predicate in predicates)
        {
            if (predicate is DocumentPredicate.FieldCompare { Value: SearchValue.Number or SearchValue.Timestamp or SearchValue.Boolean } compare
                && !(table.FindDuplicated(compare.Path) is { } column && TryConvert(column.DbType, compare.Value, out _)))
            {
                terms.Add(compare);
            }
        }

        return terms;
    }

    private static string Comparison(
        DocumentTableInfo table,
        DocumentPredicate.FieldCompare compare,
        ParameterBuilder builder,
        IReadOnlyDictionary<string, SearchMember>? members)
    {
        var duplicated = table.FindDuplicated(compare.Path);
        var member = duplicated is null ? Member(members, compare.Path) : null;

        // A member the store's mapping declares is compared as Marten compares it, which is what a computed index on it starts with. A value that is
        // not of the member's type falls back to the JSON path below, as a duplicated column's does.
        if (member is not null)
        {
            var operand = member.Locator.Sql(member.UseFunction);

            if (compare.Value is SearchValue.Null)
            {
                return operand + (compare.Operator == ComparisonOperator.NotEqual ? " is not null" : " is null");
            }

            if (MemberValue(member, compare.Value) is { } memberValue)
            {
                return operand + " " + Operator(compare.Operator) + " " + builder.Add(member.Locator.DbType, memberValue);
            }
        }

        if (compare.Value is SearchValue.Null)
        {
            var nullTarget = duplicated is not null
                ? Column(duplicated.ColumnName)
                : "(" + DataRef + " #>> " + JsonPathParameter(builder, compare.Path) + ")";

            return nullTarget + (compare.Operator == ComparisonOperator.NotEqual ? " is not null" : " is null");
        }

        // The duplicated column is the whole point of duplicating a field: it is the one form of this
        // comparison an index can serve. It is only usable when the literal converts to the column's type -
        // `age > "old"` against an int4 column falls back to the JSON path rather than failing at Postgres.
        if (duplicated is not null && TryConvert(duplicated.DbType, compare.Value, out var converted))
        {
            return Column(duplicated.ColumnName) + " " + Operator(compare.Operator) + " " +
                   builder.Add(duplicated.DbType, converted!);
        }

        var expression = "(" + DataRef + " #>> " + JsonPathParameter(builder, compare.Path) + ")";

        return compare.Value switch
        {
            SearchValue.Number number => expression + "::numeric " + Operator(compare.Operator) + " " +
                                         builder.Add(NpgsqlDbType.Numeric, number.Value),
            SearchValue.Timestamp timestamp => expression + "::timestamptz " + Operator(compare.Operator) + " " +
                                               builder.Add(NpgsqlDbType.TimestampTz, timestamp.Value),
            SearchValue.Boolean boolean => expression + "::boolean " + Operator(compare.Operator) + " " +
                                           builder.Add(NpgsqlDbType.Boolean, boolean.Value),
            SearchValue.Text text => expression + " " + Operator(compare.Operator) + " " +
                                     builder.Add(NpgsqlDbType.Text, text.Value),
            _ => throw new ArgumentException($"{compare.Value.GetType().Name} is not a value the studio can compare."),
        };
    }

    /// <summary>
    /// What a search term compares, as <see cref="Comparison" /> and the other builders above write it: the expression the index advisor
    /// judges (<see cref="DataStudio.Marten.Services.Query.IndexAdvisor.EvaluateOperand" />), or <see langword="null" /> for a term that compares no
    /// single expression. The SQL itself is built above and does not change: a JSON member the store does not duplicate is read as
    /// <c>(d.data #&gt;&gt; $path)</c>, with the path a <c>text[]</c> parameter that a custom plan folds into a constant.
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="predicate">The term.</param>
    /// <param name="members">The search's members the store's mapping declares, which <see cref="Comparison" /> compares as Marten does; or <see langword="null" />.</param>
    internal static JsonOperand? SearchOperand(DocumentTableInfo table, DocumentPredicate predicate, IReadOnlyDictionary<string, SearchMember>? members = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(predicate);

        switch (predicate)
        {
            case DocumentPredicate.FieldCompare compare:
            {
                var duplicated = table.FindDuplicated(compare.Path);
                var use = compare.Value is SearchValue.Null
                    ? JsonIndexUse.Equality
                    : compare.Operator switch
                    {
                        ComparisonOperator.Equal => JsonIndexUse.Equality,
                        ComparisonOperator.NotEqual => JsonIndexUse.NotEqual,
                        _ => JsonIndexUse.Range,
                    };
                var subject = string.Join('.', compare.Path);

                if (duplicated is not null && (compare.Value is SearchValue.Null || TryConvert(duplicated.DbType, compare.Value, out _)))
                {
                    return new JsonOperand(subject, compare.Path, duplicated.ColumnName, use, null) { Column = duplicated.ColumnName };
                }

                if (duplicated is null && Member(members, compare.Path) is { } member
                    && (compare.Value is SearchValue.Null || MemberValue(member, compare.Value) is not null))
                {
                    return new JsonOperand(subject, compare.Path, member.Locator.Sql(member.UseFunction), use, null);
                }

                var cast = compare.Value switch
                {
                    SearchValue.Number => "::numeric",
                    SearchValue.Timestamp => "::timestamptz",
                    SearchValue.Boolean => "::boolean",
                    _ => string.Empty,
                };

                return new JsonOperand(subject, compare.Path, "(" + (Alias + ".data") + " #>> " + ArrayLiteral(compare.Path) + ")" + cast, use, null);
            }

            case DocumentPredicate.FieldLike like:
            {
                var duplicated = table.FindDuplicated(like.Path);
                var subject = string.Join('.', like.Path);

                if (duplicated is null && Member(members, like.Path) is { } likeMember)
                {
                    return new JsonOperand(subject, like.Path, likeMember.Locator.Chain(), JsonIndexUse.Pattern, null);
                }

                return duplicated is not null && IsTextual(duplicated.DbType)
                    ? new JsonOperand(subject, like.Path, duplicated.ColumnName, JsonIndexUse.Pattern, null) { Column = duplicated.ColumnName }
                    : new JsonOperand(subject, like.Path, "(" + (Alias + ".data") + " #>> " + ArrayLiteral(like.Path) + ")", JsonIndexUse.Pattern, null);
            }

            case DocumentPredicate.Contains:
                return new JsonOperand("data", [], (Alias + ".data"), JsonIndexUse.Containment, null);

            default:
                return null;
        }
    }

    /// <summary>The key a search path has in the members dictionary the service builds: the path's segments joined by a unit separator.</summary>
    /// <param name="path">The JSON keys, outermost first.</param>
    internal static string MemberKey(IReadOnlyList<string> path) => string.Join('\u001f', path);

    private static SearchMember? Member(IReadOnlyDictionary<string, SearchMember>? members, IReadOnlyList<string> path) =>
        members is not null && members.TryGetValue(MemberKey(path), out var member) ? member : null;

    /// <summary>
    /// The value a search term compares a member with, in the member's own type, or <see langword="null" /> when it is not of that type - the
    /// comparison then falls back to the JSON path, as a duplicated column's does. A string member takes only text; an enum Marten stores as an
    /// integer takes its name.
    /// </summary>
    private static object? MemberValue(SearchMember member, SearchValue value)
    {
        MartenMemberLocator locator = member.Locator;

        if (locator.Cast == MartenMemberCast.Text)
        {
            return value is SearchValue.Text text ? text.Value : null;
        }

        if (locator.Cast == MartenMemberCast.Integer && member.MemberType.IsEnum && value is SearchValue.Text name)
        {
            if (!Enum.TryParse(member.MemberType, name.Value, ignoreCase: true, out var parsed) || parsed is null || !Enum.IsDefined(member.MemberType, parsed))
            {
                return null;
            }

            try
            {
                var number = Convert.ToInt64(parsed, CultureInfo.InvariantCulture);

                return number is >= int.MinValue and <= int.MaxValue ? (int) number : null;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        return TryConvert(locator.DbType, value, out var converted) ? converted : null;
    }

    /// <summary>
    /// A <c>text[]</c> literal as Postgres prints one, for what the studio compares a path as: <c>'{A,"B C"}'</c> - an element is double-quoted when it
    /// is empty, holds a brace, a comma, a double quote, a backslash or whitespace, or reads <c>NULL</c>; inside the quotes a backslash and a double
    /// quote are escaped, and a single quote is doubled. Text for a verdict's sentence and comparison, never SQL the studio runs.
    /// </summary>
    internal static string ArrayLiteral(IReadOnlyList<string> path)
    {
        var elements = new List<string>(path.Count);

        foreach (var segment in path)
        {
            var quoted = segment.Length == 0
                || string.Equals(segment, "NULL", StringComparison.OrdinalIgnoreCase)
                || segment.Any(static c => c is '{' or '}' or ',' or '"' or '\\' || char.IsWhiteSpace(c));

            elements.Add(quoted ? "\"" + segment.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"" : segment);
        }

        return "'{" + string.Join(',', elements).Replace("'", "''", StringComparison.Ordinal) + "}'";
    }

    private static string SortExpression(DocumentTableInfo table, DocumentColumn sort, ParameterBuilder builder) =>
        sort switch
        {
            DocumentColumn.Id => IdRef,
            DocumentColumn.Metadata metadata => Column(MetadataColumnName(table, metadata.Column)),
            DocumentColumn.Duplicated duplicated => Column(DuplicatedColumnName(table, duplicated.ColumnName)),
            DocumentColumn.JsonPath path => "(" + DataRef + " #>> " + JsonPathParameter(builder, path.Path) + ")",
            _ => throw new ArgumentException($"{sort.GetType().Name} is not a sort key the studio allows.", nameof(sort)),
        };

    private static NpgsqlDbType SortDbType(DocumentTableInfo table, DocumentColumn sort) => sort switch
    {
        DocumentColumn.Id => DocumentIdColumnTypes.DbType(table.IdColumnType),
        DocumentColumn.Metadata metadata => DocumentTableInfo.MetadataDbType(metadata.Column),
        DocumentColumn.Duplicated duplicated => Duplicated(table, duplicated.ColumnName).DbType,
        _ => NpgsqlDbType.Text,
    };

    private static object ConvertCursorValue(DocumentTableInfo table, DocumentColumn sort, string value)
    {
        var dbType = SortDbType(table, sort);

        if (TryConvert(dbType, new SearchValue.Text(value), out var converted))
        {
            return converted!;
        }

        throw new DocumentQueryRefusedException(CursorValueRefusal(value), isFilter: false);
    }

    /// <summary>What the page says of a cursor whose sort value is not of the type it orders by. The cursor is the address's (<c>?cursor=</c>), so its value goes in escaped and bounded (H1).</summary>
    /// <param name="value">The cursor's sort value.</param>
    internal static string CursorValueRefusal(string value) =>
        $"The page cursor's sort value '{StudioLogValue.Cap(value)}' does not fit the column it orders by.";

    private static string MetadataColumnName(DocumentTableInfo table, DocumentMetadataColumn column) =>
        table.MetadataColumnName(column)
        ?? throw new DocumentQueryRefusedException(
            $"'{table.Alias}' has no {column} metadata column: the store has it disabled.");

    private static string DuplicatedColumnName(DocumentTableInfo table, string columnName) =>
        Duplicated(table, columnName).ColumnName;

    private static DuplicatedColumnInfo Duplicated(DocumentTableInfo table, string columnName)
    {
        foreach (var candidate in table.DuplicatedColumns)
        {
            if (string.Equals(candidate.ColumnName, columnName, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        throw new DocumentQueryRefusedException($"'{table.Alias}' has no duplicated column named '{StudioLogValue.Cap(columnName)}'.");
    }

    /// <summary>The Npgsql type of the <c>any(…)</c> array parameter for a given id column.</summary>
    private static NpgsqlDbType IdArrayDbType(DocumentIdColumnType columnType) =>
        NpgsqlDbType.Array | (columnType == DocumentIdColumnType.Unknown
            ? NpgsqlDbType.Text
            : DocumentIdColumnTypes.DbType(columnType));

    /// <summary>
    /// The parsed ids as the CLR array the parameter needs. <see cref="ParseId"/> has already produced the
    /// right element type for every column type, so this only has to stop them being boxed.
    /// </summary>
    private static object IdArray(DocumentIdColumnType columnType, List<object> ids) => columnType switch
    {
        DocumentIdColumnType.Uuid => ids.Cast<Guid>().ToArray(),
        DocumentIdColumnType.Int4 => ids.Cast<int>().ToArray(),
        DocumentIdColumnType.Int8 => ids.Cast<long>().ToArray(),
        _ => ids.Cast<string>().ToArray(),
    };

    private static string Column(string name) => Alias + "." + SqlIdentifier.Quote(name);

    private static string JsonPathParameter(ParameterBuilder builder, IReadOnlyList<string> path)
    {
        if (path.Count == 0)
        {
            throw new ArgumentException("A JSON path needs at least one segment.", nameof(path));
        }

        return builder.Add(NpgsqlDbType.Array | NpgsqlDbType.Text, path.ToArray());
    }

    private static string Operator(ComparisonOperator op) => op switch
    {
        ComparisonOperator.Equal => "=",
        ComparisonOperator.NotEqual => "<>",
        ComparisonOperator.GreaterThan => ">",
        ComparisonOperator.GreaterThanOrEqual => ">=",
        ComparisonOperator.LessThan => "<",
        ComparisonOperator.LessThanOrEqual => "<=",
        _ => throw new ArgumentException($"{op} is not a comparison the studio emits.", nameof(op)),
    };

    /// <summary>Escapes the LIKE metacharacters, so a search for <c>50%</c> looks for a percent sign.</summary>
    internal static string LikePattern(string text)
    {
        var escaped = new StringBuilder(text.Length + 2);

        escaped.Append('%');

        foreach (var c in text)
        {
            if (c is '\\' or '%' or '_')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.Append('%').ToString();
    }

    private static bool IsTextual(NpgsqlDbType type) =>
        type is NpgsqlDbType.Text or NpgsqlDbType.Varchar or NpgsqlDbType.Char or NpgsqlDbType.Citext;

    /// <summary>
    /// Converts a search literal to the CLR type a duplicated column's parameter needs, or says it cannot.
    /// Saying it cannot is a normal outcome: the caller then compares through the JSON path instead.
    /// </summary>
    internal static bool TryConvert(NpgsqlDbType dbType, SearchValue value, out object? converted)
    {
        converted = null;

        try
        {
            converted = value switch
            {
                SearchValue.Text text => FromText(dbType, text.Value),
                SearchValue.Number number => FromNumber(dbType, number.Value),
                SearchValue.Boolean boolean => dbType == NpgsqlDbType.Boolean ? boolean.Value : null,
                SearchValue.Timestamp timestamp => FromTimestamp(dbType, timestamp.Value),
                _ => null,
            };
        }
        catch (OverflowException)
        {
            converted = null;
        }

        return converted is not null;
    }

    private static object? FromText(NpgsqlDbType dbType, string value) => dbType switch
    {
        NpgsqlDbType.Text or NpgsqlDbType.Varchar or NpgsqlDbType.Char or NpgsqlDbType.Citext => value,
        NpgsqlDbType.Uuid => Guid.TryParse(value, CultureInfo.InvariantCulture, out var guid) ? guid : null,
        NpgsqlDbType.Boolean => bool.TryParse(value, out var boolean) ? boolean : null,
        NpgsqlDbType.Smallint => short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null,
        NpgsqlDbType.Integer => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null,
        NpgsqlDbType.Bigint => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : null,
        NpgsqlDbType.Numeric or NpgsqlDbType.Money =>
            decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
        NpgsqlDbType.Real => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null,
        NpgsqlDbType.Double => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var db) ? db : null,
        NpgsqlDbType.TimestampTz => DateTimeOffset.TryParse(
            value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var tz)
            ? tz
            : null,
        NpgsqlDbType.Timestamp => DateTime.TryParse(
            value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts)
            ? DateTime.SpecifyKind(ts, DateTimeKind.Unspecified)
            : null,
        NpgsqlDbType.Date => DateOnly.TryParse(value, CultureInfo.InvariantCulture, out var date) ? date : null,
        NpgsqlDbType.Time => TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out var time) ? time : null,
        _ => null,
    };

    private static object? FromNumber(NpgsqlDbType dbType, decimal value) => dbType switch
    {
        // An integer column and a fractional literal do not meet: 3.7 is not 3, and quietly truncating it
        // would answer a question nobody asked. The comparison falls back to the JSON path instead.
        NpgsqlDbType.Smallint => IsIntegral(value) ? (short)value : null,
        NpgsqlDbType.Integer => IsIntegral(value) ? (int)value : null,
        NpgsqlDbType.Bigint => IsIntegral(value) ? (long)value : null,
        NpgsqlDbType.Numeric or NpgsqlDbType.Money => value,
        NpgsqlDbType.Real => (float)value,
        NpgsqlDbType.Double => (double)value,
        NpgsqlDbType.Text or NpgsqlDbType.Varchar => value.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static bool IsIntegral(decimal value) => value == Math.Truncate(value);

    private static object? FromTimestamp(NpgsqlDbType dbType, DateTimeOffset value) => dbType switch
    {
        NpgsqlDbType.TimestampTz => value,
        NpgsqlDbType.Timestamp => DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Unspecified),
        NpgsqlDbType.Date => DateOnly.FromDateTime(value.UtcDateTime),
        _ => null,
    };

    /// <summary>
    /// Names and adds parameters. Generated names are <c>@p0</c>, <c>@p1</c>, …; the ones the plan names
    /// (<c>@maxInline</c>, <c>@tenant</c>, <c>@limit</c>, <c>@offset</c>, <c>@k</c>, <c>@i</c>, <c>@id</c>)
    /// keep those names, because they are what the "Show SQL" disclosure shows a human.
    /// </summary>
    private sealed class ParameterBuilder(NpgsqlCommand command)
    {
        private int next;

        public string Add(NpgsqlDbType type, object value, string? name = null)
        {
            var parameterName = name ?? "p" + next++.ToString(CultureInfo.InvariantCulture);

            command.Parameters.Add(new NpgsqlParameter(parameterName, type) { Value = value });

            return "@" + parameterName;
        }
    }
}
