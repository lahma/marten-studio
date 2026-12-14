using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services;
using DataStudio.Postgres.Tests.Sources;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// Packet 960-H, decision 5: a data page whose scope the policy could not answer for shows what a refused scope shows - the standard words - and none
/// of the handler's. The refusal is produced by the real authorization and resolver over a handler that throws, and handed to the database browser
/// page as its read's failure.
/// </summary>
public class DataPagePolicyFailureTests
{
    [Fact]
    public async Task The_database_browser_says_the_standard_words_and_none_of_the_handlers()
    {
        (StudioNotAuthorizedException refusal, string secret) = await StudioSourceResolverPolicyFailureTests.RefusalAsync();

        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.DatabaseObjects.Failure = refusal;
        context.Navigate("studio/postgres/database");

        var page = context.Render<DatabaseObjects>();

        page.WaitForAssertion(() => page.Find(".ms-error-alert").TextContent.Should().Contain("not authorized"));
        page.Markup.Should().NotContain(secret).And.NotContain("InvalidOperationException");
    }
}
