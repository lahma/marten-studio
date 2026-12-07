using Fisher;

using Microsoft.Data.Sqlite;

using DataStudio.Fisher.Tests.Support;
using DataStudio.Sample.Fisher.Domain;
using DataStudio.Sample.Fisher.Domain.Documents;

namespace DataStudio.Fisher.Tests.Sample;

/// <summary>
/// The sample's stores, once Fisher has built them, match their own configuration, so the Schema page's check of a fresh sample finds nothing to
/// change. Fisher (2.0.0-rc.6) names a duplicated field's own index and a declared index on the same member alike: with both on the customer's email
/// the unique index was never created, and every later schema check of the primary store failed on the duplicate name (UI-710).
/// </summary>
public class FisherSampleSchemaTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_sample_store_once_built_matches_its_own_configuration_and_a_customers_email_is_unique()
    {
        using TempFiles files = new();
        string folder = files.Path;

        try
        {
            await using (DocumentStore primary = DocumentStore.For(options => SampleStore.Configure(options, folder, createSchema: true)))
            {
                await primary.ApplyAllConfiguredChangesToDatabaseAsync(Token);
                await primary.AssertDatabaseMatchesConfigurationAsync(Token);

                await using IDocumentSession session = primary.LightweightSession();
                session.Store(new Customer { Id = Guid.NewGuid(), Name = "One", Email = "same@example.test" });
                session.Store(new Customer { Id = Guid.NewGuid(), Name = "Two", Email = "same@example.test" });

                await FluentActions.Awaiting(() => session.SaveChangesAsync(Token))
                    .Should().ThrowAsync<Exception>("the email's unique index exists, so a second customer with the same email is refused");
            }

            await using (DocumentStore audit = DocumentStore.For(options => SampleStore.ConfigureAudit(options, folder, createSchema: true)))
            {
                await audit.ApplyAllConfiguredChangesToDatabaseAsync(Token);
                await audit.AssertDatabaseMatchesConfigurationAsync(Token);
            }
        }
        finally
        {
            // Release the pools of the sample's files, one connection string each, never every pool of the process (FisherTestsClearNoSharedPoolTests).
            using (SqliteConnection pooled = new(SampleStore.PrimaryConnection(folder)))
            {
                SqliteConnection.ClearPool(pooled);
            }

            foreach (string tenant in SampleStore.AuditTenantIds)
            {
                using SqliteConnection pooled = new("Data Source=" + Path.Combine(folder, SampleStore.AuditFolder, tenant + ".db"));
                SqliteConnection.ClearPool(pooled);
            }
        }
    }
}
