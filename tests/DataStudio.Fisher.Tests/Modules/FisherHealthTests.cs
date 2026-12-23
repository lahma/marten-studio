using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Fisher;

using DataStudio.Database.Services.Health;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>A Fisher host has the SQLite module's health: its checks, its page at the SQLite pages' segment, and a sweep over the files of its stores.</summary>
public class FisherHealthTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_Fisher_module_has_the_SQLite_modules_health_and_serves_its_page()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddFisher();

        await using WebApplication app = builder.Build();
        app.MapDataStudio("/studio").AllowAnonymous();

        app.Services.GetService<IHealthEngine>().Should().NotBeNull();

        await app.StartAsync(Token);
        using HttpClient client = app.GetTestClient();

        using (HttpResponseMessage response = await client.GetAsync("/studio/sqlite/health", Token))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        foreach (string address in new[] { "/studio/fisher/health", "/studio/health" })
        {
            using HttpResponseMessage response = await client.GetAsync(address, Token);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, address + " is no page of a Fisher host");
        }

        await app.StopAsync(Token);
    }

    [Fact]
    public async Task A_sweep_of_a_file_Fisher_made_runs_every_check_and_leaves_the_file_as_it_was()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        byte[] before = await BytesAsync(file.FilePath);

        using FisherComponentContext context = new(o => ClassifiedFisherFile.Configure(o, file.FilePath, null, withGhost: false));
        await context.ReadyAsync();

        HealthReport report = await context.Services.GetRequiredService<IHealthService>()
            .GetReportAsync(context.State.ActiveScope!, HealthReportRequest.Regular, Token);

        report.Checks.Select(static x => x.Code).Should().Equal("L01", "L02", "L03", "L04", "L05", "L06", "L07");
        report.Checks.Should().OnlyContain(static x => x.Outcome == HealthCheckOutcome.Checked, "{0}", string.Join("; ", report.Checks.Select(static x => x.Code + " " + x.Outcome + " " + x.Problem)));

        report.Findings.Select(static x => x.Code).Should().NotContain(["L01", "L02"], "the tables and indexes Fisher makes are nothing to tell its application to change");

        (await BytesAsync(file.FilePath)).Should().Equal(before);
    }

    [Fact]
    public async Task An_index_of_a_table_Fisher_owns_is_reported_with_no_statement_to_run()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        string path = Path.Combine(file.Folder, "indexed.db");

        static void Configure(StoreOptions options, string path)
        {
            options.Connection(UnpooledSqlite.For(path));
            options.Schema.For<Customer>().Duplicate(x => x.Name).Duplicate(x => x.City).Index([x => x.Name, x => x.City]);
        }

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, path)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync(Token);
        }

        using FisherComponentContext context = new(o => Configure(o, path));
        await context.ReadyAsync();

        HealthReport report = await context.Services.GetRequiredService<IHealthService>()
            .GetReportAsync(context.State.ActiveScope!, HealthReportRequest.Regular, Token);

        HealthFinding finding = report.Findings.Where(static x => x.Code == "L02").Should()
            .ContainSingle("the duplicated field's index is a leading part of the composite one").Which.Finding;

        finding.Remedy.Should().BeNull("Fisher makes the index again when it applies its schema");
        finding.WhyItMatters.Should().Contain("store's options");
        finding.Evidence.Should().ContainSingle(static x => x.Label == "Owned by").Which.Value.Should().Contain("document type \"customer\"");
    }

    /// <summary>The file's bytes, read while a connection may still hold it open for writing, which <see cref="File.ReadAllBytesAsync(string, CancellationToken)" /> refuses on Windows.</summary>
    private static async Task<byte[]> BytesAsync(string path)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream bytes = new();
        await stream.CopyToAsync(bytes, Token);

        return bytes.ToArray();
    }

    [Fact]
    public async Task A_sweep_of_a_store_whose_file_is_not_there_provisions_nothing()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        string missing = Path.Combine(file.Folder, "never.db");

        using FisherComponentContext context = new(o => ClassifiedFisherFile.Configure(o, missing, null, withGhost: false));
        await context.ReadyAsync();

        HealthReport report = await context.Services.GetRequiredService<IHealthService>()
            .GetReportAsync(context.State.ActiveScope!, HealthReportRequest.Regular, Token);

        report.Findings.Should().BeEmpty();
        File.Exists(missing).Should().BeFalse("a sweep provisions nothing (D54)");
    }
}
