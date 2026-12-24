using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests;

/// <summary>Whose a connection is, who holds cleanup back and what grew between two reads.</summary>
public class FirebirdActivityAnalysisTests
{
    [Theory]
    [InlineData("Data Studio", true)]
    [InlineData("Data Studio 0123456789abcdef", true)]
    [InlineData("Data Studios", false)]
    [InlineData("data studio", false)]
    [InlineData(@"C:\Program Files\Firebird\isql.exe", false)]
    [InlineData(null, false)]
    public void A_studio_connection_is_told_by_the_start_of_its_application_name(string? program, bool studio) =>
        FirebirdActivityAnalysis.IsStudio(program).Should().Be(studio);

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, true, true)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(3, false, true)]
    [InlineData(3, true, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    public void Only_a_read_only_transaction_of_mode_2_or_3_holds_nothing_back(int isolation, bool readOnly, bool holds) =>
        new FirebirdActivityTransaction(10, 1, false, isolation, readOnly, 10, TimeSpan.Zero).CanHoldCleanup.Should().Be(holds);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 20)]
    [InlineData(2, 50)]
    [InlineData(3, 50)]
    [InlineData(4, 20)]
    public void Modes_0_1_and_4_wait_behind_the_oldest_transaction_that_ran_when_they_began(int isolation, long pin) =>
        new FirebirdActivityTransaction(50, 1, false, isolation, false, 20, TimeSpan.Zero).Pin.Should().Be(pin);

    [Fact]
    public void The_holder_is_the_transaction_cleanup_waits_behind()
    {
        // The later snapshot saw transaction 20 running when it began, so it waits behind 20; the writer of mode 2 waits behind itself alone.
        FirebirdActivityTransaction writer = new(30, 1, false, 2, false, 20, TimeSpan.FromHours(2));
        FirebirdActivityTransaction snapshot = new(50, 2, false, 1, true, 20, TimeSpan.FromMinutes(1));
        FirebirdActivityTransaction reader = new(10, 3, false, 2, true, 10, TimeSpan.FromHours(9));

        FirebirdTransactionGap gap = new(10, 20, 20, 60);

        FirebirdActivityAnalysis.Holder([reader, writer, snapshot], gap, seesEveryConnection: true).Should().Be(snapshot);
        FirebirdActivityAnalysis.Holder([reader], gap, seesEveryConnection: true).Should().BeNull();
    }

    [Fact]
    public void A_transaction_that_waits_behind_a_read_of_the_studios_own_is_not_the_holder()
    {
        // The application's saw 200 running when it began, so its own number to wait behind is 200 too: with the studio's read left out it would be the oldest.
        FirebirdActivityTransaction read = new(200, 1, true, 4, true, 200, TimeSpan.FromSeconds(25));
        FirebirdActivityTransaction application = new(950, 2, true, 1, false, 200, TimeSpan.FromMilliseconds(20));
        FirebirdActivitySnapshot snapshot = ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(100, 200, 200, 1000),
            Connections = [ActivitySamples.Connection(1, "STUDIO_RO", "Data Studio 01", own: true), ActivitySamples.Connection(2, "APP_USER", "orders-api")],
            Transactions = [read, application],
        };

        FirebirdActivityAnalysis.Holder(snapshot).Should().BeNull();
        FirebirdActivityAnalysis.HeldByStudio(snapshot).Should().BeTrue();

        // It goes, and the application's is the oldest by its own number.
        FirebirdActivitySnapshot after = snapshot with { Transactions = [application] };
        FirebirdActivityAnalysis.Holder(after).Should().Be(application);
        FirebirdActivityAnalysis.HeldByStudio(after).Should().BeFalse();
    }

    [Fact]
    public void Where_the_server_shows_one_users_transactions_alone_a_holder_is_named_only_when_it_is_as_old_as_the_oldest_snapshot()
    {
        FirebirdTransactionGap gap = new(100, 101, 101, 5000);
        FirebirdActivityTransaction young = new(4000, 1, false, 1, false, 101, TimeSpan.FromMinutes(1));
        FirebirdActivityTransaction old = new(101, 2, false, 1, false, 101, TimeSpan.FromHours(1));

        FirebirdActivityAnalysis.Holder([young], gap, seesEveryConnection: false).Should().BeNull();
        FirebirdActivityAnalysis.Holder([young, old], gap, seesEveryConnection: false).Should().Be(old);
        FirebirdActivityAnalysis.Holder([young], gap, seesEveryConnection: true).Should().Be(young, "it has kept the snapshot of the time it began in");
    }

    [Fact]
    public void A_transaction_that_does_not_explain_the_oldest_snapshot_is_never_named()
    {
        // What is left when more transactions are open than the list holds, and the one that holds cleanup back is past its end.
        FirebirdTransactionGap gap = new(2, 3, 3, 21_000);
        FirebirdActivityTransaction listed = new(20_105, 1, false, 2, false, 20_105, TimeSpan.FromHours(3));

        FirebirdActivityAnalysis.Holder([listed], gap, seesEveryConnection: true).Should().BeNull();
    }

    [Fact]
    public void Growth_is_counted_from_the_read_before_and_not_across_a_restart()
    {
        FirebirdActivitySnapshot before = ActivitySamples.Busy();
        FirebirdActivitySnapshot now = before with
        {
            RecordReads = 900,
            Tables = [new FirebirdTableReads("ORDERS", 450, 100), new FirebirdTableReads("NEW", 5, 0)],
        };

        FirebirdActivityAnalysis.Growth(before, now).Should().BeEquivalentTo(
            new Dictionary<string, FirebirdReadGrowth> { ["ORDERS"] = new(50, 0), ["NEW"] = new(5, 0) });

        FirebirdActivityAnalysis.Growth(null, now).Should().BeNull();
        FirebirdActivityAnalysis.Growth(before, now with { ServerStarted = "2026-12-23 09:00:00.0000 UTC" }).Should().BeNull();
        FirebirdActivityAnalysis.Growth(before, now with { RecordReads = 1 }).Should().BeNull();
        FirebirdActivityAnalysis.Growth(before, now with { Tables = [new FirebirdTableReads("ORDERS", 1, 100)] }).Should().BeNull();
    }

    [Fact]
    public void A_table_that_was_not_listed_before_had_read_nothing_unless_the_list_was_cut()
    {
        FirebirdActivitySnapshot before = ActivitySamples.Busy() with { Tables = [new FirebirdTableReads("ORDERS", 400, 100)], MoreTables = false };
        FirebirdActivitySnapshot now = before with
        {
            RecordReads = before.RecordReads + 1000,
            Tables = [new FirebirdTableReads("ORDERS", 450, 100), new FirebirdTableReads("NEW", 900, 7)],
        };

        // MON$ lists the tables that have been read: one that is not there has read nothing, and its first burst is all growth.
        FirebirdActivityAnalysis.Growth(before, now).Should().BeEquivalentTo(
            new Dictionary<string, FirebirdReadGrowth> { ["ORDERS"] = new(50, 0), ["NEW"] = new(900, 7) });

        // Of a list that was cut it may be one that was left out, with reads of its own: what it grew by is not known.
        FirebirdActivityAnalysis.Growth(before with { MoreTables = true }, now).Should().BeEquivalentTo(
            new Dictionary<string, FirebirdReadGrowth> { ["ORDERS"] = new(50, 0) });
    }

    [Fact]
    public void The_statement_handed_to_an_administrator_names_the_connection_by_its_number() =>
        FirebirdSessionHandOver.End(1234).Should().Be("DELETE FROM MON$ATTACHMENTS WHERE MON$ATTACHMENT_ID = 1234");
}
