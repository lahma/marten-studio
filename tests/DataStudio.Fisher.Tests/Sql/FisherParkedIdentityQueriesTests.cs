using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// The statements that read <c>fi_parked_identities</c> (task g5x5), as text: every value is a parameter, a pinned scope adds its tenant filter and an unpinned one does not, the current version is
/// the only one read, the page is clamped and fetches one row more, and a file without the table gets no statement.
/// </summary>
public class FisherParkedIdentityQueriesTests
{
    private static readonly string[] AllColumns =
    [
        "projection_name", "projection_version", "shard_key", "tenant_id", "identity", "identity_type", "first_failing_seq", "resume_after", "failure_category", "exception_type",
        "exception_message", "event_type", "event_id", "failing_stream", "parked_at", "replay_attempts", "last_attempt_at", "last_attempt_error", "requested_action", "requested_at",
    ];

    /// <summary>A file's tables as Fisher declares <c>fi_parked_identities</c>, with or without it, and every column or only some.</summary>
    private static FisherSchema SchemaWith(string? prefix = null, bool created = true, string[]? columns = null)
    {
        string table = (prefix is null ? "fi_" : prefix + "_fi_") + "parked_identities";
        FisherDeclaredTable declared = new(table, [.. AllColumns.Select(static x => new FisherDeclaredColumn(x, "TEXT"))], ["projection_name", "projection_version", "shard_key", "tenant_id", "identity"]);
        Dictionary<string, IReadOnlyList<string>> actual = created ? new(StringComparer.OrdinalIgnoreCase) { [table] = columns ?? AllColumns } : new(StringComparer.OrdinalIgnoreCase);

        return FisherSchema.From([declared], prefix, conjoinedEvents: false, actual);
    }

    private static ParkedIdentityQuery Query(string? shard = null, int offset = 0, int pageSize = 50) =>
        new() { ProjectionName = "Sales'; drop table x; --", ShardKey = shard, Offset = offset, PageSize = pageSize };

    private static object Value(FisherStatement statement, string name) => statement.Parameters.Single(x => x.Key == name).Value;

    [Fact]
    public void A_file_without_the_table_or_with_a_key_column_missing_gets_no_statement_at_all()
    {
        FisherSchema missing = SchemaWith(created: false);
        FisherSchema keyless = SchemaWith(columns: [.. AllColumns.Where(static x => x != "parked_at")]);

        foreach (FisherSchema schema in new[] { missing, keyless })
        {
            FisherParkedIdentityQueries.Usable(schema).Should().BeFalse();
            FisherParkedIdentityQueries.BuildCounts(schema, null, [("Sales", 1)]).Should().BeNull();
            FisherParkedIdentityQueries.BuildPage(schema, Query(), null, 1).Should().BeNull();
            FisherParkedIdentityQueries.BuildListCount(schema, Query(), null, 1).Should().BeNull();
        }

        FisherParkedIdentityQueries.Usable(SchemaWith()).Should().BeTrue();
    }

    [Fact]
    public void The_counts_join_the_registered_versions_bound_and_group_by_projection_shard_and_tenant()
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildCounts(SchemaWith(), null, [("Sales", 1), ("Orders", 3)])!;

        statement.Text.Should().Contain("from \"fi_parked_identities\" as \"p\"")
            .And.Contain("(\"p\".\"projection_name\", \"p\".\"projection_version\") in (values ($p0, $p1), ($p2, $p3))")
            .And.Contain("group by \"p\".\"projection_name\", \"p\".\"shard_key\", \"p\".\"tenant_id\"")
            .And.NotContain("Sales").And.NotContain("tenant_id\" = ");
        statement.Text.Should().Contain("limit $p4", "the one extra group is how a cut is told from exactly the cap");
        statement.Parameters.Select(static x => x.Value).Should().Equal("Sales", 1L, "Orders", 3L, (long) FisherParkedIdentityQueries.MaxGroups + 1);
    }

    [Fact]
    public void A_pinned_scope_adds_its_tenant_as_a_parameter_to_the_counts_and_to_the_list_and_an_unpinned_one_adds_none()
    {
        FisherSchema schema = SchemaWith();

        FisherStatement pinnedCounts = FisherParkedIdentityQueries.BuildCounts(schema, "ac'me", [("Sales", 1)])!;
        FisherStatement pinnedPage = FisherParkedIdentityQueries.BuildPage(schema, Query(), "ac'me", 1)!;
        FisherStatement pinnedTotal = FisherParkedIdentityQueries.BuildListCount(schema, Query(), "ac'me", 1)!;

        foreach (FisherStatement statement in new[] { pinnedCounts, pinnedPage, pinnedTotal })
        {
            statement.Text.Should().Contain("\"p\".\"tenant_id\" = $p").And.NotContain("ac'me");
            statement.Parameters.Select(static x => x.Value).Should().Contain("ac'me");
        }

        foreach (FisherStatement statement in new[]
        {
            FisherParkedIdentityQueries.BuildCounts(schema, null, [("Sales", 1)])!,
            FisherParkedIdentityQueries.BuildPage(schema, Query(), null, 1)!,
            FisherParkedIdentityQueries.BuildListCount(schema, Query(), null, 1)!,
        })
        {
            statement.Text.Should().NotContain("\"tenant_id\" = ");
        }
    }

    [Fact]
    public void The_page_binds_every_value_filters_on_the_version_and_shard_and_cuts_the_exception_text_in_the_statement()
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildPage(SchemaWith(), Query(shard: "North", offset: 100), null, 4)!;

        statement.Text.Should().NotContain("Sales").And.NotContain("drop table").And.NotContain("North");
        statement.Text.Should().Contain("\"p\".\"projection_name\" = $p").And.Contain("\"p\".\"projection_version\" = $p").And.Contain("\"p\".\"shard_key\" = $p");
        statement.Text.Should().Contain("substr(\"p\".\"exception_message\", 1, $p").And.Contain("substr(\"p\".\"last_attempt_error\", 1, $p");
        statement.Text.Should().Contain("order by \"p\".\"parked_at\" desc, \"p\".\"identity\"").And.Contain("limit $p").And.Contain("offset $p");
        statement.Parameters.Select(static x => x.Value).Should().Contain((long) ParkedIdentityLimits.TextLength).And.Contain("Sales'; drop table x; --").And.Contain("North").And.Contain(4L).And.Contain(100L);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(7, 7)]
    [InlineData(200, 200)]
    [InlineData(5_000, 200)]
    public void The_page_size_is_clamped_to_one_to_two_hundred_and_one_row_more_is_asked_for(int requested, int expected)
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildPage(SchemaWith(), Query(pageSize: requested), null, 1)!;
        string limit = statement.Text[(statement.Text.LastIndexOf("limit ", StringComparison.Ordinal) + 6)..].Split(' ')[0];

        Value(statement, limit).Should().Be(expected + 1L, "one extra row answers 'is there another page'");
    }

    [Fact]
    public void A_negative_offset_is_zero_and_the_table_of_a_store_with_a_schema_name_carries_its_prefix()
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildPage(SchemaWith("app"), Query(offset: -9), null, 1)!;
        string offset = statement.Text[(statement.Text.LastIndexOf("offset ", StringComparison.Ordinal) + 7)..].Trim();

        statement.Text.Should().Contain("from \"app_fi_parked_identities\"");
        Value(statement, offset).Should().Be(0L);
    }

    [Fact]
    public void A_column_the_file_lacks_is_read_as_null_and_never_named()
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildPage(SchemaWith(columns: [.. AllColumns.Where(static x => x != "exception_message" && x != "requested_at")]), Query(), null, 1)!;

        statement.Text.Should().Contain("null as \"exception_message\"").And.Contain("null as \"requested_at\"").And.NotContain("\"p\".\"requested_at\"");
    }

    [Fact]
    public void No_registered_projection_counts_nothing_without_naming_a_value()
    {
        FisherStatement statement = FisherParkedIdentityQueries.BuildCounts(SchemaWith(), null, [])!;

        statement.Text.Should().Contain("where 0");
    }
}
