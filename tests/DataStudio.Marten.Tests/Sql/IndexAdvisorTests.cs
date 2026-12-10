using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Database.Services.Query;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>
/// The index verdict of plan §3.4, differentiator 2: green when an index serves the filter, amber when one
/// names the column but cannot lead with it, red when every row is read — and the <c>StoreOptions</c> line
/// that would fix it.
/// </summary>
public class IndexAdvisorTests
{
    private const string PrimaryKey =
        "CREATE UNIQUE INDEX mt_doc_sqltestcustomer_pkey ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, id)";

    private const string EmailIndex =
        "CREATE INDEX mt_doc_sqltestcustomer_idx_email ON studio_sql.mt_doc_sqltestcustomer USING btree (email)";

    private const string GinIndex =
        "CREATE INDEX mt_doc_sqltestcustomer_idx_data ON studio_sql.mt_doc_sqltestcustomer USING gin (data jsonb_path_ops)";

    private const string CompositeIndex =
        "CREATE INDEX mt_doc_sqltestcustomer_idx_pair ON studio_sql.mt_doc_sqltestcustomer USING btree (mt_last_modified, order_count)";

    private const string ComputedNicknameIndex =
        "CREATE INDEX mt_doc_sqltestcustomer_idx_nick ON studio_sql.mt_doc_sqltestcustomer USING btree (((data -> 'Profile' ->> 'Nickname')))";

    [Fact]
    public void An_id_filter_is_always_green()
    {
        var verdict = Evaluate("id:7", []);

        verdict.Level.ToString().Should().Be("Green");
        verdict.Reason.Should().Contain("primary key");
        verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void A_duplicated_column_that_leads_an_index_is_green()
    {
        var verdict = Evaluate("email = bob@example.com", [EmailIndex]);

        verdict.Level.ToString().Should().Be("Green");
        verdict.Reason.Should().Contain("email");
    }

    /// <summary>
    /// PL-4, REVIEW-PL-4 F1: Marten 10 leads a conjoined type's indexes with <c>tenant_id</c>. Such an index serves a statement that tests <c>tenant_id</c>
    /// (a tenant in scope, or a <c>tenant:</c> term) and, before Postgres 18's skip scan, no other.
    /// </summary>
    [Fact]
    public void A_duplicated_column_that_follows_tenant_id_in_an_index_is_green_only_where_the_search_tests_tenant_id()
    {
        const string tenantLed =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_email ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, email)";

        var verdict = Evaluate("email = bob@example.com", [tenantLed], tenantInScope: true);

        verdict.Level.ToString().Should().Be("Green");
        verdict.Reason.Should().Contain("email");
        Evaluate("ordercount = 3", [tenantLed], tenantInScope: true).Level.ToString().Should().Be("Red", "the second key is email, not order_count");

        Evaluate("email = bob@example.com", [tenantLed]).Level.ToString().Should().Be("Amber", "no tenant is in scope, so the statement does not test tenant_id");
        Evaluate("email = bob@example.com", [tenantLed], tenantInScope: false).Reason.Should().Contain("does not lead");

        IndexAdvice withTenantTerm = IndexAdvisor.Evaluate(
            SqlTestTables.FullyFeatured(),
            [new StoreIndex("index_0", tenantLed)],
            SearchGrammar.Parse("tenant:acme email = bob@example.com").Predicates);

        withTenantTerm.Predicates.Single(static x => x.Predicate is DocumentPredicate.FieldCompare).Verdict.Level.ToString().Should().Be("Green", "a tenant: term is a tenant_id test");
    }

    [Fact]
    public void A_sort_and_a_deleted_filter_behind_tenant_id_are_judged_by_the_same_rule()
    {
        const string tenantLed =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_email ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, email)";
        const string deletedLed =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_mt_deleted ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, mt_deleted)";
        StoreIndex[] indexes = [new StoreIndex("a", tenantLed), new StoreIndex("b", deletedLed)];
        DocumentTableInfo table = SqlTestTables.FullyFeatured();
        DocumentColumn sort = new DocumentColumn.Duplicated("email");

        IndexAdvisor.EvaluateSort(table, indexes, sort, testsTenantId: true).Level.ToString().Should().Be("Green");
        IndexAdvisor.EvaluateSort(table, indexes, sort, testsTenantId: false).Level.ToString().Should().Be("Amber");
        IndexAdvisor.Evaluate(table, indexes, new DocumentPredicate.IsDeleted(true), testsTenantId: true).Level.ToString().Should().Be("Green");
        IndexAdvisor.Evaluate(table, indexes, new DocumentPredicate.IsDeleted(true), testsTenantId: false).Level.ToString().Should().Be("Amber");
    }

    [Fact]
    public void A_duplicated_column_that_only_trails_an_index_is_amber()
    {
        var verdict = Evaluate("ordercount = 3", [CompositeIndex]);

        verdict.Level.ToString().Should().Be("Amber");
        verdict.Reason.Should().Contain("does not lead");
    }

    [Fact]
    public void A_duplicated_column_with_no_index_is_red_and_suggests_one()
    {
        var verdict = Evaluate("email = bob@example.com", [PrimaryKey]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().Index(x => x.Email);");
    }

    /// <summary>
    /// A member a metadata column stores gets index advice, never "duplicate it" — because Marten would
    /// discard that.
    /// </summary>
    /// <remarks>
    /// <c>Duplicate(x =&gt; x.Version)</c> against a <c>[Version]</c> member does not produce a second
    /// column: Marten re-points that very field at <c>mt_version</c> and marks it search-only. Advice a
    /// person can follow and then find nothing changed is worse than no advice, and this screen's only
    /// claim is that its advice is true.
    /// </remarks>
    [Fact]
    public void A_member_a_metadata_column_stores_is_advised_to_index_that_column_not_to_duplicate_it()
    {
        var value = Guid.NewGuid();

        var verdict = IndexAdvisor.Evaluate(
                SqlTestTables.Versioned(),
                [],
                SearchGrammar.Parse($"version = {value:D}").Predicates)
            .Predicates.Single().Verdict;

        verdict.Level.ToString().Should().Be("Red");
        verdict.Reason.Should().Contain("mt_version is where Marten stores Version");
        verdict.Reason.Should().NotContain("duplicated field");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestVersionedNote>().Index(x => x.Version);");
    }

    [Fact]
    public void A_property_that_is_only_in_the_json_is_red_and_suggests_duplicating_it()
    {
        var verdict = Evaluate("profile.nickname = bob", [PrimaryKey]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Reason.Should().Contain("only in the JSON");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().Duplicate(x => x.Profile.Nickname);");
    }

    /// <summary>
    /// A GIN index on <c>data</c> serves <c>@&gt;</c> and nothing else. Saying otherwise would be the most
    /// misleading thing this advisor could do.
    /// </summary>
    [Fact]
    public void A_gin_index_does_not_make_a_json_path_comparison_green()
    {
        var verdict = Evaluate("profile.nickname = bob", [GinIndex]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Reason.Should().Contain("containment (@>)");
    }

    /// <summary>
    /// PL-4, on purpose (this was <c>A_computed_index_on_the_same_path_is_green</c>, which pinned the fault): the search compares
    /// <c>(d.data #&gt;&gt; '{Profile,Nickname}')</c>, and an index serves a filter on exactly the expression it starts with, so Marten's
    /// computed index on <c>data -&gt; 'Profile' -&gt;&gt; 'Nickname'</c> is not used (measured on PostgreSQL 15 and 18: a sequential scan).
    /// </summary>
    [Fact]
    public void A_computed_index_does_not_serve_the_searchs_path_comparison()
    {
        var verdict = Evaluate("Profile.Nickname = bob", [ComputedNicknameIndex]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Reason.Should().Be(
            "Profile.Nickname is compared as (d.data #>> '{Profile,Nickname}'), which the index index_0 does not serve: "
            + "an index serves a filter on exactly the expression it starts with.");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().Duplicate(x => x.Profile.Nickname);");
    }

    [Fact]
    public void An_index_on_the_path_expression_the_search_compares_makes_it_green()
    {
        const string onPath =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING btree (((data #>> '{Profile,Nickname}'::text[])))";

        var verdict = Evaluate("Profile.Nickname = bob", [onPath]);

        verdict.Level.ToString().Should().Be("Green");
        verdict.Reason.Should().Be("The index index_0 serves this comparison.");
    }

    [Fact]
    public void A_number_compared_through_the_path_is_not_served_by_Martens_cast_index()
    {
        const string castIndex =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING btree ((((data ->> 'Score'::text))::integer))";
        const string onPathCast =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING btree ((((data #>> '{Score}'::text[]))::numeric))";

        Evaluate("Score > 5", [castIndex]).Level.ToString().Should().Be("Red");
        Evaluate("Score > 5", [onPathCast]).Level.ToString().Should().Be("Green");
        Evaluate("Score < 5", [onPathCast]).Level.ToString().Should().Be("Green", "a bare b-tree serves a range");
    }

    [Fact]
    public void Containment_is_red_beside_only_a_member_GIN_index_and_amber_beside_a_partial_one()
    {
        const string member =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING gin (((data -> 'Children'::text)) jsonb_path_ops)";
        const string partial =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING gin (data jsonb_path_ops) WHERE (mt_deleted = false)";

        var onMember = Evaluate("""@> {"vip":true}""", [member]);

        onMember.Level.ToString().Should().Be("Red");
        onMember.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().GinIndexJsonData();");

        var onPartial = Evaluate("""@> {"vip":true}""", [partial]);

        onPartial.Level.ToString().Should().Be("Amber");
        onPartial.Reason.Should().Be(
            "The index index_0 serves this containment test only where its condition ((mt_deleted = false)) holds, which the studio cannot tell of this statement.");
    }

    [Fact]
    public void A_not_equal_test_on_a_duplicated_column_is_red_whatever_the_index()
    {
        var table = SqlTestTables.FullyFeatured();
        StoreIndex[] indexes = [new StoreIndex("e", EmailIndex)];

        var verdict = IndexAdvisor.Evaluate(table, indexes, new DocumentPredicate.FieldCompare(["email"], ComparisonOperator.NotEqual, new SearchValue.Text("x")));

        verdict.Level.ToString().Should().Be("Red");
        verdict.Reason.Should().Be("A not-equal or NOT LIKE test on email reads every row, whatever the index.");
        verdict.Suggestion.Should().BeNull();

        IndexAdvisor.Evaluate(table, indexes, new DocumentPredicate.FieldCompare(["email"], ComparisonOperator.NotEqual, new SearchValue.Null()))
            .Level.ToString().Should().Be("Green", "is not null reads the column the index leads with");
    }

    [Fact]
    public void The_search_compares_a_path_as_the_text_array_Postgres_prints_it()
    {
        DocumentQueryBuilder.ArrayLiteral(["Email"]).Should().Be("'{Email}'");
        DocumentQueryBuilder.ArrayLiteral(["A", "B"]).Should().Be("'{A,B}'");
        DocumentQueryBuilder.ArrayLiteral(["a,b", "c\"d", "e f", "g'h", "NULL", "null", "", "back\\slash", "{x}", "plain"]).Should().Be(
            "'{\"a,b\",\"c\\\"d\",\"e f\",g''h,\"NULL\",\"null\",\"\",\"back\\\\slash\",\"{x}\",plain}'");
        DocumentQueryBuilder.ArrayLiteral(["it's a"]).Should().Be("'{\"it''s a\"}'");
    }

    [Fact]
    public void The_search_names_the_expression_it_compares()
    {
        var table = SqlTestTables.FullyFeatured();

        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["Name"], ComparisonOperator.Equal, new SearchValue.Text("a")))!
            .Expression.Should().Be("(d.data #>> '{Name}')");
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["Score"], ComparisonOperator.GreaterThan, new SearchValue.Number(5)))!
            .Expression.Should().Be("(d.data #>> '{Score}')::numeric");
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["Seen"], ComparisonOperator.Equal, new SearchValue.Boolean(true)))!
            .Expression.Should().Be("(d.data #>> '{Seen}')::boolean");
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["Born"], ComparisonOperator.Equal, new SearchValue.Timestamp(DateTimeOffset.UnixEpoch)))!
            .Expression.Should().Be("(d.data #>> '{Born}')::timestamptz");

        JsonOperand column = DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["Email"], ComparisonOperator.Equal, new SearchValue.Text("a")))!;

        column.Column.Should().Be("email");
        column.Expression.Should().Be("email");
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FieldCompare(["OrderCount"], ComparisonOperator.Equal, new SearchValue.Text("many")))!
            .Column.Should().BeNull("a literal the column cannot take is compared through the JSON, as the SQL does");
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.Contains("{}"))!.Use.Should().Be(JsonIndexUse.Containment);
        DocumentQueryBuilder.SearchOperand(table, new DocumentPredicate.FreeText("x")).Should().BeNull();
    }

    /// <summary>
    /// A duplicated field and a computed index on the same property are different things: the filter runs
    /// against the <em>column</em>, and an index on <c>data -&gt; 'Address' -&gt;&gt; 'City'</c> cannot
    /// serve it. Calling that green would be advice that makes the page slower.
    /// </summary>
    [Fact]
    public void A_computed_index_does_not_cover_a_filter_that_runs_against_the_duplicated_column()
    {
        var computedOnCity =
            "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING btree (((data -> 'Address' ->> 'City')))";

        Evaluate("Address.City = Helsinki", [computedOnCity]).Level.ToString().Should().Be("Red");
    }

    [Fact]
    public void Containment_is_green_with_a_gin_index_and_red_without_one()
    {
        Evaluate("""@> {"vip":true}""", [GinIndex]).Level.ToString().Should().Be("Green");

        var without = Evaluate("""@> {"vip":true}""", [PrimaryKey]);

        without.Level.ToString().Should().Be("Red");
        without.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().GinIndexJsonData();");
    }

    [Fact]
    public void Free_text_is_always_red_and_offers_nothing()
    {
        var verdict = Evaluate("urgent", [GinIndex, EmailIndex, PrimaryKey]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Suggestion.Should().BeNull("no index serves a leading-wildcard match over the whole document");
    }

    [Fact]
    public void A_contains_match_on_a_duplicated_column_is_amber_and_names_the_only_index_that_would_help()
    {
        var verdict = Evaluate("email ~ example", [EmailIndex]);

        verdict.Level.ToString().Should().Be("Amber");
        verdict.Reason.Should().Contain("pg_trgm");
    }

    [Fact]
    public void A_trigram_index_makes_a_contains_match_green()
    {
        var trigram =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_email_trgm ON studio_sql.mt_doc_sqltestcustomer USING gin (email gin_trgm_ops)";

        Evaluate("email ~ example", [trigram]).Level.ToString().Should().Be("Green");
    }

    [Fact]
    public void A_contains_match_on_a_json_only_property_is_red()
    {
        Evaluate("profile.nickname ~ bo", [GinIndex]).Level.ToString().Should().Be("Red");
    }

    [Fact]
    public void The_tenant_filter_is_green_when_tenant_id_leads_the_primary_key()
    {
        Evaluate("tenant:acme", [PrimaryKey]).Level.ToString().Should().Be("Green");
    }

    [Fact]
    public void The_deleted_filter_suggests_the_soft_delete_index_when_nothing_covers_it()
    {
        var verdict = Evaluate("is:deleted", [PrimaryKey]);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().SoftDeletedWithIndex();");
    }

    /// <summary>
    /// Sorting by <c>mt_last_modified</c> is red, and says both what fixes it and why the fix is a
    /// declaration rather than a <c>create index</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Index(x =&gt; …)</c> takes a member expression on the document and so cannot name a metadata
    /// column; <c>IndexLastModified()</c> is the one Marten ships for this column, and it is better advice
    /// than the equivalent DDL rather than merely more convenient. An index the configuration does not ask
    /// for is dropped by the next apply — <c>AutoCreate.CreateOrUpdate</c> is not additive, and Weasel's
    /// <c>TableDelta.WriteUpdate</c> writes <c>drop index</c> for every physical index that is not in the
    /// expected table's list. So a person who follows a raw-DDL suggestion loses the index the first time
    /// anybody applies a migration, and never finds out why the page got slow again.
    /// </para>
    /// </remarks>
    [Fact]
    public void Sorting_by_last_modified_without_an_index_suggests_IndexLastModified()
    {
        var verdict = IndexAdvisor.EvaluateSort(
            SqlTestTables.FullyFeatured(),
            [new StoreIndex("pk", PrimaryKey)],
            new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified));

        verdict.Level.ToString().Should().Be("Red");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().IndexLastModified();");
        verdict.Reason.Should().Contain("CreateOrUpdate is not additive")
            .And.Contain("dropped by the next apply");
    }

    /// <summary>An index that leads with the column turns the same sort green and drops the advice.</summary>
    [Fact]
    public void Sorting_by_last_modified_with_an_index_on_it_is_green()
    {
        const string LastModifiedIndex =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_mt_last_modified ON studio_sql.mt_doc_sqltestcustomer " +
            "USING btree (mt_last_modified)";

        var verdict = IndexAdvisor.EvaluateSort(
            SqlTestTables.FullyFeatured(),
            [new StoreIndex("lm", LastModifiedIndex)],
            new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified));

        verdict.Level.ToString().Should().Be("Green");
        verdict.Suggestion.Should().BeNull();
    }

    // ------------------------------------------------------------------------------------------------
    // The subclass verdict (P2-perf deliverable 5)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A subclass filter on a migrated hierarchy is green, because Marten does index <c>mt_doc_type</c>.
    /// </summary>
    /// <remarks>
    /// <c>Marten.Storage.DocumentTable</c>'s constructor runs
    /// <c>if (mapping.IsHierarchy()) { Indexes.Add(new DocumentIndex(_mapping, SchemaConstants.DocumentTypeColumn)); … }</c>
    /// — checked against the 9.35.0 tag on 2026-09-14, and asserted against a real migrated schema by
    /// <c>DocumentSubclassIndexLiveTests</c>. The advisor's own remark used to say the opposite, which
    /// would have had somebody go and create an index Marten had already made.
    /// </remarks>
    [Fact]
    public void A_subclass_filter_is_green_on_a_hierarchy_Marten_has_migrated()
    {
        const string DocTypeIndex =
            "CREATE INDEX mt_doc_sqltestcustomer_idx_mt_doc_type ON studio_sql.mt_doc_sqltestcustomer " +
            "USING btree (mt_doc_type)";

        var verdict = IndexAdvisor.Evaluate(
            SqlTestTables.Hierarchy(),
            [new StoreIndex("pk", PrimaryKey), new StoreIndex("doctype", DocTypeIndex)],
            new DocumentPredicate.SubclassIs("sqltestvipcustomer"));

        verdict.Level.ToString().Should().Be("Green");
        verdict.Reason.Should().Contain("mt_doc_type");
    }

    /// <summary>
    /// The same filter is amber when the index is missing, and says that means unapplied drift.
    /// </summary>
    /// <remarks>
    /// Amber rather than red because the column is on every row of a table the page was going to read
    /// anyway — but the wording matters: this is not "Marten does not index this", which was the old text
    /// and was simply untrue. It is "Marten declares this index and your database does not have it", which
    /// is a fact somebody can act on from the Schema screen.
    /// </remarks>
    [Fact]
    public void A_subclass_filter_on_an_unmigrated_hierarchy_is_amber_and_says_the_index_is_missing()
    {
        var verdict = IndexAdvisor.Evaluate(
            SqlTestTables.Hierarchy(),
            [new StoreIndex("pk", PrimaryKey)],
            new DocumentPredicate.SubclassIs("sqltestvipcustomer"));

        verdict.Level.ToString().Should().Be("Amber");
        verdict.Reason.Should().Contain("declares an index")
            .And.Contain("migration has not been applied");
        verdict.Reason.Should().NotContain("creates no index", "Marten does create one - that was the bug");
    }

    [Fact]
    public void Sorting_by_id_is_green()
    {
        IndexAdvisor.EvaluateSort(SqlTestTables.FullyFeatured(), [], DocumentColumn.ById)
            .Level.ToString().Should().Be("Green");
    }

    [Fact]
    public void The_worst_verdict_wins_for_the_search_as_a_whole()
    {
        var advice = IndexAdvisor.Evaluate(
            SqlTestTables.FullyFeatured(),
            [new StoreIndex("pk", PrimaryKey), new StoreIndex("email", EmailIndex)],
            SearchGrammar.Parse("id:7 email = bob urgent").Predicates);

        advice.Predicates.Select(x => x.Verdict.Level.ToString()).Should().Equal("Green", "Green", "Red");
        advice.Worst.ToString().Should().Be("Red");
    }

    [Fact]
    public void The_sort_verdict_counts_towards_the_worst_one()
    {
        var advice = IndexAdvisor.Evaluate(
            SqlTestTables.FullyFeatured(),
            [new StoreIndex("pk", PrimaryKey)],
            SearchGrammar.Parse("id:7").Predicates,
            new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified));

        advice.Worst.ToString().Should().Be("Red");
        advice.Sort.Should().NotBeNull();
    }

    [Fact]
    public void An_empty_search_on_a_table_with_no_indexes_is_green()
    {
        IndexAdvisor.Evaluate(SqlTestTables.MetadataLess(), [], []).Worst.ToString().Should().Be("Green");
    }

    [Theory]
    [InlineData("CREATE INDEX i ON t USING btree (email)", "email")]
    [InlineData("CREATE INDEX i ON t USING btree (email, name)", "email")]
    [InlineData("CREATE INDEX i ON t USING btree (\"Email\")", "email")]
    [InlineData("CREATE INDEX i ON t USING btree (email DESC)", "email")]
    [InlineData("CREATE INDEX i ON t USING gin (data jsonb_path_ops)", "data")]
    public void The_leading_column_is_read_out_of_the_definition(string definition, string expected) =>
        IndexAdvisor.LeadingColumn(definition.ToLowerInvariant()).Should().Be(expected);

    // ------------------------------------------------------------------------------------------------
    // 8f7r: a member the store's mapping declares is compared as Marten compares it, so its computed index serves the search.
    // ------------------------------------------------------------------------------------------------

    private static (IndexVerdict Verdict, IReadOnlyDictionary<string, SearchMember> Members) EvaluateMember(
        string search, string[] definitions, bool tenantInScope = false, Action<global::Marten.StoreOptions>? configure = null)
    {
        global::Marten.Schema.IDocumentType mapping = SqlTestStore.DocumentType<LocatorDoc>(configure);
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping);
        StoreIndex[] indexes = [.. definitions.Select(static (x, i) => new StoreIndex("index_" + i, x))];
        IReadOnlyList<DocumentPredicate> predicates = SearchGrammar.Parse(search).Predicates;
        var context = new DataStudio.Marten.Services.Documents.DocumentDataService.CollectionContext(table, mapping, typeof(LocatorDoc), null, true, null);
        IReadOnlyDictionary<string, SearchMember> members = DataStudio.Marten.Services.Documents.DocumentDataService.SearchMembers(context, indexes, predicates, tenantInScope);

        return (IndexAdvisor.Evaluate(table, indexes, predicates, null, tenantInScope, members).Predicates.Single(static x => x.Predicate is DocumentPredicate.FieldCompare or DocumentPredicate.FieldLike).Verdict, members);
    }

    [Theory]
    [InlineData("Email = a@x", "((data ->> 'Email'::text))")]
    [InlineData("Number = 5", "((((data ->> 'Number'::text))::integer))")]
    [InlineData("Number > 990", "((((data ->> 'Number'::text))::integer))")]
    [InlineData("Flag = true", "((((data ->> 'Flag'::text))::boolean))")]
    [InlineData("Ref = 6f1c2a52-8a4e-4a51-9d5a-0d1d0c9d3b11", "((((data ->> 'Ref'::text))::uuid))")]
    [InlineData("Address.City = Oslo", "(((data -> 'Address'::text) ->> 'City'::text))")]
    [InlineData("Email = null", "((data ->> 'Email'::text))")]
    public void A_computed_index_on_a_declared_member_serves_the_search_and_the_verdict_is_green(string search, string key)
    {
        (IndexVerdict verdict, _) = EvaluateMember(search, ["CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree (" + key + ")"]);

        verdict.Level.Should().Be(IndexVerdictLevel.Green, verdict.Reason);
        verdict.Reason.Should().Be("The index index_0 serves this comparison.");
    }

    [Fact]
    public void A_date_member_is_written_with_the_function_only_beside_an_index_that_starts_with_it()
    {
        string function = "CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree (studio_sql.mt_immutable_timestamp((data ->> 'Date'::text)))";

        (IndexVerdict served, IReadOnlyDictionary<string, SearchMember> withFunction) = EvaluateMember("Date >= 2026-03-01", [function]);
        (IndexVerdict unserved, IReadOnlyDictionary<string, SearchMember> without) = EvaluateMember("Date >= 2026-03-01", []);

        served.Level.Should().Be(IndexVerdictLevel.Green, served.Reason);
        withFunction.Values.Single().UseFunction.Should().BeTrue();
        unserved.Level.Should().Be(IndexVerdictLevel.Red);
        without.Values.Single().UseFunction.Should().BeFalse("without an index the inline cast is the cheaper plan");
        unserved.Suggestion.Should().Contain("Duplicate(x => x.Date)");
    }

    [Fact]
    public void A_path_with_no_member_keeps_the_JSON_path_verdict_and_the_near_miss_sentence()
    {
        (IndexVerdict verdict, IReadOnlyDictionary<string, SearchMember> members) = EvaluateMember(
            "Nope = x", ["CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree (((data ->> 'Nope'::text)))"]);

        members.Should().BeEmpty();
        verdict.Level.Should().Be(IndexVerdictLevel.Red);
        verdict.Reason.Should().Contain("does not serve: an index serves a filter on exactly the expression it starts with");
    }

    /// <summary>REVIEW-PL-4 F1 for a member: the tenant-led computed index serves the search only where it tests tenant_id.</summary>
    [Fact]
    public void A_tenant_led_computed_index_serves_a_declared_member_only_with_a_tenant_in_scope()
    {
        const string tenantLed = "CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree (tenant_id, ((data ->> 'Email'::text)))";
        Action<global::Marten.StoreOptions> tenanted = static o => o.Schema.For<LocatorDoc>().MultiTenanted();

        EvaluateMember("Email = a@x", [tenantLed], tenantInScope: true, configure: tenanted).Verdict.Level.Should().Be(IndexVerdictLevel.Green);
        EvaluateMember("Email = a@x", [tenantLed], tenantInScope: false, configure: tenanted).Verdict.Level.Should().NotBe(IndexVerdictLevel.Green);
        EvaluateMember("tenant:acme Email = a@x", [tenantLed], tenantInScope: false, configure: tenanted).Verdict.Level.Should().Be(IndexVerdictLevel.Green, "a tenant: term is a tenant_id test");
    }

    // ------------------------------------------------------------------------------------------------
    // zc9x: the verdict of a sort by a member the store's mapping declares.
    // ------------------------------------------------------------------------------------------------

    private static (IndexVerdict Verdict, SortMember? Member) EvaluateSortMember(string member, SortDirection direction, params string[] definitions)
    {
        global::Marten.Schema.IDocumentType mapping = SqlTestStore.DocumentType<LocatorDoc>();
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping);
        StoreIndex[] indexes = [.. definitions.Select(static (x, i) => new StoreIndex("index_" + i, x))];
        var context = new DataStudio.Marten.Services.Documents.DocumentDataService.CollectionContext(table, mapping, typeof(LocatorDoc), null, true, null);
        var sort = new DocumentColumn.JsonPath(member.Split('.'));
        SortMember? sortMember = DataStudio.Marten.Services.Documents.DocumentDataService.ResolveSortMember(context, indexes, [], sort, direction);

        return (IndexAdvisor.EvaluateSort(table, indexes, sort, false, sortMember, direction), sortMember);
    }

    private const string NumberIndex = "CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree ((((data ->> 'Number'::text))::integer))";

    [Fact]
    public void An_ascending_sort_by_an_indexed_member_is_green()
    {
        IndexVerdict verdict = EvaluateSortMember("Number", SortDirection.Ascending, NumberIndex).Verdict;

        verdict.Level.Should().Be(IndexVerdictLevel.Green);
        verdict.Reason.Should().Be("The index index_0 serves this order.");
        verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void An_ascending_sort_beside_a_partial_index_is_amber()
    {
        IndexVerdict verdict = EvaluateSortMember(
            "Number", SortDirection.Ascending, NumberIndex + " WHERE (mt_deleted = false)").Verdict;

        verdict.Level.Should().Be(IndexVerdictLevel.Amber);
        verdict.Reason.Should().StartWith("The index index_0 serves this order only where its condition (").And.Contain("which the studio cannot tell of this statement.");
    }

    [Fact]
    public void An_ascending_sort_with_no_serving_index_is_red_and_offers_the_index_line()
    {
        IndexVerdict verdict = EvaluateSortMember("Number", SortDirection.Ascending).Verdict;

        verdict.Level.Should().Be(IndexVerdictLevel.Red);
        verdict.Reason.Should().Be("Sorting by Number reads and sorts the whole collection: no index starts with the expression Marten writes for it.");
        verdict.Suggestion.Should().Contain("Index(x => x.Number)");
    }

    [Fact]
    public void A_nested_member_names_its_members_in_the_line()
    {
        EvaluateSortMember("Address.City", SortDirection.Ascending).Verdict.Suggestion.Should().Contain("Index(x => x.Address.City)");
    }

    [Fact]
    public void A_descending_sort_beside_a_serving_index_is_amber_and_says_it_reads_the_whole_collection()
    {
        IndexVerdict verdict = EvaluateSortMember("Number", SortDirection.Descending, NumberIndex).Verdict;

        verdict.Level.Should().Be(IndexVerdictLevel.Amber);
        verdict.Reason.Should().Be(
            "The index index_0 serves this order ascending. Descending, with the documents that have no Number kept last, Postgres reads and sorts the whole collection.");
        verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void A_descending_sort_with_no_serving_index_is_red_and_carries_no_line()
    {
        IndexVerdict verdict = EvaluateSortMember("Number", SortDirection.Descending).Verdict;

        verdict.Level.Should().Be(IndexVerdictLevel.Red);
        verdict.Reason.Should().Be(
            "Sorting by Number descending, with the documents that have no Number kept last, reads and sorts the whole collection: the index Marten declares for it would serve the ascending order only.");
        verdict.Suggestion.Should().BeNull("Marten's Index is ASC NULLS LAST and cannot serve DESC NULLS LAST");
    }

    [Fact]
    public void A_path_with_no_member_keeps_todays_sort_verdict()
    {
        (IndexVerdict verdict, SortMember? member) = EvaluateSortMember("Nope", SortDirection.Ascending);

        member.Should().BeNull();
        verdict.Level.Should().Be(IndexVerdictLevel.Red);
        verdict.Suggestion.Should().Contain("Duplicate(");
    }

    [Fact]
    public void A_date_sort_uses_the_function_only_ascending_and_where_an_index_serves_it_including_an_imagined_one()
    {
        string function = "CREATE INDEX ix ON studio_sql.mt_doc_locatordoc USING btree (studio_sql.mt_immutable_timestamp((data ->> 'Date'::text)))";

        EvaluateSortMember("Date", SortDirection.Ascending, function).Member!.UseFunction.Should().BeTrue();
        EvaluateSortMember("Date", SortDirection.Descending, function).Member!.UseFunction.Should().BeFalse("no default index serves the descending order, and the function costs five times the cast");
        EvaluateSortMember("Date", SortDirection.Ascending).Member!.UseFunction.Should().BeFalse();

        // What-if: the index the sort's Red line offers is the one among the candidates, so the statement the page would run once it exists sorts by the function.
        global::Marten.Schema.IDocumentType mapping = SqlTestStore.DocumentType<LocatorDoc>();
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping);
        var sort = new DocumentColumn.JsonPath(["Date"]);
        var context = new DataStudio.Marten.Services.Documents.DocumentDataService.CollectionContext(table, mapping, typeof(LocatorDoc), null, true, null);
        SortMember without = DataStudio.Marten.Services.Documents.DocumentDataService.ResolveSortMember(context, [], [], sort, SortDirection.Ascending)!;
        IndexAdvice advice = IndexAdvisor.Evaluate(table, [], [], sort, sortMember: without, direction: SortDirection.Ascending);
        IReadOnlyList<DataStudio.Postgres.Services.Query.HypotheticalIndex> offered =
            DataStudio.Marten.Services.Documents.DocumentDataService.WhatIfIndexes(mapping, table, advice, sort, without);

        offered.Should().ContainSingle().Which.Definition.Should().Contain("mt_immutable_timestamp");

        SortMember imagined = DataStudio.Marten.Services.Documents.DocumentDataService.ResolveSortMember(
            context, [new StoreIndex("hypothetical", offered[0].Definition)], [], sort, SortDirection.Ascending)!;

        imagined.UseFunction.Should().BeTrue();
        imagined.Locator.Sql(imagined.UseFunction).Should().Contain("mt_immutable_timestamp");
    }

    [Fact]
    public void A_descending_sort_offers_no_what_if()
    {
        global::Marten.Schema.IDocumentType mapping = SqlTestStore.DocumentType<LocatorDoc>();
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping);
        var sort = new DocumentColumn.JsonPath(["Number"]);
        (IndexVerdict _, SortMember? member) = EvaluateSortMember("Number", SortDirection.Descending);
        IndexAdvice advice = IndexAdvisor.Evaluate(table, [], [], sort, sortMember: member, direction: SortDirection.Descending);

        DataStudio.Marten.Services.Documents.DocumentDataService.WhatIfIndexes(mapping, table, advice, sort, member).Should().BeEmpty();
    }

    private static IndexVerdict Evaluate(string search, string[] definitions, bool tenantInScope = false)
    {
        var indexes = definitions.Select((x, i) => new StoreIndex("index_" + i, x)).ToArray();

        return IndexAdvisor.Evaluate(
            SqlTestTables.FullyFeatured(), indexes, SearchGrammar.Parse(search).Predicates, tenantInScope: tenantInScope).Predicates.Single().Verdict;
    }
}
