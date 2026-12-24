using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Reflection;

using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Tests.Guard;

/// <summary>
/// No token of a caller's reaches the Firebird provider through the rows of a read: every member of <see cref="DbDataReader" /> that takes one is overridden, looks at it and hands on none.
/// </summary>
public class FirebirdRowsTests
{
    [Fact]
    public void Every_member_of_the_base_class_that_takes_a_token_is_overridden()
    {
        MethodInfo[] members = [.. typeof(DbDataReader).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(static x => x.IsVirtual && x.GetParameters().Any(static y => y.ParameterType == typeof(CancellationToken)))];

        members.Should().HaveCountGreaterThanOrEqualTo(6, "the base class has the six this test was written against");

        foreach (MethodInfo member in members)
        {
            typeof(FirebirdRows).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Should().Contain(x => x.GetBaseDefinition() == member.GetBaseDefinition(), $"{member.Name} hands the provider the caller's token when it is not overridden");
        }
    }

    [Fact]
    public async Task A_token_is_looked_at_and_never_handed_on()
    {
        using CancellationTokenSource caller = new();
        TokenWatcher provider = new(1, 2);
        await using FirebirdRows rows = new(provider, CancellationToken.None);

        (await rows.ReadAsync(caller.Token)).Should().BeTrue();
        (await rows.IsDBNullAsync(0, caller.Token)).Should().BeFalse();
        (await rows.GetFieldValueAsync<int>(0, caller.Token)).Should().Be(1);
        await rows.GetSchemaTableAsync(caller.Token);
        await rows.GetColumnSchemaAsync(caller.Token);

        await caller.CancelAsync();
        await FluentActions.Awaiting(() => rows.ReadAsync(caller.Token)).Should().ThrowAsync<OperationCanceledException>();

        (await rows.ReadAsync(CancellationToken.None)).Should().BeTrue("the refused call asked the provider for nothing, so its row is still to come");
        rows.GetInt32(0).Should().Be(2);
        (await rows.NextResultAsync(CancellationToken.None)).Should().BeFalse();

        provider.Tokens.Should().HaveCount(7).And.OnlyContain(static x => !x.CanBeCanceled, "the provider's cancel hangs the call or breaks the connection");
    }

    [Fact]
    public async Task No_row_is_asked_for_once_the_read_is_to_stop()
    {
        using CancellationTokenSource limit = new();
        TokenWatcher provider = new(1, 2);
        await using FirebirdRows rows = new(provider, limit.Token);

        rows.Read().Should().BeTrue();
        await limit.CancelAsync();

        await FluentActions.Awaiting(() => rows.ReadAsync(CancellationToken.None)).Should().ThrowAsync<OperationCanceledException>();
        FluentActions.Invoking(rows.Read).Should().Throw<OperationCanceledException>();
        FluentActions.Invoking(rows.NextResult).Should().Throw<OperationCanceledException>();
        provider.Tokens.Should().BeEmpty();
    }

    [Fact]
    public async Task Closing_the_rows_closes_the_providers_reader()
    {
        TokenWatcher provider = new(1);

        await using (FirebirdRows rows = new(provider, CancellationToken.None))
        {
            rows.IsClosed.Should().BeFalse();
        }

        provider.IsClosed.Should().BeTrue();
    }

    /// <summary>A provider's reader of one column of integers, that keeps every token it is handed.</summary>
    private sealed class TokenWatcher(params int[] values) : DbDataReader
    {
        private int row = -1;
        private bool closed;

        public List<CancellationToken> Tokens { get; } = [];

        public override int Depth => 0;

        public override int FieldCount => 1;

        public override bool HasRows => values.Length > 0;

        public override bool IsClosed => closed;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => values[row];

        public override object this[string name] => values[row];

        public override bool Read() => ++row < values.Length;

        public override bool NextResult() => false;

        public override Task<bool> ReadAsync(CancellationToken cancellationToken) => Keep(Read(), cancellationToken);

        public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => Keep(false, cancellationToken);

        public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) => Keep(false, cancellationToken);

        public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) => Keep((T) (object) values[row], cancellationToken);

        public override Task<DataTable?> GetSchemaTableAsync(CancellationToken cancellationToken = default) => Keep<DataTable?>(null, cancellationToken);

        public override Task<ReadOnlyCollection<DbColumn>> GetColumnSchemaAsync(CancellationToken cancellationToken = default) =>
            Keep(new ReadOnlyCollection<DbColumn>([]), cancellationToken);

        public override void Close() => closed = true;

        public override bool IsDBNull(int ordinal) => false;

        public override int GetInt32(int ordinal) => values[row];

        public override object GetValue(int ordinal) => values[row];

        public override string GetName(int ordinal) => "id";

        public override int GetOrdinal(string name) => 0;

        public override Type GetFieldType(int ordinal) => typeof(int);

        public override string GetDataTypeName(int ordinal) => "INTEGER";

        public override int GetValues(object[] target) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override long GetInt64(int ordinal) => throw new NotSupportedException();

        public override string GetString(int ordinal) => throw new NotSupportedException();

        private Task<T> Keep<T>(T value, CancellationToken token)
        {
            Tokens.Add(token);
            return Task.FromResult(value);
        }
    }
}
