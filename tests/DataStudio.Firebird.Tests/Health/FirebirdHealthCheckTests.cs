using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Health;
using DataStudio.Firebird.Services.Health.Checks;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Health;

/// <summary>Each check's judgement on stated facts: what it fires on, what it stays quiet about, and its edges.</summary>
public sealed class FirebirdHealthCheckTests
{
    private static readonly DateTimeOffset Now = ActivitySamples.ReadAt;

    private static FirebirdHealthEvaluation Evaluation(IReadOnlyList<HealthSample>? samples = null) =>
        new(Now, NoStudioRuntime.Instance, new HealthHistoryView(samples ?? []));

    private static FirebirdActivitySnapshot Idle() => ActivitySamples.Empty() with
    {
        State = new FirebirdDatabaseState(20_000, true, false, 0),
        OwnWire = new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", true),
    };

    // ------------------------------------------------------------------------------------------------------------ F01

    private static FirebirdActivitySnapshot Held(long behind, TimeSpan age, long sweepInterval = 20_000, string program = "nightly") => Idle() with
    {
        State = new FirebirdDatabaseState(sweepInterval, true, false, 0),
        Gap = new FirebirdTransactionGap(1_000, 1_000_000, 1_000_000, 1_000_000 + behind),
        Connections = [ActivitySamples.Connection(7, "APP_USER", program)],
        Transactions = [new FirebirdActivityTransaction(1_000_000, 7, true, 1, false, 1_000_000, age)],
    };

    private static HealthVerdict F01(FirebirdActivitySnapshot snapshot, bool monitoring = true) =>
        new CleanupHeldBackCheck().Evaluate(new FirebirdCleanupFacts(snapshot, monitoring), Evaluation());

    [Fact]
    public void An_old_transaction_holding_cleanup_back_is_found_with_its_holder_behind_the_activity_gate()
    {
        HealthFinding finding = F01(Held(50_000, TimeSpan.FromHours(2))).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Title.Should().NotContain("APP_USER").And.NotContain("nightly");
        finding.Evidence.Where(static x => x.Gate == HealthGate.None).Select(static x => x.Label)
            .Should().Equal("Oldest snapshot", "Next transaction", "Transactions cleanup waits behind", "Threshold");
        finding.Evidence.Where(static x => x.Gate == HealthGate.Activity).Select(static x => x.Label + "=" + x.Value)
            .Should().Equal("Held by connection=7", "Open for=2 h", "User=APP_USER", "Program=nightly", "Address=10.0.0.5");
        finding.Remedy!.Kind.Should().Be(HealthRemedyKind.Repair);
        finding.Remedy.Code.Should().Contain("mon$transactions");
        finding.Link!.Route.Should().Be("firebird/activity");
        finding.Reference!.Url.Should().StartWith("https://firebirdsql.org/");

        F01(Held(50_000, TimeSpan.FromHours(2)), monitoring: false).Findings.Single().Link.Should().BeNull("the page is not there");
    }

    [Theory]
    [InlineData(20_000, 11, null)]
    [InlineData(20_001, 10, null)]
    [InlineData(20_001, 11, "Warning")]
    [InlineData(200_000, 11, "Warning")]
    [InlineData(200_001, 11, "Critical")]
    public void The_thresholds_of_an_old_transaction(long behind, int minutes, string? expected)
    {
        HealthVerdict verdict = F01(Held(behind, TimeSpan.FromMinutes(minutes)));

        verdict.Findings.Select(static x => x.Severity.ToString()).Should().Equal(expected is null ? [] : new[] { expected });

        // The Overview and Monitoring show the number, so the check says it where it finds nothing.
        verdict.Note.Should().Be(expected is null ? FirebirdWords.HealthCleanupWaits(behind, 20_000, 10) : null);
    }

    [Fact]
    public void A_larger_sweep_interval_is_the_threshold()
    {
        F01(Held(80_000, TimeSpan.FromHours(1), sweepInterval: 100_000)).Findings.Should().BeEmpty();
        F01(Held(100_001, TimeSpan.FromHours(1), sweepInterval: 100_000)).Findings.Should().ContainSingle();
    }

    [Fact]
    public void The_studios_own_reads_are_never_named_and_an_old_transaction_hides_behind_no_name()
    {
        // A read-only read committed transaction of isolation 2, as under ReadConsistency off or on 3.0, holds nothing back whatever its age.
        FirebirdActivitySnapshot own = Held(50_000, TimeSpan.FromHours(2), program: "Data Studio 0123456789abcdef") with
        {
            Transactions = [new FirebirdActivityTransaction(1_000_000, 7, true, 2, true, 1_000_000, TimeSpan.FromHours(2))],
        };

        F01(own).Findings.Should().BeEmpty();

        // A snapshot transaction older than the threshold is no read of the studio's, whatever its program says of itself.
        F01(Held(50_000, TimeSpan.FromHours(2), program: "Data Studio")).Findings.Should().ContainSingle();
        F01(Held(50_000, TimeSpan.FromMinutes(3), program: "Data Studio")).Findings.Should().BeEmpty();
    }

    // ------------------------------------------------------------------------------------------------------------ F02

    private static HealthVerdict F02(long interval, long distance, bool readOnly = false) => new SweepOffCheck().Evaluate(
        Idle() with { State = new FirebirdDatabaseState(interval, true, readOnly, 0), Gap = new FirebirdTransactionGap(100, 200, 100 + distance, 100 + distance + 1) },
        Evaluation());

    [Theory]
    [InlineData(20_000, 50_000, null)]
    [InlineData(0, 0, "Info")]
    [InlineData(0, 20_000, "Info")]
    [InlineData(0, 20_001, "Warning")]
    public void The_sweep_interval_at_zero(long interval, long distance, string? expected)
    {
        HealthVerdict verdict = F02(interval, distance);

        verdict.Findings.Select(static x => x.Severity.ToString()).Should().Equal(expected is null ? [] : new[] { expected });
        verdict.Findings.Should().OnlyContain(x => x.Remedy!.Code == "gfix -housekeeping 20000 <database>");
    }

    [Fact]
    public void A_read_only_database_has_nothing_to_sweep() => F02(0, 50_000, readOnly: true).Findings.Should().BeEmpty();

    // ------------------------------------------------------------------------------------------------------------ F03

    [Theory]
    [InlineData(199, null)]
    [InlineData(200, "Warning")]
    [InlineData(239, "Warning")]
    [InlineData(240, "Critical")]
    [InlineData(255, "Critical")]
    public void A_table_near_the_limit_of_record_formats(int format, string? expected)
    {
        HealthVerdict verdict = new RecordFormatsCheck().Evaluate([new FirebirdRecordFormatRow("ORDERS", format)], Evaluation());

        verdict.Findings.Select(static x => x.Severity.ToString()).Should().Equal(expected is null ? [] : new[] { expected });
        verdict.Findings.Should().OnlyContain(x => x.Subject == "ORDERS" && x.Remedy!.Code.StartsWith("gbak ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_application_is_stopped_before_the_backup_that_starts_the_record_formats_again()
    {
        HealthFinding finding = new RecordFormatsCheck().Evaluate([new FirebirdRecordFormatRow("ORDERS", 210)], Evaluation()).Findings.Single();

        finding.Remedy!.Explanation.Should().StartWith("Stop the application before the backup: what is written after the backup starts is not in it.")
            .And.Contain("restore it under a new name").And.Contain("check");
    }

    // ------------------------------------------------------------------------------------------------------------ F05

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void Forced_writes_off_on_a_database_that_is_written(bool forced, bool readOnly, bool found)
    {
        HealthVerdict verdict = new ForcedWritesCheck().Evaluate(Idle() with { State = new FirebirdDatabaseState(20_000, forced, readOnly, 0) }, Evaluation());

        verdict.Findings.Should().HaveCount(found ? 1 : 0);
        verdict.Findings.Should().OnlyContain(x => x.Severity == HealthSeverity.Warning && x.Remedy!.Code == "gfix -write sync <database>");
    }

    // ------------------------------------------------------------------------------------------------------------ F06 - F08

    private static FirebirdHealthIndexRow Index(
        string name,
        string[]? columns = null,
        bool unique = false,
        bool inactive = false,
        bool descending = false,
        double? selectivity = null,
        string? constraint = null,
        string? expression = null,
        string? condition = null,
        string table = "T",
        string? constraintName = null) =>
        new(name, table, unique, inactive, descending, selectivity, constraint, expression, condition, columns ?? (expression is null ? ["A"] : []), constraintName);

    [Fact]
    public void An_inactive_index_is_found_with_the_statement_that_switches_it_on()
    {
        HealthFinding finding = new InactiveIndexCheck()
            .Evaluate([Index("IDX_OFF", inactive: true), Index("IDX_ON", ["B"])], Evaluation()).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Subject.Should().Be("IDX_OFF");
        finding.Remedy!.Code.Should().Be("ALTER INDEX IDX_OFF ACTIVE;");
        finding.Remedy.Kind.Should().Be(HealthRemedyKind.Migration);
    }

    [Fact]
    public void An_inactive_index_of_a_constraint_is_a_warning_and_is_never_to_be_dropped()
    {
        HealthFinding finding = new InactiveIndexCheck()
            .Evaluate([Index("IDX_KEY", inactive: true, unique: true, constraint: "PRIMARY KEY", constraintName: "PK_T")], Evaluation()).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.WhyItMatters.Should().Contain("PK_T").And.Contain("is not enforced while its index is inactive").And.Contain("may be in the table already");
        finding.Evidence.Select(static x => x.Value).Should().Contain("PK_T (PRIMARY KEY)");
        finding.Remedy!.Explanation.Should().NotContain("refers to");
        new InactiveIndexCheck().Evaluate([Index("FK_T", inactive: true, constraint: "FOREIGN KEY")], Evaluation()).Findings.Single()
            .Remedy!.Explanation.Should().StartWith("Switch on the index of the key it refers to first", "Firebird refuses a foreign key whose partner is inactive");
        finding.Remedy!.Code.Should().Be("ALTER INDEX IDX_KEY ACTIVE;");
        finding.Remedy.Explanation.Should().Contain("fails until").And.NotContain("Drop").And.NotContain("drop");
    }

    [Fact]
    public void The_statements_that_need_a_table_to_themselves_say_so()
    {
        HealthFinding[] findings =
        [
            .. new InactiveIndexCheck().Evaluate([Index("IDX_OFF", inactive: true)], Evaluation()).Findings,
            .. new InactiveIndexCheck().Evaluate([Index("IDX_KEY", inactive: true, constraint: "UNIQUE", constraintName: "U_T")], Evaluation()).Findings,
            .. F09(Reads(0, 0), Reads(5_000_000, 0)).Findings,
            .. F10(("LOG", FirebirdUniqueIndex.None)).Findings,
        ];

        findings.Should().HaveCount(4).And.OnlyContain(static x => x.Remedy!.Explanation!.Contains("\"object is in use\"", StringComparison.Ordinal));
    }

    private static HealthFinding[] F07(params FirebirdHealthIndexRow[] indexes) => [.. new RedundantIndexCheck().Evaluate(indexes, Evaluation()).Findings];

    [Fact]
    public void Two_indexes_of_the_same_columns_are_one_warning_and_a_leading_part_is_information()
    {
        HealthFinding same = F07(Index("IX_1", ["A", "B"]), Index("IX_2", ["A", "B"])).Single();
        same.Severity.Should().Be(HealthSeverity.Warning);
        same.Subject.Should().Be("IX_2");
        same.Remedy!.Code.Should().Be("DROP INDEX IX_2;");

        HealthFinding prefix = F07(Index("IX_A", ["A"]), Index("IX_AB", ["A", "B"])).Single();
        prefix.Severity.Should().Be(HealthSeverity.Info);
        prefix.Subject.Should().Be("IX_A");
    }

    [Fact]
    public void A_key_direction_order_expression_and_condition_keep_indexes_apart()
    {
        F07(Index("IX_1", ["A", "B"]), Index("IX_2", ["B", "A"])).Should().BeEmpty("the order of the columns");
        F07(Index("IX_1"), Index("IX_2", descending: true)).Should().BeEmpty("the direction is the whole index's");
        F07(Index("IX_1", table: "T"), Index("IX_2", table: "U")).Should().BeEmpty("another table");
        F07(Index("IX_1", inactive: true), Index("IX_2")).Should().BeEmpty("an inactive index does nothing");
        F07(Index("UQ", unique: true, constraint: "UNIQUE"), Index("PK", unique: true, constraint: "PRIMARY KEY")).Should().BeEmpty("constraints are kept");
        F07(Index("IX_U", unique: true), Index("IX_2")).Select(static x => x.Subject).Should().Equal("IX_2");
        F07(Index("RDB$FOREIGN1", constraint: "FOREIGN KEY"), Index("IX_2")).Select(static x => x.Subject).Should().Equal("IX_2");

        F07(Index("IX_1", expression: "(upper(a))"), Index("IX_2", expression: "(upper(a))")).Should().ContainSingle();
        F07(Index("IX_1", expression: "(upper(a))"), Index("IX_2", expression: "(lower(a))")).Should().BeEmpty();
        F07(Index("IX_1", expression: "(upper(a))"), Index("IX_2")).Should().BeEmpty("an expression is not a column");
        F07(Index("IX_1", condition: "where a > 0"), Index("IX_2", condition: "where a > 0")).Should().ContainSingle();
        F07(Index("IX_1", condition: "where a > 0"), Index("IX_2")).Should().BeEmpty("a partial index holds other rows");
    }

    private static HealthFinding[] F08(params FirebirdHealthIndexRow[] indexes) => [.. new LowSelectivityCheck().Evaluate(indexes, Evaluation()).Findings];

    [Fact]
    public void An_index_of_few_values_is_found_and_the_others_are_not()
    {
        // The key says the table has a thousand rows at least.
        FirebirdHealthIndexRow key = Index("PK_T", ["ID"], unique: true, selectivity: 0.001, constraint: "PRIMARY KEY");
        HealthFinding finding = F08(key, Index("IX_FLAG", selectivity: 0.25)).Single();
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Remedy!.Code.Should().Be("SET STATISTICS INDEX IX_FLAG;");
        finding.Evidence.Select(static x => x.Value).Should().Contain("0.25").And.Contain("4");

        F08(key, Index("IX", selectivity: 0.1)).Should().BeEmpty("the threshold is not above itself");
        F08(key, Index("IX", selectivity: 0)).Should().BeEmpty("never calculated");
        F08(key, Index("IX", selectivity: null)).Should().BeEmpty();
        F08(key, Index("IX", selectivity: 0.5, unique: true)).Should().BeEmpty();
        F08(key, Index("IX", selectivity: 0.5, constraint: "FOREIGN KEY")).Should().BeEmpty();
        F08(key, Index("IX", ["A", "B"], selectivity: 0.5)).Should().BeEmpty("one column only");
        F08(key, Index("IX", selectivity: 0.5, expression: "(upper(a))")).Should().BeEmpty();
        F08(key, Index("IX", selectivity: 0.5, inactive: true)).Should().BeEmpty();
        F08(key, Index("IX", selectivity: 0.5), Index("IX_AB", ["A", "B"], selectivity: 0.01)).Should().BeEmpty("F07 says to drop it");
    }

    [Fact]
    public void An_index_is_judged_only_where_the_statistics_prove_a_table_of_some_size()
    {
        FirebirdHealthIndexRow key = Index("PK_T", ["ID"], unique: true, selectivity: 0.001, constraint: "PRIMARY KEY");

        F08(key, Index("IX", selectivity: 0.5, condition: "where a > 0")).Should().BeEmpty("a partial index is over a part of the rows");

        // A lookup table of five rows: every one of its values is different, and each index says 0.2.
        F08(Index("PK_T", ["ID"], unique: true, selectivity: 0.2, constraint: "PRIMARY KEY"), Index("IX", selectivity: 0.2)).Should().BeEmpty();
        F08(Index("IX", selectivity: 0.5)).Should().BeEmpty("the judged index says of two rows and no more");

        F08(Index("PK_T", ["ID"], unique: true, selectivity: 1.0 / 999, constraint: "PRIMARY KEY"), Index("IX", selectivity: 0.5)).Should().BeEmpty();
        F08(Index("PK_T", ["ID"], unique: true, selectivity: 1.0 / 1000, constraint: "PRIMARY KEY"), Index("IX", selectivity: 0.5)).Should().ContainSingle();

        // What says nothing of the whole table: an index of another, a partial one, an inactive one and one never calculated.
        F08(
            Index("PK_U", ["ID"], unique: true, selectivity: 0.001, table: "U"),
            Index("IX_PART", ["ID"], selectivity: 0.001, condition: "where a > 0"),
            Index("IX_OFF", ["ID"], selectivity: 0.001, inactive: true),
            Index("IX_NEVER", ["ID"], selectivity: 0),
            Index("IX", selectivity: 0.5)).Should().BeEmpty();
    }

    // ------------------------------------------------------------------------------------------------------------ F09

    private static FirebirdActivitySnapshot Reads(long sequential, long indexed, string? started = "today") => Idle() with
    {
        RecordReads = 10_000_000 + sequential + indexed,
        ServerStarted = started,
        Tables = [new FirebirdTableReads("BIG", sequential, indexed)],
    };

    private static HealthSample Taken(FirebirdActivitySnapshot snapshot) =>
        new(Now - TimeSpan.FromMinutes(1), new SequentialReadsCheck().Sample(snapshot).ToDictionary(static x => x.Series, static x => x.Value));

    private static HealthVerdict F09(FirebirdActivitySnapshot before, FirebirdActivitySnapshot now) =>
        new SequentialReadsCheck().Evaluate(now, Evaluation([Taken(before)]));

    [Fact]
    public void Many_records_read_one_after_another_between_two_checks_are_found()
    {
        HealthFinding finding = F09(Reads(5, 5), Reads(1_000_006, 5)).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Subject.Should().Be("BIG");
        finding.Evidence.Select(static x => x.Value).Should().Contain("1,000,001").And.Contain("100 %").And.Contain("1 min");
        finding.Remedy!.Code.Should().Be("CREATE INDEX <index_name> ON BIG (<column>);");
    }

    [Theory]
    [InlineData(1_000_000, 0, false)]
    [InlineData(1_000_001, 0, true)]
    [InlineData(1_800_000, 200_000, false)]
    [InlineData(1_900_000, 200_000, true)]
    public void The_thresholds_of_sequential_reads(long sequential, long indexed, bool found)
    {
        F09(Reads(0, 0), Reads(sequential, indexed)).Findings.Should().HaveCount(found ? 1 : 0);
    }

    [Fact]
    public void Sequential_reads_need_a_check_before_and_a_server_that_did_not_start_again()
    {
        HealthVerdict first = new SequentialReadsCheck().Evaluate(Reads(5_000_000, 0), Evaluation());
        first.Findings.Should().BeEmpty();
        first.Note.Should().Contain("the next one judges them");

        F09(Reads(0, 0, "yesterday"), Reads(5_000_000, 0, "today")).Note.Should().Contain("The server opened the database again since the check before");
        F09(Reads(6_000_000, 0), Reads(5_000_000, 0)).Note.Should().Contain("opened the database again", "a counter that went back");
    }

    [Fact]
    public void A_table_that_was_not_listed_before_had_read_nothing_unless_the_list_was_cut()
    {
        FirebirdActivitySnapshot before = Reads(0, 0) with { Tables = [] };

        F09(before, Reads(5_000_000, 0)).Findings.Should().ContainSingle().Which.Evidence.Select(static x => x.Value).Should().Contain("5,000,000");
        F09(before with { MoreTables = true }, Reads(5_000_000, 0)).Findings.Should().BeEmpty("it may have been past the cut, with reads of its own");
    }

    // ------------------------------------------------------------------------------------------------------------ F10 - F13

    private static HealthVerdict F10(params (string Table, FirebirdUniqueIndex UniqueIndex)[] tables) => F10(true, tables);

    private static HealthVerdict F10(bool replication, params (string Table, FirebirdUniqueIndex UniqueIndex)[] tables) => new KeylessTableCheck().Evaluate(
        new FirebirdKeylessFacts([.. tables.Select(static x => new FirebirdKeylessTableRow(x.Table, x.UniqueIndex))], replication), Evaluation());

    [Fact]
    public void What_is_said_of_replication_is_said_by_the_case()
    {
        F10(("LOG", FirebirdUniqueIndex.None)).Findings.Single().WhyItMatters.Should().Contain("an update or a delete of it stops replication");
        F10(("LOG", FirebirdUniqueIndex.EveryRow)).Findings.Single().WhyItMatters.Should().Contain("replication finds its rows by the unique index").And.Contain("two rows hold NULL");
        F10(("LOG", FirebirdUniqueIndex.SomeRows)).Findings.Single().WhyItMatters.Should().Contain("stores an update as a second row");
        F10(false, ("LOG", FirebirdUniqueIndex.None)).Findings.Single().WhyItMatters.Should().NotContain("replication");
    }

    [Fact]
    public void A_table_with_no_key_is_found()
    {
        HealthFinding finding = F10(("LOG", FirebirdUniqueIndex.None)).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Subject.Should().Be("LOG");
        finding.Remedy!.Code.Should().Be("ALTER TABLE LOG ADD CONSTRAINT <constraint_name> PRIMARY KEY (<column>);");
        F10().Findings.Should().BeEmpty();
    }

    [Fact]
    public void A_disabled_trigger_is_found_with_a_quoted_name_where_it_needs_one()
    {
        HealthFinding[] findings =
        [
            .. new DisabledTriggerCheck().Evaluate(
                [new FirebirdDisabledTriggerRow("TRG_A", "ORDERS"), new FirebirdDisabledTriggerRow("on Connect", null)], Evaluation()).Findings,
        ];

        findings.Should().OnlyContain(static x => x.Severity == HealthSeverity.Info);
        findings.Select(static x => x.Remedy!.Code).Should().Equal("ALTER TRIGGER TRG_A ACTIVE;", "ALTER TRIGGER \"on Connect\" ACTIVE;");
        findings[1].Evidence.Should().Contain(static x => x.Label == "Of" && x.Value == "the database");
        new DisabledTriggerCheck().Evaluate([], Evaluation()).Findings.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void The_console_on_the_applications_login(bool consoleOn, bool ownLogin, bool found)
    {
        HealthVerdict verdict = new ConsoleLoginCheck().Evaluate(new FirebirdConsoleLoginFacts(consoleOn, ownLogin), Evaluation());

        verdict.Findings.Should().HaveCount(found ? 1 : 0);
        verdict.Findings.Should().OnlyContain(x => x.Severity == HealthSeverity.Warning && x.Remedy!.Code.Contains("ConsoleDataSource"));
    }

    private static HealthVerdict F13(FirebirdOwnWire? wire) => new WireEncryptionCheck().Evaluate(Idle() with { OwnWire = wire }, Evaluation());

    [Fact]
    public void Requiring_encryption_takes_a_restart_and_refuses_a_client_that_cannot_encrypt()
    {
        HealthFinding finding = F13(new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", false)).Findings.Single();

        finding.Remedy!.Explanation.Should().Contain("restart the server").And.Contain("every client").And.Contain("Legacy_Auth").And.Contain("refused");
        finding.Reference!.Url.Should().EndWith("#fbconf-wire-crypt");
    }

    /// <summary>A finding that names a table, an index or a trigger leads to it in the browser; the documentation link stays beside it.</summary>
    [Fact]
    public void A_finding_about_an_object_links_to_its_page()
    {
        HealthFinding format = new RecordFormatsCheck().Evaluate([new FirebirdRecordFormatRow("ORDERS", 210)], Evaluation()).Findings.Single();
        HealthFinding off = new InactiveIndexCheck().Evaluate([Index("IDX_OFF", inactive: true, table: "ORDERS")], Evaluation()).Findings.Single();
        HealthFinding redundant = F07(Index("IX_B", ["A"], table: "ORDERS"), Index("IX_A", ["A"], table: "ORDERS")).Single();
        HealthFinding keyless = F10(("LOG", FirebirdUniqueIndex.None)).Findings.Single();
        HealthFinding[] triggers =
        [
            .. new DisabledTriggerCheck().Evaluate(
                [new FirebirdDisabledTriggerRow("TRG_A", "ORDERS"), new FirebirdDisabledTriggerRow("on Connect", null)], Evaluation()).Findings,
        ];

        Href(format).Should().Be("firebird/database/object?schema=PUBLIC&name=ORDERS");
        Href(off).Should().Be("firebird/database/object?schema=PUBLIC&name=ORDERS&tab=keys");
        Href(redundant).Should().Be("firebird/database/object?schema=PUBLIC&name=ORDERS&tab=keys");
        Href(keyless).Should().Be("firebird/database/object?schema=PUBLIC&name=LOG&tab=keys");
        Href(triggers[0]).Should().Be("firebird/database/object?schema=PUBLIC&name=ORDERS&tab=triggers");
        Href(triggers[1]).Should().Be("firebird/database?kind=triggers&q=on%20Connect", "a database trigger has no page of its own");

        format.Reference.Should().NotBeNull();

        static string Href(HealthFinding finding) => HealthLinks.To("store", finding.Link!.Route, null, finding.Link.Query);
    }

    /// <summary>A check's tier says what it may cost. Where its numbers come from the monitoring tables, the page does not call them the catalog.</summary>
    [Fact]
    public void The_checks_over_the_monitoring_tables_say_that_they_read_the_activity()
    {
        var reading = HealthRegistry.Discover(typeof(ForcedWritesCheck).Assembly)
            .Select(static x => HealthRegistry.Describe(x, runtime: null, titleOf: null))
            .Where(static x => x.Reads == HealthCheckAttributeBase.ReadsActivity)
            .Select(static x => x.Code)
            .Order(StringComparer.Ordinal);

        reading.Should().Equal("F01", "F02", "F04", "F05", "F09", "F13");
    }

    [Fact]
    public void A_finding_about_an_object_names_it_in_its_title()
    {
        FirebirdHealthIndexRow key = Index("PK_T", ["ID"], unique: true, selectivity: 0.001, constraint: "PRIMARY KEY");

        string[] titles =
        [
            .. new RecordFormatsCheck().Evaluate([new FirebirdRecordFormatRow("ORDERS", 210)], Evaluation()).Findings.Select(static x => x.Title),
            .. new InactiveIndexCheck().Evaluate([Index("IDX_OFF", inactive: true)], Evaluation()).Findings.Select(static x => x.Title),
            .. new InactiveIndexCheck().Evaluate([Index("IDX_KEY", inactive: true, constraint: "UNIQUE", constraintName: "U_T")], Evaluation()).Findings.Select(static x => x.Title),
            .. F07(Index("IX_B", ["A"]), Index("IX_A", ["A"])).Select(static x => x.Title),
            .. F07(Index("IX_A", ["A"]), Index("IX_AB", ["A", "B"])).Select(static x => x.Title),
            .. F08(key, Index("IX_FLAG", ["FLAG"], selectivity: 0.5)).Select(static x => x.Title),
            .. F09(Reads(0, 0), Reads(5_000_000, 0)).Findings.Select(static x => x.Title),
            .. F10(("AUDIT_LOG", FirebirdUniqueIndex.None)).Findings.Select(static x => x.Title),
            .. new DisabledTriggerCheck().Evaluate([new FirebirdDisabledTriggerRow("TRG_A", "ORDERS")], Evaluation()).Findings.Select(static x => x.Title),
        ];

        titles.Should().Equal(
            "Table ORDERS is near its limit of record formats",
            "Index IDX_OFF is switched off",
            "Constraint U_T is not enforced: index IDX_KEY is switched off",
            "Index IX_B is redundant: IX_A already answers every lookup it answers",
            "Index IX_A is redundant: IX_AB already answers every lookup it answers",
            "Index IX_FLAG filters little",
            "Table BIG is read from end to end",
            "Table AUDIT_LOG has no key",
            "Trigger TRG_A is switched off");
    }

    [Fact]
    public void An_unencrypted_connection_over_the_network_is_found()
    {
        HealthFinding finding = F13(new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", false)).Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Remedy!.Code.Should().Be("WireCrypt = Required");
        finding.Evidence.Single(static x => x.Label == "Address the server sees").Gate.Should().Be(HealthGate.Activity);
    }

    [Theory]
    [InlineData("TCPv4", "10.0.0.7/50123", true)]
    [InlineData("XNET", "10.0.0.7", false)]
    [InlineData(null, null, false)]
    [InlineData("TCPv4", "127.0.0.1/50123", false)]
    [InlineData("TCPv6", "::1", false)]
    [InlineData("TCPv6", "::ffff:127.0.0.1/50123", false)]
    [InlineData("TCPv4", "localhost", false)]
    public void Encrypted_local_and_non_network_connections_are_quiet(string? protocol, string? address, bool encrypted)
    {
        F13(new FirebirdOwnWire(protocol, address, encrypted)).Findings.Should().BeEmpty();
        F13(null).Findings.Should().BeEmpty("a login that is shown no row of its own");
    }

    // ------------------------------------------------------------------------------------------------------------ the module's own words

    [Fact]
    public async Task The_sweeps_facts_are_judged_and_who_sees_only_itself_is_told_so()
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider host = HealthBed.Build(
            ActivitySamples.Busy() with { SeesEveryConnection = false, State = new FirebirdDatabaseState(0, false, false, 0), OwnWire = new FirebirdOwnWire("TCPv4", "10.0.0.7", null) });

        HealthReport report = await HealthBed.ReportAsync(host);

        foreach (string code in (string[]) ["F01", "F09"])
        {
            HealthCheckStatus status = report.Status(code);
            status.Outcome.Should().Be(HealthCheckOutcome.Unavailable, code);
            status.Problem.Should().Contain("only the connections of its own user");
            report.Of(code).Should().BeEmpty();
        }

        report.Status("F13").Outcome.Should().Be(HealthCheckOutcome.NotApplicable, "3.0 does not say");
        report.Status("F13").Note.Should().Contain("3.0");
        report.Of("F02").Should().ContainSingle();
        report.Of("F05").Should().ContainSingle();

        // A check that reads the catalog could not: the engine did not load, and the row says so without a word of the connection string.
        HealthCheckStatus catalog = report.Status("F10");
        catalog.Outcome.Should().Be(HealthCheckOutcome.Failed);
        catalog.Problem.Should().Be(FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess)).And.NotContain("apppw");
    }

    [Fact]
    public async Task A_connection_that_goes_through_no_network_has_no_wire_to_encrypt()
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider host = HealthBed.Build(Idle() with { OwnWire = new FirebirdOwnWire(null, null, null) });

        HealthReport report = await HealthBed.ReportAsync(host);

        report.Status("F13").Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
        report.Status("F13").Note.Should().Be(FirebirdWords.HealthNoWire);
    }

    [Fact]
    public async Task A_server_that_counts_reads_for_each_connection_has_no_F09()
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider host = HealthBed.Build(Idle() with { KeptDatabaseWide = false });

        HealthReport report = await HealthBed.ReportAsync(host);

        report.Status("F09").Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
        report.Status("F09").Note.Should().Contain("Classic");
    }

    [Fact]
    public async Task What_is_said_of_a_persons_connection_is_shown_past_the_activity_gate_alone()
    {
        FirebirdActivitySnapshot busy = ActivitySamples.Busy() with
        {
            State = new FirebirdDatabaseState(20_000, true, false, 0),
            OwnWire = new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", false),
        };

        using (Microsoft.Extensions.DependencyInjection.ServiceProvider host = HealthBed.Build(busy))
        {
            HealthReport report = await HealthBed.ReportAsync(host);

            // The pieces stay, each with why it is withheld in place of what it said.
            IReadOnlyList<HealthEvidence> held = report.Of("F01").Single().Evidence;
            string[] personal = ["Held by connection", "Open for", "User", "Program", "Address"];
            held.Where(x => personal.Contains(x.Label)).Should().HaveCount(personal.Length)
                .And.OnlyContain(static x => x.Value.StartsWith("withheld - ", StringComparison.Ordinal));
            held.Select(static x => x.Value).Should().NotContain("412").And.NotContain("nightly-export");
            report.Of("F13").Single().Evidence.Select(static x => x.Value).Should().NotContain("10.0.0.7/50123");
            report.Of("F01").Single().Finding.Link.Should().BeNull("Monitoring is not there to open");
        }

        using (Microsoft.Extensions.DependencyInjection.ServiceProvider host = HealthBed.Build(busy, static options => options.Capabilities.ViewDatabaseActivity = true))
        {
            HealthReport report = await HealthBed.ReportAsync(host);

            report.Of("F01").Single().Evidence.Select(static x => x.Value).Should().Contain("412").And.Contain("nightly-export");
            report.Of("F13").Single().Evidence.Select(static x => x.Value).Should().Contain("10.0.0.7/50123");
            report.Of("F01").Single().Finding.Link.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task The_console_switched_on_without_a_login_of_its_own_is_found_from_the_configuration()
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider off = HealthBed.Build(Idle());
        using Microsoft.Extensions.DependencyInjection.ServiceProvider on = HealthBed.Build(Idle(), static options => options.Capabilities.RunSql = true);
        using Microsoft.Extensions.DependencyInjection.ServiceProvider own = HealthBed.Build(Idle(), static options =>
        {
            options.Capabilities.RunSql = true;
            options.ConsoleDataSource = static _ => new CountingFirebirdDataSource(HealthBed.ConnectionString);
        });
        using Microsoft.Extensions.DependencyInjection.ServiceProvider readOnly = HealthBed.Build(Idle(), static options =>
        {
            options.Capabilities.RunSql = true;
            options.ReadOnly = true;
        });

        (await HealthBed.ReportAsync(off)).Of("F12").Should().BeEmpty();
        (await HealthBed.ReportAsync(on)).Of("F12").Should().ContainSingle();
        (await HealthBed.ReportAsync(own)).Of("F12").Should().BeEmpty();
        (await HealthBed.ReportAsync(readOnly)).Of("F12").Should().BeEmpty();
    }
}
