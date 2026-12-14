using Bunit;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// Packet 960-H, decision 5: the documents browser, whose scope the host's policy could not answer for, says the standard words and none of the
/// handler's. The refusal is produced by the real authorization and resolver over a handler that throws, and handed to the page as its read's failure -
/// before this packet the handler's own exception reached <c>loadError = exception.Message</c>.
/// </summary>
public class DocumentsPolicyFailureTests
{
    private const string Secret = "SENTINEL-documents-handler-secret-c41e";

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_says_the_standard_words_and_none_of_the_handlers()
    {
        TestAuthenticationStateProvider users = new();
        users.SignIn("tester");
        TestStoreAuthorizationService policies = new();
        policies.Allow(static _ => throw new InvalidOperationException(Secret));
        StudioAuthorization authorization = MartenSpine.Authorization(
            Options.Create(new MartenOptions { StoreAuthorizationPolicy = "store-policy" }), policies, users);
        StudioSourceResolver resolver = new FakeStudioSourceProvider().WithSource("default", "db-a").Resolver(authorization);

        Func<Task> resolve = async () => await resolver.ResolveAsync(new StudioScope("default", "db-a", null), cancellationToken: Token);
        StudioNotAuthorizedException refusal = (await resolve.Should().ThrowAsync<StudioNotAuthorizedException>()).Which;

        using var context = new DocumentsComponentContext();
        context.Data.ListFailure = refusal;
        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer")]);
        context.Navigate("studio/marten/documents/customer");

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(parameters => parameters.Add(x => x.Alias, "customer"));

        page.WaitForAssertion(() => page.Markup.Should().Contain("not authorized"));
        page.Markup.Should().NotContain(Secret).And.NotContain("InvalidOperationException");
    }
}
