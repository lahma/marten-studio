using System.Text.Json;

using Fisher;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Shapes;

using Counter = DataStudio.Fisher.Tests.Sql.Counter;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The documents' shape check over real Fisher files: a bounded sample of one collection through the store's own serializer and back, reading nothing it need not and writing nothing.</summary>
public class FisherDocumentShapeCheckTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    private static ServiceProvider Host(string file, bool withGhost = false, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(options, services =>
        {
            register?.Invoke(services);

            // The kit registers the cache as the module's last step; a host that has not got there yet is given the one the check asks for.
            services.AddSingleton<ShapeCheckCache>();
            services.AddFisher(o => FisherStoreFile.Configure(o, file, tenanted: false, withGhost: withGhost));
        });

    private static async Task<ShapeCheckResult> CheckAsync(ServiceProvider host, string alias, bool force = false, StudioScope? scope = null)
    {
        using IServiceScope serviceScope = host.CreateScope();

        return await serviceScope.ServiceProvider.GetRequiredService<IDocumentShapeCheck>().CheckAsync(scope ?? Scope, alias, force, TestContext.Current.CancellationToken);
    }

    /// <summary>Changes the stored JSON of every row of a table, as an old version of the application would have left it. Done on a plain connection of the test's own.</summary>
    private static async Task RewriteAsync(string file, string table, string json)
    {
        SqliteConnection.ClearAllPools();
        await using SqliteConnection connection = new("Data Source=" + file + ";Pooling=False");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "update \"" + table + "\" set data = " + json;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task RewriteWhereAsync(string file, string table, string assignments, string where)
    {
        SqliteConnection.ClearAllPools();
        await using SqliteConnection connection = new("Data Source=" + file + ";Pooling=False");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "update \"" + table + "\" set " + assignments + " where " + where;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_collection_that_fits_is_checked_whole_with_what_the_scope_leaves_out_said()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath);
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        ShapeCheckResult result = await CheckAsync(host, "Customer");

        result.Subject.Should().Be("customer");
        result.Coverage.Should().Be(ShapeCoverage.Complete);
        result.Examined.Should().Be(2, "the two live customers; the soft-deleted one is left out");
        result.LeftOut.Should().Contain(ShapeCheckText.SoftDeletedLeftOut);
        result.Error.Should().BeNull();
        ShapeTypeResult type = result.Types.Should().ContainSingle().Subject;
        type.TypeName.Should().Be(nameof(Customer));
        type.Failures.Should().BeEmpty();
        type.Members.Should().BeEmpty("a document the store wrote fits the type it was written from");
        result.Statements.Should().NotBeEmpty();
        result.Statements.Should().OnlyContain(static x => x.ParameterNames.All(static p => p.StartsWith('$')));
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_member_the_type_no_longer_has_is_found_by_its_path_and_the_count_of_documents_that_carry_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await RewriteAsync(file.FilePath, "fi_doc_customer", "json_set(data, '$.zzLegacy', 'old')");
        using ServiceProvider host = Host(file.FilePath);

        ShapeCheckResult result = await CheckAsync(host, "customer");

        ShapeMemberFinding finding = result.Types.Single().Members.Should().ContainSingle().Subject;
        finding.Kind.Should().Be(ShapeMemberKind.Dropped);
        finding.Path.Should().Be("$.zzLegacy");
        finding.Count.Should().Be(2, "both live customers carry it; the soft-deleted one is not read");
        JsonSerializer.Serialize(result).Should().NotContain("old\"", "the check holds paths, kinds, counts and ids and never a value");
    }

    [Fact]
    public async Task A_subclass_declared_in_another_loaded_assembly_is_checked_as_the_editor_would_write_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();

        // A subclass of Animal that lives in an assembly of its own (a dynamic one, which is loaded and so found by the editor's write target).
        System.Reflection.Emit.AssemblyBuilder assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new System.Reflection.AssemblyName("FisherShapeElsewhere"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        System.Reflection.Emit.TypeBuilder builder = assembly.DefineDynamicModule("module").DefineType("Elsewhere.Lynx", System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Class, typeof(Animal));
        builder.DefineDefaultConstructor(System.Reflection.MethodAttributes.Public);
        Type lynx = builder.CreateType();

        await RewriteWhereAsync(file.FilePath, "fi_doc_animal", "dotnet_type = 'Elsewhere.Lynx', doc_type = 'lynx'", "doc_type = 'cat'");
        using ServiceProvider host = Host(file.FilePath);

        ShapeCheckResult result = await CheckAsync(host, "animal");

        lynx.Assembly.Should().NotBeSameAs(typeof(Animal).Assembly);
        result.Types.SelectMany(static x => x.Failures).Should().BeEmpty("the type is found in the loaded assembly; searching the root's assembly alone calls it an unknown subclass");
        result.Types.Select(static x => x.TypeName).Should().Contain("Lynx");
    }

    [Fact]
    public async Task A_document_that_cannot_be_read_is_a_failure_by_the_exceptions_type_and_never_its_words()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await RewriteAsync(file.FilePath, "fi_doc_counter", "json_set(data, '$.value', 'not a number', '$.Value', 'not a number')");
        using ServiceProvider host = Host(file.FilePath);

        ShapeCheckResult result = await CheckAsync(host, "counter");

        ShapeFailureGroup failure = result.Types.Single().Failures.Should().ContainSingle().Subject;
        failure.Kind.Should().Be(ShapeFailureKind.Unreadable);
        failure.Count.Should().Be(2);
        failure.ExceptionType.Should().NotContain("not a number");
        JsonSerializer.Serialize(result).Should().NotContain("not a number");
    }

    [Fact]
    public async Task A_collection_larger_than_the_sample_is_sampled_by_its_first_ids_and_says_so()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();

        await using (IDocumentSession session = file.Store.LightweightSession())
        {
            for (int i = 100; i < 100 + ShapeCheckLimits.SampleSize + 10; i++)
            {
                session.Store(new Counter { Id = i, Value = i });
            }

            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath);

        ShapeCheckResult result = await CheckAsync(host, "counter");

        result.Coverage.Should().Be(ShapeCoverage.Sampled);
        result.Examined.Should().Be(ShapeCheckLimits.SampleSize);
        result.LowestPart.Should().Be(ShapeCheckLimits.SampleSize);
        result.CoverageReason.Should().Be(FisherWords.ShapeSampleIsTheFirst);
    }

    [Fact]
    public async Task An_alias_the_store_does_not_have_and_a_table_that_is_not_created_are_answered_before_any_read()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, withGhost: true);
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        ShapeCheckResult missing = await CheckAsync(host, "nobody");
        ShapeCheckResult notCreated = await CheckAsync(host, "ghost");
        ShapeCheckResult tooLong = await CheckAsync(host, new string('x', ShapeCheckLimits.MaxSubjectLength + 50));

        missing.Coverage.Should().Be(ShapeCoverage.NotChecked);
        missing.CoverageReason.Should().Be(ShapeCheckText.NoSuchDocumentType("nobody"));
        notCreated.Coverage.Should().Be(ShapeCoverage.NotChecked);
        notCreated.CoverageReason.Should().Be(FisherStoreText.Instance.ShapeTableMissing);
        tooLong.Subject.Length.Should().Be(ShapeCheckLimits.MaxSubjectLength);
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_second_press_inside_the_recheck_window_returns_the_cached_result()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath);

        ShapeCheckResult first = await CheckAsync(host, "part");
        ShapeCheckResult second = await CheckAsync(host, "part", force: true);

        second.Should().BeSameAs(first, "Check again runs again only once the cached result is older than the recheck window");
    }

    [Fact]
    public async Task The_store_policy_is_asked_on_every_call_before_the_cache()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(
            file.FilePath,
            options: options => options.StoreAuthorizationPolicy = "no",
            register: static services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<IDocumentShapeCheck>().CheckAsync(Scope, "customer", false, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<StudioNotAuthorizedException>();
    }
}
