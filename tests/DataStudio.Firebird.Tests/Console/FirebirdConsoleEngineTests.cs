using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DataStudio.Firebird.Tests.Console;

/// <summary>What the engine says without a server: its advisory check, its buttons and its examples.</summary>
public class FirebirdConsoleEngineTests
{
    // Through the interface, whose defaults are part of what the engine answers.
    private static readonly IDatabaseConsoleEngine Engine = new FirebirdConsoleEngine(
        new FirebirdReader(static () => TimeSpan.FromSeconds(30)),
        new FirebirdConsoleLogin(
            Options.Create(new FirebirdOptions()), new FirebirdSourceRegistry(new ServiceCollection(), new ServiceCollection().BuildServiceProvider())),
        Options.Create(new FirebirdOptions()));

    [Theory]
    [InlineData("select 1 from rdb$database", true, "")]
    [InlineData("  \n ", false, "Empty")]
    [InlineData(null, false, "Empty")]
    [InlineData("delete from t", false, "NotARead")]
    [InlineData("select gen_id(s1, 1) from rdb$database", false, "GenId")]
    [InlineData("select * from mon$attachments", false, "Reaches")]
    public void The_check_before_the_run_refuses_what_a_statement_says_by_itself(string? statement, bool allowed, string reason)
    {
        ConsoleGuardResult result = Engine.Check(statement);

        result.Allowed.Should().Be(allowed);
        result.Reason.Should().Be(reason);
    }

    [Fact]
    public void A_name_only_the_catalog_knows_is_left_to_the_run() =>
        Engine.Check("select f_dyn() from rdb$database").Allowed.Should().BeTrue("the run reads the catalog in the statement's own transaction and checks again");

    [Fact]
    public void The_statement_is_sent_as_typed_and_explain_is_the_only_button()
    {
        Engine.Wrap("select 1", SqlExplain.Plan).Should().Be(new ConsoleSent("select 1", 0));
        Engine.ExplainModes.Should().Be(ConsoleExplainModes.Plan);
        Engine.HasNotices.Should().BeFalse();
        Engine.RefuseBeforeRun().Should().BeNull();
    }

    /// <summary>What keeps a run from starting is the module's own sentence, and the audit has it too; never the type of what was thrown.</summary>
    [Fact]
    public async Task A_run_that_cannot_start_says_why_as_the_other_pages_do()
    {
        using ServiceProvider noLibrary = FirebirdHost.Build(static o =>
        {
            o.Capabilities.RunSql = true;
            o.AddDatabaseFile("copy", "/data/shop.fdb", "/no/such/engine/fbclient-console");
        });
        await ShouldSayAsync(noLibrary, FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess));

        using ServiceProvider anotherServer = FirebirdHost.Build(static o =>
        {
            o.Capabilities.RunSql = true;
            o.AddDataSource("shop", static _ => new CountingFirebirdDataSource("Data Source=db1;Database=/data/shop.fdb;User=app;Password=apppw"));
            o.ConsoleDataSource = static _ => new CountingFirebirdDataSource("Data Source=db2;Database=/data/shop.fdb;User=reader;Password=readerpw");
        });
        await ShouldSayAsync(anotherServer, FirebirdWords.ConsoleDataSourceAnotherServer);
    }

    private static async Task ShouldSayAsync(ServiceProvider host, string sentence)
    {
        using IServiceScope scope = host.CreateScope();
        StudioState state = scope.ServiceProvider.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        SqlConsoleResult result = await scope.ServiceProvider.GetRequiredService<IDatabaseConsoleService>()
            .RunSqlAsync(state.ActiveScope!, new SqlConsoleRequest("select 1 from rdb$database"), TestContext.Current.CancellationToken);

        result.Error!.MessageText.Should().Be(sentence);
        scope.ServiceProvider.GetRequiredService<StudioActionLogService>().GetLatest()
            .Should().Contain(x => x.Outcome == StudioActionOutcome.Failed && x.Message != null && x.Message.Contains(sentence, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_example_passes_the_check_without_a_login_of_the_consoles_own()
    {
        FirebirdReachMap empty = FirebirdReach.Close(FirebirdReachRows.Empty);

        Engine.Examples.Should().HaveCount(5);

        foreach ((string title, string snippet, _) in Engine.Examples)
        {
            FirebirdStatementCheck.Check(snippet, empty, hasConsoleLogin: false).Allowed.Should().BeTrue("'" + title + "' is offered to be run");
        }
    }
}
