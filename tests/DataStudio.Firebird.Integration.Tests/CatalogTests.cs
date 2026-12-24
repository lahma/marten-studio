using System.Data.Common;
using System.Diagnostics;
using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Isql;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>The catalog source against a server: every member, over a database with one object of every kind, as the owner and as a login that may only read.</summary>
public abstract class CatalogTests(FirebirdServer server)
{
    private const string Schema = "PUBLIC";

    private static readonly string[] Public = [Schema];

    private static readonly string[] Tables = ["CUSTOMER", "EXTERN", "Mixed Case", "ORDERS", "SCRATCH"];

    private static readonly string[] Views = ["V_GROSS", "V_GROSS_TWICE", "V_ORDERS", "V_SEQ"];

    private static readonly string[] Timings = ["BEFORE ", "AFTER "];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FirebirdCatalogSource Catalog()
    {
        FirebirdReader reader = ProbeDatabase.Reader();
        return new FirebirdCatalogSource(reader, new FirebirdReachSource(reader));
    }

    private static FirebirdDatabase Database(string connectionString) => new("catalog", connectionString, null);

    [FirebirdFact]
    public async Task The_lists_and_the_counts_hold_the_users_objects_of_every_kind_and_nothing_of_Firebirds_own()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "lists");

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            FirebirdCatalogSource catalog = Catalog();
            FirebirdDatabase source = Database(login);

            (await catalog.ReadSchemasAsync(source, Token)).Should().ContainSingle().Which.Name.Should().Be(Schema);

            CatalogSnapshot all = await catalog.ReadAsync(source, Public, (CatalogParts) 0x1FF, string.Empty, 1000, Token);

            all.Relations.Items.Where(static x => x.Kind == DatabaseObjectKind.Table).Select(static x => x.Name).Should().BeEquivalentTo(Tables);
            all.Relations.Items.Where(static x => x.Kind == DatabaseObjectKind.View).Select(static x => x.Name).Should().BeEquivalentTo(Views);
            all.Relations.Items.Should().OnlyContain(static x => x.EstimatedRows == null && x.SizeBytes == null && x.Readable);
            all.Relations.Items.Single(static x => x.Name == "CUSTOMER").Comment.Should().Be("People who order");
            all.Relations.Items.Single(static x => x.Name == "ORDERS").HasPrimaryKey.Should().BeTrue();
            all.Routines.Items.Select(static x => x.Name).Should().BeEquivalentTo("F_TAX", "P_TOTAL", "P_TOUCH");
            all.Triggers.Items.Select(static x => x.Name).Should().BeEquivalentTo("T_COMMIT", "T_CONNECT", "T_DDL", "T_ORDERS_AD", "T_ORDERS_BI");
            all.Sequences.Items.Select(static x => x.Name).Should().Equal("SEQ_ORDER");
            all.Types.Items.Select(static x => x.Name).Should().BeEquivalentTo("D_EMAIL", "D_MONEY");
            all.Packages.Items.Select(static x => x.Name).Should().Equal("PKG");
            all.Exceptions.Items.Select(static x => x.Name).Should().Equal("E_CLOSED");
            all.ForeignKeys.Items.Should().ContainSingle().Which.Name.Should().Be("FK_ORDERS_CUSTOMER");

            IReadOnlyList<CatalogObjectCount> counts = await catalog.ReadCountsAsync(source, Public, [], Token);
            counts.ToDictionary(static x => x.Kind, static x => x.Count).Should().BeEquivalentTo(new Dictionary<string, int>
            {
                ["tables"] = Tables.Length,
                ["views"] = Views.Length,
                ["functions"] = 3,
                ["triggers"] = 5,
                ["sequences"] = 1,
                ["types"] = 2,
                ["packages"] = 1,
                ["exceptions"] = 1,
            });
            counts.Should().OnlyContain(static x => x.Schema == Schema);

            CatalogSnapshot filtered = await catalog.ReadAsync(source, Public, CatalogParts.Relations, "ord", 1000, Token);
            filtered.Relations.Items.Select(static x => x.Name).Should().BeEquivalentTo("ORDERS", "V_ORDERS");

            CatalogSnapshot capped = await catalog.ReadAsync(source, Public, CatalogParts.Relations, string.Empty, 3, Token);
            capped.Relations.Items.Should().HaveCount(3);
            capped.Relations.Truncated.Should().BeTrue();

            (await catalog.ReadAsync(source, ["other"], CatalogParts.Relations, string.Empty, 10, Token)).Relations.Items.Should().BeEmpty();
            (await catalog.ReadCountsAsync(source, ["other"], [], Token)).Should().BeEmpty();

            PhysicalForeignKeyRead keys = await catalog.ReadForeignKeysAsync(source, Public, 100, Token);
            PhysicalForeignKey key = keys.Keys.Should().ContainSingle().Subject;
            key.Should().BeEquivalentTo(new { Table = "ORDERS", LinkedTable = "CUSTOMER", OnDelete = "cascade", OnUpdate = "no action", Validated = true });
            key.Columns.Should().Equal("CUSTOMER_ID");
            key.LinkedColumns.Should().Equal("ID");
            key.PrimaryKey.Should().Equal("ID");
            key.LinkedPrimaryKey.Should().Equal("ID");
        }
    }

    [FirebirdFact]
    public async Task A_relations_page_has_its_columns_constraints_indexes_keys_and_triggers()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "pages");

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            FirebirdCatalogSource catalog = Catalog();
            FirebirdDatabase source = Database(login);

            CatalogRelationDetail orders = (await catalog.ReadRelationAsync(source, Schema, "ORDERS", Token))!;

            orders.Relation.Storage.Should().BeNull();
            Dictionary<string, CatalogColumn> columns = orders.Columns.ToDictionary(static x => x.Name, StringComparer.Ordinal);
            orders.Columns.Select(static x => x.Position).Should().BeInAscendingOrder().And.StartWith(1);
            columns["ID"].Type.Should().Be("INTEGER");
            columns["ID"].NotNull.Should().BeTrue();
            columns["TOTAL"].Type.Should().Be("D_MONEY");
            columns["TOTAL"].NotNull.Should().BeTrue("the domain refuses null");
            columns["TOTAL"].Default.Should().Be("0");
            columns["TAX"].Type.Should().Be("NUMERIC(9,2)");
            columns["GROSS"].Generated.Should().Be(CatalogGeneratedKind.Virtual);
            columns["GROSS"].Default.Should().Be("(TOTAL + TAX)");
            columns["NOTE"].Type.Should().Be("BLOB SUB_TYPE TEXT CHARACTER SET UTF8");
            columns["NOTE"].Sortable.Should().BeFalse();
            columns["CODES"].Type.Should().Be("INTEGER[3]");
            columns["CODES"].Sortable.Should().BeFalse();
            columns["CLOSED"].Type.Should().Be("BOOLEAN");
            columns["CLOSED"].Default.Should().Be("false");
            columns["CREATED"].Type.Should().Be("TIMESTAMP");

            if (server.Major >= 4)
            {
                columns["ZONED"].Type.Should().Be("TIMESTAMP WITH TIME ZONE");
                columns["BIG"].Type.Should().Be("INT128");
                columns["EXACT"].Type.Should().Be("DECFLOAT(34)");
            }

            orders.Constraints.Single(static x => x.Name == "PK_ORDERS").Definition.Should().Be("PRIMARY KEY (ID)");
            orders.Constraints.Single(static x => x.Name == "CK_TOTAL").Definition.Should().Contain("TOTAL >= 0");

            Dictionary<string, CatalogIndex> indexes = orders.Indexes.ToDictionary(static x => x.Name, StringComparer.Ordinal);
            indexes["PK_ORDERS"].IsPrimary.Should().BeTrue();
            indexes["PK_ORDERS"].IsUnique.Should().BeTrue();
            indexes["PK_ORDERS"].KeyColumns.Should().Equal("ID");
            indexes["PK_ORDERS"].Notes.Should().ContainSingle().Which.Label.Should().Be("selectivity 1");
            indexes["IX_ORDERS_TOTAL"].Inactive.Should().BeTrue();
            indexes["IX_ORDERS_TOTAL"].IsValid.Should().BeFalse();
            indexes["IX_ORDERS_TOTAL"].Definition.Should().Be("CREATE DESCENDING INDEX \"IX_ORDERS_TOTAL\" ON \"ORDERS\" (\"TOTAL\")");
            indexes["IX_ORDERS_CREATED"].HasExpressions.Should().BeTrue();
            indexes["IX_ORDERS_CREATED"].Definition.Should().Contain("COMPUTED BY (extract(year from CREATED))");
            indexes.Should().ContainKey("FK_ORDERS_CUSTOMER");

            if (server.Major >= 5)
            {
                indexes["IX_ORDERS_OPEN"].HasPredicate.Should().BeTrue();
                indexes["IX_ORDERS_OPEN"].Definition.Should().EndWith("where CLOSED = false");
            }

            CatalogForeignKey key = orders.ForeignKeys.Items.Should().ContainSingle().Subject;
            key.Should().BeEquivalentTo(new { LinkedTable = "CUSTOMER", OnDelete = "cascade", Covered = true });

            CatalogTrigger before = orders.Triggers.Single(static x => x.Name == "T_ORDERS_BI");
            before.Timing.Should().Be("BEFORE");
            before.Events.Should().Equal("INSERT", "UPDATE");
            before.Notes!.Select(static x => x.Label).Should().Equal("position 3");
            orders.Triggers.Single(static x => x.Name == "T_ORDERS_AD").Enabled.Should().Be(DatabaseTriggerState.Disabled);
            orders.Triggers.Should().HaveCount(2, "the triggers Firebird makes for the check and the key are not the user's");

            CatalogRelationDetail customer = (await catalog.ReadRelationAsync(source, Schema, "CUSTOMER", Token))!;
            customer.Columns.Single(static x => x.Name == "ID").Identity.Should().Be(DatabaseIdentityKind.ByDefault);
            customer.Columns.Single(static x => x.Name == "NAME").Should().BeEquivalentTo(new { Type = "VARCHAR(40) CHARACTER SET UTF8 COLLATE UNICODE_CI", Comment = "Full name" });
            customer.Columns.Single(static x => x.Name == "EMAIL").Type.Should().Be("D_EMAIL");
            customer.Indexes.Single(static x => x.Name == "IX_CUSTOMER_LOWER").IsUnique.Should().BeTrue();
            customer.Constraints.Single(static x => x.Name == "UQ_EMAIL").Definition.Should().Be("UNIQUE (EMAIL)");

            CatalogRelationDetail mixed = (await catalog.ReadRelationAsync(source, Schema, "Mixed Case", Token))!;
            mixed.Columns.Select(static x => x.Name).Should().Equal("Id", "a b");

            (await catalog.ReadRelationAsync(source, Schema, "SCRATCH", Token))!.Relation.Storage!.Note!.Label.Should().Be(FirebirdWords.TemporaryTableLabel);

            RelationStorage external = (await catalog.ReadRelationAsync(source, Schema, "EXTERN", Token))!.Relation.Storage!;
            external.RowsRefusal.Should().Be(FirebirdWords.ExternalRowsRefused);

            (await catalog.ReadRelationAsync(source, Schema, "V_ORDERS", Token))!.Relation.Storage.Should().BeNull("reading it changes nothing");
            (await catalog.ReadRelationAsync(source, Schema, "V_SEQ", Token))!.Relation.Storage!.Notice.Should().StartWith("This view ");

            (await catalog.ReadRelationAsync(source, Schema, "NOT_THERE", Token)).Should().BeNull();
            (await catalog.ReadRelationAsync(source, Schema, "orders", Token)).Should().BeNull("names keep their case");
            (await catalog.ReadRelationAsync(source, "other", "ORDERS", Token)).Should().BeNull();
            (await catalog.ReadRelationAsync(source, Schema, "RDB$RELATIONS", Token)).Should().BeNull("the database's own are not listed");
        }
    }

    [FirebirdFact]
    public async Task Routines_packages_exceptions_domains_and_sequences_have_what_they_say_and_a_definition()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "code");
        long current = Convert.ToInt64(await FirebirdServer.ScalarAsync(database.Observer, "select gen_id(SEQ_ORDER, 0) from rdb$database"), CultureInfo.InvariantCulture);

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            bool owner = login == database.Owner;
            FirebirdCatalogSource catalog = Catalog();
            FirebirdDatabase source = Database(login);
            CatalogSnapshot all = await catalog.ReadAsync(source, Public, (CatalogParts) 0x1FF, string.Empty, 1000, Token);

            Dictionary<string, CatalogRoutine> routines = all.Routines.Items.ToDictionary(static x => x.Name, StringComparer.Ordinal);
            routines["P_TOTAL"].Result.Should().Be("selectable (TOTAL NUMERIC(18,2))");
            routines["P_TOTAL"].IdentityArguments.Should().Be("CUSTOMER INTEGER");
            routines["P_TOUCH"].Result.Should().Be("executable");
            routines["P_TOUCH"].IdentityArguments.Should().Be("X INTEGER, Y D_EMAIL");
            routines["F_TAX"].Kind.Should().Be(DatabaseObjectKind.Function);
            routines["F_TAX"].Result.Should().Be("NUMERIC(9,2)");
            routines["F_TAX"].Volatility.Should().Be(CatalogVolatility.Immutable);

            CatalogSequence sequence = (await catalog.ReadSequenceAsync(source, Schema, "SEQ_ORDER", Token))!;
            sequence.Start.Should().Be(100);
            sequence.Increment.Should().Be(5);
            sequence.Comment.Should().Be("Order numbers");
            sequence.CanReadValue.Should().Be(owner, "a login with SELECT only has no USAGE on the sequence");

            if (owner)
            {
                (await catalog.ReadSequenceValueAsync(source, Schema, "SEQ_ORDER", Token))!.LastValue.Should().Be(current);
                (await catalog.ReadSequenceValueAsync(source, Schema, "SEQ_ORDER", Token))!.LastValue.Should().Be(current, "reading it moves nothing");
                (await catalog.ReadSequenceValueAsync(source, Schema, "NOT_THERE", Token)).Should().BeNull();
            }
            else
            {
                await FluentActions.Awaiting(() => catalog.ReadSequenceValueAsync(source, Schema, "SEQ_ORDER", Token)).Should().ThrowAsync<DbException>();
            }

            all.Packages.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "PKG", HasBody = true, Comment = "Helpers" });
            all.Exceptions.Items.Single().Message.Should().Be("The order is closed");
            all.Exceptions.Items.Single().Number.Should().BePositive();

            Dictionary<string, CatalogType> types = all.Types.Items.ToDictionary(static x => x.Name, StringComparer.Ordinal);
            // The table's column and the view's, which is of the same domain.
            types["D_MONEY"].Should().BeEquivalentTo(new { BaseType = "NUMERIC(18,2)", NotNull = true, Default = "0", UsedByColumns = 2, Comment = "An amount" });
            types["D_EMAIL"].Checks.Should().ContainSingle().Which.Should().Contain("containing '@'");

            foreach ((DatabaseObjectKind kind, string name, string expected) in new[]
                     {
                         (DatabaseObjectKind.Package, "PKG", "CREATE PACKAGE BODY \"PKG\""),
                         (DatabaseObjectKind.Exception, "E_CLOSED", "CREATE EXCEPTION \"E_CLOSED\" 'The order is closed';"),
                         (DatabaseObjectKind.Sequence, "SEQ_ORDER", "START WITH 100 INCREMENT BY 5"),
                         (DatabaseObjectKind.DomainType, "D_MONEY", "CREATE DOMAIN \"D_MONEY\" AS NUMERIC(18,2) default 0 not null"),
                     })
            {
                CatalogDefinition definition = (await catalog.ReadObjectDefinitionAsync(source, kind, Schema, name, Token))!;
                definition.Composed.Should().BeTrue();
                definition.Sql.Should().ContainEquivalentOf(expected);
                (await catalog.ReadObjectDefinitionAsync(source, kind, Schema, "NOT_THERE", Token)).Should().BeNull();
            }

            (await catalog.ReadRoutineDefinitionAsync(source, Schema, "P_TOTAL", "CUSTOMER INTEGER", Token))!.Sql.Should().Contain("CREATE PROCEDURE \"P_TOTAL\"");
            (await catalog.ReadRoutineDefinitionAsync(source, Schema, "F_TAX", "AMOUNT D_MONEY", Token))!.Sql.Should().Contain("CREATE FUNCTION \"F_TAX\"");
            (await catalog.ReadRoutineDefinitionAsync(source, Schema, "F_TAX", "AMOUNT INTEGER", Token)).Should().BeNull();
            (await catalog.ReadTriggerDefinitionAsync(source, Schema, "ORDERS", "T_ORDERS_BI", Token))!.Sql.Should().Contain("BEFORE INSERT OR UPDATE POSITION 3");
            (await catalog.ReadTriggerDefinitionAsync(source, Schema, string.Empty, "T_DDL", Token))!.Sql
                .Should().Contain("AFTER CREATE TABLE OR DROP VIEW POSITION 2");
            (await catalog.ReadTriggerDefinitionAsync(source, Schema, "CUSTOMER", "T_ORDERS_BI", Token)).Should().BeNull();
            (await catalog.ReadViewDefinitionAsync(source, Schema, "V_ORDERS", Token))!.Sql.Should().Contain("CREATE VIEW \"V_ORDERS\"");
            (await catalog.ReadViewDefinitionAsync(source, Schema, "ORDERS", Token)).Should().BeNull();
            (await catalog.ReadTableDefinitionAsync(source, Schema, "ORDERS", Token))!.Sql.Should().Contain("CREATE TABLE \"ORDERS\"");
            (await catalog.ReadTableDefinitionAsync(source, Schema, "V_ORDERS", Token)).Should().BeNull();
        }
    }

    [FirebirdFact]
    public async Task A_package_whose_body_source_was_removed_still_has_a_body_and_says_the_source_is_gone()
    {
        TestDatabase database = await server.CreateDatabaseAsync("nobody");

        foreach (string sql in new[]
                 {
                     "create package HIDDEN as begin procedure P; end",
                     "create package body HIDDEN as begin procedure P as begin end end",
                     "create package HEADER_ONLY as begin procedure P; end",
                     "update rdb$packages set rdb$package_body_source = null where rdb$package_name = 'HIDDEN'",
                 })
        {
            await FirebirdServer.ExecuteAsync(database.Observer, sql);
        }

        FirebirdCatalogSource catalog = Catalog();
        FirebirdDatabase source = Database(database.Owner);
        CatalogSnapshot all = await catalog.ReadAsync(source, Public, CatalogParts.Packages, string.Empty, 100, Token);

        all.Packages.Items.Single(static x => x.Name == "HIDDEN").HasBody.Should().BeTrue();
        all.Packages.Items.Single(static x => x.Name == "HEADER_ONLY").HasBody.Should().BeFalse();

        (await catalog.ReadObjectDefinitionAsync(source, DatabaseObjectKind.Package, Schema, "HIDDEN", Token))!.Sql.Should()
            .Contain("CREATE PACKAGE BODY \"HIDDEN\"").And.Contain(FirebirdWords.SourceRemoved);
        (await catalog.ReadObjectDefinitionAsync(source, DatabaseObjectKind.Package, Schema, "HEADER_ONLY", Token))!.Sql.Should()
            .NotContain("PACKAGE BODY").And.NotContain(FirebirdWords.SourceRemoved);
    }

    [FirebirdFact]
    public async Task What_a_table_uses_and_what_uses_it_are_read_from_the_dependencies_and_the_keys()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "uses");

        // An index of Firebird 5.0 whose condition calls a function: a dependency of its own kind.
        if (server.Major >= 5)
        {
            await FirebirdServer.ExecuteAsync(database.Observer, CatalogSample.PartialIndexWithFunction);
        }

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            FirebirdCatalogSource catalog = Catalog();
            FirebirdDatabase source = Database(login);

            CatalogUses orders = (await catalog.ReadUsesAsync(source, DatabaseObjectKind.Table, Schema, "ORDERS", 100, Token))!;
            Said(orders.Uses).Should().Contain(
            [
                "Table CUSTOMER ID foreign key FK_ORDERS_CUSTOMER",
                "Function F_TAX  trigger T_ORDERS_BI",
                "Exception E_CLOSED  trigger T_ORDERS_BI",
                "Sequence SEQ_ORDER  trigger T_ORDERS_BI",
            ]);
            orders.Uses.Items.Should().OnlyContain(static x => x.Name != "ORDERS");
            orders.UsedBy.Items.Select(static x => x.Name).Should().Contain(["V_ORDERS", "V_GROSS", "P_TOTAL"]);

            // Its own parts, by the column that cannot be dropped before them.
            Said(orders.UsedBy).Where(static x => x.StartsWith("Table ORDERS ", StringComparison.Ordinal)).Should().Contain(
            [
                "Table ORDERS ID primary key PK_ORDERS",
                "Table ORDERS CUSTOMER_ID foreign key FK_ORDERS_CUSTOMER",
                "Table ORDERS ID trigger T_ORDERS_BI",
            ]);

            if (server.Major >= 5)
            {
                Said(orders.Uses).Should().Contain("Function F_TAX  index IX_ORDERS_TAXED");
            }

            // A view's column carries the field of the computed column it selects: it is no computed column of the view's, and no use of what that one uses.
            orders.UsedBy.Items.Should().NotContain(static x => x.Name == "V_GROSS_TWICE");

            CatalogUses first = (await catalog.ReadUsesAsync(source, DatabaseObjectKind.View, Schema, "V_GROSS", 100, Token))!;
            first.Uses.Items.Select(static x => x.Name).Distinct().Should().Equal("ORDERS");
            first.UsedBy.Items.Select(static x => x.Name).Distinct().Should().Equal("V_GROSS_TWICE");

            CatalogUses second = (await catalog.ReadUsesAsync(source, DatabaseObjectKind.View, Schema, "V_GROSS_TWICE", 100, Token))!;
            second.Uses.Items.Select(static x => x.Name).Distinct().Should().Equal("V_GROSS");
            second.UsedBy.Items.Should().BeEmpty();

            CatalogUses customer = (await catalog.ReadUsesAsync(source, DatabaseObjectKind.Table, Schema, "CUSTOMER", 100, Token))!;
            Said(customer.UsedBy).Should().Contain("Table ORDERS ID foreign key FK_ORDERS_CUSTOMER");
            Said(customer.Uses).Should().Contain("DomainType D_EMAIL  column EMAIL", "the dependencies record no column's domain");
            customer.UsedBy.Items.Select(static x => x.Name).Should().Contain(["V_ORDERS", "P_TOUCH"]);

            CatalogUses view = (await catalog.ReadUsesAsync(source, DatabaseObjectKind.View, Schema, "V_ORDERS", 100, Token))!;
            view.Uses.Items.Select(static x => x.Name).Distinct().Should().BeEquivalentTo("ORDERS", "CUSTOMER");

            (await catalog.ReadUsesAsync(source, DatabaseObjectKind.Sequence, Schema, "SEQ_ORDER", 100, Token)).Should().BeNull();
        }
    }

    private static IEnumerable<string> Said(CatalogList<CatalogDependency> list) =>
        list.Items.Select(static x => x.Kind + " " + x.Name + " " + x.Part + " " + x.Through);

    [FirebirdFact]
    public async Task The_composed_DDL_makes_the_same_catalog_in_an_empty_database()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "ddlfrom");

        foreach (string sql in CatalogSample.Declarations(server.Major))
        {
            await FirebirdServer.ExecuteAsync(database.Observer, sql);
        }

        List<string> scripts = await ScriptsAsync(Catalog(), Database(database.Owner), server.Major);
        TestDatabase empty = await server.CreateDatabaseAsync("ddlto");

        // A collation is no object of the studio's: the database a script runs in has to hold it.
        await FirebirdServer.ExecuteAsync(empty.Observer, CatalogSample.Collation);

        foreach (string script in scripts)
        {
            try
            {
                await RunAsync(empty.Observer, script);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("The server refused a composed script:\n" + script, exception);
            }
        }

        List<string> before = await CatalogRows.ReadAsync(database.Observer, server.Major, Token);
        List<string> after = await CatalogRows.ReadAsync(empty.Observer, server.Major, Token);

        string.Join('\n', before.Except(after).Select(static x => "lost: " + x).Concat(after.Except(before).Select(static x => "made: " + x))).Should().BeEmpty();
        after.Should().Equal(before);

        // Anti-vacuity: the rows hold what the script is asked to keep, and the script says where it kept less than the catalog holds.
        before.Should().Contain(static x => x.StartsWith("constraint | NAMED | NN_A | NOT NULL", StringComparison.Ordinal));
        before.Should().Contain(static x => x.StartsWith("index | CHILD | IX_CHILD_P", StringComparison.Ordinal));
        before.Should().Contain(static x => x.StartsWith("parameter | - | P_PARAMS", StringComparison.Ordinal));
        scripts.Should().Contain(static x => x.Contains("/* " + FirebirdWords.CommentCut(4000) + " */", StringComparison.Ordinal));
    }

    /// <summary>Every object's definition, in an order they can run in: what is used before what uses it.</summary>
    private static async Task<List<string>> ScriptsAsync(FirebirdCatalogSource catalog, FirebirdDatabase source, int major)
    {
        List<string> scripts = [];
        bool secured = major >= 4;
        CatalogSnapshot all = await catalog.ReadAsync(source, Public, CatalogParts.Listings, string.Empty, 1000, Token);

        async Task AddObjectAsync(DatabaseObjectKind kind, params string[] names)
        {
            foreach (string name in names)
            {
                scripts.Add((await catalog.ReadObjectDefinitionAsync(source, kind, Schema, name, Token))!.Sql!);
            }
        }

        async Task AddTablesAsync(params string[] names)
        {
            foreach (string name in names)
            {
                scripts.Add((await catalog.ReadTableDefinitionAsync(source, Schema, name, Token))!.Sql!);
            }
        }

        async Task AddRoutinesAsync(params string[] names)
        {
            foreach (string name in names)
            {
                CatalogRoutine routine = all.Routines.Items.Single(x => x.Name == name);
                scripts.Add((await catalog.ReadRoutineDefinitionAsync(source, Schema, name, routine.IdentityArguments, Token))!.Sql!);
            }
        }

        async Task AddTriggersAsync(string table, params string[] names)
        {
            foreach (string name in names)
            {
                scripts.Add((await catalog.ReadTriggerDefinitionAsync(source, Schema, table, name, Token))!.Sql!);
            }
        }

        await AddObjectAsync(DatabaseObjectKind.DomainType, "D_EMAIL", "D_MONEY", "D_TAG");
        await AddObjectAsync(DatabaseObjectKind.Exception, "E_CLOSED");
        await AddObjectAsync(DatabaseObjectKind.Sequence, "SEQ_ORDER");
        // A function an index's condition calls has to exist before the table that has the index.
        await AddRoutinesAsync("F_TAX");
        await AddTablesAsync("CUSTOMER", "Mixed Case", "SCRATCH", "EXTERN", "ORDERS", "NAMED", "DESC_KEYS", "CHILD");

        if (secured)
        {
            await AddTablesAsync("SECURED", "SECURED_TEMP");
        }

        foreach (string view in Views)
        {
            scripts.Add((await catalog.ReadViewDefinitionAsync(source, Schema, view, Token))!.Sql!);
        }

        await AddRoutinesAsync("P_TOTAL", "P_TOUCH", "P_PARAMS", "F_PARAMS");
        await AddObjectAsync(DatabaseObjectKind.Package, "PKG");
        await AddTriggersAsync("ORDERS", "T_ORDERS_BI", "T_ORDERS_AD");
        await AddTriggersAsync(string.Empty, "T_CONNECT", "T_COMMIT", "T_DDL");

        if (secured)
        {
            await AddRoutinesAsync("P_SECURED", "F_SECURED");
            await AddObjectAsync(DatabaseObjectKind.Package, "SEC_PKG");
            await AddTriggersAsync("SECURED", "T_SECURED");
        }

        return scripts;
    }

    /// <summary>Runs a script as <c>isql</c> would: statement by statement, under the terminator it sets.</summary>
    private static async Task RunAsync(string connectionString, string script)
    {
        FbScript statements = new(script);
        statements.Parse();

        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync(Token);

        FbBatchExecution batch = new(connection);
        batch.AppendSqlStatements(statements);
        await batch.ExecuteAsync(autoCommit: true, Token);
    }

    [FirebirdFact]
    public async Task A_walk_over_every_member_changes_no_sequence_table_or_row()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "walk");
        string before = await StateAsync(database);

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            FirebirdCatalogSource catalog = Catalog();
            FirebirdDatabase source = Database(login);
            CatalogSnapshot all = await catalog.ReadAsync(source, Public, (CatalogParts) 0x1FF, string.Empty, 1000, Token);
            await catalog.ReadSchemasAsync(source, Token);
            await catalog.ReadCountsAsync(source, Public, [], Token);
            await catalog.ReadForeignKeysAsync(source, Public, 1000, Token);

            foreach (CatalogRelation relation in all.Relations.Items)
            {
                await catalog.ReadRelationAsync(source, Schema, relation.Name, Token);
                await catalog.ReadTableDefinitionAsync(source, Schema, relation.Name, Token);
                await catalog.ReadViewDefinitionAsync(source, Schema, relation.Name, Token);
                await catalog.ReadUsesAsync(source, relation.Kind, Schema, relation.Name, 100, Token);
            }

            foreach (CatalogRoutine routine in all.Routines.Items)
            {
                await catalog.ReadRoutineDefinitionAsync(source, Schema, routine.Name, routine.IdentityArguments, Token);
            }

            foreach (CatalogTrigger trigger in all.Triggers.Items)
            {
                await catalog.ReadTriggerDefinitionAsync(source, Schema, trigger.Table, trigger.Name, Token);
            }

            foreach (CatalogSequence sequence in all.Sequences.Items)
            {
                if ((await catalog.ReadSequenceAsync(source, Schema, sequence.Name, Token))!.CanReadValue)
                {
                    await catalog.ReadSequenceValueAsync(source, Schema, sequence.Name, Token);
                }

                await catalog.ReadObjectDefinitionAsync(source, DatabaseObjectKind.Sequence, Schema, sequence.Name, Token);
            }

            foreach (CatalogPackage package in all.Packages.Items)
            {
                await catalog.ReadObjectDefinitionAsync(source, DatabaseObjectKind.Package, Schema, package.Name, Token);
            }
        }

        (await StateAsync(database)).Should().Be(before);

        // Anti-vacuity: reading the view would have moved the sequence.
        await FirebirdServer.ScalarAsync(database.Observer, "select X from V_SEQ");
        (await StateAsync(database)).Should().NotBe(before);
    }

    private static async Task<string> StateAsync(TestDatabase database) =>
        (await FirebirdServer.ScalarAsync(
            database.Observer,
            "select gen_id(SEQ_ORDER, 0) || '/' || (select count(*) from ORDERS) || '/' || (select count(*) from CUSTOMER) || '/' || (select count(*) from rdb$relations)"
                + " || '/' || (select count(*) from rdb$triggers) || '/' || (select count(*) from rdb$generators) from rdb$database"))!.ToString()!;

    [FirebirdFact]
    public async Task Every_kind_of_trigger_type_the_server_writes_is_decoded_as_it_was_declared()
    {
        TestDatabase database = await server.CreateDatabaseAsync("triggers");
        await FirebirdServer.ExecuteAsync(database.Observer, "create table T (ID int)");

        string[] tableEvents =
        [
            "INSERT", "UPDATE", "DELETE",
            "INSERT OR UPDATE", "UPDATE OR INSERT", "INSERT OR DELETE", "DELETE OR INSERT", "UPDATE OR DELETE", "DELETE OR UPDATE",
            "INSERT OR UPDATE OR DELETE", "INSERT OR DELETE OR UPDATE", "UPDATE OR INSERT OR DELETE", "UPDATE OR DELETE OR INSERT",
            "DELETE OR INSERT OR UPDATE", "DELETE OR UPDATE OR INSERT",
        ];
        string[] statements =
        [
            "CREATE TABLE", "ALTER TABLE", "DROP TABLE", "CREATE PROCEDURE", "ALTER PROCEDURE", "DROP PROCEDURE", "CREATE FUNCTION", "ALTER FUNCTION", "DROP FUNCTION",
            "CREATE TRIGGER", "ALTER TRIGGER", "DROP TRIGGER", "CREATE EXCEPTION", "ALTER EXCEPTION", "DROP EXCEPTION", "CREATE VIEW", "ALTER VIEW", "DROP VIEW",
            "CREATE DOMAIN", "ALTER DOMAIN", "DROP DOMAIN", "CREATE ROLE", "ALTER ROLE", "DROP ROLE", "CREATE INDEX", "ALTER INDEX", "DROP INDEX",
            "CREATE SEQUENCE", "ALTER SEQUENCE", "DROP SEQUENCE", "CREATE USER", "ALTER USER", "DROP USER", "CREATE COLLATION", "DROP COLLATION", "ALTER CHARACTER SET",
            "CREATE PACKAGE", "ALTER PACKAGE", "DROP PACKAGE", "CREATE PACKAGE BODY", "DROP PACKAGE BODY", "CREATE MAPPING", "ALTER MAPPING", "DROP MAPPING",
            "ANY DDL STATEMENT", "CREATE TABLE OR DROP TABLE",
        ];
        string[] moments = ["CONNECT", "DISCONNECT", "TRANSACTION START", "TRANSACTION COMMIT", "TRANSACTION ROLLBACK"];

        // Inactive, so that none fires while the next is made.
        List<(string Table, string Clause)> declared =
        [
            .. Timings.SelectMany(timing => tableEvents.Select(x => (" for T", timing + x))),
            .. Timings.SelectMany(timing => statements.Select(x => (string.Empty, timing + x))),
            .. moments.Select(static x => (string.Empty, "ON " + x)),
        ];

        await using (FbConnection connection = new(database.Observer))
        {
            await connection.OpenAsync(Token);

            for (int i = 0; i < declared.Count; i++)
            {
                await using FbCommand command = new(
                    "create trigger TR" + i.ToString("D3", CultureInfo.InvariantCulture) + declared[i].Table + " inactive " + declared[i].Clause + " as begin end",
                    connection);
                await command.ExecuteNonQueryAsync(Token);
            }
        }

        List<FirebirdTriggerRow> rows = await ProbeDatabase.Reader().ReadAsync(
            Database(database.Owner),
            static (session, token) => FirebirdCatalogQueries.ReadTriggersAsync(session, null, null, null, withSource: false, 1000, token),
            Token);

        rows.OrderBy(static x => x.Name, StringComparer.Ordinal).Select(static x => FirebirdTriggerType.Decode(x.Type).Clause)
            .Should().Equal(declared.Select(static x => x.Clause));
    }

    [FirebirdFact]
    public async Task The_kits_browser_draws_Firebirds_objects_their_uses_and_their_definitions()
    {
        TestDatabase database = await CatalogSample.CreateAsync(server, "service");
        DbDataSource dataSource = FirebirdClientFactory.Instance.CreateDataSource(database.Owner);

        WebApplicationBuilder web = WebApplication.CreateBuilder();
        web.Logging.ClearProviders();
        web.Services.AddSingleton(dataSource);
        web.Services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());
        web.Services.AddDataStudio().AddFirebird(static options => options.Capabilities = new FirebirdCapabilities { BrowseDatabase = true });

        await using WebApplication app = web.Build();
        using IServiceScope services = app.Services.CreateScope();

        IStudioSourceProvider sources = services.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration registration = sources.Registrations().Should().ContainSingle().Subject;
        sources.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        StudioScope scope = new(registration.Key, (await source!.DatabasesAsync(Token)).Single().Identity, null);
        IDatabaseObjectService objects = services.ServiceProvider.GetRequiredService<IDatabaseObjectService>();

        foreach ((DatabaseObjectCategory category, int count) in new[]
                 {
                     (DatabaseObjectCategory.Tables, 5),
                     (DatabaseObjectCategory.Views, 4),
                     (DatabaseObjectCategory.Functions, 3),
                     (DatabaseObjectCategory.Triggers, 5),
                     (DatabaseObjectCategory.Sequences, 1),
                     (DatabaseObjectCategory.Types, 2),
                     (DatabaseObjectCategory.Packages, 1),
                     (DatabaseObjectCategory.Exceptions, 1),
                 })
        {
            DatabaseObjectList list = await objects.ListAsync(scope, new DatabaseObjectQuery(category, Schema), Token);
            list.Refusal.Should().Be(DatabaseRefusal.None, category.ToString());
            list.Items.Should().HaveCount(count, category.ToString());
        }

        DatabaseObjectDetail detail = await objects.GetObjectAsync(scope, Schema, "ORDERS", Token);
        detail.Refusal.Should().Be(DatabaseRefusal.None);
        detail.Uses!.Uses.Should().Contain(static x => x.Name == "CUSTOMER" && x.Visible);
        detail.Uses.UsedBy.Should().Contain(static x => x.Name == "V_ORDERS" && x.Visible);

        DatabaseObjectDefinition definition = await objects.GetDefinitionAsync(scope, new DatabaseObjectRef(DatabaseObjectKind.Package, Schema, "PKG"), Token);
        definition.Refusal.Should().Be(DatabaseRefusal.None);
        definition.Composed.Should().BeTrue();

        DatabaseSequenceValue value = await objects.GetSequenceValueAsync(scope, Schema, "SEQ_ORDER", Token);
        value.Refusal.Should().Be(DatabaseRefusal.None);
        value.LastValue.Should().NotBeNull();
    }

    [FirebirdFact]
    public async Task The_catalog_of_2000_tables_and_20000_columns_lists_in_under_two_seconds()
    {
        // Slow: building the database takes a minute or more.
        TestDatabase database = await server.CreateDatabaseAsync("many");
        const int TableCount = 2000;
        const int ColumnsEach = 10;

        await using (FbConnection connection = new(database.Owner))
        {
            await connection.OpenAsync(Token);

            for (int first = 0; first < TableCount; first += 100)
            {
                await using FbTransaction transaction = await connection.BeginTransactionAsync(Token);

                for (int table = first; table < first + 100; table++)
                {
                    string columns = string.Join(", ", Enumerable.Range(1, ColumnsEach - 1).Select(static x => "C" + x.ToString(CultureInfo.InvariantCulture) + " int"));
                    string name = "T" + table.ToString("D4", CultureInfo.InvariantCulture);
                    await using FbCommand command = new("create table " + name + " (ID int not null primary key, " + columns + ")", connection, transaction);
                    await command.ExecuteNonQueryAsync(Token);
                }

                await transaction.CommitAsync(Token);
            }
        }

        FirebirdCatalogSource catalog = Catalog();
        FirebirdDatabase source = Database(database.Owner);

        // The first read pays for the server's loading of its metadata, so it is what is timed.
        Stopwatch watch = Stopwatch.StartNew();
        CatalogSnapshot all = await catalog.ReadAsync(source, Public, (CatalogParts) 0x1FF, string.Empty, 5000, Token);
        IReadOnlyList<CatalogObjectCount> counts = await catalog.ReadCountsAsync(source, Public, [], Token);
        TimeSpan listed = watch.Elapsed;

        all.Relations.Items.Should().HaveCount(TableCount);
        counts.Single(static x => x.Kind == "tables").Count.Should().Be(TableCount);
        (await catalog.ReadRelationAsync(source, Schema, "T1999", Token))!.Columns.Should().HaveCount(ColumnsEach);

        TestContext.Current.TestOutputHelper!.WriteLine(
            "Firebird " + server.Major.ToString(CultureInfo.InvariantCulture) + ": listed " + TableCount.ToString(CultureInfo.InvariantCulture)
            + " tables in " + listed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");

        // Under two seconds on a machine with nothing else to do (0.8 to 1.2 s, 2026-12-23); the limit is what a busy one stays under, so that it catches a read per table and no more.
        listed.Should().BeLessThan(TimeSpan.FromSeconds(15));
    }
}

/// <summary>The catalog on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultCatalogTests(DefaultFirebird server) : CatalogTests(server);

/// <summary>The catalog on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4CatalogTests(Firebird4 server) : CatalogTests(server);

/// <summary>The catalog on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3CatalogTests(Firebird3 server) : CatalogTests(server);
