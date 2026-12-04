using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Sources;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The core's source seam has one owner per container (REVIEW-2A, finding 2): the engine alone (<c>AddPostgresDiagnostics()</c>) registers the same seam as a database module, so it is refused beside
/// the SQLite module in both orders. This suite does not reference the engine, so the engine's side is the core's claim itself, made as the engine makes it; the engine's own call is tested in
/// <c>DataStudio.Postgres.Tests</c>.
/// </summary>
public class SqliteSourceSeamClaimTests
{
    private const string Engine = "AddPostgresDiagnostics()";
    private const string Module = "AddSqlite()";

    private static ServiceCollection Host()
    {
        ServiceCollection services = new();
        services.AddLogging();
        return services;
    }

    [Fact]
    public void The_engine_before_the_module_refuses_the_module_with_the_modules_own_words_and_registers_nothing_of_it()
    {
        ServiceCollection services = Host();
        StudioSourceSeamClaim.Claim(services, Engine, byModule: false);

        Action add = () => services.AddDataStudio().AddSqlite();

        string said = add.Should().Throw<InvalidOperationException>().Which.Message;
        said.Should().Be(SqliteWords.EngineBesideModule(Module, Engine, engineLast: false))
            .And.StartWith("AddSqlite() was called in an application that already called AddPostgresDiagnostics().");
        services.Where(static x => x.ServiceType == typeof(StudioRegistrationMarker)).Should().BeEmpty("refused before anything of the module is registered");
        services.Where(static x => x.ServiceType == typeof(StudioSourceSeamClaim)).Should().ContainSingle("only the engine's claim");
    }

    [Fact]
    public void The_module_before_the_engine_refuses_the_engine_with_the_modules_words()
    {
        ServiceCollection services = Host();
        services.AddDataStudio().AddSqlite();

        Action claim = () => StudioSourceSeamClaim.Claim(services, Engine, byModule: false);

        claim.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Be(SqliteWords.EngineBesideModule(Module, Engine, engineLast: true))
            .And.StartWith("AddPostgresDiagnostics() was called in an application that already called AddSqlite().");
    }

    [Fact]
    public void The_engine_sentence_names_both_calls_and_says_what_to_remove()
    {
        SqliteWords.EngineBesideModule(Module, Engine, engineLast: true)
            .Should().Contain("AddSqlite() registers the database source seam")
            .And.Contain("remove AddPostgresDiagnostics(), or remove AddSqlite()");
    }

    [Fact]
    public void The_module_twice_is_allowed_as_it_always_was()
    {
        ServiceCollection services = Host();

        services.AddDataStudio().AddSqlite();
        FluentActions.Invoking(() => services.AddDataStudio().AddSqlite()).Should().NotThrow();

        services.Where(static x => x.ServiceType == typeof(StudioSourceSeamClaim)).Should().ContainSingle();
    }

    [Fact]
    public void Another_database_module_beside_the_module_is_still_refused_by_the_shells_marker()
    {
        ServiceCollection services = Host();
        services.AddDataStudio().AddSqlite();

        // As AddPostgres() and AddMarten() make it: the same kind of claim (a module's), then the shell's marker with its own key.
        StudioSourceSeamClaim.Claim(services, "AddPostgres()", byModule: true, static (module, engine, last) => "unused");
        Action marker = () => StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker("postgres", "the Postgres module", "AddPostgres()"));

        marker.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("One database module per application");
    }

    [Fact]
    public void A_module_claim_needs_its_words()
    {
        Action claim = () => StudioSourceSeamClaim.Claim(Host(), Module, byModule: true);

        claim.Should().Throw<ArgumentNullException>();
    }
}
