using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The rows of one statement of a <see cref="FirebirdReadSession" />: the provider's reader, behind which no token of a caller's reaches the provider.
/// </summary>
/// <remarks>
/// A <see cref="DbDataReader" />, so that what the kit reads for every module (its row and result loops) reads Firebird too and passes its token as it does everywhere: here
/// the token is looked at, with the read's own, before the provider is asked, and goes no further, because the provider's cancel hangs a call or breaks the connection (see
/// <see cref="FirebirdReader" />). Every member that takes a token is overridden for that; a new one of the base class has to be as well (<c>FirebirdRowsTests</c>).
/// </remarks>
internal sealed class FirebirdRows : DbDataReader
{
    private readonly DbDataReader reader;
    private readonly CancellationToken limit;

    /// <param name="reader">The provider's reader.</param>
    /// <param name="limit">Cancelled when the read is to stop.</param>
    internal FirebirdRows(DbDataReader reader, CancellationToken limit)
    {
        ArgumentNullException.ThrowIfNull(reader);

        this.reader = reader;
        this.limit = limit;
    }

    /// <inheritdoc />
    public override int Depth => reader.Depth;

    /// <inheritdoc />
    public override int FieldCount => reader.FieldCount;

    /// <inheritdoc />
    public override bool HasRows => reader.HasRows;

    /// <inheritdoc />
    public override bool IsClosed => reader.IsClosed;

    /// <inheritdoc />
    public override int RecordsAffected => reader.RecordsAffected;

    /// <inheritdoc />
    public override object this[int ordinal] => reader[ordinal];

    /// <inheritdoc />
    public override object this[string name] => reader[name];

    /// <summary>Moves to the next row, unless the read is to stop or the token given is cancelled.</summary>
    /// <param name="cancellationToken">Looked at before the row is asked for.</param>
    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        Continue(cancellationToken);
        return await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override bool Read()
    {
        Continue(CancellationToken.None);
        return reader.Read();
    }

    /// <inheritdoc />
    public override async Task<bool> NextResultAsync(CancellationToken cancellationToken)
    {
        Continue(cancellationToken);
        return await reader.NextResultAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override bool NextResult()
    {
        Continue(CancellationToken.None);
        return reader.NextResult();
    }

    /// <inheritdoc />
    public override async Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken)
    {
        Continue(cancellationToken);
        return await reader.IsDBNullAsync(ordinal, CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken)
    {
        Continue(cancellationToken);
        return await reader.GetFieldValueAsync<T>(ordinal, CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override Task<DataTable?> GetSchemaTableAsync(CancellationToken cancellationToken = default)
    {
        Continue(cancellationToken);
        return reader.GetSchemaTableAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public override Task<ReadOnlyCollection<DbColumn>> GetColumnSchemaAsync(CancellationToken cancellationToken = default)
    {
        Continue(cancellationToken);
        return reader.GetColumnSchemaAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public override DataTable? GetSchemaTable() => reader.GetSchemaTable();

    /// <inheritdoc />
    public override bool IsDBNull(int ordinal) => reader.IsDBNull(ordinal);

    /// <inheritdoc />
    public override T GetFieldValue<T>(int ordinal) => reader.GetFieldValue<T>(ordinal);

    /// <inheritdoc />
    public override bool GetBoolean(int ordinal) => reader.GetBoolean(ordinal);

    /// <inheritdoc />
    public override byte GetByte(int ordinal) => reader.GetByte(ordinal);

    /// <inheritdoc />
    public override char GetChar(int ordinal) => reader.GetChar(ordinal);

    /// <inheritdoc />
    public override DateTime GetDateTime(int ordinal) => reader.GetDateTime(ordinal);

    /// <inheritdoc />
    public override decimal GetDecimal(int ordinal) => reader.GetDecimal(ordinal);

    /// <inheritdoc />
    public override double GetDouble(int ordinal) => reader.GetDouble(ordinal);

    /// <inheritdoc />
    public override float GetFloat(int ordinal) => reader.GetFloat(ordinal);

    /// <inheritdoc />
    public override Guid GetGuid(int ordinal) => reader.GetGuid(ordinal);

    /// <inheritdoc />
    public override short GetInt16(int ordinal) => reader.GetInt16(ordinal);

    /// <inheritdoc />
    public override int GetInt32(int ordinal) => reader.GetInt32(ordinal);

    /// <inheritdoc />
    public override long GetInt64(int ordinal) => reader.GetInt64(ordinal);

    /// <inheritdoc />
    public override string GetString(int ordinal) => reader.GetString(ordinal);

    /// <inheritdoc />
    public override object GetValue(int ordinal) => reader.GetValue(ordinal);

    /// <inheritdoc />
    public override string GetName(int ordinal) => reader.GetName(ordinal);

    /// <inheritdoc />
    public override string GetDataTypeName(int ordinal) => reader.GetDataTypeName(ordinal);

    /// <inheritdoc />
    public override Type GetFieldType(int ordinal) => reader.GetFieldType(ordinal);

    /// <inheritdoc />
    public override int GetOrdinal(string name) => reader.GetOrdinal(name);

    /// <inheritdoc />
    public override int GetValues(object[] values) => reader.GetValues(values);

    /// <inheritdoc />
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
        reader.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

    /// <inheritdoc />
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
        reader.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

    /// <inheritdoc />
    public override Stream GetStream(int ordinal) => reader.GetStream(ordinal);

    /// <inheritdoc />
    public override TextReader GetTextReader(int ordinal) => reader.GetTextReader(ordinal);

    /// <inheritdoc />
    public override IEnumerator GetEnumerator() => new DbEnumerator(this);

    /// <inheritdoc />
    public override void Close() => reader.Close();

    /// <inheritdoc />
    public override Task CloseAsync() => reader.CloseAsync();

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await reader.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            reader.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Continue(CancellationToken cancellationToken)
    {
        limit.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
    }
}
