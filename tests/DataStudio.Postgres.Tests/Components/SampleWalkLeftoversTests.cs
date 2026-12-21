using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Components.Pages;
using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Services;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// P207's decisions, seen from the Postgres module: what the SQLite sample's browser walk fixed for SQLite is drawn for Postgres as it always was - the notice that names
/// <c>BrowsableSchemas</c>, the filter's psql help and its Quartz example, the owner, comment and index-statistics columns, and the copy button's key - except where a
/// decision says otherwise: the Activity page's scope, which Postgres has no tenant for either, says the source and the database and no "all".
/// </summary>
public class SampleWalkLeftoversTests
{
    private static DatabaseAccessState Access(DatabaseRefusal refusal) =>
        new(true, false, refusal == DatabaseRefusal.CapabilityOff ? null : false, true, [], [], 0, refusal, "The reason, in the gate's words.");

    [Fact]
    public async Task The_notice_names_the_option_that_names_schemas_as_it_always_did()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        IRenderedComponent<DatabaseAccessNotice> policy = context.Render<DatabaseAccessNotice>(parameters => parameters.Add(static x => x.Model, Access(DatabaseRefusal.WritePolicy)));
        policy.Find(".ms-db-access").TextContent.Should().Contain("The structure of the schemas PostgresOptions.BrowsableSchemas names is");

        IRenderedComponent<DatabaseAccessNotice> off = context.Render<DatabaseAccessNotice>(parameters => parameters.Add(static x => x.Model, Access(DatabaseRefusal.CapabilityOff)));
        off.Find(".ms-db-access").TextContent.Should().Contain("What is shown is the structure of the schemas PostgresOptions.BrowsableSchemas");
    }

    [Fact]
    public async Task The_row_filters_help_is_psqls_and_its_example_is_a_Quartz_one()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        IRenderedComponent<RowToolbar> toolbar = context.Render<RowToolbar>(parameters => parameters.Add(static x => x.Label, "public.qrtz_triggers"));

        string help = toolbar.Find(".ms-row-syntax-popover").TextContent;
        help.Should().Contain("a comparison in the column's own type: an enum label, a date, 007 in a text column all mean what they would in psql");
        help.Should().Contain("state = WAITING next_fire_time > 0");
    }

    [Fact]
    public async Task The_tables_grid_keeps_its_owner_and_comment_columns()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Navigate("studio/postgres/database");
        context.DatabaseObjects.Overview = FakeDatabaseObjects.Overview();
        context.DatabaseObjects.List = FakeDatabaseObjects.List(new DatabaseObjectQuery(DatabaseObjectCategory.Tables));

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty());

        page.FindAll(".ms-db-relations thead th").Select(static x => x.TextContent.Trim()).Should().Contain(["Owner", "Comment"]);
        page.FindAll(".ms-db-cell-owner").Should().NotBeEmpty();
    }

    [Fact]
    public async Task The_activity_pages_scope_of_a_source_with_no_tenants_names_the_source_and_the_database_and_no_all()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.AuthenticationState.SignIn("ops");
        using IServiceScope scope = context.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<StudioActionLog>().Record("OpenRow", "public.orders", StudioActionOutcome.Succeeded, "done");

        IRenderedComponent<Activity> page = context.Render<Activity>();

        page.Find("td.ms-activity-scope").QuerySelectorAll(".ms-activity-scope-separator").Should().HaveCount(1);
        page.Find("td.ms-activity-scope").GetAttribute("title").Should().NotContain("tenant");
        page.Find("td.ms-activity-scope").TextContent.Should().NotContain("all");
    }

    [Fact]
    public void The_Postgres_words_keep_the_facts_the_SQLite_words_turn_off()
    {
        PostgresText.Instance.HasObjectOwners.Should().BeTrue();
        PostgresText.Instance.HasObjectComments.Should().BeTrue();
        PostgresText.Instance.HasIndexStatistics.Should().BeTrue();
        PostgresText.Instance.FindLabel.Should().Be("Find by id");
        PostgresText.Instance.OnlySchemaName.Should().BeEmpty();
        PostgresText.Instance.HasTenants.Should().BeFalse("a Postgres data source has no tenants, so its scope says none");
    }
}
