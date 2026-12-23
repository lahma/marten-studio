using System.Globalization;

using DataStudio.Database.Services.Query;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>The loop every module's console reads a result with: the row cap, and what is asked of the driver past it.</summary>
public class ConsoleCursorTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0, 3, 0, false, 1)]
    [InlineData(3, 3, 3, false, 4)]
    [InlineData(4, 3, 3, true, 4)]
    [InlineData(10, 3, 3, true, 4)]
    public async Task One_row_past_the_cap_is_asked_for_only_to_say_capped(int available, int cap, int kept, bool truncated, int asked)
    {
        Cursor cursor = new(available);

        ConsoleRows read = await cursor.ReadAsync(cap, Token);

        read.Rows.Should().HaveCount(kept);
        read.Truncated.Should().Be(truncated);
        read.Columns.Select(static x => x.Name).Should().Equal("a", "b");
        cursor.Asked.Should().Be(asked);
        cursor.CellsRead.Should().Be(kept * 2, "no cell of the row past the cap is read");
    }

    private sealed class Cursor(int available) : ConsoleCursor
    {
        private int row;

        public int Asked { get; private set; }

        public int CellsRead { get; private set; }

        protected override int FieldCount => 2;

        protected override SqlResultColumn Column(int ordinal) => new(ordinal == 0 ? "a" : "b", "int");

        protected override ValueTask<bool> NextAsync(CancellationToken cancellationToken)
        {
            Asked++;

            return ValueTask.FromResult(row++ < available);
        }

        protected override ValueTask<SqlCell> ReadCellAsync(int ordinal, SqlResultColumn column, CancellationToken cancellationToken)
        {
            CellsRead++;

            return ValueTask.FromResult(new SqlCell(row.ToString(CultureInfo.InvariantCulture), SqlCellKind.Number, false, 1));
        }
    }
}
