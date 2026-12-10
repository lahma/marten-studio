using DataStudio.Marten.Services.Query;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Query;
using Marten;
using Marten.Schema;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Query;

/// <summary>A document with a member to compare, a collection of strings and a child collection: the shapes #186 judges.</summary>
public class PlanLiveDoc
{
    public string Id { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public List<string> Tags { get; set; } = [];

    public List<PlanLiveChild> Children { get; set; } = [];
}

/// <summary>An element of <see cref="PlanLiveDoc.Children" />.</summary>
public class PlanLiveChild
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// 1.0-P3C: Data Studio's plan insights on a real store. A real document query is explained through the Plan page's own service
/// (<c>ISqlConsoleService.PlanAsync</c>, the console's gate), and the registered contributor - the one a circuit's Plan view asks -
/// judges the plan: P26 fires while the store declares nothing for the member, and goes quiet once the store declares
/// <c>Duplicate(...)</c> for it. P26 judges a sequential scan as P04 does - read 100,000 rows or more and kept a tenth or fewer - so
/// each store holds that many documents. Run at the Marten floor and at the latest-tested Marten.
/// </summary>
public class MartenPlanInsightsLiveTests(PostgresFixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<(QueryPlan Plan, PlanContribution Contribution)> ExplainAsync(QueryHarness harness, PlanMode mode, bool plannedHere = false)
    {
        IReadOnlyList<QueryDocumentTypeInfo> types = await harness.Queries.ListDocumentTypesAsync(harness.Scope, Token);
        string table = types.Single(static x => x.TypeName == nameof(QueryTag)).QualifiedTableName;

        PlanRunResult result = await harness.Console.PlanAsync(
            harness.Scope,
            new PlanRunRequest("select data from " + table + " where data ->> 'Label' = 'Red'", mode) { Options = PlanOptions.PageDefault },
            Token);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);

        QueryPlan plan = QueryPlanReader.Read(result.PlanJson).Plan!;
        IPlanInsightContributor contributor = harness.Services.GetServices<IPlanInsightContributor>().Single();

        return (plan, await contributor.ContributeAsync(plan, new PlanInsightContext(harness.Scope, null) { PlannedHere = plannedHere }, Token));
    }

    /// <summary>Documents to read whole: P04's large table and then some, so the scan of it that keeps one is a selective one.</summary>
    private const int LargeTable = 150_000;

    private static async Task SeedLargeTableAsync(QueryHarness harness) =>
        await harness.Store.BulkInsertAsync(
            Enumerable.Range(0, LargeTable).Select(static i => new QueryTag { Id = "bulk-" + i, Label = "Other" + i }).ToList(),
            cancellation: Token);

    [PostgresFact]
    public async Task P26_fires_on_a_real_JSON_filter_and_goes_quiet_once_the_store_declares_the_index_it_needs()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using (QueryHarness bare = await QueryHarness.CreateAsync(fixture, "planinsightsbare"))
        {
            await SeedLargeTableAsync(bare);

            (QueryPlan plan, PlanContribution contribution) = await ExplainAsync(bare, PlanMode.Analyze);

            plan.Nodes.Should().Contain(static x => x.NodeType == "Seq Scan" && x.RelationName == "mt_doc_querytag", "nothing declared serves the filter, so the table is read whole");

            PlanInsightFinding finding = contribution.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Subject;
            finding.Remedy.Should().Contain("options.Schema.For<QueryTag>().Duplicate(x => x.Label);");
            contribution.NotJudged.Should().BeEmpty();
        }

        await using QueryHarness declared = await QueryHarness.CreateAsync(
            fixture, "planinsightsdeclared", configureStore: static options => options.Schema.For<QueryTag>().Index(x => x.Label));

        await SeedLargeTableAsync(declared);

        (_, PlanContribution quiet) = await ExplainAsync(declared, PlanMode.Analyze);

        // PL-4: the statement reads data ->> 'Label', so the index that serves it is the computed one over exactly that; a duplicated Label's
        // index is on the column, which this statement does not read (P26 would then say to compare the column).
        quiet.Findings.Should().NotContain(static x => x.Insight.Code == "P26", "the store now declares a computed index on the member the statement reads");
    }

    [PostgresFact]
    public async Task A_plain_plan_is_judged_too_and_a_hidden_document_type_is_never_named()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness bare = await QueryHarness.CreateAsync(fixture, "planinsightsplain");

        await SeedLargeTableAsync(bare);

        (QueryPlan barePlan, PlanContribution withoutFacts) = await ExplainAsync(bare, PlanMode.Plan);

        // A plain plan prints what the planner expects of the scan, not what it read. Without the table's estimate (the Plan page's facts
        // hold it) P26 judges the scan as it always did: a sequential scan with an unserved JSON filter is reported.
        withoutFacts.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26", "no facts: Query's own plans keep their advice");

        double reltuples = await AnalyzeAndReadEstimateAsync(bare.Schema, "mt_doc_querytag");
        PlanNode scan = barePlan.Nodes.Single(static x => x.NodeType == "Seq Scan" && x.RelationName == "mt_doc_querytag");
        PlanFacts facts = new(DateTimeOffset.UtcNow, [new PlanRelationFacts(bare.Schema, "mt_doc_querytag", PlanRelationState.Read) { EstimatedRows = reltuples }], [])
        {
            Requested = new Dictionary<PlanRelationRef, int> { [new PlanRelationRef(scan.Schema!, scan.RelationName!)] = 0 },
        };

        PlanContribution plain = await bare.Services.GetServices<IPlanInsightContributor>().Single()
            .ContributeAsync(barePlan, new PlanInsightContext(bare.Scope, facts), Token);

        reltuples.Should().BeGreaterThanOrEqualTo(LargeTable);
        plain.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26");

        await using QueryHarness hidden = await QueryHarness.CreateAsync(
            fixture, "planinsightshidden", configure: static options => options.IsDocumentTypeVisible = static type => type != typeof(QueryTag));

        // The type is hidden, so the scan of its table is any table's: nothing about it is judged or named.
        PlanRunResult result = await hidden.Console.PlanAsync(
            hidden.Scope,
            new PlanRunRequest("select data from " + hidden.Schema + ".mt_doc_querytag where data ->> 'Label' = 'Red'", PlanMode.Plan) { Options = PlanOptions.PageDefault },
            Token);
        QueryPlan plan = QueryPlanReader.Read(result.PlanJson).Plan!;
        PlanContribution contribution = await hidden.Services.GetServices<IPlanInsightContributor>().Single()
            .ContributeAsync(plan, new PlanInsightContext(hidden.Scope, null), Token);

        contribution.Findings.Should().BeEmpty();
        string.Join(" ", contribution.NotJudged.Select(static x => x.Title)).Should().NotContain("QueryTag");
    }

    // -----------------------------------------------------------------------------------------------
    // #189: a plain plan the studio planned itself is judged by the table's row estimate, which the contributor reads
    // -----------------------------------------------------------------------------------------------

    private const string EstimateSentence = "of the table's ~";

    private const string NoEstimateSentence = "the studio has no row estimate for this table here";

    [PostgresFact]
    public async Task A_plain_plan_the_studio_planned_is_judged_by_the_tables_estimate_the_contributor_reads()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightsestimate");

        await SeedLargeTableAsync(harness);
        await AnalyzeAndReadEstimateAsync(harness.Schema, "mt_doc_querytag");

        // Mode A's shape: a plain plan, no facts, planned here.
        (_, PlanContribution here) = await ExplainAsync(harness, PlanMode.Plan, plannedHere: true);

        PlanInsightFinding finding = here.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Subject;
        finding.Message.Should().Contain(EstimateSentence).And.NotContain(NoEstimateSentence);

        // The same plan pasted: nothing is read, and it is judged as it always was, saying so.
        (_, PlanContribution pasted) = await ExplainAsync(harness, PlanMode.Plan);

        pasted.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message.Should().Contain(NoEstimateSentence);
    }

    [PostgresFact]
    public async Task A_small_collection_planned_here_gets_no_warning_and_a_pasted_plan_of_it_is_judged_as_before()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightssmall");

        await harness.Store.BulkInsertAsync(
            Enumerable.Range(0, 50).Select(static i => new QueryTag { Id = "small-" + i, Label = "Other" + i }).ToList(),
            cancellation: Token);
        await AnalyzeAndReadEstimateAsync(harness.Schema, "mt_doc_querytag");

        (QueryPlan plan, PlanContribution here) = await ExplainAsync(harness, PlanMode.Plan, plannedHere: true);

        plan.Nodes.Should().Contain(static x => x.NodeType == "Seq Scan" && x.RelationName == "mt_doc_querytag");
        here.Findings.Should().NotContain(static x => x.Insight.Code == "P26", "fifty documents are read whole by any plan: the issue's case");

        (_, PlanContribution pasted) = await ExplainAsync(harness, PlanMode.Plan);

        pasted.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message.Should().Contain(NoEstimateSentence);
    }

    [PostgresFact]
    public async Task The_estimate_is_read_without_waiting_for_a_lock_on_the_table()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightslockfree");

        await SeedLargeTableAsync(harness);
        await AnalyzeAndReadEstimateAsync(harness.Schema, "mt_doc_querytag");

        // Plan first: planning takes its own locks.
        (QueryPlan plan, _) = await ExplainAsync(harness, PlanMode.Plan, plannedHere: true);

        await using NpgsqlConnection holder = new(fixture.ConnectionString);
        await holder.OpenAsync(Token);
        await using NpgsqlTransaction transaction = await holder.BeginTransactionAsync(Token);

        try
        {
            await using (NpgsqlCommand hold = new("lock table \"" + harness.Schema + "\".\"mt_doc_querytag\" in access exclusive mode", holder, transaction))
            {
                await hold.ExecuteNonQueryAsync(Token);
            }

            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
            limit.CancelAfter(TimeSpan.FromSeconds(5));

            IPlanInsightContributor contributor = harness.Services.GetServices<IPlanInsightContributor>().Single();
            PlanContribution contribution = await contributor.ContributeAsync(plan, new PlanInsightContext(harness.Scope, null) { PlannedHere = true }, limit.Token);

            contribution.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message.Should().Contain(EstimateSentence, "the catalog read does not wait behind the table's lock");
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    [PostgresFact]
    public async Task An_analyzed_plan_reads_nothing_and_is_judged_by_what_it_read()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightsanalyzedhere");

        await SeedLargeTableAsync(harness);
        await AnalyzeAndReadEstimateAsync(harness.Schema, "mt_doc_querytag");

        (_, PlanContribution here) = await ExplainAsync(harness, PlanMode.Analyze, plannedHere: true);
        (_, PlanContribution elsewhere) = await ExplainAsync(harness, PlanMode.Analyze);

        string message = here.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Subject.Message;

        message.Should().Contain("it read").And.NotContain(EstimateSentence).And.NotContain(NoEstimateSentence);
        elsewhere.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message.Should().Contain("it read");
    }

    // -----------------------------------------------------------------------------------------------
    // #186: an index counts only when it starts with exactly the expression the filter tests
    // -----------------------------------------------------------------------------------------------

    private async Task SeedLiveDocsAsync(QueryHarness harness)
    {
        await harness.Store.BulkInsertAsync(
            Enumerable.Range(0, LargeTable).Select(static i => new PlanLiveDoc
            {
                Id = "doc-" + i,
                Email = "e" + i + "@x",
                Tags = ["t" + i],
                Children = [new PlanLiveChild { Name = "c" + i }],
            }).ToList(),
            cancellation: Token);

        // The planner chooses an index by the table's statistics, which a table this new has not got yet.
        await AnalyzeAndReadEstimateAsync(harness.Schema, "mt_doc_planlivedoc");
    }

    private static async Task<(QueryPlan Plan, PlanContribution Contribution)> JudgeAsync(QueryHarness harness, string where)
    {
        IReadOnlyList<QueryDocumentTypeInfo> types = await harness.Queries.ListDocumentTypesAsync(harness.Scope, Token);
        string table = types.Single(static x => x.TypeName == nameof(PlanLiveDoc)).QualifiedTableName;

        PlanRunResult result = await harness.Console.PlanAsync(
            harness.Scope,
            new PlanRunRequest("select data from " + table + " as d where " + where, PlanMode.Analyze) { Options = PlanOptions.PageDefault },
            Token);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);

        QueryPlan plan = QueryPlanReader.Read(result.PlanJson).Plan!;
        IPlanInsightContributor contributor = harness.Services.GetServices<IPlanInsightContributor>().Single();

        return (plan, await contributor.ContributeAsync(plan, new PlanInsightContext(harness.Scope, null), Token));
    }

    [PostgresFact]
    public async Task Marten_writes_the_SQL_the_member_operators_are_read_from()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightsmarten");
        await using IQuerySession session = harness.Store.QuerySession();

        IList<string> wanted = ["t5", "t6"];

        session.Query<PlanLiveDoc>().Where(x => x.Tags.IsOneOf(wanted)).ToCommand().CommandText
            .Should().Contain("CAST(d.data ->> 'Tags' as jsonb) ?| ");
        session.Query<PlanLiveDoc>().Where(x => x.Children.Any(c => c.Name == "c5")).ToCommand().CommandText
            .Should().Contain("d.data -> 'Children' @> ");
    }

    [PostgresFact]
    public async Task A_lower_index_does_not_serve_a_plain_comparison_but_serves_the_lower_one()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(
            fixture, "planinsightslower", configureStore: static options => options.Schema.For<PlanLiveDoc>().Index(x => x.Email, i => i.Casing = ComputedIndex.Casings.Lower));

        await SeedLiveDocsAsync(harness);
        await harness.Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

        (QueryPlan plain, PlanContribution plainFindings) = await JudgeAsync(harness, "d.data ->> 'Email' = 'e5@x'");

        plain.Nodes.Should().Contain(static x => x.NodeType == "Seq Scan" && x.RelationName == "mt_doc_planlivedoc", "the index is on lower(...), not on the member");
        plainFindings.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26")
            .Which.Remedy.Should().Contain("which does not serve this filter: an index serves a filter on exactly the expression it starts with.");

        (QueryPlan lowered, PlanContribution quiet) = await JudgeAsync(harness, "lower(d.data ->> 'Email') = 'e5@x'");

        lowered.Nodes.Should().NotContain(static x => x.NodeType == "Seq Scan");
        quiet.Findings.Should().NotContain(static x => x.Insight.Code == "P26");
    }

    [PostgresFact]
    public async Task A_member_GIN_index_serves_containment_on_the_member_and_not_on_the_whole_document()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        const string children = "d.data -> 'Children' @> '[{\"Name\":\"c5\"}]'";

        await using (QueryHarness bare = await QueryHarness.CreateAsync(fixture, "planinsightsginbare"))
        {
            await SeedLiveDocsAsync(bare);

            (_, PlanContribution contribution) = await JudgeAsync(bare, children);

            contribution.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26")
                .Which.Remedy.Should().Contain("options.Schema.For<PlanLiveDoc>().GinIndexJsonDataMember(x => x.Children);");
        }

        await using QueryHarness member = await QueryHarness.CreateAsync(
            fixture, "planinsightsginmember", configureStore: static options => options.Schema.For<PlanLiveDoc>().GinIndexJsonDataMember(x => x.Children));

        await SeedLiveDocsAsync(member);
        await member.Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

        (QueryPlan served, PlanContribution quiet) = await JudgeAsync(member, children);

        served.Nodes.Should().NotContain(static x => x.NodeType == "Seq Scan");
        quiet.Findings.Select(static x => x.Insight.Code).Should().NotContain("P26").And.NotContain("P27");

        (QueryPlan whole, PlanContribution wholeFindings) = await JudgeAsync(member, "d.data @> '{\"Email\":\"e5@x\"}'");

        whole.Nodes.Should().Contain(static x => x.NodeType == "Seq Scan", "a GIN index on one member does not serve containment on the whole document");
        wholeFindings.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Remedy.Should().Contain("GinIndexJsonData();");
        wholeFindings.Findings.Should().NotContain(static x => x.Insight.Code == "P27");
    }

    [PostgresFact]
    public async Task A_key_existence_test_on_a_member_says_why_no_line_serves_it()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await using QueryHarness harness = await QueryHarness.CreateAsync(fixture, "planinsightskeys");

        await SeedLiveDocsAsync(harness);

        (_, PlanContribution contribution) = await JudgeAsync(harness, "CAST(d.data ->> 'Tags' as jsonb) ?| array['t5','t6']");

        PlanInsightFinding finding = contribution.Findings.Should().ContainSingle(static x => x.Insight.Code == "P26").Subject;
        finding.Message.Should().Contain("a key-existence test (?) on Tags");
        finding.Remedy.Should().Contain("the studio has no line to offer").And.NotContain("Index(x => x.Tags)");
    }

    private async Task<double> AnalyzeAndReadEstimateAsync(string schema, string table)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(Token);

        await using (NpgsqlCommand analyze = new("analyze \"" + schema + "\".\"" + table + "\"", connection))
        {
            await analyze.ExecuteNonQueryAsync(Token);
        }

        await using NpgsqlCommand read = new("select reltuples::float8 from pg_class where oid = (quote_ident(@s) || '.' || quote_ident(@t))::regclass", connection);
        read.Parameters.AddWithValue("s", schema);
        read.Parameters.AddWithValue("t", table);

        return (double) (await read.ExecuteScalarAsync(Token))!;
    }
}
