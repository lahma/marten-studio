using System.Data;
using System.Data.Common;

using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;

using static DataStudio.Firebird.Tests.FirebirdTypeNameTests;

namespace DataStudio.Firebird.Tests;

/// <summary>Catalog rows made by hand, mapped to the browser's model: what needs no server.</summary>
public class FirebirdCatalogMappingTests
{
    [Fact]
    public void A_name_loses_the_padding_of_its_CHAR_column_and_nothing_else()
    {
        using DataTable table = new();
        table.Columns.Add("name", typeof(string));
        table.Rows.Add("  Mixed case name\t   ");
        table.Rows.Add(DBNull.Value);

        using DbDataReader rows = table.CreateDataReader();

        rows.Read().Should().BeTrue();
        FirebirdCatalogQueries.Name(rows, 0).Should().Be("  Mixed case name\t");
        rows.Read().Should().BeTrue();
        FirebirdCatalogQueries.Name(rows, 0).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("T", true)]
    public void A_name_nothing_can_have_is_not_asked_for(string? name, bool expected) => FirebirdCatalogQueries.CanBeName(name).Should().Be(expected);

    [Fact]
    public void A_name_longer_than_Firebird_allows_is_not_asked_for() => FirebirdCatalogQueries.CanBeName(new string('a', 64)).Should().BeFalse();

    [Theory]
    [InlineData(null, null)]
    [InlineData("default 0", "0")]
    [InlineData("DEFAULT 'a b'", "'a b'")]
    [InlineData("= 5", "5")]
    [InlineData("default(1)", "(1)")]
    [InlineData("defaulted", "defaulted")]
    public void A_default_is_shown_without_its_keyword(string? source, string? expected) => FirebirdCatalogSource.DefaultValue(source).Should().Be(expected);

    [Theory]
    [InlineData("CASCADE", "cascade")]
    [InlineData("SET NULL", "set null")]
    [InlineData("SET DEFAULT", "set default")]
    [InlineData("RESTRICT", "no action")]
    [InlineData("NO ACTION", "no action")]
    public void A_referential_rule_is_said_as_the_browser_says_it(string rule, string expected) => FirebirdCatalogSource.Action(rule).Should().Be(expected);

    [Fact]
    public void A_plain_table_says_nothing_about_how_it_is_kept()
    {
        CatalogRelation table = FirebirdCatalogSource.Relation(new FirebirdRelationCatalogRow("T", 0, false, null, "c", true), null);

        table.Should().BeEquivalentTo(new { Schema = FirebirdSettings.Schema, Name = "T", Kind = DatabaseObjectKind.Table, HasPrimaryKey = true, Comment = "c" });
        table.Storage.Should().BeNull();
        table.EstimatedRows.Should().BeNull("Firebird keeps no estimate");
    }

    [Fact]
    public void An_external_table_is_marked_and_its_rows_are_refused()
    {
        RelationStorage? storage = FirebirdCatalogSource.Relation(new FirebirdRelationCatalogRow("E", 2, false, "/data/e.dat", null, false), null).Storage;

        storage.Should().NotBeNull();
        storage!.Note!.Label.Should().Be(FirebirdWords.ExternalTableLabel);
        storage.RowsRefusal.Should().Be(FirebirdWords.ExternalRowsRefused);
    }

    [Theory]
    [InlineData(4, "Each connection has rows of its own in this global temporary table, so none can be seen here.")]
    [InlineData(5, "Each transaction has rows of its own in this global temporary table, so none can be seen here.")]
    public void A_temporary_table_is_marked_and_says_why_it_shows_no_rows(int type, string said)
    {
        RelationStorage? storage = FirebirdCatalogSource.Relation(new FirebirdRelationCatalogRow("G", type, false, null, null, false), null).Storage;

        storage!.Note!.Label.Should().Be(FirebirdWords.TemporaryTableLabel);
        storage.RowsRefusal.Should().Be(said);
    }

    [Fact]
    public void A_view_that_reaches_carries_the_reason()
    {
        CatalogRelation view = FirebirdCatalogSource.Relation(new FirebirdRelationCatalogRow("V", 1, true, null, null, false), "why");

        view.Kind.Should().Be(DatabaseObjectKind.View);
        view.Storage!.Notice.Should().Be("why");
    }

    [Fact]
    public void A_column_has_its_domain_by_name_its_default_identity_and_computed_source()
    {
        FirebirdColumnRow column = new(
            "ID", 0, "D_ID", Field(8), true, false, null, "default 7", null, 0, 1, 1, null, "the key");

        CatalogColumn mapped = FirebirdCatalogSource.Column(column, "UTF8", null);

        mapped.Should().BeEquivalentTo(new
        {
            Name = "ID",
            Position = 1,
            Type = "D_ID",
            NotNull = true,
            Default = "7",
            Identity = DatabaseIdentityKind.Always,
            Generated = CatalogGeneratedKind.None,
            Sortable = true,
            Comment = "the key",
        });
        mapped.TypeNote.Should().BeNull();

        CatalogColumn computed = FirebirdCatalogSource.Column(
            new FirebirdColumnRow("C", 1, "RDB$3", Field(261, 1, characterSet: "UTF8"), false, false, null, null, " (a || b) ", null, null, null, null, null),
            "UTF8",
            new FirebirdReachVerdict(FirebirdReachKind.Reaches, "uses a sequence"));

        computed.Default.Should().Be("(a || b)");
        computed.Generated.Should().Be(CatalogGeneratedKind.Virtual);
        computed.Sortable.Should().BeFalse("a blob does not sort");
        computed.TypeNote!.Label.Should().Be(FirebirdWords.ColumnReachesLabel);
        computed.TypeNote.Title.Should().Contain("uses a sequence");
    }

    [Theory]
    [InlineData("UNICODE_CI", "D_NAME COLLATE UNICODE_CI")]
    [InlineData("my ci", "D_NAME COLLATE \"my ci\"")]
    public void A_collation_in_a_columns_type_is_written_as_a_name(string collation, string expected)
    {
        FirebirdColumnRow column = new("N", 0, "D_NAME", Field(37, characterLength: 8, characterSet: "UTF8"), false, false, null, null, null, null, null, null, collation, null);

        FirebirdCatalogSource.Column(column, "UTF8", null).Type.Should().Be(expected);
    }

    [Fact]
    public void A_trigger_says_its_position_and_whether_it_is_active()
    {
        CatalogTrigger trigger = FirebirdCatalogSource.Trigger(new FirebirdTriggerRow("T_BI", "T", 1, true, 4, null, null, null, null, null));

        trigger.Table.Should().Be("T");
        trigger.Timing.Should().Be("BEFORE");
        trigger.Events.Should().Equal("INSERT");
        trigger.ForEachRow.Should().BeTrue();
        trigger.Enabled.Should().Be(DatabaseTriggerState.Disabled);
        trigger.Notes!.Select(static x => x.Label).Should().Equal("position 4", FirebirdWords.InactiveLabel);

        CatalogTrigger database = FirebirdCatalogSource.Trigger(new FirebirdTriggerRow("ON_CONNECT", null, 8192, false, 0, null, null, null, null, null));

        database.Table.Should().BeEmpty();
        database.ForEachRow.Should().BeFalse();
        database.Enabled.Should().Be(DatabaseTriggerState.Enabled);
    }

    [Fact]
    public void A_routine_says_what_it_takes_returns_and_runs_as()
    {
        FirebirdParameterRow[] parameters =
        [
            new("P", false, FirebirdParameterKind.Input, 0, "A", "RDB$1", Field(8), false, null, false, null, null, null),
            new("P", false, FirebirdParameterKind.Output, 0, "B", "D_EMAIL", Field(37), false, null, false, null, null, null),
        ];

        CatalogRoutine selectable = FirebirdCatalogSource.Routine(new FirebirdRoutineCatalogRow("P", false, 1, null, null, null, false, true, null, null), parameters, "UTF8");

        selectable.IdentityArguments.Should().Be("A INTEGER");
        selectable.Result.Should().Be("selectable (B D_EMAIL)");
        selectable.Kind.Should().Be(DatabaseObjectKind.Procedure);
        selectable.SecurityDefiner.Should().BeTrue();
        selectable.DefinerNote.Should().Be(FirebirdWords.RunsAsDefiner);
        selectable.Language.Should().Be("PSQL");

        CatalogRoutine external = FirebirdCatalogSource.Routine(new FirebirdRoutineCatalogRow("F", true, 0, null, "e", "ib_udf", true, null, null, null), [], "UTF8");

        external.Language.Should().Be("UDF ib_udf");
        external.Volatility.Should().Be(CatalogVolatility.Immutable);
        external.DefinerNote.Should().BeNull();

        // Firebird's words, and SQL SECURITY only where the routine names one: a procedure says nothing of determinism, and the database's default is nobody's word.
        external.VolatilityWord.Should().Be("deterministic");
        external.SecurityUnstated.Should().BeTrue();
        selectable.VolatilityWord.Should().Be("—");
        selectable.SecurityUnstated.Should().BeFalse();

        CatalogRoutine invoker = FirebirdCatalogSource.Routine(new FirebirdRoutineCatalogRow("G", true, 0, null, null, null, false, false, null, null), [], "UTF8");

        invoker.VolatilityWord.Should().Be("not deterministic");
        invoker.SecurityUnstated.Should().BeFalse();
        invoker.SecurityDefiner.Should().BeFalse();
    }

    [Fact]
    public void Uses_name_the_object_a_part_belongs_to_and_the_foreign_keys_both_ways()
    {
        FirebirdDependencyRow[] rows =
        [
            // The table's own trigger uses a sequence and another table's column; its check constraint uses a table. That each is on the table is not news.
            new("T_BI", 2, "SEQ", 14, Owner: "T"),
            new("T_BI", 2, "OTHER", 0, Column: "ID", Owner: "T"),
            new("T_BI", 2, "OTHER", 0, Owner: "T"),
            new("T_BI", 2, "T", 0, Column: "A", Owner: "T"),
            new("T_BI", 2, "T", 0, Owner: "T"),
            new("CHECK_1", 2, "T", 0, Column: "KIND", Owner: "T", TriggerSystemFlag: 1, CheckConstraint: "CHK_T"),
            new("CHECK_3", 2, "T", 0, Column: "KIND", Owner: "T", TriggerSystemFlag: 1, CheckConstraint: "CHK_T"),
            new("RDB$9", 3, "T", 0, Column: "AMOUNT", Owner: "T", OwnerColumn: "TOTAL"),
            new("CHECK_1", 2, "LOOKUP", 0, Column: "CODE", Owner: "T", TriggerSystemFlag: 1, CheckConstraint: "CHK_T"),
            // The trigger of a foreign key's action is the key, listed as a key.
            new("CHECK_2", 2, "OTHER", 0, Owner: "T", TriggerSystemFlag: 4),
            new("RDB$9", 3, "PKG_A", 5, Column: null, Package: "PKG", Owner: "T", OwnerColumn: "TOTAL"),
            new("T_BI", 2, "RDB$GET_CONTEXT", 15, Owner: "T"),

            // What uses T.
            new("V", 1, "T", 0, Column: "ID"),
            new("P", 5, "T", 0),
            new("OTHER_AI", 2, "T", 0, Column: "ID", Owner: "OTHER"),
            new("ON_CONNECT", 2, "T", 0),
        ];

        FirebirdForeignKeyRow[] keys =
        [
            new("FK_OUT", "T", "PARENT", "RESTRICT", "RESTRICT", "PARENT_ID", "ID", "RDB$FOREIGN4"),
            new("FK_IN", "CHILD", "T", "RESTRICT", "RESTRICT", "T_ID", "ID"),
            new("FK_SELF", "T", "T", "RESTRICT", "RESTRICT", "REFERRER_ID", "ID"),
        ];

        // A column of a domain the user made is a use of it; a domain Firebird made for the column is not.
        FirebirdColumnRow[] columns = [Plain("AMOUNT", "D_MONEY"), Plain("ID", "RDB$7")];

        FirebirdConstraintRow[] constraints =
        [
            new("T", "PK_T", "PRIMARY KEY", "RDB$PRIMARY1", null),
            new("T", "U_CODE", "UNIQUE", "RDB$2", null),
            new("T", "CHK_T", "CHECK", null, "check (kind > 0)"),
        ];

        FirebirdSegmentRow[] segments =
            [new("RDB$PRIMARY1", "ID", null), new("RDB$2", "CODE", null), new("RDB$FOREIGN4", "PARENT_ID", null), new("IX_T", "KIND", null), new("IX_T", "A", null)];

        CatalogUses uses = FirebirdUses.Map("T", rows, keys, columns, constraints, segments, 100);

        uses.Uses.Items.Select(static x => (x.Kind, x.Name, x.Part, x.Through)).Should().BeEquivalentTo(
        [
            (DatabaseObjectKind.Table, "LOOKUP", (string?) "CODE", (string?) "check constraint CHK_T"),
            (DatabaseObjectKind.Table, "OTHER", "ID", "trigger T_BI"),
            (DatabaseObjectKind.Table, "PARENT", "ID", "foreign key FK_OUT"),
            (DatabaseObjectKind.Sequence, "SEQ", null, "trigger T_BI"),
            (DatabaseObjectKind.Package, "PKG", "PKG_A", "computed column TOTAL"),
            (DatabaseObjectKind.Table, "T", "ID", "foreign key FK_SELF"),
            (DatabaseObjectKind.DomainType, "D_MONEY", null, "column AMOUNT"),
        ]);

        uses.UsedBy.Items.Select(static x => (x.Kind, x.Name, x.Part, x.Through)).Should().BeEquivalentTo(
        [
            (DatabaseObjectKind.Table, "CHILD", (string?) "ID", (string?) "foreign key FK_IN"),
            (DatabaseObjectKind.Table, "OTHER", "ID", "trigger OTHER_AI"),
            (DatabaseObjectKind.View, "V", "ID", null),
            (DatabaseObjectKind.Procedure, "P", null, null),
            (DatabaseObjectKind.Trigger, "ON_CONNECT", null, null),

            // The table's own parts, for the columns they name: none of those can be dropped before them.
            (DatabaseObjectKind.Table, "T", "A", "trigger T_BI"),
            (DatabaseObjectKind.Table, "T", "KIND", "check constraint CHK_T"),
            (DatabaseObjectKind.Table, "T", "AMOUNT", "computed column TOTAL"),
            (DatabaseObjectKind.Table, "T", "ID", "primary key PK_T"),
            (DatabaseObjectKind.Table, "T", "CODE", "unique constraint U_CODE"),
            (DatabaseObjectKind.Table, "T", "PARENT_ID", "foreign key FK_OUT"),
            (DatabaseObjectKind.Table, "T", "KIND", "index IX_T"),
            (DatabaseObjectKind.Table, "T", "A", "index IX_T"),
        ]);

        uses.UsedBy.Items.SkipWhile(static x => x.Name != "T").Should().NotBeEmpty().And.OnlyContain(static x => x.Name == "T", "what others do with the table comes first");
    }

    private static FirebirdColumnRow Plain(string name, string domain) =>
        new(name, 0, domain, Field(8, 0), false, false, null, null, null, null, null, null, null, null);

    [Fact]
    public void Uses_are_capped_and_say_so()
    {
        FirebirdDependencyRow[] rows = [.. Enumerable.Range(0, 5).Select(static x => new FirebirdDependencyRow("P" + x, 5, "T", 0))];

        CatalogUses uses = FirebirdUses.Map("T", rows, [], [], [], [], 3);

        uses.UsedBy.Items.Should().HaveCount(3);
        uses.UsedBy.Truncated.Should().BeTrue();
        uses.Uses.Truncated.Should().BeFalse();
    }
}
