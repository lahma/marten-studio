using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

using JasperFx;
using JasperFx.Descriptors;
using JasperFx.Events;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Linq.Members;
using Marten.Schema;
using Marten.Schema.Identity;
using Marten.Services;
using Marten.Storage;
using Marten.Storage.Metadata;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Polly;

using Weasel.Postgresql.Tables;

using JasperFxCoordinator = JasperFx.Events.Daemon.IProjectionCoordinator;
using MartenCoordinator = Marten.Events.Daemon.Coordination.IProjectionCoordinator;
using MartensCoordinator = Marten.Events.Daemon.Coordination.ProjectionCoordinator;
using MartensExplicitCoordinator = Marten.Events.Daemon.Coordination.ExplicitProjectionCoordinator;
using ProjectionOptions = Marten.Events.Projections.ProjectionOptions;
using MartenEventStoreOperations = Marten.Events.IEventStoreOperations;
using MartenMetadataConfig = Marten.Events.IReadonlyMetadataConfig;
using MartenQueryEventStore = Marten.Events.IQueryEventStore;
using MartenReadOnlyEventStoreOptions = Marten.Events.IReadOnlyEventStoreOptions;

namespace DataStudio.Marten.Tests.Marten;

/// <summary>
/// Pins down the Marten surface the implementation plan depends on, so that a version bump which
/// renames or removes one of these members fails <em>here</em>, in seconds, rather than three packets
/// later inside a page nobody has written yet.
/// </summary>
/// <remarks>
/// <para>
/// Two mechanisms, deliberately both. <see cref="CompileOnlyAsync"/> is never executed but is written in
/// ordinary C#, so the <em>compiler</em> checks every signature, generic constraint and optional-argument
/// shape. The reflection facts assert member by member, so a failure names the one member that moved
/// instead of producing a wall of CS1061 on a method with nine overloads. Reflection alone would not
/// notice a parameter that changed type under a positional call; compilation alone would not notice a
/// member being re-typed to something still assignable.
/// </para>
/// <para>
/// The comments record what the plan's Appendix A got wrong, verified against the real assemblies on
/// 2026-09-14 (Marten 9.35.0, JasperFx / JasperFx.Events 2.69.3, Weasel.Core 9.32.0, Npgsql 9.0.4).
/// Where the plan named a type or member that does not exist, the real one is asserted and the
/// difference is called out - those comments are as much the deliverable as the assertions. Those
/// version numbers are a record of what was read, not the contract: a "Marten 9.35" in a comment below
/// means "this is how 9.35 spelled it", and every such member still has to exist at the
/// <c>Directory.Packages.props</c> floor for this file to compile at all.
/// </para>
/// <para>
/// <b>The floor is <c>Marten</c> 9.57.0</b> since 2026-11-03 (docs/maintainers/package-budget-changes.md): the floors
/// follow the latest releases, and 9.57.0 fixes #5797 (compacting a stream that folds to null). Older floors were 9.39.0,
/// a <em>security</em> floor (GHSA-q4xm-rhx9-xjm4, GHSA-frqq-p5g3-8jq5), and before that 9.31.0, the lowest version the
/// code itself needed (bisected 2026-09-19). <c>Marten</c> is a floor rather than an exact pin, so this test really is
/// the contract: a member that moves upstream fails here on the pinned latest-tested leg
/// (<c>DataStudioMartenLatest</c>, the <c>marten-latest</c> workflow) before any host meets it.
/// </para>
/// </remarks>
public class MartenApiSurfaceTest
{
    private const BindingFlags MemberFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>Never connected to: only service descriptors are inspected, never a built provider.</summary>
    private const string DummyConnectionString =
        "Host=marten-studio-api-surface-test.invalid;Database=none;Username=none;Password=none";

    // --------------------------------------------------------------------------------------------
    // IDocumentStore
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IDocumentStore_exposes_the_four_entry_points_and_the_session_factories()
    {
        var store = typeof(IDocumentStore);

        RequireProperty(store, "Options").PropertyType.Should().Be<IReadOnlyStoreOptions>();
        RequireProperty(store, "Storage").PropertyType.Should().Be<IMartenStorage>();
        RequireProperty(store, "Advanced").PropertyType.Should().Be<AdvancedOperations>();
        RequireProperty(store, "Diagnostics").PropertyType.Should().Be<IDiagnostics>();

        // Note the trailing optional IsolationLevel: there is no one-argument LightweightSession(string),
        // so this cannot be reached through a delegate that takes only the tenant id.
        RequireMethod(store, "LightweightSession", typeof(string), typeof(System.Data.IsolationLevel))
            .ReturnType.Should().Be<IDocumentSession>();
        RequireMethod(store, "QuerySession").ReturnType.Should().Be<IQuerySession>();
        RequireMethod(store, "QuerySession", typeof(string)).ReturnType.Should().Be<IQuerySession>();

        // U6, first half: a session can be opened against an explicitly chosen database, so writes in a
        // StaticMultiple store are not confined to the default one. See the SessionOptions fact below.
        RequireMethod(store, "LightweightSession", typeof(SessionOptions)).ReturnType.Should().Be<IDocumentSession>();
    }

    /// <summary>U1: does <c>IDocumentStore</c> carry the JasperFx event-store interface?</summary>
    /// <remarks>
    /// <b>It does not.</b> Wolverine 5.19 casts an <c>IDocumentStore</c> to <c>IEventStore</c> against
    /// Marten 9.23; on 9.35 the interface list of <c>Marten.IDocumentStore</c> is
    /// <c>IDisposable, IAsyncDisposable, IDocumentSessionFactory&lt;,&gt;, IDocumentSessionFactory</c> and
    /// nothing else. The <em>concrete</em> <c>Marten.DocumentStore</c> does implement
    /// <c>JasperFx.Events.IEventStore</c>, and <c>AddMarten</c> registers <c>IEventStore</c> as its own
    /// singleton - so the studio must never assume the cast succeeds on the interface it is handed. Store
    /// labels therefore come from the registered service type (plan §4.2), not from an
    /// <c>IEventStore</c> probe.
    /// </remarks>
    [Fact]
    public void IDocumentStore_is_not_assignable_to_the_JasperFx_IEventStore()
    {
        typeof(IEventStore).IsAssignableFrom(typeof(IDocumentStore)).Should().BeFalse(
            "Marten 9.35 keeps IDocumentStore free of JasperFx.Events.IEventStore; only the concrete " +
            "DocumentStore implements it. If this ever flips, plan §4.2's store-label fallback can go.");

        var concrete = typeof(IDocumentStore).Assembly.GetType("Marten.DocumentStore");

        concrete.Should().NotBeNull();
        typeof(IEventStore).IsAssignableFrom(concrete!).Should().BeTrue();
    }

    // --------------------------------------------------------------------------------------------
    // IReadOnlyStoreOptions
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IReadOnlyStoreOptions_exposes_the_configuration_the_studio_renders()
    {
        var options = typeof(IReadOnlyStoreOptions);

        RequireMethod(options, "AllKnownDocumentTypes").ReturnType.Should().Be<IReadOnlyList<IDocumentType>>();
        RequireMethod(options, "FindOrResolveDocumentType", typeof(Type)).ReturnType.Should().Be<IDocumentType>();
        RequireMethod(options, "Serializer").ReturnType.Should().Be<ISerializer>();

        RequireProperty(options, "Events").PropertyType.Should().Be<MartenReadOnlyEventStoreOptions>();
        RequireProperty(options, "Tenancy").PropertyType.Should().Be<ITenancy>();
        RequireProperty(options, "Schema").PropertyType.Should().Be<IDocumentSchemaResolver>();
        RequireProperty(options, "DatabaseSchemaName").PropertyType.Should().Be<string>();
        RequireProperty(options, "TenantIdStyle").PropertyType.Should().Be<TenantIdStyle>();
    }

    // --------------------------------------------------------------------------------------------
    // IDocumentType and its metadata
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IDocumentType_exposes_everything_the_document_SQL_builders_read()
    {
        var documentType = typeof(IDocumentType);

        RequireProperty(documentType, "DocumentType").PropertyType.Should().Be<Type>();
        RequireProperty(documentType, "IdType").PropertyType.Should().Be<Type>();
        RequireProperty(documentType, "TableName").PropertyType.Should().Be<Weasel.Core.DbObjectName>();
        RequireProperty(documentType, "Alias").PropertyType.Should().Be<string>();
        RequireProperty(documentType, "DatabaseSchemaName").PropertyType.Should().Be<string>();
        RequireProperty(documentType, "Metadata").PropertyType.Should().Be<DocumentMetadataCollection>();
        RequireProperty(documentType, "DuplicatedFields").PropertyType.Should().Be<IReadOnlyList<DuplicatedField>>();
        RequireProperty(documentType, "Indexes");
        RequireProperty(documentType, "ForeignKeys");
        RequireProperty(documentType, "SubClasses");
        RequireProperty(documentType, "Root").PropertyType.Should().Be<IDocumentType>();
        RequireProperty(documentType, "UseOptimisticConcurrency").PropertyType.Should().Be<bool>();
        RequireProperty(documentType, "TenancyStyle").PropertyType.Should().Be<TenancyStyle>();
        RequireProperty(documentType, "IdStrategy");
        RequireProperty(documentType, "IdMember").PropertyType.Should().Be<MemberInfo>();

        RequireMethod(documentType, "IsHierarchy").ReturnType.Should().Be<bool>();
        RequireMethod(documentType, "AliasFor", typeof(Type)).ReturnType.Should().Be<string>();
        RequireMethod(documentType, "TypeFor", typeof(string)).ReturnType.Should().Be<Type>();
    }

    /// <summary>
    /// <b>Not every <c>DuplicatedField</c> is a column</b>, which is the correction issue #1 bought.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Marten registers a duplicated field for every metadata column a Marten attribute named a member
    /// for — <c>[Version]</c>, <c>[CreatedAt]</c>, <c>[TenantId]</c> and the rest — so that a LINQ
    /// comparison against the member reads the column rather than the JSON. The field carries the
    /// <em>metadata</em> column's name (<c>mt_version</c>) and is marked <c>OnlyForSearching</c>;
    /// <c>Marten.Storage.DocumentTable</c> builds its columns from
    /// <c>DuplicatedFields.Where(x =&gt; !x.OnlyForSearching)</c> and creates none for it.
    /// </para>
    /// <para>
    /// The registration is <c>MetadataColumn.RegisterForLinqSearching</c>, called from the
    /// <c>DocumentSchema</c> constructor — which <c>DocumentMapping</c> holds behind a
    /// <c>Lazy&lt;T&gt;</c>. That is why the studio shipped without noticing: a mapping resolved out of a
    /// store that has never built its schema reports no such field, and one out of a store that has
    /// served a single query reports them all. So the assertion below builds the field the way Marten
    /// does rather than waiting for the lazy; the live proof that Marten really does this is
    /// <c>DocumentDetailVersionedLiveTests</c> in the integration suite.
    /// </para>
    /// </remarks>
    /// <summary>
    /// CT-3, verified at <c>V10.0.0-rc.6</c>: a document type says how its id is filled (<c>IDocumentType.IdStrategy</c>) and of what type it is
    /// (<c>IdType</c>). <c>StoreOptions.DetermineIdStrategy</c> gives a settable <c>Guid</c> id <see cref="SequentialGuidIdGeneration" />, a
    /// non-settable one <see cref="NoOpIdGeneration" />, and <c>IdStrategy(new GuidIdGeneration())</c> overrides it.
    /// </summary>
    [Fact]
    public void A_document_type_says_how_its_Guid_id_is_filled()
    {
        RequireProperty(typeof(IDocumentType), "IdStrategy").PropertyType.Should().Be<IIdGeneration>();
        RequireProperty(typeof(IDocumentType), "IdType").PropertyType.Should().Be<Type>();

        using IDocumentStore store = DocumentStore.For(x =>
        {
            x.Connection(DummyConnectionString);
            x.Schema.For<SampleDocument>();
            x.Schema.For<SampleRandomId>().IdStrategy(new GuidIdGeneration());
            x.Schema.For<SampleReadOnlyId>();
        });

        IReadOnlyList<IDocumentType> types = store.Options.AllKnownDocumentTypes();

        IDocumentType settable = types.Single(static x => x.DocumentType == typeof(SampleDocument));
        settable.IdType.Should().Be<Guid>();
        settable.IdStrategy.Should().BeOfType<SequentialGuidIdGeneration>();

        types.Single(static x => x.DocumentType == typeof(SampleRandomId)).IdStrategy
            .Should().BeOfType<GuidIdGeneration>();
        types.Single(static x => x.DocumentType == typeof(SampleReadOnlyId)).IdStrategy
            .Should().BeOfType<NoOpIdGeneration>();
    }

    [Fact]
    public void A_DuplicatedField_says_whether_it_is_a_real_column_or_only_a_LINQ_alias()
    {
        RequireProperty(typeof(DuplicatedField), "OnlyForSearching").PropertyType.Should().Be<bool>();

        using IDocumentStore store = DocumentStore.For(x => x.Connection(DummyConnectionString));
        var mapping = (DocumentMapping) store.Options.FindOrResolveDocumentType(typeof(SampleVersioned));

        // MetadataColumn.RegisterForLinqSearching is internal, so this is that method's body, verbatim.
        MemberInfo member = typeof(SampleVersioned).GetProperty(nameof(SampleVersioned.Version))!;
        mapping.DuplicateField([member], columnName: mapping.Metadata.Version.Name).OnlyForSearching = true;

        DuplicatedField registered = mapping.DuplicatedFields.Should().ContainSingle().Subject;
        registered.ColumnName.Should().Be("mt_version", "it names the metadata column, not a column of its own");
        registered.OnlyForSearching.Should().BeTrue();

        // Marten.Storage.DocumentTable is internal, so the table it would create is built by name. It is
        // the whole point of the assertion: the alias adds no column, and mt_version appears once.
        var table = (Table) Activator.CreateInstance(MartenType("Marten.Storage.DocumentTable"), mapping)!;

        table.Columns.Select(x => x.Name).Should().ContainSingle(x => x == "mt_version",
            "Marten's own table has the column once - the LINQ alias adds nothing to it");
    }

    /// <summary>
    /// U2 (<c>DeleteStyle</c>) and the plan's <c>UseNumericRevisions</c>: <b>neither is on
    /// <c>IDocumentType</c>.</b>
    /// </summary>
    /// <remarks>
    /// <c>DeleteStyle</c> lives on <c>Marten.Schema.IDocumentMapping</c> - which is <c>internal</c>, and
    /// which <c>IDocumentType</c> does not derive from; the two are siblings that the concrete
    /// <c>DocumentMapping</c> happens to implement together. So there is no supported way to read it from
    /// what <c>FindOrResolveDocumentType</c> hands back, and the studio keeps the plan's fallback: soft
    /// deletion is read from <c>Metadata.IsSoftDeleted.Enabled</c>. <c>UseNumericRevisions</c> is only on
    /// the concrete <c>DocumentMapping</c> and on <c>JasperFx.Descriptors.DocumentMappingDescriptor</c>;
    /// its interface-level substitute is <c>Metadata.Revision.Enabled</c>.
    /// </remarks>
    [Fact]
    public void IDocumentType_has_neither_DeleteStyle_nor_UseNumericRevisions()
    {
        typeof(IDocumentType).GetProperty("DeleteStyle", MemberFlags).Should().BeNull(
            "Marten 9.35 keeps DeleteStyle on IDocumentMapping; the studio reads Metadata.IsSoftDeleted.Enabled");
        typeof(IDocumentType).GetProperty("UseNumericRevisions", MemberFlags).Should().BeNull(
            "Marten 9.35 keeps UseNumericRevisions on the concrete DocumentMapping; the studio reads " +
            "Metadata.Revision.Enabled");

        // Where they actually are, so the next reader does not have to go looking again. Both are reached
        // by name because IDocumentMapping is internal to Marten - which is itself the reason the studio
        // cannot use it.
        var mappingInterface = MartenType("Marten.Schema.IDocumentMapping");
        var documentMapping = MartenType("Marten.Schema.DocumentMapping");

        RequireProperty(mappingInterface, "DeleteStyle");
        mappingInterface.IsPublic.Should().BeFalse("IDocumentMapping is internal - do not plan to cast to it");
        mappingInterface.IsAssignableFrom(typeof(IDocumentType)).Should().BeFalse();
        RequireProperty(documentMapping, "UseNumericRevisions").PropertyType.Should().Be<bool>();
    }

    [Fact]
    public void DocumentMetadataCollection_names_every_optional_column_and_each_one_can_be_disabled()
    {
        string[] columns =
        [
            "IsSoftDeleted", "SoftDeletedAt", "Version", "Revision", "LastModified", "CreatedAt",
            "TenantId", "DotNetType", "DocumentType", "CausationId", "CorrelationId", "LastModifiedBy",
            "Headers",
        ];

        foreach (var column in columns)
        {
            RequireProperty(typeof(DocumentMetadataCollection), column)
                .PropertyType.Should().Be<MetadataColumn>($"Metadata.{column} is a MetadataColumn");
        }

        // Every one of them is optional. `Enabled` is what the studio must branch on before it puts a
        // column into a select list; `Name` is the physical column, inherited from Weasel's TableColumn.
        RequireProperty(typeof(MetadataColumn), "Enabled").PropertyType.Should().Be<bool>();
        RequireProperty(typeof(MetadataColumn), "Name").PropertyType.Should().Be<string>();
    }

    /// <summary>U3 and U4.</summary>
    /// <remarks>
    /// <c>DbObjectName</c> is where the plan said it was. <c>DuplicatedField</c> is <b>not</b>: it lives in
    /// <c>Marten.Linq.Members</c>, not <c>Marten.Schema</c>. Its four interesting members are all present,
    /// and <c>DbType</c> is an <c>NpgsqlDbType</c> rather than a string - so a duplicated column's
    /// parameter type is available directly and does not have to be re-derived from <c>PgType</c>.
    /// </remarks>
    [Fact]
    public void DbObjectName_and_DuplicatedField_carry_the_names_the_SQL_builders_quote()
    {
        RequireProperty(typeof(Weasel.Core.DbObjectName), "Schema").PropertyType.Should().Be<string>();
        RequireProperty(typeof(Weasel.Core.DbObjectName), "Name").PropertyType.Should().Be<string>();
        RequireProperty(typeof(Weasel.Core.DbObjectName), "QualifiedName").PropertyType.Should().Be<string>();

        typeof(DuplicatedField).FullName.Should().Be("Marten.Linq.Members.DuplicatedField",
            "the plan called it Marten.Schema.DuplicatedField; it is not there");
        RequireProperty(typeof(DuplicatedField), "ColumnName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DuplicatedField), "MemberName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DuplicatedField), "PgType").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DuplicatedField), "DbType").PropertyType.Should().Be<NpgsqlTypes.NpgsqlDbType>();
    }

    // --------------------------------------------------------------------------------------------
    // The document write path (W3-fix)
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// The two operations the studio deletes and undeletes with, neither of which needs the document.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Delete&lt;T&gt;(object id)</c> — the overload whose single parameter really is
    /// <see cref="object" /> rather than the method's own type parameter — is what lets the studio delete
    /// by id without deserializing a row whose body no CLR type can read any more. It resolves the
    /// storage from the runtime type of the id it is handed, so a strong-typed id works by being passed
    /// as itself.
    /// </para>
    /// <para>
    /// <c>UndoDeleteWhere&lt;T&gt;(Expression&lt;Func&lt;T, bool&gt;&gt;)</c> is the whole of undelete. It
    /// is an <c>update … set mt_deleted = false, mt_deleted_at = null where …</c> and never touches
    /// <c>data</c>, which is why bringing a row back cannot lose a member the CLR type has no property
    /// for. If it ever goes, the studio has no honest undelete left: the alternative is deserializing the
    /// document and storing it back, which rewrites the body wholesale to clear one boolean.
    /// </para>
    /// </remarks>
    [Fact]
    public void Delete_by_id_and_UndoDeleteWhere_are_what_the_write_service_deletes_and_undeletes_with()
    {
        var operations = typeof(IDocumentOperations);

        var deleteById = AllMethods(operations)
            .Where(x => x.Name == nameof(IDocumentOperations.Delete))
            .Where(x => x.IsGenericMethodDefinition)
            .Where(x => x.GetParameters() is [{ } parameter] && parameter.ParameterType == typeof(object))
            .ToArray();

        deleteById.Should().ContainSingle(
            "Delete<T>(object id) is how a row is removed without reading it; Delete<T>(T entity) is not a substitute");
        deleteById[0].GetGenericArguments().Should().ContainSingle();

        var undo = RequireMethod(operations, nameof(IDocumentOperations.UndoDeleteWhere), [null]);

        undo.IsGenericMethodDefinition.Should().BeTrue();

        var documentType = undo.GetGenericArguments().Should().ContainSingle().Subject;

        undo.GetParameters()[0].ParameterType.Should().Be(
            typeof(Expression<>).MakeGenericType(typeof(Func<,>).MakeGenericType(documentType, typeof(bool))),
            "the studio builds x => x.Id == id and hands it straight over");
    }

    /// <summary>
    /// <c>AllKnownDocumentTypes()</c> answers with <b>root mappings only</b>.
    /// </summary>
    /// <remarks>
    /// A <c>SubClassMapping</c> is not an <see cref="IDocumentType" /> at all, so the alias <c>vehicle</c>
    /// resolves to <c>Vehicle</c> and there is no entry for <c>car</c> to find. A write path that took the
    /// mapping's own type at face value would deserialize a <c>Car</c> row as a <c>Vehicle</c> and store
    /// it back stamped <c>mt_doc_type = 'BASE'</c> — the row would silently stop being a <c>Car</c>, and
    /// for a marker subclass with no members of its own the round-trip differ would report nothing
    /// dropped, because nothing in the JSON was.
    /// </remarks>
    [Fact]
    public void AllKnownDocumentTypes_answers_with_root_mappings_only()
    {
        RequireMethod(typeof(IReadOnlyStoreOptions), "AllKnownDocumentTypes")
            .ReturnType.Should().Be<IReadOnlyList<IDocumentType>>();

        var subClassMapping = MartenType("Marten.Schema.SubClassMapping");

        typeof(IDocumentType).IsAssignableFrom(subClassMapping).Should().BeFalse(
            "a subclass mapping is not an IDocumentType, which is why AllKnownDocumentTypes() cannot return one");
    }

    /// <summary>
    /// <c>IDocumentType.TypeFor(alias)</c> is the reverse lookup that settles what a hierarchy row really
    /// is, and it has two behaviours the studio depends on and one it has to guard.
    /// </summary>
    /// <remarks>
    /// <c>"BASE"</c> — the value Marten's own <c>DocTypeArgument</c> writes for an instance of the root
    /// type — maps to the root. A subclass alias maps to that subclass. And an alias it does not know
    /// <b>throws</b> <see cref="ArgumentOutOfRangeException" /> rather than answering <see langword="null" />,
    /// which is why the studio's call is wrapped: a row stamped by an older version of the application
    /// with a subclass that has since been removed has to be a refusal a person can read, not an
    /// unhandled exception on a circuit.
    /// </remarks>
    [Fact]
    public void TypeFor_maps_BASE_to_the_root_and_throws_for_an_alias_it_does_not_know()
    {
        var mapping = new DocumentMapping<SampleRoot>(new StoreOptions());
        mapping.SubClasses.Add(typeof(SampleLeaf), "leaf");

        // Read through the interface on purpose: IDocumentType is all the studio ever holds, and a member
        // that moved off it onto the concrete mapping would be a break the studio feels and this would not.
        typeof(IDocumentType).IsInstanceOfType(mapping).Should().BeTrue();

        mapping.IsHierarchy().Should().BeTrue();
        mapping.TypeFor("BASE").Should().Be<SampleRoot>();
        mapping.TypeFor("leaf").Should().Be<SampleLeaf>();

        mapping.Invoking(x => x.TypeFor("no-such-subclass"))
            .Should().Throw<ArgumentOutOfRangeException>(
                "an unknown discriminator is a refusal the studio has to catch, not a null to test for");
    }

    /// <summary>
    /// Marten's default resilience pipeline retries three times, and that is why a lock-taking statement
    /// runs on <c>IQuerySession.Connection</c> rather than through the session's own execute methods.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything that goes through <c>session.ExecuteReaderAsync</c> runs under
    /// <c>StoreOptions.ResiliencePipeline</c>, whose default handles <see cref="NpgsqlException" /> with
    /// three retries (<c>Marten.Util.ResilientPipelineBuilderExtensions.AddMartenDefaults</c>). That is
    /// right for an ordinary read and exactly wrong for <c>select … for update</c> under a
    /// <c>lock_timeout</c>: the timeout is <c>55P03</c>, which aborts the transaction, so the retry comes
    /// back as <c>25P02</c> — "current transaction is aborted" — and the error that said <em>why</em> is
    /// gone. The screen would get an unhandled exception where it should have got "somebody else is
    /// editing this".
    /// </para>
    /// <para>
    /// The pipeline is asserted by <em>running</em> it rather than by reading a number off it: Polly
    /// builds the strategy into a delegate chain, so the attempt count is not a property anywhere, and a
    /// reflection assertion would pass against a pipeline that had been changed to retry once.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task The_default_resilience_pipeline_retries_three_times_which_is_why_locks_bypass_it()
    {
        // Both members exist and are public; the studio uses the first and deliberately avoids the second.
        // Marten 10 (#5861) replaced the synchronous Connection property with GetConnectionAsync, which starts the session's transaction.
        RequireMethod(typeof(IQuerySession), "GetConnectionAsync", typeof(CancellationToken)).ReturnType.Should().Be<ValueTask<NpgsqlConnection>>();
        RequireMethod(typeof(IQuerySession), "ExecuteReaderAsync", typeof(NpgsqlCommand), typeof(CancellationToken))
            .ReturnType.Should().Be<Task<DbDataReader>>();

        var property = typeof(StoreOptions).GetProperty(
            "ResiliencePipeline",
            BindingFlags.NonPublic | BindingFlags.Instance);

        property.Should().NotBeNull("Marten runs the session's execute methods through this pipeline");
        property!.PropertyType.FullName.Should().Be("Polly.ResiliencePipeline");

        var pipeline = (ResiliencePipeline) property.GetValue(new StoreOptions())!;

        var attempts = 0;

        var run = async () => await pipeline.ExecuteAsync(_ =>
        {
            attempts++;
            throw new NpgsqlException("the studio's own probe, never sent anywhere");
        });

        await run.Should().ThrowAsync<NpgsqlException>();

        attempts.Should().Be(4, "one attempt and three retries");
    }

    // --------------------------------------------------------------------------------------------
    // Event store configuration
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IReadOnlyEventStoreOptions_exposes_the_event_configuration_cards()
    {
        var events = typeof(MartenReadOnlyEventStoreOptions);

        RequireMethod(events, "Projections").ReturnType.Should().Be<IReadOnlyList<ISubscriptionSource>>();

        // Note the element type: AllKnownEventTypes yields IEventType (Alias / EventType / EventTypeName /
        // DotNetTypeName), not a bare Type, so the event-types screen gets the alias for free.
        RequireMethod(events, "AllKnownEventTypes").ReturnType.Should().Be<IReadOnlyList<IEventType>>();

        RequireProperty(events, "StreamIdentity").PropertyType.Should().Be<StreamIdentity>();
        RequireProperty(events, "TenancyStyle").PropertyType.Should().Be<TenancyStyle>();
        RequireProperty(events, "DatabaseSchemaName").PropertyType.Should().Be<string>();
        RequireProperty(events, "MetadataConfig").PropertyType.Should().Be<MartenMetadataConfig>();
        RequireProperty(events, "AppendMode").PropertyType.Should().Be<EventAppendMode>();
        RequireProperty(events, "Daemon");
    }

    /// <summary>U14: the property names on the event metadata configuration.</summary>
    /// <remarks>
    /// The type is <c>Marten.Events.IReadonlyMetadataConfig</c> - lower-case <c>o</c> in "Readonly",
    /// unlike every neighbouring <c>IReadOnly*</c> type, which is exactly the kind of detail that costs an
    /// hour later. It carries four <c>*Enabled</c> booleans and nothing else, so the rest of the
    /// <c>mt_events</c> column set (plan U8) has to be discovered from <c>information_schema</c> rather
    /// than read out of configuration.
    /// </remarks>
    [Fact]
    public void Event_metadata_config_has_exactly_four_enabled_flags()
    {
        typeof(MartenMetadataConfig).FullName.Should().Be("Marten.Events.IReadonlyMetadataConfig");

        string[] flags = ["CausationIdEnabled", "CorrelationIdEnabled", "HeadersEnabled", "UserNameEnabled"];

        foreach (var flag in flags)
        {
            RequireProperty(typeof(MartenMetadataConfig), flag).PropertyType.Should().Be<bool>();
        }

        typeof(MartenMetadataConfig).GetProperties(MemberFlags).Should().HaveCount(flags.Length,
            "if Marten adds a fifth event metadata flag the Configuration screen has to grow a row for it");
    }

    /// <summary>
    /// The projections table's row source. <c>ISubscriptionSource</c> is in
    /// <c>JasperFx.Events.Subscriptions</c>, not <c>JasperFx.Events.Projections</c> as the plan said.
    /// </summary>
    [Fact]
    public void ISubscriptionSource_describes_a_projection_row()
    {
        typeof(ISubscriptionSource).FullName.Should().Be("JasperFx.Events.Subscriptions.ISubscriptionSource",
            "the plan called it JasperFx.Events.Projections.ISubscriptionSource");

        RequireProperty(typeof(ISubscriptionSource), "Name").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ISubscriptionSource), "Version").PropertyType.Should().Be<uint>();
        RequireProperty(typeof(ISubscriptionSource), "Type").PropertyType.Should()
            .Be<JasperFx.Events.Descriptors.SubscriptionType>();
        RequireProperty(typeof(ISubscriptionSource), "Lifecycle").PropertyType.Should().Be<ProjectionLifecycle>();
        RequireProperty(typeof(ISubscriptionSource), "ImplementationType").PropertyType.Should().Be<Type>();
        RequireMethod(typeof(ISubscriptionSource), "ShardNames").ReturnType.Should().Be<ShardName[]>();
    }

    // --------------------------------------------------------------------------------------------
    // Storage, databases, schema
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IMartenStorage_exposes_the_schema_screen()
    {
        var storage = typeof(IMartenStorage);

        RequireProperty(storage, "Database").PropertyType.Should().Be<IMartenDatabase>();
        RequireMethod(storage, "AllDatabases").ReturnType.Should().Be<ValueTask<IReadOnlyList<IMartenDatabase>>>();
        RequireMethod(storage, "FindOrCreateDatabase", typeof(string))
            .ReturnType.Should().Be<ValueTask<IMartenDatabase>>();
        RequireMethod(storage, "AllSchemaNames").ReturnType.Should().Be<string[]>();
        RequireMethod(storage, "AllObjects");
        RequireMethod(storage, "ToDatabaseScript").ReturnType.Should().Be<string>();
        RequireMethod(storage, "ApplyAllConfiguredChangesToDatabaseAsync", typeof(AutoCreate?))
            .ReturnType.Should().Be<Task>();
        RequireMethod(storage, "CreateMigrationAsync").ReturnType.Should().Be<Task<Weasel.Core.SchemaMigration>>();
    }

    /// <summary>U5: how the Schema screen turns a migration into preview SQL.</summary>
    /// <remarks>
    /// The type is <c>Weasel.Core.SchemaMigration</c>, not <c>Weasel.Core.Migrations.SchemaMigration</c>.
    /// It has <b>no <c>UpdateSql()</c> and no <c>ToSql()</c></b>: the only way to render a migration is
    /// <c>WriteAllUpdates(TextWriter, Migrator, AutoCreate)</c> into a <see cref="StringWriter"/>, with the
    /// <c>Migrator</c> taken from <c>IMartenDatabase.Migrator</c>. <c>Difference</c>
    /// (a <c>SchemaPatchDifference</c>) is the drift verdict the Overview tile shows, and <c>Deltas</c> is
    /// the per-object breakdown behind it.
    /// </remarks>
    [Fact]
    public void SchemaMigration_renders_through_WriteAllUpdates_and_not_through_a_ToSql()
    {
        var migration = typeof(Weasel.Core.SchemaMigration);

        RequireProperty(migration, "Difference").PropertyType.Should().Be<Weasel.Core.SchemaPatchDifference>();
        RequireProperty(migration, "Deltas");
        RequireProperty(migration, "Schemas").PropertyType.Should().Be<string[]>();
        RequireMethod(migration, "WriteAllUpdates",
            typeof(TextWriter), typeof(Weasel.Core.Migrator), typeof(AutoCreate));

        migration.GetMethod("UpdateSql", MemberFlags).Should().BeNull();
        migration.GetMethod("ToSql", MemberFlags).Should().BeNull();

        // And the Migrator the writer needs comes off the database.
        RequireProperty(typeof(IMartenDatabase), "Migrator").PropertyType.Should().Be<Weasel.Core.Migrator>();
    }

    [Fact]
    public void IMartenDatabase_exposes_the_per_database_reads_and_an_obsolete_Identifier()
    {
        var database = typeof(IMartenDatabase);

        RequireProperty(database, "Id").PropertyType.Should().Be<DatabaseId>();
        RequireProperty(typeof(DatabaseId), "Identity").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DatabaseId), "Name").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DatabaseId), "Server").PropertyType.Should().Be<string>();

        RequireMethod(database, "DocumentTables").ReturnType.Should()
            .Be<Task<IReadOnlyList<Weasel.Core.DbObjectName>>>();
        RequireMethod(database, "Functions").ReturnType.Should()
            .Be<Task<IReadOnlyList<Weasel.Core.DbObjectName>>>();
        RequireMethod(database, "ExistingTableFor", typeof(Type));
        RequireMethod(database, "SchemaTables", typeof(CancellationToken));
        // The three the studio deliberately does NOT call, pinned so that a Marten change to any of them
        // is still noticed. Each opens with EnsureStorageExistsAsync(typeof(IEvent), token) - a Weasel
        // migration of the event store under the database's own AutoCreate - so a read or navigation
        // path calling one creates or alters mt_events, mt_streams, mt_events_sequence and
        // mt_event_progression (hard rule 14). DataStudio.Marten.Internal.Sql.ProjectionProgressQueries
        // re-expresses the two the studio needs as its own parameterised SQL, and
        // NoSchemaBuildingCallTests pins their absence from src/.
        RequireMethod(database, "FetchEventStoreStatistics", typeof(CancellationToken));
        RequireMethod(database, "AllProjectionProgress", typeof(CancellationToken))
            .ReturnType.Should().Be<Task<IReadOnlyList<ShardState>>>();

        // The per-tenant overload, whose SQL the studio's own progression read reproduces: a trailing
        // ':{tenantId}' comparison on the progression name, which only ever matches under
        // UseTenantPartitionedEvents because that is the only mode where ShardName.Identity carries a
        // tenant slot. It is NOT on IMartenDatabase: it is a default interface method on
        // JasperFx.Events.IEventDatabase whose default body throws for a non-null tenant, and
        // MartenDatabase overrides it. So the pin is on the interface that declares it.
        RequireMethod(typeof(JasperFx.Events.IEventDatabase), "AllProjectionProgress", typeof(string), typeof(CancellationToken))
            .ReturnType.Should().Be<Task<IReadOnlyList<ShardState>>>();
        typeof(JasperFx.Events.IEventDatabase).IsAssignableFrom(MartenType("Marten.Storage.MartenDatabase"))
            .Should().BeTrue("MartenDatabase is what overrides the throwing default");

        RequireMethod(database, "FetchProjectionProgressFor", typeof(ShardName[]), typeof(CancellationToken));
        RequireMethod(database, "ProjectionProgressFor", typeof(ShardName), typeof(CancellationToken));
        RequireMethod(database, "FetchHighestEventSequenceNumber", typeof(CancellationToken))
            .ReturnType.Should().Be<Task<long>>();
        RequireMethod(database, "MarkEventsAsSkipped", typeof(long[]), typeof(CancellationToken));
        RequireMethod(database, "CreateConnection", typeof(ConnectionUsage)).ReturnType.Should().Be<NpgsqlConnection>();
        RequireProperty(database, "Tracker").PropertyType.Should().Be<ShardStateTracker>();
        RequireMethod(database, "AssertDatabaseMatchesConfigurationAsync", typeof(CancellationToken));

        // The database key in every studio URL is Id.Identity, because Identifier is on its way out.
        RequireProperty(database, "Identifier").GetCustomAttribute<ObsoleteAttribute>().Should().NotBeNull(
            "IDatabase.Identifier is [Obsolete] in Marten 9.35 - scope keys use DatabaseId.Identity");
    }

    [Fact]
    public void ITenancy_answers_how_many_databases_there_are_and_which_tenants_live_in_them()
    {
        RequireProperty(typeof(ITenancy), "Cardinality").PropertyType.Should().Be<DatabaseCardinality>();
        RequireMethod(typeof(ITenancy), "DescribeDatabasesAsync", typeof(CancellationToken))
            .ReturnType.Should().Be<ValueTask<DatabaseUsage>>();

        RequireProperty(typeof(DatabaseUsage), "Databases").PropertyType.Should().Be<List<DatabaseDescriptor>>();
        RequireProperty(typeof(DatabaseDescriptor), "TenantIds").PropertyType.Should().Be<List<string>>();

        // CL1 item 8: a tenant-partitioned single database lists its tenants on the main descriptor and on no other
        // (TenantPartitionedSingleDatabaseTenancy, #4862, read at V9.39.0 and V9.50.2).
        RequireProperty(typeof(DatabaseUsage), "MainDatabase").PropertyType.Should().Be<DatabaseDescriptor>();
    }

    // --------------------------------------------------------------------------------------------
    // Advanced operations and the document cleaner
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// U11: there is <b>no</b> non-generic <c>DeleteDocumentsByType(Type)</c>. The member is
    /// <c>DeleteDocumentsByTypeAsync(Type, CancellationToken)</c> - Marten 9 is async-only here too.
    /// </summary>
    [Fact]
    public void AdvancedOperations_and_the_cleaner_expose_the_operations_screens()
    {
        var advanced = typeof(AdvancedOperations);

        RequireProperty(advanced, "Clean").PropertyType.Should().Be<IDocumentCleaner>();
        RequireMethod(advanced, "AllAsyncProjectionShardNames").ReturnType.Should().Be<IReadOnlyList<ShardName>>();
        RequireMethod(advanced, "AdvanceHighWaterMarkToLatestAsync", typeof(CancellationToken));
        RequireMethod(advanced, "TryCorrectProgressInDatabaseAsync", typeof(CancellationToken));

        // U12, answered in passing: the tenant-scoped overloads the plan hoped for are here rather than on
        // IMartenDatabase, which only ever answers for the database it is.
        RequireMethod(advanced, "AdvanceHighWaterMarkToLatestAsync", typeof(string), typeof(CancellationToken));
        RequireMethod(advanced, "AllProjectionProgress", typeof(string), typeof(CancellationToken));

        RequireMethod(typeof(IDocumentCleaner), "DeleteDocumentsByTypeAsync", typeof(Type), typeof(CancellationToken))
            .ReturnType.Should().Be<Task>();
        typeof(IDocumentCleaner).GetMethod("DeleteDocumentsByType", MemberFlags).Should().BeNull(
            "Marten 9.35 has only the async form; the plan's DeleteDocumentsByType(Type) does not exist");
    }

    /// <summary>
    /// DB-0-fix, item 9: the two progression corrections have no per-database form at the floor, so the
    /// studio authorizes every database they reach instead - and this is what says so, member by member.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read at tag <c>V9.31.0</c> (<c>git -C D:\Work\marten show V9.31.0:src/Marten/AdvancedOperations.cs</c>,
    /// 2026-09-29): <c>AdvanceHighWaterMarkToLatestAsync(CancellationToken)</c> and
    /// <c>TryCorrectProgressInDatabaseAsync(CancellationToken)</c> loop over <c>Tenancy.BuildDatabases()</c>
    /// and run a <c>HighWaterDetector</c> against <em>every</em> database; the <c>(string tenantId,
    /// CancellationToken)</c> overloads run one against
    /// <c>Tenancy.GetTenantAsync(TenantIdStyle.MaybeCorrectTenantId(tenantId)).Database</c>. The detector,
    /// <c>Marten.Events.Daemon.HighWater.HighWaterDetector</c>, is internal. <c>IMartenStorage.AllDatabases()</c>
    /// is <c>Tenancy.BuildDatabases().OfType&lt;IMartenDatabase&gt;()</c> in <c>DocumentStore.IMartenStorage.cs</c>,
    /// which is why the studio's every-database check enumerates exactly the set the correction walks.
    /// </para>
    /// <para>
    /// The overload lists are asserted <em>whole</em>. A Marten that grows a per-database overload - one
    /// taking an <c>IMartenDatabase</c> or a <c>DatabaseId</c> - fails here, and that is the moment for
    /// <c>ProjectionDataService.AdvancedAsync</c> to call it and stop asking about databases the visitor
    /// did not select.
    /// </para>
    /// <para>
    /// <b>The per-database form arrived somewhere else.</b> Marten 9.52 (#5738, jasperfx#1031) implements
    /// <c>IEventStore.AdvanceHighWaterMarkToLatestAsync(IEventDatabase, string?, long?, CancellationToken)</c> on
    /// <c>DocumentStore</c> - a compare-and-set advance of the one database it is handed - so the lists below stay whole
    /// while the signal they were written to raise has fired. The last assertion says where it lives;
    /// calling it, and asking <c>(store, database, null)</c> instead
    /// of every database, is 0.6's.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_progression_corrections_reach_every_database_and_have_no_per_database_form()
    {
        var advanced = typeof(AdvancedOperations);

        foreach (string name in new[] { "AdvanceHighWaterMarkToLatestAsync", "TryCorrectProgressInDatabaseAsync" })
        {
            advanced.GetMethods(MemberFlags).Where(x => x.Name == name).Select(Describe).Should().BeEquivalentTo(
                ["(CancellationToken)", "(String, CancellationToken)"],
                "{0} has a store-wide and a tenant form and nothing narrower; a per-database overload is the signal to use it",
                name);
        }

        Type? detector = advanced.Assembly.GetType("Marten.Events.Daemon.HighWater.HighWaterDetector");
        detector.Should().NotBeNull("the per-database type the corrections are built on");
        detector!.IsPublic.Should().BeFalse("if it became public, the studio could run it against the one database it authorized");

        // What the tenant form reaches, spelled the way the studio asks it.
        RequireProperty(typeof(IReadOnlyStoreOptions), "TenantIdStyle").PropertyType.Should().Be<TenantIdStyle>();
        RequireProperty(typeof(IReadOnlyStoreOptions), "Tenancy").PropertyType.Should().Be<ITenancy>();
        RequireMethod(typeof(ITenancy), "GetTenantAsync", typeof(string)).ReturnType.Should().Be<ValueTask<Tenant>>();
        RequireProperty(typeof(Tenant), "Database").PropertyType.Should().Be<IMartenDatabase>();
        RequireMethod(typeof(TenantIdStyleExtensions), "MaybeCorrectTenantId", typeof(TenantIdStyle), typeof(string))
            .ReturnType.Should().Be<string>();

        // Where the per-database form lives: on JasperFx's IEventStore, declared from JasperFx.Events 2.92 and implemented
        // by DocumentStore from Marten 9.52 - at the floor, so it is simply there.
        typeof(JasperFx.Events.IEventStore).GetMethods(MemberFlags)
            .Where(static x => x.Name == "AdvanceHighWaterMarkToLatestAsync" && x.GetParameters().Length == 4)
            .Should().ContainSingle("the per-database compare-and-set form (JasperFx.Events 2.92, Marten 9.52)");
    }

    /// <summary>
    /// DB-0-fix-2, B1: a tenant correction reaches the tenant's whole database unless that database is
    /// exclusively the tenant's - and <c>DatabaseReach.IsExclusivelyTenantsAsync</c> decides that from these
    /// members.
    /// </summary>
    /// <remarks>
    /// <c>IDatabase.TenantIds</c> is the list every tenancy fills for a database (<c>ForTenants</c>, the
    /// master table, a shard's assignments); <c>ITenancy.Default</c> is where untenanted writes land;
    /// <c>DatabaseId.Identity</c> is how two <c>MartenDatabase</c> objects over one physical database are
    /// told to be one. <c>ShardName.TryParse</c> and <c>ShardName.TenantId</c> are what say whether an
    /// agent is one tenant's (<c>DatabaseReach.TenantOfShard</c>).
    /// </remarks>
    [Fact]
    public void What_decides_whether_a_database_is_exclusively_one_tenants_is_there()
    {
        RequireProperty(typeof(IMartenDatabase), "TenantIds").PropertyType.Should().Be<List<string>>();
        RequireProperty(typeof(IMartenDatabase), "Id").PropertyType.Should().Be<DatabaseId>();
        RequireProperty(typeof(DatabaseId), "Server").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DatabaseId), "Name").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ITenancy), "Default").PropertyType.Should().Be<Tenant>();
        RequireProperty(typeof(ITenancy), "Cardinality").PropertyType.Should().Be<DatabaseCardinality>();

        ShardName.TryParse("Orders:All:acme", out ShardName? tenanted).Should().BeTrue();
        tenanted!.TenantId.Should().Be("acme");
        ShardName.TryParse("Orders:All", out ShardName? global).Should().BeTrue();
        global!.TenantId.Should().BeNull("a store-global shard processes every tenant's events");
    }

    /// <summary>
    /// DB-0-fix-2, F2 and F3: the two coordinators Marten ships, and the two tenancies whose
    /// <c>Default</c> is a <c>NotSupportedException</c> whatever their database count.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read at tag <c>V9.31.0</c>: <c>ProjectionCoordinator.DaemonForMainDatabase()</c> is
    /// <c>findDaemonForDatabase(Store.Tenancy.Default.Database)</c>, <c>DaemonForDatabase(id)</c> is
    /// <c>findDaemonForDatabase(await Store.Storage.FindOrCreateDatabase(id))</c>, and
    /// <c>AllDaemonsAsync()</c> is <c>Store.Storage.AllDatabases()</c> through the same cache, keyed on
    /// <c>IDatabase.Identifier</c>; <c>ExplicitProjectionCoordinator</c> (what
    /// <c>MartenDaemonModeIsSolo()</c> registers) has the same three bodies. So on Marten's own
    /// coordinator the studio matches the set by tracker (<c>DaemonAccessor.IsMartensOwn</c>) and never
    /// asks the lookup that goes through <c>FindOrCreateDatabase</c> - on <c>ShardedTenancy</c> that call
    /// corrects the id with <c>TenantIdStyle</c> before it looks in its pool, and provisions a tenant for a
    /// pool id it then misses.
    /// </para>
    /// <para>
    /// Neither tenancy is connected to here: both take their data source lazily.
    /// </para>
    /// </remarks>
    [Fact]
    public void Martens_own_coordinators_and_the_tenancies_with_no_default_are_what_the_accessor_expects()
    {
        typeof(MartenCoordinator).IsAssignableFrom(typeof(MartensCoordinator)).Should().BeTrue();
        typeof(MartenCoordinator).IsAssignableFrom(typeof(MartensExplicitCoordinator)).Should().BeTrue();
        typeof(global::Marten.Events.Daemon.Coordination.ProjectionCoordinator<>).BaseType
            .Should().Be<MartensCoordinator>("an ancillary store's coordinator is Marten's own too");
        typeof(global::Marten.Events.Daemon.Coordination.ExplicitProjectionCoordinator<>).BaseType
            .Should().Be<MartensExplicitCoordinator>();

        var registered = new ServiceCollection();
        registered.AddMarten(x => x.Connection(DummyConnectionString)).AddAsyncDaemon(DaemonMode.Solo);
        registered.Should().Contain(
            x => x.ServiceType == typeof(MartenCoordinator) && x.ImplementationType == typeof(MartensCoordinator),
            "AddAsyncDaemon registers Marten's own coordinator");

        var masterTable = new StoreOptions();
        masterTable.MultiTenantedDatabasesWithMasterDatabaseTable(DummyConnectionString, "tenants");
        masterTable.Tenancy.Cardinality.Should().Be(DatabaseCardinality.DynamicMultiple);
        FluentActions.Invoking(() => masterTable.Tenancy.Default).Should().Throw<NotSupportedException>(
            "so DaemonForMainDatabase throws on a master-table store with one tenant database as surely as with ten");

        var sharded = new StoreOptions();
        sharded.MultiTenantedWithShardedDatabases(x => x.ConnectionString = DummyConnectionString);
        sharded.Tenancy.Cardinality.Should().Be(DatabaseCardinality.DynamicMultiple);
        FluentActions.Invoking(() => sharded.Tenancy.Default).Should().Throw<NotSupportedException>();
    }

    /// <summary>
    /// H8-fix B1 and F3: what <c>HeldDatabases</c> lists a dynamic tenancy's databases with, so that neither the
    /// health export nor a sweep is ever the call that makes a tenancy apply, seed, query or create anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read at tags <c>V9.39.0</c> and <c>V9.50.2</c>. <c>Storage.AllDatabases()</c> is <c>Tenancy.BuildDatabases()</c>:
    /// on <c>MasterTableTenancy</c> and <c>ShardedTenancy</c> that applies the lookup tables' schema under the host's
    /// <c>AutoCreate</c> on the first call, upserts the seed rows, and reads the whole master table on every call;
    /// on <c>SingleServerMultiTenancy</c> it runs <c>CREATE DATABASE</c> for every configured tenant missing one.
    /// </para>
    /// <para>
    /// So the held databases are read instead. <c>ITenantedSource&lt;string&gt;.AllActive()</c> is the tenancy's own
    /// cache, from memory, and <c>ITenancy.TryFindDatabase(id)</c> (#5400, "for diagnostics and monitoring reads
    /// that must not change what exists") answers a key of that cache from the cache - it reaches the master table
    /// only on a miss. It must be <em>declared</em> by both tenancies: the interface's default body is
    /// <c>FindOrCreateDatabase</c>, which provisions. A single-server tenancy is Weasel's
    /// <c>SingleServerDatabaseCollection&lt;MartenDatabase&gt;</c>, whose own <c>AllDatabases()</c> is what it has
    /// built, from memory. None of these connect: the tenancies below are built over a refused address.
    /// </para>
    /// </remarks>
    [Fact]
    public void A_dynamic_tenancy_says_what_it_holds_without_building_anything()
    {
        RequireMethod(typeof(ITenancy), "TryFindDatabase", typeof(string)).ReturnType.Should().Be<ValueTask<IMartenDatabase>>();
        RequireMethod(typeof(ITenantedSource<string>), "AllActive").ReturnType.Should().Be<IReadOnlyList<string>>();

        foreach (Type dynamic in new[] { typeof(MasterTableTenancy), typeof(ShardedTenancy) })
        {
            typeof(ITenantedSource<string>).IsAssignableFrom(dynamic).Should().BeTrue("{0} names what it holds", dynamic.Name);
            dynamic.GetMethod("TryFindDatabase", BindingFlags.Public | BindingFlags.Instance, [typeof(string)])
                .Should().NotBeNull("{0} must declare its own read-only lookup, or ITenancy's default provisions", dynamic.Name)
                .And.Subject.As<MethodInfo>().DeclaringType.Should().Be(dynamic);
        }

        var masterTable = new StoreOptions();
        masterTable.MultiTenantedDatabasesWithMasterDatabaseTable(DummyConnectionString, "tenants");
        ((ITenantedSource<string>) masterTable.Tenancy).AllActive().Should().BeEmpty("a tenancy nothing has asked holds nothing");

        var singleServer = new StoreOptions();
        singleServer.MultiTenantedWithSingleServer(DummyConnectionString, static x => x.WithTenants("a", "b"));
        singleServer.Tenancy.Should().BeAssignableTo<Weasel.Postgresql.Migrations.SingleServerDatabaseCollection<MartenDatabase>>()
            .Which.AllDatabases().Should().BeEmpty("nothing has been built, and asking what has is not building it");
    }

    // --------------------------------------------------------------------------------------------
    // The async daemon
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void IProjectionDaemon_exposes_every_control_the_projections_screen_offers()
    {
        var daemon = typeof(IProjectionDaemon);

        RequireMethod(daemon, "StartAllAsync").ReturnType.Should().Be<Task>();
        RequireMethod(daemon, "StopAllAsync").ReturnType.Should().Be<Task>();
        RequireMethod(daemon, "StartAgentAsync", typeof(string), typeof(CancellationToken));
        RequireMethod(daemon, "StartAgentAsync", typeof(ShardName), typeof(CancellationToken));
        RequireMethod(daemon, "StopAgentAsync", typeof(string), typeof(Exception));
        RequireMethod(daemon, "StopAgentAsync", typeof(ShardName), typeof(Exception));
        RequireMethod(daemon, "CurrentAgents").ReturnType.Should().Be<IReadOnlyList<ISubscriptionAgent>>();
        RequireProperty(daemon, "Tracker").PropertyType.Should().Be<ShardStateTracker>();
        RequireProperty(daemon, "IsRunning").PropertyType.Should().Be<bool>();
        RequireMethod(daemon, "HasAnyPaused").ReturnType.Should().Be<bool>();
        RequireMethod(daemon, "EjectPausedShard", typeof(string));

        // Three parameters, not two: pausing names the projection AND the tenant.
        RequireMethod(daemon, "PauseShardAsync", typeof(string), typeof(string), typeof(CancellationToken));

        // The rewind the dead-letter screen offers. sequenceFloor and timestamp are optional and the
        // CancellationToken sits in the middle rather than last, so it cannot be passed positionally last.
        RequireMethod(daemon, "RewindSubscriptionAsync",
            typeof(string), typeof(CancellationToken), typeof(long?), typeof(DateTimeOffset?));
        RequireMethod(daemon, "RestartHighWaterAgentAsync", typeof(CancellationToken));

        // Eight RebuildProjectionAsync overloads - by name, by type and by view, each with and without a
        // shard timeout, plus two tenant-scoped ones. The studio drives the string-named ones, so a
        // rebuild can be started from a projection name read straight off the screen.
        RequireMethod(daemon, "RebuildProjectionAsync", typeof(string), typeof(CancellationToken));
        RequireMethod(daemon, "RebuildProjectionAsync", typeof(string), typeof(string), typeof(CancellationToken));
        RequireMethod(daemon, "RebuildProjectionAsync", typeof(string), typeof(TimeSpan), typeof(CancellationToken));
        RequireMethod(daemon, "RebuildProjectionAsync",
            typeof(string), typeof(string), typeof(TimeSpan), typeof(CancellationToken));
        daemon.GetMethods(MemberFlags).Count(x => x.Name == "RebuildProjectionAsync").Should().Be(8);
    }

    /// <summary>U15: which coordinator type to resolve, and when it is registered at all.</summary>
    /// <remarks>
    /// All four candidate types exist. <c>Marten.Events.Daemon.Coordination.IProjectionCoordinator</c>
    /// <em>derives from</em> <c>JasperFx.Events.Daemon.IProjectionCoordinator</c>, so either one resolves
    /// the main store's daemon; the studio asks for the Marten one, as the plan preferred. Both are
    /// registered only by <c>AddAsyncDaemon</c> - their absence is precisely the studio's
    /// "not hosted in this process", and it is a value, not an error.
    /// </remarks>
    [Fact]
    public void The_coordinator_interfaces_agree_and_only_AddAsyncDaemon_registers_them()
    {
        typeof(JasperFxCoordinator).IsAssignableFrom(typeof(MartenCoordinator)).Should().BeTrue();

        foreach (var coordinator in new[] { typeof(MartenCoordinator), typeof(JasperFxCoordinator) })
        {
            RequireMethod(coordinator, "DaemonForMainDatabase").ReturnType.Should().Be<IProjectionDaemon>();
            RequireMethod(coordinator, "DaemonForDatabase", typeof(string))
                .ReturnType.Should().Be<ValueTask<IProjectionDaemon>>();
        }

        // Descriptors only. Nothing is built and no connection is opened, so the dummy connection string
        // is never used - building the provider would compile the store and reach for Postgres.
        var withDaemon = new ServiceCollection();
        withDaemon.AddMarten(x => x.Connection(DummyConnectionString)).AddAsyncDaemon(DaemonMode.Solo);

        withDaemon.Should().Contain(x => x.ServiceType == typeof(MartenCoordinator));
        withDaemon.Should().Contain(x => x.ServiceType == typeof(JasperFxCoordinator));

        var withoutDaemon = new ServiceCollection();
        withoutDaemon.AddMarten(x => x.Connection(DummyConnectionString));

        withoutDaemon.Should().NotContain(x => x.ServiceType == typeof(MartenCoordinator),
            "no AddAsyncDaemon means no coordinator, which is DaemonHosting.NotHostedInThisProcess");
        withoutDaemon.Should().NotContain(x => x.ServiceType == typeof(JasperFxCoordinator));
    }

    /// <summary>
    /// P5-fix-2: the only two controls that survive the coordinator, and the interval that undoes the
    /// others.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>IProjectionDaemon.StopAllAsync()</c> and <c>StopAgentAsync()</c> do stop things, and the
    /// coordinator starts them again at its next leadership poll - <c>ProjectionCoordinatorBase</c>'s
    /// loop starts every shard of every set it holds the lock for that is missing from
    /// <c>daemon.CurrentAgents()</c>, and <c>JasperFxAsyncDaemon.StopAgentAsync</c> is what removes it
    /// from that map. <c>PauseAsync()</c> is the one that holds, because it stops the loop first.
    /// </para>
    /// <para>
    /// The interval it holds against is <c>DaemonSettings.LeadershipPollingTime</c>, an <c>int</c> of
    /// <em>milliseconds</em>. Getting at it is the awkward part, and this fact pins the route: neither
    /// <c>IReadOnlyStoreOptions</c> (no <c>Projections</c> member at all - the plan named
    /// <c>store.Options.Projections</c>, which does not exist on what <c>IDocumentStore.Options</c>
    /// hands out) nor <c>IReadOnlyDaemonSettings</c> exposes it. What does is the object identity:
    /// <c>IReadOnlyEventStoreOptions.Daemon</c> <em>is</em> the store's <c>ProjectionOptions</c>, and
    /// <c>ProjectionOptions</c> derives from <c>DaemonSettings</c>. So the studio pattern-matches, and
    /// this is the test that fails if that ever stops being true.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_coordinator_pauses_and_resumes_and_its_polling_interval_is_reachable_from_the_store()
    {
        foreach (var coordinator in new[] { typeof(MartenCoordinator), typeof(JasperFxCoordinator) })
        {
            RequireMethod(coordinator, "PauseAsync").ReturnType.Should().Be<Task>();
            RequireMethod(coordinator, "ResumeAsync").ReturnType.Should().Be<Task>();
        }

        // Milliseconds, and an int - not a TimeSpan.
        RequireProperty(typeof(DaemonSettings), "LeadershipPollingTime").PropertyType.Should().Be<int>();
        new DaemonSettings().LeadershipPollingTime.Should().Be(5000, "the documented default");

        // And the interval the same loop uses instead while any resolved daemon has a paused agent:
        // ProjectionCoordinatorBase ends each pass with Task.Delay(agentPauseTime) rather than the
        // leadership interval whenever ResolvedDaemons().Any(x => x.HasAnyPaused()). A TimeSpan where
        // the other is an int of milliseconds, and five times shorter by default - which is why the
        // studio's refusal hint quotes the smaller of the two.
        RequireProperty(typeof(DaemonSettings), "AgentPauseTime").PropertyType.Should().Be<TimeSpan>();
        new DaemonSettings().AgentPauseTime.Should().Be(TimeSpan.FromSeconds(1), "the documented default");

        // The two members the plan reached for, neither of which exists.
        typeof(IReadOnlyStoreOptions).GetProperty("Projections").Should().BeNull(
            "IDocumentStore.Options is IReadOnlyStoreOptions, which has no Projections member");
        typeof(IReadOnlyDaemonSettings).GetProperty("LeadershipPollingTime").Should().BeNull(
            "IReadOnlyDaemonSettings does not surface it either, which is why the studio pattern-matches");

        // The route that does work, asserted as the type relationship and then as the object identity.
        RequireProperty(typeof(StoreOptions), "Projections").PropertyType.Should().Be<ProjectionOptions>();
        typeof(DaemonSettings).IsAssignableFrom(typeof(ProjectionOptions)).Should().BeTrue(
            "ProjectionOptions : ProjectionGraph<,,> : DaemonSettings");

        // DocumentStore.For never opens a connection (see SqlTestStore), so a real store is cheap here
        // and is the only thing that can prove the identity rather than the inheritance.
        using IDocumentStore store = DocumentStore.For(x =>
        {
            x.Connection(DummyConnectionString);
            x.Projections.LeadershipPollingTime = 1234;
        });

        IReadOnlyDaemonSettings daemon = store.Options.Events.Daemon;

        daemon.Should().BeOfType<ProjectionOptions>(
            "IReadOnlyEventStoreOptions.Daemon is implemented as the store's own ProjectionOptions");
        ((DaemonSettings)daemon).LeadershipPollingTime.Should().Be(1234);
    }

    /// <summary>
    /// DB-0: the two facts the daemon card's log hygiene reads off a store without asking a coordinator -
    /// whether an external system runs its projections, and whether it has any async work at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>DaemonMode.ExternallyManaged</c> is in the JasperFx.Events Marten 9.31 brings (2.60.0), reached
    /// from a store through <c>IReadOnlyDaemonSettings.AsyncMode</c>. Wolverine's managed event-subscription
    /// distribution sets it and registers a coordinator whose <c>DaemonForMainDatabase()</c> and
    /// <c>DaemonForDatabase()</c> always throw <c>NotSupportedException</c> - so the studio reads the mode
    /// first and never asks. <c>AddAsyncDaemon(ExternallyManaged)</c> registers no coordinator of Marten's
    /// own (verified in <c>MartenServiceCollectionExtensions</c> at <c>V9.31.0</c>: only Solo and HotCold
    /// do), which is the second half of why the mode, and not a registration, is what decides.
    /// </para>
    /// <para>
    /// <c>ProjectionGraph.HasAnyAsyncProjections()</c> rather than <c>IReadOnlyEventStoreOptions.Projections()</c>:
    /// the latter is <c>Projections.All.OfType&lt;ISubscriptionSource&gt;()</c>, and a subscription added
    /// with <c>Events.Subscribe(...)</c> lives in a separate list it never reads. A store with a subscription
    /// and nothing else is a store with a daemon to host, and the card must not tell it otherwise.
    /// </para>
    /// </remarks>
    [Fact]
    public void ExternallyManaged_and_HasAnyAsyncProjections_are_readable_from_the_store()
    {
        Enum.GetNames<DaemonMode>().Should().Contain(
            ["Disabled", "Solo", "HotCold", "ExternallyManaged"],
            "the studio's DaemonHostingState.ExternallyManaged is keyed on the last one");

        RequireProperty(typeof(IReadOnlyDaemonSettings), "AsyncMode").PropertyType.Should().Be<DaemonMode>();
        RequireMethod(typeof(ProjectionOptions), "HasAnyAsyncProjections").ReturnType.Should().Be<bool>();

        // Marten registers its coordinator only for the two modes that host a daemon here.
        var external = new ServiceCollection();
        external.AddMarten(x => x.Connection(DummyConnectionString)).AddAsyncDaemon(DaemonMode.ExternallyManaged);
        external.Should().NotContain(x => x.ServiceType == typeof(MartenCoordinator),
            "an externally managed store's coordinator, when there is one, is the external system's");

        using (IDocumentStore store = DocumentStore.For(x =>
               {
                   x.Connection(DummyConnectionString);
                   x.Projections.AsyncMode = DaemonMode.ExternallyManaged;
               }))
        {
            store.Options.Events.Daemon.AsyncMode.Should().Be(DaemonMode.ExternallyManaged);
            ((ProjectionOptions) store.Options.Events.Daemon).HasAnyAsyncProjections().Should().BeFalse();
        }

        using (IDocumentStore store = DocumentStore.For(x =>
               {
                   x.Connection(DummyConnectionString);
                   x.Events.Subscribe(new SurfaceSubscription());
               }))
        {
            store.Options.Events.Projections().Should().BeEmpty(
                "Projections() never lists a subscription, which is why the studio does not ask it");
            ((ProjectionOptions) store.Options.Events.Daemon).HasAnyAsyncProjections().Should().BeTrue(
                "a subscription is async work, and HasAnyAsyncProjections() counts it");
        }
    }

    /// <summary>A subscription that does nothing, so a store can have one and nothing else.</summary>
    private sealed class SurfaceSubscription : global::Marten.Subscriptions.SubscriptionBase
    {
        public override Task<IChangeListener> ProcessEventsAsync(
            EventRange page,
            ISubscriptionController controller,
            IDocumentOperations operations,
            CancellationToken cancellationToken) =>
            Task.FromResult(NullChangeListener.Instance);
    }

    /// <summary>
    /// P5-fix-2: which progression names are Marten's bookkeeping rather than a projection's shard.
    /// </summary>
    /// <remarks>
    /// <c>ShardName</c> composes every real identity with at least one colon and hard-codes the
    /// high-water forms to <c>HighWaterMark</c> and <c>HighWaterMark:{tenant}</c>; the other two
    /// bookkeeping rows are <c>HighWaterStatisticsDetector</c>'s two internal <c>ProgressionName</c>
    /// constants, which is why they are spelled out here rather than referenced.
    /// </remarks>
    [Fact]
    public void ShardName_identities_tell_a_bookkeeping_row_from_a_real_shard()
    {
        ShardName.HighWaterMarkFor().Identity.Should().Be("HighWaterMark");
        ShardName.HighWaterMarkFor().IsHighWaterMark.Should().BeTrue();
        ShardName.HighWaterMarkFor("acme").Identity.Should().Be("HighWaterMark:acme");

        // Every real shard identity carries a colon, in all three grammars.
        ShardName.Compose("DailySales").Identity.Should().Be("DailySales:All");
        ShardName.Compose("DailySales", "All", "acme").Identity.Should().Be("DailySales:All:acme");
        ShardName.Compose("DailySales", "All", null, 2).Identity.Should().Be("DailySales:V2:All");

        // And the two statistics rows, whose ProgressionName constants are internal to Marten. Spelled
        // out because a rename there has to fail here rather than silently reintroduce a fake projection
        // that is permanently behind by the high-water detection gap.
        var detector = typeof(IDocumentStore).Assembly
            .GetType("Marten.Events.Daemon.HighWater.HighWaterAllocationFence");
        var stuck = typeof(IDocumentStore).Assembly
            .GetType("Marten.Events.Daemon.HighWater.HighWaterStuckGap");

        detector.Should().NotBeNull();
        stuck.Should().NotBeNull();
        detector!.GetField("ProgressionName")!.GetRawConstantValue().Should().Be("HighWaterAllocationFence");
        stuck!.GetField("ProgressionName")!.GetRawConstantValue().Should().Be("HighWaterStuckGap");
    }

    /// <summary>
    /// Store discovery (plan §4.2): does <c>AddMartenStore&lt;T&gt;</c> register the marker interface?
    /// </summary>
    /// <remarks>
    /// <b>Yes.</b> The marker interface itself is a singleton registration, so scanning the
    /// <c>IServiceCollection</c> for descriptors whose <c>ServiceType</c> is assignable to
    /// <c>IDocumentStore</c> finds the default store (registered as <c>IDocumentStore</c>) and every
    /// ancillary one (registered as its own marker), which is exactly what the registry needs. An
    /// ancillary store's daemon coordinator is the <em>generic</em> one: <c>AddMartenStore</c> adds no
    /// non-generic coordinator registration at all, so asking for the non-generic interface on behalf of
    /// an ancillary store would quietly hand back the main store's daemon or nothing.
    /// </remarks>
    [Fact]
    public void AddMartenStore_registers_the_marker_interface_and_only_a_generic_coordinator()
    {
        var services = new ServiceCollection();
        services.AddMartenStore<ISampleAncillaryStore>(x => x.Connection(DummyConnectionString))
            .AddAsyncDaemon(DaemonMode.Solo);

        services.Should().Contain(x => x.ServiceType == typeof(ISampleAncillaryStore));
        services.Should().NotContain(x => x.ServiceType == typeof(IDocumentStore),
            "an ancillary store is reachable only through its own marker interface");

        var genericCoordinator = typeof(global::Marten.Events.Daemon.Coordination.IProjectionCoordinator<>)
            .MakeGenericType(typeof(ISampleAncillaryStore));

        services.Should().Contain(x => x.ServiceType == genericCoordinator);
        services.Should().NotContain(x => x.ServiceType == typeof(MartenCoordinator),
            "AddMartenStore never registers the non-generic coordinator");

        // And the default store really is registered under IDocumentStore, which is what the scan keys on.
        var defaultStore = new ServiceCollection();
        defaultStore.AddMarten(x => x.Connection(DummyConnectionString));

        defaultStore.Should().Contain(x => x.ServiceType == typeof(IDocumentStore));
        typeof(IDocumentStore).IsAssignableFrom(typeof(ISampleAncillaryStore)).Should().BeTrue();
    }

    // --------------------------------------------------------------------------------------------
    // Sessions, writes and serialization
    // --------------------------------------------------------------------------------------------

    /// <summary>U6: opening a session against a chosen database or tenant.</summary>
    /// <remarks>
    /// The type is <c>Marten.Services.SessionOptions</c>, not <c>Marten.SessionOptions</c>, and
    /// <c>ForDatabase</c> is a <b>static factory</b>, not an instance builder. There is no
    /// <c>ForTenant</c>: the tenant is the settable <c>TenantId</c> property, or the second argument of
    /// <c>ForDatabase(string tenantId, IMartenDatabase database)</c>. Because the overload takes a
    /// resolved <c>IMartenDatabase</c> rather than a name, the studio can write to a non-default database
    /// in a <c>StaticMultiple</c> store <b>without</b> ever passing a browser-supplied string to
    /// <c>FindOrCreateDatabase</c> - so the plan's "refuse with a message" fallback is not needed.
    /// </remarks>
    [Fact]
    public void SessionOptions_can_select_a_database_and_a_tenant()
    {
        typeof(SessionOptions).FullName.Should().Be("Marten.Services.SessionOptions",
            "the plan called it Marten.SessionOptions");

        var forDatabase = RequireMethod(typeof(SessionOptions), "ForDatabase", typeof(IMartenDatabase));
        forDatabase.ReturnType.Should().Be<SessionOptions>();
        forDatabase.IsStatic.Should().BeTrue("ForDatabase is a static factory, not an instance builder");

        RequireMethod(typeof(SessionOptions), "ForDatabase", typeof(string), typeof(IMartenDatabase))
            .ReturnType.Should().Be<SessionOptions>();
        RequireProperty(typeof(SessionOptions), "TenantId").CanWrite.Should().BeTrue();
        RequireProperty(typeof(SessionOptions), "AllowAnyTenant").PropertyType.Should().Be<bool>();
        RequireProperty(typeof(SessionOptions), "Timeout").PropertyType.Should().Be<int?>();

        typeof(SessionOptions).GetMethod("ForTenant", MemberFlags).Should().BeNull(
            "there is no ForTenant; the tenant is the TenantId property or the two-argument ForDatabase");
    }

    [Fact]
    public void The_write_path_is_the_untyped_object_pair_on_IDocumentOperations()
    {
        RequireMethod(typeof(IDocumentOperations), "StoreObjects", typeof(IEnumerable<object>))
            .ReturnType.Should().Be(typeof(void));
        RequireMethod(typeof(IDocumentOperations), "DeleteObjects", typeof(IEnumerable<object>))
            .ReturnType.Should().Be(typeof(void));
        RequireMethod(typeof(IDocumentSession), "SaveChangesAsync", typeof(CancellationToken))
            .ReturnType.Should().Be<Task>();
    }

    /// <summary>
    /// The serializer the studio must round-trip through. There is <b>no</b> <c>FromJson(Type, string)</c>:
    /// deserializing a raw document means handing the serializer a <see cref="Stream"/> (or the open
    /// <c>DbDataReader</c>), which is why the write path in plan §4.4 reads through a stream.
    /// </summary>
    [Fact]
    public void ISerializer_deserializes_from_a_stream_and_never_from_a_string()
    {
        RequireMethod(typeof(ISerializer), "ToJson", typeof(object)).ReturnType.Should().Be<string>();
        RequireMethod(typeof(ISerializer), "FromJson", typeof(Type), typeof(Stream))
            .ReturnType.Should().Be<object>();
        RequireMethod(typeof(ISerializer), "FromJsonAsync", typeof(Type), typeof(Stream), typeof(CancellationToken))
            .ReturnType.Should().Be<ValueTask<object>>();

        // Marten 10 adds FromJson(Type, string) as a default interface member over the stream overloads (migration guide, "ISerializer");
        // the studio still deserializes through a MemoryStream, which every serializer implements directly, and never calls the default.
        AllMethods(typeof(ISerializer)).Where(x => x.Name == "FromJson").Should().Contain(x => Matches(x, new[] { typeof(Type), typeof(Stream) }));
    }

    /// <summary>U7: the <c>IJsonLoader</c> overload set behind <c>IQuerySession.Json</c>.</summary>
    /// <remarks>
    /// Five <c>FindByIdAsync&lt;T&gt;</c> overloads - <c>object</c>, <c>string</c>, <c>int</c>,
    /// <c>long</c>, <c>Guid</c> - all returning <c>Task&lt;string&gt;</c>, plus five matching
    /// <c>StreamById&lt;T&gt;</c>. Every one of them is generic in the document type, so the studio - which
    /// only ever knows a runtime <c>Type</c> - cannot call them without reflection. That is the reason
    /// plan §4.4 reads documents with its own <c>data::text</c> SQL instead of through this seam.
    /// </remarks>
    [Fact]
    public void IJsonLoader_is_generic_in_the_document_type_on_every_overload()
    {
        var overloads = AllMethods(typeof(IJsonLoader)).Where(x => x.Name == "FindByIdAsync").ToArray();

        overloads.Should().HaveCount(5);
        overloads.Should().OnlyContain(x => x.IsGenericMethodDefinition);
        overloads.Should().OnlyContain(x => x.ReturnType == typeof(Task<string>));
        overloads.Select(x => x.GetParameters()[0].ParameterType)
            .Should().BeEquivalentTo(new[] { typeof(object), typeof(string), typeof(int), typeof(long), typeof(Guid) });

        RequireProperty(typeof(IQuerySession), "Json").PropertyType.Should().Be<IJsonLoader>();
    }

    // --------------------------------------------------------------------------------------------
    // Events
    // --------------------------------------------------------------------------------------------

    [Fact]
    public void The_event_session_surface_covers_streams_the_feed_and_time_travel()
    {
        RequireProperty(typeof(IQuerySession), "Events").PropertyType.Should().Be<MartenQueryEventStore>();

        RequireMethod(typeof(MartenQueryEventStore), "FetchStreamAsync",
            typeof(Guid), typeof(long), typeof(DateTimeOffset?), typeof(long), typeof(CancellationToken));
        RequireMethod(typeof(MartenQueryEventStore), "FetchStreamAsync",
            typeof(string), typeof(long), typeof(DateTimeOffset?), typeof(long), typeof(CancellationToken));
        RequireMethod(typeof(MartenQueryEventStore), "FetchStreamStateAsync", typeof(Guid), typeof(CancellationToken));
        RequireMethod(typeof(MartenQueryEventStore), "QueryAllRawEvents");

        // Time travel: the second parameter is the version the aggregate is replayed to. `null` in the
        // expected list is the generic `T state` parameter, which no typeof() can name.
        var aggregate = RequireMethod(typeof(MartenQueryEventStore), "AggregateStreamAsync",
            typeof(Guid), typeof(long), typeof(DateTimeOffset?), null, typeof(long), typeof(CancellationToken));

        aggregate.IsGenericMethodDefinition.Should().BeTrue();
        aggregate.GetParameters()[1].Name.Should().Be("version");

        // Archiving is queued on the session until SaveChangesAsync, not an immediate call - which is why
        // it returns void and needs no token.
        RequireMethod(typeof(MartenEventStoreOperations), "ArchiveStream", typeof(Guid))
            .ReturnType.Should().Be(typeof(void));
        RequireMethod(typeof(MartenEventStoreOperations), "ArchiveStream", typeof(string));
        RequireProperty(typeof(IDocumentSession), "Events").PropertyType.Should().Be<MartenEventStoreOperations>();
    }

    [Fact]
    public void DeadLetterEvent_and_ShardState_carry_the_columns_the_screens_show()
    {
        typeof(DeadLetterEvent).FullName.Should().Be("JasperFx.Events.Daemon.DeadLetterEvent");
        RequireProperty(typeof(DeadLetterEvent), "Id").PropertyType.Should().Be<Guid>();
        RequireProperty(typeof(DeadLetterEvent), "ProjectionName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DeadLetterEvent), "ShardName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DeadLetterEvent), "Timestamp").PropertyType.Should().Be<DateTimeOffset>();
        RequireProperty(typeof(DeadLetterEvent), "ExceptionMessage").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DeadLetterEvent), "ExceptionType").PropertyType.Should().Be<string>();
        RequireProperty(typeof(DeadLetterEvent), "EventSequence").PropertyType.Should().Be<long>();
        RequireProperty(typeof(DeadLetterEvent), "TenantId").PropertyType.Should().Be<string>();

        // ShardState is in JasperFx.Events.Projections, not .Daemon as the plan said; its tracker is.
        typeof(ShardState).FullName.Should().Be("JasperFx.Events.Projections.ShardState");
        RequireProperty(typeof(ShardState), "ShardName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ShardState), "Sequence").PropertyType.Should().Be<long>();
        RequireProperty(typeof(ShardState), "TenantId").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ShardState), "Action").PropertyType.Should().Be<ShardAction>();
        RequireProperty(typeof(ShardState), "LastAdvanced").PropertyType.Should().Be<DateTimeOffset?>();
        RequireProperty(typeof(ShardState), "AgentStatus").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ShardState), "PauseReason").PropertyType.Should().Be<string>();
        RequireProperty(typeof(ShardState), "Failure").PropertyType.Should().Be<ShardFailure>();
        RequireProperty(typeof(ShardState), "SkippedEventsCount").PropertyType.Should().Be<long?>();

        typeof(IObservable<ShardState>).IsAssignableFrom(typeof(ShardStateTracker)).Should().BeTrue(
            "the lazy per-database observer in plan §4.5 subscribes to the tracker directly");
    }

    /// <summary>
    /// D05 reads an agent of the daemon hosted here by its status, its failure, when it paused and where it stands, and a
    /// failure by the event it was attributed to (read at JasperFx V2.74.0 and V2.87.1). The coordinator restarts a paused
    /// agent as a new one, which reads Running with none of the failure, so <c>Position</c> - the last sequence the agent
    /// committed, 0 until its start is processed - is what tells a restarted shard short of its failure from one past it.
    /// </summary>
    [Fact]
    public void A_daemon_agent_says_where_it_stands_and_a_failure_names_its_event()
    {
        RequireProperty(typeof(ISubscriptionAgent), "Status").PropertyType.Should().Be<JasperFx.AgentStatus>();
        RequireProperty(typeof(ISubscriptionAgent), "Position").PropertyType.Should().Be<long>();
        RequireProperty(typeof(ISubscriptionAgent), "PausedTime").PropertyType.Should().Be<DateTimeOffset?>();
        RequireProperty(typeof(ISubscriptionAgent), "Failure").PropertyType.Should().Be<ShardFailure>();

        RequireProperty(typeof(ShardFailure), "Category").PropertyType.Should().Be<ShardFailureCategory>();
        RequireProperty(typeof(ShardFailure), "Event").PropertyType.Should().Be<EventFailureDetails>();
        RequireProperty(typeof(EventFailureDetails), "Sequence").PropertyType.Should().Be<long>();
        RequireProperty(typeof(EventFailureDetails), "EventTypeName").PropertyType.Should().Be<string>();
    }

    // --------------------------------------------------------------------------------------------
    // Diagnostics and LINQ
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// U10: since Marten 10 (#5729) <c>GetPostgresVersionAsync(CancellationToken)</c> is the only one: it returns a
    /// <c>Task&lt;System.Version&gt;</c> and the synchronous <c>GetPostgresVersion()</c> is gone. It still opens a
    /// connection, so the Overview tile has to call it off the render path like any other query rather than
    /// treating it as a cheap property read.
    /// </summary>
    [Fact]
    public void GetPostgresVersion_is_asynchronous()
    {
        RequireMethod(typeof(IDiagnostics), "GetPostgresVersionAsync", typeof(CancellationToken)).ReturnType.Should().Be<Task<Version>>();

        AllMethods(typeof(IDiagnostics)).Should().NotContain(x => x.Name == "GetPostgresVersion");
    }

    /// <summary>
    /// The LINQ helpers the Query screen shows. <c>ToJsonArrayAsync</c> does <b>not</b> exist: the member
    /// is <c>ToJsonArray</c>, which is already asynchronous (<c>Task&lt;string&gt;</c>) despite the name.
    /// There is no synchronous <c>Explain</c> either, only <c>ExplainAsync</c> - hard rule 10 in the small.
    /// </summary>
    [Fact]
    public void The_queryable_extensions_are_ToJsonArray_ExplainAsync_and_ToCommand()
    {
        var extensions = typeof(QueryableExtensions);

        extensions.Namespace.Should().Be("Marten");

        RequireMethod(extensions, "ToJsonArray").ReturnType.Should().Be<Task<string>>();
        extensions.GetMethod("ToJsonArrayAsync", MemberFlags).Should().BeNull(
            "the plan called it ToJsonArrayAsync; the real name is ToJsonArray and it already returns a Task");

        RequireMethod(extensions, "ExplainAsync");
        extensions.GetMethod("Explain", MemberFlags).Should().BeNull(
            "Marten 9 has no synchronous Explain");

        RequireMethod(extensions, "ToCommand").ReturnType.Should().Be<NpgsqlCommand>();
    }

    /// <summary>
    /// The one string-query overload that takes a runtime <see cref="Type"/> - which the studio no longer
    /// calls, and the pin is kept to record why.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every other <c>Query</c>/<c>QueryAsync</c> on <c>IQuerySession</c> is generic in the document type,
    /// and the studio only ever holds an <c>IDocumentType</c> - so without this member the Query screen
    /// would need <c>MakeGenericMethod</c> over a helper, which is what the plan assumed. It does not:
    /// <c>Marten.QuerySessionExtensions.QueryAsync(session, type, sql, token, parameters)</c> exists and
    /// returns <c>Task&lt;IReadOnlyList&lt;object&gt;&gt;</c>.
    /// </para>
    /// <para>
    /// <b>Mode A used it and no longer does (P6-fix).</b> The overload composes through
    /// <c>UserSuppliedQueryHandler</c> and <c>DocumentStorage.Apply</c>, which build
    /// <c>select … from &lt;table&gt; as d &lt;clause&gt;</c> and nothing else: <b>no tenant filter and no
    /// soft-delete filter</b>, because a user-supplied string query bypasses the LINQ pipeline that adds
    /// them. Proven live against Marten 9.35 on a conjoined, soft-deleted collection -
    /// <c>session("acme").QueryAsync(type, "where 1 = 1")</c> returned acme's live rows, acme's deleted
    /// rows and globex's rows together. The studio composes and runs its own statement instead; see
    /// <c>QuerySqlComposer</c>. The pin stays because this is the fact a future reader needs before
    /// reaching for the overload again.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_string_query_by_runtime_type_is_QuerySessionExtensions_QueryAsync()
    {
        var extensions = typeof(QuerySessionExtensions);

        extensions.Namespace.Should().Be("Marten");

        var method = RequireMethod(
            extensions,
            "QueryAsync",
            typeof(IQuerySession),
            typeof(Type),
            typeof(string),
            typeof(CancellationToken),
            typeof(object[]));

        method.IsStatic.Should().BeTrue("it is an extension method on IQuerySession");
        method.IsGenericMethod.Should().BeFalse("the studio only ever has a runtime Type");
        method.ReturnType.Should().Be<Task<IReadOnlyList<object>>>();
        method.GetParameters()[4].IsDefined(typeof(ParamArrayAttribute), inherit: false).Should().BeTrue();
    }

    // --------------------------------------------------------------------------------------------
    // Declared schema, without a connection (P7-fix)
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// The declared index surface <c>SchemaDeclarationReader</c> reads instead of calling
    /// <c>AllObjects()</c>.
    /// </summary>
    /// <remarks>
    /// AGENTS.md hard rule 14: <c>AllSchemaNames()</c> and <c>AllObjects()</c> run Weasel migrations
    /// through Marten's lazy <c>Sequences</c> feature, so a navigation that wanted the list of indexes
    /// created <c>mt_hilo</c> as a side effect. These members are in-memory object graphs and are the
    /// whole of what a read path is allowed to use. <c>Indexes</c> and <c>ForeignKeys</c> are
    /// <c>IList&lt;&gt;</c> rather than read-only collections, which is Marten's shape and not a
    /// suggestion that a reader may add to them.
    /// </remarks>
    [Fact]
    public void IDocumentType_declares_its_indexes_and_foreign_keys_in_memory()
    {
        var documentType = typeof(IDocumentType);

        RequireProperty(documentType, "Indexes").PropertyType
            .Should().Be<IList<Weasel.Postgresql.Tables.IndexDefinition>>();
        RequireProperty(documentType, "ForeignKeys").PropertyType
            .Should().Be<IList<Weasel.Postgresql.Tables.ForeignKey>>();
        RequireProperty(documentType, "TenancyStyle").PropertyType.Should().Be<TenancyStyle>();

        RequireMethod(documentType, "IndexesFor", typeof(string)).ReturnType
            .Should().Be<IEnumerable<DocumentIndex>>();
    }

    /// <summary>
    /// The four <c>DocumentMapping</c> members that decide which indexes and columns a table really has.
    /// </summary>
    /// <remarks>
    /// None of them is on <see cref="IDocumentType" />, so reading them means casting to the concrete
    /// public <see cref="DocumentMapping" /> - which AGENTS.md hard rule 10 already requires for
    /// <c>DeleteStyle</c>. <c>IgnoredIndexes</c> is the escape hatch a host uses to build an index out of
    /// band; an index on that list is one no migration will drop, which is the difference between advice
    /// that is true and advice that is alarming. <c>PrimaryKeyTenancyOrdering</c> decides whether a
    /// conjoined table gets a separate <c>tenant_id</c> index at all.
    /// </remarks>
    [Fact]
    public void DocumentMapping_carries_the_ignored_indexes_the_delete_style_and_the_tenancy_shape()
    {
        var mapping = typeof(DocumentMapping);

        mapping.IsPublic.Should().BeTrue("the studio has to cast IDocumentType to it");

        RequireProperty(mapping, "IgnoredIndexes").PropertyType.Should().Be<IList<string>>();
        RequireProperty(mapping, "DeleteStyle").PropertyType.Should().Be<DeleteStyle>();
        RequireProperty(mapping, "TenancyStyle").PropertyType.Should().Be<TenancyStyle>();
        RequireProperty(mapping, "PrimaryKeyTenancyOrdering").PropertyType
            .Should().Be<PrimaryKeyTenancyOrdering>();

        RequireMethod(mapping, "IgnoreIndex", typeof(string)).ReturnType.Should().Be(typeof(void));
    }

    /// <summary>
    /// <c>DocumentIndex</c>'s constructor, which is how the studio renders the DDL for a structural index
    /// Marten adds without declaring it on <c>IDocumentType.Indexes</c>.
    /// </summary>
    /// <remarks>
    /// <c>mt_doc_type</c> on a hierarchy, <c>mt_deleted</c> on a soft-deleted type and <c>tenant_id</c> on
    /// a conjoined one are added inside <c>Marten.Storage.DocumentTable</c>'s constructor, which is
    /// <c>internal</c> and builds a table by connecting to nothing - but only reachable by building the
    /// table. Constructing the same <see cref="DocumentIndex" /> the mapping would produce gives the
    /// identical name and DDL with no database and no internal type.
    /// </remarks>
    [Fact]
    public void DocumentIndex_is_constructible_from_a_mapping_and_columns()
    {
        var index = typeof(DocumentIndex);

        index.IsPublic.Should().BeTrue();
        index.Should().BeAssignableTo<Weasel.Postgresql.Tables.IndexDefinition>();

        var constructor = index.GetConstructor([typeof(DocumentMapping), typeof(string[])]);

        constructor.Should().NotBeNull("the studio builds the structural indexes DocumentTable would add");
        constructor!.GetParameters()[1].IsDefined(typeof(ParamArrayAttribute), inherit: false)
            .Should().BeTrue("the columns are a params array");
    }

    /// <summary>
    /// <c>IndexLastModified</c>, which is the fix line the index advisor offers for the one metadata
    /// column a host can index from <c>StoreOptions</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The advisor prints <c>options.Schema.For&lt;T&gt;().IndexLastModified();</c> beside a red sort
    /// verdict, and that string is only advice worth giving while the method exists. It is the whole
    /// reason the suggestion is not the raw <c>create index … on … (mt_last_modified desc)</c> DDL:
    /// <c>Index(x =&gt; …)</c> takes a member expression on the document and cannot name a metadata
    /// column, so the choice was between a declared call and hand-written DDL — and an index Marten's
    /// configuration does not ask for is dropped by the next <c>CreateOrUpdate</c> apply, which makes the
    /// DDL the worse of the two answers rather than merely the longer one.
    /// </para>
    /// <para>
    /// The optional <c>Action&lt;DocumentIndex&gt;</c> is part of the signature and is checked here so
    /// that the suggestion's no-argument form stays callable: a future overload that made it required
    /// would leave the studio printing a line that does not compile.
    /// </para>
    /// </remarks>
    [Fact]
    public void A_host_can_index_mt_last_modified_from_StoreOptions()
    {
        var expression = typeof(MartenRegistry.DocumentMappingExpression<SampleDocument>);
        var indexLastModified = RequireMethod(expression, "IndexLastModified", typeof(Action<DocumentIndex>));

        indexLastModified.ReturnType.Should().Be(expression);
        indexLastModified.GetParameters()[0].IsOptional
            .Should().BeTrue("the advisor prints the no-argument form");
    }

    /// <summary>
    /// A table carries its own ignored-index list, which is what the event-store tables hand back.
    /// </summary>
    [Fact]
    public void Weasel_Table_carries_its_ignored_indexes()
    {
        RequireProperty(typeof(Weasel.Postgresql.Tables.Table), "IgnoredIndexes").PropertyType
            .Should().BeAssignableTo<System.Collections.IEnumerable>();

        RequireProperty(typeof(Weasel.Postgresql.Tables.Table), "Indexes").PropertyType
            .Should().BeAssignableTo<System.Collections.IEnumerable>();
    }

    /// <summary>
    /// The event store declares its own schema objects, and its ignored indexes, without a connection.
    /// </summary>
    /// <remarks>
    /// <c>EventGraph</c> implements <c>Weasel.Core.Migrations.IFeatureSchema</c> in a partial file, and
    /// its <c>Objects</c> are built by constructors alone - <c>StreamsTable</c>, <c>EventsTable</c> and
    /// the progression tables. That is the event-store half of reading the declared schema off the
    /// options rather than off the database. <c>IReadOnlyEventStoreOptions.IgnoredIndexes</c> is the
    /// read side of <c>IEventStoreOptions.IgnoreIndex</c>, which a host calls to build an index itself.
    /// </remarks>
    [Fact]
    public void The_event_store_is_a_feature_schema_and_declares_its_ignored_indexes()
    {
        var eventGraph = MartenType("Marten.Events.EventGraph");

        eventGraph.Should().BeAssignableTo<Weasel.Core.Migrations.IFeatureSchema>(
            "the declared event-store objects are read off the options, never off the database");

        // Implemented explicitly, so the cast is the only way in: there is no EventGraph.Objects.
        eventGraph.GetProperty("Objects", MemberFlags).Should().BeNull(
            "EventGraph implements IFeatureSchema explicitly - read Objects through the interface");
        RequireProperty(typeof(Weasel.Core.Migrations.IFeatureSchema), "Objects").PropertyType
            .Should().Be<Weasel.Core.ISchemaObject[]>();

        RequireProperty(typeof(MartenReadOnlyEventStoreOptions), "IgnoredIndexes").PropertyType
            .Should().Be<IReadOnlyList<string>>();

        // Where the event tables live, which is what the studio's own progression and high-water reads
        // qualify their identifiers with. EventGraph is the concrete type and the interface is what
        // IDocumentStore.Options hands out, so both are pinned: the studio only ever has the interface.
        RequireProperty(eventGraph, "DatabaseSchemaName").PropertyType.Should().Be<string>();
        RequireProperty(typeof(MartenReadOnlyEventStoreOptions), "DatabaseSchemaName").PropertyType
            .Should().Be<string>();

        // And the one option that changes which statement the high-water read is: under per-tenant
        // partitioning the store-global mt_events_sequence is never advanced, so Marten - and the studio
        // after it - reads coalesce(max(seq_id), 0) from mt_events instead.
        RequireProperty(typeof(MartenReadOnlyEventStoreOptions), "UseTenantPartitionedEvents").PropertyType
            .Should().Be<bool>();

        // The other option that changes a statement, and the one the studio had wrong. It is on the
        // read-only interface - which is all IDocumentStore.Options hands out - so the studio can ask it
        // without touching StoreOptions. What it decides is whether Marten's ShardStateSelector hydrates
        // heartbeat / agent_status / pause_reason / running_on_node and the four failure_* columns at
        // all; the columns themselves are created unconditionally by EventProgressionTable (Marten 9.35,
        // #5309), so a store can have every one of them and be writing none. It defaults to false, which
        // is the case the studio has to get right rather than the exception.
        RequireProperty(typeof(MartenReadOnlyEventStoreOptions), "EnableExtendedProgressionTracking").PropertyType
            .Should().Be<bool>();

        // Marten 10 turns it on by default (migration guide, EnableExtendedProgressionTracking is on by default); RestoreV9Defaults() and an
        // explicit false put it back, so 'the table has the column' still never means 'something writes it'.
        new StoreOptions().Events.EnableExtendedProgressionTracking.Should().BeTrue("Marten 10 defaults it on");

        StoreOptions restored = new();
        restored.RestoreV9Defaults();
        restored.Events.EnableExtendedProgressionTracking.Should().BeFalse("RestoreV9Defaults() puts Marten 9's off back");

        RequireMethod(typeof(global::Marten.Events.IEventStoreOptions), "IgnoreIndex", typeof(string))
            .ReturnType.Should().Be<global::Marten.Events.IEventStoreOptions>();

        RequireMethod(typeof(MartenRegistry.DocumentMappingExpression<SampleDocument>), "IgnoreIndex", typeof(string))
            .ReturnType.Should().Be<MartenRegistry.DocumentMappingExpression<SampleDocument>>();
    }

    /// <summary>
    /// What a refused migration throws, and what it does <em>not</em> derive from.
    /// </summary>
    /// <remarks>
    /// A direct subclass of <see cref="Exception" /> - neither a <c>NpgsqlException</c> nor a
    /// <c>MartenCommandException</c> - so the apply path has to name it to tell "Weasel judged this
    /// migration invalid" apart from "the database refused the statement". Catching it by a base type
    /// that happens to work today is how the two get conflated.
    /// </remarks>
    [Fact]
    public void SchemaMigrationException_is_a_plain_Exception()
    {
        var exception = typeof(Weasel.Core.SchemaMigrationException);

        exception.BaseType.Should().Be<Exception>(
            "the apply path distinguishes a refused migration from a database error");
        exception.Namespace.Should().Be("Weasel.Core");
    }

    /// <summary>
    /// The tracker knows which database it belongs to, which is how a daemon is matched to a scope.
    /// </summary>
    /// <remarks>
    /// It holds <c>IDatabase.Identifier</c> - the coordinator's own identity - and not
    /// <c>DatabaseId.Identity</c>, which is derived from the connection string. Matching on the wrong one
    /// silently hands a multi-database store the main database's daemon (P5 review).
    /// </remarks>
    [Fact]
    public void ShardStateTracker_names_its_database()
    {
        RequireProperty(typeof(ShardStateTracker), "DatabaseIdentifier").PropertyType.Should().Be<string>();
    }

    // --------------------------------------------------------------------------------------------
    // The database browser (DB-1)
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>StoreOptions.Storage.ExtendedSchemaObjects</c> is how a host hands Marten tables, functions and
    /// sequences to manage - EF Core projection tables, PgVector - and the classifier reads it so they are
    /// never labelled "Other".
    /// </summary>
    /// <remarks>
    /// <b><c>IReadOnlyStoreOptions</c> has no <c>Storage</c></b> (verified at <c>V9.31.0</c>): the list is a
    /// plain public <c>List&lt;ISchemaObject&gt;</c> on <c>StorageFeatures</c>, reached through the concrete
    /// <c>StoreOptions</c> - Marten's only implementation - so the reader casts. Features added with
    /// <c>Storage.Add(IFeatureSchema)</c> are reachable only through <c>AllActiveFeatures</c>, which is
    /// internal and applies migrations (hard rule 14); the classifier knows those only by the <c>mt_</c>
    /// prefix, and this pins that the door stays shut rather than silently opening.
    /// </remarks>
    [Fact]
    public void ExtendedSchemaObjects_is_a_plain_list_on_the_concrete_StoreOptions_Storage()
    {
        typeof(IReadOnlyStoreOptions).GetProperty("Storage", MemberFlags).Should().BeNull(
            "the read-only interface has no Storage, which is why the reader casts to StoreOptions");
        typeof(IReadOnlyStoreOptions).IsAssignableFrom(typeof(StoreOptions)).Should().BeTrue();

        RequireProperty(typeof(StoreOptions), "Storage").PropertyType.Should().Be<StorageFeatures>();
        RequireProperty(typeof(StorageFeatures), "ExtendedSchemaObjects").PropertyType
            .Should().Be<List<Weasel.Core.ISchemaObject>>();

        new StoreOptions().Storage.ExtendedSchemaObjects.Should().BeEmpty();

        typeof(StorageFeatures).GetMethod("AllActiveFeatures", MemberFlags).Should().BeNull(
            "it is internal - a feature added with Storage.Add(IFeatureSchema) is known only by its mt_ name");
    }

    /// <summary>
    /// A document can point a foreign key at any table by name - the overload that makes an edge between
    /// a Marten document and a plain table, which the database browser's foreign-key lists show.
    /// </summary>
    /// <remarks>
    /// Verified at <c>V9.31.0</c>: <c>ForeignKey(Expression&lt;Func&lt;T, object&gt;&gt;, string schemaName,
    /// string tableName, string columnName, Action&lt;ForeignKey&gt;? foreignKeyConfiguration = null)</c>. It
    /// adds a duplicated field for the member and a plain Weasel <c>ForeignKey</c> named
    /// <c>{table}_{column}_fkey</c>; a null schema means the document's own.
    /// </remarks>
    [Fact]
    public void A_document_foreign_key_can_point_at_any_table_by_schema_table_and_column()
    {
        RequireMethod(
                typeof(MartenRegistry.DocumentMappingExpression<SampleDocument>),
                "ForeignKey",
                typeof(Expression<Func<SampleDocument, object>>),
                typeof(string),
                typeof(string),
                typeof(string),
                typeof(Action<ForeignKey>))
            .ReturnType.Should().Be<MartenRegistry.DocumentMappingExpression<SampleDocument>>();
    }

    /// <summary>
    /// The event store's own tables are types of the Marten assembly and a flat-table projection's table is
    /// a plain Weasel <c>Table</c> - which is exactly the test the reader uses to tell "event store" from
    /// "Marten-managed projection data".
    /// </summary>
    [Fact]
    public void The_event_stores_own_tables_are_Marten_types_and_a_projections_table_is_Weasels()
    {
        foreach (string name in new[]
                 {
                     "Marten.Events.Schema.StreamsTable", "Marten.Events.Schema.EventsTable",
                     "Marten.Events.Schema.EventProgressionTable", "Marten.Events.Schema.NaturalKeyTable",
                     "Marten.Events.Schema.EventTagTable", "Marten.Events.Schema.DcbTagVersionTable",
                 })
        {
            Type table = MartenType(name);

            table.Should().BeAssignableTo<Table>();
            table.Assembly.Should().BeSameAs(typeof(StoreOptions).Assembly);
        }

        RequireProperty(typeof(global::Marten.Events.Projections.Flattened.FlatTableProjection), "Table")
            .PropertyType.Should().Be<Table>();
        typeof(Table).Assembly.Should().NotBeSameAs(typeof(StoreOptions).Assembly);

        RequireProperty(typeof(global::Marten.Events.Projections.EventProjection), "SchemaObjects")
            .PropertyType.Should().Be<IList<Weasel.Core.ISchemaObject>>();
    }

    // --------------------------------------------------------------------------------------------
    // The compile-time half
    // --------------------------------------------------------------------------------------------

    /// <summary>Takes a delegate to <see cref="CompileOnlyAsync"/> without calling it.</summary>
    /// <remarks>
    /// The point is the <c>Func&lt;&gt;</c> conversion: it makes the method reachable, so no
    /// unused-member analyzer has to be suppressed and no <c>NoWarn</c> is added to the csproj, while the
    /// body is still never executed - it would need a live Postgres. Everything the body touches has
    /// already been checked by the compiler by the time this assembly exists at all.
    /// </remarks>
    [Fact]
    public void The_compile_only_probe_is_referenced_so_nothing_has_to_be_suppressed()
    {
        Func<IDocumentStore, CancellationToken, Task> probe = CompileOnlyAsync;

        probe.Should().NotBeNull();
        probe.Method.Name.Should().Be(nameof(CompileOnlyAsync));
    }

    /// <summary>
    /// Never invoked. Every line exists so the C# compiler verifies one signature the plan depends on.
    /// </summary>
    private static async Task CompileOnlyAsync(IDocumentStore store, CancellationToken token)
    {
        // --- store, options, document types ---------------------------------------------------------
        IReadOnlyStoreOptions options = store.Options;
        IMartenStorage storage = store.Storage;
        AdvancedOperations advanced = store.Advanced;
        IDiagnostics diagnostics = store.Diagnostics;

        Version postgresVersion = await diagnostics.GetPostgresVersionAsync(token);
        _ = postgresVersion.Major;

        IReadOnlyList<IDocumentType> documentTypes = options.AllKnownDocumentTypes();
        IDocumentType documentType = options.FindOrResolveDocumentType(typeof(SampleDocument));
        ISerializer serializer = options.Serializer();
        IDocumentSchemaResolver schemaResolver = options.Schema;
        TenantIdStyle tenantIdStyle = options.TenantIdStyle;
        _ = (documentTypes.Count, options.DatabaseSchemaName, tenantIdStyle, schemaResolver);

        Weasel.Core.DbObjectName tableName = documentType.TableName;
        _ = (tableName.Schema, tableName.Name, tableName.QualifiedName);
        _ = (documentType.DocumentType, documentType.IdType, documentType.Alias, documentType.DatabaseSchemaName);
        _ = (documentType.Root, documentType.UseOptimisticConcurrency, documentType.TenancyStyle);
        _ = (documentType.IdStrategy, documentType.IdMember, documentType.SubClasses, documentType.Indexes);
        _ = (documentType.ForeignKeys, documentType.IsHierarchy());
        _ = documentType.AliasFor(typeof(SampleDocument));
        _ = documentType.TypeFor("sample_document");

        // --- the database browser's classifier (DB-1) -------------------------------------------------
        List<Weasel.Core.ISchemaObject> extended = ((StoreOptions) options).Storage.ExtendedSchemaObjects;
        _ = extended.Count;

        MartenRegistry.DocumentMappingExpression<SampleDocument> pointing = new StoreOptions().Schema
            .For<SampleDocument>()
            .ForeignKey(x => x.Id, "quartz", "qrtz_job_details", "job_id", static key => _ = key.Name);
        _ = pointing;

        DocumentMetadataCollection metadata = documentType.Metadata;
        MetadataColumn[] everyMetadataColumn =
        [
            metadata.IsSoftDeleted, metadata.SoftDeletedAt, metadata.Version, metadata.Revision,
            metadata.LastModified, metadata.CreatedAt, metadata.TenantId, metadata.DotNetType,
            metadata.DocumentType, metadata.CausationId, metadata.CorrelationId, metadata.LastModifiedBy,
            metadata.Headers,
        ];
        foreach (MetadataColumn column in everyMetadataColumn)
        {
            _ = (column.Enabled, column.Name);
        }

        foreach (DuplicatedField duplicated in documentType.DuplicatedFields)
        {
            _ = (duplicated.ColumnName, duplicated.MemberName, duplicated.PgType, duplicated.DbType,
                duplicated.OnlyForSearching);
        }

        // --- event store configuration ----------------------------------------------------------------
        MartenReadOnlyEventStoreOptions events = options.Events;
        IReadOnlyList<ISubscriptionSource> projections = events.Projections();
        IReadOnlyList<IEventType> eventTypes = events.AllKnownEventTypes();
        _ = (events.StreamIdentity, events.TenancyStyle, events.DatabaseSchemaName, events.AppendMode, events.Daemon);

        // DB-0: the daemon card's two questions, answered without a coordinator.
        bool externallyManaged = events.Daemon.AsyncMode == DaemonMode.ExternallyManaged;
        bool hasAsyncWork = events.Daemon is ProjectionOptions projectionOptions && projectionOptions.HasAnyAsyncProjections();
        _ = (externallyManaged, hasAsyncWork);

        MartenMetadataConfig metadataConfig = events.MetadataConfig;
        _ = (metadataConfig.CausationIdEnabled, metadataConfig.CorrelationIdEnabled,
            metadataConfig.HeadersEnabled, metadataConfig.UserNameEnabled);

        foreach (ISubscriptionSource source in projections)
        {
            ShardName[] shards = source.ShardNames();
            _ = (source.Name, source.Version, source.Type, source.Lifecycle, source.ImplementationType, shards.Length);
        }

        foreach (IEventType eventType in eventTypes)
        {
            _ = (eventType.Alias, eventType.EventType);
        }

        // --- storage and schema ------------------------------------------------------------------------
        IMartenDatabase database = storage.Database;
        IReadOnlyList<IMartenDatabase> databases = await storage.AllDatabases();
        _ = await storage.FindOrCreateDatabase(database.Id.Identity);
        _ = (storage.AllSchemaNames(), storage.AllObjects(), storage.ToDatabaseScript(), databases.Count);
        await storage.ApplyAllConfiguredChangesToDatabaseAsync();

        Weasel.Core.SchemaMigration migration = await storage.CreateMigrationAsync();
        Weasel.Core.SchemaPatchDifference difference = migration.Difference;
        _ = (migration.Deltas, migration.Schemas, difference);

        // U5: no UpdateSql() and no ToSql() - this is how the Schema screen gets its preview SQL.
        using var previewWriter = new StringWriter();
        migration.WriteAllUpdates(previewWriter, database.Migrator, AutoCreate.CreateOrUpdate);

        // --- one database ------------------------------------------------------------------------------
        DatabaseId databaseId = database.Id;
        _ = (databaseId.Identity, databaseId.Name, databaseId.Server);
        _ = await database.DocumentTables();
        _ = await database.Functions();
        _ = await database.ExistingTableFor(typeof(SampleDocument));
        _ = await database.SchemaTables(token);
        _ = await database.FetchEventStoreStatistics(token);
        IReadOnlyList<ShardState> progress = await database.AllProjectionProgress(token);
        ShardName[] shardNames = [.. progress.Select(x => new ShardName(x.ShardName))];
        _ = await database.FetchProjectionProgressFor(shardNames, token);
        _ = await database.ProjectionProgressFor(shardNames[0], token);
        long highWaterMark = await database.FetchHighestEventSequenceNumber(token);
        await database.MarkEventsAsSkipped([highWaterMark], token);
        await database.AssertDatabaseMatchesConfigurationAsync(token);

        ShardStateTracker tracker = database.Tracker;
        using (((IObservable<ShardState>)tracker).Subscribe(new NullShardObserver()))
        {
            await using NpgsqlConnection connection = database.CreateConnection(ConnectionUsage.Read);
            _ = connection.State;
        }

        // --- tenancy ------------------------------------------------------------------------------------
        ITenancy tenancy = options.Tenancy;
        DatabaseCardinality cardinality = tenancy.Cardinality;
        DatabaseUsage usage = await tenancy.DescribeDatabasesAsync(token);
        foreach (DatabaseDescriptor descriptor in usage.Databases)
        {
            List<string> tenantIds = descriptor.TenantIds;
            _ = (descriptor.Identifier, tenantIds.Count, cardinality);
        }

        // HeldDatabases (H8-fix): what a dynamic tenancy holds, without building or reading anything.
        if (tenancy is ITenantedSource<string> tenantedSource)
        {
            foreach (string held in tenantedSource.AllActive())
            {
                IMartenDatabase? found = await tenancy.TryFindDatabase(held);
                _ = found?.Id.Identity;
            }
        }

        if (tenancy is Weasel.Postgresql.Migrations.SingleServerDatabaseCollection<MartenDatabase> server)
        {
            IReadOnlyList<MartenDatabase> built = server.AllDatabases();
            _ = built.Count;
        }

        // --- advanced operations and the daemon ----------------------------------------------------------
        IDocumentCleaner cleaner = advanced.Clean;
        await cleaner.DeleteDocumentsByTypeAsync(typeof(SampleDocument), token);
        _ = advanced.AllAsyncProjectionShardNames();
        await advanced.AdvanceHighWaterMarkToLatestAsync(token);
        await advanced.TryCorrectProgressInDatabaseAsync(token);
        await advanced.AdvanceHighWaterMarkToLatestAsync("tenant", token);
        await advanced.TryCorrectProgressInDatabaseAsync("tenant", token);

        // DB-0-fix: the database the tenant forms reach, asked the way AdvancedOperations asks it.
        Tenant correctedTenant = await tenancy.GetTenantAsync(options.TenantIdStyle.MaybeCorrectTenantId("tenant"));
        IMartenDatabase correctedDatabase = correctedTenant.Database;
        _ = correctedDatabase.Id.Identity;

        MartenCoordinator coordinator = null!;
        IProjectionDaemon daemon = coordinator.DaemonForMainDatabase();
        daemon = await coordinator.DaemonForDatabase(databaseId.Identity);
        await daemon.StartAllAsync();
        await daemon.StopAllAsync();
        await daemon.StartAgentAsync("Projection:All", token);
        await daemon.StopAgentAsync("Projection:All");
        await daemon.RebuildProjectionAsync("Projection", token);
        await daemon.PauseShardAsync("Projection", "*DEFAULT*", token);
        await daemon.RewindSubscriptionAsync("Projection", token, sequenceFloor: 0);
        await daemon.RestartHighWaterAgentAsync(token);
        daemon.EjectPausedShard("Projection:All");
        _ = (daemon.CurrentAgents(), daemon.Tracker, daemon.IsRunning, daemon.HasAnyPaused());

        // --- sessions, writes, serialization --------------------------------------------------------------
        SessionOptions sessionOptions = SessionOptions.ForDatabase("acme", database);
        sessionOptions.TenantId = "acme";

        await using IDocumentSession session = store.LightweightSession(sessionOptions);
        await using IDocumentSession tenantSession = store.LightweightSession("acme");
        await using IQuerySession querySession = store.QuerySession();

        // Deliberately a runtime Type rather than typeof(...): the studio only ever has the Type it read
        // off IDocumentType, which is exactly why the non-generic overloads have to exist.
        Type runtimeDocumentType = documentType.DocumentType;

        using var documentStream = new MemoryStream();
        object document = serializer.FromJson(runtimeDocumentType, documentStream);
        document = await serializer.FromJsonAsync(runtimeDocumentType, documentStream, token);
        _ = serializer.ToJson(document);

        session.StoreObjects([document]);
        session.DeleteObjects([document]);
        await session.SaveChangesAsync(token);
        _ = tenantSession.TenantId;

        IJsonLoader jsonLoader = querySession.Json;
        _ = await jsonLoader.FindByIdAsync<SampleDocument>(Guid.Empty, token);

        // --- events -----------------------------------------------------------------------------------------
        MartenQueryEventStore eventQueries = querySession.Events;
        _ = await eventQueries.FetchStreamAsync(Guid.Empty, token: token);
        _ = await eventQueries.FetchStreamStateAsync(Guid.Empty, token);
        _ = eventQueries.QueryAllRawEvents();
        _ = await eventQueries.AggregateStreamAsync<SampleAggregate>(Guid.Empty, version: 3, token: token);
        session.Events.ArchiveStream(Guid.Empty);

        // --- LINQ -------------------------------------------------------------------------------------------
        IQueryable<SampleDocument> queryable = querySession.Query<SampleDocument>();
        _ = await queryable.ToJsonArray(token);
        _ = await queryable.ExplainAsync(token);
        using NpgsqlCommand command = queryable.ToCommand();
        _ = command.CommandText;
    }

    // --------------------------------------------------------------------------------------------
    // Fixtures and helpers
    // --------------------------------------------------------------------------------------------

    internal interface ISampleAncillaryStore : IDocumentStore;

    internal class SampleDocument
    {
        public Guid Id { get; set; }
    }

    internal class SampleRandomId
    {
        public Guid Id { get; set; }
    }

    internal class SampleReadOnlyId
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    internal class SampleAggregate
    {
        public Guid Id { get; set; }
    }

    /// <summary>A document whose version is a member, which is what makes Marten register an alias.</summary>
    internal class SampleVersioned
    {
        public Guid Id { get; set; }

        [Version]
        public Guid Version { get; set; }
    }

    /// <summary>A hierarchy root, for the TypeFor probe. Never stored anywhere.</summary>
    internal class SampleRoot
    {
        public Guid Id { get; set; }
    }

    /// <summary>Its one subclass.</summary>
    internal class SampleLeaf: SampleRoot;

    private sealed class NullShardObserver : IObserver<ShardState>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(ShardState value)
        {
        }
    }

    private static Type MartenType(string fullName) =>
        typeof(IDocumentStore).Assembly.GetType(fullName, throwOnError: true)!;

    /// <summary>
    /// <see cref="Type.GetProperty(string, BindingFlags)"/> does not look into base <em>interfaces</em>,
    /// so an interface search has to walk them explicitly. Classes the runtime already handles.
    /// </summary>
    private static IEnumerable<Type> SearchTypes(Type type) =>
        type.IsInterface ? [type, .. type.GetInterfaces()] : [type];

    private static IEnumerable<MethodInfo> AllMethods(Type type) =>
        SearchTypes(type).SelectMany(x => x.GetMethods(MemberFlags));

    private static PropertyInfo RequireProperty(Type type, string name)
    {
        var property = SearchTypes(type)
            .Select(x => x.GetProperty(name, MemberFlags))
            .FirstOrDefault(x => x is not null);

        property.Should().NotBeNull($"{type.FullName}.{name} is a Marten 9.35 member the plan depends on");
        return property!;
    }

    /// <summary>
    /// Finds a method by name and parameter types. A <c>null</c> entry in
    /// <paramref name="parameterTypes"/> matches any parameter, which is how a generic parameter
    /// (<c>T state</c> on <c>AggregateStreamAsync&lt;T&gt;</c>) is skipped over. Passing no types at all
    /// asks for the parameterless overload, or for the only overload when there is just one.
    /// </summary>
    private static MethodInfo RequireMethod(Type type, string name, params Type?[] parameterTypes)
    {
        var candidates = AllMethods(type).Where(x => x.Name == name).ToArray();

        candidates.Should().NotBeEmpty($"{type.FullName}.{name} is a Marten 9.35 member the plan depends on");

        if (parameterTypes.Length == 0)
        {
            var parameterless = candidates.FirstOrDefault(x => x.GetParameters().Length == 0);
            if (parameterless is not null)
            {
                return parameterless;
            }

            candidates.Should().ContainSingle($"{type.FullName}.{name} has no parameterless overload");
            return candidates[0];
        }

        var match = candidates.FirstOrDefault(x => Matches(x, parameterTypes));

        match.Should().NotBeNull(
            $"{type.FullName}.{name} should take ({string.Join(", ", parameterTypes.Select(x => x?.Name ?? "?"))}); " +
            $"the overloads are {string.Join(" | ", candidates.Select(Describe))}");

        return match!;
    }

    private static bool Matches(MethodInfo method, Type?[] parameterTypes)
    {
        var parameters = method.GetParameters();

        return parameters.Length == parameterTypes.Length &&
               parameters.Zip(parameterTypes).All(x => x.Second is null || x.First.ParameterType == x.Second);
    }

    private static string Describe(MethodInfo method) =>
        $"({string.Join(", ", method.GetParameters().Select(x => x.ParameterType.Name))})";
}
