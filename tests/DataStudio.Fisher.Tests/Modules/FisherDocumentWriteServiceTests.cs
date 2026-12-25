using System.Text.Json.Nodes;

using Fisher;

using JasperFx.Documents;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Documents;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Documents;

using Counter = DataStudio.Fisher.Tests.Sql.Counter;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Documents page's writes on real Fisher files: the preview, the save with its three kinds of version, the delete and the undelete of a soft-deleted and a hard-deleted type, the bulk delete,
/// the capability and the two policies, a collection kept per tenant, a collection whose table is not in the file, a tenant's own file (rule W-T) and a hierarchy. Every outcome is audited, and
/// every refusal leaves the file as it was.
/// </summary>
public class FisherDocumentWriteServiceTests
{
    private static readonly StudioScope Plain = new("default", "store.db", null);

    private static ServiceProvider Host(
        FisherStoreFile file,
        bool tenanted = false,
        Action<FisherOptions>? options = null,
        Action<IServiceCollection>? register = null,
        bool withGhost = false) =>
        FisherHost.Build(
            o =>
            {
                o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true };
                options?.Invoke(o);
            },
            services =>
            {
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted, withGhost: withGhost));
                register?.Invoke(services);
            });

    private static IDocumentWriteService Writes(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IDocumentWriteService>();

    private static StudioActionLogEntry[] Entries(IServiceScope scope, string action) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(x => x.Action == action)];

    /// <summary>The application's own store over the same file, which is how a test reads what Fisher stored.</summary>
    private static DocumentStore App(FisherStoreFile file, bool tenanted = false) => DocumentStore.For(o => FisherStoreFile.Configure(o, file.FilePath, tenanted));

    private static async Task<StoredDocument?> StoredAsync(DocumentStore app, Type type, string id, string? tenant = null) =>
        await ((IDocumentStoreDiagnostics) app).LoadDocumentAsync(type.FullName!, id, tenant, TestContext.Current.CancellationToken);

    private static string AliasOf<T>(DocumentStore store) => store.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(T)).Alias;

    private static string Edit(string json, string property, JsonNode? value)
    {
        JsonObject node = JsonNode.Parse(json)!.AsObject();
        string name = node.Select(static x => x.Key).SingleOrDefault(x => string.Equals(x, property, StringComparison.OrdinalIgnoreCase)) ?? property;
        node[name] = value;

        return node.ToJsonString();
    }

    // ---- the preview ----

    [Fact]
    public async Task A_preview_reads_the_row_works_out_the_round_trip_and_lays_fishers_own_preview_beside_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        StoredDocument stored = (await StoredAsync(app, typeof(Customer), id))!;

        WritePreview preview = await Writes(scope).PreviewAsync(Plain, AliasOf<Customer>(app), id, Edit(stored.Json, "Name", "Grace"), ct);

        preview.Status.Should().Be(WritePreviewStatus.Ready, preview.Reason);
        preview.HasDrops.Should().BeFalse();
        preview.EditDiff.IsEmpty.Should().BeFalse("the name changed");
        preview.CurrentToken.IsKnown.Should().BeTrue("a type with no version column still has Fisher's content version");
        preview.Reason.Should().Be(FisherWords.WriteNoVersionColumn);
        preview.StoreCheck.Should().NotBeNull().And.Match<StorePreviewCheck>(static x => x.Verdict == StorePreviewVerdict.Agrees);
        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().Be(stored.Json, "a preview writes nothing");
        Entries(scope, "PreviewDocumentEdit").Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_preview_names_the_properties_the_type_has_no_member_for_and_refuses_a_changed_id_and_bad_json()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        string json = (await StoredAsync(app, typeof(Customer), id))!.Json;

        WritePreview drops = await Writes(scope).PreviewAsync(Plain, alias, id, Edit(json, "Nickname", "Ace"), ct);
        WritePreview changedId = await Writes(scope).PreviewAsync(Plain, alias, id, Edit(json, "Id", Guid.NewGuid().ToString()), ct);
        WritePreview broken = await Writes(scope).PreviewAsync(Plain, alias, id, "{ not json", ct);
        WritePreview missing = await Writes(scope).PreviewAsync(Plain, alias, Guid.NewGuid().ToString(), json, ct);
        WritePreview unknown = await Writes(scope).PreviewAsync(Plain, "nothing", id, json, ct);
        WritePreview badId = await Writes(scope).PreviewAsync(Plain, alias, "not-a-guid", json, ct);

        drops.Status.Should().Be(WritePreviewStatus.Ready);
        drops.HasDrops.Should().BeTrue();
        drops.DroppedPaths.Should().ContainSingle().Which.Should().Contain("Nickname");
        changedId.Status.Should().Be(WritePreviewStatus.Refused);
        changedId.Reason.Should().Contain("changes the document's id");
        broken.Status.Should().Be(WritePreviewStatus.Refused);
        broken.Reason.Should().StartWith("That is not valid JSON");
        missing.Status.Should().Be(WritePreviewStatus.NotFound);
        unknown.Reason.Should().Be(FisherWords.WriteNoSuchCollection("nothing", "default"));
        badId.Reason.Should().Be(FisherWords.WriteIdNotValid(alias, "not-a-guid"));
        Entries(scope, "PreviewDocumentEdit").Should().HaveCount(6);
    }

    // ---- the save ----

    [Fact]
    public async Task A_save_writes_the_edit_moves_the_version_and_a_second_save_on_the_old_version_is_a_conflict()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Customer), id))!;
        WritePreview opened = await Writes(scope).PreviewAsync(Plain, alias, id, before.Json, ct);

        WriteResult saved = await Writes(scope).SaveAsync(Plain, alias, id, Edit(before.Json, "Name", "Grace"), opened.CurrentToken, acknowledgeDrops: false, ct);

        saved.Status.Should().Be(WriteStatus.Saved, saved.Reason);
        StoredDocument after = (await StoredAsync(app, typeof(Customer), id))!;
        JsonNode.Parse(after.Json)!["name"]?.GetValue<string>().Should().Be("Grace");
        after.Version.Should().NotBe(before.Version);
        saved.CurrentToken.Should().Be(FisherVersionToken.Parse(FisherVersionKind.Content, after.Version), "what the editor gets back is what the row carries now");

        WriteResult stale = await Writes(scope).SaveAsync(Plain, alias, id, Edit(before.Json, "Name", "Hedy"), opened.CurrentToken, acknowledgeDrops: false, ct);

        stale.Status.Should().Be(WriteStatus.Conflict);
        stale.CurrentToken.Should().Be(saved.CurrentToken);
        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().Be(after.Json, "a conflict writes nothing");
        Entries(scope, "EditDocument").Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Failed, StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_guid_version_column_guards_the_save_too()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = AliasOf<Part>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Part), "p-1"))!;
        WritePreview opened = await Writes(scope).PreviewAsync(Plain, alias, "p-1", before.Json, ct);

        opened.Reason.Should().BeNull("a collection with a version column has nothing to caveat");
        (await Writes(scope).SaveAsync(Plain, alias, "p-1", Edit(before.Json, "Label", "screw"), opened.CurrentToken, false, ct)).Status.Should().Be(WriteStatus.Saved);
        (await Writes(scope).SaveAsync(Plain, alias, "p-1", Edit(before.Json, "Label", "rivet"), opened.CurrentToken, false, ct)).Status.Should().Be(WriteStatus.Conflict);

        JsonNode.Parse((await StoredAsync(app, typeof(Part), "p-1"))!.Json)!["label"]?.GetValue<string>().Should().Be("screw");
    }

    [Fact]
    public async Task A_save_that_drops_properties_needs_the_acknowledgement_and_then_leaves_event_9803()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = Host(file, register: services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Customer), id))!;
        string edit = Edit(before.Json, "Nickname", "Ace");
        DocumentConcurrencyToken token = (await Writes(scope).PreviewAsync(Plain, alias, id, edit, ct)).CurrentToken;

        WriteResult refused = await Writes(scope).SaveAsync(Plain, alias, id, edit, token, acknowledgeDrops: false, ct);

        refused.Status.Should().Be(WriteStatus.Refused);
        refused.Reason.Should().Contain("would drop 1 property");
        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().Be(before.Json);
        logged.Should().NotContain(static x => x.Id == 9803);

        WriteResult saved = await Writes(scope).SaveAsync(Plain, alias, id, edit, token, acknowledgeDrops: true, ct);

        saved.Status.Should().Be(WriteStatus.Saved, saved.Reason);
        (int _, string text) = logged.Should().ContainSingle(static x => x.Id == 9803).Subject;
        text.Should().Contain("Nickname").And.Contain("Fisher store default").And.Contain("dropped 1 properties");
        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().NotContain("Nickname");
    }

    [Fact]
    public async Task A_save_that_changes_the_id_or_is_not_json_or_has_no_version_or_finds_no_row_writes_nothing()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Customer), id))!;
        DocumentConcurrencyToken token = (await Writes(scope).PreviewAsync(Plain, alias, id, before.Json, ct)).CurrentToken;

        (await Writes(scope).SaveAsync(Plain, alias, id, Edit(before.Json, "Id", Guid.NewGuid().ToString()), token, false, ct)).Reason.Should().Contain("changes the document's id");
        (await Writes(scope).SaveAsync(Plain, alias, id, "[", token, false, ct)).Status.Should().Be(WriteStatus.Refused);
        (await Writes(scope).SaveAsync(Plain, alias, id, before.Json, DocumentConcurrencyToken.None, false, ct)).Reason.Should().Be(FisherWords.WriteNoVersionOnTheEdit);
        (await Writes(scope).SaveAsync(Plain, alias, Guid.NewGuid().ToString(), before.Json, token, false, ct)).Reason.Should().Contain("No document with id");
        (await Writes(scope).SaveAsync(Plain, alias, file.DeletedCustomerId.ToString(), (await StoredAsync(app, typeof(Customer), file.DeletedCustomerId.ToString()))!.Json, token, false, ct))
            .Reason.Should().Be(FisherWords.WriteDocumentIsDeleted);

        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().Be(before.Json);
        // Newest first. The studio's own rules refused the first three saves (a changed id, text that is not JSON, no version on the edit); a row that is not there and a document that is
        // deleted are conflicts with the data's state, which are failures.
        Entries(scope, "EditDocument").Select(static x => x.Outcome).Should().Equal(
            StudioActionOutcome.Failed, StudioActionOutcome.Failed, StudioActionOutcome.Refused, StudioActionOutcome.Refused, StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_sub_class_of_a_hierarchy_is_saved_as_the_type_the_row_is()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = AliasOf<Animal>(app);
        FisherSchema schema = await file.SchemaAsync();
        FisherWriteRow row = (await file.RowsAsync(FisherDocumentQueries.BuildPage(schema.Document(alias), null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 50), FisherWriteRow.Read))
            .Single(static x => x.DotnetType!.Contains(nameof(Dog), StringComparison.Ordinal));
        string json = (await StoredAsync(app, typeof(Dog), row.Id))!.Json;

        WritePreview opened = await Writes(scope).PreviewAsync(Plain, alias, row.Id, json, ct);
        WriteResult saved = await Writes(scope).SaveAsync(Plain, alias, row.Id, Edit(json, "Name", "Fido"), opened.CurrentToken, false, ct);

        opened.DocumentTypeName.Should().Be(nameof(Dog));
        saved.Status.Should().Be(WriteStatus.Saved, saved.Reason);
        JsonNode.Parse((await StoredAsync(app, typeof(Dog), row.Id))!.Json)!["name"]?.GetValue<string>().Should().Be("Fido");
    }

    // ---- delete, undelete, bulk ----

    [Fact]
    public async Task A_soft_deleted_type_is_soft_deleted_and_undeleted_without_rewriting_its_json()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Customer), id))!;

        (await Writes(scope).UndeleteAsync(Plain, alias, id, ct)).Describe().Should().Contain(FisherWords.WriteNotDeleted, "a live document is not deleted");

        DeleteResult deleted = await Writes(scope).DeleteAsync(Plain, alias, id, ct);

        deleted.Outcome.Should().Be(DeleteOutcome.SoftDeleted);
        (await StoredAsync(app, typeof(Customer), id))!.IsDeleted.Should().BeTrue("the row stays, flagged");
        (await Writes(scope).DeleteAsync(Plain, alias, id, ct)).Should().Match<DeleteResult>(static x => x.Outcome == DeleteOutcome.Refused && x.Reason == FisherWords.WriteAlreadyDeleted);

        DeleteResult undeleted = await Writes(scope).UndeleteAsync(Plain, alias, id, ct);

        undeleted.Outcome.Should().Be(DeleteOutcome.Undeleted);
        undeleted.Reason.Should().BeNull();
        StoredDocument after = (await StoredAsync(app, typeof(Customer), id))!;
        after.IsDeleted.Should().BeFalse();
        after.Json.Should().Be(before.Json, "an undelete does not rewrite the document");
        (await Writes(scope).DeleteAsync(Plain, alias, Guid.NewGuid().ToString(), ct)).Outcome.Should().Be(DeleteOutcome.NotFound);
        Entries(scope, "DeleteDocument").Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Failed, StudioActionOutcome.Failed, StudioActionOutcome.Succeeded);
        Entries(scope, "UndeleteDocument").Should().HaveCount(2);
    }

    [Fact]
    public async Task A_hard_deleted_type_is_gone_and_has_nothing_to_undelete()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = AliasOf<Counter>(app);

        (await Writes(scope).UndeleteAsync(Plain, alias, "7", ct)).Should().Match<DeleteResult>(static x => x.Outcome == DeleteOutcome.Refused && x.Reason!.Contains("not soft-deleted", StringComparison.Ordinal));
        (await Writes(scope).DeleteAsync(Plain, alias, "7", ct)).Outcome.Should().Be(DeleteOutcome.HardDeleted);

        (await StoredAsync(app, typeof(Counter), "7")).Should().BeNull();
        (await StoredAsync(app, typeof(Counter), "21")).Should().NotBeNull("only the one row went");
        (await Writes(scope).DeleteAsync(Plain, alias, "x", ct)).Reason.Should().Be(FisherWords.WriteIdNotValid(alias, "x"));
    }

    [Fact]
    public async Task A_bulk_delete_reports_each_id_and_is_not_one_transaction()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = AliasOf<Customer>(app);
        string kept = file.CustomerId.ToString();
        string gone = file.DeletedCustomerId.ToString();
        string missing = Guid.NewGuid().ToString();

        BulkDeleteResult result = await Writes(scope).BulkDeleteAsync(Plain, alias, [kept, gone, missing, "nope", kept], ct);

        result.Accepted.Should().BeTrue();
        result.Results.Select(static x => x.Outcome).Should().Equal(DeleteOutcome.SoftDeleted, DeleteOutcome.Refused, DeleteOutcome.NotFound, DeleteOutcome.Refused, DeleteOutcome.SoftDeleted);
        result.Results[4].Id.Should().Be(kept, "the same id twice is one delete and two answers");
        (await StoredAsync(app, typeof(Customer), kept))!.IsDeleted.Should().BeTrue();
        Entries(scope, "BulkDeleteDocuments").Should().ContainSingle().Which.Message.Should().Contain("2 deleted").And.Contain(FisherWords.WriteBulkNotAtomic);

        BulkDeleteResult tooMany = await Writes(scope).BulkDeleteAsync(Plain, alias, [.. Enumerable.Repeat(kept, DocumentLimits.MaxBulkDeleteIds + 1)], ct);

        tooMany.Accepted.Should().BeFalse();
        tooMany.Reason.Should().Be(FisherWords.WriteBulkTooMany(DocumentLimits.MaxBulkDeleteIds + 1, DocumentLimits.MaxBulkDeleteIds));
        (await Writes(scope).BulkDeleteAsync(Plain, alias, [], ct)).Accepted.Should().BeTrue();
    }

    // ---- gates ----

    [Fact]
    public async Task Every_write_is_refused_when_its_capability_is_off_and_audited_and_changes_nothing()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file, options: static o => o.Capabilities = new FisherCapabilities());
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string alias = AliasOf<Customer>(app);
        StoredDocument before = (await StoredAsync(app, typeof(Customer), id))!;
        FisherFileProof proof = FisherFileProof.Of(file.Folder);
        IDocumentWriteService writes = Writes(scope);

        Func<Task>[] calls =
        [
            () => writes.PreviewAsync(Plain, alias, id, before.Json, ct),
            () => writes.SaveAsync(Plain, alias, id, before.Json, DocumentConcurrencyToken.None, false, ct),
            () => writes.DeleteAsync(Plain, alias, id, ct),
            () => writes.UndeleteAsync(Plain, alias, id, ct),
            () => writes.BulkDeleteAsync(Plain, alias, [id], ct),
        ];

        foreach (Func<Task> call in calls)
        {
            await FluentActions.Awaiting(call).Should().ThrowAsync<StudioCapabilityDeniedException>();
        }

        StudioActionLogEntry[] entries = [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest()];
        entries.Should().HaveCount(5).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
        entries.Select(static x => x.Capability).Should().Equal("DeleteDocuments", "DeleteDocuments", "DeleteDocuments", "EditDocuments", "EditDocuments");
        (await StoredAsync(app, typeof(Customer), id))!.Json.Should().Be(before.Json);
        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(proof.Hashes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_policy_that_says_no_refuses_the_write_and_it_is_audited(bool storePolicy)
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(
            file,
            options: o =>
            {
                if (storePolicy)
                {
                    o.StoreAuthorizationPolicy = "no";
                }
                else
                {
                    o.WriteAuthorizationPolicy = "no";
                }
            },
            register: services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();
        string id = file.CustomerId.ToString();

        await FluentActions.Awaiting(() => Writes(scope).DeleteAsync(Plain, AliasOf<Customer>(app), id, TestContext.Current.CancellationToken)).Should().ThrowAsync<StudioNotAuthorizedException>();

        (await StoredAsync(app, typeof(Customer), id))!.IsDeleted.Should().BeFalse();
        scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    /// <summary>Task 5f37: a link may spell the store in another case and leave the database out. Once the scope resolved, every entry names the registered store and the file's own identity.</summary>
    [Fact]
    public async Task Every_write_is_audited_under_the_registered_store_and_file_whatever_the_link_spelled()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        IDocumentWriteService writes = Writes(scope);
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope asked = new("DEFAULT", string.Empty, null);
        string alias = AliasOf<Customer>(app);
        string id = file.CustomerId.ToString();
        string json = (await StoredAsync(app, typeof(Customer), id))!.Json;

        WritePreview preview = await writes.PreviewAsync(asked, alias, id, Edit(json, "Name", "Grace"), ct);
        (await writes.SaveAsync(asked, alias, id, Edit(json, "Name", "Grace"), preview.CurrentToken, acknowledgeDrops: false, ct)).Status.Should().Be(WriteStatus.Saved);
        await writes.SaveAsync(asked, alias, id, "{ not json", preview.CurrentToken, acknowledgeDrops: false, ct);
        await writes.DeleteAsync(asked, alias, id, ct);
        await writes.UndeleteAsync(asked, alias, id, ct);
        await writes.BulkDeleteAsync(asked, alias, [id, "not-a-guid"], ct);

        IReadOnlyList<StudioActionLogEntry> entries = scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest();
        entries.Select(static x => x.Action).Distinct().Should().HaveCount(5, "the preview, the save, the delete, the undelete and the bulk delete each wrote at least one");
        entries.Select(static x => x.Scope.Value).Distinct().Should().Equal(new DatabaseAuditScope("default", "store.db", null));
    }

    // ---- what a write must not do to a file ----

    [Fact]
    public async Task A_collection_whose_table_the_file_lacks_is_refused_before_fisher_would_create_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file, withGhost: true);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        string id = Guid.NewGuid().ToString();
        string ghost = "ghost";

        (await Writes(scope).SaveAsync(Plain, ghost, id, "{\"Id\":\"" + id + "\"}", DocumentConcurrencyToken.ForVersion(Guid.NewGuid()), false, ct)).Reason.Should().Be(FisherWords.WriteTableNotCreated(ghost, "store.db"));
        (await Writes(scope).DeleteAsync(Plain, ghost, id, ct)).Reason.Should().Be(FisherWords.WriteTableNotCreated(ghost, "store.db"));
        (await Writes(scope).UndeleteAsync(Plain, ghost, id, ct)).Outcome.Should().Be(DeleteOutcome.Refused);
        (await Writes(scope).PreviewAsync(Plain, ghost, id, "{}", ct)).Status.Should().Be(WritePreviewStatus.Refused);

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_file_that_does_not_exist_is_never_created_by_a_write_and_the_failure_is_audited()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        string missing = Path.Combine(file.Folder, "gone.db");
        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services => services.AddFisher(o => FisherStoreFile.Configure(o, missing, tenanted: false)));
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        await FluentActions.Awaiting(() => Writes(scope).DeleteAsync(new StudioScope("default", "gone.db", null), "customer", Guid.NewGuid().ToString(), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<KeyNotFoundException>();

        File.Exists(missing).Should().BeFalse("a file that does not exist is never opened, so never created");
        FisherFileProof.Of(file.Folder).Should().BeEquivalentTo(before);
        Entries(scope, "DeleteDocument").Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
    }

    [Fact]
    public async Task A_document_a_projection_writes_is_refused_by_the_service_before_its_row_is_read_and_a_delete_still_goes_through()
    {
        using TempFiles files = new();
        string path = files.FileNamed("store.db");
        Action<StoreOptions> configure = o =>
        {
            FisherStoreFile.Configure(o, path, tenanted: true);
            o.Schema.For<Booking>().UseNumericRevisions();
        };

        string alias;

        await using (DocumentStore setup = DocumentStore.For(configure))
        {
            await setup.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
            alias = AliasOf<Booking>(setup);
            await using IDocumentSession session = setup.LightweightSession(FisherStoreFile.Acme);
            session.Store(new Booking { Id = "b-1", Number = 1, Balance = 5 });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services => services.AddFisher(configure));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope acme = new("default", "store.db", FisherStoreFile.Acme);
        string json = "{\"Id\":\"b-1\",\"Number\":1,\"Balance\":9}";
        FisherFileProof before = FisherFileProof.Of(files.Path);

        // An id that is not in the table is refused as a projection's document, not as a missing one: nothing was read.
        foreach (string id in new[] { "b-1", "no-such-booking" })
        {
            WritePreview preview = await Writes(scope).PreviewAsync(acme, alias, id, json, ct);
            WriteResult save = await Writes(scope).SaveAsync(acme, alias, id, json, DocumentConcurrencyToken.ForRevision(1), false, ct);

            preview.Status.Should().Be(WritePreviewStatus.Refused);
            preview.Reason.Should().Be(FisherWords.WriteProjectionOwned(id));
            save.Status.Should().Be(WriteStatus.Refused);
            save.Reason.Should().Be(FisherWords.WriteProjectionOwned(id));
            save.AuditMessage().Should().Be(ProjectionOwnedDocuments.AuditReason, "the audit does not carry the id a URL gave");
        }

        Entries(scope, "PreviewDocumentEdit").Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.Message == ProjectionOwnedDocuments.AuditReason);
        Entries(scope, "EditDocument").Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.Message == ProjectionOwnedDocuments.AuditReason);
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(files.Path));

        // A delete is not an edit: a rebuild recreates the document, and a delete does not touch the revision.
        (await Writes(scope).DeleteAsync(acme, alias, "b-1", ct)).Outcome.Should().Be(DeleteOutcome.HardDeleted);
    }

    [Fact]
    public async Task A_cancelled_bulk_delete_records_what_it_deleted_and_does_not_start_the_rest()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        string alias = AliasOf<Customer>(app);
        string[] ids = [Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString()];

        await using (IDocumentSession session = app.LightweightSession())
        {
            session.Store(ids.Select((id, i) => new Customer { Id = Guid.Parse(id), Name = "C" + i, City = "X" }).ToArray());
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using CancellationTokenSource cancel = new();
        List<(int Id, string Text)> logged = [];
        CancellingWriter writer = new((IDocumentStoreDiagnosticsWriter) app, cancel);

        // The wrapper is registered first, so the module finds it as the store's writer: it cancels the token when the first delete has gone.
        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services =>
            {
                services.AddSingleton<IDocumentStoreDiagnosticsWriter>(writer);
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
                services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged)));
            });
        using IServiceScope scope = host.CreateScope();

        BulkDeleteResult result = await Writes(scope).BulkDeleteAsync(Plain, alias, ids, cancel.Token);

        writer.Deletes.Should().Be(1, "the second and the third were never started");
        result.Accepted.Should().BeTrue();
        result.Results.Select(static x => x.Outcome).Should().Equal(DeleteOutcome.SoftDeleted, DeleteOutcome.Refused, DeleteOutcome.Refused);
        result.Results[1].Reason.Should().Be(FisherWords.WriteBulkNotAttemptedCancelled);
        (await StoredAsync(app, typeof(Customer), ids[0]))!.IsDeleted.Should().BeTrue();
        (await StoredAsync(app, typeof(Customer), ids[1]))!.IsDeleted.Should().BeFalse();

        StudioActionLogEntry entry = Entries(scope, "BulkDeleteDocuments").Should().ContainSingle("the delete that went is on the record, as on any other exit").Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Contain("1 deleted").And.Contain(FisherWords.WriteBulkCancelled(1));
        logged.Should().Contain(static x => x.Text.Contains("BulkDeleteDocuments", StringComparison.Ordinal) && x.Text.Contains("Cancelled after 1 deleted", StringComparison.Ordinal), "and the application's log says it too");
    }

    /// <summary>
    /// #288: Fisher's writer was called and refused the argument. The screen reads a refusal, as it always did, and the audit says failed: once the store has been called the outcome is
    /// never refused.
    /// </summary>
    [Fact]
    public async Task A_writer_that_refuses_the_argument_once_called_is_a_refusal_to_the_screen_and_a_failure_in_the_audit()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        string alias = AliasOf<Customer>(app);
        string id = Guid.NewGuid().ToString();

        await using (IDocumentSession session = app.LightweightSession())
        {
            session.Store(new Customer { Id = Guid.Parse(id), Name = "C", City = "X" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        RefusingWriter writer = new((IDocumentStoreDiagnosticsWriter) app);

        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services =>
            {
                services.AddSingleton<IDocumentStoreDiagnosticsWriter>(writer);
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
            });
        using IServiceScope scope = host.CreateScope();

        DeleteResult result = await Writes(scope).DeleteAsync(Plain, alias, id, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(DeleteOutcome.Refused, "the screen reads it as it always did");
        result.AuditOutcome.Should().Be(StudioActionOutcome.Failed);
        writer.Deletes.Should().Be(1, "the store was called");
        (await StoredAsync(app, typeof(Customer), id))!.IsDeleted.Should().BeFalse("nothing was deleted");
        Entries(scope, "DeleteDocument").Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
    }

    /// <summary>
    /// What Fisher or the application's code throws in a write can hold anything, and the Activity page is every visitor's: the entry says the type and event 9201, which has the words. A bulk delete
    /// says what it had deleted before it.
    /// </summary>
    [Fact]
    public async Task A_write_that_throws_is_audited_by_its_type_and_its_words_are_only_in_the_log()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        string alias = AliasOf<Customer>(app);
        string id = Guid.NewGuid().ToString();

        await using (IDocumentSession session = app.LightweightSession())
        {
            session.Store(new Customer { Id = Guid.Parse(id), Name = "C", City = "X" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        List<(int Id, string Text)> logged = [];
        RefusingWriter writer = new((IDocumentStoreDiagnosticsWriter) app) { Throws = new InvalidOperationException("Data Source=orders.db;Password=hunter2") };

        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services =>
            {
                services.AddSingleton<IDocumentStoreDiagnosticsWriter>(writer);
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
                services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged)));
            });
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => Writes(scope).DeleteAsync(Plain, alias, id, TestContext.Current.CancellationToken)).Should().ThrowAsync<InvalidOperationException>();
        BulkDeleteResult bulk = await Writes(scope).BulkDeleteAsync(Plain, alias, [id], TestContext.Current.CancellationToken);

        const string Said = "InvalidOperationException was thrown; event 9201 in the server log says why";

        Entries(scope, "DeleteDocument").Should().ContainSingle().Which.Message.Should().Be(Said);
        bulk.Results.Should().ContainSingle().Which.Reason.Should().Be(FisherWords.WriteBulkFailed("InvalidOperationException"));
        StudioActionLogEntry entry = Entries(scope, "BulkDeleteDocuments").Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().StartWith(bulk.Summary()).And.EndWith(FisherWords.WriteBulkNotAtomic + " " + Said);
        logged.Where(static x => x.Id == 9201 && x.Text.Contains("InvalidOperationException: Data Source=orders.db;Password=hunter2", StringComparison.Ordinal)).Should().HaveCount(2);
    }

    [Fact]
    public async Task A_collection_is_found_by_its_alias_in_any_case_and_the_missing_table_sentence_says_what_fisher_would_do()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file);
        using ServiceProvider host = Host(file, withGhost: true);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.CustomerId.ToString();
        string json = (await StoredAsync(app, typeof(Customer), id))!.Json;

        (await Writes(scope).PreviewAsync(Plain, AliasOf<Customer>(app).ToUpperInvariant(), id, json, ct)).Status.Should().Be(WritePreviewStatus.Ready);
        (await Writes(scope).DeleteAsync(Plain, "GHOST", Guid.NewGuid().ToString(), ct)).Reason.Should().Be(FisherWords.WriteTableNotCreated("GHOST", "store.db"));
        FisherWords.WriteTableNotCreated("ghost", "store.db").Should().Contain("would create it to write (or refuse, where the store's AutoCreate is None)");
    }

    [Fact]
    public async Task A_collection_kept_per_tenant_is_written_for_one_tenant_and_never_without_one()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        await using DocumentStore app = App(file, tenanted: true);
        using ServiceProvider host = Host(file, tenanted: true);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = AliasOf<Invoice>(app);
        StudioScope acme = new("default", "store.db", FisherStoreFile.Acme);
        StoredDocument acmeBefore = (await StoredAsync(app, typeof(Invoice), "inv-1", FisherStoreFile.Acme))!;
        StoredDocument globexBefore = (await StoredAsync(app, typeof(Invoice), "inv-1", FisherStoreFile.Globex))!;

        // No tenant: Fisher would write the default tenant's row, so nothing is asked of it.
        (await Writes(scope).SaveAsync(Plain, alias, "inv-1", acmeBefore.Json, DocumentConcurrencyToken.ForRevision(1), false, ct)).Reason.Should().Be(FisherWords.WriteNeedsATenant(alias));
        (await Writes(scope).DeleteAsync(Plain, alias, "inv-1", ct)).Reason.Should().Be(FisherWords.WriteNeedsATenant(alias));
        (await Writes(scope).BulkDeleteAsync(Plain, alias, ["inv-1"], ct)).Reason.Should().Be(FisherWords.WriteNeedsATenant(alias));

        // A tenant: that tenant's row, on its numeric revision, and the other tenant's is untouched.
        WritePreview opened = await Writes(scope).PreviewAsync(acme, alias, "inv-1", acmeBefore.Json, ct);
        WriteResult saved = await Writes(scope).SaveAsync(acme, alias, "inv-1", Edit(acmeBefore.Json, "Total", 99), opened.CurrentToken, false, ct);

        saved.Status.Should().Be(WriteStatus.Saved, saved.Reason);
        saved.CurrentToken.Revision.Should().Be(opened.CurrentToken.Revision + 1);
        JsonNode.Parse((await StoredAsync(app, typeof(Invoice), "inv-1", FisherStoreFile.Acme))!.Json)!["total"]?.GetValue<int>().Should().Be(99);
        (await StoredAsync(app, typeof(Invoice), "inv-1", FisherStoreFile.Globex))!.Json.Should().Be(globexBefore.Json);
        (await Writes(scope).SaveAsync(acme, alias, "inv-1", acmeBefore.Json, opened.CurrentToken, false, ct)).Status.Should().Be(WriteStatus.Conflict);
        (await Writes(scope).DeleteAsync(acme, alias, "inv-2", ct)).Outcome.Should().Be(DeleteOutcome.HardDeleted);
        (await StoredAsync(app, typeof(Invoice), "inv-2", FisherStoreFile.Globex)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_tenants_own_file_is_written_only_with_that_tenant_selected()
    {
        using TempFiles files = new();
        Action<StoreOptions> configure = o =>
        {
            o.Events.TenancyStyle = TenancyStyle.Conjoined;
            o.MultiTenantedDatabases(tenants => tenants
                .AddTenant("a", files.ConnectionStringFor("a.db"))
                .AddTenant("b", files.ConnectionStringFor("b.db")));
            o.Schema.For<Customer>();
        };

        Guid id = Guid.NewGuid();

        await using (DocumentStore setup = DocumentStore.For(configure))
        {
            await setup.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            foreach (string tenant in new[] { "a", "b" })
            {
                await using IDocumentSession session = setup.LightweightSession(tenant);
                session.Store(new Customer { Id = id, Name = "Ada " + tenant, City = "Turku" });
                await session.SaveChangesAsync(TestContext.Current.CancellationToken);
            }
        }

        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true, DeleteDocuments = true },
            services => services.AddFisher(configure));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string alias = "customer";
        StudioScope fileB = new("default", "b", null);
        StudioScope tenantB = new("default", "b", "b");
        FisherFileProof before = FisherFileProof.Of(files.Path);

        (await Writes(scope).DeleteAsync(fileB, alias, id.ToString(), ct)).Reason.Should().Be(FisherWords.WriteNeedsTheTenantOfThisFile("b", "b.db", "default"));
        (await Writes(scope).SaveAsync(fileB, alias, id.ToString(), "{}", DocumentConcurrencyToken.None, false, ct)).Reason.Should().Be(FisherWords.WriteNeedsTheTenantOfThisFile("b", "b.db", "default"));
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(files.Path));

        (await Writes(scope).DeleteAsync(tenantB, alias, id.ToString(), ct)).Outcome.Should().Be(DeleteOutcome.HardDeleted);

        await using DocumentStore read = DocumentStore.For(configure);
        (await StoredAsync(read, typeof(Customer), id.ToString(), "b")).Should().BeNull("the tenant's own file is the one written");
        (await StoredAsync(read, typeof(Customer), id.ToString(), "a")).Should().NotBeNull();
    }

    /// <summary>Fisher's diagnostics writer with the delete counted, and a token cancelled once the first delete has gone.</summary>
    private sealed class CancellingWriter(IDocumentStoreDiagnosticsWriter inner, CancellationTokenSource cancel) : IDocumentStoreDiagnosticsWriter
    {
        public int Deletes { get; private set; }

        public Uri Subject => inner.Subject;

        public Task<DocumentWriteResult> SaveDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default) => inner.SaveDocumentJsonAsync(request, token);

        public Task<DocumentWriteResult> UndeleteDocumentAsync(DocumentUndeleteRequest request, CancellationToken token = default) => inner.UndeleteDocumentAsync(request, token);

        public Task<string> PreviewDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default) => inner.PreviewDocumentJsonAsync(request, token);

        public async Task<DocumentWriteResult> DeleteDocumentAsync(DocumentDeleteRequest request, CancellationToken token = default)
        {
            DocumentWriteResult result = await inner.DeleteDocumentAsync(request, token);
            Deletes++;
            await cancel.CancelAsync();

            return result;
        }
    }

    /// <summary>Fisher's diagnostics writer, but its delete throws: by default as the writer does for a name it would not take.</summary>
    private sealed class RefusingWriter(IDocumentStoreDiagnosticsWriter inner) : IDocumentStoreDiagnosticsWriter
    {
        public int Deletes { get; private set; }

        public Exception Throws { get; init; } = new ArgumentException("The writer would not take this.");

        public Uri Subject => inner.Subject;

        public Task<DocumentWriteResult> SaveDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default) => inner.SaveDocumentJsonAsync(request, token);

        public Task<DocumentWriteResult> UndeleteDocumentAsync(DocumentUndeleteRequest request, CancellationToken token = default) => inner.UndeleteDocumentAsync(request, token);

        public Task<string> PreviewDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default) => inner.PreviewDocumentJsonAsync(request, token);

        public Task<DocumentWriteResult> DeleteDocumentAsync(DocumentDeleteRequest request, CancellationToken token = default)
        {
            Deletes++;

            throw Throws;
        }
    }

    private sealed class RecordingProvider(List<(int, string)> logged) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Recorder(logged);

        public void Dispose()
        {
        }

        private sealed class Recorder(List<(int, string)> logged) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (logged)
                {
                    logged.Add((eventId.Id, formatter(state, exception)));
                }
            }
        }
    }
}
