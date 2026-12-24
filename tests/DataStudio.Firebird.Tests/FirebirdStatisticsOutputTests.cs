using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests;

/// <summary>The statistics service's text, as recorded on each server, read into the tables and indexes the storage page shows; and the pointer pages' bound.</summary>
public class FirebirdStatisticsOutputTests
{
    public static TheoryData<string> Versions => new("3", "4", "5");

    private static string[] Recorded(string version) => version switch
    {
        "3" => GstatOutput.Firebird3,
        "4" => GstatOutput.Firebird4,
        _ => GstatOutput.Firebird5,
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public void Every_table_is_read_with_its_pages_fill_records_and_indexes(string version)
    {
        IReadOnlyList<FirebirdTableSize> tables = FirebirdStatisticsOutput.Parse(Recorded(version));

        tables.Select(static x => x.Table).Should().Equal("BIG_A", "BIG_B", "TRG_LOG", "MEDIA");

        FirebirdTableSize first = tables[0];
        first.DataPages.Should().Be(16000);
        first.Records.Should().Be(320000);
        first.Indexes.Select(static x => x.Index).Should().Equal("IX_BIG_A_K", "RDB$PRIMARY1");
        first.Indexes[0].Depth.Should().Be(2);
        first.Indexes[0].Nodes.Should().Be(320000);
        first.Indexes[0].LeafPages.Should().Be(296);

        tables[1].Indexes.Should().ContainSingle().Which.Index.Should().Be("RDB$PRIMARY2");

        tables[2].DataPages.Should().Be(0);
        tables[2].Records.Should().Be(0);
        tables[2].Indexes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("3", 92, 360.67, 91, 4000)]
    [InlineData("4", 92, 0, 91, 4000)]
    [InlineData("5", 89, 345.00, 92, 3816)]
    public void Fill_and_lengths_are_the_servers_own(string version, int fill, double length, int secondFill, long secondPages)
    {
        IReadOnlyList<FirebirdTableSize> tables = FirebirdStatisticsOutput.Parse(Recorded(version));

        tables[0].Fill.Should().Be(fill);
        tables[1].Fill.Should().Be(secondFill);
        tables[1].DataPages.Should().Be(secondPages);

        if (length > 0)
        {
            tables[0].AverageRecordLength.Should().Be(length);
        }
    }

    /// <summary>A 15 MB blob is two data pages: what it takes is in the blob pages, which the service counts apart.</summary>
    [Theory]
    [InlineData("3", 1900)]
    [InlineData("4", 1903)]
    [InlineData("5", 1900)]
    public void A_tables_blob_pages_are_read_beside_its_data_pages(string version, long blobPages)
    {
        IReadOnlyList<FirebirdTableSize> tables = FirebirdStatisticsOutput.Parse(Recorded(version));

        FirebirdTableSize media = tables.Single(static x => x.Table == "MEDIA");
        media.DataPages.Should().Be(2);
        media.BlobPages.Should().Be(blobPages);
        media.Indexes.Should().ContainSingle().Which.Index.Should().Be("RDB$PRIMARY1");

        tables.Where(static x => x.Table != "MEDIA").Should().AllSatisfy(static x => x.BlobPages.Should().Be(0));
    }

    [Fact]
    public void Lines_before_the_analysis_and_lines_it_does_not_know_are_skipped_and_a_name_may_hold_spaces_and_brackets()
    {
        string[] lines =
        [
            "Database \"/data/x (2).fdb\" ",
            "Odd header (3) ",
            "Analyzing database pages ... ",
            "My Table (old) (131) ",
            "    Data pages: 7, average fill: 12% ",
            "    A line no version writes: 5 ",
            "    Index My Index (old) (0) ",
            "\tRoot page: 9, depth: 3, leaf buckets: 4, nodes: 12 ",
            "Gstat completion time Wed Dec 23 19:33:59 2026 ",
        ];

        FirebirdTableSize table = FirebirdStatisticsOutput.Parse(lines).Should().ContainSingle().Subject;

        table.Table.Should().Be("My Table (old)");
        table.DataPages.Should().Be(7);
        table.Indexes.Should().ContainSingle().Which.Should().Be(new FirebirdIndexSize("My Index (old)", 3, 4, 12));
    }

    [Fact]
    public void Nothing_analysed_is_no_tables() => FirebirdStatisticsOutput.Parse(["Database \"x\" "]).Should().BeEmpty();

    [Theory]
    [InlineData(4096, 812)]
    [InlineData(8192, 1632)]
    [InlineData(16384, 3270)]
    [InlineData(32768, 6547)]
    public void A_pointer_page_names_as_many_data_pages_as_its_bytes_allow(long pageSize, long slots)
    {
        FirebirdPointerPages.Slots(pageSize).Should().Be(slots);
        FirebirdPointerPages.Bytes(2, pageSize).Should().Be(2 * slots * pageSize);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void The_bound_is_not_below_the_data_pages_the_server_counted(string version)
    {
        // Ten pointer pages for BIG_A, three for BIG_B, at the recorded database's page size of 8192.
        foreach ((string table, long pointerPages) in new[] { ("BIG_A", 10L), ("BIG_B", 3L) })
        {
            FirebirdTableSize measured = FirebirdStatisticsOutput.Parse(Recorded(version)).Single(x => x.Table == table);

            (FirebirdPointerPages.Slots(8192) * pointerPages).Should().BeGreaterThanOrEqualTo(measured.DataPages);
        }
    }
}
