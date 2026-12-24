using System.Data.Common;
using System.Globalization;
using System.Text;

using Microsoft.Extensions.Options;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// The Firebird module's <see cref="IDatabaseRowSource" />: the database kit's row statements (<see cref="DatabaseRowSource{TCell}" />) written through
/// <see cref="FirebirdRowSqlDialect" /> and read through <see cref="FirebirdReader" />, so that each guarded call is one read-only transaction of the studio's own.
/// </summary>
/// <remarks>
/// <para>
/// <b>Before any statement for a relation the reach check is asked</b> (<see cref="GuardAsync" />): a view that would change the database, or that the studio cannot judge,
/// is refused; a computed column that would is left out of every select list, filter, sort and row page, and the page says so; an external table is refused.
/// </para>
/// <para>
/// The source a guard answers is the one of that relation: its statements are written by the columns' declared types, which the guard read. The registered source itself
/// only guards.
/// </para>
/// </remarks>
internal sealed class FirebirdRowSource : DatabaseRowSource<FirebirdCellLayout>
{
    /// <summary>The most bytes an index key holds, a quarter of a 32 KB page: a longer value is never a key.</summary>
    private const int LongestKey = 8192;

    private readonly FirebirdReader reader;
    private readonly FirebirdReachSource reach;
    private readonly IDatabaseSettings settings;
    private readonly string? noneCharacterSet;
    private readonly TimeProvider timeProvider;
    private readonly FirebirdRowSqlDialect dialect;
    private readonly int serverMajor;
    private readonly FirebirdNoneText none;
    private readonly FirebirdRelationFacts? relationFacts;

    /// <summary>Creates the source of one request.</summary>
    /// <param name="reader">The module's one way to read.</param>
    /// <param name="reach">The reach check.</param>
    /// <param name="settings">The module's settings.</param>
    /// <param name="options">The module's options.</param>
    /// <param name="timeProvider">The clock of a call's checks; the system's when <see langword="null" />.</param>
    public FirebirdRowSource(
        FirebirdReader reader,
        FirebirdReachSource reach,
        IDatabaseSettings settings,
        IOptions<FirebirdOptions> options,
        TimeProvider? timeProvider = null)
        : this(
            reader,
            reach,
            settings,
            options.Value.NoneCharacterSet,
            timeProvider ?? TimeProvider.System,
            new FirebirdRowSqlDialect(string.Empty, new Dictionary<string, FirebirdRelationFacts>(), FirebirdNoneText.Utf8),
            0,
            FirebirdNoneText.Utf8,
            null)
    {
    }

    private FirebirdRowSource(
        FirebirdReader reader,
        FirebirdReachSource reach,
        IDatabaseSettings settings,
        string? noneCharacterSet,
        TimeProvider timeProvider,
        FirebirdRowSqlDialect dialect,
        int serverMajor,
        FirebirdNoneText none,
        FirebirdRelationFacts? relationFacts)
        : base(new RowSqlBuilder<FirebirdCellLayout>(dialect))
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(settings);

        this.reader = reader;
        this.reach = reach;
        this.settings = settings;
        this.noneCharacterSet = noneCharacterSet;
        this.timeProvider = timeProvider;
        this.dialect = dialect;
        this.serverMajor = serverMajor;
        this.none = none;
        this.relationFacts = relationFacts;
    }

    /// <inheritdoc />
    public override async Task<RowReadGuard> GuardAsync(DatabaseRowGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        IStudioDatabase database = grant.Resolved.Target;
        string relation = grant.Relation.Relation.Name;

        FirebirdReachMap map = await reach.GetAsync(database, cancellationToken).ConfigureAwait(false);
        FirebirdReachVerdict verdict = map.OfRelation(relation);

        if (verdict.Kind != FirebirdReachKind.Safe)
        {
            return new RowReadGuard(this, FirebirdWords.RowsNotShown(relation, verdict.Reason, verdict.Kind == FirebirdReachKind.CannotJudge));
        }

        (IReadOnlyDictionary<string, FirebirdRelationFacts> facts, int major) = await reader.ReadAsync(
            database,
            async (session, token) => (await FirebirdRowQueries.ReadFactsAsync(session, relation, token).ConfigureAwait(false), session.ServerVersion.Major),
            cancellationToken).ConfigureAwait(false);

        if (facts.TryGetValue(relation, out FirebirdRelationFacts? own) && own.External)
        {
            return new RowReadGuard(this, FirebirdWords.ExternalTableNotShown(relation));
        }

        Dictionary<string, string> leftOut = map.ReachingColumnsOf(relation).ToDictionary(
            static x => x.Key,
            static x => FirebirdWords.ColumnLeftOut(x.Key, x.Value.Reason, x.Value.Kind == FirebirdReachKind.CannotJudge),
            StringComparer.Ordinal);

        // What a NONE column's bytes are read as: the option, else what the host's own connection string says.
        FirebirdNoneText read = FirebirdNoneText.For(noneCharacterSet, (database as FirebirdDatabase)?.Settings.CharacterSet);

        FirebirdRowSource guarded = new(
            reader,
            reach,
            settings,
            noneCharacterSet,
            timeProvider,
            new FirebirdRowSqlDialect(relation, facts, read),
            major,
            read,
            own);

        return new RowReadGuard(guarded, LeftOut: leftOut, NotSearched: NotSearchedOf(own));
    }

    /// <summary>The columns a <c>~</c> search cannot read as text, with what the filter says of each.</summary>
    private static Dictionary<string, string> NotSearchedOf(FirebirdRelationFacts? facts)
    {
        Dictionary<string, string> not = new(StringComparer.Ordinal);

        foreach (FirebirdColumnFacts column in facts?.Columns.Values ?? [])
        {
            string? why = column.Kind switch
            {
                FirebirdColumnKind.Octets => FirebirdWords.BytesNotSearched(column.Name),
                FirebirdColumnKind.Blob => FirebirdWords.BlobNotSearched(column.Name),
                FirebirdColumnKind.Array => FirebirdWords.ArrayNotSearched(column.Name),
                _ => null,
            };

            if (why is not null)
            {
                not[column.Name] = why;
            }
        }

        return not;
    }

    /// <summary>By the words of the type, whichever way the catalog spells it: what a filter and a column's header make of it.</summary>
    public override SqlCellKind KindOf(string? type)
    {
        string named = type?.ToUpperInvariant() ?? string.Empty;

        bool Says(string word) => named.Contains(word, StringComparison.Ordinal);

        if (Says("BLOB"))
        {
            return Says("TEXT") || Says("SUB_TYPE 1") ? SqlCellKind.Text : SqlCellKind.Binary;
        }

        if (Says("[") || Says("ARRAY"))
        {
            return SqlCellKind.Array;
        }

        if (Says("OCTETS") || Says("BINARY"))
        {
            return Says("(16)") && !Says("VAR") ? SqlCellKind.Uuid : SqlCellKind.Binary;
        }

        if (Says("CHAR") || Says("CSTRING"))
        {
            return SqlCellKind.Text;
        }

        if (Says("BOOLEAN"))
        {
            return SqlCellKind.Boolean;
        }

        if (Says("INT") || Says("NUMERIC") || Says("DECIMAL") || Says("FLOAT") || Says("DOUBLE") || Says("DECFLOAT") || Says("REAL"))
        {
            return SqlCellKind.Number;
        }

        return Says("DATE") || Says("TIME") ? SqlCellKind.Timestamp : SqlCellKind.Text;
    }

    /// <summary>Firebird keeps no estimate of a table's rows, so a size is found by a bounded probe.</summary>
    public override RowSizeJudgement JudgeSize(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return RowSizeJudgement.Probe;
    }

    /// <inheritdoc />
    public override bool IsReadFailure(Exception exception) => FirebirdRowErrors.IsReadFailure(exception);

    /// <inheritdoc />
    public override TableRowError Describe(Exception exception, CatalogRelation? relation) => FirebirdRowErrors.Describe(exception);

    /// <inheritdoc />
    public override bool IsExpected(TableRowError error, Exception exception) => FirebirdRowErrors.IsExpected(error);

    /// <inheritdoc />
    public override string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) =>
        FirebirdEngine.Instance.RedactMessage(message, withheldSchemas);

    /// <inheritdoc />
    public override Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        RowWalkCapabilities walk = FirebirdRowWalk.Of(
            grant.Columns,
            grant.RowKey,
            grant.Relation.Relation.Kind == DatabaseObjectKind.View,
            relationFacts,
            serverMajor);

        return Task.FromResult<IDatabaseRowSession>(new FirebirdRowSession(grant.Resolved.Target, this, walk));
    }

    /// <summary>One read: each guarded call is a read of the module's reader.</summary>
    private sealed class FirebirdRowSession(IStudioDatabase database, FirebirdRowSource source, RowWalkCapabilities walk) : IDatabaseRowSession
    {
        public RowWalkCapabilities WalkCapabilities => walk;

        public Task<T> InTransactionAsync<T>(
            int maxRows,
            TimeSpan? statementTimeout,
            Func<IDatabaseRowTransaction, CancellationToken, Task<T>> work,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(work);

            // The call's limit is the reader's own; every statement is given what is left of it by the server.
            long started = source.timeProvider.GetTimestamp();

            return source.reader.ReadAsync(
                database,
                (session, token) => work(new FirebirdRowTransaction(session, source, started), token),
                cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>
    /// The reads of one call. A failed statement leaves a read-only transaction usable, so a reference check fails alone; the server's statement timeout is the call's, so a
    /// check's own limit is looked at before each statement and between rows.
    /// </summary>
    private sealed class FirebirdRowTransaction(FirebirdReadSession session, FirebirdRowSource source, long started)
        : TimeLimitedRowTransaction<FirebirdCellLayout>(source.timeProvider, started, source.settings.QueryTimeout)
    {
        /// <summary>The command is the read's, closed with it; its rows keep the token to themselves.</summary>
        protected override RowCommand CreateCommand(RowSqlStatement<FirebirdCellLayout> statement)
        {
            FirebirdReadCommand command = session.CreateCommand(statement.Sql);

            foreach (RowSqlParameter parameter in statement.Parameters)
            {
                command.AddParameter("@" + parameter.Name, parameter.Value);
            }

            return new RowCommand(async token => await command.ExecuteReaderAsync(token).ConfigureAwait(false));
        }

        protected override async Task<T> RunLimitedAsync<T>(TimeSpan limit, Func<CancellationToken, Task<T>> run, CancellationToken cancellationToken)
        {
            using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limited.CancelAfter(limit);

            try
            {
                return await run(limited.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (limited.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new StudioSourceTimeoutException(FirebirdWords.ReadTimedOut(limit), exception);
            }
        }

        protected override bool IsCheckFailure(Exception exception) =>
            exception is not (StudioSourceTimeoutException or InvalidOperationException) && source.IsReadFailure(exception);

        protected override TableRowError DescribeCheck(Exception exception) => source.Describe(exception, null);

        protected override RowSqlStatement<FirebirdCellLayout> Probe(string schema, string name, long threshold) => source.dialect.Probe(name, threshold);

        protected override string ReadKeyText(DbDataReader reader, int ordinal) =>
            FirebirdValues.KeyText(reader.GetValue(ordinal), reader.GetName(ordinal), source.none);

        protected override string? ReadValueText(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : ReadKeyText(reader, ordinal);

        protected override SqlCell ReadGridCell(DbDataReader reader, FirebirdCellLayout cell, TableRowCaps caps, bool overBudget)
        {
            bool array = cell.Column.Kind == FirebirdColumnKind.Array;

            if (array ? reader.GetInt32(cell.Value) != 0 : reader.IsDBNull(cell.Value))
            {
                return SqlCell.Null;
            }

            if (array)
            {
                return new SqlCell(FirebirdWords.ArrayNotRead, SqlCellKind.Array, false, 0);
            }

            // A grid writes no statement, so it keeps a literal only as long as what it shows; a row's page keeps one for every value a key can hold.
            int literalCap = caps.Binary > TableRowCaps.List.Binary ? LongestKey : caps.Binary;
            int binaryCap = overBudget ? Math.Min(caps.Binary, Math.Max(caps.OverBudget / 2, 1)) : caps.Binary;
            int textCap = overBudget ? Math.Min(caps.Text, caps.OverBudget) : caps.Text;
            object value = reader.GetValue(cell.Value);
            int length = cell.Length >= 0 ? (int) Math.Min(Convert.ToInt64(reader.GetValue(cell.Length), CultureInfo.InvariantCulture), int.MaxValue) : -1;

            return FirebirdSqlText.Written(Shown(cell, value, length, textCap, binaryCap), cell.Column, value, literalCap);
        }

        private SqlCell Shown(FirebirdCellLayout cell, object value, int length, int textCap, int binaryCap)
        {
            switch (value)
            {
                case Guid uuid:
                    string hex = FirebirdValues.Hex(FirebirdValues.Bytes(uuid));
                    string both = FirebirdValues.UuidText(uuid) + " (" + hex + ")";
                    return new SqlCell(both, SqlCellKind.Uuid, false, FirebirdValues.Bytes(uuid).Length, hex);

                case byte[] bytes when cell.Column.Kind is FirebirdColumnKind.NoneText or FirebirdColumnKind.NoneTextBlob:
                    return NoneCell(bytes, length >= 0 ? length : bytes.Length, textCap, binaryCap, cut: length > bytes.Length);

                case byte[] bytes:
                    SqlCell binary = FirebirdValues.BinaryCell(bytes, length >= 0 ? length : bytes.Length, binaryCap);
                    return cell.Column.Kind == FirebirdColumnKind.Octets && bytes.Length <= binaryCap ? binary with { Exact = FirebirdValues.Hex(bytes) } : binary;

                default:
                    string text = FirebirdValues.KeyText(value, string.Empty, source.none);
                    SqlCell shown = TableRowService.TextCell(
                        text,
                        length >= 0 ? length : Encoding.UTF8.GetByteCount(text),
                        textCap,
                        KindOfColumn(cell.Column.Kind));

                    return value is double or float ? shown with { Exact = text } : shown;
            }
        }

        protected override TableCellValue ReadWholeCell(DbDataReader reader, FirebirdCellLayout cell, TableCellValue shell, int cap)
        {
            bool array = cell.Column.Kind == FirebirdColumnKind.Array;

            if (array ? reader.GetInt32(cell.Value) != 0 : reader.IsDBNull(cell.Value))
            {
                return shell with { Found = true, IsNull = true };
            }

            if (array)
            {
                return shell with { Found = true, Text = FirebirdWords.ArrayNotRead };
            }

            object value = reader.GetValue(cell.Value);
            long? length = cell.Length >= 0 ? Convert.ToInt64(reader.GetValue(cell.Length), CultureInfo.InvariantCulture) : null;

            switch (value)
            {
                case Guid uuid:
                    string text = FirebirdValues.UuidText(uuid) + " (" + FirebirdValues.Hex(FirebirdValues.Bytes(uuid)) + ")";
                    return shell with { Found = true, Text = text, FullLength = FirebirdValues.Bytes(uuid).Length };

                case byte[] bytes when cell.Column.Kind is FirebirdColumnKind.NoneText or FirebirdColumnKind.NoneTextBlob
                    && NoneString(bytes, cap, length) is { } decoded:
                    bool cut = (length ?? bytes.Length) > Math.Min(bytes.Length, cap);
                    return shell with { Found = true, Text = decoded, Truncated = cut, FullLength = length ?? bytes.Length };

                case byte[] bytes:
                    byte[] kept = bytes.Length > cap ? bytes[..cap] : bytes;
                    return shell with { Found = true, Bytes = kept, Truncated = (length ?? bytes.Length) > kept.Length, FullLength = length ?? bytes.Length };

                default:
                    string whole = FirebirdValues.KeyText(value, string.Empty, source.none);
                    (string shownText, bool truncated) = TableRowService.CutToUtf8Bytes(whole, cap);
                    long full = length ?? Encoding.UTF8.GetByteCount(whole);

                    return shell with { Found = true, Text = shownText, Truncated = truncated, FullLength = full };
            }
        }

        /// <summary>The text of a <c>NONE</c> value's first <paramref name="cap" /> bytes, or <see langword="null" /> where they are no text of the set.</summary>
        private string? NoneString(byte[] bytes, int cap, long? length)
        {
            byte[] kept = bytes.Length > cap ? bytes[..cap] : bytes;

            return source.none.Decode(kept, cut: (length ?? bytes.Length) > kept.Length);
        }

        /// <summary>
        /// A <c>NONE</c> string: its text where its bytes are text of the set it is read as - the start of it where the value was cut - and otherwise its bytes, saying which
        /// option names their encoding.
        /// </summary>
        private SqlCell NoneCell(byte[] bytes, int length, int textCap, int binaryCap, bool cut)
        {
            if (source.none.Decode(bytes, cut) is { } text)
            {
                SqlCell decoded = TableRowService.TextCell(text, length, textCap, SqlCellKind.Text);

                if (cut || decoded.IsTruncated)
                {
                    return decoded with { IsTruncated = true };
                }

                // Text that UTF-8 writes as other bytes than the column holds is named by those bytes where a statement or a link is made of it.
                return Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes) ? decoded : decoded with { Exact = FirebirdValues.Hex(bytes) };
            }

            string? exact = bytes.Length <= binaryCap && !cut ? FirebirdValues.Hex(bytes) : null;

            return source.none.AsBytes(bytes, length, binaryCap) with { Exact = exact };
        }

        private static SqlCellKind KindOfColumn(FirebirdColumnKind kind) => kind switch
        {
            FirebirdColumnKind.Exact or FirebirdColumnKind.Single or FirebirdColumnKind.Double => SqlCellKind.Number,
            FirebirdColumnKind.Boolean => SqlCellKind.Boolean,
            FirebirdColumnKind.Temporal => SqlCellKind.Timestamp,
            _ => SqlCellKind.Text,
        };
    }
}
