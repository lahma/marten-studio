using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>
/// A plain SQLite host has no store, so the browser says what it always said: no owner column, no owner badge, no owner filter, and no sentence names a store. A module that brings a store over
/// these pages (the Fisher module) answers <see cref="SqliteStoreFacts" /> and the same pages draw its owners (its own tests); this is the same render with none.
/// </summary>
public sealed class PlainHostOwnerWordsTests : IDisposable
{
    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    [Fact]
    public async Task The_browser_of_a_host_with_no_store_draws_no_owner_and_names_no_store()
    {
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync();

        DatabaseText text = context.Services.GetRequiredService<IDatabaseSettings>().Text;

        text.HasObjectOwners.Should().BeFalse();
        text.ConfigurationDeclaresTables.Should().BeFalse();
        text.StoreName.Should().Be("the store library");

        context.Navigate("studio/sqlite/database");
        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        page.FindAll(".ms-db-relations thead th").Select(static x => x.TextContent.Trim()).Should().NotContain("Owner");
        page.FindAll(".ms-db-owner").Should().BeEmpty();
        page.Markup.Should().NotContain("Fisher").And.NotContain("-managed").And.NotContain("store library");
    }

    [Fact]
    public void Words_made_without_a_store_are_the_instances_own_and_a_store_changes_only_what_names_it()
    {
        SqliteText plain = SqliteText.Create(SqliteText.OptionsName, SqliteText.ScopePolicyOptionName);

        plain.StoreName.Should().Be(SqliteText.Instance.StoreName);
        plain.StoreInternalTitle.Should().Be(SqliteText.Instance.StoreInternalTitle);
        plain.BrowseCapabilityDenial.Should().Be(SqliteText.Instance.BrowseCapabilityDenial);
        plain.DefinitionCapabilityDenial.Should().Be(SqliteText.Instance.DefinitionCapabilityDenial);

        SqliteText store = SqliteText.Create(SqliteText.OptionsName, SqliteText.ScopePolicyOptionName, new SqliteStoreFacts("Acme", HasObjectOwners: true, ConfigurationDeclaresTables: true));

        store.StoreName.Should().Be("Acme");
        store.HasObjectOwners.Should().BeTrue();
        store.ConfigurationDeclaresTables.Should().BeTrue();
        store.StoreInfrastructureRowsDenial.Should().Contain("Acme").And.NotContain("store library");
        store.OwnSchemaFlag.Should().Be(plain.OwnSchemaFlag, "what is not said about a store is a SQLite host's whoever brings the pages");
        store.RunSqlUnavailable.Should().Be(plain.RunSqlUnavailable);
        store.ConsoleNote.Should().Be(plain.ConsoleNote);
    }
}
