using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Health;
using DataStudio.Sqlite.Services.Health.Checks;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Health;

/// <summary>L01 to L07, each over a real file that brings its state about, and each judgement's pure cases.</summary>
public sealed class SqliteHealthCheckTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SqliteHealthEvaluation Evaluation(HealthHistoryView? history = null) =>
        new(DateTimeOffset.UnixEpoch, NoStudioRuntime.Instance, history ?? HealthHistoryView.Empty);

    [Fact]
    public async Task A_database_with_nothing_to_say_has_every_check_checked_and_no_finding()
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE a (id INTEGER PRIMARY KEY, name TEXT)");

        HealthReport report = await bed.ReportAsync();

        report.Findings.Should().BeEmpty();
        report.Checks.Select(static x => x.Code).Should().Equal("L01", "L02", "L03", "L04", "L05", "L06", "L07");
        // Three of the checks cost what reading configuration does and read something else, which the Reads column then says.
        report.Checks.Where(static x => x.Code is "L04" or "L05" or "L07").Select(static x => x.Reads).Should().Equal("file", "file", "library");
        report.Checks.Should().OnlyContain(static x => x.Outcome == HealthCheckOutcome.Checked, "every check ran on a plain file");
        report.DeeperChecksExist.Should().BeFalse();
        report.StatementChecksExist.Should().BeFalse();
    }

    [Fact]
    public async Task L01_reports_a_foreign_key_no_index_leads_with_and_not_one_an_index_serves()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE p (id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, p1 INTEGER REFERENCES p, p2 INTEGER REFERENCES p)",
            "CREATE INDEX ix_c_p1 ON c (p1)");

        HealthReport report = await bed.ReportAsync();

        HealthReportFinding finding = report.Of("L01").Should().ContainSingle().Which;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Subject.Should().Be("main.c (p2) -> p");
        finding.Finding.Title.Should().Be("c.p2 has no index that serves its foreign key");
        finding.Finding.Remedy!.Kind.Should().Be(HealthRemedyKind.Migration);
        finding.Finding.Remedy.Code.Should().Be("CREATE INDEX \"idx_c_p2\" ON \"c\" (\"p2\");");
        finding.DocsUrl.Should().EndWith("sqlite.md#l01-foreign-key-without-an-index");

        // The remedy is a statement the database takes, and after it the finding is gone.
        bed.Sql(finding.Finding.Remedy.Code);
        (await bed.ReportAsync()).Of("L01").Should().BeEmpty();
    }

    [Fact]
    public async Task L01_statement_indexes_the_key_by_the_referenced_columns_collation_under_a_free_name()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE p (code TEXT COLLATE NOCASE PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, code TEXT REFERENCES p)",

            // Ordered by the pointing column's own collation: it serves no look-up of the key, and it holds the name the statement would take.
            "CREATE INDEX idx_c_code ON c (code)",
            "CREATE TABLE d (x TEXT)",
            "CREATE INDEX IDX_C_CODE_2 ON d (x)");

        HealthReportFinding finding = (await bed.ReportAsync()).Of("L01").Should().ContainSingle().Which;
        finding.Finding.Remedy!.Code.Should().Be("CREATE INDEX \"idx_c_code_3\" ON \"c\" (\"code\" COLLATE NOCASE);");

        bed.Sql(finding.Finding.Remedy.Code);
        HealthReport after = await bed.ReportAsync();
        after.Of("L01").Should().BeEmpty("the statement the finding names serves the key");
        after.Of("L02").Should().BeEmpty("an index of another collation does another job");
    }

    [Fact]
    public async Task L01_names_one_index_for_two_keys_it_would_serve_alike()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE p (id INTEGER PRIMARY KEY)",
            "CREATE TABLE q (id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, x INTEGER REFERENCES p REFERENCES q)");

        IReadOnlyList<HealthReportFinding> findings = (await bed.ReportAsync()).Of("L01");

        findings.Should().HaveCount(2);
        findings.Select(static x => x.Finding.Remedy!.Code).Distinct().Should().ContainSingle("one index serves both, and a second would be its duplicate")
            .Which.Should().Be("CREATE INDEX \"idx_c_x\" ON \"c\" (\"x\");");
    }

    [Fact]
    public async Task L01_and_L02_give_no_statement_for_a_table_a_store_owns()
    {
        using HealthBed bed = new();
        TwoTablesWithBothFindings(bed);

        HealthReport report = await bed.ReportAsync(register: static services =>
            services.AddScoped<IDatabaseDeclarationsSource>(static _ => new DeclaredTables(new DatabaseDeclarations(new OneStoreTable("owned"), ["main"], null))));

        foreach (string code in new[] { "L01", "L02" })
        {
            IReadOnlyList<HealthReportFinding> findings = report.Of(code);
            findings.Should().HaveCount(2);

            HealthFinding owned = findings.Single(static x => x.Finding.Evidence.Any(static e => e.Value == "owned")).Finding;
            owned.Remedy.Should().BeNull("the store makes its indexes again when it applies its schema");
            owned.WhyItMatters.Should().Contain("store's options");
            owned.Evidence.Should().ContainSingle(static x => x.Label == "Owned by").Which.Value.Should().Be("store \"shop\", document type \"order\"");

            HealthFinding mine = findings.Single(static x => x.Finding.Evidence.Any(static e => e.Value == "mine")).Finding;
            mine.Remedy.Should().NotBeNull("the application's own table keeps its statement");
            mine.WhyItMatters.Should().NotContain("store");
            mine.Evidence.Should().NotContain(static x => x.Label == "Owned by");
        }
    }

    [Fact]
    public async Task L01_and_L02_give_no_statement_when_whose_a_table_is_cannot_be_read()
    {
        using HealthBed bed = new();
        TwoTablesWithBothFindings(bed);

        HealthReport report = await bed.ReportAsync(register: static services =>
            services.AddScoped<IDatabaseDeclarationsSource>(static _ => new DeclaredTables(new DatabaseDeclarations(null, [], "The store would not build."))));

        IReadOnlyList<HealthReportFinding> findings = [.. report.Of("L01"), .. report.Of("L02")];

        findings.Should().HaveCount(4).And.OnlyContain(static x => x.Finding.Remedy == null, "a statement for a table that may be a store's is not given");
        findings.Should().OnlyContain(static x => x.Finding.WhyItMatters.Contains("could not be read", StringComparison.Ordinal));
    }

    private static void TwoTablesWithBothFindings(HealthBed bed) => bed.Sql(
        "CREATE TABLE p (id INTEGER PRIMARY KEY)",
        "CREATE TABLE owned (id INTEGER PRIMARY KEY, p INTEGER REFERENCES p, a TEXT)",
        "CREATE INDEX i1 ON owned (a)",
        "CREATE INDEX i2 ON owned (a)",
        "CREATE TABLE mine (id INTEGER PRIMARY KEY, p INTEGER REFERENCES p, a TEXT)",
        "CREATE INDEX i3 ON mine (a)",
        "CREATE INDEX i4 ON mine (a)");

    [Fact]
    public async Task L02_reports_a_duplicate_as_a_warning_and_a_leading_part_as_information()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT, b TEXT, c TEXT)",
            "CREATE INDEX ix_ab ON t (a, b)",
            "CREATE INDEX ix_ab_again ON t (a, b)",
            "CREATE INDEX ix_c ON t (c)",
            "CREATE INDEX ix_cb ON t (c, b)");

        IReadOnlyList<HealthReportFinding> findings = (await bed.ReportAsync()).Of("L02");

        findings.Select(static x => (x.Finding.Subject, x.Severity)).Should().BeEquivalentTo(new[]
        {
            ("main.ix_ab_again", HealthSeverity.Warning),
            ("main.ix_c", HealthSeverity.Info),
        });
        findings.Should().OnlyContain(static x => x.Finding.Remedy!.Code.StartsWith("DROP INDEX \"main\".", StringComparison.Ordinal));
        findings.Select(static x => x.Finding.Title).Should().BeEquivalentTo(
            "Index ix_ab_again is redundant: ix_ab already answers every lookup it answers", "Index ix_c is redundant: ix_cb already answers every lookup it answers");

        bed.Sql([.. findings.Select(static x => x.Finding.Remedy!.Code)]);
        (await bed.ReportAsync()).Of("L02").Should().BeEmpty();
    }

    [Theory]
    // A unique index refuses rows, and one SQLite made goes with its constraint: neither is ever the one reported.
    [InlineData("CREATE UNIQUE INDEX u1 ON t (a)", "CREATE UNIQUE INDEX u2 ON t (a)")]
    [InlineData("CREATE INDEX i1 ON t (a)", "CREATE INDEX i2 ON t (a DESC)")]
    [InlineData("CREATE INDEX i1 ON t (a)", "CREATE INDEX i2 ON t (a COLLATE NOCASE)")]
    [InlineData("CREATE INDEX i1 ON t (b, a)", "CREATE INDEX i2 ON t (a)")]
    [InlineData("CREATE INDEX i1 ON t (a) WHERE b IS NOT NULL", "CREATE INDEX i2 ON t (a)")]
    [InlineData("CREATE INDEX i1 ON t (a) WHERE b = 'x'", "CREATE INDEX i2 ON t (a) WHERE b = 'X'")]
    [InlineData("CREATE INDEX i1 ON t (lower(a))", "CREATE INDEX i2 ON t (upper(a))")]
    [InlineData("CREATE INDEX i1 ON t (lower(a), b)", "CREATE INDEX i2 ON t (lower(a))")]
    public async Task L02_says_nothing_of_indexes_that_do_not_do_each_others_job(string first, string second)
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT, b TEXT)", first, second);

        HealthReport report = await bed.ReportAsync();

        report.Of("L02").Should().BeEmpty();
        report.Status("L02").Outcome.Should().Be(HealthCheckOutcome.Checked);
    }

    [Theory]
    [InlineData("CREATE INDEX i1 ON t (a) WHERE b IS NOT NULL", "CREATE  INDEX i2 ON t(a)   where b is not null -- the same")]
    [InlineData("CREATE INDEX i1 ON t (lower(a))", "CREATE INDEX i2 ON t ( LOWER( a ) )")]
    public async Task L02_compares_partial_and_expression_indexes_by_their_text_alone(string first, string second)
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT, b TEXT)", first, second);

        (await bed.ReportAsync()).Of("L02").Should().ContainSingle().Which.Severity.Should().Be(HealthSeverity.Warning);
    }

    [Fact]
    public async Task L02_reports_a_plain_index_a_unique_one_of_the_same_columns_already_answers()
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT UNIQUE)", "CREATE INDEX i1 ON t (a)");

        (await bed.ReportAsync()).Of("L02").Should().ContainSingle().Which.Finding.Subject.Should().Be("main.i1");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task L03_reports_indexes_with_no_statistics_and_its_remedy_collects_them_from_a_filled_and_an_empty_table(bool filled)
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT)", "CREATE INDEX i1 ON t (a)");

        if (filled)
        {
            bed.Sql("INSERT INTO t (a) VALUES ('x'), ('y')");
        }

        HealthReportFinding finding = (await bed.ReportAsync()).Of("L03").Should().ContainSingle().Which;
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Finding.Remedy!.Code.Should().Be("PRAGMA analysis_limit = 400;\nANALYZE;");
        finding.Finding.Remedy.Kind.Should().Be(HealthRemedyKind.Repair, "statistics are collected by hand and again as the data changes, which no migration does");
        finding.Finding.Evidence.Should().ContainSingle().Which.Should().Be(new HealthEvidence("Indexes, those of constraints included", "1"));

        bed.Sql(finding.Finding.Remedy.Code);
        (await bed.ReportAsync()).Of("L03").Should().BeEmpty("the statements the finding names write sqlite_stat1 with the bundled library");
    }

    [Fact]
    public async Task L03_says_nothing_of_a_database_with_no_index()
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE t (id INTEGER PRIMARY KEY, a TEXT)");

        (await bed.ReportAsync()).Of("L03").Should().BeEmpty();
    }

    [Fact]
    public async Task L04_reports_a_file_that_is_mostly_free_pages()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE t (id INTEGER PRIMARY KEY, x BLOB)",
            "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 20) INSERT INTO t (x) SELECT zeroblob(1048576) FROM n");

        (await bed.ReportAsync()).Of("L04").Should().BeEmpty("nothing was deleted");

        bed.Sql("DELETE FROM t WHERE id > 2");
        HealthReportFinding finding = (await bed.ReportAsync()).Of("L04").Should().ContainSingle().Which;
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Finding.Remedy!.Code.Should().Be("PRAGMA auto_vacuum = INCREMENTAL;\nVACUUM;", "the pragma does nothing until the file is rewritten");
        finding.Finding.Remedy.Explanation.Should().Contain("free disk space").And.Contain("no other connection");

        // The two statements, in that order, leave a file that nothing is reported of.
        bed.Sql("PRAGMA auto_vacuum = INCREMENTAL", "VACUUM");
        (await bed.ReportAsync()).Of("L04").Should().BeEmpty();
    }

    [Theory]
    [InlineData(10 * 1024 * 1024, 100 * 1024 * 1024, false)] // over neither
    [InlineData(20 * 1024 * 1024, 100 * 1024 * 1024, false)] // over the floor, not the share
    [InlineData(9 * 1024 * 1024, 12 * 1024 * 1024, false)] // over the share, not the floor
    [InlineData(30 * 1024 * 1024, 100 * 1024 * 1024, true)]
    public void L04_needs_both_a_quarter_of_the_file_and_ten_megabytes(long free, long size, bool reported)
    {
        SqliteStorageFactsOf(free, size, "incremental", out var facts);

        HealthVerdict verdict = new FreePagesCheck().Evaluate(facts, Evaluation());

        verdict.Findings.Should().HaveCount(reported ? 1 : 0);
        if (reported)
        {
            verdict.Findings[0].Remedy!.Code.Should().Be("PRAGMA incremental_vacuum;");
        }
    }

    private static void SqliteStorageFactsOf(long free, long size, string autoVacuum, out DataStudio.Sqlite.Internal.Sql.SqliteStorageFacts facts) =>
        facts = new DataStudio.Sqlite.Internal.Sql.SqliteStorageFacts(1024, size / 1024, free / 1024, autoVacuum, "3.99.0", false);

    [Fact]
    public async Task L05_reads_a_write_ahead_log_a_long_reader_holds_back_and_reports_it_the_second_time()
    {
        using HealthBed bed = new();
        bed.Sql("PRAGMA journal_mode = WAL", "CREATE TABLE t (id INTEGER PRIMARY KEY, x BLOB)");

        using SqliteConnection reader = new(TestDatabase.HostString(bed.Path));
        reader.Open();
        TestDatabase.Execute(reader, "BEGIN");
        TestDatabase.Scalar(reader, "SELECT count(*) FROM t");

        bed.Sql("WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 70) INSERT INTO t (x) SELECT zeroblob(1048576) FROM n");
        new FileInfo(bed.Path + "-wal").Length.Should().BeGreaterThan(LargeWalCheck.MaximumBytes, "the reader holds the checkpoint back");

        HealthReport report = await bed.ReportAsync();

        report.Of("L05").Should().BeEmpty("one sweep is a burst of writes");
        report.Status("L05").Note.Should().Contain("large now");

        using SqliteConnection writer = new(TestDatabase.HostString(bed.Path));
        writer.Open();
        TestDatabase.Scalar(writer, "PRAGMA wal_checkpoint(TRUNCATE)").Should().Be(1, "the finding says that a reader in the way answers busy = 1");
    }

    [Fact]
    public void One_large_transaction_leaves_a_log_that_stays_large_with_nothing_holding_it_back()
    {
        using HealthBed bed = new();
        using SqliteConnection keeper = new(TestDatabase.HostString(bed.Path));
        keeper.Open();
        TestDatabase.Execute(keeper, "PRAGMA journal_mode = WAL");
        TestDatabase.Execute(keeper, "CREATE TABLE t (id INTEGER PRIMARY KEY, x BLOB)");
        TestDatabase.Execute(keeper, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 70) INSERT INTO t (x) SELECT zeroblob(1048576) FROM n");

        // Checkpointed as it committed, and a small write after it starts the file again from its beginning: it keeps its size.
        TestDatabase.Execute(keeper, "INSERT INTO t (x) VALUES (x'00')");
        new FileInfo(bed.Path + "-wal").Length.Should().BeGreaterThan(LargeWalCheck.MaximumBytes);

        TestDatabase.Scalar(keeper, "PRAGMA wal_checkpoint(TRUNCATE)").Should().Be(0, "nothing is in the way");
        new FileInfo(bed.Path + "-wal").Length.Should().Be(0);
    }

    [Fact]
    public void L05_names_both_causes_of_a_large_log_and_how_to_tell_them_apart()
    {
        const double Large = LargeWalCheck.MaximumBytes + 1;

        HealthFinding finding = new LargeWalCheck()
            .Evaluate(new SqliteWalFacts(LargeWalCheck.MaximumBytes + 1), Evaluation(History(Large, Large)))
            .Findings.Single();

        finding.WhyItMatters.Should().Contain("reader").And.Contain("one large transaction").And.Contain("keeps its size");
        finding.Remedy!.Explanation.Should().Contain("busy = 1").And.Contain("small again");
    }

    private static HealthHistoryView History(params double[] values) => new(
        [.. values.Select((value, i) => new HealthSample(DateTimeOffset.UnixEpoch.AddMinutes(i), new Dictionary<string, double> { [LargeWalCheck.Series] = value }))]);

    [Fact]
    public void L05_needs_two_sweeps_in_a_row_above_sixty_four_megabytes()
    {
        const double Large = LargeWalCheck.MaximumBytes + 1;
        LargeWalCheck check = new();
        SqliteWalFacts facts = new(LargeWalCheck.MaximumBytes + 1);

        check.Evaluate(facts, Evaluation(History(Large))).Findings.Should().BeEmpty();
        check.Evaluate(facts, Evaluation(History(0, Large))).Findings.Should().BeEmpty();
        check.Evaluate(facts, Evaluation(History(Large, Large))).Findings.Should().ContainSingle()
            .Which.Remedy!.Code.Should().Be("PRAGMA wal_checkpoint(TRUNCATE);");
        check.Evaluate(new SqliteWalFacts(LargeWalCheck.MaximumBytes), Evaluation(History(Large, Large))).Findings.Should().BeEmpty();
        check.Sample(facts).Should().ContainSingle().Which.Gate.Should().Be(HealthGate.Database);
    }

    [Fact]
    public async Task L06_reports_foreign_keys_a_connection_like_the_applications_does_not_enforce()
    {
        using HealthBed bed = new();
        bed.Sql("CREATE TABLE p (id INTEGER PRIMARY KEY)", "CREATE TABLE c (p INTEGER REFERENCES p)", "CREATE INDEX i ON c (p)");

        (await bed.ReportAsync()).Of("L06").Should().BeEmpty("the bundled library enforces them by default");

        bed.ConnectionString = TestDatabase.HostString(bed.Path) + ";Foreign Keys=False";
        HealthReportFinding finding = (await bed.ReportAsync()).Of("L06").Should().ContainSingle().Which;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Caveat.Should().Contain("is not visible to the studio");
        finding.Finding.Remedy!.Code.Should().Be("Foreign Keys=True");
    }

    [Theory]
    [InlineData("3.45.1", true)]
    [InlineData("3.50.2", true)]
    [InlineData("3.53.4", true)]
    [InlineData("3.54.0", false)]
    [InlineData("3.55.0", false)]
    public async Task L07_reports_a_library_older_than_the_last_listed_problem(string version, bool reported)
    {
        using HealthBed bed = new() { Version = version };
        bed.Sql("CREATE TABLE a (id INTEGER PRIMARY KEY)");

        IReadOnlyList<HealthReportFinding> findings = (await bed.ReportAsync()).Of("L07");

        findings.Should().HaveCount(reported ? 1 : 0);
        foreach (HealthReportFinding finding in findings)
        {
            finding.Finding.Remedy!.Code.Should().Be("dotnet add package SQLitePCLRaw.bundle_e_sqlite3 --version 2.1.14", "the library comes in a package, and no statement updates it");
            finding.Finding.Remedy.Explanation.Should().Contain("3.54.0").And.Contain("operating system");
        }
    }

    [Fact]
    public async Task L01_names_the_columns_of_a_compound_key_in_its_title()
    {
        using HealthBed bed = new();
        bed.Sql(
            "CREATE TABLE p (a INTEGER, b INTEGER, PRIMARY KEY (a, b))",
            "CREATE TABLE c (x INTEGER, y INTEGER, FOREIGN KEY (x, y) REFERENCES p)");

        (await bed.ReportAsync()).Of("L01").Should().ContainSingle().Which.Finding.Title.Should().Be("c.x, y has no index that serves its foreign key");
    }

    [Fact]
    public void L07_cannot_judge_a_version_it_cannot_read()
    {
        Action act = () => new VulnerableLibraryCheck().Evaluate("unknown", Evaluation());

        act.Should().Throw<HealthCheckUnavailableException>();
    }

    [Fact]
    public async Task A_memory_database_has_no_file_to_reclaim_and_no_write_ahead_log()
    {
        string name = "health-" + Guid.NewGuid().ToString("N");
        using SqliteConnection keeper = new("Data Source=" + name + ";Mode=Memory;Cache=Shared");
        keeper.Open();
        TestDatabase.Execute(keeper, "CREATE TABLE a (id INTEGER PRIMARY KEY)");

        using HealthBed bed = new() { ConnectionString = keeper.ConnectionString };

        HealthReport report = await bed.ReportAsync();

        report.Status("L04").Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
        report.Status("L05").Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
        report.Status("L01").Outcome.Should().Be(HealthCheckOutcome.Checked);
    }

    [Fact]
    public async Task A_sweep_of_a_file_that_is_not_there_yet_creates_nothing_and_says_so()
    {
        using HealthBed bed = new("never.db");
        bed.ConnectionString = "Data Source=" + bed.Path + ";Mode=ReadWriteCreate";

        HealthReport report = await bed.ReportAsync();

        report.Findings.Should().BeEmpty();
        report.Status("L01").Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        report.Status("L01").Problem.Should().Contain("does not exist yet");
        File.Exists(bed.Path).Should().BeFalse("a sweep provisions nothing");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sweep_leaves_the_bytes_of_the_file_and_its_log_as_they_were(bool wal)
    {
        using HealthBed bed = new();
        bed.Sql(
            wal ? "PRAGMA journal_mode = WAL" : "PRAGMA journal_mode = DELETE",
            "CREATE TABLE p (id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (p INTEGER REFERENCES p, x TEXT)",
            "CREATE INDEX i1 ON c (x)",
            "CREATE INDEX i2 ON c (x)",
            "INSERT INTO p (id) VALUES (1)");

        IReadOnlyDictionary<string, string> before = TestDatabase.Fingerprint(bed.Path);

        HealthReport report = await bed.ReportAsync();

        report.Findings.Should().NotBeEmpty("or the sweep read nothing");
        IReadOnlyDictionary<string, string> after = TestDatabase.Fingerprint(bed.Path);
        after[Path.GetFileName(bed.Path)].Should().Be(before[Path.GetFileName(bed.Path)]);

        // A read-only open of a WAL database nobody holds open may add an empty -wal beside it (D52); nothing is ever written to one.
        foreach ((string file, string hash) in after)
        {
            if (before.TryGetValue(file, out string? earlier))
            {
                hash.Should().Be(earlier, file);
            }
            else
            {
                new FileInfo(Path.Combine(Path.GetDirectoryName(bed.Path)!, file)).Length.Should().Be(0, file);
            }
        }
    }

    /// <summary>A module's declarations source that answers one reading.</summary>
    private sealed class DeclaredTables(DatabaseDeclarations declarations) : IDatabaseDeclarationsSource
    {
        public DatabaseDeclarations Read(ResolvedSource resolved) => declarations;

        public DatabaseDeclarations Read(IStudioSource source) => declarations;

        public DatabaseDeclarations ReadUncached(ResolvedSource resolved) => declarations;

        public Task<IReadOnlyDictionary<string, DatabaseStoreAccess>> OtherSourcesAsync(
            ResolvedSource resolved, IDatabaseObjectClassifier classifier, bool capabilityEnabled, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>A store that declares one table, a document type's; every other relation is the application's.</summary>
    private sealed class OneStoreTable(string table) : IDatabaseObjectClassifier
    {
        public IReadOnlyList<StoreDeclarations> Stores => [];

        public IReadOnlyCollection<string> HiddenTables => [];

        public bool MayHideDocumentTypes => false;

        public DatabaseObjectOwnership? ClassifyRelation(string schema, string name) =>
            string.Equals(name, table, StringComparison.OrdinalIgnoreCase)
                ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreDocument, "shop", "order")
                : new DatabaseObjectOwnership(DatabaseObjectOwner.Other);

        public bool IsHiddenTable(string schema, string name) => false;

        public bool IsUndeclaredDocumentTable(string schema, string name) => false;

        public bool DeclaresDocumentTableNamed(string name) => false;

        public bool IsHiddenRoutine(string schema, string name) => false;

        public IReadOnlyList<string> HiddenTablesAndRoutines() => [];

        public bool MentionsHiddenTable(string? text) => false;

        public DatabaseObjectOwnership? ClassifyRoutine(string schema, string name) => throw new NotSupportedException();

        public DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable) => throw new NotSupportedException();

        public DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name) => throw new NotSupportedException();

        public DatabaseObjectOwnership ClassifyType(string schema, string name) => throw new NotSupportedException();

        public bool IsPerTenantEventSequence(string name) => false;

        public bool IsEventSequence(string name) => false;
    }
}
