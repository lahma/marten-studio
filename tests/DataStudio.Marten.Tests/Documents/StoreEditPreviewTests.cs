using JasperFx.Core.Reflection;
using JasperFx.Documents;

using Marten;

using DataStudio.Marten.Services;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// M5: Marten's own preview of a save (<c>PreviewDocumentJsonAsync</c>) laid beside the studio's round trip, with no
/// database.
/// </summary>
/// <remarks>
/// The store points at a host that does not resolve. Marten's preview opens no session and no connection (read at
/// v9.53.0 and v9.57.0), so every answer here that is not a refusal is also the proof of that: a preview that tried to
/// connect would come back <see cref="StorePreviewVerdict.Refused" /> with a socket error, never
/// <see cref="StorePreviewVerdict.Agrees" />.
/// </remarks>
public class StoreEditPreviewTests
{
    private const string DummyConnectionString =
        "Host=marten-studio-preview-test.invalid;Database=none;Username=none;Password=none";

    private const string Id = "6b1e9c3e-0f2a-4f43-9d8e-0c5d4b1a7e21";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_edit_Marten_keeps_as_the_round_trip_does_agrees()
    {
        using DocumentStore store = Store();
        string edited = Json(Id, "renamed");
        string roundTrip = store.Options.Serializer().ToJson(new PreviewedThing { Id = Guid.Parse(Id), Name = "renamed" });

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(store, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, edited, roundTrip, Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Agrees, check.Reason);
        check.Differences.IsEmpty.Should().BeTrue();
        check.StoreJson.Should().Contain("renamed");
    }

    /// <summary>
    /// A property the CLR type has no member for is dropped by both - the round trip's D7 loss, which Marten's own
    /// preview confirms rather than contradicts.
    /// </summary>
    [Fact]
    public async Task A_property_the_type_does_not_have_is_dropped_by_both()
    {
        using DocumentStore store = Store();
        string edited = $$"""{"Id":"{{Id}}","Name":"a","Legacy":42}""";
        string roundTrip = store.Options.Serializer().ToJson(new PreviewedThing { Id = Guid.Parse(Id), Name = "a" });

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(store, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, edited, roundTrip, Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Agrees, check.Reason);
        check.StoreJson.Should().NotContain("Legacy");
    }

    /// <summary>
    /// An edit that changes the document's id: Marten's save would refuse it, and so its preview does. (The studio's own
    /// preview refuses it first, at every Marten - <c>DocumentIdChangeLiveTests</c>; this holds the invoker's refusal path.)
    /// </summary>
    [Fact]
    public async Task An_edit_that_changes_the_id_is_refused_and_flagged()
    {
        using DocumentStore store = Store();
        string other = Guid.NewGuid().ToString();
        string edited = Json(other, "a");

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(store, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, edited, edited, Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Refused);
        check.IsDisagreement.Should().BeTrue();
        check.Reason.Should().StartWith("ArgumentException: ").And.Contain("does not match the requested id");
    }

    /// <summary>
    /// The comparison itself: whatever the studio's round trip says that Marten's does not is a disagreement, with the
    /// differences named.
    /// </summary>
    [Fact]
    public async Task A_round_trip_that_differs_from_Martens_disagrees_and_says_where()
    {
        using DocumentStore store = Store();
        string edited = Json(Id, "a");
        string notWhatMartenKeeps = $$"""{"Id":"{{Id}}","Name":"b"}""";

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(
            store, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, edited, notWhatMartenKeeps, Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Disagrees);
        check.IsDisagreement.Should().BeTrue();
        check.Differences.Changed.Select(static x => x.Path).Should().ContainSingle().Which.Should().Contain("Name");
    }

    [Fact]
    public async Task JSON_the_serializer_rejects_is_a_refusal_not_an_exception()
    {
        using DocumentStore store = Store();
        string edited = $$$"""{"Id":"{{{Id}}}","Name":{"not":"a string"}}""";

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(store, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, edited, edited, Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Refused);
        check.Reason.Should().NotBeNullOrWhiteSpace();
        check.Reason!.Length.Should().BeLessThanOrEqualTo(StoreEditPreview.MaxReasonLength + 64);
    }

    /// <summary>
    /// What a store refuses an edit with is about the edit. What a converter or a mapping of the application's throws besides is not, and can say anything: the caller has the words for it.
    /// </summary>
    [Fact]
    public async Task An_exception_that_is_not_about_the_edit_is_said_in_the_callers_words()
    {
        RecordingWriter writer = new() { Throws = new InvalidOperationException("Host=db;Password=hunter2") };

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(writer, MartenStoreText.Instance, NameOf<PreviewedThing>(), Id, "{}", "{}", Unexpected, Token);

        check.Verdict.Should().Be(StorePreviewVerdict.Refused);
        check.Reason.Should().Be("an InvalidOperationException, in the caller's words");
    }

    /// <summary>
    /// The type name is the module's to spell. <see cref="PreviewedThing" /> is a nested type, which the CLR full name writes with a plus and JasperFx's <c>FullNameInCode</c> with a dot; Marten's resolver
    /// reads either, and the Marten module sends the CLR full name it always sent, so this is what a Marten store is asked, unchanged.
    /// </summary>
    [Fact]
    public async Task A_nested_type_is_previewed_by_Marten_under_the_CLR_full_name_the_module_sends()
    {
        using DocumentStore store = Store();
        string edited = Json(Id, "nested");
        string roundTrip = store.Options.Serializer().ToJson(new PreviewedThing { Id = Guid.Parse(Id), Name = "nested" });
        string clrName = NameOf<PreviewedThing>();

        clrName.Should().Contain("+", "a nested type's CLR full name carries a plus");
        typeof(PreviewedThing).FullNameInCode().Should().NotBe(clrName, "the two spellings differ for a nested type, which is why the module chooses");

        StorePreviewCheck sent = await StoreEditPreview.CheckAsync(store, MartenStoreText.Instance, clrName, Id, edited, roundTrip, Unexpected, Token);

        sent.Verdict.Should().Be(StorePreviewVerdict.Agrees, sent.Reason);
    }

    /// <summary>The kit hands the store exactly the name it is given - no re-spelling, no fallback to the type - which is what lets another module send the spelling its own store resolves.</summary>
    [Theory]
    [InlineData("Some.Namespace.Outer+Nested")]
    [InlineData("Some.Namespace.Outer.Nested")]
    public async Task The_name_the_module_gives_is_the_name_the_store_is_asked(string name)
    {
        RecordingWriter writer = new();

        StorePreviewCheck check = await StoreEditPreview.CheckAsync(writer, MartenStoreText.Instance, name, Id, "{}", "{}", Unexpected, Token);

        writer.Requests.Should().ContainSingle().Which.Should().Be(new DocumentWriteRequest(name, Id, "{}"));
        check.Verdict.Should().Be(StorePreviewVerdict.Agrees);
    }

    /// <summary>A store that answers the edit back as it received it.</summary>
    private sealed class RecordingWriter : IDocumentStoreDiagnosticsWriter
    {
        public List<DocumentWriteRequest> Requests { get; } = [];

        public Exception? Throws { get; init; }

        public Uri Subject { get; } = new("recording://test");

        public Task<DocumentWriteResult> SaveDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default) => throw new NotSupportedException();

        public Task<DocumentWriteResult> DeleteDocumentAsync(DocumentDeleteRequest request, CancellationToken token = default) => throw new NotSupportedException();

        public Task<string> PreviewDocumentJsonAsync(DocumentWriteRequest request, CancellationToken token = default)
        {
            Requests.Add(request);

            return Throws is { } thrown ? Task.FromException<string>(thrown) : Task.FromResult(request.Json);
        }
    }

    private static string Unexpected(Exception exception) => "an " + exception.GetType().Name + ", in the caller's words";

    /// <summary>The spelling the Marten module hands the kit, which is what it handed the store before the name became a parameter.</summary>
    private static string NameOf<T>() => typeof(T).FullName ?? typeof(T).Name;

    private static string Json(string id, string name) => $$"""{"Id":"{{id}}","Name":"{{name}}"}""";

    private static DocumentStore Store() => DocumentStore.For(options =>
    {
        options.Connection(DummyConnectionString);
        options.DatabaseSchemaName = "m5_preview";
        options.Schema.For<PreviewedThing>();
    });

    /// <summary>A plain document type, Guid id.</summary>
    public sealed class PreviewedThing
    {
        /// <summary>The identity.</summary>
        public Guid Id { get; set; }

        /// <summary>Something to edit.</summary>
        public string Name { get; set; } = string.Empty;
    }
}
