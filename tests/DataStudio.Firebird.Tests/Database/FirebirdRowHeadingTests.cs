using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Tests.Database;

/// <summary>A row's own heading gives a zoned time as its row shows it: the key names it at UTC, which is how it is found again and not how it was written.</summary>
public class FirebirdRowHeadingTests
{
    [Fact]
    public void A_zoned_time_in_a_key_reads_as_its_cell_does_and_is_not_cut()
    {
        (string tuple, string title) = RowPresentation.KeyHeading(
            [new("PAIR", "EURSEK"), new("QUOTED_AT", "2026-01-01 08:00:00.0000 UTC")],
            [Column("PAIR", SqlCellKind.Text), Column("QUOTED_AT", SqlCellKind.Timestamp)],
            [new SqlCell("EURSEK", SqlCellKind.Text, false, 6), new SqlCell("2026-01-01 10:00:00.0000 Europe/Helsinki", SqlCellKind.Timestamp, false, 40)],
            FirebirdEngine.Instance);

        tuple.Should().Be("(EURSEK, 2026-01-01 10:00:00.0000 Europe/Helsinki)");
        title.Should().Be("PAIR = EURSEK, QUOTED_AT = 2026-01-01 10:00:00.0000 Europe/Helsinki");
    }

    [Fact]
    public void A_uuid_in_a_key_reads_in_its_groups_and_other_bytes_as_the_key_says_them()
    {
        const string Hex = "x'A0EEBC999C0B4EF8BB6D6BB9BD380A11'";

        (string tuple, _) = RowPresentation.KeyHeading(
            [new("ID", Hex), new("RAW", "x'00FF'")],
            [Column("ID", SqlCellKind.Uuid), Column("RAW", SqlCellKind.Binary)],
            [new SqlCell("a0eebc99-9c0b-4ef8-bb6d-6bb9bd380a11 (" + Hex + ")", SqlCellKind.Uuid, false, 16, Hex), new SqlCell("x'00ff' (2 bytes)", SqlCellKind.Binary, false, 2)],
            FirebirdEngine.Instance);

        tuple.Should().Be("(a0eebc99-9c0b-4ef8-bb6d-6bb9bd380a11, x'00FF')");
    }

    [Fact]
    public void Every_other_value_reads_as_the_key_says_it()
    {
        (string tuple, _) = RowPresentation.KeyHeading(
            [new("NOTE", "kept in UTC"), new("AT", "2026-01-01 08:00:00.0000")],
            [Column("NOTE", SqlCellKind.Text), Column("AT", SqlCellKind.Timestamp)],
            [new SqlCell("kept in UTC", SqlCellKind.Text, false, 11), new SqlCell("2026-01-01 08:00:00.0000", SqlCellKind.Timestamp, false, 24)],
            FirebirdEngine.Instance);

        tuple.Should().Be("(kept in UTC, 2026-01-01 08:00:00.0000)");
    }

    private static TableRowColumn Column(string name, SqlCellKind kind) =>
        new(name, 1, string.Empty, false, true, true, kind, 1, [], IndexVerdictLevel.Green, string.Empty, null);
}
